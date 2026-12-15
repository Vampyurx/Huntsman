// Reading the hunting log from game memory follows Hunty by Infi
// (https://github.com/Infiziert90/Hunty), MIT License, Copyright (c) 2024 Infi. See THIRD_PARTY_NOTICES.md.

using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.Game;
using Huntsman.Data;

namespace Huntsman.Game;

/// <summary>Kills done for one hunting log monster.</summary>
public readonly record struct MonsterProgress(int Killed, int Needed)
{
    public bool Done => Killed >= Needed;
}

public static class HuntingLogProgress
{
    /// <summary>Index of a class or Grand Company log in MonsterNoteManager.RankData.</summary>
    public static int MemoryIndex(uint logId) => logId switch
    {
        1 => 0, 2 => 1, 3 => 2, 4 => 3, 5 => 4, 6 => 5, 7 => 6, 26 => 7,
        10001 => 8, 10002 => 9, 10003 => 10, 29 => 11,
        _ => -1,
    };

    /// <summary>The rank the player is currently working on (0-based), or -1 if unknown.</summary>
    public static unsafe int CurrentRank(uint logId)
    {
        var index = MemoryIndex(logId);
        var manager = MonsterNoteManager.Instance();
        if (index < 0 || manager == null)
            return -1;
        return manager->RankData[index].Rank;
    }

    /// <summary>Progress for every monster in one rank, keyed by BNpcName id. Empty if the game data is not available.</summary>
    public static unsafe Dictionary<uint, MonsterProgress> ForRank(HuntingLogData log, uint logId, int rank)
    {
        var result = new Dictionary<uint, MonsterProgress>();
        var index = MemoryIndex(logId);
        var manager = MonsterNoteManager.Instance();
        if (index < 0 || manager == null || !log.JobRanks.TryGetValue(logId, out var ranks) || rank >= ranks.Count)
            return result;

        var memory = manager->RankData[index];
        var tasks = ranks[rank].Tasks;
        for (var t = 0; t < tasks.Count; t++)
        {
            for (var m = 0; m < tasks[t].Monsters.Count; m++)
            {
                var monster = tasks[t].Monsters[m];
                int killed;
                if (memory.Rank > rank)
                    killed = monster.Count;          // rank already finished
                else if (memory.Rank < rank)
                    killed = 0;                      // rank not reached yet
                else
                    killed = memory.RankData[t].Counts[m];
                result[monster.Id] = new MonsterProgress(killed, monster.Count);
            }
        }

        return result;
    }
}
