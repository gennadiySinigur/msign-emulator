using Microsoft.EntityFrameworkCore;
using MSignEmulator.Data;

namespace MSignEmulator.Signing;

/// <summary>Outcomes prepared in advance for requests that applications will post later.</summary>
public sealed class ScenarioStore(IDbContextFactory<EmulatorDb> factory, EmulatorOptions options)
{
    public async Task<ScenarioEntity> AddAsync(ScenarioEntity scenario)
    {
        await using var db = await factory.CreateDbContextAsync();
        db.Add(scenario);
        await db.SaveChangesAsync();
        return scenario;
    }

    public async Task<List<ScenarioEntity>> GetAllAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.Scenarios.AsNoTracking().OrderBy(s => s.Id).ToListAsync();
    }

    public async Task ClearAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        await db.Scenarios.ExecuteDeleteAsync();
    }

    /// <summary>
    /// Returns the scenario for the next request of a system and counts its use. Scenarios with a limited number
    /// of uses go first, in the order they were added. Then the newest unlimited one, then the default outcome.
    /// </summary>
    public async Task<ScenarioEntity?> TakeAsync(string clientSystem)
    {
        await using var db = await factory.CreateDbContextAsync();
        var matching = db.Scenarios.AsNoTracking().Where(s => s.ClientSystem == null || s.ClientSystem == clientSystem);

        while (await matching.Where(s => s.RemainingUses > 0).OrderBy(s => s.Id).FirstOrDefaultAsync() is { } limited)
        {
            // Another request may have taken the last use in the meantime.
            var taken = await db.Scenarios.Where(s => s.Id == limited.Id && s.RemainingUses > 0)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.RemainingUses, s => s.RemainingUses - 1));
            if (taken == 0) continue;
            await db.Scenarios.Where(s => s.RemainingUses <= 0).ExecuteDeleteAsync();
            return limited;
        }

        return await matching.Where(s => s.RemainingUses == null).OrderByDescending(s => s.Id).FirstOrDefaultAsync()
            ?? (options.DefaultOutcome is { } outcome ? new ScenarioEntity { Outcome = outcome } : null);
    }
}
