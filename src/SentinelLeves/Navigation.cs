using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using SentinelCore.Navigation;

namespace SentinelLeves;

// One caller for local and worldwide routes. A projected point is only a
// candidate. Require a complete path to its elevation before taking control.
internal sealed partial class Navigation(MtrNavigation provider, Func<uint> territory, Func<long>? clock = null)
{
    private Task<List<Vector3>>? query;
    private CancellationTokenSource? cancellation;
    private long Now => clock?.Invoke() ?? Environment.TickCount64;
    private Vector3? lastWaypoint;
    private List<Vector3>? groundPath;
    private GroundDetour? detour;
    private long searchStarted;
    private int detoursSent;
    private bool allowFlightRecovery;
    private ulong enemy;
    internal bool RoutingAroundObstacle => detour != null || FlyingAroundObstacle;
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
        {
            DisposeQuery();
            detour = null;
        }
    }

    public bool Ready() => provider.IsReady && !provider.Blocked;
    public Vector3? Floor(Vector3 near) => provider.Floor(near, false, 2f);
    public Vector3? Project(Vector3 near, float searchRadius, float height)
        => provider.NearestReachable(near, searchRadius, height);

    public Step Move(Vector3 from, Vector3 to, bool flight, bool allowDetour = true, ulong enemyId = 0)
    {
        LastFailureWasPath = false;
        if (!Valid(from) || !Valid(to))
            return Block("Navigation destination is unavailable.");
        if (!Ready()) return Wait(provider.Status);
        // A walking enemy can move several yalms while the player is stuck.
        // Keep one approach for that enemy until it ends or the enemy leaves
        // the area. Re-evaluate attack range from the live actor every tick.
        if (enemyId != 0 && enemy == enemyId && !flight && !currentFlight)
        {
            float shift = Vector3.DistanceSquared(destination, to);
            bool reached = lastWaypoint is { } point && Vector3.DistanceSquared(from, point) <= 1f;
            if (FlyingAroundObstacle || (!reached && shift <= 64f &&
                (RoutingAroundObstacle || lastWaypoint != null || query != null || failures > 0)))
                to = destination;
        }
        if (enemyId != enemy || currentFlight != flight || Vector3.DistanceSquared(destination, to) > 4f ||
            (!allowDetour && RoutingAroundObstacle))
        {
            Reset();
            enemy = enemyId;
            currentFlight = flight;
        }
        if (lastWaypoint == null && query == null && !RoutingAroundObstacle) destination = to;
        allowFlightRecovery = !flight && allowDetour;
        if (FlyingAroundObstacle) return ContinueFlight(from);
        var now = Now;
        if (lastWaypoint.HasValue)
        {
            if (!provider.Owns)
            {
                return Interrupted(from, to, allowDetour, "Route stopped short.");
            }
            if (flight ? Vector3.DistanceSquared(from, progressPosition) >= 0.36f :
                Horizontal(from, progressPosition) >= 0.6f)
            {
                progressPosition = from;
                lastProgress = now;
            }
            if (now - lastProgress < 9000)
                return Wait(detour != null ? "Following a ground detour." :
                    flight ? "Following the flight path." : "Following the ground path.");
            provider.Report("MovementStalled");
            provider.Stop();
            return Interrupted(from, to, allowDetour, "Movement stalled.");
        }
        if (failures >= 3)
        {
            LastFailureWasPath = true;
            return Step.Blocked;
        }
        if (now < retryAt) return Step.Waiting;
        if (detour != null)
            return PlanDetour(detour, from, to, now);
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

    // Follow can end early with a fault, long before our local stall timer.
    // Replan from the current position, never replay the failed waypoint list.
    private Step Interrupted(Vector3 from, Vector3 to, bool allowDetour, string reason)
    {
        lastWaypoint = null;
        var path = groundPath;
        groundPath = null;
        if (!allowDetour || currentFlight || path == null || Horizontal(from, to) < 5f)
        {
            detour = null;
            return Failed(reason);
        }
        if (failures >= 2 || !CanDetour()) return BeginHop();
        if (detour == null || !detour.Near(from)) detour = new GroundDetour(from, to, path);
        searchStarted = Now;
        provider.Report("GroundDetourSearch");
        return Failed(reason + " Checking a route around the obstruction.");
    }

    // Apply Hub's recovery limits to fresh ground calculations. Follow itself
    // stays non-replayable and retains Core's normal ownership checks.
    private bool CanDetour() => TravelPolicy.CanReplay(provider.Optimization, provider.TravelPreferences,
        replayable: true, stalled: true, retries: detoursSent);

    private Step PlanDetour(GroundDetour search, Vector3 from, Vector3 to, long now)
    {
        if (!search.Near(from)) return PauseRoute("Position changed during route planning.");
        if (!CanDetour() || now - searchStarted > 18000) return BeginHop();
        if (provider.Busy) return Wait("Waiting for other movement to finish.");
        if (query == null)
        {
            if (search.Exhausted) return BeginHop();
            if (search.TrySide(provider, from))
            {
                cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(18));
                query = provider.Calculate(from, search.Via, false, cancellation.Token);
            }
            return Wait("Checking a side route around the obstruction.");
        }
        if (!query.IsCompleted && cancellation?.IsCancellationRequested != true) return Step.Waiting;
        var leg = query.IsCompletedSuccessfully && cancellation?.IsCancellationRequested == false ? query.Result : null;
        DisposeQuery();
        if (!search.Returning)
        {
            if (search.AcceptOutward(from, leg))
            {
                // Both IPC calls start on the framework thread, on separate ticks.
                cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(18));
                query = provider.Calculate(search.Via, to, false, cancellation.Token);
            }
            return Wait("Checking the path back to the objective.");
        }
        var path = search.Join(leg, to);
        if (path == null) return Wait("Trying another way around the obstruction.");
        return StartPath(from, path, false);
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
        if (Now - lastProgress > 9000)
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
        detoursSent = 0;
        enemy = 0;
        flightTried = false;
        retryAt = 0;
        LastFailureWasPath = false;
    }

    public void Stop()
    {
        DisposeQuery();
        lastWaypoint = null;
        groundPath = null;
        detour = null;
        hop = null;
        if (provider.Owns) provider.Stop();
    }

    private Step StartPath(Vector3 from, List<Vector3> path, bool flight)
    {
        if (!provider.Follow(path, flight))
            return provider.Blocked || provider.Busy ? Wait(provider.Status) : Failed("MappingTheRealm declined the route.");
        progressPosition = from;
        lastProgress = Now;
        lastWaypoint = path[^1];
        groundPath = flight ? null : path;
        if (detour != null)
        {
            detoursSent++;
            Detail = "Following a ground detour.";
            provider.Report("GroundDetourStarted");
        }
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
        retryAt = Now + 750 * failures;
        if (failures < 3) return Step.Waiting;
        provider.Report("PathFailed");
        if (!currentFlight) return BeginHop();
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
