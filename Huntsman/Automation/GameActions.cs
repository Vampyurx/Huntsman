// Mount, teleport and flying checks follow Questionable's GameFunctions and AetheryteFunctions
// (https://github.com/PunishXIV/Questionable), AGPL-3.0.

using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace Huntsman.Automation;

/// <summary>Small wrappers around game actions the hunt engine needs.</summary>
public static unsafe class GameActions
{
    private const uint TeleportAction = 5;
    private const uint ReturnAction = 6;
    private const uint MountRoulette = 9;
    private const uint Dismount = 23;

    private static Dictionary<uint, uint>? aetherCurrentSets;

    public static bool InCombat => Plugin.Condition[ConditionFlag.InCombat];
    public static bool InDuty => Plugin.Condition[ConditionFlag.BoundByDuty] || Plugin.Condition[ConditionFlag.BoundByDuty56] || Plugin.Condition[ConditionFlag.BoundByDuty95];
    public static bool Mounted => Plugin.Condition[ConditionFlag.Mounted];
    public static bool Flying => Plugin.Condition[ConditionFlag.InFlight] || Plugin.Condition[ConditionFlag.Diving];

    /// <summary>Loading screens, teleport casts, cutscenes: anything where we should just wait.</summary>
    public static bool Busy => Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51]
                               || Plugin.Condition[ConditionFlag.Casting] || Plugin.Condition[ConditionFlag.OccupiedInCutSceneEvent]
                               || Plugin.Condition[ConditionFlag.WatchingCutscene] || Plugin.Condition[ConditionFlag.Jumping]
                               || Plugin.Condition[ConditionFlag.Unconscious] || Plugin.ObjectTable.LocalPlayer == null;

    public static bool IsFlyingUnlocked(uint territoryId)
    {
        aetherCurrentSets ??= Plugin.Data.GetExcelSheet<TerritoryType>()
            .Where(t => t.RowId > 0 && t.AetherCurrentCompFlgSet.RowId > 0)
            .ToDictionary(t => t.RowId, t => t.AetherCurrentCompFlgSet.RowId);
        var player = PlayerState.Instance();
        return player != null && aetherCurrentSets.TryGetValue(territoryId, out var set) && player->IsAetherCurrentZoneComplete(set);
    }

    public static bool CanMount => ActionManager.Instance()->GetActionStatus(ActionType.GeneralAction, MountRoulette) == 0;

    /// <summary>Uses the chosen mount, or Mount Roulette when none is set or it is not unlocked.</summary>
    public static bool Mount(uint mountId)
    {
        if (Mounted)
            return true;
        var am = ActionManager.Instance();
        var player = PlayerState.Instance();
        if (mountId != 0 && player != null && player->IsMountUnlocked(mountId) && am->GetActionStatus(ActionType.Mount, mountId) == 0)
            return am->UseAction(ActionType.Mount, mountId);
        return am->GetActionStatus(ActionType.GeneralAction, MountRoulette) == 0 && am->UseAction(ActionType.GeneralAction, MountRoulette);
    }

    /// <summary>Dismounts. When flying, the game lands first.</summary>
    public static bool Unmount()
    {
        if (!Mounted)
            return true;
        var am = ActionManager.Instance();
        return am->GetActionStatus(ActionType.GeneralAction, Dismount) == 0 && am->UseAction(ActionType.GeneralAction, Dismount);
    }

    public static bool IsAetheryteUnlocked(uint aetheryteId)
    {
        var ui = UIState.Instance();
        return ui != null && ui->IsAetheryteUnlocked(aetheryteId);
    }

    public static bool CanTeleport => ActionManager.Instance()->GetActionStatus(ActionType.Action, TeleportAction) == 0;

    public static bool Teleport(uint aetheryteId) => CanTeleport && Telepo.Instance()->Teleport(aetheryteId, 0);

    /// <summary>Casts Return (to your home point).</summary>
    public static bool Return()
    {
        var am = ActionManager.Instance();
        return am->GetActionStatus(ActionType.Action, ReturnAction) == 0 && am->UseAction(ActionType.Action, ReturnAction);
    }

    public static int FreeBagSlots
    {
        get
        {
            var inventory = InventoryManager.Instance();
            return inventory == null ? int.MaxValue : (int)inventory->GetEmptySlotsInBag();
        }
    }

    public static int InventoryCount(uint itemId)
    {
        var inventory = InventoryManager.Instance();
        return inventory == null ? 0 : inventory->GetInventoryItemCount(itemId) + inventory->GetInventoryItemCount(itemId, true);
    }

    /// <summary>Role from ClassJob: 1 tank, 2 melee, 3 ranged, 4 healer.</summary>
    public static byte Role => Plugin.ObjectTable.LocalPlayer?.ClassJob.ValueNullable?.Role ?? 2;

    public static bool IsDead => Plugin.ObjectTable.LocalPlayer is { } p && (p.IsDead || p.CurrentHp == 0);
}
