// Map coordinate maths and aetheryte map positions follow GatherBuddyReborn
// (https://github.com/FFXIV-CombatReborn/GatherBuddyReborn), Apache-2.0.

using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Lumina.Excel.Sheets;

namespace Huntsman.Automation;

/// <summary>An aetheryte you can teleport to, with its position in map coordinates.</summary>
public sealed record AetheryteSpot(uint Id, string Name, uint TerritoryId, Vector2 MapPos);

/// <summary>Converts between map coordinates (what the in-game map shows) and world positions, and finds aetherytes.</summary>
public sealed class WorldMap
{
    private const double Factor = 0.019999999552965164d;

    private readonly Dictionary<uint, (uint SizeFactor, int OffsetX, int OffsetY)> maps = new();
    private readonly Dictionary<uint, List<AetheryteSpot>> aetherytes = new();

    public WorldMap()
    {
        foreach (var t in Plugin.Data.GetExcelSheet<TerritoryType>())
            if (t.Map.ValueNullable is { } map && map.SizeFactor > 0)
                maps[t.RowId] = (map.SizeFactor, map.OffsetX, map.OffsetY);

        var markers = Plugin.Data.GetSubrowExcelSheet<MapMarker>().SelectMany(m => m)
            .Where(m => m.DataType == 3)
            .GroupBy(m => m.DataKey.RowId)
            .ToDictionary(g => g.Key, g => g.First());

        foreach (var a in Plugin.Data.GetExcelSheet<Aetheryte>())
        {
            if (!a.IsAetheryte || a.Territory.RowId == 0 || !markers.TryGetValue(a.RowId, out var marker))
                continue;
            if (!maps.TryGetValue(a.Territory.RowId, out var m))
                continue;
            var pos = new Vector2(MarkerToMap(marker.X, m.SizeFactor), MarkerToMap(marker.Y, m.SizeFactor));
            var name = a.PlaceName.ValueNullable?.Name.ExtractText() ?? $"Aetheryte {a.RowId}";
            if (!aetherytes.TryGetValue(a.Territory.RowId, out var list))
                aetherytes[a.Territory.RowId] = list = [];
            list.Add(new AetheryteSpot(a.RowId, name, a.Territory.RowId, pos));
        }
    }

    /// <summary>World X/Z for a map position. Height is unknown, so Y is left at 0; ask the navmesh for the floor.</summary>
    public Vector2? MapToWorld(uint territoryId, Vector2 mapPos)
    {
        if (!maps.TryGetValue(territoryId, out var m))
            return null;
        return new Vector2(ToWorld(mapPos.X, m.SizeFactor, m.OffsetX), ToWorld(mapPos.Y, m.SizeFactor, m.OffsetY));
    }

    public Vector2? WorldToMap(uint territoryId, Vector3 world)
    {
        if (!maps.TryGetValue(territoryId, out var m))
            return null;
        return new Vector2(ToMap(world.X, m.SizeFactor, m.OffsetX), ToMap(world.Z, m.SizeFactor, m.OffsetY));
    }

    /// <summary>The unlocked aetheryte in a zone closest to a map position, or null if none is unlocked.</summary>
    public AetheryteSpot? ClosestUnlockedAetheryte(uint territoryId, Vector2 mapPos)
        => aetherytes.TryGetValue(territoryId, out var list)
            ? list.Where(a => GameActions.IsAetheryteUnlocked(a.Id)).OrderBy(a => Vector2.Distance(a.MapPos, mapPos)).FirstOrDefault()
            : null;

    /// <summary>Every aetheryte you have unlocked, sorted by name.</summary>
    public IReadOnlyList<AetheryteSpot> UnlockedAetherytes()
        => aetherytes.Values.SelectMany(l => l).Where(a => GameActions.IsAetheryteUnlocked(a.Id)).OrderBy(a => a.Name).ToList();

    public bool HasAetheryte(uint territoryId) => aetherytes.ContainsKey(territoryId);

    private static float MarkerToMap(double coord, double scale) => (int)(2 * coord / scale + 100.9) / 100f;

    private static float ToWorld(float mapCoord, uint sizeFactor, int offset)
        => (float)((mapCoord - 1.0d - Factor * offset - 2048.0d / sizeFactor) / Factor);

    private static float ToMap(float worldCoord, uint sizeFactor, int offset)
        => (float)(Factor * offset + 2048.0d / sizeFactor + Factor * worldCoord + 1.0d);
}
