using System.Numerics;

namespace SentinelCore.Navigation;

// Model an accepted Follow that can end short of arrival without a pause.
internal sealed class MtrNavigation
{
    public bool Owns { get; set; }
    public bool OtherMovement { get; set; }
    public bool Busy => Owns || OtherMovement;
    public bool IsReady { get; set; } = true;
    public bool CanFly { get; set; } = true;
    public bool Blocked => Paused;
    public bool Paused { get; set; }
    public string Status => "Test navigator";
    public string Error { get; set; } = "";
    public MovementPreferences Optimization { get; } = new();
    public MtrPreferences TravelPreferences { get; } = new();
    public List<Vector3[]> Routes { get; } = [];
    public List<bool> FlightModes { get; } = [];
    public List<(Vector3 From, Vector3 To)> Queries { get; } = [];
    public int Projections { get; private set; }
    public int Stops { get; private set; }
    public Func<Vector3, Vector3?> Project { get; set; } = p => p;
    public Func<Vector3, Vector3?> FindLanding { get; set; } = p => p;
    public Func<Vector3, Vector3, CancellationToken, Task<List<Vector3>>> Path { get; set; } =
        (from, to, _) => Task.FromResult<List<Vector3>>([from, to]);

    public void Tick() { }
    public bool Report(string code) => true;
    public bool Pause() => Paused = true;
    public bool Stop() { Stops++; Owns = false; return true; }
    public Vector3? Floor(Vector3 point, bool allowUnreachable, float radius) => point;
    public bool? Landable(Vector3 point) => FindLanding(point) != null;
    public Vector3? Landing(Vector3 point, float radius = 5) => FindLanding(point);
    public Vector3? NearestReachable(Vector3 point, float horizontal, float vertical)
    {
        Projections++;
        return Project(point);
    }

    public Task<List<Vector3>> Calculate(Vector3 from, Vector3 to, bool fly,
        CancellationToken token = default, float tolerance = 0)
    {
        Queries.Add((from, to));
        return Path(from, to, token);
    }

    public bool Follow(IReadOnlyList<Vector3> path, bool fly)
    {
        if (Busy || Blocked || !IsReady) throw new InvalidOperationException("Dispatched while unavailable");
        Routes.Add(path.ToArray());
        FlightModes.Add(fly);
        Error = "";
        return Owns = true;
    }
}

internal sealed class MovementPreferences
{
    public bool Enabled { get; set; } = true;
    public bool PathRecovery { get; set; } = true;
    public bool StuckRecovery { get; set; } = true;
    public bool FlyOverObstacles { get; set; } = true;
    public bool PreferFlight { get; set; } = true;
}

internal sealed class MtrPreferences
{
    public bool AutomaticRecovery { get; set; } = true;
    public bool? LandAndDismount { get; set; }
    public bool? UseMountRoulette { get; set; }
    public uint? MountId { get; set; }
    public bool? UseFlight { get; set; }
    public bool? UseMount { get; set; }
    public int MaxRetries { get; set; } = 2;
}

internal static class TravelPolicy
{
    public static bool CanReplay(MovementPreferences policy, MtrPreferences travel,
        bool replayable, bool stalled, int retries) =>
        replayable && travel.AutomaticRecovery && retries >= 0 && retries < Math.Clamp(travel.MaxRetries, 0, 5) &&
        (!policy.Enabled || (policy.PathRecovery && (!stalled || policy.StuckRecovery)));
}
