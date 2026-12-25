using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using SentinelCore.Navigation;

namespace SentinelLeves;

// One caller for local and worldwide routes. A projected point is only a
// candidate. Require a complete path to its elevation before taking control.
internal sealed class Navigation(MtrNavigation provider, Func<uint> territory)
{
    private Task<List<Vector3>>? query;
    private CancellationTokenSource? cancellation;
    private Vector3? lastWaypoint;
    private Vector3 destination;
    private Vector3 progressPosition;
    private long lastProgress;
    private bool currentFlight;
    private int failures;
    private long retryAt;
    private uint zone;
    public bool LastFailureWasPath { get; private set; }
    public string Detail { get; private set; } = "MappingTheRealm idle";
    internal MtrNavigation Provider => provider;

    public void Tick()
    {
        provider.Tick();
        var current = territory();
        if (zone != current)
        {
            zone = current;
            Reset();
        }
        if (query != null && !Ready())
            DisposeQuery();
    }

    public bool Ready() => provider.IsReady && !provider.Blocked;
    public Vector3? Floor(Vector3 near) => provider.Floor(near, false, 2f);
    public Vector3? Project(Vector3 near, float searchRadius, float height)
        => provider.NearestReachable(near, searchRadius, height);

    public Step Move(Vector3 from, Vector3 to, bool flight)
    {
        LastFailureWasPath = false;
        if (!Valid(from) || !Valid(to))
            return Block("Navigation destination is unavailable.");
        if (!Ready()) return Wait(provider.Status);
        if (currentFlight != flight || Vector3.DistanceSquared(destination, to) > 4f)
        {
            Reset();
            destination = to;
            currentFlight = flight;
        }
        var now = Environment.TickCount64;
        if (lastWaypoint.HasValue)
        {
            if (!provider.Owns)
            {
                lastWaypoint = null;
                return Failed("Route stopped before the required arrival.");
            }
            if (Vector3.DistanceSquared(from, progressPosition) >= 0.36f)
            {
                progressPosition = from;
                lastProgress = now;
            }
            if (now - lastProgress < 9000)
                return Wait(flight ? "Following the flight path." : "Following the ground path.");
            Stop();
            provider.Report("MovementStalled");
            return Failed("Movement stalled.");
        }
        if (failures >= 3)
        {
            LastFailureWasPath = true;
            return Step.Blocked;
        }
        if (now < retryAt) return Step.Waiting;
        if (query == null)
        {
            if (provider.Busy) return Wait("Waiting for other movement to finish.");
            cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(18));
            query = provider.Calculate(from, to, flight, cancellation.Token);
            return Wait(flight ? "Calculating a flight path." : "Calculating a ground path.");
        }
        if (!query.IsCompleted && cancellation?.IsCancellationRequested != true) return Step.Waiting;
        var path = query.IsCompletedSuccessfully && cancellation?.IsCancellationRequested == false ? query.Result : null;
        DisposeQuery();
        if (!CompletePath(path, to))
            return Failed("MappingTheRealm found no usable route to this elevation.");
        return StartPath(from, path!, flight);
    }

    internal static bool CompletePath(List<Vector3>? path, Vector3 to)
        => Valid(to) && path is { Count: > 0 } && path.TrueForAll(Valid) && Vector3.DistanceSquared(path[^1], to) <= 4f;

    public Step Descend(Vector3 from, Vector3 floor)
    {
        if (!Ready()) return Wait(provider.Status);
        var target = floor - new Vector3(0, 1.2f, 0);
        if (query != null || lastWaypoint != target)
        {
            Stop();
            if (!Valid(target) || provider.Landable(floor) == false)
                return Block("MappingTheRealm could not confirm a safe landing.");
            return StartPath(from, [target], true);
        }
        if (Environment.TickCount64 - lastProgress > 9000)
        {
            Stop();
            provider.Report("LandingFailed");
            return Block("The mount did not touch down at the landing point.");
        }
        return Wait("Descending with normal movement controls.");
    }

    public void Reset()
    {
        Stop();
        failures = 0;
        retryAt = 0;
        LastFailureWasPath = false;
    }

    public void Stop()
    {
        DisposeQuery();
        lastWaypoint = null;
        if (provider.Owns) provider.Stop();
    }

    private Step StartPath(Vector3 from, List<Vector3> path, bool flight)
    {
        if (!provider.Follow(path, flight))
            return provider.Blocked || provider.Busy ? Wait(provider.Status) : Failed("MappingTheRealm declined the route.");
        progressPosition = from;
        lastProgress = Environment.TickCount64;
        lastWaypoint = path[^1];
        return Step.Waiting;
    }

    private Step Wait(string message)
    {
        Detail = message;
        return Step.Waiting;
    }

    private Step Block(string message)
    {
        Detail = message;
        return Step.Blocked;
    }

    private Step Failed(string reason)
    {
        LastFailureWasPath = true;
        Detail = $"{reason} Attempt {++failures} of 3.";
        retryAt = Environment.TickCount64 + 750 * failures;
        if (failures < 3) return Step.Waiting;
        provider.Report("PathFailed");
        if (!currentFlight) provider.Pause();
        return Step.Blocked;
    }

    private void DisposeQuery()
    {
        cancellation?.Cancel();
        cancellation?.Dispose();
        if (query != null)
            _ = query.ContinueWith(t => { _ = t.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        cancellation = null;
        query = null;
    }

    public static bool Valid(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);

    public static float Horizontal(Vector3 a, Vector3 b)
        => Vector2.Distance(new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));
}
