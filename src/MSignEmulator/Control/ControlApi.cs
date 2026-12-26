using System.Text.Json;
using System.Text.Json.Serialization;
using MSignEmulator.Contracts;
using MSignEmulator.Data;
using MSignEmulator.Signing;

namespace MSignEmulator.Control;

public sealed record CompleteCommand(Outcome? Outcome, string? Signer);

public sealed record ScenarioCommand(
    Outcome? Outcome, FaultCode? Fault, string? Signer, int DelayMs, int? Uses, string? ClientSystem);

/// <summary>
/// The control API for automated tests. The real MSign has nothing like it, hence the separate prefix.
/// Commands must be JSON: a web page of another origin cannot send that without permission, so it cannot control
/// the emulator on a developer's machine.
/// </summary>
internal static class ControlApi
{
    private const int MaxListed = 100;
    private static readonly TimeSpan MaxDelay = TimeSpan.FromDays(1);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, // a misspelled name must not be ignored
    };

    public static void MapControlApi(this WebApplication app)
    {
        var api = app.MapGroup("/_emulator");

        api.MapGet("/requests", async (SignRequestStore store) =>
            Ok((await store.GetLatestAsync(MaxListed)).Select(View)));

        api.MapGet("/requests/{id}", async (string id, SignRequestStore store) =>
            await store.FindAsync(id) is { } request ? Ok(View(request)) : NotFound());

        api.MapPost("/requests/{id}/complete", (string id, HttpContext http, SignRequestStore store) =>
            WithBody<CompleteCommand>(http, async command =>
            {
                if (command.Outcome is not { } outcome) return Invalid("outcome is required");
                if (SignerError(outcome, command.Signer) is { } error) return Invalid(error);
                if (await store.FindAsync(id) is not { } request) return NotFound();
                if (!await store.CompleteAsync(request, outcome, command.Signer))
                    return Problem(StatusCodes.Status409Conflict, "The request is already completed");
                return Ok(View((await store.FindAsync(id))!));
            }));

        api.MapGet("/scenarios", async (ScenarioStore scenarios) => Ok((await scenarios.GetAllAsync()).Select(View)));

        api.MapPost("/scenarios", (HttpContext http, ScenarioStore scenarios, ClientSystems systems) =>
            WithBody<ScenarioCommand>(http, async command =>
            {
                if (command.Outcome is null == command.Fault is null) return Invalid("Set either outcome or fault");
                if (SignerError(command.Outcome, command.Signer) is { } error) return Invalid(error);
                if (command.DelayMs < 0 || command.DelayMs > MaxDelay.TotalMilliseconds)
                    return Invalid($"delayMs must be between 0 and {MaxDelay.TotalMilliseconds}");
                if (command is { Fault: not null, DelayMs: > 0 }) return Invalid("delayMs works only with outcome");
                if (command.Uses < 1) return Invalid("uses must be at least 1. Leave it out for an unlimited scenario");
                if (command.ClientSystem is { } name && !systems.Contains(name))
                    return Invalid($"Unknown clientSystem '{name}'");

                return Ok(View(await scenarios.AddAsync(new ScenarioEntity
                {
                    ClientSystem = command.ClientSystem,
                    Outcome = command.Outcome,
                    Fault = command.Fault,
                    SignerId = command.Signer,
                    DelayMs = command.DelayMs,
                    RemainingUses = command.Uses,
                })));
            }));

        api.MapDelete("/scenarios", async (ScenarioStore scenarios) =>
        {
            await scenarios.ClearAsync();
            return Results.NoContent();
        });

        api.MapGet("/journal", async (string? requestId, SoapJournal journal) =>
            Ok((await journal.GetAsync(requestId?.ToLowerInvariant(), MaxListed)).Select(e => new
            {
                At = Utc(e.At), e.ClientSystem, e.Operation, e.RequestId, e.HttpStatus, e.SoapIn, e.SoapOut,
            })));
    }

    private static string? SignerError(Outcome? outcome, string? signer) =>
        signer is null ? null
        : outcome != Outcome.Success ? "signer works only with the outcome Success"
        : !Person.IsIdnp(signer) ? "signer must be an IDNP of 13 digits"
        : null;

    private static async Task<IResult> WithBody<T>(HttpContext http, Func<T, Task<IResult>> handle)
    {
        if (!http.Request.HasJsonContentType())
            return Problem(StatusCodes.Status415UnsupportedMediaType, "Send JSON with Content-Type: application/json");
        try
        {
            return await http.Request.ReadFromJsonAsync<T>(Json) is { } command
                ? await handle(command)
                : Invalid("The body must be a JSON object");
        }
        catch (JsonException e)
        {
            return Invalid(e.Message);
        }
    }

    private static object View(SignRequestEntity r) => new
    {
        r.Id, r.ClientSystem, r.Status, r.FailureReason, r.ContentType, r.ShortDescription,
        ExpectedSigner = r.ExpectedSignerId, r.SignedBy, r.ReturnUrl, r.RelayState,
        CreatedAt = Utc(r.CreatedAt), ExpiresAt = Utc(r.ExpiresAt),
        CompletedAt = r.CompletedAt is { } at ? Utc(at) : (DateTime?)null,
    };

    private static object View(ScenarioEntity s) => new
    {
        s.Id, s.ClientSystem, s.Outcome, s.Fault, Signer = s.SignerId, s.DelayMs, Uses = s.RemainingUses,
    };

    // SQLite does not keep the kind of a date.
    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static IResult Ok(object value) => Results.Json(value, Json);
    private static IResult NotFound() => Problem(StatusCodes.Status404NotFound, "Cannot find such request");
    private static IResult Invalid(string detail) => Problem(StatusCodes.Status400BadRequest, detail);
    private static IResult Problem(int status, string detail) => Results.Problem(detail, statusCode: status);
}
