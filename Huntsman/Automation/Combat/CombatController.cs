// Ported from Questionable's CombatController (https://github.com/PunishXIV/Questionable), AGPL-3.0:
// kill priorities (enemies attacking us first, then the mobs we want, nearest first), FATE mob skipping,
// role-based attack range and moving into range. Quest-specific parts are removed and the
// "is this one of ours" test uses Huntsman's mob ids.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Huntsman.Automation.Ipc;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace Huntsman.Automation.Combat;

/// <summary>Picks targets, moves into range and keeps a combat module running until the fight is over.</summary>
public sealed class CombatController(NavmeshIpc navmesh, IReadOnlyList<ICombatModule> modules)
{
    public enum Status
    {
        Fighting,
        Moving,
        Done,
        Failed,
    }

    /// <summary>How far away a hunted mob may be and still be picked. Mobs attacking us count at any range.</summary>
    public float WantedRange { get; set; } = 150f;
    private const float RecheckDistanceSeconds = 2f;

    private ICombatModule? module;
    private HashSet<uint> wanted = [];
    private Func<bool> wantMore = () => true;
    private bool wantMoreNow = true;
    private bool wasInCombat;
    private DateTime lastMove = DateTime.MinValue;
    private DateTime startedAt;

    public ICombatModule? ActiveModule => module;
    public string LastError { get; private set; } = string.Empty;

    /// <summary>The module the user picked, or the first available one for Auto.</summary>
    public ICombatModule? Pick(CombatPlugin choice)
        => choice == CombatPlugin.Auto
            ? modules.FirstOrDefault(m => m.IsAvailable)
            : modules.FirstOrDefault(m => m.Kind == choice && m.IsAvailable);

    /// <param name="stillWanted">False once the goal is met: from then on only mobs attacking us are fought.</param>
    public bool Start(CombatPlugin choice, IEnumerable<uint> wantedNameIds, Func<bool>? stillWanted = null)
    {
        Stop();
        module = Pick(choice);
        if (module == null)
        {
            LastError = choice == CombatPlugin.Auto
                ? "No combat plugin found. Install BossMod, Wrath Combo or Rotation Solver Reborn."
                : $"{choice} is not installed or not responding.";
            return false;
        }

        if (!module.Start())
        {
            LastError = $"{module.Name} would not start.";
            module = null;
            return false;
        }

        wanted = wantedNameIds.ToHashSet();
        wantMore = stillWanted ?? (() => true);
        wantMoreNow = wantMore();
        wasInCombat = GameActions.InCombat;
        startedAt = DateTime.Now;
        return true;
    }

    public void Stop()
    {
        module?.Stop();
        module = null;
        wasInCombat = false;
    }

    public Status Update()
    {
        if (module == null)
            return Status.Done;
        if (!module.IsActive)
        {
            LastError = $"{module.Name} stopped fighting for us.";
            return Status.Failed;
        }

        // Checked once per frame: once the goal is met, stop pulling more of the mob (still finish what attacks us).
        wantMoreNow = wantMore();
        var target = Plugin.Targets.Target;
        if (!wantMoreNow && target != null && Priority(target) == 0)
        {
            Plugin.Targets.Target = null;
            target = null;
        }

        var next = FindNextTarget();
        if (target == null || target is IBattleNpc { IsDead: true } || (next != null && !next.Equals(target) && Priority(next) > Priority(target)))
        {
            if (next != null)
            {
                Plugin.Targets.Target = next;
                target = next;
            }
            else if (target != null)
            {
                Plugin.Targets.Target = null;
                target = null;
            }
        }

        if (target != null && MoveIntoRange(target))
            return Status.Moving;

        if (GameActions.InCombat)
        {
            wasInCombat = true;
            return Status.Fighting;
        }

        // Out of combat: done once we have fought, or once there is nothing left to pull.
        if (wasInCombat || target == null)
            return Status.Done;

        // A target that never pulls (out of reach, bugged) would hang us; give up on it after a while.
        if (DateTime.Now - startedAt > TimeSpan.FromSeconds(45))
        {
            LastError = "Could not reach the target.";
            return Status.Failed;
        }

        return Status.Fighting;
    }

    /// <summary>The best living target nearby: things attacking us first, then the mobs we are hunting.</summary>
    public IGameObject? FindNextTarget()
    {
        var me = Plugin.ObjectTable.LocalPlayer;
        if (me == null)
            return null;
        return Plugin.ObjectTable
            .Select(o => (Obj: o, Priority: Priority(o), Distance: Vector3.Distance(o.Position, me.Position)))
            .Where(x => x.Priority >= 200 || (x.Priority > 0 && x.Distance <= WantedRange))
            .OrderByDescending(x => x.Priority)
            .ThenBy(x => x.Distance)
            .Select(x => x.Obj)
            .FirstOrDefault();
    }

    /// <summary>Living, targetable mobs we are hunting within <paramref name="range"/> of a point. Skips mobs others are fighting.</summary>
    public static IEnumerable<IBattleNpc> FindWanted(IReadOnlySet<uint> nameIds, Vector3 from, float range)
        => Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => nameIds.Contains(n.NameId) && IsFreeToAttack(n) && Vector3.Distance(n.Position, from) <= range)
            .OrderBy(n => Vector3.Distance(n.Position, from));

    private int Priority(IGameObject obj)
    {
        if (obj is not IBattleNpc npc || npc.IsDead || !npc.IsTargetable)
            return 0;
        if (npc.BattleNpcKind is not (BattleNpcSubKind.Combatant or BattleNpcSubKind.BNpcPart))
            return 0;

        var me = Plugin.ObjectTable.LocalPlayer;
        if (IsHater(npc) || (me != null && npc.TargetObjectId == me.GameObjectId))
            return 200;
        if (wantMoreNow && wanted.Contains(npc.NameId) && IsFreeToAttack(npc))
            return 100;
        return 0;
    }

    private static unsafe bool IsFreeToAttack(IBattleNpc npc)
    {
        if (npc.IsDead || !npc.IsTargetable)
            return false;
        var s = (GameObjectStruct*)npc.Address;
        if (s->FateId != 0)
            return false;                      // FATE mobs need level sync and don't count the same

        // Someone else is fighting it: it is theirs.
        return !npc.StatusFlags.HasFlag(StatusFlags.InCombat) || IsHater(npc);
    }

    private static unsafe bool IsHater(IGameObject obj)
    {
        var haters = UIState.Instance()->Hater;
        for (var i = 0; i < haters.HaterCount; i++)
            if (haters.Haters[i].EntityId == obj.EntityId)
                return true;
        return false;
    }

    /// <summary>Walks into attack range. Returns true while moving.</summary>
    private bool MoveIntoRange(IGameObject target)
    {
        var me = Plugin.ObjectTable.LocalPlayer;
        if (me == null)
            return false;

        if (navmesh.IsBusy)
        {
            if ((DateTime.Now - lastMove).TotalSeconds < RecheckDistanceSeconds)
                return true;
        }

        var hitbox = me.HitboxRadius + target.HitboxRadius;
        var range = GameActions.Role is 3 or 4 ? 20f : 2.9f;
        var distance = Vector3.Distance(me.Position, target.Position) - hitbox;
        if (distance < range)
        {
            if (navmesh.IsBusy)
                navmesh.Stop();
            return false;
        }

        if ((DateTime.Now - lastMove).TotalSeconds < RecheckDistanceSeconds)
            return true;
        lastMove = DateTime.Now;
        navmesh.MoveCloseTo(target.Position, GameActions.Flying, Math.Max(range + hitbox - 0.5f, 1f));
        return true;
    }
}
