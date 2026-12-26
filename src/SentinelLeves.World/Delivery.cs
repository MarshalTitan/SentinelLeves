using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Application.Network.WorkDefinitions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina;
using Lumina.Data;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace SentinelLeves;

internal static class Delivery
{
    private const int HandOverOption = 1021003;

    private static string again = "";

    private static string finish = "";

    private static string endQuestion = "";

    private static string hqQuestion = "";

    private static Dictionary<ushort, (uint Npc, uint Item, uint Event)> recipients = new Dictionary<ushort, (uint, uint, uint)>();

    private static ushort leve;

    private static ulong owner;

    private static long last;

    private static long next;

    private static long opened;

    private static long menuOpened;

    private static long submitted;

    private static int slot;

    private static int deliveries;

    private static readonly bool[] selectedHq = new bool[5];

    internal static bool Submitting(ushort id, long now, int timeout) =>
        id == leve && submitted != 0 && now - submitted <= timeout * 1000L;

    private static int talkCount;

    private static uint requestId;

    private static bool selectedTitle;

    private static bool usedHq;

    private static bool askedHq;

    private static bool ending;

    private static bool waitingForNext;

    public static void Initialize(GameData game, Language lang)
    {
        Reset();
        again = (finish = (endQuestion = (hqQuestion = "")));
        recipients = new Dictionary<ushort, (uint, uint, uint)>();
        ExcelSheet<ENpcBase> excelSheet = game.GetExcelSheet<ENpcBase>(lang);
        ExcelSheet<CraftLeve> excelSheet2 = game.GetExcelSheet<CraftLeve>(lang);
        foreach (Leve item in game.GetExcelSheet<Leve>(lang))
        {
            uint rowId = item.RowId;
            bool flag = ((rowId > 65535 || rowId == 0) ? true : false);
            bool flag2 = flag;
            if (!flag2)
            {
                uint rowId2 = item.LeveAssignmentType.RowId;
                bool flag3 = ((rowId2 < 4 || rowId2 > 12) ? true : false);
                flag2 = flag3;
            }
            if (!flag2 && !item.Name.IsEmpty)
            {
                Level? valueNullable = item.LevelLevemete.ValueNullable;
                if (valueNullable.HasValue && excelSheet.TryGetRow(valueNullable.GetValueOrDefault().Object.RowId, out var row) && excelSheet2.TryGetRow(item.DataId.RowId, out var row2) && row2.Leve.RowId == item.RowId && row2.Item[0].RowId != 0 && row.ENpcData.Any((RowRef d) => d.RowId == 917504))
                {
                    recipients[(ushort)item.RowId] = (row.RowId, row2.Item[0].RowId, item.DataId.RowId);
                }
            }
        }
        try
        {
            ExcelSheet<RawRow>? excelSheet3 = game.GetExcelSheet<RawRow>(lang, "leve/CraftLeveClient");
            again = excelSheet3.GetRow(1u).ReadStringColumn(1).ExtractText();
            finish = excelSheet3.GetRow(2u).ReadStringColumn(1).ExtractText();
            endQuestion = excelSheet3.GetRow(5u).ReadStringColumn(1).ExtractText();
            hqQuestion = game.GetExcelSheet<Addon>(lang).GetRow(102434u).Text.ExtractText();
        }
        catch
        {
        }
    }

    public static void Reset()
    {
        leve = 0;
        owner = 0uL;
        last = (next = (opened = (menuOpened = (submitted = 0L))));
        slot = deliveries = talkCount = 0;
        Array.Clear(selectedHq);
        requestId = 0u;
        selectedTitle = (usedHq = (askedHq = (ending = (waitingForNext = false))));
    }

    internal static bool Supported(Entry e)
    {
        if (e.Delivery)
        {
            int num = e.Required.Length;
            if (num > 0 && num <= 5 && recipients.TryGetValue(e.Id, out var data) && e.Destination?.Point.NpcId == data.Npc)
            {
                return e.Required.All((Ingredient item) => item.Id == data.Item && item.Count > 0);
            }
        }
        return false;
    }

    internal static int Total(Entry e)
    {
        return e.Required.Sum((Ingredient item) => item.Count);
    }

    internal static bool Matching(Entry e, ReadOnlySpan<(uint Item, int Quantity)> requirements)
    {
        if (!Supported(e) || requirements.Length != e.Required.Length)
        {
            return false;
        }
        for (int i = 0; i < requirements.Length; i++)
        {
            (uint, int) tuple = requirements[i];
            uint id = e.Required[i].Id;
            int count = e.Required[i].Count;
            if (tuple.Item1 != id || tuple.Item2 != count)
            {
                return false;
            }
        }
        return true;
    }

    internal static bool Continue(int count, int repeats, int stock, int required, bool all)
    {
        if (all && count > 0 && count <= repeats && required > 0)
        {
            return stock >= required;
        }
        return false;
    }

    private unsafe static int Stock(uint id)
    {
        InventoryManager* ptr = InventoryManager.Instance();
        if (ptr == null)
        {
            return -1;
        }
        return ptr->GetInventoryItemCount(id, isHq: false, checkEquipped: false, checkArmory: false, 0) + ptr->GetInventoryItemCount(id, isHq: true, checkEquipped: false, checkArmory: false, 0);
    }

    private unsafe static bool Ambiguous(Entry e)
    {
        if (selectedTitle)
        {
            return false;
        }
        QuestManager* ptr = QuestManager.Instance();
        if (ptr == null)
        {
            return true;
        }
        (uint, uint, uint) tuple = recipients[e.Id];
        Span<LeveWork> leveQuests = ptr->LeveQuests;
        for (int i = 0; i < leveQuests.Length; i++)
        {
            LeveWork leveWork = leveQuests[i];
            if (leveWork.LeveId != e.Id && recipients.TryGetValue(leveWork.LeveId, out (uint, uint, uint) value) && value.Item1 == tuple.Item1 && value.Item2 == tuple.Item2)
            {
                return true;
            }
        }
        return false;
    }

    private unsafe static bool Recipient(Entry e, IObjectTable objects, bool titleMenu)
    {
        EventFramework* ptr = EventFramework.Instance();
        (uint Npc, uint Item, uint Event) recipient;
        if (ptr != null)
        {
            IPlayerCharacter localPlayer = objects.LocalPlayer;
            if (localPlayer != null)
            {
                recipient = recipients[e.Id];
                EventState eventState = ptr->EventState1;
                EventState eventState2 = ptr->EventState2;
                foreach (IGameObject @object in objects)
                {
                    if (@object.ObjectKind == ObjectKind.EventNpc && @object.BaseId == recipient.Npc && !(Vector3.DistanceSquared(localPlayer.Position, @object.Position) > 25f) && @object.GameObjectId != 0L)
                    {
                        ulong gameObjectId = @object.GameObjectId;
                        if ((eventState.ObjectId.Id == gameObjectId && LeveEvent(eventState.EventId)) || (eventState2.ObjectId.Id == gameObjectId && LeveEvent(eventState2.EventId)) || (ptr->SceneGameObjectId.Id == gameObjectId && (LeveEvent(eventState.EventId) || LeveEvent(eventState2.EventId))))
                        {
                            return true;
                        }
                        if (titleMenu && (eventState.ObjectId.Id == gameObjectId || eventState2.ObjectId.Id == gameObjectId || ptr->SceneGameObjectId.Id == gameObjectId))
                        {
                            return true;
                        }
                    }
                }
                return false;
            }
        }
        return false;
        bool LeveEvent(EventId evt)
        {
            if (evt.ContentId == EventHandlerContent.CraftLeveClient)
            {
                if (evt.EntryId != 0)
                {
                    return evt.Id == recipient.Event;
                }
                return true;
            }
            return false;
        }
    }

    internal static bool VerifyResume(Entry e, GameClient client, IObjectTable objects) =>
        Supported(e) && client.Territory == e.Destination.Point.Territory && !Ambiguous(e)
        && Recipient(e, objects, titleMenu: false) && client.RestoreRecipient(e.Destination.Point);

    private unsafe static bool ValidRequest(Entry e, AddonRequest* window, AgentNpcTrade* agent, UIState* ui)
    {
        if (agent == null || ui == null || window == null || window->Id == 0 || window->EntryCount != e.Required.Length || (agent->AddonId != 0 && agent->AddonId != window->Id) || !agent->IsAgentActive())
        {
            return false;
        }
        ref NpcTrade.ItemRequests reference = ref ui->NpcTrade.Requests;
        bool flag = reference.Count != window->EntryCount;
        if (!flag)
        {
            byte count = reference.Count;
            bool flag2 = ((count < 1 || count > 5) ? true : false);
            flag = flag2;
        }
        if (flag)
        {
            return false;
        }
        Span<(uint, int)> span = stackalloc(uint, int)[(int)reference.Count];
        for (int i = 0; i < reference.Count; i++)
        {
            ref NpcTrade.Item reference2 = ref reference.Items[i];
            if (reference2.WantCollectible || reference2.MinCollectibility > 0 || reference2.WantMateriaFilledSlots > 0)
            {
                return false;
            }
            span[i] = (reference2.ItemId, reference2.RequiredQuantity);
        }
        if (Matching(e, span))
        {
            return !Ambiguous(e);
        }
        return false;
    }

    internal static int Choose(ReadOnlySpan<(bool Hq, int Available)> options, int quantity, bool wantHq, bool preferHq)
    {
        int num = -1;
        for (int i = 0; i < options.Length; i++)
        {
            var (flag, num2) = options[i];
            if (quantity > 0 && num2 >= quantity && (!wantHq || flag))
            {
                if (flag == preferHq)
                {
                    return i;
                }
                if (num < 0)
                {
                    num = i;
                }
            }
        }
        return num;
    }

    private unsafe static bool Pick(Entry e, AgentNpcTrade* agent, AddonContextIconMenu* menu, UIState* ui, Plan plan)
    {
        int selectedTurnInSlotItemOptions = agent->SelectedTurnInSlotItemOptions;
        bool flag = agent->SelectedTurnInSlot != slot || menuOpened == 0;
        if (!flag)
        {
            bool flag2 = ((selectedTurnInSlotItemOptions < 1 || selectedTurnInSlotItemOptions > 140) ? true : false);
            flag = flag2;
        }
        if (flag || menu->EntryCount != selectedTurnInSlotItemOptions || slot >= e.Required.Length || menu->Id == 0 || (menu->ParentId != 0 && menu->ParentId != requestId))
        {
            return false;
        }
        Ingredient ingredient = e.Required[slot];
        Span<(bool, int)> span = stackalloc(bool, int)[selectedTurnInSlotItemOptions];
        // Rejected menu entries must never look like stock to Choose().
        span.Clear();
        for (int i = 0; i < selectedTurnInSlotItemOptions; i++)
        {
            InventoryItem* value = agent->SelectedTurnInSlotItemOptionValues[i].Value;
            if (value != null && !value->IsSymbolic && value->ItemId == ingredient.Id && value->Container <= InventoryType.Inventory4 && (value->Flags & ~InventoryItem.ItemFlags.HighQuality) == 0 && value->SpiritbondOrCollectability <= 0 && value->GlamourId == 0 && value->Materia[0] == 0)
            {
                bool hq = (value->Flags & InventoryItem.ItemFlags.HighQuality) != 0;
                if (RouteGuards.UsableQuality(hq, ingredient.Hq, plan.RequireHq, plan.PreserveHq,
                    ui->NpcTrade.Requests.Items[slot].WantHQ)) span[i] = (hq, value->Quantity);
            }
        }
        int num = Choose(span, ingredient.Count, ui->NpcTrade.Requests.Items[slot].WantHQ, plan.PreferHq);
        if (num < 0)
        {
            return false;
        }
        AtkValue* ptr = stackalloc AtkValue[5];
        new Span<AtkValue>(ptr, 5).Clear();
        ptr->SetInt(0);
        ptr[1].SetInt(num);
        ptr[2].SetInt(1021003);
        ptr[3].SetInt(0);
        ptr[4].SetInt(0);
        selectedHq[slot] = span[num].Item1;
        usedHq |= span[num].Item1;
        menuOpened = 0L;
        slot++;
        menu->FireCallback(5u, ptr);
        return true;
    }

    private unsafe static bool Fill(Entry e, AddonRequest* window, AddonContextIconMenu* context, State state, Func<bool> save, long now, out string status)
    {
        status = "Review the active item request. The leve, items or destination could not be verified.";
        AgentNpcTrade* ptr = AgentNpcTrade.Instance();
        UIState* ui = UIState.Instance();
        if (!ValidRequest(e, window, ptr, ui))
        {
            return false;
        }
        if (submitted != 0L && !waitingForNext)
        {
            status = "Waiting for the previous delivery to clear.";
            return now - submitted < 5000;
        }
        if (opened == 0L || waitingForNext)
        {
            if (context != null || state.PendingHandIn != null || state.HandInsRemaining(e) == 0 || deliveries > e.Repeats || window->HandOverButton == null || window->HandOverButton->IsEnabled)
            {
                return false;
            }
            requestId = window->Id;
            opened = now;
            submitted = (menuOpened = 0L);
            usedHq = (askedHq = (waitingForNext = false));
            slot = 0;
            Array.Clear(selectedHq);
            next = now + 650;
            status = "Checking the recipient's item request.";
            return true;
        }
        if (window->Id != requestId || now - opened > Math.Max(state.Selected.ResponseSeconds * 1000L, (e.Required.Length*2 + 4L)*state.Selected.InteractionDelay))
        {
            return false;
        }
        if (context != null)
        {
            status = "Review the inventory choice. No suitable regular bag item was verified.";
            if (now - menuOpened > state.Selected.ResponseSeconds * 1000L || !Pick(e, ptr, context, ui, state.Selected))
            {
                return false;
            }
            next = now + 500;
            status = $"Selecting item {slot} of {window->EntryCount}.";
            return true;
        }
        if (slot < window->EntryCount)
        {
            if (window->HandOverButton == null || window->HandOverButton->IsEnabled)
            {
                return false;
            }
            if (menuOpened != 0L)
            {
                status = "Waiting for an exact inventory option.";
                return now - menuOpened < state.Selected.ResponseSeconds * 1000L;
            }
            menuOpened = now;
            next = now + 350;
            ptr->SelectTurnInSlot((ushort)slot);
            status = $"Checking available quality for item {slot + 1}.";
            return true;
        }
        status = "Waiting for the game to enable Hand Over.";
        if (window->HandOverButton == null || !window->HandOverButton->IsEnabled)
        {
            return now - opened < 15000;
        }
        if (state.PendingHandIn != null || state.HandInsRemaining(e) == 0 ||
            state.Current != e.Id || !state.Seen || window->Id != requestId || !ValidRequest(e, window, ptr, ui))
            return false;
        var bags = InventoryManager.Instance();
        if (bags == null) return false;
        // Supported() proves the current sheet uses one item across 1..5 slots.
        uint id = e.Required[0].Id;
        int hq = 0;
        for (int i = 0; i < e.Required.Length; i++)
            if (selectedHq[i]) hq += e.Required[i].Count;
        int nq = Total(e) - hq;
        int availableNq = bags->GetInventoryItemCount(id, false, false, false, 0);
        int availableHq = bags->GetInventoryItemCount(id, true, false, false, 0);
        if (availableNq < nq || availableHq < hq) return false;
        state.PendingHandIn = [new(id, availableNq, availableHq, nq, hq)];
        state.PendingLeve = e.Id;
        if (!save())
        {
            state.PendingHandIn = null;
            state.PendingLeve = 0;
            status = "Delivery checkpoint failed. No items were handed over.";
            return false;
        }
        if (!GameClient.Click(&window->AtkUnitBase, window->HandOverButton))
        {
            state.PendingHandIn = null;
            state.PendingLeve = 0;
            save();
            return false;
        }
        submitted = now;
        deliveries++;
        next = now + 500;
        status = "Handing over the verified order. Waiting for confirmation.";
        return true;
    }

    private unsafe static bool Confirm(Entry e, AddonSelectYesno* prompt, long now, out string status)
    {
        status = "Review the confirmation. Only the current order can be confirmed.";
        if (submitted == 0L || now - submitted > 12000 || Ambiguous(e))
        {
            return false;
        }
        string left = GameClient.Prompt(prompt);
        if (ending && endQuestion.Length > 0 && GameClient.Same(left, endQuestion))
        {
            if (!GameClient.Answer(prompt, yes: true))
            {
                return false;
            }
            ending = false;
            status = "Completing the current delivery.";
        }
        else
        {
            if (ending || !usedHq || askedHq || hqQuestion.Length <= 0 || !GameClient.Same(left, hqQuestion))
            {
                return false;
            }
            if (!GameClient.Answer(prompt, yes: true))
            {
                return false;
            }
            askedHq = true;
            status = "Confirmed the high-quality items selected for this leve.";
        }
        next = now + 800;
        return true;
    }

    private unsafe static bool Menu(Entry e, AtkUnitBase* window, PopupMenu* options, State state, bool craftScene, long now, out string status)
    {
        status = "Review the recipient menu. No unique matching option.";
        bool flag = options == null;
        if (!flag)
        {
            int entryCount = options->EntryCount;
            bool flag2 = ((entryCount < 1 || entryCount > 32) ? true : false);
            flag = flag2;
        }
        if (flag || options->EntryNames == null)
        {
            return false;
        }
        if (submitted == 0L && state.PendingHandIn == null && !selectedTitle && GameClient.FindMenu(options, e.Title) >= 0)
        {
            int num = GameClient.FindMenu(options, e.Title);
            if (num < 0 || !GameClient.Fire(window, num))
            {
                return false;
            }
            selectedTitle = true;
            next = now + 850;
            status = "Selected the accepted order by title.";
            return true;
        }
        // Restore a verified additional-delivery menu after interruption, never
        // an inventory selection. A fresh request rechecks every individual slot.
        if (submitted == 0L && craftScene && state.CurrentDeliveries > 0 && deliveries == state.CurrentDeliveries &&
            state.PendingHandIn == null && !Ambiguous(e)) submitted = now;
        if (!craftScene || submitted == 0L || waitingForNext || ending || now - submitted > 30000 || e.Repeats < 1 || again.Length == 0 || finish.Length == 0 || Ambiguous(e))
        {
            return false;
        }
        int num2 = GameClient.FindMenu(options, again);
        int num3 = GameClient.FindMenu(options, finish);
        if (num2 < 0 || num3 < 0 || num2 == num3)
        {
            return false;
        }
        if (state.PendingHandIn != null || deliveries != state.CurrentDeliveries)
        {
            status = "Waiting for inventory to confirm the delivery.";
            return now - submitted < state.Selected.ResponseSeconds * 1000L;
        }
        var bags = InventoryManager.Instance();
        if (bags == null) return false;
        uint id = e.Required[0].Id;
        var plan = state.Selected;
        int eligible = (plan.RequireHq && e.Required[0].Hq ? 0 : bags->GetInventoryItemCount(id, false, false, false, 0))
            + (plan.PreserveHq ? 0 : bags->GetInventoryItemCount(id, true, false, false, 0));
        if (plan.AllDeliveries && deliveries <= e.Repeats && eligible < Total(e))
        {
            status = "Another delivery is possible but eligible stock is short. Review this order before ending it.";
            return false;
        }
        bool flag3 = Continue(deliveries, e.Repeats, eligible, Total(e), plan.AllDeliveries);
        if (!GameClient.Fire(window, flag3 ? num2 : num3))
        {
            return false;
        }
        waitingForNext = flag3;
        ending = !flag3;
        submitted = now;
        next = now + 800;
        status = (flag3 ? "Submitting another order." : "Ending the current order.");
        return true;
    }

    public unsafe static bool Tick(Entry entry, GameClient client, IObjectTable objects, State state, Func<bool> save, out string status)
    {
        status = "Waiting for a matching accepted leve and recipient.";
        if (Supported(entry) && client.Available && !client.Dead && !client.InCombat)
        {
            IPlayerCharacter localPlayer = objects.LocalPlayer;
            if (localPlayer != null && client.Territory == entry.Destination.Point.Territory && client.ReadJournal(entry.Id) != Journal.Missing)
            {
                long tickCount = Environment.TickCount64;
                if (leve != entry.Id || owner != localPlayer.GameObjectId || tickCount - last > state.Selected.ResponseSeconds * 1000L)
                {
                    Reset();
                    owner = localPlayer.GameObjectId;
                    leve = entry.Id;
                    deliveries = state.CurrentDeliveries;
                }
                last = tickCount;
                if (client.Ready("JournalResult") != null || client.Ready("Trade") != null || client.Ready("GuildLeve") != null || client.Ready("JournalDetail") != null)
                {
                    return false;
                }
                if (tickCount < next)
                {
                    status = "Waiting for the recipient's response.";
                    return true;
                }
                AddonSelectYesno* ptr = (AddonSelectYesno*)client.Ready("SelectYesno");
                AddonRequest* ptr2 = (AddonRequest*)client.Ready("Request");
                AddonContextIconMenu* ptr3 = (AddonContextIconMenu*)client.Ready("ContextIconMenu");
                AddonSelectString* ptr4 = (AddonSelectString*)client.Ready("SelectString");
                AddonSelectIconString* ptr5 = (AddonSelectIconString*)client.Ready("SelectIconString");
                AtkUnitBase* ptr6 = client.Ready("Talk");
                if (ptr == null && ptr2 == null && ptr3 == null && ptr4 == null && ptr5 == null && ptr6 == null)
                {
                    if (submitted != 0L || opened != 0L || client.DialogueOpen)
                    {
                        status = "Waiting for the hand-in result or the next order.";
                        return tickCount - Math.Max(opened, submitted) < 15000;
                    }
                    if (state.PendingHandIn != null || state.HandInsRemaining(entry) == 0)
                    {
                        status = "Awaiting the verified reward. No new items will be submitted.";
                        return false;
                    }
                    if (Stock(entry.Required[0].Id) < Total(entry))
                    {
                        status = "Move the requested quantities to your main bags.";
                        return false;
                    }
                    next = tickCount + 500;
                    Step num = client.Interact(entry.Destination.Point);
                    status = client.Detail;
                    return num != Step.Blocked;
                }
                bool flag = Recipient(entry, objects, titleMenu: false);
                if (!flag && ((ptr4 == null && ptr5 == null) || !Recipient(entry, objects, titleMenu: true)))
                {
                    status = "The active dialogue does not match the verified recipient.";
                    return false;
                }
                if (ptr != null)
                {
                    if (flag && (ending || state.PendingHandIn != null))
                    {
                        return Confirm(entry, ptr, tickCount, out status);
                    }
                    return false;
                }
                if (ptr2 != null)
                {
                    if (flag)
                    {
                        return Fill(entry, ptr2, ptr3, state, save, tickCount, out status);
                    }
                    return false;
                }
                if (ptr3 != null)
                {
                    return false;
                }
                if (ptr4 != null)
                {
                    return Menu(entry, &ptr4->AtkUnitBase, &ptr4->PopupMenu.PopupMenu, state, flag, tickCount, out status);
                }
                if (ptr5 != null)
                {
                    return Menu(entry, &ptr5->AtkUnitBase, &ptr5->PopupMenu.PopupMenu, state, flag, tickCount, out status);
                }
                if (!flag || ptr6 == null || ++talkCount > 60)
                {
                    return false;
                }
                AtkEvent atkEvent = default(AtkEvent);
                AtkEventData atkEventData = default(AtkEventData);
                atkEvent.Listener = &ptr6->AtkEventListener;
                atkEvent.Node = ptr6->RootNode;
                atkEvent.State.EventType = AtkEventType.MouseClick;
                ptr6->ReceiveEvent(AtkEventType.MouseClick, 0, &atkEvent, &atkEventData);
                next = tickCount + 400;
                status = "Speaking to the delivery recipient.";
                return true;
            }
        }
        Reset();
        return false;
    }
}
