using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MSignEmulator.Contracts;

namespace MSignEmulator.Data;

public sealed partial class EmulatorDb(DbContextOptions<EmulatorDb> options) : DbContext(options)
{
    /// <summary>Increase when the entities below change. A file with another version is recreated.</summary>
    private const int SchemaVersion = 1;

    public DbSet<SignRequestEntity> SignRequests => Set<SignRequestEntity>();
    public DbSet<SignContentEntity> SignContents => Set<SignContentEntity>();

    /// <summary>Creates the database. Test data is not worth migrating, so an outdated file is replaced.</summary>
    public void Prepare(ILogger logger)
    {
        if (!Database.EnsureCreated())
        {
            var version = Database.SqlQueryRaw<int>("SELECT user_version AS Value FROM pragma_user_version").Single();
            if (version == SchemaVersion) return;

            logger.LogWarning("The database was created by another version of the emulator. Its sign requests are deleted.");
            Database.EnsureDeleted();
            Database.EnsureCreated();
        }
        Database.ExecuteSqlRaw($"PRAGMA user_version = {SchemaVersion}");
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder builder) =>
        builder.Properties<Enum>().HaveConversion<string>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<SignRequestEntity>().ToTable("sign_requests");
        model.Entity<SignContentEntity>(content =>
        {
            content.ToTable("sign_contents");
            content.HasOne<SignRequestEntity>().WithMany(r => r.Contents).HasForeignKey(c => c.RequestId);
            content.HasIndex(c => new { c.RequestId, c.Position }).IsUnique();
        });

        foreach (var property in model.Model.GetEntityTypes().SelectMany(e => e.GetProperties()))
            property.SetColumnName(WordStart().Replace(property.Name, "_$0").ToLowerInvariant());
    }

    [GeneratedRegex("(?<!^)[A-Z]")]
    private static partial Regex WordStart();
}

public sealed class SignRequestEntity
{
    public required string Id { get; init; }
    public required string ClientSystem { get; init; }
    public required string ClientCertificateSerial { get; init; }

    public ContentType ContentType { get; init; }
    public required string ShortDescription { get; init; }
    public string? Description { get; init; }
    public string? SignatureReason { get; init; }
    public string? ExpectedSignerId { get; init; }
    public DelegatorType DelegatorType { get; init; }
    public string? DelegatorId { get; init; }
    public int DelegatedRoleId { get; init; }
    public List<SignContentEntity> Contents { get; init; } = [];

    // Sent by the browser when it opens the signing page.
    public string? ReturnUrl { get; set; }
    public string? RelayState { get; set; }
    public string Language { get; set; } = "ro";
    public string? Instrument { get; set; }
    public string? Msisdn { get; set; }

    // Set while a mobile signature waits for the phone.
    public string? VerificationCode { get; set; }
    public string? MobileSignerId { get; set; }
    public int WrongPins { get; set; }

    public SignStatus Status { get; set; }
    public FailureReason? FailureReason { get; set; }
    public string? SignedBy { get; set; }
    public DateTime CreatedAt { get; init; }
    public DateTime ExpiresAt { get; init; }
    public DateTime? CompletedAt { get; set; }
}

public sealed class SignContentEntity
{
    public int Id { get; init; }
    public string RequestId { get; init; } = "";
    public int Position { get; init; }
    public string? CorrelationId { get; init; }
    public string? Name { get; init; }
    public required byte[] Content { get; init; }
    public bool MultipleSignatures { get; init; }
    public byte[]? Signature { get; set; }
    public byte[]? Certificate { get; set; }
}

public enum FailureReason
{
    Cancelled,
    WrongPin,
    SignerMismatch,
}
