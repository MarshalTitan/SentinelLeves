using System.Numerics;
using SentinelLeves;

internal static class FlightChecks
{
    private sealed class Pilot
    {
        internal FlightState State = new(Enabled: true, CanFly: true, Safe: true,
            InCombat: false, Busy: false, Mounted: false, Airborne: false);
        internal readonly List<FlightAction> Commands = [];
        internal readonly Run Run;

        internal Pilot(float distance = 11, bool sidesAvailable = false, ulong enemyId = 0)
        {
            Run = new Run(distance: distance, enemyId: enemyId);
            if (!sidesAvailable) Run.Mtr.Project = _ => null;
            Run.Nav.ReadFlight = () => State;
            Run.Nav.RequestFlightAction = action =>
            {
                if (State.InCombat || !State.Safe || State.Busy || Run.Mtr.Blocked ||
                    (action == FlightAction.Mount && State.Mounted) ||
                    (action == FlightAction.TakeOff && (!State.Mounted || State.Airborne)) ||
                    (action == FlightAction.Dismount && (!State.Mounted || State.Airborne)))
                    throw new InvalidOperationException($"Unsafe flight action {action}");
                Commands.Add(action);
                return true;
            };
        }

        internal void Start()
        {
            Run.Interrupt();
            Run.Until(() => Commands.Count > 0);
        }
    }

    internal static void Verify(Action<bool, string> check)
    {
        // A walking target should not reset the route each time it moves.
        // Both sides are tried before flight. A valid side route alone never mounts.
        var pilot = new Pilot(38, sidesAvailable: true, enemyId: 123);
        var run = pilot.Run;
        var initialGoal = run.Goal;
        for (int i = 1; i <= 2; i++)
        {
            run.Goal = initialGoal + Vector3.UnitX * (i == 1 ? 4 : 0);
            run.Tick();
            check(run.Mtr.Owns && run.Mtr.Stops == 0, "retain the same moving enemy during approach");
            run.Interrupt();
            run.Until(() => run.Mtr.Owns);
            check(!run.Mtr.FlightModes[i] && run.Mtr.Routes[i].Any(p => p.X != 0) &&
                run.Mtr.Routes[i][^1] == initialGoal && pilot.Commands.Count == 0, "ground detours first");
        }
        pilot.Start();
        run.Goal += Vector3.UnitX * 4;
        check(run.Nav.FlyingAroundObstacle && pilot.Commands.SequenceEqual(new[] { FlightAction.Mount }),
            "mount after both sides fail");
        pilot.State = pilot.State with { Busy = true };
        run.Tick(1000);
        check(pilot.Commands.Count == 1 && run.Mtr.Routes.Count == 3, "wait for the mount animation");
        pilot.State = pilot.State with { Busy = false, Mounted = true };
        run.Until(() => pilot.Commands.Contains(FlightAction.TakeOff));
        check(!run.Mtr.Owns && run.Mtr.Routes.Count == 3, "wait for confirmed flight before moving");
        pilot.State = pilot.State with { Airborne = true };
        run.Until(() => run.Mtr.Owns);
        var above = run.Mtr.Routes[^1][^1];
        check(run.Mtr.FlightModes[^1] && Navigation.Horizontal(above, initialGoal) < 2 &&
            above.Y > initialGoal.Y, "retain the landing while the enemy moves in flight");
        run.Goal = initialGoal;
        run.Position = above;
        run.Mtr.Owns = false;
        run.Until(() => run.Mtr.Owns);
        check(run.Mtr.FlightModes[^1] && run.Mtr.Routes[^1][^1].Y < above.Y &&
            !pilot.Commands.Contains(FlightAction.Dismount), "descend before dismount");
        run.Position = run.Goal;
        run.Mtr.Owns = false;
        pilot.State = pilot.State with { Airborne = false };
        run.Until(() => pilot.Commands.Contains(FlightAction.Dismount));
        pilot.State = pilot.State with { Mounted = false };
        run.Until(() => !run.Nav.FlyingAroundObstacle);
        check(run.LastStep == Step.Waiting && !run.Mtr.Paused && !run.Mtr.Owns &&
            pilot.Commands.Count(c => c == FlightAction.Mount) == 1,
            "hand back to the caller after landing without claiming the objective");
        // If the caller still cannot reach that exact destination, no second flight.
        run.Position -= Vector3.UnitZ * 2;
        run.Mtr.Project = _ => null;
        run.Until(() => run.Mtr.Owns);
        run.Interrupt();
        for (int i = 0; i < 3 && !run.Mtr.Paused; i++)
        {
            run.Until(() => run.Mtr.Owns || run.Mtr.Paused);
            if (run.Mtr.Owns) run.Interrupt();
        }
        check(run.Mtr.Paused && pilot.Commands.Count(c => c == FlightAction.Mount) == 1,
            "same destination cannot cause a remount loop");

        // The shorter ranged approach is below the normal long-trip mount threshold.
        var shortHop = new Pilot();
        shortHop.Start();
        check(shortHop.Run.Mtr.Projections > 0 && shortHop.Commands[0] == FlightAction.Mount,
            "short route without a safe side still allows flight");
        shortHop.Run.Nav.Stop();
        check(!shortHop.Run.Nav.FlyingAroundObstacle && !shortHop.Run.Mtr.Owns, "stop clears pending takeoff");

        var replacement = new Pilot(enemyId: 123);
        replacement.Start();
        replacement.Run.EnemyId = 456;
        replacement.Run.Tick();
        check(!replacement.Run.Nav.FlyingAroundObstacle && replacement.Commands.Count == 1,
            "new enemy at the same position cancels a pending launch");
        replacement.Run.Until(() => replacement.Run.Mtr.Owns);
        check(!replacement.Run.Mtr.FlightModes[^1], "new enemy starts with a ground route");

        var switched = new Run(distance: 38, enemyId: 123);
        switched.Interrupt();
        switched.Until(() => switched.Mtr.Owns);
        switched.EnemyId = 456;
        switched.Tick();
        check(switched.Mtr.Stops == 1 && !switched.Nav.RoutingAroundObstacle,
            "new enemy cancels the old ground detour");

        foreach (var reason in new[] { "disabled", "locked", "combat", "unsafe", "mesh", "landing",
            "mount policy", "flight policy", "ground preference", "recovery off", "no retries",
            "Hub veto", "Hub veto without optimization", "no dismount", "no mount selected" })
        {
            var p = new Pilot();
            var mtr = p.Run.Mtr;
            switch (reason)
            {
                case "disabled": p.State = p.State with { Enabled = false }; break;
                case "locked": p.State = p.State with { CanFly = false }; break;
                case "combat": p.State = p.State with { InCombat = true }; break;
                case "unsafe": p.State = p.State with { Safe = false }; break;
                case "mesh": mtr.CanFly = false; break;
                case "landing": mtr.FindLanding = _ => null; break;
                case "Hub veto": mtr.Optimization.FlyOverObstacles = false; break;
                case "Hub veto without optimization":
                    mtr.Optimization.Enabled = false;
                    mtr.Optimization.FlyOverObstacles = false;
                    break;
                case "no dismount": mtr.TravelPreferences.LandAndDismount = false; break;
                case "no mount selected": mtr.TravelPreferences.UseMountRoulette = false; break;
                case "mount policy": mtr.TravelPreferences.UseMount = false; break;
                case "flight policy": mtr.TravelPreferences.UseFlight = false; break;
                case "ground preference": mtr.Optimization.PreferFlight = false; break;
                case "recovery off": mtr.TravelPreferences.AutomaticRecovery = false; break;
                case "no retries": mtr.TravelPreferences.MaxRetries = 0; break;
            }
            p.Run.Interrupt();
            p.Run.Until(() => mtr.Paused);
            check(p.Commands.Count == 0 && mtr.Routes.Count == 1, "no fallback flight when " + reason);
        }

        var timeout = new Pilot();
        timeout.Start();
        timeout.Run.Tick(90_000);
        timeout.Run.Until(() => timeout.Run.Mtr.Paused);
        check(timeout.Commands.Count == 1 && !timeout.Run.Nav.FlyingAroundObstacle,
            "a timed-out mount cannot restart the escape");

        var combat = new Pilot();
        combat.Start();
        combat.State = combat.State with { InCombat = true, Mounted = true };
        combat.Run.Tick();
        check(combat.Run.Mtr.Paused && combat.Commands.Count == 1, "combat interrupts launch");

        var partial = new Pilot();
        partial.Start();
        partial.State = partial.State with { Mounted = true, Airborne = true };
        partial.Run.Mtr.Path = (from, _, _) => Task.FromResult<List<Vector3>>([from]);
        partial.Run.Until(() => partial.Run.Mtr.Paused);
        check(!partial.Run.Mtr.FlightModes.Any(fly => fly), "reject a partial flight path");

        var changed = new Pilot();
        changed.Start();
        changed.State = changed.State with { Mounted = true, Airborne = true };
        changed.Run.Until(() => changed.Run.Mtr.Owns);
        changed.Run.Position = changed.Run.Mtr.Routes[^1][^1];
        changed.Run.Mtr.Owns = false;
        changed.Run.Mtr.FindLanding = _ => null;
        changed.Run.Until(() => changed.Run.Mtr.Paused);
        check(changed.Run.Mtr.Routes.Count == 2 && !changed.Commands.Contains(FlightAction.Dismount),
            "reject a landing that became unsafe in transit");

        var canceled = new Pilot();
        canceled.State = canceled.State with { Mounted = true };
        canceled.Start();
        check(canceled.Commands[0] == FlightAction.TakeOff, "use existing mount");
        canceled.State = canceled.State with { Airborne = true };
        var pending = new TaskCompletionSource<List<Vector3>>();
        CancellationToken token = default;
        canceled.Run.Mtr.Path = (_, _, t) => { token = t; return pending.Task; };
        canceled.Run.Until(() => token.CanBeCanceled);
        canceled.Run.Nav.Stop();
        pending.SetResult([Vector3.Zero, canceled.Run.Mtr.Queries[^1].To]);
        check(token.IsCancellationRequested && !canceled.Run.Nav.FlyingAroundObstacle &&
            canceled.Run.Mtr.Routes.Count == 1, "discard a late flight calculation after cancellation");
    }
}
