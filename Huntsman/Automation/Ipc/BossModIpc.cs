// Adapted from Questionable's BossModIpc (https://github.com/PunishXIV/Questionable), AGPL-3.0.

using System;
using System.IO;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace Huntsman.Automation.Ipc;

/// <summary>
/// Drives BossMod (or BossMod Reborn) autorotation through a preset. The preset leaves targeting to Huntsman
/// and just runs the rotation on whatever is targeted, the same as Questionable's "Overworld" preset.
/// </summary>
public sealed class BossModIpc(IDalamudPluginInterface pi, ICommandManager commands)
{
    private const string PresetName = "Huntsman";

    private readonly ICallGateSubscriber<string, string?> getPreset = pi.GetIpcSubscriber<string, string?>("BossMod.Presets.Get");
    private readonly ICallGateSubscriber<string, bool, bool> createPreset = pi.GetIpcSubscriber<string, bool, bool>("BossMod.Presets.Create");
    private readonly ICallGateSubscriber<string, bool> setActive = pi.GetIpcSubscriber<string, bool>("BossMod.Presets.SetActive");
    private readonly ICallGateSubscriber<string?> getActive = pi.GetIpcSubscriber<string?>("BossMod.Presets.GetActive");
    private readonly ICallGateSubscriber<bool> clearActive = pi.GetIpcSubscriber<bool>("BossMod.Presets.ClearActive");
    private readonly ICallGateSubscriber<string, string, string, string, bool> addTransient =
        pi.GetIpcSubscriber<string, string, string, string, bool>("BossMod.Presets.AddTransientStrategy");
    private readonly ICallGateSubscriber<string, string, string, bool> clearTransient =
        pi.GetIpcSubscriber<string, string, string, bool>("BossMod.Presets.ClearTransientStrategy");

    private const string MovementModule = "BossMod.Autorotation.MiscAI.NormalMovement";
    private static readonly string[] DelayOptions = ["None", "Short", "Long"];
    private static readonly string[] CushionOptions = ["None", "Small", "Medium", "Large"];

    private bool presetWritten;

    public bool IsInstalled => pi.InstalledPlugins.Any(p => p.InternalName is "BossMod" or "BossModReborn" && p.IsLoaded);

    public bool IsSupported
    {
        get
        {
            try
            {
                return getPreset.HasFunction;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public void Start()
    {
        if (!presetWritten)
        {
            // Rewrite the preset once per session, so an update to the bundled preset replaces the old copy.
            createPreset.InvokeFunc(LoadPreset(), true);
            presetWritten = true;
        }

        commands.ProcessCommand("/vbmai off");
        setActive.InvokeFunc(PresetName);
    }

    public void Stop()
    {
        commands.ProcessCommand("/vbmai off");
        if (string.Equals(getActive.InvokeFunc(), PresetName, StringComparison.Ordinal))
            clearActive.InvokeFunc();
    }

    /// <summary>
    /// Varies how BossMod's automatic movement dodges for this fight, the way Auto FATE Grind does:
    /// a movement delay and a separate dodge delay (0, 0.5 or 1 s) and extra room from danger zones.
    /// Transient: it lasts until <see cref="ClearMovementVariance"/> or the preset is reloaded.
    /// </summary>
    public bool SetMovementVariance(int moveDelay, int dodgeDelay, int cushion)
    {
        var ok = addTransient.InvokeFunc(PresetName, MovementModule, "DelayMovement", DelayOptions[Math.Clamp(moveDelay, 0, 2)]);
        ok &= addTransient.InvokeFunc(PresetName, MovementModule, "SeparateDodgeDelay", dodgeDelay > 0 ? "Enabled" : "Disabled");
        ok &= addTransient.InvokeFunc(PresetName, MovementModule, "DodgeDelayMovement", DelayOptions[Math.Clamp(dodgeDelay, 0, 2)]);
        ok &= addTransient.InvokeFunc(PresetName, MovementModule, "ForbiddenZoneCushion", CushionOptions[Math.Clamp(cushion, 0, 3)]);
        return ok;
    }

    public void ClearMovementVariance()
    {
        foreach (var track in new[] { "DelayMovement", "SeparateDodgeDelay", "DodgeDelayMovement", "ForbiddenZoneCushion" })
            clearTransient.InvokeFunc(PresetName, MovementModule, track);
    }

    private static string LoadPreset()
    {
        var stream = typeof(BossModIpc).Assembly.GetManifestResourceStream("Huntsman.Automation.Presets.BossModPreset_Overworld.json")
                     ?? throw new InvalidOperationException("BossMod preset is missing from the plugin.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
