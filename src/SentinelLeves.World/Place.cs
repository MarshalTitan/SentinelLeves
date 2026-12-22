namespace SentinelLeves;

internal sealed record Place(RoutePoint Point, string Npc, string Zone, string Region, string Expansion)
{
    public override string ToString()
    {
        return $"{Npc} · {Zone} ({Point.Position.X:0}, {Point.Position.Z:0} world)";
    }
}
