using System.Collections.Generic;
using System.Numerics;

namespace Huntsman.Data;

/// <summary>One place a mob has been seen. Coordinates are map coordinates (the X/Y shown on the in-game map).</summary>
public sealed record SpawnPoint(uint BNpcBaseId, uint TerritoryId, Vector2 MapPos, float Z);

/// <summary>The best place to farm a mob in one zone: the centre of its densest group of spawn points.</summary>
public sealed record Camp(uint TerritoryId, string ZoneName, Vector2 MapPos, int SpawnCount);

/// <summary>Everything the plugin knows about one mob, keyed by BNpcName id.</summary>
public sealed class MobRecord
{
    public required uint NameId { get; init; }
    public required string Name { get; init; }

    /// <summary>BNpcBase ids seen with this name. The combat code targets by these.</summary>
    public HashSet<uint> BaseIds { get; } = [];

    public List<SpawnPoint> Spawns { get; } = [];

    /// <summary>Item row ids this mob is known to drop.</summary>
    public List<uint> Drops { get; } = [];

    public List<LogEntry> LogEntries { get; } = [];

    /// <summary>One camp per zone the mob spawns in, most spawn points first.</summary>
    public List<Camp> Camps { get; } = [];

    /// <summary>Lowest and highest level seen (from Teamcraft), or 0 when unknown.</summary>
    public int MinLevel { get; set; }
    public int MaxLevel { get; set; }

    public string LevelText => MinLevel == 0 ? string.Empty : MinLevel == MaxLevel ? MinLevel.ToString() : $"{MinLevel}-{MaxLevel}";

    public string ZoneSummary { get; set; } = string.Empty;
    public string DropSummary { get; set; } = string.Empty;
}
