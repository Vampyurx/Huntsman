using System;
using System.Collections.Generic;
using System.Linq;

namespace Huntsman.Automation;

/// <summary>
/// Another plugin Huntsman calls. Huntsman never bundles these: you install them from their own repos,
/// so they stay up to date on their own.
/// </summary>
public sealed record PluginRequirement(string Name, string[] InternalNames, string Purpose, string Repo, string? Group = null)
{
    /// <summary>The loaded version, or null when it isn't installed and enabled.</summary>
    public Version? LoadedVersion
        => Plugin.PluginInterface.InstalledPlugins.FirstOrDefault(p => InternalNames.Contains(p.InternalName) && p.IsLoaded)?.Version;

    public bool InstalledButDisabled
        => LoadedVersion == null && Plugin.PluginInterface.InstalledPlugins.Any(p => InternalNames.Contains(p.InternalName));
}

public static class Requirements
{
    public const string CombatGroup = "combat";

    public static readonly IReadOnlyList<PluginRequirement> Required =
    [
        new("vnavmesh", ["vnavmesh"], "Pathfinding and movement: flying to camps and walking up to mobs.",
            "https://puni.sh/api/repository/veyn"),
    ];

    /// <summary>At least one of these fights for you. Pick which one under Hunting settings.</summary>
    public static readonly IReadOnlyList<PluginRequirement> Combat =
    [
        new("BossMod", ["BossMod", "BossModReborn"], "Autorotation through a Huntsman preset.",
            "https://puni.sh/api/repository/veyn", CombatGroup),
        new("Wrath Combo", ["WrathCombo"], "Auto-rotation, leased while a fight runs.",
            "https://love.puni.sh/ment.json", CombatGroup),
        new("Rotation Solver Reborn", ["RotationSolver"], "Rotation in \"Henched\" mode while a fight runs.",
            "https://raw.githubusercontent.com/FFXIV-CombatReborn/CombatRebornRepo/main/pluginmaster.json", CombatGroup),
    ];

    public static bool HasCombat => Combat.Any(r => r.LoadedVersion != null);

    public static bool AllMet => Required.All(r => r.LoadedVersion != null) && HasCombat;
}
