using System.Numerics;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Lumina.Excel.Sheets;

namespace Huntsman.Game;

public static class MapFlag
{
    /// <summary>Opens the map with a flag on a map coordinate in a zone.</summary>
    public static bool Open(uint territoryId, Vector2 mapPos)
    {
        var territories = Plugin.Data.GetExcelSheet<TerritoryType>();
        if (!territories.TryGetRow(territoryId, out var territory))
            return false;

        var link = new MapLinkPayload(territoryId, territory.Map.RowId, mapPos.X, mapPos.Y);
        return Plugin.GameGui.OpenMapWithMapLink(link);
    }
}
