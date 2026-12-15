using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using LuminaSupplemental.Excel.Model;
using LuminaSupplemental.Excel.Services;
using Newtonsoft.Json;

namespace Huntsman.Data;

/// <summary>
/// Joins every mob data source into one record per BNpcName id:
/// game sheets (names, zones, items), LuminaSupplemental (spawn points, drops) and the hunting log file.
/// Built once, off the main thread, and read-only afterwards.
/// </summary>
public sealed class MobDatabase
{
    /// <summary>Spawn points closer than this (map units) count as one camp.</summary>
    private const float CampRadius = 3.0f;

    public IReadOnlyDictionary<uint, MobRecord> Mobs { get; }
    public IReadOnlyList<MobRecord> Sorted { get; }
    public HuntingLogData HuntingLog { get; }

    private readonly Dictionary<uint, List<uint>> mobsByItem;
    private readonly Dictionary<uint, string> itemNames;
    private readonly Dictionary<uint, string> zoneNames;

    private MobDatabase(Dictionary<uint, MobRecord> mobs, HuntingLogData log, Dictionary<uint, List<uint>> mobsByItem,
        Dictionary<uint, string> itemNames, Dictionary<uint, string> zoneNames)
    {
        Mobs = mobs;
        Sorted = mobs.Values.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
        HuntingLog = log;
        this.mobsByItem = mobsByItem;
        this.itemNames = itemNames;
        this.zoneNames = zoneNames;
    }

    /// <summary>Every item with at least one known mob source, sorted by name.</summary>
    public IReadOnlyList<(uint Id, string Name)> DropItems { get; private init; } = [];

    public string ItemName(uint itemId) => itemNames.GetValueOrDefault(itemId, $"Item {itemId}");
    public string ZoneName(uint territoryId) => zoneNames.GetValueOrDefault(territoryId, $"Zone {territoryId}");

    /// <summary>Mobs known to drop an item. Empty when no source is known.</summary>
    public IEnumerable<MobRecord> MobsDropping(uint itemId)
        => mobsByItem.TryGetValue(itemId, out var ids) ? ids.Select(id => Mobs[id]) : [];

    /// <summary>Case-insensitive search on mob name, zone or drop name.</summary>
    public IEnumerable<MobRecord> Search(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return Sorted;

        return Sorted.Where(m => m.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
                              || m.ZoneSummary.Contains(text, StringComparison.OrdinalIgnoreCase)
                              || m.DropSummary.Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    public static MobDatabase Build(IDataManager data, string huntingLogPath, string levelsPath, IPluginLog log)
    {
        var gameData = data.GameData;
        var language = gameData.Options.DefaultExcelLanguage;
        var names = data.GetExcelSheet<BNpcName>();
        var territories = data.GetExcelSheet<TerritoryType>();
        var items = data.GetExcelSheet<Item>();

        var mobs = new Dictionary<uint, MobRecord>();
        MobRecord? Get(uint nameId)
        {
            if (mobs.TryGetValue(nameId, out var mob))
                return mob;
            if (!names.TryGetRow(nameId, out var row))
                return null;
            var name = TitleCase(row.Singular.ExtractText());
            if (name.Length == 0)
                return null;
            mob = new MobRecord { NameId = nameId, Name = name };
            mobs.Add(nameId, mob);
            return mob;
        }

        var zoneNames = new Dictionary<uint, string>();
        string Zone(uint territoryId)
        {
            if (zoneNames.TryGetValue(territoryId, out var z))
                return z;
            z = territories.TryGetRow(territoryId, out var t) ? t.PlaceName.ValueNullable?.Name.ExtractText() ?? string.Empty : string.Empty;
            if (z.Length == 0)
                z = $"Zone {territoryId}";
            zoneNames[territoryId] = z;
            return z;
        }

        // Spawn points
        var spawns = CsvLoader.LoadResource<MobSpawnPosition>(CsvLoader.MobSpawnResourceName, true, out _, out var spawnErrors, gameData, language) ?? [];
        foreach (var s in spawns)
        {
            var mob = Get(s.BNpcNameId);
            if (mob == null)
                continue;
            mob.BaseIds.Add(s.BNpcBaseId);
            mob.Spawns.Add(new SpawnPoint(s.BNpcBaseId, s.TerritoryTypeId, new Vector2(s.Position.X, s.Position.Y), s.Position.Z));
        }

        // Drops
        var mobsByItem = new Dictionary<uint, List<uint>>();
        var itemNames = new Dictionary<uint, string>();
        var drops = CsvLoader.LoadResource<MobDrop>(CsvLoader.MobDropResourceName, true, out _, out var dropErrors, gameData, language) ?? [];
        foreach (var d in drops)
        {
            var mob = Get(d.BNpcNameId);
            if (mob == null || mob.Drops.Contains(d.ItemId))
                continue;
            mob.Drops.Add(d.ItemId);
            if (!mobsByItem.TryGetValue(d.ItemId, out var list))
                mobsByItem[d.ItemId] = list = [];
            list.Add(mob.NameId);
            if (!itemNames.ContainsKey(d.ItemId) && items.TryGetRow(d.ItemId, out var item))
                itemNames[d.ItemId] = item.Name.ExtractText();
        }

        // Hunting log
        var huntingLog = File.Exists(huntingLogPath)
            ? JsonConvert.DeserializeObject<HuntingLogData>(File.ReadAllText(huntingLogPath)) ?? new HuntingLogData()
            : new HuntingLogData();
        foreach (var (logId, ranks) in huntingLog.JobRanks)
        {
            for (var rank = 0; rank < ranks.Count; rank++)
            foreach (var task in ranks[rank].Tasks)
            foreach (var monster in task.Monsters)
            {
                var mob = Get(monster.Id);
                if (mob == null)
                    continue;
                var inDuty = monster.Locations.Count > 0 && monster.Locations.All(l => l.Zone != 0);
                mob.LogEntries.Add(new LogEntry(logId, rank + 1, task.Name, monster.Count, inDuty));

                // Mobs with no known spawns still get the log's coordinates, so the UI can point at them.
                if (mob.Spawns.Count == 0)
                    foreach (var l in monster.Locations.Where(l => l.Zone == 0))
                        mob.Spawns.Add(new SpawnPoint(0, l.Terri, new Vector2(l.xCoord, l.yCoord), 0));
            }
        }

        // Mob levels (Teamcraft monsters.json, reduced to min and max per BNpcName id)
        if (File.Exists(levelsPath))
        {
            var levels = JsonConvert.DeserializeObject<Dictionary<uint, int[]>>(File.ReadAllText(levelsPath)) ?? new();
            foreach (var (nameId, range) in levels)
                if (range.Length == 2 && mobs.TryGetValue(nameId, out var leveled))
                    (leveled.MinLevel, leveled.MaxLevel) = (range[0], range[1]);
        }

        foreach (var mob in mobs.Values)
        {
            foreach (var group in mob.Spawns.GroupBy(s => s.TerritoryId))
                mob.Camps.Add(FindCamp(group.Key, Zone(group.Key), group.ToList()));
            mob.Camps.Sort((a, b) => b.SpawnCount.CompareTo(a.SpawnCount));
            mob.ZoneSummary = string.Join(", ", mob.Camps.Select(c => c.ZoneName).Distinct());
            mob.DropSummary = string.Join(", ", mob.Drops.Select(i => itemNames.GetValueOrDefault(i, string.Empty)).Where(n => n.Length > 0));
        }

        log.Information($"Huntsman: {mobs.Count} mobs, {spawns.Count} spawn points, {drops.Count} drop links " +
                        $"({spawnErrors.Count + dropErrors.Count} CSV errors).");
        return new MobDatabase(mobs, huntingLog, mobsByItem, itemNames, zoneNames)
        {
            DropItems = mobsByItem.Keys
                .Select(id => (id, itemNames.GetValueOrDefault(id, string.Empty)))
                .Where(x => x.Item2.Length > 0)
                .OrderBy(x => x.Item2, StringComparer.OrdinalIgnoreCase)
                .ToList(),
        };
    }

    /// <summary>The spawn point with the most neighbours within <see cref="CampRadius"/>, averaged with those neighbours.</summary>
    internal static Camp FindCamp(uint territoryId, string zoneName, List<SpawnPoint> points)
    {
        var best = points[0];
        var bestCount = 0;
        foreach (var p in points)
        {
            var count = points.Count(q => Vector2.Distance(p.MapPos, q.MapPos) <= CampRadius);
            if (count > bestCount)
            {
                best = p;
                bestCount = count;
            }
        }

        var near = points.Where(q => Vector2.Distance(best.MapPos, q.MapPos) <= CampRadius).ToList();
        var centre = near.Aggregate(Vector2.Zero, (sum, q) => sum + q.MapPos) / near.Count;
        return new Camp(territoryId, zoneName, centre, points.Count);
    }

    private static string TitleCase(string s)
        => s.Length == 0 ? s : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s);
}
