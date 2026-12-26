using Microsoft.EntityFrameworkCore;
using MSignEmulator.Certificates;
using MSignEmulator.Contracts;
using MSignEmulator.Data;

namespace MSignEmulator.Signing;

/// <summary>What the signing page shows about one document. The document itself stays in the database.</summary>
public sealed record DocumentInfo(string? Name, long Size, byte[]? Hash);

/// <summary>
/// Sign requests and their life cycle. A request leaves Pending once, for Success, Failure or Expired,
/// and never changes after that: every update below is conditional on the request still being pending.
/// </summary>
public sealed class SignRequestStore(
    IDbContextFactory<EmulatorDb> factory, XadesSignatures xades, PdfSignatures pdf,
    CertificateFiles certificates, TestPersons persons, EmulatorOptions options, TimeProvider time)
{
    public const int MaxWrongPins = 3;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<string> AddAsync(ClientSystem owner, SignRequest request, ScenarioEntity? scenario)
    {
        var now = Now;
        var entity = new SignRequestEntity
        {
            Id = Guid.NewGuid().ToString("N"),
            ClientSystem = owner.Name,
            ClientCertificateSerial = owner.CertificateSerial,
            ContentType = request.ContentType,
            ShortDescription = request.ShortContentDescription!,
            Description = request.ContentDescription,
            SignatureReason = request.SignatureReason,
            ExpectedSignerId = request.ExpectedSigner?.ID,
            DelegatorType = request.ExpectedSigner?.DelegatorType ?? DelegatorType.None,
            DelegatorId = request.ExpectedSigner?.DelegatorID,
            DelegatedRoleId = request.ExpectedSigner?.DelegatedRoleID ?? 0,
            Status = SignStatus.Pending,
            ScenarioOutcome = scenario?.Outcome,
            ScenarioSignerId = scenario?.SignerId,
            ScenarioDueAt = scenario is null ? null : now.AddMilliseconds(scenario.DelayMs),
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(options.RequestLifetimeMinutes),
            Contents =
            [
                .. request.Contents!.Select((c, i) => new SignContentEntity
                {
                    Position = i,
                    CorrelationId = c.CorrelationID,
                    Name = c.Name,
                    Content = c.Content!,
                    MultipleSignatures = c.MultipleSignatures,
                }),
            ],
        };

        await using var db = await factory.CreateDbContextAsync();
        db.Add(entity);
        await db.SaveChangesAsync();
        return entity.Id;
    }

    /// <summary>
    /// Returns the request without its documents. First it applies whatever should have happened by now:
    /// the outcome from a scenario or the expiry. Nothing reads requests in another way, so no timer is needed.
    /// </summary>
    public async Task<SignRequestEntity?> FindAsync(string id)
    {
        await using var db = await factory.CreateDbContextAsync();
        id = id.ToLowerInvariant();
        var now = Now;
        var due = await Pending(db, id).AsNoTracking()
            .SingleOrDefaultAsync(r => r.ScenarioDueAt <= now && r.ScenarioDueAt <= r.ExpiresAt);
        if (due is not null) await CompleteAsync(due, due.ScenarioOutcome!.Value, due.ScenarioSignerId);

        await Pending(db, id).Where(r => r.ExpiresAt <= now).ExecuteUpdateAsync(set => set
            .SetProperty(r => r.Status, SignStatus.Expired)
            .SetProperty(r => r.CompletedAt, r => r.ExpiresAt));
        return await db.SignRequests.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id);
    }

    /// <summary>The newest requests first.</summary>
    public async Task<List<SignRequestEntity>> GetLatestAsync(int limit)
    {
        await using var db = await factory.CreateDbContextAsync();
        var ids = await db.SignRequests.OrderByDescending(r => r.CreatedAt).Take(limit).Select(r => r.Id).ToListAsync();
        var requests = new List<SignRequestEntity>();
        foreach (var id in ids)
            if (await FindAsync(id) is { } request) requests.Add(request);
        return requests;
    }

    /// <summary>Ends a request without a person. Returns false if it has already ended.</summary>
    /// <param name="signerId">Who signs; by default the expected signer, or the first test person.</param>
    public Task<bool> CompleteAsync(SignRequestEntity request, Outcome outcome, string? signerId) => outcome switch
    {
        Outcome.Success => SignAsync(
            request, signerId is null ? persons.For(request.ExpectedSignerId).First() : persons.Get(signerId)),
        Outcome.Cancelled => FailAsync(request.Id, FailureReason.Cancelled),
        Outcome.WrongPin => FailAsync(request.Id, FailureReason.WrongPin),
        Outcome.SignerMismatch => FailAsync(request.Id, FailureReason.SignerMismatch),
        Outcome.Expired => ExpireAsync(request.Id),
        _ => throw new ArgumentOutOfRangeException(nameof(outcome)),
    };

    public async Task<List<DocumentInfo>> GetDocumentsAsync(SignRequestEntity request)
    {
        await using var db = await factory.CreateDbContextAsync();
        var contents = db.SignContents.Where(c => c.RequestId == request.Id).OrderBy(c => c.Position);
        return request.ContentType == ContentType.Hash
            ? await contents.Select(c => new DocumentInfo(c.Name, c.Content.Length, c.Content)).ToListAsync()
            : await contents.Select(c => new DocumentInfo(c.Name, c.Content.Length, null)).ToListAsync();
    }

    public async Task<SignResult[]> GetResultsAsync(string id)
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.SignContents.Where(c => c.RequestId == id).OrderBy(c => c.Position)
            .Select(c => new SignResult
            {
                CorrelationID = c.CorrelationId, Signature = c.Signature, Certificate = c.Certificate,
            })
            .ToArrayAsync();
    }

    /// <summary>Remembers what the browser brought to the signing page and starts it from the beginning.</summary>
    public async Task OpenAsync(
        string id, string returnUrl, string? relayState, string language, string? instrument, string? msisdn)
    {
        await using var db = await factory.CreateDbContextAsync();
        await Pending(db, id).ExecuteUpdateAsync(set => set
            .SetProperty(r => r.ReturnUrl, returnUrl)
            .SetProperty(r => r.RelayState, relayState)
            .SetProperty(r => r.Language, language)
            .SetProperty(r => r.Instrument, instrument)
            .SetProperty(r => r.Msisdn, msisdn)
            .SetProperty(r => r.VerificationCode, (string?)null)
            .SetProperty(r => r.MobileSignerId, (string?)null));
    }

    /// <summary>
    /// Remembers where to return from a request that ended before the browser came, which happens with scenarios.
    /// Only the first browser counts.
    /// </summary>
    public async Task OpenCompletedAsync(string id, string returnUrl, string? relayState, string language)
    {
        await using var db = await factory.CreateDbContextAsync();
        await db.SignRequests.Where(r => r.Id == id && r.Status != SignStatus.Pending && r.ReturnUrl == null)
            .ExecuteUpdateAsync(set => set
                .SetProperty(r => r.ReturnUrl, returnUrl)
                .SetProperty(r => r.RelayState, relayState)
                .SetProperty(r => r.Language, language));
    }

    public async Task SetLanguageAsync(string id, string language)
    {
        await using var db = await factory.CreateDbContextAsync();
        await db.SignRequests.Where(r => r.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.Language, language));
    }

    /// <summary>Starts a mobile signature, or returns to the choice of instrument when the code is null.</summary>
    public async Task SetMobileAsync(string id, string? verificationCode, string? signerId, string? msisdn)
    {
        await using var db = await factory.CreateDbContextAsync();
        await Pending(db, id).ExecuteUpdateAsync(set => set
            .SetProperty(r => r.VerificationCode, verificationCode)
            .SetProperty(r => r.MobileSignerId, signerId)
            .SetProperty(r => r.Msisdn, msisdn));
    }

    /// <summary>Counts a wrong PIN and returns how many attempts are left. The last one fails the request.</summary>
    public async Task<int> AddWrongPinAsync(string id)
    {
        await using var db = await factory.CreateDbContextAsync();
        await Pending(db, id).ExecuteUpdateAsync(set => set.SetProperty(r => r.WrongPins, r => r.WrongPins + 1));
        var left = MaxWrongPins - await db.SignRequests.Where(r => r.Id == id).Select(r => r.WrongPins).SingleAsync();
        if (left <= 0) await FailAsync(id, FailureReason.WrongPin);
        return left;
    }

    public Task<bool> FailAsync(string id, FailureReason reason) => FinishAsync(id, SignStatus.Failure, reason, null);

    public Task<bool> ExpireAsync(string id) => FinishAsync(id, SignStatus.Expired, null, null);

    /// <summary>Returns false if the request has already ended.</summary>
    public async Task<bool> SignAsync(SignRequestEntity request, Person signer)
    {
        if (request.ExpectedSignerId is { } expected && expected != signer.Idnp)
            return await FailAsync(request.Id, FailureReason.SignerMismatch);

        // Signing takes time, so it is done before the transaction that would block other requests.
        await using var db = await factory.CreateDbContextAsync();
        var contents = await db.SignContents.Where(c => c.RequestId == request.Id).ToListAsync();
        var certificate = certificates.GetSigner(signer);
        foreach (var content in contents)
        {
            content.Certificate = certificate.RawData;
            content.Signature = request.ContentType == ContentType.Pdf
                ? await pdf.SignAsync(content.Content, certificate, request.SignatureReason)
                : xades.Sign(content.Content, content.Name, certificate);
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        var finished = await FinishAsync(db, request.Id, SignStatus.Success, null, signer.Idnp);
        if (finished) await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return finished;
    }

    private async Task<bool> FinishAsync(string id, SignStatus status, FailureReason? reason, string? signedBy)
    {
        await using var db = await factory.CreateDbContextAsync();
        return await FinishAsync(db, id, status, reason, signedBy);
    }

    private async Task<bool> FinishAsync(
        EmulatorDb db, string id, SignStatus status, FailureReason? reason, string? signedBy)
    {
        var now = Now;
        return await Pending(db, id).ExecuteUpdateAsync(set => set
            .SetProperty(r => r.Status, status)
            .SetProperty(r => r.FailureReason, reason)
            .SetProperty(r => r.SignedBy, signedBy)
            .SetProperty(r => r.CompletedAt, now)) == 1;
    }

    private static IQueryable<SignRequestEntity> Pending(EmulatorDb db, string id)
    {
        id = id.ToLowerInvariant();
        return db.SignRequests.Where(r => r.Id == id && r.Status == SignStatus.Pending);
    }
}
