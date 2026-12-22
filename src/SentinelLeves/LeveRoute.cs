namespace SentinelLeves;

public sealed record LeveRoute(ushort Id, string Name, uint Rule, RoutePoint Pickup, RoutePoint Start, RoutePoint TurnIn, uint[] EnemyNames)
{
    public uint Category { get; init; } = 1u;

    public FieldObjective? Objective { get; init; }

    public int MaxDifficulty { get; init; } = 4;
}
