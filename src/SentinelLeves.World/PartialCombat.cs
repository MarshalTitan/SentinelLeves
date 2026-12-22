namespace SentinelLeves;

// Combat assistance never promotes a partial route to implemented. Luring,
// revealing, weakening and escorting can require keeping a target alive.
internal static class PartialCombat
{
    internal static bool Supported(uint category, uint rule, int cost) =>
        category switch
        {
            1 => cost is 1 or 10 && rule is 1 or 2 or 3 or 8,
            >= 13 and <= 15 => cost == 1 && rule is 1 or 3,
            _ => false
        };

    internal static bool MayEngage(bool approved, bool manual, ushort journalId,
        ushort routeId, uint territory, uint routeTerritory, int enemyCount) =>
        approved && !manual && journalId != 0 && journalId == routeId && territory != 0
        && territory == routeTerritory && enemyCount > 0;
}
