using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Lumina.Excel.Sheets;

namespace Huntsman.Automation;

/// <summary>A place in a city worth standing at during a break: a summoning bell, a market board, a vendor or the aetheryte.</summary>
public sealed record CitySpot(ulong ObjectId, string Name, Vector3 Position);

/// <summary>
/// Finds break spots among the objects the game has loaded around you, so a break walks between real places
/// (bells, market boards, shops, the aetheryte) instead of random points that can end at a wall.
/// </summary>
public static class CitySpots
{
    private const uint GilShopFirst = 0x40000;
    private const uint GilShopLast = 0x4FFFF;
    private static readonly uint[] BellAndBoardIds = [2000401, 2000441, 2000402, 2000442];

    private static HashSet<string>? usefulObjectNames;
    private static readonly Dictionary<uint, bool> vendorCache = new();

    /// <summary>Spots within <paramref name="range"/> yalms, nearest first.</summary>
    public static List<CitySpot> Find(Vector3 from, float range)
    {
        usefulObjectNames ??= BuildObjectNames();
        var spots = new List<CitySpot>();
        foreach (var o in Plugin.ObjectTable)
        {
            if (Vector3.Distance(o.Position, from) > range || !IsUseful(o))
                continue;
            spots.Add(new CitySpot(o.GameObjectId, o.Name.TextValue, o.Position));
        }

        return spots.OrderBy(s => Vector3.Distance(s.Position, from)).ToList();
    }

    private static bool IsUseful(IGameObject o) => o.ObjectKind switch
    {
        ObjectKind.Aetheryte => true,
        ObjectKind.EventObj => BellAndBoardIds.Contains(o.BaseId) || usefulObjectNames!.Contains(o.Name.TextValue),
        ObjectKind.EventNpc => IsVendor(o.BaseId),
        _ => false,
    };

    /// <summary>An NPC with a gil shop.</summary>
    private static bool IsVendor(uint npcId)
    {
        if (vendorCache.TryGetValue(npcId, out var known))
            return known;
        var vendor = Plugin.Data.GetExcelSheet<ENpcBase>().TryGetRow(npcId, out var npc)
                     && npc.ENpcData.Any(d => d.RowId is >= GilShopFirst and <= GilShopLast);
        vendorCache[npcId] = vendor;
        return vendor;
    }

    private static HashSet<string> BuildObjectNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sheet = Plugin.Data.GetExcelSheet<EObjName>();
        foreach (var id in BellAndBoardIds)
            if (sheet.TryGetRow(id, out var row) && row.Singular.ExtractText() is { Length: > 0 } name)
                names.Add(name);
        return names;
    }
}
