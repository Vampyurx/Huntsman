using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using Huntsman.Automation.Combat;
using Huntsman.Automation.Ipc;
using Huntsman.Data;

namespace Huntsman.Automation;

/// <summary>
/// The hunt loop. Runs on the framework thread, one step per frame:
/// plan → teleport → wait for zone → mount → travel to camp → search → approach → fight → loot → (goal met? next goal : search).
/// </summary>
public sealed class HuntEngine : IDisposable
{
    public enum State
    {
        Idle,
        Planning,
        Teleporting,
        WaitingForZone,
        Mounting,
        Travelling,
        Searching,
        Approaching,
        Fighting,
        Looting,
        Waiting,
        Finishing,
        BreakTravel,
        BreakArrive,
        OnBreak,
        Dead,
    }

    private const float SpotRadius = 5f;          // map units around the camp centre to patrol
    private const float ArriveDistance = 6f;      // yalms
    private static readonly TimeSpan ZoneTimeout = TimeSpan.FromMinutes(6);
    private static readonly TimeSpan RespawnWait = TimeSpan.FromSeconds(20);

    private readonly Plugin plugin;
    private readonly NavmeshIpc navmesh;
    private readonly CombatController combat;
    private readonly WorldMap map;
    private readonly Humanizer humanizer;

    private readonly List<HuntGoal> goals = [];
    private HuntGoal? goal;
    private MobRecord? mob;
    private Camp? camp;
    private AetheryteSpot? aetheryte;
    private HashSet<uint> wantedIds = [];
    private List<Vector2> patrol = [];            // world X/Z
    private int patrolIndex;
    private Vector3? destination;
    private int moveAttempts;
    private IBattleNpc? quarry;
    private DateTime stateSince = DateTime.Now;
    private DateTime nextAction = DateTime.MinValue;
    private readonly HashSet<HuntGoal> skipped = [];
    private readonly HashSet<Camp> emptyCamps = [];
    private int lockedNoticeRank = -1;
    private int deaths;
    private DateTime reviveAt;

    // Humanizer and safety
    private DateTime pauseUntil = DateTime.MinValue;
    private DateTime runStartedAt;
    private DateTime lastProgress;
    private DateTime lastSafetyCheck = DateTime.MinValue;
    private int rescues;
    private bool forceTeleport;
    private int killsSinceBreak;
    private int killsUntilBreak;
    private DateTime breakEndsAt;
    private (uint AetheryteId, string Name)? breakCity;
    private Vector3? wanderTarget;
    private DateTime wanderPauseUntil;
    private ulong spotId;
    private ulong lastSpotId;
    private DateTime lastChasePath = DateTime.MinValue;

    public HuntEngine(Plugin plugin, NavmeshIpc navmesh, CombatController combat, WorldMap map)
    {
        this.plugin = plugin;
        this.navmesh = navmesh;
        this.combat = combat;
        this.map = map;
        humanizer = new Humanizer(plugin.Config);
        Plugin.Framework.Update += OnUpdate;
    }

    public State Current { get; private set; } = State.Idle;
    public bool Running => Current != State.Idle;
    public string Status { get; private set; } = "Not running.";
    public HuntGoal? CurrentGoal => goal;
    public IReadOnlyList<HuntGoal> Goals => goals;
    public string? CurrentMob => mob?.Name;
    public string? CurrentZone => camp?.ZoneName;

    /// <summary>Why the last run stopped, if it stopped on a problem.</summary>
    public string? LastProblem { get; private set; }

    /// <summary>How the last run finished, when it finished normally.</summary>
    public string? LastResult { get; private set; }

    /// <summary>Checks what a run needs. Returns a reason it can't start, or null.</summary>
    public string? CheckReady()
    {
        if (plugin.Mobs == null)
            return "The mob database is still loading.";
        if (!navmesh.IsInstalled)
            return "vnavmesh is not installed. Huntsman uses it to move.";
        if (combat.Pick(plugin.Config.CombatPlugin) == null)
            return plugin.Config.CombatPlugin == CombatPlugin.Auto
                ? "No combat plugin found. Install BossMod, Wrath Combo or Rotation Solver Reborn."
                : $"{plugin.Config.CombatPlugin} is not installed or not responding.";
        return null;
    }

    public bool Start(IEnumerable<HuntGoal> newGoals)
    {
        Stop(null);
        var problem = CheckReady();
        if (problem != null)
        {
            LastProblem = problem;
            Plugin.Chat.PrintError($"[Huntsman] {problem}");
            return false;
        }

        goals.AddRange(newGoals);
        if (goals.Count == 0)
            return false;
        LastProblem = null;
        LastResult = null;
        runStartedAt = lastProgress = DateTime.Now;
        rescues = 0;
        killsSinceBreak = 0;
        killsUntilBreak = humanizer.RollKillsUntilBreak();
        pauseUntil = DateTime.MinValue;
        deaths = 0;
        Set(State.Planning, "Planning the route.");
        return true;
    }

    public void Stop(string? problem = "Stopped.") => Stop(problem, isProblem: problem != "Stopped.");

    private void Stop(string? message, bool isProblem)
    {
        if (Current != State.Idle && message != null)
        {
            LastProblem = isProblem ? message : null;
            LastResult = isProblem ? null : message;
            Plugin.Chat.Print($"[Huntsman] {message}");
        }

        navmesh.Stop();
        combat.Stop();
        goals.Clear();
        skipped.Clear();
        emptyCamps.Clear();
        lockedNoticeRank = -1;
        goal = null;
        mob = null;
        camp = null;
        quarry = null;
        landStart = null;
        landTries = 0;
        nudging = false;
        Current = State.Idle;
        Status = message ?? "Not running.";
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Stop(null);
    }

    private void Set(State state, string status)
    {
        if (state != Current)
            lastProgress = DateTime.Now;
        if (state != Current)
            Plugin.Log.Debug($"Hunt: {Current} -> {state} ({status})");
        Current = state;
        Status = status;
        stateSince = DateTime.Now;
    }

    private TimeSpan InState => DateTime.Now - stateSince;

    private string finishMessage = string.Empty;
    private bool finishActionUsed;

    /// <summary>All goals handled: run the "when finished" setting, then stop.</summary>
    private void Finish(string message)
    {
        finishMessage = message;
        finishActionUsed = false;
        navmesh.Stop();
        combat.Stop();
        if (plugin.Config.FinishAction == FinishAction.StayPut)
        {
            Stop(message, isProblem: false);
            return;
        }

        Set(State.Finishing, "Finished. Heading off.");
    }

    private void FinishUp()
    {
        if (finishActionUsed)
        {
            // Wait for the cast to start, then hand back control.
            if (GameActions.Busy || InState > TimeSpan.FromSeconds(8))
                Stop(finishMessage, isProblem: false);
            return;
        }

        if (GameActions.InCombat && InState > TimeSpan.FromSeconds(30))
        {
            Stop($"{finishMessage} (Still in combat, so I didn't teleport.)", isProblem: false);
            return;
        }

        if (GameActions.Busy || GameActions.InCombat || Throttle(1))
            return;
        if (!Land())
            return;

        var ok = plugin.Config.FinishAction switch
        {
            FinishAction.ReturnHome => GameActions.Return(),
            FinishAction.Teleport => plugin.Config.FinishAetheryteId != 0 && GameActions.Teleport(plugin.Config.FinishAetheryteId),
            _ => true,
        };
        if (ok)
        {
            finishActionUsed = true;
            stateSince = DateTime.Now;
        }
        else if (InState > TimeSpan.FromSeconds(15))
        {
            Stop($"{finishMessage} (Couldn't teleport afterwards.)", isProblem: false);
        }
    }

    private bool Throttle(double seconds)
    {
        if (DateTime.Now < nextAction)
            return true;
        nextAction = DateTime.Now.AddSeconds(seconds);
        return false;
    }

    private void OnUpdate(IFramework _)
    {
        if (Current == State.Idle)
            return;
        try
        {
            Step();
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Hunt step failed");
            Stop($"Stopped after an error: {e.Message}");
        }
    }

    private void Step()
    {
        if (Current == State.Dead)
        {
            Revive();
            return;
        }

        if (GameActions.IsDead)
        {
            OnDeath();
            return;
        }

        if (SafetyCheck())
            return;

        // Anything that attacks us gets dealt with first, wherever we are (except mid-teleport).
        if (GameActions.InCombat && Current is State.Travelling or State.Searching or State.Waiting or State.Mounting or State.Looting
            && !GameActions.Busy)
        {
            if (!nudging)
                navmesh.Stop();
            if (!Land())
                return;

            BeginFight();
            return;
        }

        // Humanizer reaction delay: do nothing for a moment.
        if (DateTime.Now < pauseUntil)
            return;

        switch (Current)
        {
            case State.Planning: Plan(); break;
            case State.Teleporting: Teleport(); break;
            case State.WaitingForZone: WaitForZone(); break;
            case State.Mounting: MountUp(); break;
            case State.Travelling: Travel(); break;
            case State.Searching: Search(); break;
            case State.Approaching: Approach(); break;
            case State.Fighting: Fight(); break;
            case State.Looting: Loot(); break;
            case State.Waiting: WaitForRespawn(); break;
            case State.Finishing: FinishUp(); break;
            case State.BreakTravel: BreakTravel(); break;
            case State.BreakArrive: BreakArrive(); break;
            case State.OnBreak: OnBreak(); break;
        }
    }

    // ------------------------------------------------------------ Planning and travel

    /// <summary>Every (mob, camp) that can fill the goal and that we can reach: current zone first, then by spawn count.</summary>
    private List<(MobRecord Mob, Camp Camp)> Options(HuntGoal g)
    {
        var here = Plugin.ClientState.TerritoryType;
        return g.Mobs(plugin.Mobs!)
            .Where(m => m.LogEntries.Count == 0 || m.LogEntries.Any(l => !l.InDuty))
            .SelectMany(m => m.Camps.Select(c => (Mob: m, Camp: c)))
            .Where(x => !emptyCamps.Contains(x.Camp))
            .Where(x => x.Camp.TerritoryId == here || map.ClosestUnlockedAetheryte(x.Camp.TerritoryId, x.Camp.MapPos) != null)
            .OrderByDescending(x => x.Camp.TerritoryId == here)
            .ThenByDescending(x => x.Camp.SpawnCount)
            .ToList();
    }

    private void Plan()
    {
        var next = goals.FirstOrDefault(g => !g.IsDone && !skipped.Contains(g));
        if (next != goal)
            emptyCamps.Clear();          // a new goal gets every camp back
        goal = next;
        if (goal == null)
        {
            var missed = skipped.Count;
            Finish(missed == 0 ? "All done. Happy hunting!" : $"Finished, but skipped {missed} goal(s) with no reachable mob. See the log for details.");
            return;
        }

        if (goal is LogMonsterGoal { IsLocked: true } locked)
        {
            if (lockedNoticeRank != locked.Rank)
                Plugin.Chat.PrintError($"[Huntsman] Rank {locked.Rank + 1} isn't open yet; finish the rank before it first (check for dungeon targets).");
            lockedNoticeRank = locked.Rank;
            skipped.Add(goal);
            return;
        }

        var options = Options(goal);
        if (options.Count == 0 && emptyCamps.Count > 0)
        {
            // Every camp was empty on the last pass; start over.
            emptyCamps.Clear();
            options = Options(goal);
        }

        // Leave mobs well above your level for later.
        var level = Plugin.ObjectTable.LocalPlayer?.Level ?? 100;
        var anyLevel = goal is LogMonsterGoal && plugin.Config.LogAttemptHigherLevel;
        var withinLevel = anyLevel ? options : options.Where(o => o.Mob.MinLevel == 0 || o.Mob.MinLevel <= level + plugin.Config.MaxLevelsAbove).ToList();
        if (options.Count > 0 && withinLevel.Count == 0)
        {
            Plugin.Chat.PrintError($"[Huntsman] Skipping {goal.Label}: level {options[0].Mob.MinLevel} is above you. Turn on \"Attempt higher-level targets\" in Settings to try anyway.");
            skipped.Add(goal);
            return;
        }

        options = withinLevel;
        if (options.Count == 0)
        {
            Plugin.Log.Warning($"Hunt: no reachable mob for {goal.Label} (no known open-world spawn, or no unlocked aetheryte).");
            Plugin.Chat.PrintError($"[Huntsman] Skipping {goal.Label}: no known spawn in a zone you can teleport to.");
            skipped.Add(goal);
            return;
        }

        var here = Plugin.ClientState.TerritoryType;
        (mob, camp) = options[0];

        // Any mob for this goal that lives in the same zone counts, so one camp can serve several drop sources.
        wantedIds = goal.Mobs(plugin.Mobs!).Where(m => m.Camps.Any(c => c.TerritoryId == camp.TerritoryId)).Select(m => m.NameId).ToHashSet();
        wantedIds.Add(mob.NameId);
        aetheryte = map.ClosestUnlockedAetheryte(camp.TerritoryId, camp.MapPos);
        BuildPatrol();
        Plugin.Chat.Print($"[Huntsman] {goal.Label}: hunting {mob.Name} in {camp.ZoneName} ({goal.Have}/{goal.Need}).");

        if (here == camp.TerritoryId)
            StartTravel();
        else
            Set(State.Teleporting, $"Teleporting to {aetheryte?.Name ?? camp.ZoneName}.");
        Delay();
    }

    private void BuildPatrol()
    {
        var db = plugin.Mobs!;
        var points = wantedIds.Where(db.Mobs.ContainsKey).SelectMany(id => db.Mobs[id].Spawns)
            .Where(s => s.TerritoryId == camp!.TerritoryId && Vector2.Distance(s.MapPos, camp.MapPos) <= SpotRadius)
            .Select(s => map.MapToWorld(s.TerritoryId, s.MapPos))
            .Where(p => p != null)
            .Select(p => p!.Value)
            .ToList();
        var centre = map.MapToWorld(camp!.TerritoryId, camp.MapPos) ?? Vector2.Zero;

        // Thin out points closer than 15 yalms to each other, then walk them nearest-first from the centre.
        var thinned = new List<Vector2>();
        foreach (var p in points.OrderBy(p => Vector2.Distance(p, centre)))
            if (thinned.All(q => Vector2.Distance(p, q) > 15f))
                thinned.Add(p);
        if (thinned.Count == 0)
            thinned.Add(centre);

        patrol = [];
        var current = centre;
        while (thinned.Count > 0)
        {
            var next = thinned.OrderBy(p => Vector2.Distance(p, current)).First();
            patrol.Add(next);
            thinned.Remove(next);
            current = next;
        }

        patrolIndex = 0;
    }

    private void Teleport()
    {
        if (GameActions.Busy || Throttle(1))
            return;
        if (Plugin.ClientState.TerritoryType == camp!.TerritoryId && !forceTeleport)
        {
            StartTravel();
            return;
        }

        if (aetheryte == null)
        {
            skipped.Add(goal!);
            Set(State.Planning, "No aetheryte to teleport to.");
            return;
        }

        if (!Land())
            return;

        if (GameActions.Teleport(aetheryte.Id))
        {
            forceTeleport = false;
            Set(State.WaitingForZone, $"Teleporting to {aetheryte.Name}.");
            return;
        }

        if (InState > TimeSpan.FromSeconds(15))
            Stop($"Could not teleport to {aetheryte.Name}.");
    }

    private void WaitForZone()
    {
        if (InState > ZoneTimeout)
        {
            Stop($"Timed out arriving in {camp!.ZoneName}.");
            return;
        }

        if (GameActions.Busy || InState < TimeSpan.FromSeconds(2))
            return;
        if (Plugin.ClientState.TerritoryType != camp!.TerritoryId)
        {
            // The cast was interrupted, or we never left.
            if (InState > TimeSpan.FromSeconds(12))
                Set(State.Teleporting, "Retrying the teleport.");
            return;
        }

        if (!navmesh.IsReady)
        {
            Status = $"Waiting for vnavmesh to load {camp.ZoneName} ({navmesh.BuildProgress}%).";
            return;
        }

        StartTravel();
    }

    private void StartTravel()
    {
        destination = null;
        moveAttempts = 0;
        Set(State.Travelling, $"Heading to {mob!.Name} in {camp!.ZoneName}.");
    }

    private Vector3? ResolveDestination()
    {
        var xz = humanizer.Jitter(patrol[patrolIndex % patrol.Count]);
        var me = Plugin.ObjectTable.LocalPlayer!.Position;
        return navmesh.PointOnFloor(new Vector3(xz.X, 1024f, xz.Y), 10f)
               ?? navmesh.NearestPoint(new Vector3(xz.X, me.Y, xz.Y), 10f, 512f);
    }

    private void MountUp()
    {
        if (GameActions.Mounted || InState > TimeSpan.FromSeconds(5))
        {
            Set(State.Travelling, Status);
            return;
        }

        if (!GameActions.Busy && !Throttle(1))
            GameActions.Mount(plugin.Config.MountId);
    }

    private void Travel()
    {
        if (GameActions.Busy)
            return;
        var me = Plugin.ObjectTable.LocalPlayer!;

        // Spotted one on the way.
        if (PickWanted(me.Position) is { } spotted)
        {
            navmesh.Stop();
            BeginApproach(spotted);
            return;
        }

        if (destination == null)
        {
            if (!navmesh.IsReady)
            {
                Status = $"Waiting for vnavmesh ({navmesh.BuildProgress}%).";
                return;
            }

            destination = ResolveDestination();
            if (destination == null)
            {
                Plugin.Log.Warning($"Hunt: no navmesh point near patrol point {patrolIndex}; skipping it.");
                NextPatrolPoint();
                return;
            }
        }

        var distance = Vector2.Distance(new Vector2(me.Position.X, me.Position.Z), new Vector2(destination.Value.X, destination.Value.Z));
        if (distance <= ArriveDistance)
        {
            navmesh.Stop();
            Set(State.Searching, $"Looking for {mob!.Name}.");
            return;
        }

        if (plugin.Config.UseMount && !GameActions.Mounted && distance > 40f && GameActions.CanMount)
        {
            navmesh.Stop();
            Set(State.Mounting, Status);
            return;
        }

        if (navmesh.IsBusy || Throttle(1.5))
            return;

        if (++moveAttempts > 4)
        {
            Plugin.Log.Warning($"Hunt: could not path to patrol point {patrolIndex}; skipping it.");
            NextPatrolPoint();
            return;
        }

        var fly = GameActions.Mounted && plugin.Config.Fly && GameActions.IsFlyingUnlocked(camp!.TerritoryId);
        navmesh.MoveTo(destination.Value, fly);
    }

    private void NextPatrolPoint()
    {
        patrolIndex++;
        destination = null;
        moveAttempts = 0;
        if (patrolIndex % patrol.Count == 0)
        {
            // Checked every spot here and found nothing. Move on to another mob or camp rather than wait,
            // and only wait for respawns when this is the only place left.
            emptyCamps.Add(camp!);
            var others = Options(goal!);
            if (others.Count > 0)
            {
                Plugin.Chat.Print($"[Huntsman] No {mob!.Name} up in {camp!.ZoneName}; trying {others[0].Mob.Name} in {others[0].Camp.ZoneName}.");
                Set(State.Planning, "Trying another mob or camp.");
                return;
            }

            emptyCamps.Clear();
            Set(State.Waiting, $"No {mob!.Name} around and nowhere else to try. Waiting for respawns.");
            return;
        }

        Set(State.Travelling, $"Checking the next spot for {mob!.Name}.");
    }

    // ------------------------------------------------------------ Searching and fighting

    private void Search()
    {
        if (GameActions.Busy)
            return;
        if (goal!.IsDone)
        {
            Set(State.Planning, "Goal met.");
            return;
        }

        var me = Plugin.ObjectTable.LocalPlayer!;
        var found = PickWanted(me.Position);
        if (found != null)
        {
            BeginApproach(found);
            return;
        }

        // Give the area a moment to show its mobs before moving on.
        if (InState > TimeSpan.FromSeconds(2))
            NextPatrolPoint();
    }

    private void WaitForRespawn()
    {
        var me = Plugin.ObjectTable.LocalPlayer!;
        if (PickWanted(me.Position) is { } found)
        {
            BeginApproach(found);
            return;
        }

        if (InState < RespawnWait)
            return;
        StartTravel();
    }

    private IBattleNpc? PickWanted(Vector3 from)
    {
        // Every mob the game has loaded counts, not just ones close by or in line of sight.
        var nearby = CombatController.FindWanted(wantedIds, from, plugin.Config.ScanRange).Take(3).ToList();
        return nearby.Count == 0 ? null : nearby[humanizer.PickTarget(nearby.Count)];
    }

    private void Delay() => pauseUntil = DateTime.Now + humanizer.ReactionDelay();

    private void BeginApproach(IBattleNpc target)
    {
        Delay();
        quarry = target;
        Plugin.Targets.Target = target;
        Set(State.Approaching, $"Going after {target.Name}.");
    }

    private void Approach()
    {
        var me = Plugin.ObjectTable.LocalPlayer!;
        if (quarry == null || quarry.IsDead || !quarry.IsTargetable)
        {
            Set(State.Searching, $"Looking for {mob!.Name}.");
            return;
        }

        var distance = Vector3.Distance(me.Position, quarry.Position);
        var landing = landStart != null || nudging;
        var engageAt = GameActions.Mounted ? 10f : 25f;
        if (distance > engageAt && !landing)
        {
            if (InState > TimeSpan.FromSeconds(90))
            {
                // Couldn't get there (unreachable ledge, someone else took it); look again.
                navmesh.Stop();
                quarry = null;
                Set(State.Searching, $"Looking for {mob!.Name}.");
                return;
            }

            if (GameActions.Busy)
                return;

            // Far away (over a hill, out of sight): mount up and go there, re-pathing as it wanders.
            if (!GameActions.Mounted && plugin.Config.UseMount && distance > 40f && GameActions.CanMount)
            {
                if (!Throttle(1))
                    GameActions.Mount(plugin.Config.MountId);
                return;
            }

            if ((!navmesh.IsBusy || DateTime.Now - lastChasePath > TimeSpan.FromSeconds(3)) && DateTime.Now - lastChasePath > TimeSpan.FromSeconds(1))
            {
                lastChasePath = DateTime.Now;
                var fly = GameActions.Mounted && plugin.Config.Fly && GameActions.IsFlyingUnlocked(Plugin.ClientState.TerritoryType);
                navmesh.MoveCloseTo(quarry.Position, fly, GameActions.Mounted ? 6f : 20f);
                Status = $"Going after {quarry.Name} ({distance:F0} y away).";
            }

            return;
        }

        if (GameActions.Mounted)
        {
            Land();
            return;
        }

        if (GameActions.Busy)
            return;
        BeginFight();
    }

    private void BeginFight()
    {
        var current = goal;
        combat.WantedRange = plugin.Config.ScanRange;
        if (!combat.Start(plugin.Config.CombatPlugin, wantedIds, () => current == null || !current.IsDone))
        {
            Stop(combat.LastError);
            return;
        }

        Set(State.Fighting, $"Fighting with {combat.ActiveModule!.Name}.");
    }

    private void Fight()
    {
        switch (combat.Update())
        {
            case CombatController.Status.Moving:
                Status = "Moving into range.";
                break;
            case CombatController.Status.Fighting:
                Status = $"Fighting with {combat.ActiveModule?.Name}.";
                break;
            case CombatController.Status.Done:
                combat.Stop();
                quarry = null;
                killsSinceBreak++;
                rescues = 0;
                Set(State.Looting, "Collecting loot.");
                Delay();
                break;
            case CombatController.Status.Failed:
                Plugin.Log.Warning($"Hunt: fight failed: {combat.LastError}");
                combat.Stop();
                quarry = null;
                if (!combat.LastError.StartsWith("Could not reach", StringComparison.Ordinal))
                {
                    Stop(combat.LastError);
                    return;
                }

                Set(State.Searching, $"Looking for another {mob?.Name}.");
                break;
        }
    }

    // ------------------------------------------------------------ Deaths

    private void OnDeath()
    {
        navmesh.Stop();
        combat.Stop();
        quarry = null;
        deaths++;
        var config = plugin.Config;
        if (!config.AutoRevive)
        {
            Stop("You were knocked out, so the hunt stopped.");
            return;
        }

        if (!config.KeepGoingAfterDeaths && deaths > config.DeathsAllowed)
        {
            Stop($"You were knocked out {deaths} times, so the hunt stopped. (Settings > Humanizer > Deaths to change this.)");
            return;
        }

        Plugin.Chat.Print($"[Huntsman] Knocked out ({deaths}{(config.KeepGoingAfterDeaths ? string.Empty : $" of {config.DeathsAllowed + 1}")}). Returning to your home point and carrying on.");
        reviveAt = DateTime.Now + TimeSpan.FromSeconds(2) + humanizer.ReactionDelay();
        Set(State.Dead, "Knocked out. Returning to your home point.");
    }

    /// <summary>Presses Yes on the return-to-home-point prompt, then replans once you are back on your feet.</summary>
    private unsafe void Revive()
    {
        if (!GameActions.IsDead)
        {
            if (GameActions.Busy || InState < TimeSpan.FromSeconds(3))
                return;
            emptyCamps.Clear();
            Set(State.Planning, "Back on your feet.");
            Delay();
            return;
        }

        if (DateTime.Now < reviveAt)
            return;
        reviveAt = DateTime.Now + TimeSpan.FromSeconds(3);
        var addon = Plugin.GameGui.GetAddonByName("SelectYesno");
        if (addon.Address != 0 && addon.IsVisible)
        {
            // Never say yes to a party invite by mistake.
            var yesNo = (FFXIVClientStructs.FFXIV.Client.UI.AddonSelectYesno*)addon.Address;
            var invite = FFXIVClientStructs.FFXIV.Client.UI.Info.InfoProxyPartyInvite.Instance();
            var inviter = invite != null ? invite->InviterName.ToString() : string.Empty;
            var prompt = yesNo->PromptText != null ? yesNo->PromptText->NodeText.ToString() : string.Empty;
            if (inviter.Length == 0 || !prompt.Contains(inviter, StringComparison.Ordinal))
                yesNo->FireCallbackInt(0);   // 0 = Yes
        }
        else if (InState > TimeSpan.FromMinutes(3))
            Stop("Couldn't return to your home point after being knocked out, so the hunt stopped.");
    }

    // ------------------------------------------------------------ Landing

    private DateTime? landStart;
    private int landTries;
    private bool nudging;

    /// <summary>
    /// Gets off the mount. Returns true once on foot. If a landing hasn't happened 3 seconds after asking, moves a
    /// few yalms (forward, back, up, right, left, then further) and tries again; gives up after 8 tries.
    /// </summary>
    private bool Land()
    {
        if (!GameActions.Mounted)
        {
            landStart = null;
            landTries = 0;
            nudging = false;
            return true;
        }

        if (nudging)
        {
            if (navmesh.IsBusy)
                return false;
            nudging = false;
            landStart = null;
        }

        if (landStart == null)
        {
            navmesh.Stop();
            landStart = DateTime.Now;
            GameActions.Unmount();
            return false;
        }

        var waited = DateTime.Now - landStart.Value;
        if (waited < TimeSpan.FromSeconds(3))
            return false;

        if (!GameActions.Flying)
        {
            // On the ground but still mounted (the action was refused); just ask again.
            landStart = null;
            return false;
        }

        if (++landTries > 8)
        {
            Stop("Couldn't find anywhere to land, so the hunt stopped.");
            return false;
        }

        Nudge(landTries);
        nudging = true;
        return false;
    }

    private void Nudge(int attempt)
    {
        var me = Plugin.ObjectTable.LocalPlayer!;
        var forward = new Vector3(MathF.Sin(me.Rotation), 0, MathF.Cos(me.Rotation));
        var right = new Vector3(forward.Z, 0, -forward.X);
        var scale = 1 + (attempt - 1) / 5;
        var (offset, label) = ((attempt - 1) % 5) switch
        {
            0 => (forward * 6 * scale, "forward"),
            1 => (-forward * 6 * scale, "back"),
            2 => (new Vector3(0, 8 * scale, 0), "up"),
            3 => (right * 6 * scale, "right"),
            _ => (-right * 6 * scale, "left"),
        };

        var target = me.Position + offset;
        if (offset.Y == 0 && navmesh.PointOnFloor(target + new Vector3(0, 10, 0), 8f) is { } floor)
            target = floor + new Vector3(0, 0.5f, 0);
        Plugin.Log.Information($"Hunt: landing stuck, moving {label} and trying again (try {attempt}).");
        navmesh.MoveTo(target, true);
    }

    // ------------------------------------------------------------ Safety and breaks

    /// <summary>GM watch, duty pause, session limit and stuck rescue. Returns true when this frame should do nothing else.</summary>
    private bool SafetyCheck()
    {
        var config = plugin.Config;
        if (DateTime.Now - lastSafetyCheck >= TimeSpan.FromSeconds(1))
        {
            lastSafetyCheck = DateTime.Now;
            if (config.StopOnGameMaster && Humanizer.GameMasterNearby())
            {
                Stop("A Game Master is nearby, so the hunt stopped.");
                return true;
            }

            if (config.SessionLimitHours > 0 && DateTime.Now - runStartedAt > TimeSpan.FromHours(config.SessionLimitHours) && Current != State.Finishing)
            {
                Finish($"Reached your {config.SessionLimitHours} hour session limit.");
                return true;
            }
        }

        if (config.PauseInDuty && GameActions.InDuty)
        {
            navmesh.Stop();
            Status = "Paused while you're in a duty.";
            lastProgress = DateTime.Now;
            return true;
        }

        if (config.StuckRescue && Current is State.Travelling or State.Searching or State.Approaching or State.Mounting or State.Planning
            && DateTime.Now - lastProgress > TimeSpan.FromMinutes(Math.Max(1, config.StuckMinutes)))
        {
            navmesh.Stop();
            lastProgress = DateTime.Now;
            if (++rescues > 3)
            {
                Stop("Stuck: no progress after three rescues, so the hunt stopped.");
                return true;
            }

            var here = Plugin.ClientState.TerritoryType;
            var me = Plugin.ObjectTable.LocalPlayer?.Position ?? Vector3.Zero;
            var pos = map.WorldToMap(here, me) ?? Vector2.Zero;
            aetheryte = map.ClosestUnlockedAetheryte(here, pos) ?? aetheryte;
            if (camp != null)
                emptyCamps.Add(camp);
            Plugin.Chat.Print($"[Huntsman] Looks stuck; teleporting to {aetheryte?.Name ?? "an aetheryte"} and trying again.");
            forceTeleport = true;
            Set(State.Teleporting, "Unsticking.");
            return true;
        }

        return false;
    }

    private void StartBreak()
    {
        killsSinceBreak = 0;
        killsUntilBreak = humanizer.RollKillsUntilBreak();
        var length = humanizer.RollBreakLength();
        breakEndsAt = DateTime.Now + length;
        wanderTarget = null;
        navmesh.Stop();
        breakCity = plugin.Config.BreakActivity == BreakActivity.WanderCity ? humanizer.PickCity() : null;
        Plugin.Chat.Print($"[Huntsman] Taking a {length.TotalMinutes:F0} minute break{(breakCity != null ? $" in {breakCity.Value.Name}" : "")}.");
        if (breakCity != null)
            Set(State.BreakTravel, $"Break: heading to {breakCity.Value.Name}.");
        else
            Set(State.OnBreak, "On a break.");
    }

    private void BreakTravel()
    {
        if (GameActions.Busy || GameActions.InCombat || Throttle(1))
            return;
        if (!Land())
            return;

        if (GameActions.Teleport(breakCity!.Value.AetheryteId))
            Set(State.BreakArrive, $"Break: teleporting to {breakCity.Value.Name}.");
        else if (InState > TimeSpan.FromSeconds(15))
        {
            breakCity = null;
            Set(State.OnBreak, "On a break.");
        }
    }

    private void BreakArrive()
    {
        if (InState > TimeSpan.FromMinutes(2))
        {
            breakCity = null;
            Set(State.OnBreak, "On a break.");
            return;
        }

        if (GameActions.Busy || InState < TimeSpan.FromSeconds(3) || !navmesh.IsReady)
            return;
        Set(State.OnBreak, $"On a break in {breakCity!.Value.Name}.");
    }

    private void OnBreak()
    {
        var left = breakEndsAt - DateTime.Now;
        if (left <= TimeSpan.Zero)
        {
            navmesh.Stop();
            Plugin.Targets.Target = null;
            Plugin.Chat.Print("[Huntsman] Break over; back to hunting.");
            Set(State.Planning, "Back to work.");
            Delay();
            return;
        }

        Status = $"On a break{(breakCity != null ? $" in {breakCity.Value.Name}" : "")}: {left.Minutes}:{left.Seconds:00} left.";
        if (GameActions.Busy)
            return;
        if (breakCity == null)
        {
            Land();
            return;
        }

        // Wander between real places (summoning bells, market boards, vendors, the aetheryte), standing at each
        // for a while as if using it, instead of random points that can end at a wall.
        if (navmesh.IsBusy || DateTime.Now < wanderPauseUntil || Throttle(1))
            return;
        if (wanderTarget != null)
        {
            if (spotId != 0 && Plugin.ObjectTable.FirstOrDefault(o => o.GameObjectId == spotId) is { } spot)
                Plugin.Targets.Target = spot;
            wanderTarget = null;
            lastSpotId = spotId;
            wanderPauseUntil = DateTime.Now + humanizer.SpotPause();
            return;
        }

        Plugin.Targets.Target = null;
        var me = Plugin.ObjectTable.LocalPlayer!.Position;
        var spots = CitySpots.Find(me, 120f).Where(s => s.ObjectId != lastSpotId).Take(8).ToList();
        if (spots.Count == 0)
        {
            wanderPauseUntil = DateTime.Now + humanizer.SpotPause();
            return;
        }

        var pick = spots[humanizer.Pick(spots.Count)];
        if (navmesh.MoveCloseTo(pick.Position, false, 2.5f))
        {
            wanderTarget = pick.Position;
            spotId = pick.ObjectId;
            Status = $"On a break in {breakCity!.Value.Name}: heading to the {pick.Name}.";
        }
    }

    private void Loot()
    {
        // Overworld drops land in the inventory a moment after the kill.
        if (InState < TimeSpan.FromSeconds(1.5))
            return;
        if (plugin.Config.StopWhenBagsFull && GameActions.FreeBagSlots == 0)
        {
            Finish("Your bags are full, so the hunt stopped.");
            return;
        }

        if (goal!.IsDone)
        {
            Plugin.Chat.Print($"[Huntsman] {goal.Label} done ({goal.Have}/{goal.Need}).");
            Set(State.Planning, "Goal met.");
            return;
        }

        if (humanizer.BreaksOn && killsSinceBreak >= killsUntilBreak && !GameActions.InCombat)
        {
            StartBreak();
            return;
        }

        Status = $"{goal.Label}: {goal.Have}/{goal.Need}.";
        Set(State.Searching, $"Looking for {mob!.Name}.");
    }
}
