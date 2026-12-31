using System;
using System.Numerics;

namespace SentinelLeves;

internal static class FieldDecisions
{
    public const uint Machinist = 31u;

    private const float ShotRange = 25f;

    public static float Gap(Vector3 from, Vector3 to, float radius)
    {
        return MathF.Max(0f, Vector2.Distance(new Vector2(from.X, from.Z), new Vector2(to.X, to.Z)) - 0.5f - MathF.Max(0f, radius));
    }

    public static bool InShotRange(Vector3 from, Vector3 to, float radius, long noDamageMs = 0L)
    {
        if (Gap(from, to, radius) <= ShotLimit(noDamageMs))
        {
            return MathF.Abs(from.Y - to.Y) <= 25f;
        }
        return false;
    }

    public static bool CanAttack(uint job, Vector3 from, Vector3 to, float radius, long noDamageMs = 0L)
    {
        if (job != 31)
        {
            return Vector3.Distance(from, to) <= 2.5f + Math.Clamp(radius, 0f, 3f);
        }
        return InShotRange(from, to, radius, noDamageMs);
    }

    private static float ShotLimit(long noDamageMs)
    {
        if (noDamageMs >= 12000)
        {
            if (noDamageMs >= 18000)
            {
                return 8f;
            }
            return 15f;
        }
        if (noDamageMs >= 6000)
        {
            return 22f;
        }
        return 25f;
    }

    // Prefer a stationary shot from a reachable approach, never a point on
    // the wrong floor or beyond the current no-damage recovery range.
    internal static Vector3 RangedApproach(Vector3 from, Vector3 to, long noDamageMs)
    {
        var delta = from - to;
        delta.Y = 0;
        float distance = ShotLimit(noDamageMs) - 2f;
        return to + (delta.LengthSquared() > distance * distance ? Vector3.Normalize(delta) * distance : delta);
    }

    internal static bool ReadyForFollowup(long now, long next, long pendingDismount, bool busy, bool mounted, bool flying)
        => pendingDismount != 0 && pendingDismount == next && next > now && !busy && !mounted && !flying;

    public static Vector3 LandingAim(Vector3 from, Vector3 to)
    {
        Vector3 vector = from - to;
        vector.Y = 0f;
        Vector3 vector2 = vector;
        if (!(vector2.LengthSquared() <= 576f))
        {
            return to + 24f * Vector3.Normalize(vector2);
        }
        return to + vector2;
    }

    public static int Priority(FieldObjective? field, uint name, bool current, bool attacking, bool nearby, int bottles, bool usingLocation, bool awaitingSpawn)
    {
        if (field is null || field.BaitItem == 0)
        {
            if (!attacking)
            {
                if (!current)
                {
                    if (name != field?.FinalEnemy)
                    {
                        return 3;
                    }
                    return 2;
                }
                return 1;
            }
            return 0;
        }
        if (attacking)
        {
            return 0;
        }
        if (name == field.FinalEnemy)
        {
            return 1;
        }
        if (usingLocation)
        {
            return int.MaxValue;
        }
        if (current && nearby)
        {
            return 2;
        }
        if (nearby)
        {
            return 3;
        }
        if (bottles == 0 && !awaitingSpawn && name == field.BaitSource)
        {
            return 4;
        }
        return int.MaxValue;
    }
}
