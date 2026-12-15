// Adapted from Questionable's RotationSolverRebornIpc (https://github.com/PunishXIV/Questionable), AGPL-3.0.

using System;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace Huntsman.Automation.Ipc;

/// <summary>Switches Rotation Solver Reborn between off and "Henched" (run the rotation, leave targeting to us).</summary>
public sealed class RotationSolverIpc(IDalamudPluginInterface pi)
{
    private enum StateCommandType : byte
    {
        Off,
        Auto,
        TargetOnly,
        Manual,
        AutoDuty,
        Henched,
    }

    private readonly ICallGateSubscriber<StateCommandType, object> changeMode =
        pi.GetIpcSubscriber<StateCommandType, object>("RotationSolverReborn.ChangeOperatingMode");

    private readonly ICallGateSubscriber<string, object> test = pi.GetIpcSubscriber<string, object>("RotationSolverReborn.Test");

    public bool IsInstalled => pi.InstalledPlugins.Any(p => p.InternalName == "RotationSolver" && p.IsLoaded);

    public bool IsReady
    {
        get
        {
            if (!IsInstalled)
                return false;
            try
            {
                test.InvokeAction("Huntsman checking that RSR is callable");
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public void Start() => changeMode.InvokeAction(StateCommandType.Henched);

    public void Stop() => changeMode.InvokeAction(StateCommandType.Off);
}
