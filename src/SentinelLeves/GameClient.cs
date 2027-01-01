using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Memory;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Application.Network.WorkDefinitions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using FFXIVClientStructs.Interop;

namespace SentinelLeves;

public sealed class GameClient(IDalamudPluginInterface plugin, IClientState state, ICondition condition, IPlayerState playerState, IObjectTable objects, ITargetManager target, IGameGui gui, LeveCatalog catalog) : ILeveClient
{
    internal readonly Navigation nav = new(
        new SentinelCore.Navigation.MtrNavigation(plugin, "SentinelLeves", () => state.TerritoryType,
            () => objects.LocalPlayer?.Position, "Levequests"), () => state.TerritoryType);

    internal void ConfigureObstacleFlight(Settings config)
    {
        nav.ReadFlight = () => FlightStatus(config);
        nav.RequestFlightAction = RequestObstacleAction;
    }

    private unsafe FlightState FlightStatus(Settings config)
    {
        var native = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState.Instance();
        return new FlightState(config.FlyOverObstacles, native != null && native->CanFly,
            Available && SameCharacter && !Dead && Overworld && !DialogueOpen &&
            !condition[ConditionFlag.RidingPillion] && !condition[ConditionFlag.Gathering],
            InCombat, Busy, Mounted, Flying);
    }

    private unsafe bool RequestObstacleAction(FlightAction action)
    {
        var manager = ActionManager.Instance();
        if (manager == null || !nav.Ready() || nav.Provider.Busy || InCombat || Busy ||
            !Available || !SameCharacter || Dead || Flying || condition[ConditionFlag.RidingPillion] ||
            (action == FlightAction.Mount ? Mounted : !Mounted))
            return false;
        var travel = nav.Provider.TravelPreferences;
        var type = ActionType.GeneralAction;
        uint id = action switch
        {
            FlightAction.Mount => 9u, // Mount Roulette
            FlightAction.TakeOff => 2u, // Jump
            FlightAction.Dismount => 23u,
            _ => 0u
        };
        if (action == FlightAction.Mount && travel.UseMountRoulette != true &&
            travel.MountId is uint mount && mount != 0)
        {
            type = ActionType.Mount;
            id = mount;
        }
        if (id == 0 || manager->GetActionStatus(type, id) != 0 ||
            !CanAct(action == FlightAction.TakeOff ? 250 : 1000)) return false;
        var sequence = manager->LastUsedActionSequence;
        if (!manager->UseAction(type, id)) return false;
        activity.OwnAction(sequence, manager->LastUsedActionSequence);
        if (action == FlightAction.Dismount) pendingDismount = nextAction;
        return true;
    }

    private readonly CombatProvider combat = new CombatProvider(plugin);

    private readonly DialogueProvider dialogue = new DialogueProvider(plugin);

    private readonly HashSet<Vector3> visitedMarkers = new HashSet<Vector3>();

    private RoutePoint? travelingTo;

    private int mountAttempts;

    private bool airborneDeparture;

    private long takeoffAt;

    private long nextAction;
    private long pendingDismount;

    private long lastEnemySeen;

    private long lastEngaged;

    private long approachStarted;

    private Vector3? engagementLanding, rangedApproach;
    private bool useDirectApproach;

    private ulong assignedTarget;

    private readonly AutoAttackControl autoAttack = new();

    private ulong engaging;

    private bool defending;

    private uint lastHp;

    private bool openerSent;

    private readonly MarkedPullRecovery recovery = new();

    private readonly HashSet<ushort> finishedLeves = new HashSet<ushort>();

    private ushort activeSeen;

    private uint activeDirectorEntry;

    private (uint Name, uint Icon, string Reason) lastThreat;

    private ushort rewardSeen;

    private const int GuildRowCount = 25;

    private const int GuildFirstTitle = 626;

    private const int GuildSelectedTitle = 1233;

    private ushort journalRequested;

    private bool initiateSent;

    private bool homeWarningSent;

    private bool resultSent;

    private long rewardClickedAt;

    private ushort selectedReward;

    private uint conversationNpc;

    private long resultQuietAt;

    private long interactAt;

    private readonly Dictionary<ulong, long> objectiveCooldowns = new Dictionary<ulong, long>();

    private long fieldWaitUntil;

    private long inventoryWait;

    private PrimeLocation? prime;

    private readonly ParchmentWatch parchment = new ParchmentWatch();

    private readonly HashSet<Vector3> visitedSpots = new HashSet<Vector3>();

    private ManualActivity activity = new ManualActivity();

    private ulong runOwner;

    private IGameObject? Player => objects.LocalPlayer;

    public string Detail { get; private set; } = "";

    public string EncounterDetail { get; private set; } = "";

    internal string AutoAttackDetail => autoAttack.Detail;

    public bool Available
    {
        get
        {
            if (state.IsLoggedIn && Player != null && !condition[ConditionFlag.BetweenAreas])
            {
                return !condition[ConditionFlag.BetweenAreas51];
            }
            return false;
        }
    }

    public bool Dead
    {
        get
        {
            if (!condition[ConditionFlag.Unconscious])
            {
                IPlayerCharacter localPlayer = objects.LocalPlayer;
                if (localPlayer != null)
                {
                    return localPlayer.CurrentHp == 0;
                }
                return false;
            }
            return true;
        }
    }

    public bool Overworld
    {
        get
        {
            if (!state.IsPvP)
            {
                if ((condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95] || EventFramework.GetCurrentContentId() != 0) && (activeSeen == 0 || !IsActiveDirector(activeSeen)))
                {
                    if (journalRequested != 0 && initiateSent)
                    {
                        return IsActiveDirector(journalRequested);
                    }
                    return false;
                }
                return true;
            }
            return false;
        }
    }

    public uint Territory => state.TerritoryType;

    public bool InCombat => condition[ConditionFlag.InCombat];

    private bool Mounted
    {
        get
        {
            if (!condition[ConditionFlag.Mounted])
            {
                return condition[ConditionFlag.RidingPillion];
            }
            return true;
        }
    }

    private bool Flying => condition[ConditionFlag.InFlight];

    private bool Casting
    {
        get
        {
            if (!condition[ConditionFlag.Casting] && !condition[ConditionFlag.Casting87])
            {
                return objects.LocalPlayer?.IsCasting ?? false;
            }
            return true;
        }
    }

    private bool Busy
    {
        get
        {
            if (!Casting && !condition[ConditionFlag.Mounting] && !condition[ConditionFlag.Mounting71])
            {
                return condition[ConditionFlag.MountOrOrnamentTransition];
            }
            return true;
        }
    }

    public unsafe int Allowances
    {
        get
        {
            QuestManager* ptr = QuestManager.Instance();
            if (ptr == null)
            {
                return 0;
            }
            return ptr->NumLeveAllowances;
        }
    }

    public unsafe int JournalCount
    {
        get
        {
            QuestManager* ptr = QuestManager.Instance();
            if (ptr == null)
            {
                return 16;
            }
            return ptr->LeveQuests.ToArray().Count((LeveWork work) => work.LeveId != 0);
        }
    }

    public bool DialogueOpen
    {
        get
        {
            if (!condition[ConditionFlag.OccupiedInEvent] && !condition[ConditionFlag.OccupiedInQuestEvent] && !condition[ConditionFlag.OccupiedInCutSceneEvent] && !Visible("Talk") && !Visible("SelectString") && !Visible("SelectIconString") && !Visible("SelectYesno") && !Visible("GuildLeve") && !Visible("GuildLeveDifficulty") && !Visible("JournalDetail") && !Visible("JournalResult") && !Visible("Request"))
            {
                return Visible("Trade");
            }
            return true;
        }
    }

    public bool SameCharacter
    {
        get
        {
            if (runOwner != 0L)
            {
                return playerState.ContentId == runOwner;
            }
            return false;
        }
    }

    public bool RewardObserved(ushort id)
    {
        if (rewardSeen == id)
        {
            return id != 0;
        }
        return false;
    }

    public bool AtPickup(LeveRoute route)
    {
        IGameObject player = Player;
        if (player != null)
        {
            IGameObject gameObject = FindNpc(route.Pickup);
            if (gameObject != null)
            {
                return Vector3.DistanceSquared(player.Position, gameObject.Position) <= 100f;
            }
        }
        return false;
    }

    public bool Prepare(RunSettings settings, out string message)
    {
        runOwner = playerState.ContentId;
        activity = new ManualActivity();
        activeSeen = (rewardSeen = 0);
        activeDirectorEntry = 0u;
        lastThreat = default((uint, uint, string));
        EncounterDetail = "";
        finishedLeves.Clear();
        ResetConversation();
        ClearRoute();
        if (runOwner == 0L)
        {
            message = "Wait for the character to finish logging in.";
            return false;
        }
        if (condition[ConditionFlag.BoundByDuty])
        {
            LeveRoute leveRoute = settings.Routes.FirstOrDefault((LeveRoute r) => IsActiveDirector(r.Id));
            if (leveRoute == null || ReadJournal(leveRoute.Id) != Journal.Active)
            {
                message = "Finish the active duty or select the active battleleve to resume it.";
                return false;
            }
        }
        if (settings.UseRotation && !combat.Validate(settings.BossPreset))
        {
            message = combat.Detail;
            return false;
        }
        if (!nav.Provider.Compatible)
        {
            message = "MappingTheRealm 2.0+ required. " + nav.Provider.Status;
            return false;
        }
        message = "";
        return true;
    }

    public unsafe Journal ReadJournal(ushort id)
    {
        QuestManager* ptr = QuestManager.Instance();
        if (ptr == null)
        {
            return Journal.Missing;
        }
        Span<LeveWork> leveQuests = ptr->LeveQuests;
        for (int i = 0; i < leveQuests.Length; i++)
        {
            LeveWork leveWork = leveQuests[i];
            if (leveWork.LeveId == id)
            {
                if (activeSeen == id && IsReturnPromptOpen())
                {
                    finishedLeves.Add(id);
                }
                if (finishedLeves.Contains(id))
                {
                    return Journal.Changed;
                }
                if (IsActiveDirector(id))
                {
                    activeSeen = id;
                    return Journal.Active;
                }
                bool flag = (leveWork.Flags & 0x3FFF) != 0;
                if (leveWork.ClearClass != 0 && (activeSeen == id || flag))
                {
                    finishedLeves.Add(id);
                }
                if (activeSeen == id || flag)
                {
                    return Journal.Changed;
                }
                return Journal.Accepted;
            }
        }
        finishedLeves.Remove(id);
        return Journal.Missing;
    }

    private unsafe bool IsActiveDirector(ushort id)
    {
        if (!condition[ConditionFlag.BoundByDuty])
        {
            return false;
        }
        EventFramework* ptr = EventFramework.Instance();
        if (ptr == null)
        {
            return false;
        }
        foreach (ref Pointer<Director> director in ptr->DirectorModule.DirectorList)
        {
            Pointer<Director> current = director;
            Director* value = current.Value;
            if (value == null || id == 0) continue;
            var evt = value->Info.EventId;
            if (evt.ContentId is not (EventHandlerContent.BattleLeveDirector or
                EventHandlerContent.GatheringLeveDirector or EventHandlerContent.CompanyLeveDirector)) continue;
            // The event entry can be a data row shared by different leve versions.
            // An explicit director leve ID always takes precedence.
            var activeId = ((LeveDirector*)value)->LeveId;
            if ((activeId == 0 ? evt.EntryId : activeId) != id) continue;
            activeDirectorEntry = evt.EntryId;
            return true;
        }
        return false;
    }

    public Step Approach(RoutePoint destination, bool fly)
    {
        return Approach(destination, fly, 3.1f);
    }

    public Step Approach(RoutePoint destination, bool fly, float radius)
    {
        IGameObject player = Player;
        if (player == null)
        {
            return Wait("Waiting for the local character.");
        }
        if (DialogueOpen || (InCombat && !Flying))
        {
            nav.Stop();
            return Wait(DialogueOpen ? "Waiting for open dialogue to clear." : "Waiting for combat to end.");
        }
        if (travelingTo != destination)
        {
            ClearRoute();
            travelingTo = destination;
        }
        if (!nav.Ready())
        {
            return Wait(nav.Provider.Status);
        }
        IGameObject gameObject = ((destination.NpcId != 0) ? FindNpc(destination) : null);
        Vector3 vector = gameObject?.Position ?? destination.Position;
        Vector3 position = player.Position;
        float num = Navigation.Horizontal(position, vector);
        if (nav.FlyingAroundObstacle) return MoveResult(nav.ContinueFlight(position));
        if (Busy)
        {
            return Wait("Waiting for mount or cast animation.");
        }
        var movement = nav.Provider.Optimization;
        ReleaseDismountDelay();
        if (Flying && num < 7f)
        {
            Vector3? vector2 = nav.Floor(vector + new Vector3(0f, 2f, 0f));
            if (vector2.HasValue)
            {
                Vector3 valueOrDefault = vector2.GetValueOrDefault();
                if (!(MathF.Abs(valueOrDefault.Y - vector.Y) > 4f))
                {
                    if (Navigation.Horizontal(position, valueOrDefault) <= 1.4f && position.Y >= valueOrDefault.Y - 0.4f && position.Y <= valueOrDefault.Y + 24f)
                    {
                        return MoveResult(nav.Descend(position, valueOrDefault));
                    }
                    return MoveResult(nav.Move(position, valueOrDefault + new Vector3(0f, 2.5f, 0f), flight: true));
                }
            }
            return Block("No safe landing floor close to the objective.");
        }
        bool flag = ((destination.NpcId == 0) ? (Vector3.Distance(position, vector) <= radius) : (gameObject != null && Vector3.Distance(position, vector) <= 3.5f));
        if (!Flying && flag)
        {
            nav.Stop();
            if (Mounted)
            {
                RequestDismount(1100);
                return Wait("Dismounting after touchdown.");
            }
            return Step.Done;
        }
        if (destination.NpcId != 0 && gameObject == null && num < 3f && MathF.Abs(position.Y - vector.Y) < 3f)
        {
            return Wait($"Waiting for levemete #{destination.NpcId} to load.");
        }
        fly &= !nav.RoutingAroundObstacle && nav.Provider.CanFly && (!movement.Enabled || movement.PreferFlight);
        float mountDistance = movement.Enabled && movement.FastMounting ? Math.Max(25, movement.MountDistance) : 45;
        if (fly && !Mounted && num >= mountDistance && mountAttempts < 2)
        {
            nav.Stop();
            if (CanAct(2500))
            {
                UseGeneralAction(24u);
                mountAttempts++;
            }
            return Wait("Mounting for the next flight leg.");
        }
        if (Flying || (fly && Mounted && num >= 25f && !airborneDeparture))
        {
            Vector3? vector3 = nav.Floor(vector + new Vector3(0f, 3f, 0f));
            if (vector3.HasValue)
            {
                Vector3 valueOrDefault2 = vector3.GetValueOrDefault();
                if (MathF.Abs(valueOrDefault2.Y - vector.Y) < 5f)
                {
                    if (!Flying)
                    {
                        if (takeoffAt == 0L)
                        {
                            takeoffAt = Environment.TickCount64;
                        }
                        if (Environment.TickCount64 - takeoffAt > 14000)
                        {
                            nav.Stop();
                            airborneDeparture = true;
                            nav.Provider.Report("TakeoffFailed");
                            return Wait("Flight did not start. Switching to a ground route.");
                        }
                    }
                    Step step = nav.Move(position, valueOrDefault2 + new Vector3(0f, 3.5f, 0f), flight: true);
                    if (step == Step.Blocked && !Flying && nav.LastFailureWasPath)
                    {
                        airborneDeparture = true;
                        nav.Stop();
                        return Wait("Flight route unavailable. Switching to a ground route.");
                    }
                    return MoveResult(step);
                }
            }
            if (Flying)
            {
                return Block("Unable to project a safe flight destination.");
            }
        }
        Vector3? vector4 = nav.Project(vector, 4f, 4f);
        if (vector4.HasValue)
        {
            Vector3 valueOrDefault3 = vector4.GetValueOrDefault();
            return MoveResult(nav.Move(position, valueOrDefault3, flight: false));
        }
        return Wait("Waiting for a reachable ground approach.");
    }

    public Step Defend(RunSettings settings)
    {
        if (!settings.Manual && InCombat && !Flying && !DialogueOpen && !Visible("Journal"))
        {
            IGameObject player = Player;
            if (player != null)
            {
                if (Busy)
                {
                    nav.Stop();
                    return Wait("Waiting for the current action before defending.");
                }
                IBattleNpc battleNpc = PickEnemy(null, player, 0, awaitingSpawn: false);
                if (battleNpc == null)
                {
                    if (defending)
                    {
                        EndDefense();
                    }
                    nav.Stop();
                    return Wait("In combat · checking for an attacker targeting you.");
                }
                defending = true;
                return Engage(player, battleNpc, settings);
            }
        }
        if (defending)
        {
            EndDefense();
        }
        return Step.Done;
    }

    private void EndDefense()
    {
        defending = false;
        ReleaseAttack();
        combat.Release();
        ResetEngagement();
        ClearOwnedTarget();
        ClearRoute();
    }

    internal Step AssistMarked(LeveRoute route, RunSettings settings)
    {
        if (settings.Manual || !SameCharacter || !IsActiveDirector(route.Id) ||
            route.Id != activeSeen || route.Start.Territory != Territory)
            return Block("Cannot confirm the selected leve objective.");
        if (PlayerActive(settings))
        {
            YieldControl();
            return Wait("Yielding to manual control.");
        }
        if (Visible("JournalDetail") || Visible("Journal")) return CloseActiveJournal(route);
        if (DialogueOpen || ((Busy || Casting) && !nav.FlyingAroundObstacle) || Player is not { } player)
        {
            nav.Stop();
            return Wait("Waiting for the current action or dialogue.");
        }
        dialogue.FieldControl();
        var enemy = PickEnemy(route, player, 0, false);
        // PickEnemy already checked hostility, direction of casts, conflicting events
        // and ownership. Do not drop an incidental attacker at the roster check.
        if (enemy == null || !TryMatchEnemy(enemy, route, player, InCombat, out var threat, out _, out _) ||
            !RouteGuards.IsDirectTarget(LeveRules.OnRoster(route, enemy.NameId), threat != Threat.None,
                settings.Manual, Vector3.DistanceSquared(player.Position, enemy.Position)))
        {
            if (engaging != 0 || assignedTarget != 0) EndDefense();
            return Wait("No matching enemy in range. Follow the journal for the remaining objective.");
        }
        return Engage(player, enemy, settings);
    }

    public Step Fight(LeveRoute route, RunSettings settings)
    {
        IGameObject player = Player;
        if (player == null)
        {
            return Wait("Waiting for the local character.");
        }
        if (Visible("JournalDetail") || Visible("Journal"))
        {
            return CloseActiveJournal(route);
        }
        if (DialogueOpen)
        {
            nav.Stop();
            ReleaseAttack();
            combat.Release();
            if (UnexpectedPrompt())
            {
                return Block("Unexpected dialogue during a battleleve.");
            }
            return Wait("Waiting for the game to close dialogue.");
        }
        dialogue.FieldControl();
        FieldObjective objective = route.Objective;
        long tickCount = Environment.TickCount64;
        int? num = (((object)objective != null && objective.BaitItem != 0) ? ItemCount(objective.BaitItem) : new int?(0));
        if (!num.HasValue)
        {
            nav.Stop();
            if (inventoryWait == 0L)
            {
                inventoryWait = tickCount;
            }
            if (tickCount - inventoryWait <= 10000)
            {
                return Wait("Waiting for key items to load.");
            }
            return Block("Key items did not load.");
        }
        inventoryWait = 0L;
        PrimeLocation primeLocation = prime;
        if (primeLocation != null && primeLocation.Pending)
        {
            return CheckBait(tickCount, num.Value);
        }
        if (Casting && !nav.FlyingAroundObstacle)
        {
            nav.Stop();
            return Wait("Waiting for the current cast to finish.");
        }
        if (num == 0)
        {
            prime = null;
        }
        if (lastEnemySeen == 0L)
        {
            lastEnemySeen = tickCount;
        }
        if ((object)objective != null && objective.BaitItem != 0 && engaging != 0L && num == 0)
        {
            IGameObject gameObject = objects.SearchById(engaging);
            if (!(gameObject is IBattleNpc battleNpc) || gameObject.IsDead || battleNpc.CurrentHp == 0)
            {
                fieldWaitUntil = Math.Max(fieldWaitUntil, tickCount + 800);
            }
        }
        IBattleNpc battleNpc2 = PickEnemy(route, player, num.Value, tickCount < fieldWaitUntil);
        if (battleNpc2 != null)
        {
            prime?.Moving();
            var pull = new MarkedPull(route, battleNpc2.NameId, num.Value, tickCount < fieldWaitUntil);
            return Engage(player, battleNpc2, settings, pull.Matches(activeSeen, battleNpc2.NameId) ? pull : null);
        }
        ReleaseAttack();
        combat.Release();
        if (engaging != 0) ClearRoute();
        ResetEngagement();
        if ((Busy && !nav.FlyingAroundObstacle) || InCombat || tickCount < fieldWaitUntil)
        {
            nav.Stop();
            prime?.Moving();
            if (Busy)
            {
                return Wait("Waiting for the current action to finish.");
            }
            if (InCombat)
            {
                lastEnemySeen = tickCount;
                return Wait("In combat · checking enemy targets, casts and your enemy list.");
            }
            return Wait("Waiting for the objective to update or enemies to spawn.");
        }
        if (tickCount - lastEnemySeen > 95000)
        {
            visitedMarkers.Clear();
            lastEnemySeen = tickCount;
            ClearRoute();
        }
        IGameObject gameObject2 = ((objective != null && (objective.BaitItem == 0 || num > 0)) ? FindObjective(objective, player.Position) : null);
        if (gameObject2 == null || assignedTarget != gameObject2.GameObjectId)
        {
            ClearOwnedTarget();
        }
        if (gameObject2 != null && objective != null)
        {
            return ResolveObjective(gameObject2, objective, player.Position);
        }
        prime = null;
        RoutePoint routePoint = NextObjective(route, player.Position);
        if (routePoint != null)
        {
            Step step = Approach(routePoint, settings.Fly, 1.25f);
            if (step != Step.Done)
            {
                return step;
            }
            visitedMarkers.Add(routePoint.Position);
            fieldWaitUntil = tickCount + 2500;
            lastEnemySeen = tickCount;
        }
        else
        {
            nav.Stop();
        }
        if ((object)objective != null && objective.BaitItem != 0)
        {
            return Wait((num == 0) ? "Looking for a marked bait source to replenish leve bait." : $"Looking for an unused prime location · {num} leve bait left.");
        }
        return Wait("Searching for marked leve enemies and objectives.");
    }

    private IBattleNpc? PickEnemy(LeveRoute? route, IGameObject player, int bottles, bool awaitingSpawn)
    {
        if (route != null && activeSeen != route.Id)
        {
            return null;
        }
        IBattleNpc battleNpc = null;
        uint num = 0u;
        string text = "";
        int num2 = int.MaxValue;
        float num3 = float.PositiveInfinity;
        bool inCombat = InCombat;
        foreach (IBattleNpc item in objects.OfType<IBattleNpc>())
        {
            if (!TryMatchEnemy(item, route, player, inCombat, out Threat threat, out uint icon, out string reason))
            {
                continue;
            }
            bool flag = item.GameObjectId == engaging;
            bool nearby = FieldDecisions.InShotRange(player.Position, item.Position, item.HitboxRadius, 0L);
            int num4 = FieldDecisions.Priority(route?.Objective, item.NameId, flag, threat != Threat.None, nearby, bottles, prime?.Aiming ?? false, awaitingSpawn);
            if (num4 != int.MaxValue && num4 <= num2)
            {
                float num5 = (flag ? 0f : Vector3.DistanceSquared(item.Position, player.Position));
                if (num4 != num2 || !(num5 >= num3))
                {
                    battleNpc = item;
                    num = icon;
                    text = reason;
                    num2 = num4;
                    num3 = num5;
                }
            }
        }
        if (battleNpc != null)
        {
            (uint, uint, string) tuple = lastThreat;
            uint nameId = battleNpc.NameId;
            uint num6 = num;
            string text2 = text;
            if (tuple.Item1 != nameId || tuple.Item2 != num6 || tuple.Item3 != text2)
            {
                lastThreat = (Name: battleNpc.NameId, Icon: num, Reason: text);
                EncounterDetail = $"{battleNpc.Name.TextValue} · enemy #{battleNpc.NameId} · icon {num} · {text}";
            }
        }
        return battleNpc;
    }

    private unsafe bool TryMatchEnemy(IBattleNpc npc, LeveRoute? route, IGameObject player, bool fighting, out Threat threat, out uint icon, out string reason)
    {
        threat = Threat.None;
        icon = 0u;
        reason = "";
        if (npc.Address == 0 || !npc.IsTargetable || npc.IsDead || npc.CurrentHp == 0 || npc.BattleNpcKind != Dalamud.Game.ClientState.Objects.Enums.BattleNpcSubKind.Combatant || !Navigation.Valid(npc.Position))
        {
            return false;
        }
        GameObject* address = (GameObject*)npc.Address;
        icon = address->NamePlateIconId;
        bool flag = address->EventId.ContentId is EventHandlerContent.BattleLeveDirector or EventHandlerContent.CompanyLeveDirector;
        ushort entryId = address->EventId.EntryId;
        bool flag2 = route != null && flag && (entryId == route.Id || (activeDirectorEntry != 0 && entryId == activeDirectorEntry));
        ushort fateId = address->FateId;
        bool flag3 = ((fateId == 0 || fateId == ushort.MaxValue) ? true : false);
        bool otherEvent = !flag3 || (flag && entryId != 0 && !flag2);
        ulong num = npc.TargetObjectId;
        ulong num2 = (npc.IsCasting ? npc.CastTargetObjectId : 0);
        if (num == npc.GameObjectId || num == npc.EntityId)
        {
            num = 0uL;
        }
        if (num2 == npc.GameObjectId || num2 == npc.EntityId)
        {
            num2 = 0uL;
        }
        bool listed = fighting && OnEnemyList(npc.EntityId);
        bool isHostile = ((BattleChara*)npc.Address)->IsHostile;
        bool hostile = isHostile || (fighting && route != null && LeveRules.OnRoster(route, npc.NameId));
        threat = LeveRules.SelfDefense(player.GameObjectId, player.EntityId, num, num2, fighting, hostile, listed, otherEvent);
        if (threat != Threat.None)
        {
            reason = threat switch
            {
                Threat.Cast => "casting at you",
                Threat.Target => "targeting you",
                _ => "on your enemy list",
            };
            return true;
        }
        if (route == null)
        {
            return false;
        }
        bool flag4 = (!LeveRules.NoTarget(num) && num != player.GameObjectId && num != player.EntityId) || !LeveRules.NoTarget(num2);
        if (flag4 && !flag2)
        {
            return false;
        }
        flag3 = route.Id == 644;
        if (flag3)
        {
            uint nameId = npc.NameId;
            bool flag5 = nameId - 1735 <= 2;
            flag3 = flag5;
        }
        bool pageSpawn = flag3 && parchment.NewSpawn(Environment.TickCount64, npc.GameObjectId, npc.Position, flag4);
        if (!LeveRules.IsLeveEnemy(route, npc.NameId, icon, flag2, pageSpawn, otherEvent, isHostile))
        {
            return false;
        }
        reason = ((npc.NameId == 1008) ? "wanted target" : (flag2 ? "leve director" : ((icon == 71244) ? "leve icon" : "parchment spawn")));
        return true;
    }

    private unsafe static bool OnEnemyList(uint entityId)
    {
        UIState* ptr = UIState.Instance();
        bool flag = ptr == null;
        if (!flag)
        {
            bool flag2 = ((entityId == 0 || entityId == 3758096384u) ? true : false);
            flag = flag2;
        }
        if (flag)
        {
            return false;
        }
        Span<HaterInfo> haters = ptr->Hater.Haters;
        int num = Math.Clamp(ptr->Hater.HaterCount, 0, haters.Length);
        for (int i = 0; i < num; i++)
        {
            if (haters[i].EntityId == entityId)
            {
                return true;
            }
        }
        return false;
    }

    private unsafe Step Engage(IGameObject player, IBattleNpc enemy, RunSettings settings, MarkedPull? pull = null)
    {
        long num = (lastEnemySeen = Environment.TickCount64);
        uint actualJob = objects.LocalPlayer?.ClassJob.RowId ?? 0;
        uint num2 = World.RangeJob(actualJob);
        if (engaging != enemy.GameObjectId)
        {
            ReleaseAttack();
            ResetEngagement();
            ClearRoute();
            engaging = enemy.GameObjectId;
            approachStarted = num;
        }
        if (lastEngaged != 0L && enemy.CurrentHp < lastHp)
        {
            lastEngaged = num;
            recovery.Progress();
        }
        if (pull != null && InCombat) recovery.Progress();
        lastHp = enemy.CurrentHp;
        long noDamageMs = ((settings.Manual || lastEngaged == 0L) ? 0 : (num - lastEngaged));
        bool flag = FieldDecisions.CanAttack(num2, player.Position, enemy.Position, enemy.HitboxRadius, noDamageMs);
        ReleaseDismountDelay();
        var movement = nav.Provider.Optimization;
        // Continue a verified recovery through mount animation and touchdown,
        // even if the moving enemy briefly comes into range while airborne.
        if (nav.FlyingAroundObstacle)
        {
            if (!InCombat)
            {
                var step = MoveResult(nav.ContinueFlight(player.Position));
                if (!nav.FlyingAroundObstacle && step == Step.Waiting)
                {
                    rangedApproach = null;
                    approachStarted = num;
                }
                return step;
            }
            nav.Reset();
        }
        if (Mounted || Flying || !flag)
        {
            if (num - approachStarted > 60000)
            {
                return Block("Could not reach the enemy in one minute.");
            }
            combat.Release();
            if (Busy)
            {
                return Wait("Waiting for the mount animation.");
            }
            if (Mounted && !Flying && (flag || InCombat || !movement.Enabled || !movement.RemainMounted))
            {
                nav.Stop();
                RequestDismount(1000);
                return Wait("Dismounting to engage the enemy.");
            }
            if (Flying)
            {
                Vector3 position = enemy.Position;
                if (num2 == FieldDecisions.Machinist && nav.Ready())
                {
                    if (!engagementLanding.HasValue)
                    {
                        var aim = FieldDecisions.LandingAim(player.Position, position);
                        var floor = nav.Floor(aim + new Vector3(0, 12, 0));
                        engagementLanding = floor is { } landing && Navigation.Valid(landing)
                            && FieldDecisions.InShotRange(landing, position, enemy.HitboxRadius)
                            ? landing : position;
                    }
                    position = engagementLanding.Value;
                }
                var step = Approach(new RoutePoint(Territory, 0, position), fly: false);
                return step == Step.Done ? Wait("Checking enemy range.") : step;
            }
            if (nav.Ready())
            {
                // Recheck attack eligibility on every tick, including when the
                // enemy moves during approach. Fall back to the original path
                // when the projected ranged point cannot be reached.
                if (movement.Enabled && movement.OptimizedLanding && num2 == FieldDecisions.Machinist && !useDirectApproach)
                {
                    if (rangedApproach is not { } point ||
                        !FieldDecisions.InShotRange(point, enemy.Position, enemy.HitboxRadius, noDamageMs))
                    {
                        var aim = FieldDecisions.RangedApproach(player.Position, enemy.Position, noDamageMs);
                        rangedApproach = nav.Project(aim, 2f, 3f);
                    }
                    if (rangedApproach is { } ranged &&
                        FieldDecisions.InShotRange(ranged, enemy.Position, enemy.HitboxRadius, noDamageMs) &&
                        Vector3.DistanceSquared(player.Position, ranged) > 1f)
                    {
                        var step = nav.Move(player.Position, ranged, flight: false, enemyId: engaging);
                        if (nav.LastFailureWasPath && !nav.RoutingAroundObstacle) useDirectApproach = true;
                        return MoveResult(step);
                    }
                    useDirectApproach = true;
                }
                Vector3? vector3 = nav.Project(enemy.Position, 3f, 4f);
                if (vector3.HasValue)
                {
                    Vector3 valueOrDefault2 = vector3.GetValueOrDefault();
                    return MoveResult(nav.Move(player.Position, valueOrDefault2, flight: false, enemyId: engaging));
                }
            }
            return Wait("Finding a reachable approach to the enemy.");
        }
        nav.Stop();
        if (Busy)
        {
            return Wait("Waiting for the current action to finish.");
        }
        approachStarted = num;
        if (lastEngaged == 0L)
        {
            lastEngaged = num;
        }
        if (!settings.Manual && num - lastEngaged > 25000)
        {
            return Block("No damage to " + enemy.Name.TextValue + " for 25 seconds. " +
                (recovery.Detail.Length == 0 ? "Check range and combat control." : recovery.Detail));
        }
        if (target.Target?.GameObjectId != enemy.GameObjectId)
        {
            target.Target = enemy;
            assignedTarget = enemy.GameObjectId;
            return Wait("Targeting " + enemy.Name.TextValue + ".");
        }
        if (settings.Manual)
        {
            return Wait("Manual combat · " + enemy.Name.TextValue);
        }
        if (settings.UseRotation)
        {
            if (!combat.Ensure(settings.BossPreset))
            {
                return Block(combat.Detail);
            }
            if (!openerSent && settings.OpenerAction != 0 && !InCombat && CanAct(1000))
            {
                ActionManager* ptr = ActionManager.Instance();
                if (ptr != null && ptr->GetActionStatus(ActionType.Action, settings.OpenerAction, enemy.GameObjectId, checkRecastActive: true, checkCastingActive: true, null) == 0)
                {
                    openerSent = ptr->UseAction(ActionType.Action, settings.OpenerAction, enemy.GameObjectId, 0u, ActionManager.UseActionMode.None, 0u, null);
                }
                else
                {
                    openerSent = true;
                }
            }
        }
        // A stuck toggle can report either state. Give a due recovery check
        // priority over another attempt to arm it on the same action throttle.
        if (pull is { } objective && num >= nextAction && recovery.BeginCheck(num, noDamageMs,
            actualJob, settings, InCombat, engaging, target.Target?.GameObjectId ?? 0))
            RecoverMarkedPull(player, enemy, objective, num);

        UIState* ptr2 = UIState.Instance();
        if (ptr2 == null)
        {
            return Wait(recovery.Detail.Length > 0 ? recovery.Detail : "Waiting for the auto-attack controls.");
        }
        bool active = ptr2->WeaponState.AutoAttackState.Get();
        autoAttack.Observe(active);
        if (LeveRules.NeedsAutoAttack(settings, target.Target?.GameObjectId == engaging, active) && CanAct(850))
        {
            bool accepted = ptr2->WeaponState.AutoAttackState.Set(newState: true);
            autoAttack.Requested(engaging, accepted, ptr2->WeaponState.AutoAttackState.Get());
        }
        string value2 = ((num2 == 31) ? $" · {FieldDecisions.Gap(player.Position, enemy.Position, enemy.HitboxRadius):0.0}y" : "");
        var mode = settings.UseRotation ? combat.Detail : autoAttack.Detail;
        if (pull != null && !settings.UseRotation && actualJob == FieldDecisions.Machinist && !InCombat)
            mode = recovery.Detail.Length > 0 ? recovery.Detail : $"{mode} · no hit for {noDamageMs / 1000.0:0.0}s";
        return Wait($"{enemy.Name.TextValue} · {mode}{value2} · {enemy.CurrentHp} HP");
    }

    private unsafe void RecoverMarkedPull(IGameObject player, IBattleNpc enemy, MarkedPull pull, long now)
    {
        var route = pull.Route;
        // Revalidate the same leve actor. Never fire at a new selection, a
        // self-defence match, a different event, or a stale object-table slot.
        if (!Available || !SameCharacter || Dead || Busy || Mounted || Flying || InCombat ||
            state.IsPvP || !pull.Matches(activeSeen, enemy.NameId) || !IsActiveDirector(route.Id) ||
            route.Start.Territory != Territory || player.Address == 0 || enemy.Address == 0 ||
            objects.LocalPlayer?.ClassJob.RowId != FieldDecisions.Machinist ||
            target.Target?.GameObjectId != engaging || enemy.GameObjectId != engaging ||
            !TryMatchEnemy(enemy, route, player, false, out var threat, out _, out _) || threat != Threat.None ||
            !FieldDecisions.InShotRange(player.Position, enemy.Position, enemy.HitboxRadius))
            return;

        var actions = ActionManager.Instance();
        if (actions == null)
        {
            recovery.Blocked("action controls unavailable");
            return;
        }
        uint shot = actions->GetAdjustedActionId(MarkedPullRecovery.SplitShot);
        if (!MarkedPullRecovery.IsShot(shot) || !ActionManager.CanUseActionOnTarget(shot, (GameObject*)enemy.Address))
        {
            recovery.Blocked("shot unavailable for this target");
            return;
        }
        var point = enemy.Position;
        actions->AutoFaceTargetPosition(&point, engaging);
        uint status = actions->GetActionStatus(ActionType.Action, shot, engaging,
            checkRecastActive: true, checkCastingActive: true, null);
        if (status != 0)
        {
            recovery.Blocked($"game status {status}");
            return;
        }
        if (target.Target?.GameObjectId != engaging || enemy.CurrentHp != lastHp || InCombat || !CanAct(1000)) return;
        ushort sequence = actions->LastUsedActionSequence;
        if (!actions->UseAction(ActionType.Action, shot, engaging, 0u, ActionManager.UseActionMode.None, 0u, null))
        {
            recovery.Blocked("game declined the shot");
            return;
        }
        activity.OwnAction(sequence, actions->LastUsedActionSequence);
        recovery.Sent(now);
    }

    private unsafe void ReleaseAttack()
    {
        ulong num = autoAttack.Relinquish();
        if (num == 0L || !Available || !SameCharacter || Dead)
        {
            return;
        }
        IGameObject? gameObject = target.Target;
        if (gameObject != null && gameObject.GameObjectId == num)
        {
            UIState* ptr = UIState.Instance();
            if (ptr != null && ptr->WeaponState.AutoAttackState.Get())
            {
                ptr->WeaponState.AutoAttackState.Set(newState: false);
            }
        }
    }

    private void ResetEngagement()
    {
        engaging = 0uL;
        engagementLanding = rangedApproach = null;
        useDirectApproach = false;
        lastEngaged = (lastHp = 0u);
        openerSent = false;
        recovery.Reset();
    }

    private unsafe RoutePoint? NextObjective(LeveRoute route, Vector3 from)
    {
        AgentHUD* ptr = AgentHUD.Instance();
        if (ptr == null || !nav.Ready())
        {
            return null;
        }
        List<Vector3> list = new List<Vector3>();
        foreach (ref MapMarkerData mapMarker in ptr->MapMarkers)
        {
            MapMarkerData current = mapMarker;
            if (current.IconId != 60492 || (current.TerritoryTypeId != 0 && current.TerritoryTypeId != Territory) || (current.DataId != route.Id && !Same(Text(current.TooltipString), route.Name)) || !Navigation.Valid(current.Position))
            {
                continue;
            }
            Vector3 position = current.Position;
            float y = route.Start.Position.Y;
            if (MathF.Abs(position.Y) < 0.01f)
            {
                position.Y = y;
            }
            Vector3? vector = nav.Floor(position + new Vector3(0f, 16f, 0f));
            if (vector.HasValue)
            {
                Vector3 ground = vector.GetValueOrDefault();
                if (!visitedMarkers.Any((Vector3 v) => Vector3.DistanceSquared(v, ground) < 9f))
                {
                    list.Add(ground);
                }
            }
        }
        if (list.Count != 0)
        {
            return new RoutePoint(Territory, 0u, list.MinBy(p => DetouringTo(p) ? -1f : Vector3.DistanceSquared(from, p)));
        }
        return null;
    }

    private IGameObject? FindNpc(RoutePoint point)
    {
        return objects.Where((IGameObject npc) => npc.BaseId == point.NpcId && npc.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc && npc.IsTargetable && Vector3.DistanceSquared(npc.Position, point.Position) < 2025f).MinBy((IGameObject npc) => Vector3.DistanceSquared(npc.Position, point.Position));
    }

    private void RequestDismount(int throttleMs)
    {
        if (CanAct(throttleMs) && UseGeneralAction(23u))
            pendingDismount = nextAction;
    }

    private void ReleaseDismountDelay()
    {
        if (pendingDismount == 0) return;
        var movement = nav.Provider.Optimization;
        if (movement.Enabled && movement.FastDismount &&
            FieldDecisions.ReadyForFollowup(Environment.TickCount64, nextAction, pendingDismount, Busy, Mounted, Flying))
            nextAction = 0;
        if (nextAction != pendingDismount || Environment.TickCount64 >= pendingDismount) pendingDismount = 0;
    }

    private unsafe static bool UseGeneralAction(uint id)
    {
        ActionManager* ptr = ActionManager.Instance();
        return ptr != null && ptr->GetActionStatus(ActionType.GeneralAction, id) == 0 &&
            ptr->UseAction(ActionType.GeneralAction, id, 3758096384uL, 0u, ActionManager.UseActionMode.None, 0u, null);
    }

    public void ReleaseControls(bool keepResultPrompt = false)
    {
        nav.Stop();
        defending = false;
        if (keepResultPrompt)
        {
            dialogue.FieldControl();
        }
        else
        {
            dialogue.Release();
        }
        ReleaseAttack();
        ResetEngagement();
        combat.Release();
        ClearOwnedTarget();
        ClearRoute();
    }

    private void ClearOwnedTarget()
    {
        if (assignedTarget != 0L && Available && SameCharacter && target.Target?.GameObjectId == assignedTarget)
        {
            target.Target = null;
        }
        assignedTarget = 0uL;
    }

    private void ClearRoute()
    {
        nav.Reset();
        travelingTo = null;
        mountAttempts = 0;
        takeoffAt = 0L;
        airborneDeparture = false;
    }

    private Step MoveResult(Step result)
    {
        Detail = nav.Detail;
        return result;
    }

    private Step Wait(string detail)
    {
        Detail = detail;
        return Step.Waiting;
    }

    private Step Block(string detail)
    {
        Detail = detail;
        return Step.Blocked;
    }

    private bool CanAct(int delay = 800)
    {
        ReleaseDismountDelay();
        long tickCount = Environment.TickCount64;
        if (tickCount < nextAction)
        {
            return false;
        }
        nextAction = tickCount + delay;
        return true;
    }

    public unsafe IReadOnlySet<string>? Offered(LeveRoute route)
    {
        AtkUnitBase* ptr = Ready("GuildLeve");
        bool flag = conversationNpc != route.Pickup.NpcId || ptr == null || ptr->AtkValues == null || ptr->AtkValuesCount <= 1233;
        if (!flag)
        {
            AtkValueType type = ptr->AtkValues[25].Type;
            bool flag2 = ((type == AtkValueType.Int || type == AtkValueType.UInt) ? true : false);
            flag = !flag2;
        }
        if (flag)
        {
            return null;
        }
        uint uInt = ptr->AtkValues[25].UInt;
        if (uInt > 100)
        {
            return null;
        }
        HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < uInt; i++)
        {
            string text = AtkText(ptr, 626 + i * 2);
            if (!string.IsNullOrWhiteSpace(text))
            {
                hashSet.Add(text);
            }
        }
        return hashSet;
    }

    public unsafe Step Accept(LeveRoute route)
    {
        if (!dialogue.Acquire())
        {
            return Block("TextAdvance is controlled by another plugin.");
        }
        if (UnexpectedPrompt())
        {
            return Block("An unrelated prompt is open at the levemete.");
        }
        AtkUnitBase* ptr = Ready("GuildLeve");
        if (ptr != null)
        {
            if (conversationNpc != route.Pickup.NpcId || route.Pickup.Territory != Territory || !AtPickup(route))
            {
                return Block("The leve list did not come from the selected levemete.");
            }
            bool flag = ptr->AtkValues == null || ptr->AtkValuesCount <= 1233;
            if (!flag)
            {
                AtkValueType type = ptr->AtkValues[25].Type;
                bool flag2 = ((type == AtkValueType.Int || type == AtkValueType.UInt) ? true : false);
                flag = !flag2;
            }
            if (flag)
            {
                return Wait("Waiting for the levequest list.");
            }
            uint uInt = ptr->AtkValues[25].UInt;
            switch (uInt)
            {
            case 0u:
                return Wait("The selected levequest category is empty.");
            default:
                return Block("The leve list does not match the expected game UI layout.");
            case >= 1 and <= 100:
            {
                int num = -1;
                for (int i = 0; i < uInt; i++)
                {
                    if (Same(AtkText(ptr, 626 + i * 2), route.Name))
                    {
                        if (num >= 0)
                        {
                            return Block("Multiple offered leves share the selected title.");
                        }
                        num = i;
                    }
                }
                if (num < 0)
                {
                    return Wait("The levemete is not currently offering " + route.Name + ".");
                }
                AddonJournalDetail* ptr2 = (AddonJournalDetail*)Ready("JournalDetail");
                if (Same(AtkText(ptr, 1233), route.Name) && ptr2 != null)
                {
                    var agent = AgentLeveQuest.Instance();
                    if (agent != null && agent->IsAgentActive() && agent->LeveRowId != 0 && agent->LeveRowId != route.Id)
                        return Wait("Waiting for the selected leve ID in the detail window.");
                    if (!CanAct())
                    {
                        return Step.Waiting;
                    }
                    if (!Click(&ptr2->AtkUnitBase, ptr2->AcceptMapButton))
                    {
                        return Wait("Waiting for the leve's Accept button.");
                    }
                    return Step.Done;
                }
                if (CanAct())
                {
                    Fire(ptr, 13, num, route.Id);
                }
                return Wait("Selecting " + route.Name + ".");
            }
            }
        }
        AddonSelectString* ptr3 = (AddonSelectString*)Ready("SelectString");
        if (ptr3 != null)
        {
            if (conversationNpc != route.Pickup.NpcId)
            {
                return Block("The open menu belongs to another conversation.");
            }
            uint id = route.Category switch
            {
                13u => 9u,
                14u => 10u,
                15u => 11u,
                _ => World.Assignment(route),
            };
            var label = catalog.AssignmentText(id);
            int num2 = id is >= 14 and <= 16
                ? FindLargeMenu(&ptr3->PopupMenu.PopupMenu, label)
                : FindMenu(&ptr3->PopupMenu.PopupMenu, label);
            if (num2 < 0)
            {
                return Block("The levemete menu does not offer the selected levequest category.");
            }
            if (CanAct())
            {
                Fire(&ptr3->AtkUnitBase, num2);
            }
            return Wait("Opening the levequest list.");
        }
        return Interact(route.Pickup);
    }

    public Step ClosePickup(LeveRoute route)
    {
        return CloseReceipt(route.Pickup.NpcId);
    }

    public Step CloseTurnIn(LeveRoute route)
    {
        Step num = CloseReceipt(route.TurnIn.NpcId);
        if (num == Step.Done)
        {
            activeSeen = (rewardSeen = 0);
        }
        return num;
    }

    public unsafe Step Initiate(LeveRoute route, int difficulty)
    {
        if (InCombat || Busy)
        {
            return Wait("Waiting to initiate on foot and out of combat.");
        }
        if (!DialogueOpen && journalRequested == 0)
        {
            IGameObject player = Player;
            if (player != null && (Mounted || Flying || Vector3.Distance(player.Position, route.Start.Position) > 3.5f))
            {
                Step step = Approach(route.Start, fly: false);
                if (step != Step.Done)
                {
                    return step;
                }
                return Wait("Rechecking the start location.");
            }
        }
        if (Mounted || Flying)
        {
            return Wait("Waiting to initiate on foot.");
        }
        if (!dialogue.Acquire())
        {
            return Block("TextAdvance is controlled by another plugin.");
        }
        if (Visible("Trade") || Visible("Request") || Visible("SelectString") || Visible("SelectIconString"))
        {
            return Block("Unexpected interaction during leve activation.");
        }
        if (Visible("SelectYesno"))
        {
            AddonSelectYesno* ptr = (AddonSelectYesno*)Ready("SelectYesno");
            if (ptr == null)
            {
                return Wait("Waiting for the activation warning.");
            }
            string text = Prompt(ptr);
            if (text.Length == 0)
            {
                return Wait("Reading the activation warning.");
            }
            if (!LeveRules.HomeWarning(route.Id, journalRequested, initiateSent, text, catalog.HomePointWarning))
            {
                return Block("Unrecognized activation prompt. Close it to continue.");
            }
            if (!homeWarningSent && CanAct())
            {
                homeWarningSent = Answer(ptr, yes: true);
            }
            return Wait("Confirming the leve home-point warning.");
        }
        AtkUnitBase* ptr2 = Ready("GuildLeveDifficulty");
        if (ptr2 != null)
        {
            if (journalRequested != route.Id || !initiateSent)
            {
                return Block("The difficulty window does not belong to the selected leve.");
            }
            string text2 = AtkText(ptr2, 0);
            if (text2.Length == 0)
            {
                return Wait("Reading the difficulty window title.");
            }
            if (!Same(text2, route.Name))
            {
                return Block("The difficulty window names a different leve.");
            }
            AtkComponentSlider* difficultySlider = ((AddonGuildLeveDifficulty*)ptr2)->DifficultySlider;
            if (difficultySlider == null)
            {
                return Wait("Waiting for the difficulty slider.");
            }
            if (difficultySlider->MaxValue == difficultySlider->MinValue && difficulty > 0)
            {
                return Wait("Waiting for the difficulty range.");
            }
            int? num = LeveRules.Difficulty(difficultySlider->MinValue, difficultySlider->MaxValue, difficulty);
            if (!num.HasValue)
            {
                return Block("The game declined the requested difficulty.");
            }
            if (difficultySlider->Value != num.Value)
            {
                if (CanAct())
                {
                    difficultySlider->SetValue(num.Value);
                }
                return Wait($"Selecting difficulty +{difficulty}.");
            }
            if (!CanAct())
            {
                return Step.Waiting;
            }
            if (!Click(ptr2, ptr2->GetComponentButtonById(7u)))
            {
                return Wait("Waiting for the difficulty confirmation button.");
            }
            return Step.Done;
        }
        AddonJournalDetail* ptr3 = (AddonJournalDetail*)Ready("JournalDetail");
        if (ptr3 != null)
        {
            if (journalRequested != route.Id)
            {
                return Block("Close the open journal detail so Sentinel Leves can open the correct entry.");
            }
            if (!SelectedLeve(route.Id))
            {
                return Wait("Waiting for the selected journal entry.");
            }
            if (!initiateSent && CanAct() && Click(&ptr3->AtkUnitBase, ptr3->InitiateButton))
            {
                initiateSent = true;
            }
            return Wait("Waiting for the difficulty dialog.");
        }
        if (Visible("GuildLeveDifficulty") || Visible("JournalDetail"))
        {
            return Wait("Waiting for the journal to load.");
        }
        if (DialogueOpen)
        {
            return Block("Unexpected dialogue while opening the leve journal.");
        }
        if (journalRequested == 0 && CanAct(1600))
        {
            AgentQuestJournal* ptr4 = AgentQuestJournal.Instance();
            if (ptr4 != null)
            {
                ptr4->OpenForQuest(route.Id, 2u, 0);
                journalRequested = route.Id;
            }
        }
        return Wait("Opening the journal for " + route.Name + ".");
    }

    private unsafe static bool SelectedLeve(ushort id)
    {
        AgentQuestJournal* ptr = AgentQuestJournal.Instance();
        if (ptr != null && ptr->SelectedQuestType == 2)
        {
            return ptr->SelectedQuestId == id;
        }
        return false;
    }

    public unsafe Step CloseActiveJournal(LeveRoute route)
    {
        if (Visible("SelectYesno") || Visible("Request") || Visible("Trade"))
        {
            return Block("Unexpected prompt over the leve journal.");
        }
        if (!SelectedLeve(route.Id))
        {
            return Block("The open journal is showing a different entry.");
        }
        AtkUnitBase* ptr = Ready("Journal");
        if (ptr == null)
        {
            ptr = Ready("JournalDetail");
        }
        if (ptr != null && CanAct())
        {
            ptr->Close(fireCallback: true);
        }
        return Wait("Closing the active leve journal.");
    }

    public unsafe Step SettleResult(LeveRoute route, bool returnToNpc)
    {
        if (!dialogue.Acquire())
        {
            return Block("TextAdvance is controlled by another plugin.");
        }
        if (Visible("Request") || Visible("Trade"))
        {
            return Block("Unexpected interaction after the leve.");
        }
        if (Visible("SelectYesno"))
        {
            resultQuietAt = 0L;
            AddonSelectYesno* ptr = (AddonSelectYesno*)Ready("SelectYesno");
            if (ptr == null || Prompt(ptr).Length == 0)
            {
                return Wait("Waiting for the return prompt.");
            }
            if (activeSeen != route.Id || !ReturnPrompt(Prompt(ptr)))
            {
                return Block("An unrecognized confirmation is open after the leve.");
            }
            if (!resultSent && CanAct())
            {
                resultSent = Answer(ptr, returnToNpc);
            }
            return Wait(returnToNpc ? "Accepting the game's return to the levemete." : "Staying in the field for the next leve.");
        }
        if (Visible("JournalDetail") || Visible("Journal"))
        {
            return CloseActiveJournal(route);
        }
        if (InCombat || condition[ConditionFlag.BoundByDuty] || DialogueOpen)
        {
            resultQuietAt = 0L;
            return Wait("Waiting for leve combat and the result scene to finish.");
        }
        long tickCount = Environment.TickCount64;
        if (resultQuietAt == 0L)
        {
            resultQuietAt = tickCount;
        }
        if (tickCount - resultQuietAt < 2000)
        {
            return Wait("Waiting for the leve result to settle.");
        }
        if (!finishedLeves.Contains(route.Id))
        {
            return Block("The duty ended without a confirmed leve result. Check the journal.");
        }
        dialogue.Release();
        activeSeen = 0;
        ResetConversation();
        return Step.Done;
    }

    public unsafe ushort VisibleReward(IReadOnlyList<LeveRoute> queued)
    {
        AddonJournalResult* ptr = (AddonJournalResult*)Ready("JournalResult");
        if (ptr == null || conversationNpc == 0 || rewardSeen != 0)
        {
            return 0;
        }
        AgentLeveQuest* ptr2 = AgentLeveQuest.Instance();
        foreach (LeveRoute item in queued)
        {
            if (item.TurnIn.NpcId == conversationNpc)
            {
                if (ptr2 != null && ptr2->IsAgentActive() && ptr2->LeveRowId == item.Id)
                {
                    return item.Id;
                }
                if ((ptr->AtkTextNode250 != null && Same(Text(&ptr->AtkTextNode250->NodeText), item.Name)) || (ptr->AtkTextNode258 != null && Same(Text(&ptr->AtkTextNode258->NodeText), item.Name)))
                {
                    return item.Id;
                }
            }
        }
        return 0;
    }

    public unsafe Step Claim(LeveRoute route)
    {
        if (!dialogue.Acquire())
        {
            return Block("TextAdvance is controlled by another plugin.");
        }
        if (UnexpectedPrompt())
        {
            return Block("An unexpected prompt is open during reward collection.");
        }
        if (rewardSeen != 0 && rewardSeen != route.Id)
        {
            if (Environment.TickCount64 - rewardClickedAt < 1300)
            {
                return Wait("Waiting for the previous reward to clear.");
            }
            rewardSeen = (selectedReward = 0);
        }
        AddonJournalResult* ptr = (AddonJournalResult*)Ready("JournalResult");
        if (ptr != null)
        {
            if (conversationNpc != route.TurnIn.NpcId)
            {
                return Block("The reward window came from a different interaction.");
            }
            AgentLeveQuest* ptr2 = AgentLeveQuest.Instance();
            bool flag = ptr2 != null && ptr2->IsAgentActive();
            if (flag && ptr2->LeveRowId != 0 && ptr2->LeveRowId != route.Id)
            {
                return Wait("Waiting for the selected reward window.");
            }
            if ((!flag || (ptr2->LeveRowId != route.Id && !Same(Text(&ptr2->LeveQuestName), route.Name))) && (ptr->AtkTextNode250 == null || !Same(Text(&ptr->AtkTextNode250->NodeText), route.Name)) && (ptr->AtkTextNode258 == null || !Same(Text(&ptr->AtkTextNode258->NodeText), route.Name)) && selectedReward != route.Id)
            {
                return Wait("Check that the visible reward belongs to the selected leve before proceeding.");
            }
            if (!CanAct())
            {
                return Step.Waiting;
            }
            if (!Click(&ptr->AtkUnitBase, ptr->CompleteButton))
            {
                return Wait("Waiting for the leve reward's Complete button.");
            }
            rewardSeen = route.Id;
            rewardClickedAt = Environment.TickCount64;
            finishedLeves.Remove(route.Id);
            return Step.Done;
        }
        AddonSelectIconString* ptr3 = (AddonSelectIconString*)Ready("SelectIconString");
        if (ptr3 != null)
        {
            if (conversationNpc != route.TurnIn.NpcId)
            {
                return Block("The reward picker belongs to another conversation.");
            }
            int num = FindMenu(&ptr3->PopupMenu.PopupMenu, route.Name);
            if (num < 0)
            {
                return Block("The reward picker does not list the selected leve.");
            }
            if (CanAct() && Fire(&ptr3->AtkUnitBase, num))
            {
                selectedReward = route.Id;
            }
            return Wait("Selecting the reward for " + route.Name + ".");
        }
        AddonSelectString* ptr4 = (AddonSelectString*)Ready("SelectString");
        if (ptr4 != null)
        {
            if (conversationNpc != route.TurnIn.NpcId)
            {
                return Block("The open reward menu belongs to another conversation.");
            }
            int num2 = FindMenu(&ptr4->PopupMenu.PopupMenu, route.Name);
            int num3 = ((num2 >= 0) ? num2 : FindMenu(&ptr4->PopupMenu.PopupMenu, catalog.AssignmentText(13u)));
            if (num3 < 0)
            {
                return Block("The levemete did not offer a reward. Check for a completed leve in the journal.");
            }
            if (CanAct() && Fire(&ptr4->AtkUnitBase, num3) && (num2 >= 0 || JournalCount == 1))
            {
                selectedReward = route.Id;
            }
            return Wait("Opening the levemete reward.");
        }
        return Interact(route.TurnIn);
    }

    internal bool RestoreRecipient(RoutePoint point)
    {
        if (!SameCharacter || point.NpcId == 0 || point.Territory != Territory ||
            !DialogueOpen || InCombat || Player is not { } player ||
            FindNpc(point) is not { } npc || Vector3.DistanceSquared(player.Position, npc.Position) > 25f)
            return false;
        conversationNpc = point.NpcId;
        return true;
    }

    public unsafe Step Interact(RoutePoint point)
    {
        if (Visible("Talk"))
        {
            return Wait(dialogue.IsSkippingTalk ? "Waiting for the levemete's dialogue." : "Advance the levemete's dialogue or enable TextAdvance.");
        }
        if (DialogueOpen)
        {
            return Wait("Waiting for the levemete's UI to settle.");
        }
        IGameObject player = Player;
        if (player == null || Busy || InCombat)
        {
            return Wait("Waiting to interact on foot, out of combat.");
        }
        IGameObject gameObject = FindNpc(point);
        if (gameObject == null || Mounted || Flying || Vector3.Distance(player.Position, gameObject.Position) > 3.6f)
        {
            Step step = Approach(point, fly: false);
            if (step != Step.Done)
            {
                return step;
            }
            return Wait("Checking the levemete's position.");
        }
        if (Environment.TickCount64 - interactAt < 5500 || !CanAct())
        {
            return Wait("Waiting for the levemete's response.");
        }
        TargetSystem* ptr = TargetSystem.Instance();
        if (ptr == null)
        {
            return Wait("Waiting for the client target system.");
        }
        conversationNpc = point.NpcId;
        interactAt = Environment.TickCount64;
        target.Target = gameObject;
        ptr->InteractWithObject((GameObject*)gameObject.Address, checkLineOfSight: false);
        return Wait("Speaking with " + catalog.NpcName(point.NpcId) + ".");
    }

    private unsafe Step CloseReceipt(uint expectedNpc)
    {
        nav.Stop();
        if (UnexpectedPrompt() || Visible("SelectIconString"))
        {
            return Block("A prompt is still open. Resolve it in game to continue.");
        }
        if (conversationNpc != 0 && conversationNpc != expectedNpc)
        {
            return Block("An unexpected levemete interaction interrupted the run.");
        }
        AtkUnitBase* ptr = Ready("GuildLeve");
        if (ptr != null)
        {
            if (CanAct())
            {
                Fire(ptr, -1);
            }
            return Wait("Closing the battleleve list.");
        }
        AtkUnitBase* ptr2 = Ready("JournalDetail");
        if (ptr2 != null)
        {
            if (CanAct())
            {
                ptr2->Close(fireCallback: true);
            }
            return Wait("Closing the leve journal detail.");
        }
        AddonSelectString* menu = (AddonSelectString*)Ready("SelectString");
        if (menu != null)
        {
            if ((FindMenu(&menu->PopupMenu.PopupMenu, catalog.AssignmentText(1u)) < 0 && FindMenu(&menu->PopupMenu.PopupMenu, catalog.AssignmentText(13u)) < 0 && !Enumerable.Range(9, 3).Any((int row) => FindMenu(&menu->PopupMenu.PopupMenu, catalog.AssignmentText((uint)row)) >= 0)) || conversationNpc != expectedNpc)
            {
                return Block("The remaining menu is not a recognized levemete menu.");
            }
            if (CanAct())
            {
                menu->Close(fireCallback: true);
            }
            return Wait("Closing the leve conversation.");
        }
        if (DialogueOpen)
        {
            return Wait("Waiting until the game releases the levemete dialogue.");
        }
        dialogue.Release();
        ResetConversation();
        return Step.Done;
    }

    private void ResetConversation()
    {
        conversationNpc = 0u;
        journalRequested = 0;
        initiateSent = false;
        homeWarningSent = (resultSent = false);
        selectedReward = 0;
        resultQuietAt = 0L;
        interactAt = 0L;
        visitedMarkers.Clear();
        objectiveCooldowns.Clear();
        lastEnemySeen = 0L;
        ResetEngagement();
        ResetField();
    }

    private bool UnexpectedPrompt()
    {
        if (!Visible("SelectYesno") && !Visible("Request"))
        {
            return Visible("Trade");
        }
        return true;
    }

    private unsafe bool Visible(string name)
    {
        AtkUnitBase* addonByName = gui.GetAddonByName<AtkUnitBase>(name);
        if (addonByName != null)
        {
            return addonByName->IsVisible;
        }
        return false;
    }

    public unsafe AtkUnitBase* Ready(string name)
    {
        AtkUnitBase* addonByName = gui.GetAddonByName<AtkUnitBase>(name);
        if (addonByName == null || !addonByName->IsVisible || !addonByName->IsReady)
        {
            return null;
        }
        return addonByName;
    }

    private unsafe bool IsReturnPromptOpen()
    {
        AddonSelectYesno* ptr = (AddonSelectYesno*)Ready("SelectYesno");
        if (ptr != null)
        {
            return ReturnPrompt(Prompt(ptr));
        }
        return false;
    }

    private bool ReturnPrompt(string prompt)
    {
        if (!LeveRules.ReturnPrompt(prompt, catalog.ResultText(0u)))
        {
            return LeveRules.ReturnPrompt(prompt, catalog.ResultText(1u));
        }
        return true;
    }

    public unsafe static string Prompt(AddonSelectYesno* prompt)
    {
        if (prompt->PromptText == null)
        {
            return AtkText(&prompt->AtkUnitBase, 0);
        }
        return Text(&prompt->PromptText->NodeText);
    }

    public unsafe static bool Answer(AddonSelectYesno* prompt, bool yes)
    {
        AtkComponentButton* ptr = (yes ? prompt->YesButton : prompt->NoButton);
        if (ptr == null || !ptr->IsEnabled || ptr->OwnerNode == null || !ptr->OwnerNode->AtkResNode.IsVisible())
        {
            return false;
        }
        if (!Click(&prompt->AtkUnitBase, ptr))
        {
            return Fire(&prompt->AtkUnitBase, (!yes) ? 1 : 0);
        }
        return true;
    }

    private unsafe static int FindLargeMenu(PopupMenu* popup, string template)
    {
        if (popup == null || popup->EntryNames == null || popup->EntryCount is < 1 or > 40) return -1;
        int found = -1;
        for (int i = 0; i < popup->EntryCount; i++)
        {
            if (!RouteGuards.LargeMenu(CString((nint)popup->EntryNames[i].Value), template)) continue;
            if (found >= 0) return -1;
            found = i;
        }
        return found;
    }

    public unsafe static int FindMenu(PopupMenu* popup, string text)
    {
        bool flag = popup == null || popup->EntryNames == null;
        if (!flag)
        {
            int entryCount = popup->EntryCount;
            bool flag2 = ((entryCount <= 0 || entryCount > 40) ? true : false);
            flag = flag2;
        }
        if (flag)
        {
            return -1;
        }
        int num = -1;
        for (int i = 0; i < popup->EntryCount; i++)
        {
            if (Same(Regex.Replace(CString((nint)popup->EntryNames[i].Value), "\\s*[（(]\\d+[)）]\\s*[.。]?\\s*$", ""), text))
            {
                if (num >= 0)
                {
                    return -1;
                }
                num = i;
            }
        }
        return num;
    }

    public static bool Same(string left, string right)
    {
        return LeveRules.SameTitle(left, right);
    }

    private static string CString(nint ptr)
    {
        if (ptr != 0)
        {
            return MemoryHelper.ReadSeStringNullTerminated(ptr).TextValue;
        }
        return "";
    }

    public unsafe static string Text(Utf8String* ptr)
    {
        if (ptr != null)
        {
            return CString((nint)ptr->StringPtr.Value);
        }
        return "";
    }

    private unsafe static string AtkText(AtkUnitBase* addon, int index)
    {
        if (addon->AtkValues == null || index < 0 || index >= addon->AtkValuesCount)
        {
            return "";
        }
        AtkValue atkValue = addon->AtkValues[index];
        AtkValueType type = atkValue.Type;
        if ((type != AtkValueType.String && type != AtkValueType.ConstString && type != AtkValueType.ManagedString) || 1 == 0)
        {
            return "";
        }
        return CString((nint)atkValue.String.Value);
    }

    public unsafe static bool Fire(AtkUnitBase* addon, params int[] args)
    {
        if (addon == null || !addon->IsVisible || !addon->IsReady)
        {
            return false;
        }
        AtkValue* ptr = stackalloc AtkValue[args.Length];
        for (int i = 0; i < args.Length; i++)
        {
            ptr[i] = new AtkValue
            {
                Type = AtkValueType.Int,
                Int = args[i]
            };
        }
        addon->FireCallback((uint)args.Length, ptr, close: true);
        return true;
    }

    public unsafe static bool Click(AtkUnitBase* addon, AtkComponentButton* button)
    {
        if (button == null || !button->IsEnabled || button->OwnerNode == null || !button->OwnerNode->AtkResNode.IsVisible())
        {
            return false;
        }
        AtkEvent* ptr = button->OwnerNode->AtkResNode.AtkEventManager.Event;
        int num = 0;
        while (num < 16 && ptr != null)
        {
            AtkEventType eventType = ptr->State.EventType;
            bool flag = ((eventType == AtkEventType.MouseClick || eventType == AtkEventType.ButtonClick) ? true : false);
            if (flag && ptr->Listener == &addon->AtkEventListener)
            {
                addon->ReceiveEvent(ptr->State.EventType, (int)ptr->Param, ptr, null);
                return true;
            }
            num++;
            ptr = ptr->NextEvent;
        }
        return false;
    }

    private void ResetField()
    {
        prime = null;
        parchment.Reset();
        fieldWaitUntil = (inventoryWait = 0L);
        visitedSpots.Clear();
    }

    internal unsafe static int? ItemCount(uint id)
    {
        InventoryManager* ptr = InventoryManager.Instance();
        if (ptr == null || id == 0)
        {
            return null;
        }
        InventoryContainer* inventoryContainer = ptr->GetInventoryContainer(InventoryType.KeyItems);
        if (inventoryContainer == null || !inventoryContainer->IsLoaded)
        {
            return null;
        }
        return Math.Max(ptr->GetInventoryItemCount(id, isHq: false, checkEquipped: true, checkArmory: true, 0), ptr->GetItemCountInContainer(id, InventoryType.KeyItems, isHq: false, 0));
    }

    // Moving sideways can temporarily make a different parchment look closer.
    // Prefer the original only while it is still an eligible live candidate.
    internal bool DetouringTo(Vector3 position) =>
        nav.RoutingAroundObstacle && travelingTo is { NpcId: 0 } point &&
        point.Territory == Territory && point.Position == position;

    private IGameObject? FindObjective(FieldObjective objective, Vector3 from)
    {
        long now = Environment.TickCount64;
        return objects.Where((IGameObject obj) => obj.Address != 0 && (obj.IsTargetable || objective.StandOn) && obj.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventObj && obj.BaseId == objective.ObjectId && Navigation.Valid(obj.Position) && !visitedSpots.Any((Vector3 v) => Vector3.DistanceSquared(v, obj.Position) < (objective.StandOn ? 4f : 0.25f)) && (!objectiveCooldowns.TryGetValue(obj.GameObjectId, out var value) || now >= value)).MinBy(delegate(IGameObject obj)
        {
            if (prime?.Matches(obj.GameObjectId, obj.Position) == true) return -2f;
            return DetouringTo(obj.Position) ? -1f : Vector3.DistanceSquared(obj.Position, from);
        });
    }

    private unsafe Step ResolveObjective(IGameObject objective, FieldObjective action, Vector3 from)
    {
        if (action.BaitItem != 0)
        {
            PrimeLocation? primeLocation = prime;
            if (primeLocation == null || !primeLocation.Matches(objective.GameObjectId, objective.Position))
            {
                prime = new PrimeLocation(objective.GameObjectId, objective.Position);
            }
        }
        float num = (action.StandOn ? 1.25f : 3f);
        if (Vector3.Distance(from, objective.Position) > num || Mounted || Flying)
        {
            prime?.Moving();
            Step step = Approach(new RoutePoint(Territory, 0u, objective.Position), fly: false, num);
            if (step != Step.Done)
            {
                return step;
            }
            return Wait("Checking the objective's interaction range.");
        }
        nav.Stop();
        if (action.StandOn)
        {
            visitedSpots.Add(objective.Position);
            visitedMarkers.Add(objective.Position);
            lastEnemySeen = Environment.TickCount64;
            fieldWaitUntil = lastEnemySeen + 3500;
            return Wait("Standing in the marked destination for the next group.");
        }
        if (action.BaitItem != 0)
        {
            return UseBait(objective, action, from);
        }
        if (Busy || !CanAct(1200))
        {
            return Wait("Waiting for the field objective.");
        }
        TargetSystem* ptr = TargetSystem.Instance();
        if (ptr == null)
        {
            return Wait("Waiting for field interaction.");
        }
        target.Target = objective;
        assignedTarget = objective.GameObjectId;
        if (action.ObjectId == 2001098)
        {
            parchment.Begin(Environment.TickCount64, objective.Position, from n in objects.OfType<IBattleNpc>().Where(delegate(IBattleNpc n)
                {
                    bool flag = n.IsTargetable && !n.IsDead;
                    if (flag)
                    {
                        uint nameId = n.NameId;
                        bool flag2 = nameId - 1735 <= 2;
                        flag = flag2;
                    }
                    return flag;
                })
                select n.GameObjectId);
        }
        ptr->InteractWithObject((GameObject*)objective.Address, checkLineOfSight: false);
        fieldWaitUntil = Environment.TickCount64 + 3000;
        objectiveCooldowns[objective.GameObjectId] = Environment.TickCount64 + 7000;
        return Wait("Interacting with the marked field objective.");
    }

    private unsafe Step UseBait(IGameObject objective, FieldObjective action, Vector3 from)
    {
        PrimeLocation primeLocation = prime;
        if (primeLocation.Attempts >= 3)
        {
            return Block("Item use is on hold. Use the bait at the Prime Location manually or check the leve tracker.");
        }
        long tickCount = Environment.TickCount64;
        if (!primeLocation.Ready(tickCount, from, target.Target?.GameObjectId == primeLocation.Id))
        {
            if (target.Target?.GameObjectId != primeLocation.Id)
            {
                target.Target = objective;
                assignedTarget = primeLocation.Id;
            }
            return Wait("Stopping and targeting the prime location.");
        }
        ActionManager* ptr = ActionManager.Instance();
        if (ptr != null && !Busy && !InCombat)
        {
            int? num = ItemCount(action.BaitItem);
            if (num.HasValue)
            {
                int valueOrDefault = num.GetValueOrDefault();
                if (valueOrDefault > 0)
                {
                    if (!CanAct(900))
                    {
                        return Wait("Preparing leve bait.");
                    }
                    uint actionStatus = ptr->GetActionStatus(ActionType.EventItem, action.BaitItem, primeLocation.Id, checkRecastActive: true, checkCastingActive: true, null);
                    if (actionStatus != 0)
                    {
                        return Wait($"Waiting for the prime location · item status {actionStatus}.");
                    }
                    bool flag = ptr->UseAction(ActionType.EventItem, action.BaitItem, primeLocation.Id, 0u, ActionManager.UseActionMode.None, 0u, null);
                    primeLocation.Sent(tickCount, valueOrDefault);
                    return Wait(flag ? $"Using leve bait · {valueOrDefault} available." : $"Checking item use at the prime location · attempt {primeLocation.Attempts} of 3.");
                }
            }
        }
        return Wait("Checking leve bait before use.");
    }

    private Step CheckBait(long now, int bottles)
    {
        nav.Stop();
        PrimeLocation primeLocation = prime;
        switch (primeLocation.Observe(now, bottles, Casting))
        {
        case BaitResult.Consumed:
            visitedSpots.Add(primeLocation.Position);
            visitedMarkers.Add(primeLocation.Position);
            lastEnemySeen = now;
            fieldWaitUntil = now + 1500;
            prime = null;
            ClearOwnedTarget();
            return Wait($"leve bait used · {bottles} left. Watching for spawns.");
        case BaitResult.Retry:
            return Wait("Bottle count unchanged. Rechecking the prime location.");
        case BaitResult.Failed:
            return Block("Three attempts at a prime location used no leve bait. Check the target and item count.");
        default:
            return Wait($"Holding still for leve bait · attempt {primeLocation.Attempts} of 3.");
        }
    }

    public unsafe bool PlayerActive(RunSettings settings)
    {
        UIInputData* ptr = UIInputData.Instance();
        bool flag = ptr != null;
        if (flag)
        {
            bool flag2 = ptr->IsInputIdDown(InputId.MOVE_FORE) || ptr->IsInputIdDown(InputId.MOVE_BACK) || ptr->IsInputIdDown(InputId.MOVE_LEFT) || ptr->IsInputIdDown(InputId.MOVE_RIGHT) || ptr->IsInputIdDown(InputId.MOVE_STRIFE_L) || ptr->IsInputIdDown(InputId.MOVE_STRIFE_R) || ptr->IsInputIdDown(InputId.MOVE_AND_STEER) || ptr->IsInputIdDown(InputId.MOVE_DESCENT);
            if (!flag2)
            {
                int axisInput = ptr->GetAxisInput(3);
                bool flag3 = ((axisInput < -25 || axisInput > 25) ? true : false);
                flag2 = flag3;
            }
            bool flag4 = flag2;
            if (!flag4)
            {
                int axisInput = ptr->GetAxisInput(4);
                bool flag3 = ((axisInput < -25 || axisInput > 25) ? true : false);
                flag4 = flag3;
            }
            flag = flag4 || InputManager.IsAutoRunning();
        }
        bool moving = flag;
        ulong num = ((target.Target is IBattleNpc { IsDead: false, IsTargetable: not false } battleNpc) ? battleNpc.GameObjectId : 0);
        ActionManager* ptr2 = ActionManager.Instance();
        bool attackKey = ptr != null && ptr->IsInputIdDown(InputId.ATTACK);
        bool watchActions = !settings.UseRotation && !Mounted && prime?.Pending != true
            && (num != 0 || InCombat);
        return activity.Sample(Environment.TickCount64, moving, attackKey, num, assignedTarget, (ptr2 == null) ? ((ushort?)null) : new ushort?(ptr2->LastUsedActionSequence), watchActions);
    }

    public void YieldControl()
    {
        ClearRoute();
        combat.Release();
        ResetEngagement();
        PrimeLocation primeLocation = prime;
        if (primeLocation != null && primeLocation.Attempts == 0)
        {
            prime = null;
        }
        else
        {
            primeLocation = prime;
            if (primeLocation == null || !primeLocation.Pending)
            {
                prime?.Moving();
            }
        }
        if (target.Target?.GameObjectId != assignedTarget)
        {
            assignedTarget = 0uL;
        }
        // The player can take over the same target. Never switch off their
        // auto-attack when the workflow resumes or stops.
        autoAttack.Relinquish();
        lastEnemySeen = 0L;
    }
}
