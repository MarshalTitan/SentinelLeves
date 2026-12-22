using System.Collections.Generic;
using System.Numerics;

namespace SentinelLeves;

internal sealed class ParchmentWatch
{
    private readonly HashSet<ulong> alreadyPresent = new HashSet<ulong>();

    private Vector3 center;

    private long? clickedAt;

    public void Begin(long now, Vector3 position, IEnumerable<ulong> enemies)
    {
        clickedAt = now;
        center = position;
        alreadyPresent.Clear();
        alreadyPresent.UnionWith(enemies);
    }

    public bool NewSpawn(long now, ulong id, Vector3 position, bool targetsAnother)
    {
        long? num = clickedAt;
        if (num.HasValue)
        {
            long valueOrDefault = num.GetValueOrDefault();
            long num2 = now - valueOrDefault;
            if (num2 >= 0 && num2 <= 12000 && !targetsAnother && !alreadyPresent.Contains(id))
            {
                return Vector3.DistanceSquared(center, position) <= 144f;
            }
        }
        return false;
    }

    public void Reset()
    {
        clickedAt = null;
        alreadyPresent.Clear();
    }
}
