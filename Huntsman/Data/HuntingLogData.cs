// The hunting log file (Data/huntinglog.json) and these model classes follow the format of
// Hunty by Infi (https://github.com/Infiziert90/Hunty), MIT License, Copyright (c) 2024 Infi.
// See THIRD_PARTY_NOTICES.md.

using System.Collections.Generic;

namespace Huntsman.Data;

/// <summary>Class or Grand Company id → ranks → tasks → monsters.</summary>
public sealed class HuntingLogData
{
    /// <summary>Key: ClassJob row id for classes, 10001–10003 for the Grand Companies.</summary>
    public Dictionary<uint, List<HuntingRank>> JobRanks { get; set; } = new();
}

public sealed class HuntingRank
{
    public List<HuntingTask> Tasks { get; set; } = [];
}

public sealed class HuntingTask
{
    public string Name { get; set; } = string.Empty;
    public List<HuntingMonster> Monsters { get; set; } = [];
}

public sealed class HuntingMonster
{
    /// <summary>BNpcName row id.</summary>
    public uint Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public byte Count { get; set; }
    public uint Icon { get; set; }
    public List<HuntingMonsterLocation> Locations { get; set; } = [];
}

public sealed class HuntingMonsterLocation
{
    public uint Terri { get; set; }
    public uint Map { get; set; }
    /// <summary>Non-zero when the mob is inside a duty: the duty's TerritoryType id.</summary>
    public uint Zone { get; set; }
    public float xCoord { get; set; }
    public float yCoord { get; set; }
}

/// <summary>One hunting log line a mob appears in.</summary>
public sealed record LogEntry(uint LogId, int Rank, string TaskName, byte Count, bool InDuty);
