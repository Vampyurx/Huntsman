// The combat module design (one module per rotation plugin, picked at the start of a fight, targeting done by
// the caller) and the module bodies are adapted from Questionable (https://github.com/PunishXIV/Questionable),
// AGPL-3.0. See THIRD_PARTY_NOTICES.md.

using System;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Huntsman.Automation.Ipc;
using WrathCombo.API;
using WrathCombo.API.Enum;

namespace Huntsman.Automation.Combat;

/// <summary>Which plugin fights for us. Auto picks the first one that is installed.</summary>
public enum CombatPlugin
{
    Auto,
    BossMod,
    WrathCombo,
    RotationSolver,
}

/// <summary>
/// Runs a rotation plugin's autorotation on whatever the player targets. Huntsman picks targets and moves;
/// the module only presses buttons.
/// </summary>
public interface ICombatModule
{
    CombatPlugin Kind { get; }
    string Name { get; }

    /// <summary>The plugin is installed, loaded and answering IPC.</summary>
    bool IsAvailable { get; }

    bool Start();
    void Stop();

    /// <summary>False once the plugin has dropped us (for example Wrath cancelling its lease).</summary>
    bool IsActive { get; }
}

public sealed class BossModModule(BossModIpc ipc, Configuration config, IPluginLog log) : ICombatModule
{
    private readonly Random rng = new();

    public CombatPlugin Kind => CombatPlugin.BossMod;
    public string Name => "BossMod";
    public bool IsAvailable => ipc.IsInstalled && ipc.IsSupported;
    public bool IsActive { get; private set; }

    public bool Start()
    {
        try
        {
            ipc.Start();
            IsActive = true;
            ApplyVariance();
        }
        catch (Exception e)
        {
            log.Warning(e, "Could not start BossMod autorotation");
            IsActive = false;
        }

        return IsActive;
    }

    /// <summary>Rolls this fight's dodge timing from the humanizer ranges.</summary>
    private void ApplyVariance()
    {
        try
        {
            if (!config.HumanizerEnabled || !config.VaryDodging)
            {
                ipc.ClearMovementVariance();
                return;
            }

            int Roll(int a, int b) => rng.Next(Math.Min(a, b), Math.Max(a, b) + 1);
            var move = Roll(config.MoveDelayMin, config.MoveDelayMax);
            var dodge = Roll(config.DodgeDelayMin, config.DodgeDelayMax);
            var cushion = Roll(config.CushionMin, config.CushionMax);
            if (!ipc.SetMovementVariance(move, dodge, cushion))
                log.Warning("BossMod did not accept the dodge timing (older BossMod?).");
        }
        catch (Exception e)
        {
            log.Warning(e, "Could not set BossMod dodge timing");
        }
    }

    public void Stop()
    {
        try
        {
            if (IsActive)
                ipc.Stop();
        }
        catch (Exception e)
        {
            log.Warning(e, "Could not stop BossMod autorotation");
        }

        IsActive = false;
    }
}

public sealed class RotationSolverModule(RotationSolverIpc ipc, IPluginLog log) : ICombatModule
{
    public CombatPlugin Kind => CombatPlugin.RotationSolver;
    public string Name => "Rotation Solver Reborn";
    public bool IsAvailable => ipc.IsReady;
    public bool IsActive { get; private set; }

    public bool Start()
    {
        try
        {
            ipc.Start();
            IsActive = true;
        }
        catch (Exception e)
        {
            log.Warning(e, "Could not start Rotation Solver");
            IsActive = false;
        }

        return IsActive;
    }

    public void Stop()
    {
        try
        {
            if (IsActive)
                ipc.Stop();
        }
        catch (Exception e)
        {
            log.Warning(e, "Could not stop Rotation Solver");
        }

        IsActive = false;
    }
}

/// <summary>Wrath Combo, through its lease API: Wrath runs auto-rotation for us until we release the lease.</summary>
public sealed class WrathComboModule : ICombatModule, IDisposable
{
    private const string CallbackPrefix = "Huntsman$Wrath";

    private readonly IDalamudPluginInterface pi;
    private readonly IPluginLog log;
    private readonly Dalamud.Plugin.Ipc.ICallGateProvider<int, string, object> callback;
    private Guid? lease;
    private bool initialized;

    public WrathComboModule(IDalamudPluginInterface pi, IPluginLog log)
    {
        this.pi = pi;
        this.log = log;
        callback = pi.GetIpcProvider<int, string, object>($"{CallbackPrefix}.WrathComboCallback");
        callback.RegisterAction(OnLeaseCancelled);
    }

    public CombatPlugin Kind => CombatPlugin.WrathCombo;
    public string Name => "Wrath Combo";
    public bool IsActive => lease != null;

    public bool IsAvailable
    {
        get
        {
            if (!pi.InstalledPlugins.Any(p => p.InternalName == "WrathCombo" && p.IsLoaded))
                return false;
            try
            {
                EnsureInit();
                WrathIPCWrapper.Test();
                return WrathIPCWrapper.IPCReady();
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public bool Start()
    {
        try
        {
            EnsureInit();
            lease = WrathIPCWrapper.RegisterForLeaseWithCallback("Huntsman", "Huntsman", CallbackPrefix);
            if (lease == null)
            {
                log.Warning("Wrath Combo refused the lease.");
                return false;
            }

            var l = lease.Value;
            if (!Ok(WrathIPCWrapper.SetAutoRotationState(l)) || !Ok(WrathIPCWrapper.SetCurrentJobAutoRotationReady(l)))
            {
                log.Warning("Wrath Combo could not turn on auto-rotation for this job.");
                Stop();
                return false;
            }

            // Same settings Questionable uses: we target, Wrath fights; also fight things that are not yet in combat.
            var settings = new[]
            {
                ("DPSRotationMode", WrathIPCWrapper.SetAutoRotationConfigState(l, AutoRotationConfigOption.DPSRotationMode, DPSRotationMode.Manual)),
                ("HealerRotationMode", WrathIPCWrapper.SetAutoRotationConfigState(l, AutoRotationConfigOption.HealerRotationMode, HealerRotationMode.Lowest_Current)),
                ("HealerAlwaysHardTarget", WrathIPCWrapper.SetAutoRotationConfigState(l, AutoRotationConfigOption.HealerAlwaysHardTarget, false)),
                ("InCombatOnly", WrathIPCWrapper.SetAutoRotationConfigState(l, AutoRotationConfigOption.InCombatOnly, false)),
                ("IncludeNPCs", WrathIPCWrapper.SetAutoRotationConfigState(l, AutoRotationConfigOption.IncludeNPCs, true)),
                ("OnlyAttackInCombat", WrathIPCWrapper.SetAutoRotationConfigState(l, AutoRotationConfigOption.OnlyAttackInCombat, false)),
                ("AutoCleanse", WrathIPCWrapper.SetAutoRotationConfigState(l, AutoRotationConfigOption.AutoCleanse, true)),
                ("DPSAoETargets", WrathIPCWrapper.SetAutoRotationConfigState(l, AutoRotationConfigOption.DPSAoETargets, 3)),
            };
            var failed = settings.Where(s => !Ok(s.Item2)).Select(s => s.Item1).ToList();
            if (failed.Count > 0)
                log.Warning($"Wrath Combo did not accept: {string.Join(", ", failed)}");
            return true;
        }
        catch (Exception e)
        {
            log.Warning(e, "Could not start Wrath Combo");
            lease = null;
            return false;
        }
    }

    public void Stop()
    {
        try
        {
            if (lease != null)
                WrathIPCWrapper.ReleaseControl(lease.Value);
        }
        catch (Exception e)
        {
            log.Warning(e, "Could not release Wrath Combo");
        }
        finally
        {
            lease = null;
        }
    }

    public void Dispose()
    {
        Stop();
        callback.UnregisterAction();
    }

    private void EnsureInit()
    {
        if (initialized)
            return;
        WrathIPCWrapper.Init(pi, WrathIPCWrapper.ErrorType.IPCNotReady | WrathIPCWrapper.ErrorType.Unexpected);
        initialized = true;
    }

    private static bool Ok(SetResult r) => r is SetResult.Okay or SetResult.OkayWorking;

    private void OnLeaseCancelled(int reason, string info)
    {
        log.Warning($"Wrath Combo cancelled our lease: {(CancellationReason)reason} ({info})");
        lease = null;
    }
}
