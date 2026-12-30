namespace SentinelLeves;

// This recovery is only for pulling the bait source on Don't Forget to Cry.
// An armed auto-attack toggle is not evidence of a hit. Let normal shots
// land first, and stop intervening as soon as combat or damage is observed.
internal sealed class BaitPullRecovery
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

    internal static bool IsBaitSource(LeveRoute route, ushort active, uint nameId,
        int bottles, bool waitingForSpawn) =>
        route.Id == 645 && route.Id == active && bottles == 0 && !waitingForSpawn &&
        route.Objective is { BaitItem: > 0, BaitSource: > 0 } field &&
        nameId == field.BaitSource && nameId != field.FinalEnemy && LeveRules.OnRoster(route, nameId);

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
