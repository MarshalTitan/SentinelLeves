using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game;
using Dalamud.Interface.Utility;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Application.Network.WorkDefinitions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.STD;
using Lumina;
using Lumina.Data;
using Lumina.Excel.Sheets;
using SentinelCore;
using SentinelCore.Diagnostics;
using SentinelCore.Ipc;
using SentinelCore.Navigation;
using SentinelCore.UI;

namespace SentinelLeves;

public static partial class World
{
    private static long nextRoute;


    private static string query = "";

    private static string rewards = "";

    private static string preset = "";

    private static string[][]? choices;

    private static readonly int[] selected = new int[10];

    private static int low;

    private static int high;

    private static int minimumXp;

    private static int minimumGil;

    private static int offset;

    private static int tab;

    private static ushort detail;

    private static bool dirty = true;

    private static long nextFilter;

    private static Entry[] results = Array.Empty<Entry>();

    private const string Id = "SentinelLeves";

    private static Plugin host = null;

    private static IDataManager sheets = null;

    private static IPlayerState player = null;

    private static IObjectTable objects = null;

    private static GameIcons icons = null;

    private static WorkflowPort? port;

    private static SentinelActivityLease lease = null;

    private static Task<Atlas>? build;

    private static Atlas? atlas;

    private static State state = new State();

    private static ulong owner;

    private static string path = "";

    private static string message = "Select a leve, add it to the queue and review its coverage.";

    private static string phase = "Idle";

    private static long next;

    private static long started;

    private static long travelAt;

    private static uint travelTarget;

    private static bool loaded;

    private static bool paused;

    private static bool legacy;

    private static bool dispatch;

    private static bool batch;

    private static bool opening;

    private static bool arrival;

    private static bool receipt;

    private static bool initiating;

    private static bool closed;

    private static bool prepared;

    private static bool suspended;

    private static bool assistingCombat;

    private static LeveRoute? assisted;

    private static float Size => ImGui.GetFontSize();

    private static float Width => Math.Max(10f, ImGui.GetContentRegionAvail().X);

    private static GameClient client => host.client;

    private static MtrNavigation NavigationService => client.nav.Provider;
    private static string? controlRequest;
    private static string? pathPauseReason;

    private static void ReleaseLease()
    {
        NavigationService.Release();
        lease.Release();
    }

    private static Workflow native => host.workflow;

    private static Settings settings => host.window.settings;

    private static Plan plan => state.Selected;

    private static Entry? Item => atlas?.Rows.GetValueOrDefault(state.Current);

    private static bool IsLive
    {
        get
        {
            if (loaded && owner != 0L)
            {
                return player.ContentId == owner;
            }
            return false;
        }
    }

    private static bool lifeBusy()
    {
        try
        {
            ICallGateSubscriber<bool> ipcSubscriber = host.plugin.GetIpcSubscriber<bool>("Lifestream.IsBusy");
            return ipcSubscriber.HasFunction && ipcSubscriber.InvokeFunc();
        }
        catch
        {
            return true;
        }
    }

    private unsafe static bool Travel(RoutePoint dest, long now)
    {
        if (NavigationService.Blocked || !NavigationService.Reserve("Worldwide leves") ||
            (NavigationService.Busy && !NavigationService.Owns))
        {
            Wait(NavigationService.Status);
            return false;
        }
        if (client.DialogueOpen || client.InCombat)
        {
            Wait("Finish combat and any open dialogue.");
            return false;
        }
        if (assisted != null && client.PlayerActive(Options(assisted)))
        {
            client.YieldControl();
            Wait("Yielding to manual control.");
            return false;
        }
        // The throttle protects the fare request, not pathfinding in a
        // confirmed destination. Still require Lifestream to release control.
        var movement = NavigationService.Optimization;
        if (now < nextRoute && !(movement.Enabled && movement.ResumeAfterTeleport && travelAt > 0 &&
            travelTarget == dest.Territory && client.Territory == dest.Territory &&
            objects.LocalPlayer is { IsCasting: false }))
        {
            return false;
        }
        if (lifeBusy())
        {
            Wait("Waiting for another trip in Lifestream.");
            return false;
        }
        if (client.Territory == dest.Territory)
        {
            if (travelAt > 0)
            {
                host.signals.Emit(SignalKind.TravelSucceeded);
            }
            travelAt = 0L;
            var arrivalStep = client.Approach(dest, settings.Fly);
            if (arrivalStep == Step.Done)
            {
                Run("At the selected destination.");
                return true;
            }
            if (arrivalStep == Step.Blocked) Pause(client.Detail);
            else Run(client.Detail);
            return false;
        }
        string valueOrDefault = atlas.ZoneNames.GetValueOrDefault(dest.Territory, "zone #" + dest.Territory);
        if (!plan.Teleport)
        {
            Wait("Enable teleport before starting or travel to " + valueOrDefault + ".");
            return false;
        }
        UIState* ptr = UIState.Instance();
        Telepo* ptr2 = Telepo.Instance();
        InventoryManager* ptr3 = InventoryManager.Instance();
        if (ptr == null || ptr2 == null || ptr3 == null)
        {
            Wait("Waiting for travel services.");
            return false;
        }
        (uint item, uint item2) = dest.Territory switch
        {
            128u => (129u, 41u),
            131u => (130u, 35u),
            133u => (132u, 26u),
            _ => (dest.Territory, 0u),
        };
        uint num = ((client.Territory == item) ? dest.Territory : item);
        if (travelAt != 0L && travelTarget == num)
        {
            if (now - travelAt > 60000)
            {
                Record(state.Current, RouteOutcome.Interrupted, RoutePart.Journey);
                Pause("Travel to " + valueOrDefault + " was not confirmed. Check the route before retrying.");
            }
            else
            {
                Wait("Waiting for arrival · " + valueOrDefault);
            }
            return false;
        }
        IPlayerCharacter localPlayer = objects.LocalPlayer;
        if (localPlayer == null || localPlayer.IsCasting)
        {
            Wait("Waiting for the current action.");
            return false;
        }
        bool flag;
        if (client.Territory == item && item2 != 0)
        {
            ICallGateSubscriber<uint, bool> ipcSubscriber = host.plugin.GetIpcSubscriber<uint, bool>("Lifestream.AethernetTeleportById");
            if (!ipcSubscriber.HasFunction || !ptr->IsAetheryteUnlocked(item2))
            {
                Wait("Aethernet unavailable. Travel to " + valueOrDefault + " to continue.");
                nextRoute = now + 2500;
                return false;
            }
            if (atlas.Crystals.TryGetValue(item switch
            {
                129u => 8u,
                130u => 9u,
                _ => 2u,
            }, out var value))
            {
                Vector3 position = objects.LocalPlayer.Position;
                if (Vector2.Distance(new Vector2(value.X, value.Z), new Vector2(position.X, position.Z)) > 7f)
                {
                    if (client.Approach(new RoutePoint(item, 0u, new Vector3(value.X, position.Y, value.Z)), fly: false, 6f) == Step.Blocked)
                        Pause(client.Detail);
                    else Run("Approaching the aetheryte plaza.");
                    return false;
                }
            }
            flag = ipcSubscriber.InvokeFunc(item2);
        }
        else
        {
            StdVector<TeleportInfo>* ptr4 = ptr2->UpdateAetheryteList();
            List<(uint Id, uint Cost, float Distance)> list = new List<(uint, uint, float)>();
            if (ptr4 != null)
            {
                foreach (ref TeleportInfo item4 in *ptr4)
                {
                    TeleportInfo current = item4;
                    if (current.TerritoryId == item && current.SubIndex == 0 && current.Ward == 0 && current.Plot == 0 && !current.IsSharedHouse && !current.IsApartment && ptr->IsAetheryteUnlocked(current.AetheryteId) && current.GilCost <= plan.Fare && state.CanSpend(current.GilCost,ptr3->GetGil()))
                    {
                        Vector3 value2;
                        float item3 = ((dest.Territory == item && atlas.Crystals.TryGetValue(current.AetheryteId, out value2)) ? Vector2.Distance(new Vector2(value2.X, value2.Z), new Vector2(dest.Position.X, dest.Position.Z)) : 9999f);
                        list.Add((current.AetheryteId, current.GilCost, item3));
                    }
                }
            }
            (uint, uint, float) tuple = (from t in list
                orderby t.Distance + (float)t.Cost / 10f, t.Cost
                select t).FirstOrDefault();
            if (tuple.Item1 == 0)
            {
                Wait($"No attuned route within {plan.Fare} gil. Travel to {valueOrDefault} to continue.");
                nextRoute = now + 5000;
                return false;
            }
            // Reserve the fare before dispatch. If a ticket waives it, keep the conservative ceiling.
            state.SpentGil+=tuple.Item2;
            if(!Persist()){state.SpentGil-=tuple.Item2;Pause("Unable to save travel budget.");return false;}
            flag = ptr2->Teleport(tuple.Item1, 0);
            if(!flag){state.SpentGil-=tuple.Item2;Persist();}
        }
        if (!flag)
        {
            Wait("Travel unavailable. Check attunement and the destination.");
            nextRoute = now + 5000;
            return false;
        }
        travelAt = now;
        travelTarget = num;
        nextRoute = now + 2500;
        host.signals.Emit(SignalKind.TravelRequested);
        Run("Traveling to " + valueOrDefault);
        return false;
    }

    private unsafe static (int Nq, int Hq) Count(uint item)
    {
        InventoryManager* ptr = InventoryManager.Instance();
        if (ptr != null)
        {
            return (Nq: ptr->GetInventoryItemCount(item, isHq: false, checkEquipped: false, checkArmory: false, 0), Hq: ptr->GetInventoryItemCount(item, isHq: true, checkEquipped: false, checkArmory: false, 0));
        }
        return (Nq: -1, Hq: -1);
    }

    private static string Storage(uint id)
    {
        try
        {
            ICallGateSubscriber<uint, string> ipcSubscriber = host.plugin.GetIpcSubscriber<uint, string>("Sentinel.SentinelInventory.Stock.v1");
            string text = (ipcSubscriber.HasFunction ? ipcSubscriber.InvokeFunc(id) : "");
            int length = text.Length;
            if (length > 0 && length < 32000)
            {
                Production.Observation[] array = JsonSerializer.Deserialize<Production.Observation[]>(text);
                if (array != null && array.Length > 0)
                {
                    return "Last seen · " + string.Join(" · ", from x in array.Take(5)
                        select $"{x.Location} {x.Count}");
                }
                return "No additional stock reported.";
            }
        }
        catch
        {
        }
        return "Sentinel Inventory data unavailable.";
    }

    private static bool Workshop(Ingredient i, int remaining, bool start)
    {
        try
        {
            ICallGateSubscriber<uint, int, bool, bool> ipcSubscriber = host.plugin.GetIpcSubscriber<uint, int, bool, bool>("Sentinel.SentinelWorkshop." + (start ? "LeveOrder" : "LeveDraft") + ".v1");
            if (ipcSubscriber.HasFunction)
            {
                return ipcSubscriber.InvokeFunc(i.Id, remaining, plan.PreferHq && i.Hq);
            }
            if (!start)
            {
                return host.plugin.GetIpcSubscriber<uint, bool>("Sentinel.SentinelWorkshop.Lookup.v1").InvokeFunc(i.Id);
            }
        }
        catch
        {
        }
        return false;
    }

    private static bool DeliveryStock(Entry e)
    {
        if(e.Materials.Length==0){ Wait("Check the item request.");return false; }
        foreach(var i in e.Materials)
        {
            var (nq,hq)=Count(i.Id);
            if(Expedition.Eligible(plan,i,nq,hq)-reservedFinal.GetValueOrDefault(i.Id)<i.Count*state.HandInsRemaining(e))
            {
                Wait("Check eligible unreserved stock for "+i.Name+".");
                return false;
            }
        }
        return true;
    }

    private static void ClearFilter()
    {
        offset = 0;
        dirty = true;
    }

    private static void Label(string text)
    {
        ImGui.PushTextWrapPos(0f);
        try
        {
            ImGui.TextUnformatted(text);
        }
        finally
        {
            ImGui.PopTextWrapPos();
        }
    }

    private static void Row()
    {
        ImGui.SameLine();
    }

    private static bool Number(string label, ref int value, int max)
    {
        ImGui.SetNextItemWidth(Size * 7f);
        if (!ImGui.InputInt(label, ref value, 1, 10))
        {
            return false;
        }
        value = Math.Clamp(value, 0, max);
        return true;
    }

    public static bool Render()
    {
        if (!loaded || !insideHub && host.window.page != "run")
        {
            return false;
        }
        try
        {
            EnsureIndex();
            if (!state.Active && !insideHub)
            {
                if (ImGui.Button(legacy ? "Worldwide leves" : "Local battle batches"))
                {
                    legacy = !legacy;
                }
                Row();
                ImGui.TextDisabled(legacy ? "Original battle routes" : "Worldwide levequests");
                if (legacy)
                {
                    return false;
                }
            }
            if (!IsLive)
            {
                Label("Log in to load your character’s queue.");
                return true;
            }
            if (atlas == null)
            {
                Task<Atlas>? task = build;
                Label((task != null && task.IsFaulted) ? "Could not build the game index. Local battle batches are still available." : "Reading levequests from game data…");
                return true;
            }
            Controls();
            SessionHeader();
            if (ImGui.SmallButton("Report Issue"))
                message = PlanningPort.Report(host.plugin, Id) ? "Review the local report in Rewind." : "Enable Sentinel Rewind to review an issue.";

            ImGui.Separator();
            NavigationTabs();
            switch (tab)
            {
            case 0:
                Browser();
                break;
            case 1:
                QueueView();
                break;
            case 2:
                OptionsView();
                break;
            case 5: LevelPage(); break;
            case 6: MaterialsPage(); break;
            case 7: AllowancePage(); break;
            case 8: GoalPage(); break;
            case 9: DrawRouteHistory(); break;
            case 10: TrackerPage(); break;
            case 4:
                DrawEfficiency();
                break;
            default:
                Label($"{atlas.Rows.Count:N0} named levequests · {atlas.Rows.Values.Count((Entry x) => x.Prepared)} routes implemented, awaiting testing · {atlas.Errors} unreadable records.");
                Label($"{atlas.Rows.Values.Count((Entry x) => x.Route != null)} combat routes · {atlas.Rows.Values.Count((Entry x) => x.Gather)} gathering routes · {atlas.Rows.Values.Count((Entry x) => x.Delivery)} delivery routes");
                Label("Implemented routes run pickup through reward verification. No newly added route has been verified live. Partial routes assist with travel and supported steps. Complete any remaining objectives in game.");
                Label("Long trips and blocked routes have separate flight settings. Cross-zone travel needs an attuned destination and a fare within your limit. Certain city transfers need Lifestream.");
                MtrDependency.Draw(host.plugin, ObsidianStyle.Active ? ObsidianStyle.Scale : ImGuiHelpers.GlobalScale,
                    "Provides navigation for local batches and worldwide routes.", required: true, nav: NavigationService);
                Label("An eligible leve can still be absent from the offer rotation. If a category or large-scale menu is unavailable, select the exact leve manually or skip it in Queue.");
                Label("Stored stock is advisory until Workshop verifies a transfer. Achievement stops require the character’s achievement data to have loaded.");
                break;
            }
            return true;
        }
        catch (Exception exception)
        {
            if (Environment.TickCount64 >= nextFilter + 1000)
            {
                host.log.Error(exception, "Failed to draw worldwide levequests.");
                nextFilter = Environment.TickCount64;
            }
            Label("Cannot display this page. Check the Dalamud log.");
            return true;
        }
    }

    private static void Controls()
    {
        if (state.Active || native.Running)
        {
            string text = (paused ? "Resume" : "Pause");
            if (ImGui.Button(text))
            {
                Control(text);
            }
            Row();
            if (ImGui.Button("Stop"))
            {
                Control("Stop");
            }
            if (state.Active)
            {
                Row();
                ImU8String text2 = new ImU8String(22, 4);
                text2.AppendFormatted(state.Index + 1);
                text2.AppendLiteral("/");
                text2.AppendFormatted(state.Queue.Count);
                text2.AppendLiteral(" · ");
                text2.AppendFormatted(state.Done);
                text2.AppendLiteral(" verified · ");
                text2.AppendFormatted(state.Spent);
                text2.AppendLiteral(" spent");
                ImGui.TextUnformatted(text2);
            }
        }
        else
        {
            ImGui.BeginDisabled(plan.Items.Count == 0 || path == "");
            if (ImGui.Button("Start queue") && !Control("Manual"))
            {
                message = "Check your character and active automation.";
            }
            ImGui.EndDisabled();
            Row();
            ImU8String text3 = new ImU8String(23, 2);
            text3.AppendFormatted(state.Done);
            text3.AppendLiteral(" verified · ");
            text3.AppendFormatted(client.Allowances);
            text3.AppendLiteral(" allowances");
            ImGui.TextUnformatted(text3);
        }
        Entry item = Item;
        if ((object)item != null)
        {
            Label(item.Title + " · " + item.Site + " · " + item.Coverage);
        }
        Label(native.Running ? native.Status : message);
    }

    private static void MakeFilters()
    {
        Dictionary<ushort, Entry>.ValueCollection rows = atlas.Rows.Values;
        choices = new string[10][]
        {
            Options("Expansion", (Entry r) => r.Issuer?.Expansion),
            Options("Region", (Entry r) => r.Issuer?.Region),
            Options("Zone", (Entry r) => r.Issuer?.Zone),
            Options("Levemete", (Entry r) => r.Issuer?.Npc),
            Options("Job / company", (Entry r) => r.Job),
            new string[7] { "Leve type", "Battlecraft", "Grand Company", "Fieldcraft", "Tradecraft", "Large-scale", "Repeatable" },
            new string[6] { "Availability", "Eligible", "In journal", "Completed before", "Never completed", "Blocked" },
            new string[4] { "Coverage", "Implemented · needs testing", "Partial", "Unsupported" },
            new string[3] { "Cost", "1 allowance", "10 allowances" },
            new string[3] { "Achievement", "Related to stop goal", "Unique job credit available" }
        };
        string[] Options(string title, Func<Entry, string?> key)
        {
            List<string> list = new List<string>();
            list.Add(title);
            list.AddRange((from x in rows.Select(key).OfType<string>()
                where x.Length > 0
                select x).Distinct().Order());
            return list.ToArray();
        }
    }

    private static bool Match(Entry r)
    {
        if (!ExtraMatch(r)) return false;
        if (findMaterial != 0 && !r.Materials.Any(i => i.Id == findMaterial)) return false;
        if (!Option(0, r.Issuer?.Expansion) || !Option(1, r.Issuer?.Region) || !Option(2, r.Issuer?.Zone) || !Option(3, r.Issuer?.Npc) || !Option(4, r.Job) || !Option(7, r.Coverage))
        {
            return false;
        }
        if (selected[5] switch
        {
            5 => r.Cost <= 1,
            6 => r.Repeats <= 0,
            _ => !Option(5, r.Type),
        })
        {
            return false;
        }
        if ((selected[8] == 1 && r.Cost != 1) || (selected[8] == 2 && r.Cost != 10))
        {
            return false;
        }
        if (r.Level < low || (high > 0 && r.Level > high) || r.Gil < minimumGil || r.Xp < minimumXp)
        {
            return false;
        }
        if ((!r.Search.Contains(query, StringComparison.OrdinalIgnoreCase) && !MoreSearch(r)) || !r.Rewards.Contains(rewards, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if ((selected[9] == 1 && !r.Goals.Contains((uint)plan.Goal)) || (selected[9] == 2 && (r.Fighter || History(r.Id))))
        {
            return false;
        }
        return selected[6] switch
        {
            1 => Blocked(r, JournalHas(r.Id)) == null,
            2 => JournalHas(r.Id),
            3 => History(r.Id),
            4 => !History(r.Id),
            5 => Blocked(r, JournalHas(r.Id)) != null,
            _ => true,
        };
        static bool Option(int i, string? x)
        {
            if (selected[i] != 0)
            {
                return choices[i][selected[i]] == x;
            }
            return true;
        }
    }

    private static void Browser()
    {
        if (choices == null)
        {
            MakeFilters();
        }
        if (findMaterial != 0) ImGui.TextDisabled($"Showing deliveries for item #{findMaterial}");
        ImGui.SetNextItemWidth(Width * 0.72f);
        if (ImGui.InputTextWithHint("##world-search", "Title, ID, NPC, item, objective or location", ref query, 120))
        {
            ClearFilter();
        }
        Row();
        if (ImGui.Button("Clear filters"))
        {
            Array.Clear(selected);
            findMaterial = 0; starsOnly=false; filterStock=recipientFilter=0;
            query = (rewards = "");
            low = (high = (minimumXp = (minimumGil = 0)));
            ClearFilter();
        }
        if (ImGui.CollapsingHeader("Filters"))
        {
            MoreFilters();
            int num = ((Width < Size * 34f) ? 2 : 3);
            float nextItemWidth = (Width - ImGui.GetStyle().ItemSpacing.X * (float)(num - 1)) / (float)num;
            for (int i = 0; i < selected.Length; i++)
            {
                if (i % num != 0)
                {
                    Row();
                }
                ImGui.SetNextItemWidth(nextItemWidth);
                ImU8String label = new ImU8String(14, 1);
                label.AppendLiteral("##leve-filter-");
                label.AppendFormatted(i);
                if (ImGui.Combo(label, ref selected[i], choices[i], choices[i].Length))
                {
                    ClearFilter();
                }
            }
            ImGui.SetNextItemWidth(Width);
            if (ImGui.InputTextWithHint("##reward-filter", "Reward item", ref rewards, 80))
            {
                ClearFilter();
            }
            if (Number("Min level", ref low, 100))
            {
                ClearFilter();
            }
            Row();
            if (Number("Max level", ref high, MaxLevel))
            {
                ClearFilter();
            }
            if (Number("Min XP", ref minimumXp, int.MaxValue))
            {
                ClearFilter();
            }
            Row();
            if (Number("Min gil", ref minimumGil, int.MaxValue))
            {
                ClearFilter();
            }
            Label("Zero leaves a limit open. The game determines current offers at the NPC.");
        }
        long tickCount = Environment.TickCount64;
        if (dirty || ((selected[6] != 0 || selected[9] != 0) && tickCount >= nextFilter))
        {
            results = (from x in atlas.Rows.Values.Where(Match)
                orderby x.Level, x.Title
                select x).ToArray();
            dirty = false;
            nextFilter = tickCount + 3000;
            if (offset >= results.Length)
            {
                offset = 0;
            }
            if (!results.Any((Entry x) => x.Id == detail))
            {
                detail = results.FirstOrDefault()?.Id ?? 0;
            }
        }
        if (ImGui.Button("Previous"))
        {
            offset = Math.Max(0, offset - 7);
        }
        Row();
        ImGui.TextUnformatted((results.Length == 0) ? "No matches" : $"{offset + 1}–{Math.Min(offset + 7, results.Length)} of {results.Length}");
        Row();
        if (ImGui.Button("Next") && offset + 7 < results.Length)
        {
            offset += 7;
        }
        for (int num2 = offset; num2 < Math.Min(offset + 7, results.Length); num2++)
        {
            Entry entry = results[num2];
            icons.Draw(GameIconKind.Raw, entry.Icon, new Vector2(Size, Size));
            Row();
            ImU8String label2 = new ImU8String(17, 5);
            label2.AppendLiteral("Lv. ");
            label2.AppendFormatted(entry.Level);
            label2.AppendLiteral(" · ");
            label2.AppendFormatted(entry.Title);
            label2.AppendLiteral(" · ");
            label2.AppendFormatted(entry.Site);
            label2.AppendLiteral(" · ");
            label2.AppendFormatted(entry.Prepared ? "Test route" : entry.Coverage);
            label2.AppendLiteral("##lw");
            label2.AppendFormatted(entry.Id);
            if (ImGui.Selectable(label2, detail == entry.Id))
            {
                detail = entry.Id;
            }
        }
        if (!atlas.Rows.TryGetValue(detail, out Entry value))
        {
            return;
        }
        ImGui.Separator();
        ImGui.BeginDisabled(!Editing || value.Issuer == null || plan.Items.Count >= 250);
        if (ImGui.Button("Add to queue"))
        {
            Append(value.Id.ToString());
            message = "Queued " + value.Title + ".";
        }
        Row();
        if (ImGui.Button("Start this leve"))
        {
            Plan obj = plan;
            int num3 = 1;
            List<ushort> list = new List<ushort>(num3);
            CollectionsMarshal.SetCount(list, num3);
            CollectionsMarshal.AsSpan(list)[0] = value.Id;
            obj.Items = list;
            state.Armed=plan.AutoLevel=plan.Loop=false;
            if (!Control("Manual"))
            {
                message = "Check active automation and character status.";
            }
        }
        ImGui.EndDisabled();
        DetailsExtra(value);
        Label($"#{value.Id} · {value.Title} · {value.Type} · {value.Job} · {value.Cost} allowance(s)");
        if (ImGui.SmallButton("Compare A")) { leftRoute = value.Id; tab = 4; }
        Row();
        if (ImGui.SmallButton("Compare B")) { rightRoute = value.Id; tab = 4; }
        Label(value.Method);
        Label(Blocked(value, JournalHas(value.Id)) ?? (JournalHas(value.Id) ? "Already accepted." : "Eligible · current offer unconfirmed."));
        Label($"Issuer · {value.Issuer}");
        if (value.Delivery)
        {
            Label($"Delivery · {value.Destination}");
        }
        else
        {
            RoutePoint objectivePoint = value.ObjectivePoint;
            if ((object)objectivePoint != null)
            {
                Label($"Objective · {objectivePoint.Position.X:0}, {objectivePoint.Position.Z:0} world");
            }
        }
        Label(value.Task);
        if (!value.Prepared && value.MarkedEnemies.Length > 0)
            Label("Partial · optional marked-enemy assistance. Remain present for the objective and reward.");
        Label($"Expected · {((value.Xp == 0) ? "Variable" : value.Xp.ToString("N0"))} XP · {((value.Gil == 0) ? "Variable" : value.Gil.ToString("N0"))} gil");
        if (value.Rewards.Length > 0)
        {
            Label("Possible rewards · " + value.Rewards);
        }
        if (value.Unlocks.Length != 0)
        {
            Label("Prerequisite · " + string.Join(" or ", value.Unlocks.Select((Unlock x) => x.Name)));
        }
        Ingredient[] materials = value.Materials;
        foreach (Ingredient ingredient in materials)
        {
            var (num4, num5) = Count(ingredient.Id);
            icons.Draw(GameIconKind.Item, ingredient.Id, new Vector2(Size * 1.6f));
            Row();
            Label($"{ingredient.Name} · {num4} NQ" + (ingredient.Hq ? $" · {num5} HQ" : " · HQ unavailable"));
            if (ImGui.Button("Check storage##" + ingredient.Id))
            {
                message = Storage(ingredient.Id);
            }
            int num6 = ingredient.Count * ((!plan.AllDeliveries) ? 1 : (1 + value.Repeats)) - num4 - num5;
            if (num6 > 0 && value.Trade)
            {
                Row();
                if (ImGui.Button("Open Workshop##" + ingredient.Id))
                {
                    message = (Workshop(ingredient, num6, start: false) ? "Check the recipe and confirm in Workshop." : "Workshop unavailable or busy.");
                }
            }
        }
        if (ImGui.CollapsingHeader("Description"))
        {
            Label(value.Intro);
        }
        if (!ImGui.CollapsingHeader("Related achievements"))
        {
            return;
        }
        ImGui.BeginDisabled(state.Active);
        uint[] goals = value.Goals;
        foreach (uint num7 in goals)
        {
            if (ImGui.Selectable($"#{num7} · {atlas.Achievements[num7]}" + (Complete((int)num7) ? " · Complete" : ""), plan.Goal == num7))
            {
                plan.Goal = (int)num7;
                Persist();
                ClearFilter();
            }
        }
        ImGui.EndDisabled();
    }

    private static void QueueView()
    {
        QueueToolbar();
        if (state.Active)
        {
            Label($"Accepted {state.AcceptedCount} · allowances spent {state.Spent} · hand-ins {state.Deliveries} · items {state.ItemsSubmitted} · verified rewards {state.Done}");
            if (Item is { Delivery:true } selectedRow)
                Label($"Current entry · {state.CurrentDeliveries} submitted · {state.CurrentHq} HQ items · {state.HandInsRemaining(selectedRow)} hand-ins remaining");
            if (Item is { Delivery:true } delivery) ReviewDelivery(delivery);
            if (ImGui.Button("Skip current leve") && !client.InCombat && !client.DialogueOpen && state.BatchId.Length==0 && state.PendingHandIn==null && state.AwaitingReceipt==0 && state.AwaitingAcceptance==0)
            {
                if (native.Running)
                {
                    native.Stop("Skipped.");
                }
                if (lease.IsHeld)
                {
                    client.ReleaseControls();
                }
                Record(state.Current, RouteOutcome.Skipped);
                state.NextRoute();
                state.WaitingOrder=false;
                if(state.Leveling){state.Excluded.Add(state.Current);PickNext(false);return;}
                state.Index++;
                ResetStep();
                if (state.Index >= state.Queue.Count)
                {
                    End("Queue ended after skipping.");
                }
                else
                {
                    Persist();
                    Run("Checking the next leve.");
                }
            }
            Label("Skipping gives no reward credit. Stop the queue to edit. Resolve pending hand-ins and Workshop orders before skipping.");
        }
        else
        {
            if (Editing && ImGui.Button("Clear queue"))
            {
                plan.Items.Clear();
                Persist();
            }
            Row();
            Label("Duplicate a row to repeat a single leve.");
        }
        List<ushort> list = (state.Active ? state.Queue : plan.Items);
        for (int i = 0; i < list.Count; i++)
        {
            Entry valueOrDefault = atlas.Rows.GetValueOrDefault(list[i]);
            ImGui.PushID(i);
            try
            {
                if (Editing)
                {
                    if (ImGui.Button("Up") && i > 0)
                    {
                        List<ushort> list2 = list;
                        int index = i;
                        int index2 = i - 1;
                        ushort value = list[i - 1];
                        ushort value2 = list[i];
                        list2[index] = value;
                        list[index2] = value2;
                        Persist();
                        break;
                    }
                    Row();
                    if (ImGui.Button("Down") && i < list.Count - 1)
                    {
                        List<ushort> list2 = list;
                        int index2 = i;
                        int index = i + 1;
                        ushort value2 = list[i + 1];
                        ushort value = list[i];
                        list2[index2] = value2;
                        list[index] = value;
                        Persist();
                        break;
                    }
                    Row();
                    if (ImGui.Button("Repeat") && list.Count < 250)
                    {
                        list.Insert(i, list[i]);
                        Persist();
                        break;
                    }
                    Row();
                    if (ImGui.Button("Remove"))
                    {
                        list.RemoveAt(i);
                        Persist();
                        break;
                    }
                    Row();
                }
                Label($"{((state.Active && i == state.Index) ? "▶ " : "")}{i + 1} · {valueOrDefault?.Title ?? ("Missing #" + list[i])} · {valueOrDefault?.Site} · {valueOrDefault?.Coverage}");
            }
            finally
            {
                ImGui.PopID();
            }
        }
    }

    private static void OptionsView()
    {
        ImGui.BeginDisabled(!Editing);
        try
        {
            ProfileTools();
            bool num = ObsidianStyle.Checkbox("Group by zone and levemete", ref plan.Optimize) | ObsidianStyle.Checkbox("Repeat the entire queue", ref plan.Loop) | ObsidianStyle.Checkbox("Allow paid teleports", ref plan.Teleport) | Number("Gil per teleport", ref plan.Fare, 99999) | Number("Maximum allowances to spend", ref plan.Spend, 9999) | Number("Allowances to keep", ref plan.Reserve, 100) | Number("Stop at level", ref plan.Level, 100) | Number("Stop after verified rewards", ref plan.Limit, 9999) | Number("Stop on achievement ID", ref plan.Goal, 65535);
            if (plan.Goal != 0)
            {
                Label(atlas.Achievements.GetValueOrDefault((uint)plan.Goal, "Check this achievement ID in game."));
            }
            Label("Zero disables a stop limit. Stops apply before the next pickup. One reward is one completed journal entry.");
            bool num2 = num | ObsidianStyle.Checkbox("Prepare all repeat deliveries", ref plan.AllDeliveries) | ObsidianStyle.Checkbox("Prefer HQ where available", ref plan.PreferHq) | ObsidianStyle.Checkbox("Order missing crafts from Workshop", ref plan.AutoWorkshop);
            Label("Automatic orders require permission in Workshop → Plugins. Orders may consume materials. Only backpack counts satisfy a delivery.");
            num2 |= RouteSettings();
            host.window.DrawObstacleFlight();
            num2 |= ObsidianStyle.Checkbox("Assist marked enemies on supported partial routes", ref plan.AssistPartial);
            Label("Optional battle and company objectives only. You still handle special mechanics. Manual combat takes priority.");
            if (num2)
            {
                Persist();
                ClearFilter();
            }
            ImGui.Separator();
            ImGui.SetNextItemWidth(Width * 0.6f);
            ImGui.InputTextWithHint("##leve-preset", "Preset name", ref preset, 50);
            Row();
            if (ImGui.Button("Save preset") && preset.Trim().Length > 0)
            {
                state.Presets[preset.Trim()] = plan.Copy();
                Persist();
            }
            int num3 = 0;
            KeyValuePair<string, Plan>[] array = state.Presets.ToArray();
            for (int i = 0; i < array.Length; i++)
            {
                KeyValuePair<string, Plan> keyValuePair = array[i];
                ImGui.PushID(num3++);
                if (ImGui.Button("Load"))
                {
                    state.Selected = keyValuePair.Value.Copy(); state.Armed=false;review=null;nextRanking=0;
                    plan.Normalize();
                    preset = keyValuePair.Key;
                    Persist();
                    ClearFilter();
                }
                Row();
                if (ImGui.Button("Delete"))
                {
                    state.Presets.Remove(keyValuePair.Key);
                    Persist();
                }
                Row();
                Label(keyValuePair.Key + " · " + keyValuePair.Value.Items.Count + " leves");
                ImGui.PopID();
            }
        }
        finally
        {
            ImGui.EndDisabled();
        }
    }

    public static void Attach(Plugin p, IDataManager data, IPlayerState ps, IObjectTable list, ITextureProvider texture)
    {
        host = p;
        sheets = data;
        player = ps;
        objects = list;
        icons = new GameIcons(texture, data);
        lease = new SentinelActivityLease("SentinelLeves");
        controlRequest = pathPauseReason = null;
        NavigationService.OnControl = command =>
        {
            // Manual origin is local to this synchronous notification. A real control
            // command always takes priority, even if the two arrive in the same frame.
            if (command == "pause" && NavigationService.HandlingManualOverride)
                controlRequest ??= "movement";
            else if (controlRequest is not ("stop" or "cancel"))
            {
                // Defer releases the route before Hold consumes this notification.
                pathPauseReason = command == "pause" && client.nav.LastFailureWasPath ? client.nav.Detail : null;
                controlRequest = command;
            }
        };
        loaded = true;
        ConnectHub();
        port = new WorkflowPort(p.plugin, "SentinelLeves", Read, Control);
        native.Observation += NativeObservation;
        planning = new PlanningPort(p.plugin, Id, Suggestions, FindDelivery, DisplaySnapshot, RestoreDisplay);
    }

    private static void EnsureIndex()
    {
        if (build == null)
        {
            BeginIndex();
            GameData game = sheets.GameData;
            LeveRoute[] routes = host.window.routes;
            Language lang = sheets.Language switch
            {
                ClientLanguage.Japanese => Language.Japanese,
                ClientLanguage.German => Language.German,
                ClientLanguage.French => Language.French,
                _ => Language.English,
            };
            build = Task.Run(() => new Atlas(game, lang, routes));
        }
    }

    public static void Detach()
    {
        if (!loaded)
        {
            return;
        }
        DisconnectHub();
        NavigationService.OnControl = null;
        native.Observation -= NativeObservation;
        SwitchLedger("");
        planning?.Dispose();
        planning = null;
        port?.Dispose();
        if (state.Active)
        {
            Persist();
        }
        loaded = false;
        try
        {
            if (lease.IsHeld)
            {
                client.ReleaseControls();
            }
        }
        finally
        {
            lease.Dispose();
        }
    }

    public static bool Busy(bool original)
    {
        if (!original)
        {
            if (loaded && state.Active && !paused)
            {
                return lease.IsHeld;
            }
            return false;
        }
        return true;
    }

    public static uint Assignment(LeveRoute route)
    {
        return Menu(route.Category, (Item?.Id != route.Id) ? 1 : Item.Cost);
    }

    internal static uint Menu(uint category, int cost)
    {
        uint categoryMenu = category switch
        {
            >= 2 and <= 4 => 2u,
            >= 5 and <= 12 => 3u,
            _ => 1u
        };
        return cost <= 1 ? categoryMenu : categoryMenu + 13;
    }

    public static uint RangeJob(uint job)
    {
        bool flag = ((job == 5 || job == 23 || job == 38) ? true : false);
        bool flag2 = flag;
        if (!flag2)
        {
            bool flag3 = loaded && settings.UseBossMod && !settings.ManualCombat && !string.IsNullOrWhiteSpace(settings.BossPreset);
            if (flag3)
            {
                bool flag4;
                switch (job)
                {
                case 6u:
                case 7u:
                case 24u:
                case 25u:
                case 26u:
                case 27u:
                case 28u:
                case 33u:
                case 35u:
                case 36u:
                case 40u:
                case 42u:
                    flag4 = true;
                    break;
                default:
                    flag4 = false;
                    break;
                }
                flag3 = flag4;
            }
            flag2 = flag3;
        }
        if (!flag2)
        {
            return job;
        }
        return 31u;
    }

    private static void LoadCharacter(ulong id)
    {
        if (state.Active || native.Running)
        {
            if (state.Active)
            {
                Persist();
            }
            if (native.Running)
            {
                native.Stop("Character changed. Resume after signing in.");
            }
            if (lease.IsHeld)
            {
                client.ReleaseControls();
            }
            ReleaseLease();
        }
        SwitchLedger("");
        ResetProduction();
        state = new State();
        owner = id;
        findMaterial = 0;
        path = "";
        paused = false;
        phase = "Idle";
        legacy = false;
        ResetStep();
        if (owner == 0L)
        {
            return;
        }
        started = 0L;
        message = "Select a leve, add it to the queue and review its coverage.";
        path = Path.Combine(host.plugin.ConfigDirectory.FullName, $"LeveQueue-{owner:X16}.json");
        SwitchLedger(path);
        if (File.Exists(path))
        {
            try
            {
                state = State.Decode(File.ReadAllText(path));
            }
            catch
            {
                path = "";
                message = "Saved queue unreadable. Preserved the original. Check the configuration folder.";
                return;
            }
            if (plan.Items.Count > 0 || plan.AutoLevel || state.Armed)
            {
                EnsureIndex();
            }
            if (state.Active)
            {
                paused = true;
                EnsureIndex();
                if(state.ResumeAfterReload && !state.NeedsReview) recoveringAt=Environment.TickCount64+5000;
                message = "Saved queue restored. Check the journal and press Resume.";
            }
            ClearFilter();
        }
    }

    private static bool Persist()
    {
        if (path.Length == 0)
        {
            return false;
        }
        try
        {
            state.Save(path);
            return true;
        }
        catch
        {
            message = "Could not save the queue. Check the configuration folder.";
            return false;
        }
    }

    private static long absentSince;
    private static bool closingUnavailable;
    private static void ResetStep()
    {
        absentSince=0;closingUnavailable=false;
        ResetInteraction();
        ledger.ResetTimers();
        nextEstimate = 0;
        batch = (opening = (arrival = (receipt = (initiating = (closed = (prepared = (suspended = false)))))));
        assisted = null;
        assistingCombat = false;
        travelAt = (nextRoute = 0L);
        travelTarget = 0u;
        Fieldcraft.Reset();
        Delivery.Reset();
    }

    private static void Wait(string hint)
    {
        phase = "Waiting";
        message = hint;
    }

    private static void Run(string hint)
    {
        phase = "Running";
        message = hint;
    }

    public static bool IsPaused => paused;
    public static string PauseReason => message;

    public static void TogglePause()
    {
        if (!Control(paused ? "Resume" : "Pause") && paused)
            message = "Still paused. Check your character and other active workflows before resuming.";
    }

    private static void Pause(string hint)
    {
        if (controlRequest == "movement") controlRequest = null;
        paused = true;
        ClearUpgrade();
        state.NeedsReview=true;
        recoveringAt=0;
        OrderControl("Pause");
        message = hint;
        Fieldcraft.Reset();
        Delivery.Reset();
        if (lease.IsHeld)
        {
            try
            {
                if (native.Running)
                {
                    native.PauseForReview(hint);
                }
                else
                {
                    client.ReleaseControls();
                }
            }
            finally
            {
                ReleaseLease();
            }
        }
        host.signals.Emit(SignalKind.Paused);
        if (state.Active)
        {
            Persist();
        }
    }

    private static void End(string hint)
    {
        ClearUpgrade();
        OrderControl("Cancel");
        if(state.Active || state.SessionStart>0 && state.EndTime==0)
        {
            state.EndTime=Now;
            long gil=Balance();
            state.NetAtEnd=gil<0 || state.GilAtStart<0 ? long.MinValue:gil-state.GilAtStart;
        }
        if(state.Leveling && hint!="Allowance reserve reached.")state.Armed=false;
        state.Active = (paused = (batch = false));
        phase = "Idle";
        message = hint;
        if (native.Running)
        {
            native.Stop(hint);
        }
        if (lease.IsHeld)
        {
            client.ReleaseControls();
        }
        ReleaseLease();
        ResetStep();
        Persist();
        host.signals.Emit(SignalKind.Stopped);
    }

    public static void Cancel()
    {
        controlRequest = pathPauseReason = null;
        requestedStart="";
        if(state.Armed){state.Armed=false; Persist();}
        if (loaded)
        {
            if (state.Active)
            {
                End("Queue stopped.");
            }
            paused = false;
            ReleaseLease();
        }
    }

    public static bool DenyStart()
    {
        if (!loaded || dispatch)
        {
            return false;
        }
        if (state.Active || !IsLive || !lease.TryAcquire())
        {
            message = "Finish or stop any active automation first.";
            return true;
        }
        NavigationService.Reset();
        return false;
    }

    private static bool SafePause()
    {
        if(state.BatchId.Length==0)return true;
        var child=WorkflowPort.Read(host.plugin,"SentinelWorkshop");
        return child is not { Dependency:"SentinelLeves", Phase:"Running" or "Waiting", CanPause:false };
    }

    private static bool StartReady()=>Editing && IsLive && path!="" && atlas!=null &&
        client.Available && !client.Dead && (plan.AutoLevel
            ? plan.Targets.Any(x=>x>0) && recipeLoad is {IsCompletedSuccessfully:true}
            : plan.Items.Count>0 && plan.Items.All(id=>atlas.Rows.ContainsKey(id)));

    private static WorkflowState Read()
    {
        bool flag = state.Active || native.Running;
        string text = (paused ? "Paused" : ((!flag) ? "Idle" : ((!native.Running) ? phase : (native.Waiting ? "Waiting" : "Running"))));
        return new WorkflowState(text, Item?.Title ?? "Levequests", $"{(native.Running ? native.Phase.ToString() : text)} · {(IsLive ? client.Allowances : 0)} allowances · queue {state.Queue.Count}", state.Active ? state.Done : (native.Running ? native.Completed : 0), state.Active ? ((plan.Limit > 0) ? plan.Limit : ((!plan.Loop && !state.Leveling) ? state.Queue.Count : 0)) : 0, (int)((flag && started > 0) ? Math.Max(0L, (Environment.TickCount64 - started) / 1000) : 0), Remaining(), state.BatchId.Length>0 ? "SentinelWorkshop" : "", "", StartReady(), flag && !paused && SafePause(), paused, flag);
    }

    private static bool Control(string verb)
    {
        if (verb == "Stop")
        {
            requestedStart="";
            host.Stop();
            return true;
        }
        if (!IsLive)
        {
            return false;
        }
        if (verb == "Pause" && (state.Active || native.Running) && !paused)
        {
            if(!SafePause()){message="Workshop is finishing an action. Pause when it is safe or use Stop.";return false;}
            Pause("Paused. Resume to continue.");
            return true;
        }
        if (verb == "Resume" && paused && (state.Active || native.Running) && (state.BatchId.Length>0 || lease.TryAcquire()))
        {
            NavigationService.Reset();
            if(!batch && !native.Running && !client.DialogueOpen)ResetStep();
            else ResetInteraction();
            state.NeedsReview=false;
            if(state.Active && !Persist()){state.NeedsReview=true;ReleaseLease();return false;}
            paused = false;
            next = 0L;
            travelAt = 0L;
            recoveringAt=0; retryOrder=state.BatchId.Length>0;pollAt=productionAt=0;
            Run("Checking the journal.");
            host.signals.Emit(SignalKind.Resumed);
            return true;
        }
        bool leveling=verb=="Level" || verb=="Start" && plan.AutoLevel;
        if (verb is not ("Start" or "Level" or "Manual" or "Full" or "Prepare" or "PrepareAll" or "Ready") ||
            state.Active || native.Running || atlas==null || !client.Available || client.Dead || path=="" ||
            state.BatchId.Length>0 || (!leveling && (plan.Items.Count==0 || plan.Items.Any(id=>!atlas.Rows.ContainsKey(id)))) ||
            !lease.TryAcquire()) return false;
        NavigationService.Reset();
        plan.Normalize();
        RefreshJobs(true);
        state.Start(atlas.Rows,client.Territory);
        RefreshStock(true);
        state.Calendar(Now);
        state.SessionStart=Now;
        state.GilAtStart=Balance();
        if(plan.StopHour>=0)
        {
            var stop=DateTime.Today.AddHours(plan.StopHour);
            if(stop<=DateTime.Now)stop=stop.AddDays(1);
            state.StopAt=new DateTimeOffset(stop).ToUnixTimeSeconds();
        }
        foreach(var j in plan.Priority)state.StartXp[j]=JobXp(j);
        state.Full=verb is "Full" or "Prepare" or "PrepareAll" || leveling;
        state.PrepareOnly=verb is "Prepare" or "PrepareAll";
        state.WholeQueue=verb=="PrepareAll";
        state.Active=false;
        if(leveling)
        {
            if(!PickNext(true)){state.SessionStart=0;ReleaseLease();return false;}
        }
        else
        {
            if(plan.QueueSort!=0)state.Queue=Sorted(state.Queue);
            if(verb=="Ready" || plan.StockOnly)state.Queue=ReadyQueue(state.Queue);
            else if(plan.ReadyFirst)state.Queue=state.Queue.OrderByDescending(id=>StockReady(atlas.Rows[id])).ToList();
            if(state.Queue.Count==0){state.SessionStart=0;message="No eligible stocked entries.";ReleaseLease();return false;}
            state.Active=true;
        }
        ResetStep();
        productionAt=pollAt=0;
        started = Environment.TickCount64;
        paused = false;
        next = 0L;
        legacy = false;
        if (!Persist())
        {
            state.Active = false;
            ReleaseLease();
            return false;
        }
        Run("Checking eligibility.");
        host.signals.Emit(SignalKind.Started);
        return true;
    }

    public static bool Hold()
    {
        if (!loaded)
        {
            return false;
        }
        try
        {
            if (controlRequest == null && !paused && !state.Active && native.Running &&
                NavigationService.Paused && NavigationService.Error.Length != 0)
            {
                // An asynchronous stop may fail after the original input notification.
                Pause("MappingTheRealm · " + NavigationService.Error);
                return true;
            }
            if (controlRequest is { } command)
            {
                controlRequest = null;
                var reason = pathPauseReason;
                pathPauseReason = null;
                if (state.Active || native.Running)
                {
                    switch (command)
                    {
                        case "cancel": case "stop": host.Stop(); return true;
                        case "movement":
                            if (paused) return true;
                            if (client.nav.LastFailureWasPath || NavigationService.Error.Length != 0)
                                goto case "pause";
                            if (!state.Active && native.Running && IsLive && lease.IsHeld &&
                                NavigationService.Paused && native.YieldForMovement())
                            {
                                // Never replay the previous destination. Reserve still checks
                                // ownership, held input and the asynchronous stop before Tick.
                                NavigationService.Reset();
                                host.signals.Emit(SignalKind.Waiting);
                                return true;
                            }
                            Pause("Movement interrupted navigation. Select Resume to continue.");
                            return true;
                        case "pause":
                            if (reason != null) Pause(reason);
                            else if (client.nav.LastFailureWasPath) Pause(client.nav.Detail);
                            else if (NavigationService.Error.Length != 0) Pause("MappingTheRealm · " + NavigationService.Error);
                            else Control("Pause");
                            return true;
                        case "resume": case "retry": Control("Resume"); break;
                    }
                }
            }
            long tickCount = Environment.TickCount64;
            if (tickCount < next)
            {
                return paused || (state.Active && !batch);
            }
            next = tickCount + 200;
            if (saveLedgerAt != 0 && tickCount >= saveLedgerAt) FlushLedger();
            if (owner != player.ContentId)
            {
                LoadCharacter(player.ContentId);
            }
            Task<Atlas>? task = build;
            if (task != null && task.IsCompletedSuccessfully && atlas == null)
            {
                atlas = build.Result;
                ClearFilter();
            }
            IdleTick(tickCount);
            if(paused && recoveringAt>0 && tickCount>=recoveringAt && IsLive && atlas!=null &&
               client.Available && !client.Dead && !client.InCombat && !client.DialogueOpen &&
               state.PendingHandIn==null && state.AwaitingReceipt==0 && state.AwaitingAcceptance==0 &&
               Item is {} saved && JournalHas(saved.Id)==state.Seen)
            {
                recoveringAt=0;
                Control("Resume");
            }
            if (paused)
            {
                return true;
            }
            if (!state.Active)
            {
                if (!native.Running && lease.IsHeld)
                {
                    ReleaseLease();
                }
                return false;
            }
            if (!IsLive || !client.Available)
            {
                Wait("Waiting for the area to load.");
                return true;
            }
            if (client.Dead)
            {
                if (!suspended)
                {
                    client.ReleaseControls();
                    suspended = true;
                }
                Wait("Defeated. Revive to resume from the journal.");
                return true;
            }
            if (suspended)
            {
                suspended = false;
                if(!batch && !client.DialogueOpen)ResetStep();
                arrival = false;
                travelAt = 0L;
            }
            if (atlas == null)
            {
                Wait("Reading game data.");
                return true;
            }
            Entry item = Item;
            if ((object)item == null)
            {
                Pause("The saved leve is no longer in the current game data.");
                return true;
            }
            if(!BeforeQueue(item,tickCount)) StepQueue(item, tickCount);
            return paused || !batch;
        }
        catch (Exception exception)
        {
            host.log.Error(exception, "Sentinel Leves paused during queue processing.");
            if (state.Active || native.Running)
            {
                Pause("Queue paused. Check the game UI and plugin log.");
            }
            else
            {
                next = Environment.TickCount64 + 5000;
                ReleaseLease();
            }
            return true;
        }
    }

    private unsafe static bool Complete(int id)
    {
        FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement* ptr = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement.Instance();
        if (id > 0 && ptr != null && ptr->IsLoaded())
        {
            return ptr->IsComplete(id);
        }
        return false;
    }

    private unsafe static bool GoalReady(int id)
    {
        if (id <= 0)
        {
            return true;
        }
        FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement* ptr = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement.Instance();
        if (!sheets.GetExcelSheet<Lumina.Excel.Sheets.Achievement>().TryGetRow((uint)id, out var row) || row.Name.IsEmpty)
        {
            Pause("Unknown achievement. Check the stop condition.");
            return false;
        }
        if (ptr == null || !ptr->IsLoaded())
        {
            Wait("Open Achievements in game to verify the stop condition.");
            return false;
        }
        return true;
    }

    private unsafe static bool History(ushort id)
    {
        QuestManager* ptr = QuestManager.Instance();
        if (ptr != null)
        {
            return ptr->IsLevequestComplete(id);
        }
        return false;
    }

    private unsafe static bool JournalHas(ushort id)
    {
        QuestManager* ptr = QuestManager.Instance();
        if (ptr == null || id == 0)
        {
            return false;
        }
        Span<LeveWork> leveQuests = ptr->LeveQuests;
        for (int i = 0; i < leveQuests.Length; i++)
        {
            if (leveQuests[i].LeveId == id)
            {
                return true;
            }
        }
        return false;
    }

    private unsafe static string? Blocked(Entry e, bool accepted)
    {
        if (e.Issuer == null || e.Destination == null)
        {
            return "No mapped issuer or destination.";
        }
        if (!e.Fits(player.ClassJob.RowId, player.Level))
        {
            return $"Requires {e.Job} level {e.Level}. Change jobs to continue.";
        }
        if (accepted)
        {
            return null;
        }
        if (!RouteGuards.PermitCost(e.Cost, plan.AllowLarge, e.SupportedLarge))
            return e.Cost == 10 ? (e.SupportedLarge
                ? "Large-scale pickup costs 10 allowances. Review limitations and explicitly allow it in Limits."
                : "Large-scale objective has no safe automatic handler. Pickup disabled to protect 10 allowances.")
                : "The allowance price is unrecognized. Check the live offer manually.";
        if (e.Delivery && !Delivery.Supported(e))
            return "No verified recipient and item pairing. Automatic pickup disabled.";
        if (e.Unlocks.Length != 0 && !e.Unlocks.Any((Unlock u) => QuestManager.IsQuestComplete(u.Id)))
        {
            return "Check unlock · " + string.Join(" or ", e.Unlocks.Select((Unlock u) => u.Name));
        }
        if (e.Category >= 13)
        {
            PlayerState* ptr = PlayerState.Instance();
            if (ptr == null || ptr->GetGrandCompanyRank() < e.Rank)
            {
                return $"Requires Grand Company rank {e.Rank}.";
            }
        }
        if (client.JournalCount >= 16)
        {
            return "No free leve journal slots.";
        }
        if (e.Cost < 1)
        {
            return "Unknown allowance cost.";
        }
        if (client.Allowances - e.Cost < state.Reserve)
        {
            return $"Waiting for {e.Cost} allowances above the reserve.";
        }
        return null;
    }

    private static RunSettings Options(LeveRoute r)
    {
        return new RunSettings(new LeveRoute[1] { r }, Math.Clamp(settings.Difficulty, 0, Math.Max(0, r.MaxDifficulty)), 1, state.Reserve, settings.Fly, settings.UseBossMod ? settings.BossPreset : "", (uint)Math.Max(0, settings.OpenerAction), settings.ManualCombat);
    }

    private static void StepQueue(Entry e, long now)
    {
        if (batch && !native.Running)
        {
            if (native.Completed == 1)
            {
                Advance();
                return;
            }
            batch = false;
            Record(e.Id, RouteOutcome.Interrupted);
            Pause("Field run interrupted. " + native.Status);
            return;
        }
        if (!ReconcileHandIn(e, now)) return;
        bool flag = JournalHas(e.Id);
        if (!flag && state.AwaitingAcceptance != 0)
        {
            if (CanInteract(e, 1, now))
                Wait("Acceptance sent. Waiting for the exact journal entry before continuing.");
            return;
        }
        if (!state.Seen && flag)
        {
            if (!batch && opening) ledger.Begin(e.Id, now);
            state.Accepted(prepared || state.AwaitingAcceptance == e.Id ? e.Cost : 0);
            if (!Persist())
            {
                Pause("Queue checkpoint failed.");
                return;
            }
        }
        if (batch)
        {
            bool flag2 = !state.Seen;
            if (flag2)
            {
                Phase phase = native.Phase;
                bool flag3 = (uint)(phase - 1) <= 1u;
                flag2 = flag3;
            }
            if (flag2)
            {
                string text = Blocked(e, accepted: false);
                if (text != null)
                {
                    Pause(text);
                }
            }
            return;
        }
        if (state.Seen && !flag)
        {
            if (state.PendingHandIn != null)
            {
                Wait("Waiting for the final item deduction.");
                return;
            }
            if ((receipt || state.AwaitingReceipt == e.Id) && History(e.Id))
            {
                if (assisted != null && client.DialogueOpen && client.CloseTurnIn(assisted) != Step.Done)
                {
                    Wait(client.Detail);
                    return;
                }
                Record(e.Id, RouteOutcome.AssistedReward);
                host.signals.Emit(SignalKind.LeveCompleted);
                Advance();
            }
            else
            {
                Record(e.Id, RouteOutcome.MissingReceipt, RoutePart.Reward);
                Pause("Journal entry missing without a verified reward. Review before skipping.");
            }
            return;
        }
        if (!flag)
        {
            if (!GoalReady(plan.Goal))
            {
                return;
            }
            string text2 = plan.StopReason(state.Done, state.Spent, StopLevel(e), Complete(plan.Goal));
            if (text2 != null)
            {
                End(text2);
                return;
            }
            if (!plan.WithinBudget(state.Spent, e.Cost))
            {
                End("The next leve exceeds the spending limit.");
                return;
            }
        }
        if (!flag && (!client.Overworld || (client.InCombat && !opening)))
        {
            Wait("Finish combat and leave the current duty.");
            return;
        }
        string text3 = Blocked(e, flag);
        if (text3 != null)
        {
            if(!flag && Defer(e,text3))return;
            Wait(text3);
        }
        else
        {
            if (e.Delivery && !arrival && state.PendingHandIn == null && state.AwaitingReceipt == 0 &&
                state.HandInsRemaining(e) > 0 && !DeliveryStock(e))
            {
                return;
            }
            if (!lease.TryAcquire())
            {
                Wait("Waiting for other automation to release control.");
                return;
            }
            if (NavigationService.Blocked || !NavigationService.Reserve("Worldwide leves"))
            {
                Wait(NavigationService.Status);
                return;
            }
            if (!client.Overworld && !flag)
            {
                Wait("Leave the current duty before starting.");
                return;
            }
            object obj = assisted;
            if (obj == null)
            {
                obj = e.Route ?? e.FieldRoute ?? new LeveRoute(e.Id, e.Title, 0u, e.Issuer.Point, e.ObjectivePoint ?? e.Issuer.Point, e.Destination.Point, e.MarkedEnemies)
                {
                    Category = e.Category,
                    MaxDifficulty = 0
                };
                assisted = (LeveRoute?)obj;
            }
            LeveRoute leveRoute = (LeveRoute)obj;
            if (!prepared)
            {
                if (!client.Prepare(Options(leveRoute), out string hint))
                {
                    Wait(hint);
                    return;
                }
                prepared = true;
            }
            if (e.Route != null)
            {
                if (client.Territory != leveRoute.Pickup.Territory)
                {
                    Travel(leveRoute.Pickup, now);
                    return;
                }
                if (!flag && (client.InCombat || client.DialogueOpen))
                {
                    Wait("Finish combat and close unrelated windows.");
                    return;
                }
                Run("Starting field route.");
                dispatch = true;
                try
                {
                    host.Start(Options(leveRoute));
                }
                finally
                {
                    dispatch = false;
                }
                batch = native.Running;
                if (!batch)
                {
                    Pause(native.Status);
                }
            }
            else
            {
                Assist(e, leveRoute, now);
            }
        }
    }

    private static void Advance()
    {
        if (lease.IsHeld)
        {
            client.ReleaseControls();
        }
        if(Item is {} completed)Completed(completed);
        state.Finish();
        ResetStep();
        if(state.Leveling)
        {
            GiveWay();
            if(state.LimitReason(Now,Balance()) is {} stop){End(stop);return;}
            PickNext(false);
            return;
        }
        if (!state.Active)
        {
            End($"Queue complete · {state.Done} rewards verified.");
        }
        else if (!Persist())
        {
            Pause("Save failed after reward.");
        }
        else
        {
            Run("Reward verified. Checking next leve.");
        }
    }

    private unsafe static bool MatchingReceipt(Entry e)
    {
        AddonJournalResult* ptr = (AddonJournalResult*)client.Ready("JournalResult");
        if (ptr != null)
        {
            if (ptr->AtkTextNode250 == null || !GameClient.Same(GameClient.Text(&ptr->AtkTextNode250->NodeText), e.Title))
            {
                if (ptr->AtkTextNode258 != null)
                {
                    return GameClient.Same(GameClient.Text(&ptr->AtkTextNode258->NodeText), e.Title);
                }
                return false;
            }
            return true;
        }
        return false;
    }

    private static void Assist(Entry e, LeveRoute route, long now)
    {
        Journal journal = client.ReadJournal(e.Id);
        if (e.Delivery && journal != Journal.Missing && client.DialogueOpen &&
            Delivery.VerifyResume(e, client, objects))
        {
            arrival = true;
            closed = true;
        }
        if (assistingCombat && journal != Journal.Active)
        {
            client.ReleaseControls(keepResultPrompt: true);
            assistingCombat = false;
        }
        if (journal == Journal.Missing)
        {
            if (state.Seen || state.AwaitingAcceptance != 0 || state.AwaitingReceipt != 0)
            {
                Wait("Waiting for the selected journal state to settle.");
                return;
            }
            if (!opening)
            {
                if (!Travel(route.Pickup, now))
                {
                    return;
                }
                opening = true;
            }
            if (!CanInteract(e, 1, now)) return;
            if(closingUnavailable)
            {
                var close=client.ClosePickup(route);
                if(close==Step.Blocked){Pause(client.Detail);return;}
                if(close!=Step.Done){Wait(client.Detail);return;}
                opening=closingUnavailable=false;
                if(!Defer(e,"current offer rotation") && !FindAlternative(e,null,"Unavailable in this rotation"))
                    Pause("No further eligible offers. Check the current rotation or skip this entry.");
                return;
            }
            var accepted = client.Accept(route);
            if (accepted == Step.Done)
            {
                state.AwaitingAcceptance = e.Id;
                waitSince = now;
                if (!Persist()) Pause("Could not save the acceptance request. Check the journal.");
                else Wait("Waiting for the selected journal entry.");
            }
            else if (accepted == Step.Blocked) Pause(client.Detail);
            else
            {
                bool absent=client.Detail=="The selected levequest category is empty." ||
                    client.Detail=="The levemete is not currently offering "+route.Name+".";
                if((state.Leveling || plan.Defer) && absent && client.Offered(route) is {} offered &&
                    !offered.Any(title=>GameClient.Same(title,route.Name)))
                {
                    if(absentSince==0)absentSince=now;
                    if(now-absentSince>=2000)closingUnavailable=true;
                }
                else absentSince=0;
                Wait(client.Detail + " If unavailable, check the category and current rotation.");
            }
            return;
        }
        if (MatchingReceipt(e) || client.VisibleReward([route]) == e.Id)
        {
            if (!CanInteract(e, 3, now)) return;
            if (state.PendingHandIn != null)
            {
                Wait("Checking the delivery before collecting the reward.");
                return;
            }
            if (state.AwaitingReceipt == e.Id)
            {
                Wait("Waiting for the previous reward window to clear.");
                return;
            }
            var claimed = client.Claim(route);
            if (claimed == Step.Done && client.RewardObserved(e.Id))
            {
                receipt = true;
                state.AwaitingReceipt = e.Id;
                if (!Persist()) Pause("Could not save the reward request. Recheck the journal.");
                else Wait("Matching reward. Waiting for journal removal and completion.");
            }
            else if (claimed == Step.Blocked) Pause(client.Detail);
            else Wait(client.Detail);
            return;
        }
        if (opening && !closed)
        {
            if (client.ClosePickup(route) != Step.Done)
            {
                Wait(client.Detail);
                return;
            }
            closed = true;
        }
        if (e.Delivery)
        {
            if (!arrival)
            {
                if (!Travel(route.TurnIn, now))
                {
                    return;
                }
                arrival = true;
            }
            if (!CanInteract(e, 2, now)) return;
            if (Delivery.Tick(e, client, objects, state, () =>
                {
                    // A new hand-in invalidates any previous intermediate reward.
                    receipt = false;
                    state.AwaitingReceipt = 0;
                    return Persist();
                }, out string status))
            {
                Run(status);
            }
            else if (!string.IsNullOrWhiteSpace(status))
            {
                Wait(status);
            }
            else
            {
                Wait("Deliver to " + e.Destination.Npc + " and complete the reward dialogue.");
            }
            return;
        }
        switch (journal)
        {
        case Journal.Accepted:
            if (!initiating)
            {
                if (!Travel(route.Start, now))
                {
                    break;
                }
                initiating = true;
            }
            client.Initiate(route, 0);
            Wait(client.Detail);
            break;
        case Journal.Active:
        {
            if (e.FieldRoute != null)
            {
                var options = Options(route);
                if (!client.SameCharacter || client.Territory != route.Start.Territory)
                {
                    Pause("Wrong character or territory for the selected field objective.");
                    break;
                }
                if (client.PlayerActive(options))
                {
                    client.YieldControl();
                    Wait("Yielding to manual control.");
                    break;
                }
                assistingCombat = true;
                if (client.Fight(route, options) == Step.Blocked) Pause(client.Detail);
                else Wait(client.Detail);
                break;
            }
            if (PartialCombat.MayEngage(plan.AssistPartial, settings.ManualCombat, e.Id,
                route.Id, client.Territory, route.Start.Territory, e.MarkedEnemies.Length))
            {
                // ReadJournal already matched the active director. Only fight
                // the selected row's nearby enemies, never patrol for a spawn.
                assistingCombat = true;
                var result = client.AssistMarked(route, Options(route));
                if (result == Step.Blocked)
                {
                    Record(e.Id, RouteOutcome.Retry, RoutePart.Objective);
                    Pause(client.Detail);
                }
                else Wait(client.Detail);
                break;
            }
            client.CloseActiveJournal(route);
            uint category = e.Category;
            if (category - 2 <= 1)
            {
                if (Fieldcraft.Tick(e, sheets.GameData, objects, client, settings.Fly, out string status2))
                {
                    Run(status2);
                    break;
                }
                if (!string.IsNullOrWhiteSpace(status2))
                {
                    Wait(status2);
                    break;
                }
            }
            Wait(e.Task + " · Complete the marked objective manually.");
            break;
        }
        default:
            Wait("Checking the selected journal entry.");
            break;
        case Journal.Changed:
            if (!settled)
            {
                var action = client.SettleResult(route, true);
                if (action != Step.Done)
                {
                    if (action == Step.Blocked) Pause(client.Detail);
                    else Wait(client.Detail);
                    break;
                }
                settled = true;
            }
            if (!arrival)
            {
                if (client.DialogueOpen)
                {
                    Wait("Resolve the return prompt.");
                    break;
                }
                if (!Travel(route.TurnIn, now))
                {
                    break;
                }
                arrival = true;
            }
            if (!CanInteract(e, 3, now)) break;
            if (state.AwaitingReceipt == e.Id)
            {
                Wait("Waiting for reward acknowledgement.");
                break;
            }
            var rewardResult = client.Claim(route);
            if (rewardResult == Step.Done && client.RewardObserved(e.Id))
            {
                receipt = true;
                state.AwaitingReceipt = e.Id;
                if (!Persist()) Pause("Failed to save the reward request.");
                else Wait("Waiting for reward acknowledgement.");
            }
            else if (rewardResult == Step.Blocked) Pause(client.Detail);
            else Wait(client.Detail);
            break;
        }
    }
}
