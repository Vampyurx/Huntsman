using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Configuration;
using Huntsman.Automation;
using Huntsman.Automation.Combat;
using Newtonsoft.Json;
using RebornMaterial;

namespace Huntsman;

/// <summary>One line of the farm queue: an item and how many to collect.</summary>
[Serializable]
public sealed class FarmGoal
{
    public uint ItemId { get; set; }
    public int Amount { get; set; } = 1;
}

/// <summary>What to do once every goal is met.</summary>
public enum FinishAction
{
    StayPut,
    ReturnHome,
    Teleport,
}

[Serializable]
public class Configuration : IPluginConfiguration, IM3Settings
{
    public int Version { get; set; } = 2;

    public List<FarmGoal> FarmQueue { get; set; } = [];

    // Hunting
    public CombatPlugin CombatPlugin { get; set; } = CombatPlugin.Auto;
    public bool UseMount { get; set; } = true;
    public bool Fly { get; set; } = true;

    /// <summary>Mount row id; 0 uses Mount Roulette.</summary>
    public uint MountId { get; set; } = 0;

    public FinishAction FinishAction { get; set; } = FinishAction.StayPut;

    /// <summary>Aetheryte to teleport to when <see cref="FinishAction"/> is Teleport.</summary>
    public uint FinishAetheryteId { get; set; } = 0;

    public bool StopWhenBagsFull { get; set; } = true;

    /// <summary>Hunting log: after the chosen rank, carry on into the ranks above it.</summary>
    public bool LogContinueRanks { get; set; } = true;

    /// <summary>Skip targets more than this many levels above you (unless <see cref="LogAttemptHigherLevel"/> is on).</summary>
    public int MaxLevelsAbove { get; set; } = 0;

    /// <summary>How far (yalms) to look for target mobs among everything the game has loaded around you.</summary>
    public int ScanRange { get; set; } = 150;

    /// <summary>Hunting log: try targets above your level anyway.</summary>
    public bool LogAttemptHigherLevel { get; set; } = false;

    // Humanizer
    public bool HumanizerEnabled { get; set; } = true;
    public bool PacingEnabled { get; set; } = true;
    public float ReactionDelayMin { get; set; } = 1f;
    public float ReactionDelayMax { get; set; } = 5f;
    public bool VaryTargets { get; set; } = true;
    public bool VaryPaths { get; set; } = true;
    public bool BreaksEnabled { get; set; } = true;
    public int BreakEveryKillsMin { get; set; } = 20;
    public int BreakEveryKillsMax { get; set; } = 40;
    public int BreakMinutesMin { get; set; } = 3;
    public int BreakMinutesMax { get; set; } = 8;
    public BreakActivity BreakActivity { get; set; } = BreakActivity.WanderCity;

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<uint> BreakCities { get; set; } = [2, 8, 9];

    // BossMod dodge timing, rolled per fight. Delays: 0 none, 1 = 0.5 s, 2 = 1 s. Cushion: 0 none to 3 large.
    public bool VaryDodging { get; set; } = true;
    public int MoveDelayMin { get; set; } = 0;
    public int MoveDelayMax { get; set; } = 0;
    public int DodgeDelayMin { get; set; } = 0;
    public int DodgeDelayMax { get; set; } = 1;
    public int CushionMin { get; set; } = 0;
    public int CushionMax { get; set; } = 2;

    // Party invites
    public bool DeclinePartyInvites { get; set; } = true;
    public float DeclineDelayMin { get; set; } = 2f;
    public float DeclineDelayMax { get; set; } = 6f;
    public bool DeclineReplyEnabled { get; set; } = false;
    public string DeclineReply { get; set; } = "Sorry, busy right now!";

    // Deaths
    public bool AutoRevive { get; set; } = true;

    /// <summary>Knockouts allowed before the hunt stops; one more stops it. Ignored when <see cref="KeepGoingAfterDeaths"/> is on.</summary>
    public int DeathsAllowed { get; set; } = 3;
    public bool KeepGoingAfterDeaths { get; set; } = false;

    // Safety
    public bool StopOnGameMaster { get; set; } = true;
    public bool PauseInDuty { get; set; } = true;
    public bool StuckRescue { get; set; } = true;
    public int StuckMinutes { get; set; } = 5;

    /// <summary>Stop after this many hours of hunting; 0 means no limit.</summary>
    public int SessionLimitHours { get; set; } = 0;

    // Appearance, used by RebornMaterial (the same settings GatherBuddyReborn exposes).
    public Vector4 UiAccentColor { get; set; } = M3.DefaultSeed;
    public float UiTextScale { get; set; } = 1f;
    public float UiElementScale { get; set; } = 1f;
    public float UiPaddingScale { get; set; } = 1f;
    public float UiMotionScale { get; set; } = 1f;
    public bool UiIconSidebar { get; set; } = false;
    public bool UiLightTheme { get; set; } = false;

    [JsonIgnore]
    public bool UiDescriptionTooltips => false;

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
