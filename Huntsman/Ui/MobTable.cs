using System;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using Huntsman.Data;
using Huntsman.Ui.Tables;
using RebornMaterial;

namespace Huntsman.Ui;

/// <summary>The bestiary list: every mob, sortable and filterable per column, like GatherBuddyReborn's fish list.</summary>
public sealed class MobTable : Table<MobRecord>
{
    public uint Selected { get; set; }

    public MobTable(IReadOnlyCollection<MobRecord> mobs, Func<uint, string> logNames)
        : base("##mobs", mobs,
            new NameColumn { Label = "Name" },
            new LevelColumn { Label = "Level" },
            new TextColumn(m => m.ZoneSummary) { Label = "Zone" },
            new SpawnColumn { Label = "Spawns" },
            new TextColumn(m => m.DropSummary) { Label = "Drops" },
            new TextColumn(m => LogSummary(m, logNames)) { Label = "Hunting log" })
    {
        ((NameColumn)Headers[0]).Table = this;
    }

    private static string LogSummary(MobRecord mob, Func<uint, string> logNames)
    {
        if (mob.LogEntries.Count == 0)
            return string.Empty;
        var first = mob.LogEntries[0];
        var more = mob.LogEntries.Count > 1 ? $" +{mob.LogEntries.Count - 1}" : string.Empty;
        return $"{logNames(first.LogId)} {first.Rank}{more}";
    }

    private sealed class NameColumn : ColumnString<MobRecord>
    {
        public MobTable Table = null!;

        public override float Width => 200f;

        public override string ToName(MobRecord item) => item.Name;

        public override void DrawColumn(MobRecord item, int idx)
        {
            if (ImGui.Selectable(item.Name, Table.Selected == item.NameId, ImGuiSelectableFlags.SpanAllColumns))
                Table.Selected = item.NameId;
        }
    }

    private sealed class TextColumn(Func<MobRecord, string> text) : ColumnString<MobRecord>
    {
        public override float Width => 180f;

        public override string ToName(MobRecord item) => text(item);

        public override void DrawColumn(MobRecord item, int idx)
            => M3Text.Draw(text(item), M3TextStyle.Muted);
    }

    private sealed class LevelColumn() : ColumnNumber<MobRecord>(ComparisonMethod.GreaterEqual)
    {
        public override float Width => 60f;

        public override int ToValue(MobRecord item) => item.MinLevel;

        public override void DrawColumn(MobRecord item, int idx)
            => M3Text.Draw(item.LevelText, M3TextStyle.Muted);
    }

    private sealed class SpawnColumn() : ColumnNumber<MobRecord>(ComparisonMethod.GreaterEqual)
    {
        public override float Width => 70f;

        public override int ToValue(MobRecord item) => item.Spawns.Count;
    }
}
