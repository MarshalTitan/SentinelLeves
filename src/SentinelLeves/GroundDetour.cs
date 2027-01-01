using System;
using System.Collections.Generic;
using System.Numerics;
using SentinelCore.Navigation;

namespace SentinelLeves;

// A search belongs to one blocked approach. Keep the failed direction while we
// are still at the obstruction so the next attempt uses a different side.
internal sealed class GroundDetour
{
    private readonly Vector3 forward;
    private readonly Vector3 origin;
    private int index;
    private Vector3 via;
    private List<Vector3>? outward;
    public bool Exhausted => index >= 6;
    public bool Returning => outward != null;
    public Vector3 Via => via;
    public bool Near(Vector3 from) => Vector3.DistanceSquared(origin, from) <= 4f;

    public GroundDetour(Vector3 from, Vector3 to, List<Vector3> path)
    {
        origin = from;
        // Look ahead along the failed path. Its first bend may lead away
        // from the bearing to the final objective.
        float nearest = float.PositiveInfinity;
        int next = 0;
        for (int i = 1; i < path.Count; i++)
        {
            var edge = path[i] - path[i - 1];
            float t = Math.Clamp(Vector3.Dot(from - path[i - 1], edge) / Math.Max(0.000001f, edge.LengthSquared()), 0, 1);
            float distance = Vector3.DistanceSquared(from, path[i - 1] + t * edge);
            if (distance < nearest)
            {
                nearest = distance;
                next = i;
            }
        }
        while (next < path.Count && Navigation.Horizontal(path[next], from) < 2f) next++;
        var heading = (next < path.Count ? path[next] : to) - from;
        forward = Vector3.Normalize(new Vector3(heading.X, 0, heading.Z));
    }

    // One projection per tick. Back away slightly before turning the corner.
    public bool TrySide(MtrNavigation provider, Vector3 from)
    {
        outward = null;
        if (Exhausted) return false;
        int candidate = index++;
        float offset = (6f + 4f * (candidate / 2)) * (candidate % 2 == 0 ? 1 : -1);
        var side = new Vector3(-forward.Z, 0, forward.X);
        var aim = from - forward * 2.5f + side * offset;
        if (provider.NearestReachable(aim, 2f, 3f) is not { } point ||
            !Navigation.Valid(point) || MathF.Abs(point.Y - from.Y) > 3f ||
            Navigation.Horizontal(aim, point) > 2f) return false;
        via = point;
        return true;
    }

    public bool AcceptOutward(Vector3 from, List<Vector3>? path)
    {
        if (path == null || !Navigation.CompletePath(path, via) || Vector3.DistanceSquared(path[^1], via) > 0.25f ||
            !Clear(from, path, returning: false)) return false;
        outward = path;
        via = path[^1]; // Start the next calculation exactly where the first ends.
        return true;
    }

    public List<Vector3>? Join(List<Vector3>? path, Vector3 goal)
    {
        var first = outward;
        outward = null;
        if (first == null || path == null || !Navigation.CompletePath(path, goal) ||
            first.Count + path.Count > 32768 || !Clear(via, path, returning: true)) return null;
        if (path[0] == via) path.RemoveAt(0);
        first.AddRange(path);
        return first;
    }

    private bool Clear(Vector3 start, List<Vector3> path, bool returning)
    {
        var center = origin + forward * 2.5f;
        float length = 0;
        foreach (var end in path)
        {
            // Inspect complete segments, even when MTR omits intermediate nodes.
            if (Crosses(start, end, center, 1.8f) || (returning && Crosses(start, end, origin, 2f)))
                return false;
            length += Vector3.Distance(start, end);
            start = end;
        }
        return returning || length <= 30f;
    }

    private static bool Crosses(Vector3 a, Vector3 b, Vector3 center, float radius)
    {
        var edge = new Vector2(b.X - a.X, b.Z - a.Z);
        var relative = new Vector2(center.X - a.X, center.Z - a.Z);
        float t = Math.Clamp(Vector2.Dot(relative, edge) / Math.Max(0.000001f, edge.LengthSquared()), 0, 1);
        return (relative - t * edge).LengthSquared() < radius * radius;
    }
}
