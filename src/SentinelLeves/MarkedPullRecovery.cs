namespace SentinelLeves;

// Only the full battle workflow supplies this context. Travel defence and
// partial objective assistance never authorize a weaponskill.
internal readonly record struct MarkedPull(LeveRoute Route, uint NameId, int Bottles, bool WaitingForSpawn)
{
    internal bool Matches(ushort active, uint currentNameId)
    {
        if (active == 0 || active != Route.Id || NameId <= 1 || currentNameId != NameId ||
            !LeveRules.OnRoster(Route, NameId))
            return false;

        if (Route.Id == 645 || Route.Objective is { BaitItem: > 0 })
            return Route.Category == 1 &&
                BaitPullRecovery.IsBaitSource(Route, active, NameId, Bottles, WaitingForSpawn);

        // Company rules use a separate numbering scheme. The full route
        // builder normalizes defend/intercept objectives to rule 1.
        if (Route.Category is 13 or 14 or 15) return Route.Rule == 1;
        if (Route.Category != 1) return false;
        return Route.Rule is 1 or 2 or 3 or 8 or 10 ||
            (Route.Rule == 6 && Route.Id == 644 && Route.Objective?.ObjectId == 2001098);
    }
}

// Damage and combat end recovery even if the native toggle stays off.
internal sealed class MarkedPullRecovery
{
    internal const uint SplitShot = 2866;
    private const uint HeatedSplitShot = 7411;
    private const int GraceMs = 3500;
    private const int CheckIntervalMs = 1500;
    private const int EffectWaitMs = 6000;
    private const int MaxChecks = 5;
    private const int MaxAccepted = 2;

    private int checks;
    private int accepted;
    private bool engaged;
    private long nextCheck;
    internal string Detail { get; private set; } = "";

    internal static bool IsShot(uint action) => action is SplitShot or HeatedSplitShot;

    internal void Reset()
    {
        checks = accepted = 0;
        nextCheck = 0;
        engaged = false;
        Detail = "";
    }

    internal void Progress()
    {
        engaged = true;
        Detail = "";
    }

    // Called only after range, target, activity and movement checks.
    internal bool BeginCheck(long now, long noDamageMs, uint actualJob, RunSettings settings,
        bool inCombat, ulong enemy, ulong selected)
    {
        if (inCombat) Progress();
        if (engaged || settings.Manual || settings.UseRotation || actualJob != FieldDecisions.Machinist ||
            LeveRules.NoTarget(enemy) || selected != enemy || noDamageMs < GraceMs || noDamageMs >= 25000 ||
            now < nextCheck || checks >= MaxChecks || accepted >= MaxAccepted)
            return false;

        checks++;
        nextCheck = now + CheckIntervalMs;
        return true;
    }

    internal void Blocked(string reason) => Detail = $"Split Shot check {checks}/{MaxChecks} · {reason}";

    internal void Sent(long now)
    {
        accepted++;
        nextCheck = now + EffectWaitMs;
        Detail = $"Split Shot accepted {accepted}/{MaxAccepted} · waiting for damage";
    }
}
