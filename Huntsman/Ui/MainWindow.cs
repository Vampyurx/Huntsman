using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Huntsman.Automation;
using Huntsman.Automation.Combat;
using Huntsman.Data;
using Huntsman.Game;
using ClassJob = Lumina.Excel.Sheets.ClassJob;
using RebornMaterial;

namespace Huntsman.Ui;

/// <summary>
/// The main window, built on RebornMaterial's shell (the same navigation drawer, page header and cards
/// GatherBuddyReborn uses). Pages: Bestiary, Drops, Farm items, Hunting log, Appearance, Debug.
/// </summary>
public sealed class MainWindow : M3ShellWindow, IDisposable
{
    private const string Name = "Huntsman";
    private const string SectionBrowse = "Browse";
    private const string SectionAutomate = "Automate";
    private const string SectionSettings = "Settings";
    private const string SectionTools = "Tools";

    public const string BestiaryPageId = "bestiary";
    public const string DropsPageId = "drops";
    public const string FarmPageId = "farm";
    public const string HuntingLogPageId = "hunting_log";
    public const string SettingsPageId = "settings";
    public const string RequirementsPageId = "requirements";

    private static readonly uint[] LogIds = [1, 2, 3, 4, 5, 6, 7, 26, 29, 10001, 10002, 10003];

    private static readonly M3ColorChoice[] AccentPresets =
    [
        new("Crimson (default)", M3.DefaultSeed),
        new("Ocean", M3ColorMath.FromRgb(0x2F6DB5)),
        new("Forest", M3ColorMath.FromRgb(0x3E8E41)),
        new("Amber", M3ColorMath.FromRgb(0xC98A00)),
        new("Violet", M3ColorMath.FromRgb(0x7E57C2)),
    ];

    private readonly Plugin plugin;
    private MobTable? mobTable;
    private string dropSearch = string.Empty;
    private uint selectedDrop;
    private string farmItemText = string.Empty;
    private int farmItemIndex = -1;
    private int farmAmount = 50;
    private int logIndex;
    private int rankIndex;
    private bool logPicked;

    public MainWindow(Plugin plugin)
        : base($"{Name}###HuntsmanMain", "huntsman", Name, Name, new Vector2(1100f, 700f),
            new WindowSizeConstraints { MinimumSize = new Vector2(640f, 420f), MaximumSize = new Vector2(6000f, 6000f) })
    {
        this.plugin = plugin;

        AddPage(new M3Page(BestiaryPageId, "Bestiary", FontAwesomeIcon.Paw, SectionBrowse,
            "Every monster, where it spawns and what it drops", Guard(DrawBestiary), false));
        AddPage(new M3Page(DropsPageId, "Drops", FontAwesomeIcon.DrumstickBite, SectionBrowse,
            "Pick an item to see which monsters drop it", Guard(DrawDrops), false));
        AddPage(new M3Page(FarmPageId, "Farm items", FontAwesomeIcon.Robot, SectionAutomate,
            "Enter an item and an amount; Huntsman picks the mob and hunts until you have enough", Guard(DrawFarm)));
        AddPage(new M3Page(HuntingLogPageId, "Hunting log", FontAwesomeIcon.Book, SectionAutomate,
            "Pick a class and rank; your kills are read from the game", Guard(DrawHuntingLog), false));
        AddPage(new M3Page(SettingsPageId, "Settings", FontAwesomeIcon.Cog, SectionSettings,
            "General, humanizer and appearance", DrawSettings));
        AddPage(new M3Page(RequirementsPageId, "Requirements", FontAwesomeIcon.PuzzlePiece, SectionSettings,
            "Plugins Huntsman works with; install them from their own repos", DrawRequirements));
        AddPage(new M3Page("debug", "Debug", FontAwesomeIcon.Bug, SectionTools,
            "Loaded data, for troubleshooting", Guard(DrawDebug), tool: true));
    }

    public void Dispose() { }

    public new void Toggle() => IsOpen = !IsOpen;

    public void Open(string pageId)
    {
        ShowPage(pageId);
        IsOpen = true;
    }

    /// <summary>Wraps a page so it shows a loading or error state until the mob database is ready.</summary>
    private Action Guard(Action<MobDatabase> draw) => () =>
    {
        if (plugin.Mobs is { } db)
        {
            draw(db);
            return;
        }

        if (plugin.LoadError is { } error)
            M3Widgets.EmptyState("##loaderror", "Couldn't load mob data", error, FontAwesomeIcon.ExclamationTriangle);
        else
            M3Widgets.EmptyState("##loading", "Loading mob data…", "This takes a few seconds after login.", FontAwesomeIcon.Hourglass);
    };

    // ---------------------------------------------------------------- Bestiary

    private void DrawBestiary(MobDatabase db)
    {
        mobTable ??= new MobTable(db.Sorted.ToList(), LogShortName);
        var detailWidth = 340f * M3.Scale;
        var gap = M3.Space2;

        using (var list = ImRaii.Child("##bestiary_list", new Vector2(-detailWidth - gap, 0), false))
        {
            M3Text.Draw($"{mobTable.CurrentItems} of {mobTable.TotalItems} mobs · filter in the column headers", M3TextStyle.Muted);
            mobTable.Draw(ImGui.GetTextLineHeightWithSpacing());
        }

        ImGui.SameLine(0, gap);
        using (var detail = M3Panel.Begin("##bestiary_detail", new Vector2(detailWidth, 0)))
        {
            if (db.Mobs.TryGetValue(mobTable.Selected, out var mob))
                DrawMobDetail(db, mob);
            else
                M3Widgets.EmptyState("##nomob", "Pick a monster", "Select a row to see its camps, drops and hunting log entries.", FontAwesomeIcon.Paw);
        }
    }

    private void DrawMobDetail(MobDatabase db, MobRecord mob)
    {
        M3Text.Draw(mob.Name, M3TextStyle.Heading);
        M3Text.Draw(mob.ZoneSummary.Length > 0 ? mob.ZoneSummary : "Unknown zone", M3TextStyle.Muted, wrap: true);
        ImGui.Spacing();

        using (M3Card.Begin("mob_camps", "Camps", FontAwesomeIcon.MapMarkerAlt, M3.AccentFor(0)))
        {
            if (mob.Camps.Count == 0)
                M3Text.Draw("No known spawn points.", M3TextStyle.Muted);
            foreach (var camp in mob.Camps)
            {
                using var id = ImRaii.PushId((int)camp.TerritoryId);
                if (M3Widgets.IconButton("##flag", FontAwesomeIcon.Flag, "Flag this camp on the map"))
                    MapFlag.Open(camp.TerritoryId, camp.MapPos);
                ImGui.SameLine();
                M3Text.Draw($"{camp.ZoneName} ({camp.MapPos.X:0.0}, {camp.MapPos.Y:0.0}) · {camp.SpawnCount} spawns", wrap: true);
            }
        }

        using (M3Card.Begin("mob_drops", "Drops", FontAwesomeIcon.DrumstickBite, M3.AccentFor(1)))
        {
            if (mob.Drops.Count == 0)
                M3Text.Draw("No known drops.", M3TextStyle.Muted);
            foreach (var item in mob.Drops)
            {
                using var id = ImRaii.PushId((int)item);
                if (M3Widgets.Button("##farm", "Farm", M3ButtonStyle.Tonal, FontAwesomeIcon.Plus, tooltip: "Add to the farm queue"))
                    AddToFarmQueue(item, 50);
                ImGui.SameLine();
                M3Text.Draw(db.ItemName(item));
            }
        }

        using (M3Card.Begin("mob_log", "Hunting log", FontAwesomeIcon.Book, M3.AccentFor(2)))
        {
            if (mob.LogEntries.Count == 0)
                M3Text.Draw("Not in any hunting log.", M3TextStyle.Muted);
            foreach (var entry in mob.LogEntries)
                M3Text.Bullet($"{LogName(entry.LogId)}, rank {entry.Rank}: {entry.Count} kills{(entry.InDuty ? " (in a duty)" : string.Empty)}");
        }
    }

    // ---------------------------------------------------------------- Drops

    private void DrawDrops(MobDatabase db)
    {
        var listWidth = 300f * M3.Scale;
        var gap = M3.Space2;

        using (var list = M3Panel.Begin("##drop_items", new Vector2(listWidth, 0)))
        {
            M3Widgets.SearchField("##dropsearch", "Search items", ref dropSearch, ImGui.GetContentRegionAvail().X);
            ImGui.Spacing();
            foreach (var (id, name) in db.DropItems)
            {
                if (dropSearch.Length > 0 && !name.Contains(dropSearch, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (ImGui.Selectable($"{name}##{id}", selectedDrop == id))
                    selectedDrop = id;
            }
        }

        ImGui.SameLine(0, gap);
        using var detail = M3Panel.Begin("##drop_detail", Vector2.Zero);
        if (selectedDrop == 0)
        {
            M3Widgets.EmptyState("##nodrop", "Pick an item", $"{db.DropItems.Count} items have a known monster source.", FontAwesomeIcon.DrumstickBite);
            return;
        }

        M3Text.Draw(db.ItemName(selectedDrop), M3TextStyle.Heading);
        if (M3Widgets.Button("##farmdrop", "Farm 50", M3ButtonStyle.Filled, FontAwesomeIcon.Robot))
            AddToFarmQueue(selectedDrop, 50);
        ImGui.Spacing();
        foreach (var mob in db.MobsDropping(selectedDrop).OrderByDescending(m => m.Spawns.Count))
        {
            using var id = ImRaii.PushId((int)mob.NameId);
            if (M3Widgets.Button("##open", mob.Name, M3ButtonStyle.Text))
            {
                if (mobTable != null)
                    mobTable.Selected = mob.NameId;
                ShowPage(BestiaryPageId);
            }
            ImGui.SameLine();
            M3Text.Draw($"{mob.ZoneSummary} · {mob.Spawns.Count} spawns", M3TextStyle.Muted);
        }
    }

    // ---------------------------------------------------------------- Farm items

    private void AddToFarmQueue(uint itemId, int amount)
    {
        var existing = plugin.Config.FarmQueue.FirstOrDefault(g => g.ItemId == itemId);
        if (existing != null)
            existing.Amount += amount;
        else
            plugin.Config.FarmQueue.Add(new FarmGoal { ItemId = itemId, Amount = amount });
        plugin.Config.Save();
        M3Snackbar.Show($"Added {amount} {plugin.Mobs?.ItemName(itemId)} to the farm queue.", "Open", () => ShowPage(FarmPageId));
    }

    private void DrawFarm(MobDatabase db)
    {
        using (M3Card.Begin("farm_add", "Add an item", FontAwesomeIcon.Plus, M3.AccentFor(0)))
        {
            var items = db.DropItems;
            var width = 320f * M3.Scale;
            M3Widgets.Combo("##farmitem", ref farmItemIndex, items.Count, i => items[i].Name, width, "Choose an item", search: true);
            ImGui.SameLine();
            M3Widgets.NumberField("##farmamount", ref farmAmount, 90f * M3.Scale, 1, 1, 9999);
            ImGui.SameLine();
            if (M3Widgets.Button("##farmadd", "Add to queue", M3ButtonStyle.Tonal, enabled: farmItemIndex >= 0 && farmItemIndex < items.Count))
                AddToFarmQueue(items[farmItemIndex].Id, farmAmount);
        }

        using (M3Card.Begin("farm_queue", "Queue", FontAwesomeIcon.ListUl, M3.AccentFor(1)))
        {
            var queue = plugin.Config.FarmQueue;
            if (queue.Count == 0)
                M3Text.Draw("Nothing queued. Add an item above, or press Farm on a drop in the bestiary.", M3TextStyle.Muted, wrap: true);

            FarmGoal? remove = null;
            foreach (var goal in queue)
            {
                using var id = ImRaii.PushId((int)goal.ItemId);
                var have = InventoryCount(goal.ItemId);
                var source = db.MobsDropping(goal.ItemId).OrderByDescending(m => m.Spawns.Count).FirstOrDefault();
                M3Text.Draw(db.ItemName(goal.ItemId), M3TextStyle.Title);
                ImGui.SameLine();
                M3Text.Draw($"{have} / {goal.Amount}", M3TextStyle.Muted);
                ImGui.SameLine(ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX() - M3Widgets.IconButtonSize);
                if (M3Widgets.IconButton("##remove", FontAwesomeIcon.Trash, "Remove from the queue"))
                    remove = goal;
                M3Widgets.LinearProgress(new Vector2(ImGui.GetContentRegionAvail().X, 6f * M3.Scale), Math.Clamp(have / (float)goal.Amount, 0f, 1f));
                M3Text.Draw(source != null ? $"{source.Name} · {source.Camps.FirstOrDefault()?.ZoneName ?? "unknown zone"}" : "No known mob drops this.", M3TextStyle.Muted);
                ImGui.Spacing();
            }

            if (remove != null)
            {
                queue.Remove(remove);
                plugin.Config.Save();
            }
        }

        if (DrawHuntStatus())
            return;
        var open = plugin.Config.FarmQueue.Where(g => InventoryCount(g.ItemId) < g.Amount).ToList();
        if (M3Widgets.Button("##start", "Start farming", M3ButtonStyle.Filled, FontAwesomeIcon.Play,
                enabled: open.Count > 0, tooltip: open.Count == 0 ? "Nothing left to farm" : null))
            plugin.Hunt.Start(open.Select(g => new FarmItemGoal(g.ItemId, g.Amount, db.ItemName(g.ItemId))));
    }

    private static unsafe int InventoryCount(uint itemId)
    {
        var inventory = FFXIVClientStructs.FFXIV.Client.Game.InventoryManager.Instance();
        return inventory == null ? 0 : inventory->GetInventoryItemCount(itemId);
    }

    // ---------------------------------------------------------------- Hunting log

    private void DrawHuntingLog(MobDatabase db)
    {
        if (!logPicked)
        {
            logPicked = true;
            var current = Plugin.PlayerState.ClassJob.ValueNullable?.ClassJobParent.RowId ?? 0;
            var index = Array.IndexOf(LogIds, current);
            if (index >= 0)
                logIndex = index;
        }

        for (var i = 0; i < LogIds.Length; i++)
        {
            if (i > 0)
                ImGui.SameLine();
            if (ImGui.GetContentRegionAvail().X < M3Widgets.ChipWidth(LogShortName(LogIds[i])))
                ImGui.NewLine();
            if (M3Widgets.Chip($"##log{i}", LogShortName(LogIds[i]), logIndex == i, tooltip: LogName(LogIds[i])))
                logIndex = i;
        }

        var logId = LogIds[logIndex];
        if (!db.HuntingLog.JobRanks.TryGetValue(logId, out var ranks) || ranks.Count == 0)
        {
            M3Text.Draw("No data for this log.", M3TextStyle.Muted);
            return;
        }

        var currentRank = HuntingLogProgress.CurrentRank(logId);
        var segments = Enumerable.Range(0, ranks.Count)
            .Select(r => new M3Segment($"Rank {r + 1}", r == currentRank ? FontAwesomeIcon.Star : 0, r == currentRank ? "You are on this rank" : null))
            .ToArray();
        rankIndex = Math.Clamp(rankIndex, 0, ranks.Count - 1);
        var picked = M3Widgets.SegmentedButtons("##rank", segments, rankIndex);
        if (picked >= 0)
            rankIndex = picked;

        var progress = HuntingLogProgress.ForRank(db.HuntingLog, logId, rankIndex);
        var monsters = ranks[rankIndex].Tasks.SelectMany(t => t.Monsters.Select(m => (Task: t, Monster: m))).ToList();
        var done = monsters.Count(x => progress.TryGetValue(x.Monster.Id, out var p) && p.Done);
        var remaining = monsters.Count - done;

        var sideWidth = 280f * M3.Scale;
        var gap = M3.Space2;
        using (var list = ImRaii.Child("##log_list", new Vector2(-sideWidth - gap, 0), false))
        {
            using var style = M3Table.PushStyle();
            using var table = ImRaii.Table("##logtable", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH);
            if (table)
            {
                ImGui.TableSetupScrollFreeze(0, 1);
                ImGui.TableSetupColumn("Entry", ImGuiTableColumnFlags.WidthStretch, 0.8f);
                ImGui.TableSetupColumn("Mob", ImGuiTableColumnFlags.WidthStretch, 1.5f);
                ImGui.TableSetupColumn("Zone", ImGuiTableColumnFlags.WidthStretch, 1.5f);
                ImGui.TableSetupColumn("Kills", ImGuiTableColumnFlags.WidthFixed, 70f * M3.Scale);
                ImGui.TableHeadersRow();

                foreach (var (task, monster) in monsters)
                {
                    progress.TryGetValue(monster.Id, out var p);
                    db.Mobs.TryGetValue(monster.Id, out var mob);
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    M3Text.Draw(task.Name, M3TextStyle.Muted);
                    ImGui.TableNextColumn();
                    if (ImGui.Selectable($"{mob?.Name ?? monster.Name}##m{monster.Id}", false, ImGuiSelectableFlags.SpanAllColumns) && mob != null && mobTable != null)
                    {
                        mobTable.Selected = mob.NameId;
                        ShowPage(BestiaryPageId);
                    }
                    ImGui.TableNextColumn();
                    M3Text.Draw((mob is { MinLevel: > 0 } ? $"Lv {mob.LevelText} · " : string.Empty) + (mob?.Camps.FirstOrDefault()?.ZoneName ?? "In a duty"), M3TextStyle.Muted);
                    ImGui.TableNextColumn();
                    M3Text.Draw($"{p.Killed} / {monster.Count}", p.Done ? M3TextStyle.Success : M3TextStyle.Body);
                }
            }
        }

        ImGui.SameLine(0, gap);
        using var side = M3Panel.Begin("##log_side", new Vector2(sideWidth, 0));
        M3Text.Draw($"{LogName(logId)} · Rank {rankIndex + 1}", M3TextStyle.Label);
        M3Text.Draw($"{done} of {monsters.Count}", M3TextStyle.Heading);
        M3Widgets.LinearProgress(new Vector2(ImGui.GetContentRegionAvail().X, 6f * M3.Scale), monsters.Count == 0 ? 0 : done / (float)monsters.Count);
        ImGui.Spacing();
        var zones = monsters.Where(x => !(progress.TryGetValue(x.Monster.Id, out var p) && p.Done))
            .Select(x => db.Mobs.TryGetValue(x.Monster.Id, out var m) ? m.Camps.FirstOrDefault()?.ZoneName : null)
            .Where(z => z != null).Distinct().ToList();
        M3Text.Draw(remaining == 0 ? "This rank is complete." : $"{remaining} left in {string.Join(", ", zones)}.", M3TextStyle.Muted, wrap: true);
        ImGui.Spacing();
        if (DrawHuntStatus())
            return;
        var huntable = monsters
            .Where(x => !(progress.TryGetValue(x.Monster.Id, out var p) && p.Done))
            .Where(x => db.Mobs.TryGetValue(x.Monster.Id, out var m) && m.Camps.Count > 0 && m.LogEntries.Any(l => !l.InDuty))
            .ToList();
        var inDuty = remaining - huntable.Count;
        var lastRank = plugin.Config.LogContinueRanks ? ranks.Count - 1 : rankIndex;
        var label = remaining == 0 && lastRank == rankIndex
            ? "Rank complete"
            : lastRank > rankIndex ? $"Hunt rank {rankIndex + 1} and up" : $"Hunt the {huntable.Count} remaining";
        if (M3Widgets.Button("##huntlog", label, M3ButtonStyle.Filled, FontAwesomeIcon.Crosshairs, ImGui.GetContentRegionAvail().X,
                enabled: huntable.Count > 0 || lastRank > rankIndex,
                tooltip: "Lowest level targets first, working up" + (lastRank > rankIndex ? ", then on into the next ranks." : ".")))
            plugin.Hunt.Start(BuildLogGoals(db, logId, rankIndex, lastRank));

        if (inDuty > 0)
            M3Text.Draw($"{inDuty} of these are inside a dungeon or have no known spawn, so you'll need to do them yourself.", M3TextStyle.Muted, wrap: true);
    }

    /// <summary>
    /// Hunting log goals from one rank to another, lowest level first within each rank. Targets with no known level
    /// keep their place in the log's own order (which already rises in level).
    /// </summary>
    private static List<HuntGoal> BuildLogGoals(MobDatabase db, uint logId, int fromRank, int toRank)
    {
        var goals = new List<HuntGoal>();
        var ranks = db.HuntingLog.JobRanks[logId];
        for (var rank = fromRank; rank <= toRank && rank < ranks.Count; rank++)
        {
            var progress = HuntingLogProgress.ForRank(db.HuntingLog, logId, rank);
            var entries = new List<(int Level, int Order, HuntingMonster Monster, MobRecord Mob)>();
            var carry = 0;
            var order = 0;
            foreach (var monster in ranks[rank].Tasks.SelectMany(t => t.Monsters))
            {
                order++;
                if (!db.Mobs.TryGetValue(monster.Id, out var mob))
                    continue;
                if (mob.MinLevel > 0)
                    carry = mob.MinLevel;
                if (progress.TryGetValue(monster.Id, out var p) && p.Done)
                    continue;
                if (mob.Camps.Count == 0 || !mob.LogEntries.Any(l => !l.InDuty))
                    continue;
                entries.Add((mob.MinLevel > 0 ? mob.MinLevel : carry, order, monster, mob));
            }

            var r = rank;
            goals.AddRange(entries.OrderBy(e => e.Level).ThenBy(e => e.Order)
                .Select(e => new LogMonsterGoal(db.HuntingLog, logId, r, e.Monster.Id, e.Monster.Count, e.Mob.Name)));
        }

        return goals;
    }

    // ---------------------------------------------------------------- Hunt status

    /// <summary>Shows the running hunt (with Stop) or the last problem. Returns true while a hunt runs.</summary>
    private bool DrawHuntStatus()
    {
        var hunt = plugin.Hunt;
        if (!hunt.Running)
        {
            if (hunt.LastProblem is { } problem)
                M3Widgets.Banner("##huntproblem", problem, M3Severity.Warning, FontAwesomeIcon.ExclamationTriangle);
            else if (hunt.LastResult is { } result)
                M3Widgets.Banner("##huntresult", result, M3Severity.Success, FontAwesomeIcon.CheckCircle);
            else if (hunt.CheckReady() is { } notReady)
            {
                M3Widgets.Banner("##huntready", notReady, M3Severity.Warning, FontAwesomeIcon.PuzzlePiece);
                if (M3Widgets.Button("##openreq", "Open Requirements", M3ButtonStyle.Text, FontAwesomeIcon.ArrowRight))
                    ShowPage(RequirementsPageId);
            }

            return false;
        }

        using (M3Card.Begin("hunt_status", "Hunting", FontAwesomeIcon.Crosshairs, M3.AccentFor(2)))
        {
            if (hunt.CurrentGoal is { } goal)
            {
                M3Text.Draw($"{goal.Label}  ·  {goal.Have} / {goal.Need}", M3TextStyle.Title);
                M3Widgets.LinearProgress(new Vector2(ImGui.GetContentRegionAvail().X, 6f * M3.Scale), Math.Clamp(goal.Have / (float)Math.Max(goal.Need, 1), 0f, 1f));
                if (hunt.CurrentMob is { } mobName)
                    M3Text.Draw($"{mobName} · {hunt.CurrentZone}", M3TextStyle.Muted);
            }

            var finished = hunt.Goals.Count(g => g.IsDone);
            M3Text.Draw($"{hunt.Status}  ({finished} of {hunt.Goals.Count} goals done)", M3TextStyle.Body, wrap: true);
            ImGui.Spacing();
            if (M3Widgets.Button("##huntstop", "Stop", M3ButtonStyle.Filled, FontAwesomeIcon.Stop))
                plugin.Hunt.Stop();
        }

        return true;
    }

    // ---------------------------------------------------------------- Settings and tools

    private static readonly string[] CombatChoiceNames = ["Automatic (first one installed)", "BossMod", "Wrath Combo", "Rotation Solver Reborn"];

    private static readonly M3Segment[] SettingsTabs =
    [
        new("General", FontAwesomeIcon.Cog, null),
        new("Humanizer", FontAwesomeIcon.UserClock, null),
        new("Appearance", FontAwesomeIcon.Palette, null),
    ];

    private int settingsTab;

    /// <summary>All settings on one page, split into tabs, so the menu stays short.</summary>
    private void DrawSettings()
    {
        var picked = M3Widgets.SegmentedButtons("##settingstabs", SettingsTabs, settingsTab);
        if (picked >= 0)
            settingsTab = picked;
        ImGui.Spacing();
        switch (settingsTab)
        {
            case 0: DrawHuntingSettings(); break;
            case 1: DrawHumanizer(); break;
            default: DrawAppearance(); break;
        }
    }

    /// <summary>Opens the Settings page on its Appearance tab (Dalamud's cog button).</summary>
    public void OpenSettings(int tab = 0)
    {
        settingsTab = tab;
        Open(SettingsPageId);
    }

    private static readonly string[] FinishActionNames = ["Stay where I am", "Return to my home point", "Teleport to an aetheryte"];

    private List<(uint Id, string Name)> mountChoices = [];
    private List<AetheryteSpot> aetheryteChoices = [];
    private DateTime choicesLoaded = DateTime.MinValue;

    private void RefreshChoices()
    {
        if (DateTime.Now - choicesLoaded < TimeSpan.FromSeconds(10))
            return;
        choicesLoaded = DateTime.Now;
        mountChoices = [(0, "Mount Roulette")];
        unsafe
        {
            var player = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState.Instance();
            if (player != null)
                mountChoices.AddRange(Plugin.Data.GetExcelSheet<Lumina.Excel.Sheets.Mount>()
                    .Where(m => m.RowId > 0 && player->IsMountUnlocked(m.RowId))
                    .Select(m => (m.RowId, CultureInfo.InvariantCulture.TextInfo.ToTitleCase(m.Singular.ExtractText())))
                    .Where(m => m.Item2.Length > 0)
                    .OrderBy(m => m.Item2));
        }

        aetheryteChoices = plugin.Map.UnlockedAetherytes().ToList();
    }

    private void DrawHuntingSettings()
    {
        var config = plugin.Config;
        RefreshChoices();

        using (M3Card.Begin("set_combat", "Combat", FontAwesomeIcon.FistRaised, M3.AccentFor(0)))
        {
            var choice = (int)config.CombatPlugin;
            if (M3Widgets.RowCombo("Combat plugin", ref choice, CombatChoiceNames.Length, i => CombatChoiceNames[i],
                    "Which plugin fights for you. It must be installed separately; see Requirements."))
            {
                config.CombatPlugin = (CombatPlugin)choice;
                config.Save();
            }

            var picked = plugin.CombatModules.FirstOrDefault(m => (config.CombatPlugin == CombatPlugin.Auto || m.Kind == config.CombatPlugin) && m.IsAvailable);
            M3Widgets.RowValue("Will use", picked?.Name ?? "Nothing available", null, color: picked != null ? M3.Scheme.Success : M3.Scheme.Error);
        }

        using (M3Card.Begin("set_travel", "Travel", FontAwesomeIcon.Horse, M3.AccentFor(1)))
        {
            var mount = config.UseMount;
            if (M3Widgets.RowSwitch("Mount between spots", ref mount))
            {
                config.UseMount = mount;
                config.Save();
            }

            var mountIndex = Math.Max(0, mountChoices.FindIndex(m => m.Id == config.MountId));
            if (M3Widgets.RowCombo("Preferred mount", ref mountIndex, mountChoices.Count, i => mountChoices[i].Name,
                    "Falls back to Mount Roulette if it can't be used.", search: true) && mountIndex >= 0 && mountIndex < mountChoices.Count)
            {
                config.MountId = mountChoices[mountIndex].Id;
                config.Save();
            }

            var fly = config.Fly;
            if (M3Widgets.RowSwitch("Fly when possible", ref fly, "Only in zones where you have all aether currents."))
            {
                config.Fly = fly;
                config.Save();
            }
        }

        using (M3Card.Begin("set_log", "Hunting log", FontAwesomeIcon.Book, M3.AccentFor(3)))
        {
            var cont = config.LogContinueRanks;
            if (M3Widgets.RowSwitch("Continue into higher ranks", ref cont, "After the chosen rank, keep going up the log. Targets are always done lowest level first."))
            {
                config.LogContinueRanks = cont;
                config.Save();
            }

            var scan = config.ScanRange;
            if (M3Widgets.RowNumber("Look for targets within", ref scan, 10, 30, 300, "yalms",
                    "Any target mob the game has loaded this close counts, even over a hill or out of sight. Huntsman flies or walks to it."))
            {
                config.ScanRange = Math.Clamp(scan, 30, 300);
                config.Save();
            }

            var higher = config.LogAttemptHigherLevel;
            if (M3Widgets.RowSwitch("Attempt higher-level targets", ref higher, "Try hunting log targets above your level instead of skipping them. Expect to die more."))
            {
                config.LogAttemptHigherLevel = higher;
                config.Save();
            }

            var above = config.MaxLevelsAbove;
            if (M3Widgets.RowNumber("Allow mobs above my level by", ref above, 1, 0, 20, "levels",
                    "0 means only mobs at or below your level. Applies to farming, and to the log when the switch above is off."))
            {
                config.MaxLevelsAbove = Math.Clamp(above, 0, 20);
                config.Save();
            }
        }

        using (M3Card.Begin("set_finish", "When a hunt finishes", FontAwesomeIcon.FlagCheckered, M3.AccentFor(2)))
        {
            var finish = (int)config.FinishAction;
            if (M3Widgets.RowCombo("Then", ref finish, FinishActionNames.Length, i => FinishActionNames[i]))
            {
                config.FinishAction = (FinishAction)finish;
                config.Save();
            }

            if (config.FinishAction == FinishAction.Teleport)
            {
                var index = aetheryteChoices.FindIndex(a => a.Id == config.FinishAetheryteId);
                if (M3Widgets.RowCombo("Aetheryte", ref index, aetheryteChoices.Count,
                        i => $"{aetheryteChoices[i].Name} ({plugin.Mobs?.ZoneName(aetheryteChoices[i].TerritoryId) ?? ""})",
                        "Only aetherytes you have unlocked.", search: true) && index >= 0 && index < aetheryteChoices.Count)
                {
                    config.FinishAetheryteId = aetheryteChoices[index].Id;
                    config.Save();
                }
            }

            var bags = config.StopWhenBagsFull;
            if (M3Widgets.RowSwitch("Stop when bags are full", ref bags, "Then runs the action above."))
            {
                config.StopWhenBagsFull = bags;
                config.Save();
            }
        }
    }

    private static readonly string[] BreakActivityNames = ["Wander around a city", "Stand still where I am"];

    private void DrawHumanizer()
    {
        var c = plugin.Config;
        var changed = false;

        var on = c.HumanizerEnabled;
        if (M3Widgets.RowSwitch("Humanizer", ref on, "Master switch for everything on this page except Safety."))
        {
            c.HumanizerEnabled = on;
            changed = true;
        }

        using (M3Card.Begin("hum_pacing", "Pacing", FontAwesomeIcon.Stopwatch, M3.AccentFor(0)))
        {
            var pacing = c.PacingEnabled;
            if (M3Widgets.RowSwitch("Vary reaction times", ref pacing, "Wait a moment before engaging, after a kill and before teleporting. Mostly short, sometimes longer.", enabled: c.HumanizerEnabled))
            {
                c.PacingEnabled = pacing;
                changed = true;
            }

            var min = c.ReactionDelayMin;
            if (M3Widgets.RowNumber("Shortest delay", ref min, 0.5f, 0f, 30f, "%.1f", "s", null, c.HumanizerEnabled && c.PacingEnabled))
            {
                c.ReactionDelayMin = Math.Clamp(min, 0f, 30f);
                changed = true;
            }

            var max = c.ReactionDelayMax;
            if (M3Widgets.RowNumber("Longest delay", ref max, 0.5f, 0f, 60f, "%.1f", "s", null, c.HumanizerEnabled && c.PacingEnabled))
            {
                c.ReactionDelayMax = Math.Clamp(max, 0f, 60f);
                changed = true;
            }

            var targets = c.VaryTargets;
            if (M3Widgets.RowSwitch("Vary which mob to pull", ref targets, "Usually the nearest, sometimes the second or third nearest.", enabled: c.HumanizerEnabled))
            {
                c.VaryTargets = targets;
                changed = true;
            }

            var paths = c.VaryPaths;
            if (M3Widgets.RowSwitch("Vary paths", ref paths, "Aim a few yalms off each spot so repeat trips don't trace the same line.", enabled: c.HumanizerEnabled))
            {
                c.VaryPaths = paths;
                changed = true;
            }
        }

        using (M3Card.Begin("hum_breaks", "Breaks", FontAwesomeIcon.Coffee, M3.AccentFor(1)))
        {
            var breaks = c.BreaksEnabled;
            if (M3Widgets.RowSwitch("Take breaks", ref breaks, "After a random number of kills, stop for a random few minutes, then go back.", enabled: c.HumanizerEnabled))
            {
                c.BreaksEnabled = breaks;
                changed = true;
            }

            var enabled = c.HumanizerEnabled && c.BreaksEnabled;
            int lo = c.BreakEveryKillsMin, hi = c.BreakEveryKillsMax;
            if (M3Widgets.RowIntRange("Kills between breaks", ref lo, ref hi, 1, 500, supporting: "Picked at random in this range, again after every break.", enabled: enabled))
            {
                (c.BreakEveryKillsMin, c.BreakEveryKillsMax) = (Math.Min(lo, hi), Math.Max(lo, hi));
                changed = true;
            }

            lo = c.BreakMinutesMin;
            hi = c.BreakMinutesMax;
            if (M3Widgets.RowIntRange("Break length (minutes)", ref lo, ref hi, 1, 120, supporting: "Picked at random in this range.", enabled: enabled))
            {
                (c.BreakMinutesMin, c.BreakMinutesMax) = (Math.Min(lo, hi), Math.Max(lo, hi));
                changed = true;
            }

            var activity = (int)c.BreakActivity;
            if (M3Widgets.RowCombo("During a break", ref activity, BreakActivityNames.Length, i => BreakActivityNames[i], enabled: enabled))
            {
                c.BreakActivity = (BreakActivity)activity;
                changed = true;
            }

            if (c.BreakActivity == BreakActivity.WanderCity)
            {
                M3Text.Draw("Cities to visit (one is picked at random; you walk to random spots and stand a few seconds at each):", M3TextStyle.Muted, wrap: true);
                foreach (var (id, name) in Humanizer.BreakCities)
                {
                    var picked = c.BreakCities.Contains(id);
                    if (M3Widgets.Chip($"##city{id}", name, picked) && enabled)
                    {
                        if (picked)
                            c.BreakCities.Remove(id);
                        else
                            c.BreakCities.Add(id);
                        changed = true;
                    }

                    ImGui.SameLine();
                }

                ImGui.NewLine();
            }
        }

        using (M3Card.Begin("hum_dodge", "Dodging (BossMod)", FontAwesomeIcon.Running, M3.AccentFor(3)))
        {
            var vary = c.VaryDodging;
            if (M3Widgets.RowSwitch("Vary dodging each fight", ref vary,
                    "Each fight rolls its own movement and dodge delay and how much room to leave from danger. Only applies when BossMod fights. Longer delays mean more hits taken.",
                    enabled: c.HumanizerEnabled))
            {
                c.VaryDodging = vary;
                changed = true;
            }

            var enabled = c.HumanizerEnabled && c.VaryDodging;
            int lo = c.MoveDelayMin, hi = c.MoveDelayMax;
            if (M3Widgets.RowIntRange("Movement delay", ref lo, ref hi, 0, 2, supporting: "0 none, 1 = 0.5 s, 2 = 1 s.", enabled: enabled))
            {
                (c.MoveDelayMin, c.MoveDelayMax) = (Math.Min(lo, hi), Math.Max(lo, hi));
                changed = true;
            }

            lo = c.DodgeDelayMin;
            hi = c.DodgeDelayMax;
            if (M3Widgets.RowIntRange("Dodge delay", ref lo, ref hi, 0, 2, supporting: "0 none, 1 = 0.5 s, 2 = 1 s.", enabled: enabled))
            {
                (c.DodgeDelayMin, c.DodgeDelayMax) = (Math.Min(lo, hi), Math.Max(lo, hi));
                changed = true;
            }

            lo = c.CushionMin;
            hi = c.CushionMax;
            if (M3Widgets.RowIntRange("Extra room from danger", ref lo, ref hi, 0, 3, supporting: "0 none, 1 small, 2 medium, 3 large.", enabled: enabled))
            {
                (c.CushionMin, c.CushionMax) = (Math.Min(lo, hi), Math.Max(lo, hi));
                changed = true;
            }
        }

        using (M3Card.Begin("hum_invites", "Party invites", FontAwesomeIcon.UserTimes, M3.AccentFor(4)))
        {
            var decline = c.DeclinePartyInvites;
            if (M3Widgets.RowSwitch("Decline party invites while hunting", ref decline, "Presses No after a short random wait. Only while a hunt runs."))
            {
                c.DeclinePartyInvites = decline;
                changed = true;
            }

            var min = c.DeclineDelayMin;
            if (M3Widgets.RowNumber("Wait at least", ref min, 0.5f, 0f, 30f, "%.1f", "s", null, c.DeclinePartyInvites))
            {
                c.DeclineDelayMin = Math.Clamp(min, 0f, 30f);
                changed = true;
            }

            var max = c.DeclineDelayMax;
            if (M3Widgets.RowNumber("Wait at most", ref max, 0.5f, 0f, 60f, "%.1f", "s", null, c.DeclinePartyInvites))
            {
                c.DeclineDelayMax = Math.Clamp(max, 0f, 60f);
                changed = true;
            }

            var reply = c.DeclineReplyEnabled;
            if (M3Widgets.RowSwitch("Send a reply", ref reply, "A /tell to the inviter. {name} and {world} are filled in; start with / to use another channel, like /say.", enabled: c.DeclinePartyInvites))
            {
                c.DeclineReplyEnabled = reply;
                changed = true;
            }

            if (c.DeclinePartyInvites && c.DeclineReplyEnabled)
            {
                var text = c.DeclineReply;
                if (M3Widgets.RowText("Reply", ref text, "Sorry, busy right now!", null, 200))
                {
                    c.DeclineReply = text;
                    changed = true;
                }
            }
        }

        using (M3Card.Begin("hum_deaths", "Deaths", FontAwesomeIcon.HeartBroken, M3.AccentFor(5)))
        {
            var revive = c.AutoRevive;
            if (M3Widgets.RowSwitch("Revive and carry on", ref revive, "When knocked out, return to your home point and pick the hunt back up."))
            {
                c.AutoRevive = revive;
                changed = true;
            }

            var keep = c.KeepGoingAfterDeaths;
            if (M3Widgets.RowSwitch("Never stop for deaths", ref keep, "Keep going no matter how many times you are knocked out.", enabled: c.AutoRevive))
            {
                c.KeepGoingAfterDeaths = keep;
                changed = true;
            }

            var allowed = c.DeathsAllowed;
            if (M3Widgets.RowNumber("Deaths allowed", ref allowed, 1, 0, 50, null, "The hunt stops on the next one.", c.AutoRevive && !c.KeepGoingAfterDeaths))
            {
                c.DeathsAllowed = Math.Clamp(allowed, 0, 50);
                changed = true;
            }
        }

        using (M3Card.Begin("hum_safety", "Safety", FontAwesomeIcon.ShieldAlt, M3.AccentFor(2)))
        {
            var gm = c.StopOnGameMaster;
            if (M3Widgets.RowSwitch("Stop if a Game Master is nearby", ref gm))
            {
                c.StopOnGameMaster = gm;
                changed = true;
            }

            var duty = c.PauseInDuty;
            if (M3Widgets.RowSwitch("Pause inside duties", ref duty, "If you get pulled into a duty, wait until you leave it."))
            {
                c.PauseInDuty = duty;
                changed = true;
            }

            var stuck = c.StuckRescue;
            if (M3Widgets.RowSwitch("Unstick automatically", ref stuck, "With no progress for a while, teleport to the nearest aetheryte and try again. Stops after three tries."))
            {
                c.StuckRescue = stuck;
                changed = true;
            }

            var minutes = c.StuckMinutes;
            if (M3Widgets.RowNumber("Stuck after", ref minutes, 1, 1, 30, "min", null, c.StuckRescue))
            {
                c.StuckMinutes = Math.Clamp(minutes, 1, 30);
                changed = true;
            }

            var hours = c.SessionLimitHours;
            if (M3Widgets.RowNumber("Session limit", ref hours, 1, 0, 24, "h", "Stop after this many hours. 0 means no limit."))
            {
                c.SessionLimitHours = Math.Clamp(hours, 0, 24);
                changed = true;
            }
        }

        if (changed)
            c.Save();
    }

    private void DrawRequirements()
    {
        if (Requirements.AllMet)
            M3Widgets.Banner("##reqok", "Everything Huntsman needs is installed.", M3Severity.Success, FontAwesomeIcon.CheckCircle);
        else
            M3Widgets.Banner("##reqmissing", "Some plugins are missing. Add their repo under /xlsettings > Experimental, then install them from /xlplugins.",
                M3Severity.Warning, FontAwesomeIcon.ExclamationTriangle);
        M3Text.Draw("Huntsman doesn't bundle any of these. You install and update them yourself, so you always have the latest version.",
            M3TextStyle.Muted, wrap: true);
        ImGui.Spacing();

        using (M3Card.Begin("req_required", "Required", FontAwesomeIcon.CheckDouble, M3.AccentFor(0)))
            foreach (var r in Requirements.Required)
                DrawRequirement(r, required: true);

        using (M3Card.Begin("req_combat", "Combat: at least one", FontAwesomeIcon.FistRaised, M3.AccentFor(1)))
        {
            M3Text.Draw(Requirements.HasCombat ? "You have a combat plugin." : "Install one of these. Huntsman targets and moves; this plugin uses your skills.",
                Requirements.HasCombat ? M3TextStyle.Success : M3TextStyle.Muted, wrap: true);
            foreach (var r in Requirements.Combat)
                DrawRequirement(r, required: false);
        }
    }

    private static void DrawRequirement(PluginRequirement r, bool required)
    {
        using var id = ImRaii.PushId(r.Name);
        var version = r.LoadedVersion;
        var (state, color) = version != null
            ? ($"Installed · v{version}", M3.Scheme.Success)
            : r.InstalledButDisabled
                ? ("Installed but turned off", M3.Scheme.Warning)
                : (required ? "Missing" : "Not installed", required ? M3.Scheme.Error : M3.Scheme.OnSurfaceVariant);
        M3Widgets.RowValue(r.Name, state, r.Purpose, color: color);
        if (version == null)
        {
            M3Text.Draw($"Repo: {r.Repo}", M3TextStyle.Muted);
            ImGui.SameLine();
            if (M3Widgets.IconButton("##copy", FontAwesomeIcon.Copy, "Copy the repo URL"))
                ImGui.SetClipboardText(r.Repo);
        }
    }


    private void DrawAppearance()
    {
        var accent = plugin.Config.UiAccentColor;
        if (M3Widgets.RowColorChoices("Accent colour", ref accent, AccentPresets, "Used for buttons, highlights and the selected page."))
        {
            plugin.Config.UiAccentColor = accent;
            plugin.Config.Save();
        }

        var light = plugin.Config.UiLightTheme;
        if (M3Widgets.RowSwitch("Light theme", ref light))
        {
            plugin.Config.UiLightTheme = light;
            plugin.Config.Save();
        }

        var icons = plugin.Config.UiIconSidebar;
        if (M3Widgets.RowSwitch("Icon-only menu", ref icons, "Shrink the left menu to icons."))
        {
            plugin.Config.UiIconSidebar = icons;
            plugin.Config.Save();
        }
    }

    private void DrawDebug(MobDatabase db)
    {
        M3Widgets.RowValue("Mobs", db.Mobs.Count.ToString());
        M3Widgets.RowValue("With spawn points", db.Mobs.Values.Count(m => m.Spawns.Count > 0).ToString());
        M3Widgets.RowValue("With drops", db.Mobs.Values.Count(m => m.Drops.Count > 0).ToString());
        M3Widgets.RowValue("Items with a known source", db.DropItems.Count.ToString());
        M3Widgets.RowValue("In a hunting log", db.Mobs.Values.Count(m => m.LogEntries.Count > 0).ToString());
        M3Widgets.RowValue("Hunting logs loaded", db.HuntingLog.JobRanks.Count.ToString());
    }

    // ---------------------------------------------------------------- Names

    private static readonly Dictionary<uint, string> LogNameCache = new();

    private static string LogName(uint logId)
    {
        if (LogNameCache.TryGetValue(logId, out var name))
            return name;
        name = logId switch
        {
            10001 => "Maelstrom",
            10002 => "Order of the Twin Adder",
            10003 => "Immortal Flames",
            _ => Plugin.Data.GetExcelSheet<ClassJob>().TryGetRow(logId, out var job)
                ? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(job.Name.ExtractText())
                : $"Log {logId}",
        };
        LogNameCache[logId] = name;
        return name;
    }

    private static string LogShortName(uint logId) => logId switch
    {
        10001 => "Maelstrom",
        10002 => "Twin Adder",
        10003 => "Immortal Flames",
        _ => Plugin.Data.GetExcelSheet<ClassJob>().TryGetRow(logId, out var job) ? job.Abbreviation.ExtractText() : LogName(logId),
    };
}
