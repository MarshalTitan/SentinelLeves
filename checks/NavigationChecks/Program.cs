using System.Numerics;
using SentinelCore.Navigation;
using SentinelLeves;

int checks = 0;
void Check(bool valid, string label)
{
    if (!valid) throw new InvalidOperationException(label);
    checks++;
}

// An accepted 42y ground route fails while stationary, well before the watchdog.
var run = new Run();
var mtr = run.Mtr;
Check(mtr.Routes.Single().SequenceEqual(new[] { Vector3.Zero, run.Goal }), "direct first");
for (int i = 1; i <= 2; i++)
{
    run.Interrupt();
    run.Until(() => mtr.Owns);
    Vector3[] path = mtr.Routes[i];
    Check(path[^1] == run.Goal, "retain original objective");
    Check(path.Any(p => Math.Abs(p.X) > 2), "move sideways");
    var via = mtr.Queries[^2].To;
    Check(path.Contains(via) && mtr.Queries[^1] == (via, run.Goal), "both legs calculated before following");
}
Check(mtr.Routes[1].First(p => p.X != 0).X * mtr.Routes[2].First(p => p.X != 0).X < 0, "switch sides");
run.Interrupt();
run.Until(() => mtr.Paused);
Check(mtr.Routes.Count == 3, "bounded retries");
Check(run.Nav.LastFailureWasPath && run.Nav.Detail.Contains("Resume"), "actionable pause reason");

var stall = new Run();
stall.Tick(8900);
Check(stall.Mtr.Stops == 0, "do not stop early");
stall.Tick(200);
stall.Until(() => stall.Mtr.Routes.Count == 2);
Check(stall.Mtr.Stops == 1 && stall.Mtr.Routes[1].Any(p => p.X != 0), "watchdog takes a detour");

var blocked = new Run();
blocked.Interrupt();
blocked.Mtr.OtherMovement = true;
for (int i = 0; i < 10; i++) blocked.Tick();
Check(blocked.Mtr.Queries.Count == 1 && blocked.Mtr.Stops == 0, "wait for foreign movement");
blocked.Mtr.OtherMovement = false;
blocked.Until(() => blocked.Mtr.Owns);
Check(blocked.Mtr.Routes.Count == 2, "recover when free");

var oneSide = new Run();
oneSide.Interrupt();
int blockedSign = 0;
oneSide.Mtr.Project = p =>
{
    if (blockedSign == 0) blockedSign = Math.Sign(p.X);
    return Math.Sign(p.X) == blockedSign ? null : p;
};
oneSide.Until(() => oneSide.Mtr.Owns);
Check(oneSide.Mtr.Routes[1].Any(p => p.X * blockedSign < 0), "use alternate side when floor unavailable");

// Never follow a partial path or accept a second leg back through the obstruction.
foreach (string fault in new[] { "missing floor", "wrong height", "partial first", "partial second",
    "nonfinite", "backtrack", "crossing", "fault" })
{
    var bad = new Run();
    bad.Interrupt();
    if (fault == "missing floor") bad.Mtr.Project = _ => null;
    if (fault == "wrong height") bad.Mtr.Project = p => p + Vector3.UnitY * 8;
    bad.Mtr.Path = (a, b, _) => fault switch
    {
        "partial first" when b != bad.Goal => Task.FromResult<List<Vector3>>([a]),
        "partial second" when b == bad.Goal => Task.FromResult<List<Vector3>>([a]),
        "nonfinite" => Task.FromResult<List<Vector3>>([a, new(float.NaN), b]),
        "backtrack" when b == bad.Goal => Task.FromResult<List<Vector3>>([a, Vector3.Zero, b]),
        "crossing" when b == bad.Goal => Task.FromResult<List<Vector3>>([a, Vector3.UnitZ * 5 - a, b]),
        "fault" => Task.FromException<List<Vector3>>(new InvalidOperationException()),
        _ => Task.FromResult<List<Vector3>>([a, b])
    };
    bad.Until(() => bad.Mtr.Paused);
    Check(bad.Mtr.Projections is > 0 and <= 6 && bad.Mtr.Routes.Count == 1, fault);
}

foreach (string change in new[] { "stop", "pause", "zone", "objective", "timeout" })
{
    var waiting = new Run();
    waiting.Interrupt();
    var pending = new TaskCompletionSource<List<Vector3>>();
    CancellationToken token = default;
    waiting.Mtr.Path = (_, _, t) => { token = t; return pending.Task; };
    waiting.Until(() => token.CanBeCanceled);
    waiting.Mtr.Path = (a, b, _) => Task.FromResult<List<Vector3>>([a, b]);
    switch (change)
    {
        case "stop": waiting.Nav.Stop(); break;
        case "pause": waiting.Mtr.Paused = true; waiting.Nav.Tick(); break;
        case "zone": waiting.Zone++; waiting.Nav.Tick(); break;
        case "objective": waiting.Goal = new(30, 0, 0); waiting.Tick(); break;
        case "timeout": waiting.Tick(18_001); break;
    }
    Check(token.IsCancellationRequested, $"cancel query on {change}");
    pending.SetResult([Vector3.Zero, waiting.Mtr.Queries[1].To]);
    if (change is "pause" or "timeout")
    {
        waiting.Tick();
        Check(waiting.Mtr.Paused && waiting.Mtr.Routes.Count == 1, $"stay paused on {change}");
    }
    else
    {
        waiting.Until(() => waiting.Mtr.Owns);
        Check(waiting.Mtr.Routes[1].SequenceEqual(new[] { Vector3.Zero, waiting.Goal }),
            $"ignore stale path on {change}");
    }
}

foreach (string option in new[] { "automatic", "max", "path", "stuck", "caller" })
{
    var skip = new Run();
    switch (option)
    {
        case "automatic": skip.Mtr.TravelPreferences.AutomaticRecovery = false; break;
        case "max": skip.Mtr.TravelPreferences.MaxRetries = 0; break;
        case "path": skip.Mtr.Optimization.PathRecovery = false; break;
        case "stuck": skip.Mtr.Optimization.StuckRecovery = false; break;
        case "caller": skip.AllowDetour = false; break;
    }
    for (int i = 0; i < 4 && !skip.Mtr.Paused; i++)
    {
        skip.Interrupt();
        skip.Until(() => skip.Mtr.Owns || skip.Mtr.Paused);
    }
    Check(skip.Mtr.Paused && skip.Mtr.Projections == 0, $"respect opt-out {option}");
}

// A different patch of ground can be blocked further along an otherwise valid route.
var progress = new Run();
progress.Position = new(0, 1, 13);
progress.Interrupt();
progress.Until(() => progress.Mtr.Owns);
var turn = progress.Mtr.Queries[^2];
Check(turn.From == progress.Position && turn.To.Z < progress.Position.Z, "start at failure position, back away");
progress.Position = turn.To;
progress.Tick(8100);
progress.Position = new Vector3(turn.To.X, 0, 25);
progress.Tick(8100);
Check(progress.Mtr.Owns && progress.Mtr.Stops == 0, "progress along detour resets stall timer");
progress.Nav.Stop();
Check(!progress.Nav.RoutingAroundObstacle && !progress.Mtr.Owns, "clear detour on arrival");

var budget = new Run();
budget.Mtr.TravelPreferences.MaxRetries = 1;
budget.Interrupt();
budget.Until(() => budget.Mtr.Owns);
budget.Interrupt();
Check(budget.Mtr.Paused && budget.Mtr.Routes.Count == 2, "honour one retry");

var air = new Run(true);
air.Interrupt();
air.Until(() => air.Mtr.Owns);
Check(air.Mtr.Projections == 0 && air.Mtr.Routes.Count == 2, "flight retry stays airborne");
FlightChecks.Verify(Check);
Console.WriteLine($"Navigation recovery checks passed: {checks}");

internal sealed class Run
{
    private long now = 1_000_000;
    private readonly bool flight;
    internal uint Zone = 147;
    internal ulong EnemyId;
    internal Vector3 Position = Vector3.Zero;
    internal Vector3 Goal;
    internal Step LastStep { get; private set; }
    internal bool AllowDetour = true;
    internal MtrNavigation Mtr { get; } = new();
    internal Navigation Nav { get; }

    internal Run(bool flight = false, float distance = 42, ulong enemyId = 0)
    {
        this.flight = flight;
        EnemyId = enemyId;
        Goal = new(0, 0, distance);
        Nav = new Navigation(Mtr, () => Zone, () => now);
        Until(() => Mtr.Owns);
    }

    internal void Tick(int elapsed = 250)
    {
        now += elapsed;
        Nav.Tick();
        LastStep = Nav.Move(Position, Goal, flight, AllowDetour, enemyId: EnemyId);
    }

    internal void Interrupt()
    {
        Mtr.Owns = false;
        Mtr.Error = "Failed";
        Tick(1400);
    }

    internal void Until(Func<bool> done)
    {
        for (int i = 0; i < 100 && !done(); i++) Tick();
        if (!done()) throw new InvalidOperationException($"Navigation did not settle. {Nav.Detail}");
    }
}
