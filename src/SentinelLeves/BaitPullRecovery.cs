namespace SentinelLeves;

// Keep the bait and spawn ordering separate from ordinary defeat objectives.
internal static class BaitPullRecovery
{
    internal static bool IsBaitSource(LeveRoute route, ushort active, uint nameId,
        int bottles, bool waitingForSpawn) =>
        route.Id == 645 && route.Id == active && bottles == 0 && !waitingForSpawn &&
        route.Objective is { BaitItem: > 0, BaitSource: > 0 } field &&
        nameId == field.BaitSource && nameId != field.FinalEnemy && LeveRules.OnRoster(route, nameId);
}
