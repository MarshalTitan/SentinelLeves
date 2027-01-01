using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.ClientState.Statuses;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace SentinelLeves;

internal static class Fieldcraft
{
    private static Dictionary<(uint Zone, uint Node), Vector3> locations = new Dictionary<(uint, uint), Vector3>();

    private static readonly Dictionary<uint, uint[]> allowed = new Dictionary<uint, uint[]>();

    private static readonly Dictionary<uint, long> skipped = new Dictionary<uint, long>();

    private static ushort active;

    private static long next;

    private static long opened;

    private static long clicked;

    private static uint integrity;

    private static uint point;

    private static ulong target;

    internal static void LoadPoints(IEnumerable<Level> levels)
    {
        Dictionary<(uint, uint), Vector3> dictionary = new Dictionary<(uint, uint), Vector3>();
        foreach (Level level in levels)
        {
            if (level.Type == 14 && level.Object.RowId != 0 && level.Territory.RowId != 0)
            {
                dictionary.TryAdd((level.Territory.RowId, level.Object.RowId), new Vector3(level.X, level.Y, level.Z));
            }
        }
        locations = dictionary;
    }

    internal static void Reset()
    {
        active = 0;
        target = (point = (integrity = 0u));
        next = (opened = (clicked = 0L));
        skipped.Clear();
        allowed.Clear();
    }

    internal static Dictionary<uint, uint[]> Resolve(GameData game, ushort id)
    {
        Dictionary<uint, uint[]> dictionary = new Dictionary<uint, uint[]>();
        Leve? leve = game.GetExcelSheet<Leve>()?.GetRowOrDefault(id);
        Leve valueOrDefault = default(Leve);
        int num;
        if (leve.HasValue)
        {
            valueOrDefault = leve.GetValueOrDefault();
            num = 1;
        }
        else
        {
            num = 0;
        }
        bool flag = num == 0;
        if (!flag)
        {
            uint rowId = valueOrDefault.LeveAssignmentType.RowId;
            bool flag2 = rowId - 2 <= 1;
            flag = !flag2;
        }
        GatheringLeve valueOrDefault2 = default(GatheringLeve);
        int num3;
        if (!flag)
        {
            GatheringLeve? gatheringLeve = game.GetExcelSheet<GatheringLeve>()?.GetRowOrDefault(valueOrDefault.DataId.RowId);
            int num2;
            if (gatheringLeve.HasValue)
            {
                valueOrDefault2 = gatheringLeve.GetValueOrDefault();
                num2 = 1;
            }
            else
            {
                num2 = 0;
            }
            num3 = ((num2 == 0) ? 1 : 0);
        }
        else
        {
            num3 = 1;
        }
        bool flag3 = (byte)num3 != 0;
        if (!flag3)
        {
            uint rowId = valueOrDefault2.Rule.RowId;
            bool flag2 = ((rowId < 1 || rowId > 4) ? true : false);
            flag3 = flag2;
        }
        if (!flag3)
        {
            ExcelSheet<GatheringItem> excelSheet = game.GetExcelSheet<GatheringItem>();
            if (excelSheet != null)
            {
                HashSet<uint> hashSet = (from x in valueOrDefault2.RequiredItem
                    select x.RowId into x
                    where x != 0
                    select x).ToHashSet();
                uint rowId = valueOrDefault2.Rule.RowId;
                flag3 = rowId - 2 <= 1;
                if (flag3 && hashSet.Count == 0)
                {
                    return dictionary;
                }
                {
                    foreach (RowRef<GatheringLeveRoute> item in valueOrDefault2.Route)
                    {
                        if (item.RowId == 0)
                        {
                            continue;
                        }
                        GatheringLeveRoute? valueNullable = item.ValueNullable;
                        if (!valueNullable.HasValue)
                        {
                            continue;
                        }
                        foreach (RowRef<GatheringPoint> item2 in valueNullable.GetValueOrDefault().GatheringPoint)
                        {
                            if (item2.RowId == 0 || dictionary.ContainsKey(item2.RowId))
                            {
                                continue;
                            }
                            GatheringPointBase? gatheringPointBase = item2.ValueNullable?.GatheringPointBase.ValueNullable;
                            if (!gatheringPointBase.HasValue)
                            {
                                continue;
                            }
                            GatheringPointBase valueOrDefault3 = gatheringPointBase.GetValueOrDefault();
                            List<uint> list = new List<uint>();
                            foreach (RowRef item3 in valueOrDefault3.Item)
                            {
                                if (item3.RowId != 0 && excelSheet.TryGetRow(item3.RowId, out var row))
                                {
                                    rowId = row.Item.RowId;
                                    if (rowId >= 2000000 && rowId < 3000000 && (hashSet.Count == 0 || hashSet.Contains(row.Item.RowId)))
                                    {
                                        list.Add(row.Item.RowId);
                                    }
                                }
                            }
                            if (list.Count != 0)
                            {
                                dictionary[item2.RowId] = list.Distinct().ToArray();
                            }
                        }
                    }
                    return dictionary;
                }
            }
        }
        return dictionary;
    }

    private static uint? Read(AtkValue value)
    {
        switch (value.Type)
        {
        case AtkValueType.Int:
            if (value.Int >= 0)
            {
                return (uint)value.Int;
            }
            break;
        case AtkValueType.UInt:
            return value.UInt;
        }
        return null;
    }

    internal static int Slot(uint[] expected, ReadOnlySpan<uint> ids, ReadOnlySpan<AtkValue> values)
    {
        if (ids.Length != 8 || values.Length < 111)
        {
            return -1;
        }
        foreach (uint num in expected)
        {
            int num2 = ids.IndexOf(num);
            if (num < 2000000 || num2 < 0 || ids.LastIndexOf(num) != num2)
            {
                continue;
            }
            ReadOnlySpan<AtkValue> readOnlySpan = values.Slice(5 + 11 * num2, 11);
            // The slot must still describe the requested event item and be enabled.
            if (Read(readOnlySpan[1]) == num && Read(readOnlySpan[5]) is uint flags
                && (flags & 1) == 0 && Read(readOnlySpan[10]) is <= 1)
                return num2;
        }
        return -1;
    }

    public unsafe static bool Tick(Entry entry, GameData game, IObjectTable objects, GameClient client, bool fly, out string status)
    {
        status = "Waiting for an active gathering objective.";
        uint category = entry.Category;
        if (category - 2 <= 1 && client.ReadJournal(entry.Id) == Journal.Active)
        {
            IPlayerCharacter player = objects.LocalPlayer;
            if (player != null && !player.IsDead && client.Available && !client.InCombat && entry.ObjectivePoint?.Territory == client.Territory && player.ClassJob.RowId == (uint)((entry.Category == 2) ? 16 : 17))
            {
                long now = Environment.TickCount64;
                if (active != entry.Id)
                {
                    Reset();
                    foreach (KeyValuePair<uint, uint[]> item in Resolve(game, entry.Id))
                    {
                        allowed.Add(item.Key, item.Value);
                    }
                    active = entry.Id;
                }
                if (allowed.Count == 0)
                {
                    status = "No validated gathering slots for this objective. Gather manually.";
                    return false;
                }
                status = "Gathering leve items. Waiting for the node to update.";
                if (now < next)
                {
                    return true;
                }
                // Survey/evaluation use points, not bag quantities. For collection
                // objectives stop spending attempts once the event-item goal is met.
                bool Needed(uint id) => entry.ObjectiveRule is 1 or 4 ||
                    (entry.EventTargets?.TryGetValue(id, out int goal) == true &&
                     RouteGuards.NeedEventItem(id, goal, GameClient.ItemCount(id)));
                if (entry.ObjectiveRule is 2 or 3 && (entry.EventTargets == null || !entry.EventTargets.Keys.Any(Needed)))
                {
                    status = "Checking event-item counts. Waiting for the journal to confirm the gathering objective.";
                    next = now + 1000;
                    return true;
                }
                RaptureAtkUnitManager* ptr = RaptureAtkUnitManager.Instance();
                Conditions* ptr2 = Conditions.Instance();
                if (ptr == null || ptr2 == null || ptr2->ExecutingGatheringAction || player.IsCasting)
                {
                    return true;
                }
                AddonGathering* addonByName = (AddonGathering*)ptr->GetAddonByName("Gathering");
                TargetSystem* ptr3 = TargetSystem.Instance();
                if (addonByName != null && addonByName->IsVisible)
                {
                    EventFramework* ptr4 = EventFramework.Instance();
                    if (target != 0L && allowed.TryGetValue(point, out uint[] value))
                    {
                        IGameObject gameObject = objects.SearchById(target);
                        if (gameObject != null && gameObject.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.GatheringPoint && gameObject.Address != 0 && gameObject.BaseId == point && !(Vector3.Distance(player.Position, gameObject.Position) > 5f) && ((ptr4 != null && (ptr4->EventState1.ObjectId.Id == target || ptr4->EventState2.ObjectId.Id == target)) || (ptr3 != null && ptr3->Target == (GameObject*)gameObject.Address)))
                        {
                            if (!addonByName->IsReady || addonByName->AtkValues == null || addonByName->AtkValuesCount < 111 || addonByName->GatherStatus == 2)
                            {
                                return true;
                            }
                            Span<AtkValue> atkValuesSpan = addonByName->AtkValuesSpan;
                            if (atkValuesSpan[107].Type == AtkValueType.Bool && atkValuesSpan[107].Bool)
                            {
                                return true;
                            }
                            uint? num = Read(atkValuesSpan[109]);
                            uint valueOrDefault = default(uint);
                            int num2;
                            if (num.HasValue)
                            {
                                valueOrDefault = num.GetValueOrDefault();
                                num2 = 1;
                            }
                            else
                            {
                                num2 = 0;
                            }
                            bool flag = num2 == 0;
                            if (!flag)
                            {
                                bool flag2 = ((valueOrDefault > 20 || valueOrDefault == 0) ? true : false);
                                flag = flag2;
                            }
                            if (flag)
                            {
                                return true;
                            }
                            int num3 = Slot(value.Where(Needed).ToArray(), addonByName->ItemIds, atkValuesSpan);
                            if (num3 < 0)
                            {
                                status = "Could not verify a leve item in this window. Select it manually.";
                                return false;
                            }
                            if (valueOrDefault == integrity)
                            {
                                if (now - clicked < 8000)
                                {
                                    return true;
                                }
                                status = "Gathering attempt not confirmed. Check your tool or gather manually.";
                                return false;
                            }
                            integrity = valueOrDefault;
                            clicked = now;
                            next = now + 1450;
                            AtkValue* ptr5 = stackalloc AtkValue[2];
                            *ptr5 = new AtkValue
                            {
                                Type = AtkValueType.Int,
                                Int = num3
                            };
                            ptr5[1] = new AtkValue
                            {
                                Type = AtkValueType.Int,
                                Int = 0
                            };
                            addonByName->FireCallback(2u, ptr5, close: true);
                            status = $"Gathering verified leve item · {valueOrDefault} attempts at this point.";
                            return true;
                        }
                    }
                    status = "Finish the unrelated gathering interaction manually.";
                    return false;
                }
                if (ptr2->Gathering || client.DialogueOpen || ptr3 == null)
                {
                    return true;
                }
                if (!ptr2->Mounted && !player.StatusList.Any((IStatus s) => s.StatusId == (uint)((entry.Category == 2) ? 225 : 217)))
                {
                    ActionManager* ptr6 = ActionManager.Instance();
                    uint actionId = ((entry.Category == 2) ? 227u : 210u);
                    if (ptr6 != null && ptr6->AnimationLock <= 0f && ptr6->GetActionStatus(ActionType.Action, actionId, 3758096384uL, checkRecastActive: true, checkCastingActive: true, null) == 0)
                    {
                        ptr6->UseAction(ActionType.Action, actionId, 3758096384uL, 0u, ActionManager.UseActionMode.None, 0u, null);
                        next = now + 1600;
                    }
                    status = ((entry.Category == 2) ? "Activating Prospect." : "Activating Triangulate.");
                    return true;
                }
                if (target != 0L)
                {
                    if (integrity == 0 && now - opened < 4500)
                    {
                        return true;
                    }
                    skipped[point] = now + ((integrity == 0) ? 6000 : 15000);
                    target = (point = (integrity = 0u));
                }
                IGameObject gameObject2 = objects.Where((IGameObject x) => x.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.GatheringPoint && x.IsTargetable && x.Address != 0 && allowed.TryGetValue(x.BaseId, out var ids) && ids.Any(Needed) && skipped.GetValueOrDefault(x.BaseId) <= now).MinBy(x => client.DetouringTo(x.Position) ? -1f : Vector3.DistanceSquared(x.Position, player.Position));
                if (gameObject2 == null)
                {
                    uint num4 = (from id in allowed.Keys
                        where skipped.GetValueOrDefault(id) <= now && allowed[id].Any(Needed) && locations.ContainsKey((client.Territory, id))
                        orderby client.DetouringTo(locations[(client.Territory, id)]) descending,
                                Vector3.DistanceSquared(player.Position, locations[(client.Territory, id)])
                        select id).FirstOrDefault();
                    if (num4 == 0)
                    {
                        status = "Waiting for the next marked gathering node.";
                        next = now + 1200;
                        return true;
                    }
                    Vector3 vector = locations[(client.Territory, num4)];
                    if (!client.DetouringTo(vector) && Vector3.DistanceSquared(player.Position, vector) < 144f)
                    {
                        skipped[num4] = now + 12000;
                        return true;
                    }
                    if (client.Approach(new RoutePoint(client.Territory, 0u, vector), fly, 4f) != Step.Waiting)
                    {
                        skipped[num4] = now + 12000;
                    }
                    status = client.nav.RoutingAroundObstacle ? client.Detail : "Searching the leve's gathering route.";
                    return true;
                }
                switch (client.Approach(new RoutePoint(client.Territory, 0u, gameObject2.Position), fly, 2.4f))
                {
                case Step.Blocked:
                    skipped[gameObject2.BaseId] = now + 10000;
                    status = client.Detail;
                    return false;
                case Step.Done:
                    if (!(Vector3.DistanceSquared(player.Position, gameObject2.Position) > 9f))
                    {
                        target = gameObject2.GameObjectId;
                        point = gameObject2.BaseId;
                        opened = now;
                        next = now + 650;
                        ptr3->OpenObjectInteraction((GameObject*)gameObject2.Address);
                        return true;
                    }
                    goto default;
                default:
                    status = client.nav.RoutingAroundObstacle ? client.Detail : "Approaching a marked gathering point.";
                    return true;
                }
            }
        }
        return false;
    }
}
