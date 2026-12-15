// Adapted from GatherBuddyReborn (https://github.com/FFXIV-CombatReborn/GatherBuddyReborn),
// RebornUI/Tables, Apache License 2.0. Changed: namespace, removed GatherBuddy-only helpers. See THIRD_PARTY_NOTICES.md.

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using RebornMaterial;
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.RegularExpressions;

namespace Huntsman.Ui.Tables;

public class Column<TItem>
{
    public string Label = string.Empty;
    public ImGuiTableColumnFlags Flags = ImGuiTableColumnFlags.NoResize;

    public virtual float Width
        => -1f;

    public string FilterLabel
        => $"##{Label}Filter";

    public virtual bool DrawFilter()
    {
        TableFilter.HeaderLabel(Label);
        return false;
    }

    public virtual bool FilterFunc(TItem item)
        => true;

    public virtual int Compare(TItem lhs, TItem rhs)
        => 0;

    public virtual void DrawColumn(TItem item, int idx)
    { }

    public virtual void PreSort()
    { }

    public virtual void PostSort()
    { }

    public int CompareInv(TItem lhs, TItem rhs)
        => Compare(rhs, lhs);
}

public class ColumnString<TItem> : Column<TItem>
{
    public ColumnString()
        => Flags &= ~ImGuiTableColumnFlags.NoResize;

    public string FilterValue = string.Empty;
    protected Regex? FilterRegex;

    public virtual string ToName(TItem item)
        => item!.ToString() ?? string.Empty;

    public override int Compare(TItem lhs, TItem rhs)
        => string.Compare(ToName(lhs), ToName(rhs), StringComparison.InvariantCulture);

    public override bool DrawFilter()
    {
        var value = FilterValue;
        if (!TableFilter.Text(FilterLabel, Label, ref value, TableFilter.CellWidth) || value == FilterValue)
        {
            return false;
        }

        FilterValue = value;
        try
        {
            FilterRegex = new Regex(FilterValue, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        catch
        {
            FilterRegex = null;
        }

        return true;
    }

    public override bool FilterFunc(TItem item)
    {
        if (FilterValue.Length == 0)
        {
            return true;
        }

        var name = ToName(item);
        return FilterRegex?.IsMatch(name) ?? name.Contains(FilterValue, StringComparison.OrdinalIgnoreCase);
    }

    public override void DrawColumn(TItem item, int _)
        => ImGui.TextUnformatted(ToName(item));
}

public class ColumnNumber<TItem>(ColumnNumber<TItem>.ComparisonMethod method) : ColumnString<TItem>
{
    public enum ComparisonMethod : byte
    {
        Equal = 0,
        LessEqual = 1,
        GreaterEqual = 2,
    }

    protected readonly ComparisonMethod Comparison = method;
    protected int? FilterNumber;

    public virtual int ToValue(TItem item)
        => item!.GetHashCode();

    public override int Compare(TItem lhs, TItem rhs)
        => ToValue(lhs).CompareTo(ToValue(rhs));

    public override string ToName(TItem item)
        => ToValue(item).ToString();

    public override bool DrawFilter()
    {
        if (!base.DrawFilter())
        {
            return false;
        }

        if (int.TryParse(FilterValue, out var number))
        {
            FilterNumber = number;
            FilterRegex = null;
        }
        else
        {
            FilterNumber = null;
        }

        return true;
    }

    public override bool FilterFunc(TItem item)
    {
        if (!FilterNumber.HasValue)
        {
            return base.FilterFunc(item);
        }

        var value = ToValue(item);
        return Comparison switch
        {
            ComparisonMethod.Equal => value == FilterNumber.Value,
            ComparisonMethod.LessEqual => value <= FilterNumber.Value,
            ComparisonMethod.GreaterEqual => value >= FilterNumber.Value,
            _ => true,
        };
    }

    public override void DrawColumn(TItem item, int _)
    {
        var text = ToName(item);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(text).X);
        ImGui.TextUnformatted(text);
    }
}

public static class TableFilter
{
    public static float Height
        => ImGui.GetFrameHeight();

    public static float CellWidth
        => MathF.Max(1f, ImGui.GetContentRegionAvail().X - Table.ArrowWidth * ImGuiHelpers.GlobalScale);

    public static void HeaderLabel(string label)
    {
        var offset = (Height - ImGui.GetTextLineHeight()) * 0.5f;
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + offset);
        using (ImRaii.PushFont(M3.LabelSmall))
        using (ImRaii.PushColor(ImGuiCol.Text, M3.Scheme.OnSurfaceVariant))
        {
            ImGui.TextUnformatted(label);
        }
    }

    public static bool Text(string id, string hint, ref string value, float width)
    {
        var s = M3.Scheme;
        var height = Height;
        var min = ImGui.GetCursorScreenPos();
        var max = min + new Vector2(width, height);
        var active = value.Length > 0;
        var hovered = M3Draw.MouseOver(min, max);
        var drawList = ImGui.GetWindowDrawList();
        var fill = active ? s.SecondaryContainer : hovered ? M3.StateLayer(s.SurfaceContainerHigh, s.OnSurface, true, false) : s.SurfaceContainerHigh;
        drawList.AddRectFilled(min, max, M3.U32(fill), height * 0.5f);

        bool changed;
        using (ImRaii.PushColor(ImGuiCol.FrameBg, Vector4.Zero)
            .Push(ImGuiCol.FrameBgHovered, Vector4.Zero)
            .Push(ImGuiCol.FrameBgActive, Vector4.Zero)
            .Push(ImGuiCol.TextDisabled, s.OnSurfaceVariant)
            .Push(ImGuiCol.Text, active ? s.OnSecondaryContainer : s.OnSurface))
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(height * 0.45f, ImGui.GetStyle().FramePadding.Y))
            .Push(ImGuiStyleVar.FrameBorderSize, 0f))
        {
            ImGui.SetNextItemWidth(width);
            changed = ImGui.InputTextWithHint(id, hint, ref value, 256);
        }

        if (ImGui.IsItemActive())
        {
            drawList.AddRect(min, max, M3.U32(s.Primary), height * 0.5f, ImDrawFlags.None, MathF.Max(1f, 1.5f * M3.Scale));
        }

        return changed;
    }
}
