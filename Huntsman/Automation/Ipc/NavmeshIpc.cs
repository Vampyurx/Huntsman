// Adapted from Questionable's NavmeshIpc (https://github.com/PunishXIV/Questionable), AGPL-3.0.

using System;
using System.Linq;
using System.Numerics;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace Huntsman.Automation.Ipc;

/// <summary>Calls into vnavmesh (https://github.com/awgil/ffxiv_navmesh) for pathfinding and movement.</summary>
public sealed class NavmeshIpc(IDalamudPluginInterface pi)
{
    private readonly ICallGateSubscriber<bool> isReady = pi.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady");
    private readonly ICallGateSubscriber<float> buildProgress = pi.GetIpcSubscriber<float>("vnavmesh.Nav.BuildProgress");
    private readonly ICallGateSubscriber<Vector3, bool, bool> moveTo = pi.GetIpcSubscriber<Vector3, bool, bool>("vnavmesh.SimpleMove.PathfindAndMoveTo");
    private readonly ICallGateSubscriber<Vector3, bool, float, bool> moveCloseTo = pi.GetIpcSubscriber<Vector3, bool, float, bool>("vnavmesh.SimpleMove.PathfindAndMoveCloseTo");
    private readonly ICallGateSubscriber<bool> pathfindInProgress = pi.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress");
    private readonly ICallGateSubscriber<bool> pathIsRunning = pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");
    private readonly ICallGateSubscriber<object> pathStop = pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop");
    private readonly ICallGateSubscriber<float, object> setTolerance = pi.GetIpcSubscriber<float, object>("vnavmesh.Path.SetTolerance");
    private readonly ICallGateSubscriber<Vector3, bool, float, Vector3?> pointOnFloor = pi.GetIpcSubscriber<Vector3, bool, float, Vector3?>("vnavmesh.Query.Mesh.PointOnFloor");
    private readonly ICallGateSubscriber<Vector3, float, float, Vector3?> nearestPoint = pi.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPoint");

    public bool IsInstalled => pi.InstalledPlugins.Any(p => p.InternalName == "vnavmesh" && p.IsLoaded);

    /// <summary>True once vnavmesh has a mesh for the current zone.</summary>
    public bool IsReady => Safe(() => isReady.InvokeFunc(), false);

    /// <summary>Mesh build progress, 0 to 100.</summary>
    public int BuildProgress => Safe(() =>
    {
        var p = buildProgress.InvokeFunc();
        return p < 0 ? 100 : (int)(p * 100);
    }, 0);

    public bool IsBusy => Safe(() => pathfindInProgress.InvokeFunc() || pathIsRunning.InvokeFunc(), false);

    public bool MoveTo(Vector3 destination, bool fly)
    {
        Stop();
        Safe(() => { setTolerance.InvokeAction(0.25f); return true; }, false);
        return Safe(() => moveTo.InvokeFunc(destination, fly), false);
    }

    public bool MoveCloseTo(Vector3 destination, bool fly, float range)
    {
        Stop();
        return Safe(() => moveCloseTo.InvokeFunc(destination, fly, range), false);
    }

    public void Stop() => Safe(() => { pathStop.InvokeAction(); return true; }, false);

    /// <summary>The highest walkable point below <paramref name="p"/>, searching <paramref name="halfExtentXz"/> around it.</summary>
    public Vector3? PointOnFloor(Vector3 p, float halfExtentXz = 5f) => Safe(() => pointOnFloor.InvokeFunc(p, false, halfExtentXz), null);

    public Vector3? NearestPoint(Vector3 p, float halfExtentXz, float halfExtentY) => Safe(() => nearestPoint.InvokeFunc(p, halfExtentXz, halfExtentY), null);

    private static T Safe<T>(Func<T> f, T fallback)
    {
        try
        {
            return f();
        }
        catch (Exception)
        {
            return fallback;
        }
    }
}
