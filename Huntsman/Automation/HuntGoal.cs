using System.Collections.Generic;
using System.Linq;
using Huntsman.Data;
using Huntsman.Game;

namespace Huntsman.Automation;

/// <summary>Something to hunt for: enough of an item, or enough kills for a hunting log entry.</summary>
public abstract class HuntGoal
{
    public abstract string Label { get; }
    public abstract int Have { get; }
    public abstract int Need { get; }
    public bool IsDone => Have >= Need;

    /// <summary>Mobs that count towards this goal.</summary>
    public abstract IEnumerable<MobRecord> Mobs(MobDatabase db);
}

public sealed class FarmItemGoal(uint itemId, int amount, string itemName) : HuntGoal
{
    public uint ItemId { get; } = itemId;
    public override string Label => itemName;
    public override int Have => GameActions.InventoryCount(ItemId);
    public override int Need => amount;
    public override IEnumerable<MobRecord> Mobs(MobDatabase db) => db.MobsDropping(ItemId);
}

public sealed class LogMonsterGoal(HuntingLogData log, uint logId, int rank, uint nameId, int needed, string mobName) : HuntGoal
{
    public int Rank => rank;

    /// <summary>The game hasn't opened this rank yet (an earlier rank still has entries left).</summary>
    public bool IsLocked => HuntingLogProgress.CurrentRank(logId) is var current && current >= 0 && current < rank;

    public override string Label => mobName;

    public override int Have => HuntingLogProgress.ForRank(log, logId, rank).TryGetValue(nameId, out var p) ? p.Killed : 0;

    public override int Need => needed;

    public override IEnumerable<MobRecord> Mobs(MobDatabase db)
        => db.Mobs.TryGetValue(nameId, out var mob) ? [mob] : Enumerable.Empty<MobRecord>();
}
