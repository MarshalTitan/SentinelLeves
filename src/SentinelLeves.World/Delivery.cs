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

    private static int stockBefore;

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
        slot = (deliveries = (stockBefore = (talkCount = 0)));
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

    private unsafe static bool Pick(Entry e, AgentNpcTrade* agent, AddonContextIconMenu* menu, UIState* ui, bool preferHq)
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
        for (int i = 0; i < selectedTurnInSlotItemOptions; i++)
        {
            InventoryItem* value = agent->SelectedTurnInSlotItemOptionValues[i].Value;
            if (value != null && !value->IsSymbolic && value->ItemId == ingredient.Id && value->Container <= InventoryType.Inventory4 && (value->Flags & ~InventoryItem.ItemFlags.HighQuality) == 0 && value->SpiritbondOrCollectability <= 0 && value->GlamourId == 0 && value->Materia[0] == 0)
            {
                span[i] = ((value->Flags & InventoryItem.ItemFlags.HighQuality) != 0, value->Quantity);
            }
        }
        int num = Choose(span, ingredient.Count, ui->NpcTrade.Requests.Items[slot].WantHQ, preferHq);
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
        usedHq |= span[num].Item1;
        menuOpened = 0L;
        slot++;
        menu->FireCallback(5u, ptr);
        return true;
    }

    private unsafe static bool Fill(Entry e, AddonRequest* window, AddonContextIconMenu* context, bool preferHq, long now, out string status)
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
            if (context != null || deliveries > e.Repeats || window->HandOverButton == null || window->HandOverButton->IsEnabled)
            {
                return false;
            }
            requestId = window->Id;
            opened = now;
            submitted = (menuOpened = 0L);
            usedHq = (askedHq = (waitingForNext = false));
            slot = 0;
            next = now + 650;
            status = "Checking the recipient's item request.";
            return true;
        }
        if (window->Id != requestId || now - opened > 20000)
        {
            return false;
        }
        if (context != null)
        {
            status = "Review the inventory choice. No suitable regular bag item was verified.";
            if (now - menuOpened > 4500 || !Pick(e, ptr, context, ui, preferHq))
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
                return now - menuOpened < 4500;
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
        stockBefore = Stock(e.Required[0].Id);
        if (stockBefore < Total(e) || !GameClient.Click(&window->AtkUnitBase, window->HandOverButton))
        {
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

    private unsafe static bool Menu(Entry e, AtkUnitBase* window, PopupMenu* options, bool all, bool craftScene, long now, out string status)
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
        if (submitted == 0L && deliveries == 0)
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
        int num4 = Stock(e.Required[0].Id);
        int num5 = Total(e);
        if (num4 < 0 || num4 != stockBefore - num5)
        {
            status = "Waiting for inventory to confirm the delivery.";
            return now - submitted < 8000;
        }
        bool flag3 = Continue(deliveries, e.Repeats, num4, num5, all);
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

    public unsafe static bool Tick(Entry entry, GameClient client, IObjectTable objects, bool preferHq, bool allDeliveries, out string status)
    {
        status = "Waiting for a matching accepted leve and recipient.";
        if (Supported(entry) && client.Available && !client.Dead && !client.InCombat)
        {
            IPlayerCharacter localPlayer = objects.LocalPlayer;
            if (localPlayer != null && client.Territory == entry.Destination.Point.Territory && client.ReadJournal(entry.Id) != Journal.Missing)
            {
                long tickCount = Environment.TickCount64;
                if (leve != entry.Id || owner != localPlayer.GameObjectId || tickCount - last > 5000)
                {
                    Reset();
                    owner = localPlayer.GameObjectId;
                    leve = entry.Id;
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
                    return false;
                }
                if (ptr != null)
                {
                    if (flag)
                    {
                        return Confirm(entry, ptr, tickCount, out status);
                    }
                    return false;
                }
                if (ptr2 != null)
                {
                    if (flag)
                    {
                        return Fill(entry, ptr2, ptr3, preferHq, tickCount, out status);
                    }
                    return false;
                }
                if (ptr3 != null)
                {
                    return false;
                }
                if (ptr4 != null)
                {
                    return Menu(entry, &ptr4->AtkUnitBase, &ptr4->PopupMenu.PopupMenu, allDeliveries, flag, tickCount, out status);
                }
                if (ptr5 != null)
                {
                    return Menu(entry, &ptr5->AtkUnitBase, &ptr5->PopupMenu.PopupMenu, allDeliveries, flag, tickCount, out status);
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
