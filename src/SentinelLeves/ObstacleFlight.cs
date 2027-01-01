using System;
using System.Numerics;
using System.Threading;
using SentinelCore.Navigation;

namespace SentinelLeves;

internal readonly record struct FlightState(bool Enabled, bool CanFly, bool Safe, bool InCombat,
    bool Busy, bool Mounted, bool Airborne);

internal enum FlightAction { Mount, TakeOff, Dismount }

// A single fallback for an exhausted ground approach. Keep the original
// destination and flight state separate from normal long-distance travel.
internal sealed partial class Navigation
{
    internal Func<FlightState>? ReadFlight { get; set; }
    internal Func<FlightAction, bool>? RequestFlightAction { get; set; }
    private enum Stage { Prepare, Launch, Cross, Descend, Dismount }
    private sealed class Hop(long now)
    {
        internal Stage Stage;
        internal long Since = now;
        internal long NextAction;
        internal int Attempts;
        internal FlightAction? LastAction;
        internal Vector3 Floor;
        internal bool Followed;
        internal void Enter(Stage stage, long now)
        {
            Stage = stage;
            Since = now;
            Attempts = 0;
            NextAction = 0;
            Followed = false;
        }
    }

    private Hop? hop;
    private bool flightTried;
    internal bool FlyingAroundObstacle => hop != null;

    private string? FlightUnavailable(FlightState actor)
    {
        var travel = Provider.TravelPreferences;
        var policy = Provider.Optimization;
        if (!actor.Enabled) return "Obstacle flight is off.";
        if (actor.InCombat) return "Cannot mount in combat.";
        if (!actor.Safe) return "Cannot mount here.";
        if (!actor.CanFly || !Provider.CanFly) return "Flight is unavailable here.";
        if (!policy.FlyOverObstacles || travel.LandAndDismount == false ||
            (!actor.Mounted && travel.UseMountRoulette == false && travel.MountId is not > 0) ||
            travel.UseFlight == false || travel.UseMount == false || (policy.Enabled && !policy.PreferFlight) ||
            !TravelPolicy.CanReplay(policy, travel, true, true, 0))
            return "Hub movement settings prevent flight recovery.";
        return null;
    }

    private Step BeginHop()
    {
        DisposeQuery();
        detour = null;
        lastWaypoint = null;
        groundPath = null;
        if (flightTried || !allowFlightRecovery || ReadFlight == null || RequestFlightAction == null)
            return PauseRoute("Ground route blocked.");
        if (FlightUnavailable(ReadFlight()) is { } reason) return PauseRoute(reason);
        flightTried = true;
        hop = new Hop(Now);
        Provider.Report("ObstacleFlightRequested");
        return Wait("Ground route blocked. Checking a landing point.");
    }

    internal Step ContinueFlight(Vector3 from)
    {
        LastFailureWasPath = false;
        if (hop is not { } h || ReadFlight == null || RequestFlightAction == null)
            return PauseRoute("Flight controls unavailable.");
        if (!Ready()) return Wait(Provider.Status);
        var actor = ReadFlight();
        var now = Now;
        if (!Valid(from) || !actor.Safe || actor.InCombat) return PauseRoute("Flight interrupted.");
        if ((h.Stage is Stage.Prepare or Stage.Launch) && FlightUnavailable(actor) is { } reason)
            return PauseRoute(reason);
        long elapsed = now - h.Since;
        if (elapsed > (h.Stage == Stage.Cross ? 45000 : 12000))
            return PauseRoute($"Obstacle flight timed out ({h.Stage}).");
        if (actor.Busy) return Wait("Waiting for the mount animation.");
        if (!Provider.Owns && Provider.Busy) return Wait("Waiting for movement control.");

        if (h.Stage == Stage.Prepare)
        {
            if (Provider.Landing(destination, 2f) is not { } floor ||
                !Valid(floor) || Vector3.DistanceSquared(floor, destination) > 4f)
                return PauseRoute("No verified landing near the objective.");
            h.Floor = floor;
            h.Enter(Stage.Launch, now);
        }
        if (h.Stage == Stage.Launch)
        {
            if (!actor.Airborne)
            {
                if (!actor.Mounted)
                    return Request(h, FlightAction.Mount, 2, 3000, "Mounting to fly over the obstacle.");
                return Request(h, FlightAction.TakeOff, 10, 400, "Taking off to clear the obstacle.");
            }
            h.Enter(Stage.Cross, now);
            Provider.Report("ObstacleAirborne");
        }
        if (h.Stage == Stage.Cross)
        {
            if (!actor.Airborne)
            {
                if (Vector3.DistanceSquared(from, h.Floor) > 9f) return PauseRoute("Landed short of the destination.");
                FinishLeg();
                h.Enter(Stage.Dismount, now);
                return Wait("Checking touchdown.");
            }
            var above = h.Floor + Vector3.UnitY * 7f;
            if (Horizontal(from, h.Floor) <= 1.4f && from.Y >= h.Floor.Y - 0.4f && from.Y <= h.Floor.Y + 10f)
            {
                FinishLeg();
                h.Enter(Stage.Descend, now);
                return Wait("Checking the landing area.");
            }
            if (h.Followed)
            {
                if (!Provider.Owns) return PauseRoute("Flight stopped short of the landing.");
                return Wait("Flying over the obstruction.");
            }
            if (query == null)
            {
                cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                query = Provider.Calculate(from, above, true, cancellation.Token);
                return Wait("Checking the flight path.");
            }
            if (!query.IsCompleted && cancellation?.IsCancellationRequested != true) return Step.Waiting;
            var path = query.IsCompletedSuccessfully && cancellation?.IsCancellationRequested == false ? query.Result : null;
            DisposeQuery();
            if (path == null || !CompletePath(path, above) || Horizontal(path[^1], h.Floor) > 1.4f)
                return PauseRoute("No complete flight path to the landing.");
            if (!Provider.Follow(path, true)) return PauseRoute("Flight route declined.");
            h.Followed = true;
            Provider.Report("ObstacleFlightStarted");
            return Wait("Flying over the obstruction.");
        }
        if (h.Stage == Stage.Descend)
        {
            if (actor.Airborne)
            {
                if (Horizontal(from, h.Floor) > 1.6f || Provider.Landable(h.Floor) != true)
                    return PauseRoute("Landing area no longer safe.");
                if (!h.Followed)
                {
                    // Use the same vertical touchdown as normal Leves flight. Only
                    // attempt it directly over the verified floor, after StopAsync.
                    if (!Provider.Follow([h.Floor - Vector3.UnitY * 1.2f], true))
                        return PauseRoute("Landing request declined.");
                    h.Followed = true;
                }
                return Wait("Landing after the obstacle.");
            }
            FinishLeg();
            h.Enter(Stage.Dismount, now);
            return Wait("Checking touchdown.");
        }
        if (actor.Airborne || Vector3.DistanceSquared(from, h.Floor) > 9f)
            return PauseRoute("Touchdown could not be verified.");
        if (actor.Mounted)
            return Request(h, FlightAction.Dismount, 2, 1500, "Dismounting after landing.");

        hop = null;
        failures = 0;
        retryAt = 0;
        Provider.Report("ObstacleFlightLanded");
        // Only the caller may confirm enemy range, gathering, interaction or arrival.
        return Wait("Landed. Rechecking the objective.");
    }

    private Step Request(Hop h, FlightAction action, int limit, long delay, string message)
    {
        if (h.LastAction != action)
        {
            h.Attempts = 0;
            h.NextAction = 0;
            h.LastAction = action;
        }
        if (Now < h.NextAction) return Step.Waiting;
        if (h.Attempts >= limit) return PauseRoute($"Could not confirm {action}.");
        h.NextAction = Now + delay;
        h.Attempts++;
        bool accepted = RequestFlightAction!(action);
        Provider.Report(accepted ? "Obstacle" + action : "Obstacle" + action + "Rejected");
        return Wait(accepted ? message : $"Waiting for {action} to become available.");
    }

    private void FinishLeg()
    {
        DisposeQuery();
        if (Provider.Owns) Provider.Stop();
    }

    private Step PauseRoute(string reason)
    {
        Stop();
        failures = 3;
        LastFailureWasPath = true;
        Detail = reason + " Move clear, then select Resume.";
        Provider.Report("GroundRouteBlocked");
        Provider.Pause();
        return Step.Blocked;
    }
}
