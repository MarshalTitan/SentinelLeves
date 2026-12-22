using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc.Exceptions;

namespace SentinelLeves;

internal sealed class Navigation(IDalamudPluginInterface plugin)
{
    private Task<List<Vector3>>? query;

    private CancellationTokenSource? cancellation;

    private Vector3? lastWaypoint;

    private Vector3 destination;

    private Vector3 progressPosition;

    private long lastProgress;

    private bool currentFlight;

    private int failures;

    public bool LastFailureWasPath { get; private set; }

    public string Detail { get; private set; } = "vnavmesh idle";

    public bool Ready()
    {
        return plugin.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady").InvokeFunc();
    }

    private List<Vector3> Waypoints()
    {
        return plugin.GetIpcSubscriber<List<Vector3>>("vnavmesh.Path.ListWaypoints").InvokeFunc();
    }

    public Vector3? Floor(Vector3 near)
    {
        return plugin.GetIpcSubscriber<Vector3, bool, float, Vector3?>("vnavmesh.Query.Mesh.PointOnFloor").InvokeFunc(near, arg2: false, 2f);
    }

    public Vector3? Project(Vector3 near, float searchRadius, float height)
    {
        return plugin.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPointReachable").InvokeFunc(near, searchRadius, height);
    }

    public Step Move(Vector3 from, Vector3 to, bool flight)
    {
        LastFailureWasPath = false;
        if (!Valid(to))
        {
            Detail = "Navigation destination is unavailable.";
            return Step.Blocked;
        }
        if (!Ready())
        {
            Detail = "Waiting for vnavmesh to load the territory.";
            return Step.Waiting;
        }
        if (currentFlight != flight || Vector3.DistanceSquared(destination, to) > 4f)
        {
            Stop();
            destination = to;
            currentFlight = flight;
            failures = 0;
        }
        long tickCount = Environment.TickCount64;
        List<Vector3> list = Waypoints();
        Vector3? vector;
        if (list.Count > 0)
        {
            vector = lastWaypoint;
            if (vector.HasValue)
            {
                if (!(list[list.Count - 1] != lastWaypoint.Value))
                {
                    if (Vector3.DistanceSquared(from, progressPosition) >= 0.36f)
                    {
                        progressPosition = from;
                        lastProgress = tickCount;
                    }
                    if (tickCount - lastProgress < 9000)
                    {
                        Detail = (flight ? "Following the flight path." : "Following the ground path.");
                        return Step.Waiting;
                    }
                    Stop();
                    return Failed("Movement stalled.");
                }
            }
            Detail = "vnavmesh is already moving for another owner.";
            return Step.Blocked;
        }
        vector = lastWaypoint;
        if (vector.HasValue)
        {
            lastWaypoint = null;
            return Failed("Route stopped before the required arrival.");
        }
        if (query == null)
        {
            if (plugin.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress").InvokeFunc())
            {
                Detail = "Another vnavmesh move request is pending.";
                return Step.Blocked;
            }
            cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(18L));
            query = plugin.GetIpcSubscriber<Vector3, Vector3, bool, CancellationToken, Task<List<Vector3>>>("vnavmesh.Nav.PathfindCancelable").InvokeFunc(from, to, flight, cancellation.Token);
            Detail = (flight ? "Calculating a flight path." : "Calculating a ground path.");
            return Step.Waiting;
        }
        if (!query.IsCompleted)
        {
            CancellationTokenSource? cancellationTokenSource = cancellation;
            if (cancellationTokenSource == null || !cancellationTokenSource.IsCancellationRequested)
            {
                return Step.Waiting;
            }
        }
        List<Vector3> list2 = (query.IsCompletedSuccessfully ? query.Result : null);
        _ = query.Exception;
        DisposeQuery();
        if (list2 != null && list2.Count != 0)
        {
            if (Valid(list2[list2.Count - 1]))
            {
                if (!(Vector3.DistanceSquared(list2[list2.Count - 1], to) > 4f))
                {
                    StartPath(from, list2, flight);
                    return Step.Waiting;
                }
            }
        }
        return Failed("vnavmesh found no usable route.");
    }

    public Step Descend(Vector3 from, Vector3 floor)
    {
        Vector3 vector = floor;
        vector.Y = floor.Y - 1.2f;
        Vector3 vector2 = vector;
        if (query != null || lastWaypoint != vector2)
        {
            Stop();
            if (Waypoints().Count > 0)
            {
                Detail = "Another vnavmesh move interrupted the landing.";
                return Step.Blocked;
            }
            int num = 1;
            List<Vector3> list = new List<Vector3>(num);
            CollectionsMarshal.SetCount(list, num);
            CollectionsMarshal.AsSpan(list)[0] = vector2;
            StartPath(from, list, flight: true);
        }
        else
        {
            List<Vector3> list2 = Waypoints();
            if (list2 != null && list2.Count > 0)
            {
                if (list2[list2.Count - 1] != vector2)
                {
                    Detail = "Another vnavmesh move interrupted the landing.";
                    return Step.Blocked;
                }
            }
            if (Environment.TickCount64 - lastProgress > 9000)
            {
                Stop();
                Detail = "The mount did not touch down at the landing point.";
                return Step.Blocked;
            }
        }
        Detail = "Descending with normal movement controls.";
        return Step.Waiting;
    }

    public void Reset()
    {
        Stop();
        failures = 0;
        LastFailureWasPath = false;
    }

    public void Stop()
    {
        DisposeQuery();
        Vector3? vector = lastWaypoint;
        lastWaypoint = null;
        if (!vector.HasValue)
        {
            return;
        }
        try
        {
            List<Vector3> list = Waypoints();
            if (list.Count > 0)
            {
                if (list[list.Count - 1] == vector.Value)
                {
                    plugin.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction();
                }
            }
        }
        catch (IpcError)
        {
        }
    }

    private void StartPath(Vector3 from, List<Vector3> path, bool flight)
    {
        progressPosition = from;
        lastProgress = Environment.TickCount64;
        lastWaypoint = path[path.Count - 1];
        plugin.GetIpcSubscriber<List<Vector3>, bool, object>("vnavmesh.Path.MoveTo").InvokeAction(path, flight);
    }

    private Step Failed(string reason)
    {
        LastFailureWasPath = true;
        Detail = $"{reason} Attempt {++failures} of 3.";
        if (failures < 3)
        {
            return Step.Waiting;
        }
        return Step.Blocked;
    }

    private void DisposeQuery()
    {
        cancellation?.Cancel();
        cancellation?.Dispose();
        Task<List<Vector3>> task = query;
        if (task != null && !task.IsCompleted)
        {
            task.ContinueWith((Task<List<Vector3>> t) => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }
        cancellation = null;
        query = null;
    }

    public static bool Valid(Vector3 p)
    {
        if (float.IsFinite(p.X) && float.IsFinite(p.Y))
        {
            return float.IsFinite(p.Z);
        }
        return false;
    }

    public static float Horizontal(Vector3 a, Vector3 b)
    {
        return Vector2.Distance(new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));
    }
}
