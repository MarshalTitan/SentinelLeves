using System;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Player;
using SentinelCore.UI;
using SentinelCore.Ipc;

namespace SentinelLeves;

public static partial class World
{
    private static int filterStock,recipientFilter,addRuns=1,allTarget=100,presetKind;
    private static bool starsOnly;
    private static string goalQuery="";
    private static string[]? recipients;
    private static readonly string[] acquisitionModes={"Automatic","Gather First","Purchase First","Craft First",
        "Lowest Cost","Fastest Completion","Self-Sufficient","Custom"};
    private static readonly string[] stockFilters={"All stock","Ready to deliver","Missing products","Craftable from carried ingredients","Triple deliveries","Fisher","Six hand-ins"};
    private static readonly string[] sections={"Browser","Queue","Limits & presets","Coverage","Efficiency","Job Leveling","Materials","Allowances","Goals","History","Tracker"};
    private static readonly string[] presets={"Maximum gil","Maximum experience","Achievement farming","Allowance overflow","Crafting leveling","Gathering leveling","Fishing deliveries","Ready to deliver","Owned materials","No gil spending","Full production","Custom queue"};
    private static bool Editing=>!state.Active && !native.Running && state.BatchId.Length==0;
    private static void Fit(string text)
    {
        if(ImGui.GetItemRectMax().X+ImGui.CalcTextSize(text).X+Size*2 < ImGui.GetWindowPos().X+ImGui.GetWindowWidth())Row();
    }
    private static void NavigationTabs()
    {
        for(int i=0;i<sections.Length;i++)
        {
            string name=i==1 ? $"Queue ({plan.Items.Count})":sections[i];
            if(i>0)Fit(name);
            if(tab==i)ImGui.PushStyleColor(ImGuiCol.Button,ImGui.GetStyle().Colors[(int)ImGuiCol.ButtonActive]);
            bool clicked=ImGui.Button(name+"##leves-tab");
            if(tab==i)ImGui.PopStyleColor();
            if(clicked)tab=i;
        }
        ImGui.Separator();
    }

    private static void SessionHeader()
    {
        if(state.SessionStart>0)
        {
            long gil=Balance();
            string net=gil>=0 && state.GilAtStart>=0 ? $"{gil-state.GilAtStart:+#,0;-#,0;0} gil":"balance unknown";
            if(state.EndTime>0)
            {
                net=state.NetAtEnd==long.MinValue?"balance unknown":$"{state.NetAtEnd:+#,0;-#,0;0} gil";
                Label($"Last session · {(state.EndTime-state.SessionStart)/60d:N1} minutes · {state.ItemsSubmitted} items delivered");
            }
            Label($"{state.AcceptedCount} accepted · {state.Done} verified · {state.Deliveries} deliveries · {state.Spent} allowances · {net} since start");
            if(state.BatchId!="")
            {
                Label($"Workshop · {state.OrderState} · {state.OrderDone}/{state.OrderTotal} · {state.OrderMessage}");
                if(ImGui.SmallButton("Cancel this production order"))
                {OrderControl("Cancel");if(state.Active)Pause("Review Workshop before continuing.");Persist();}
                if(paused && ImGui.SmallButton("Recheck receipt")){OrderControl("Status");Persist();}
            }
        }
        if(state.Armed){Label("Recurring workflow armed.");if(ImGui.SmallButton("Disarm")){state.Armed=false;Persist();}}
    }

    private static bool StockReady(Entry e)=>e.Delivery && e.Materials.Length>0 && e.Materials.All(i=>
        FinalStock(i)>=i.Count*(plan.AllDeliveries?1+e.Repeats:1));
    private static bool MoreSearch(Entry e)=>e.Destination?.Npc.Contains(query,StringComparison.OrdinalIgnoreCase)==true ||
        e.Issuer?.Point.NpcId.ToString()==query || e.Destination?.Point.NpcId.ToString()==query ||
        e.Materials.Any(i=>i.Id.ToString()==query || i.Name.Contains(query,StringComparison.OrdinalIgnoreCase));
    private static bool ExtraMatch(Entry e)
    {
        if(starsOnly && !state.Stars.Contains(e.Id))return false;
        if(recipientFilter>0 && recipients!=null && e.Destination?.Npc!=recipients[recipientFilter])return false;
        return filterStock switch {
            1=>StockReady(e), 2=>e.Delivery && !StockReady(e), 3=>e.Trade && CanCraftFromBags(e),
            4=>e.Repeats==2,5=>e.Category==4,6=>e.Repeats==5,_=>true};
    }
    private static bool CanCraftFromBags(Entry e)
    {
        var used=new Dictionary<uint,int>();
        bool Make(uint id,int count,HashSet<uint> stack)
        {
            if(count<=0)return true;
            if(stack.Count>=12 || !stack.Add(id))return false;
            var formula=FormulaFor(id,Expedition.JobOf(e));
            if(formula==null || knownJobs.GetValueOrDefault(formula.Job).Level<formula.Level)return false;
            int runs=Expedition.YieldOperations(count,0,formula.Yield);
            foreach(var part in formula.Parts)
            {
                if(!balances.TryGetValue(part.Id,out var bag))balances[part.Id]=bag=Count(part.Id);
                if(bag.Nq<0)return false;
                int need=checked(part.Amount*runs);
                int have=Math.Max(0,bag.Nq+(plan.PreserveHq?0:bag.Hq)-used.GetValueOrDefault(part.Id)-reservedFinal.GetValueOrDefault(part.Id));
                used[part.Id]=used.GetValueOrDefault(part.Id)+Math.Min(have,need);
                if(need>have && !Make(part.Id,need-have,stack))return false;
            }
            stack.Remove(id);return true;
        }
        return e.Materials.Length>0 && e.Materials.All(i=>Make(i.Id,i.Count*(plan.AllDeliveries?1+e.Repeats:1)-FinalStock(i),new()));
    }

    private static void MoreFilters()
    {
        RefreshJobs();
        recipients??=new[]{"All recipients"}.Concat(atlas!.Rows.Values.Select(x=>x.Destination?.Npc).OfType<string>().Distinct().Order()).ToArray();
        if(ObsidianStyle.Checkbox("Favourites only",ref starsOnly) |
            ImGui.Combo("Recipient",ref recipientFilter,recipients,recipients.Length) |
            ImGui.Combo("Delivery stock",ref filterStock,stockFilters,stockFilters.Length))ClearFilter();
    }

    private static void DetailsExtra(Entry e)
    {
        if(ImGui.SmallButton(state.Stars.Contains(e.Id)?"Remove favourite":"Add favourite"))
        {if(!state.Stars.Add(e.Id))state.Stars.Remove(e.Id);Persist();ClearFilter();}
        ImGui.BeginDisabled(!Editing);
        Number("Repetitions",ref addRuns,250);addRuns=Math.Max(1,addRuns);
        if(ImGui.Button($"Queue {addRuns} × {e.Title}##repeat"))Append(string.Join(",",Enumerable.Repeat(e.Id,addRuns)));
        ImGui.EndDisabled();
        if(e.Delivery)Label($"{1+e.Repeats} possible hand-ins per acceptance · {e.Cost*addRuns} allowances before journal credit");
    }

    private static List<ushort> ReadyQueue(IEnumerable<ushort> ids)
    {
        var left=new Dictionary<uint,int>();
        var ready=new List<ushort>();
        foreach(ushort id in ids)
        {
            var e=atlas!.Rows[id];
            if(!e.Delivery || !e.Prepared || !UnlockReady(e))continue;
            int n=plan.AllDeliveries?e.Repeats+1:1;
            foreach(var i in e.Materials)if(!left.ContainsKey(i.Id))left[i.Id]=FinalStock(i);
            if(e.Materials.Any(i=>left[i.Id]<i.Count*n))continue;
            foreach(var i in e.Materials)left[i.Id]-=i.Count*n;
            ready.Add(id);
        }
        return ready;
    }

    private static void QueueToolbar()
    {
        QueuePolicies();
        ImGui.BeginDisabled(!Editing || plan.Items.Count==0);
        if(ImGui.Button("Start Full Automation"))requestedStart="Full";
        Fit("Start Available Leves");
        if(ImGui.Button("Start Available Leves"))requestedStart="Ready";
        if(ImGui.Button("Prepare Entire Queue"))requestedStart="PrepareAll";
        Fit("Optimize Queue");
        if(ImGui.Button("Optimize Queue"))
        {
            RefreshJobs(true);
            plan.Items=plan.Items.Select(id=>atlas!.Rows[id]).OrderByDescending(x=>JournalHas(x.Id))
                .ThenByDescending(StockReady).ThenByDescending(x=>x.Issuer?.Point.Territory==client.Territory)
                .ThenBy(x=>x.Issuer?.Point.NpcId).ThenBy(x=>x.Destination?.Point.NpcId).ThenBy(x=>x.Materials.FirstOrDefault()?.Id)
                .Select(x=>x.Id).ToList();
            review=null;Persist();
        }
        Fit("Save Queue Preset");if(ImGui.Button("Save Queue Preset"))tab=2;
        ImGui.EndDisabled();
        if(ImGui.Button("Review materials")){tab=6;previewRequested=true;}
        Label("Available runs reserve each carried unit once. Full automation uses the permissions under Materials.");
        if(state.Active && state.Leveling && ImGui.SmallButton("Recalculate after safe handoff"))recalc=true;
    }

    private static void Policies()
    {
        bool changed=ObsidianStyle.Checkbox("Allow saved gearset changes",ref plan.AutoEquip);
        changed|=ObsidianStyle.Checkbox("Use highest item-level complete saved crafting set",ref plan.BetterSet);
        changed|=ObsidianStyle.Checkbox("Automatic Gear Upgrades · designated crafting sets only",ref plan.UpgradeGear);
        if(plan.UpgradeGear)
        {
            Label("Use only unmodified upgrades from the Armoury Chest. After verification update the designated set. Use 0 to exclude a job. No gear purchases or discards.");
            for(int j=8;j<=15;j++)changed|=Number(Expedition.Code(j)+" upgrade set",ref plan.UpgradeSets[j],100);
            if(upgradeMessage.Length>0)Label(upgradeMessage);
        }
        changed|=ObsidianStyle.Checkbox("Require HQ delivery where possible",ref plan.RequireHq);
        if(plan.RequireHq)plan.PreserveHq=false;
        changed|=ObsidianStyle.Checkbox("Protect HQ stock and deliver NQ only",ref plan.PreserveHq);
        if(plan.PreserveHq)plan.RequireHq=false;
        changed|=ObsidianStyle.Checkbox("Prefer HQ and permit NQ fallback",ref plan.PreferHq);
        changed|=ObsidianStyle.Checkbox("Include every extra hand-in",ref plan.AllDeliveries);
        changed|=ObsidianStyle.Checkbox("Retrieve eligible storage",ref plan.Storage);
        changed|=ObsidianStyle.Checkbox("Gather missing ingredients",ref plan.Gather);
        changed|=ObsidianStyle.Checkbox("Permit configured monster farming",ref plan.Hunt);
        changed|=ImGui.Combo("Workshop acquisition",ref plan.Acquisition,acquisitionModes,acquisitionModes.Length);
        changed|=ObsidianStyle.Checkbox("Permit configured vendors",ref plan.Buy);
        int mode=RouteLedger.MaterialMode(plan.Mode,plan.Acquisition);
        Label($"Linked orders use {acquisitionModes[mode]}. Workshop → Material vendors controls automatic NPC spending.");
        if(mode==6)Label("Self-Sufficient blocks purchases even when vendors are enabled.");
        changed|=ObsidianStyle.Checkbox("Group consecutive delivery products",ref plan.PrepareAll);
        changed|=Number("Maximum batch runs",ref plan.BatchSize,250);
        changed|=Number("Maximum session gil",ref plan.MaxGil,999999999);
        changed|=Number("Minimum gil balance",ref plan.MinGil,999999999);
        changed|=ObsidianStyle.Checkbox("Allow leve teleports",ref plan.Teleport);
        changed|=Number("Maximum teleport fare",ref plan.Fare,99999);
        Label("Zero session gil blocks Workshop spending. Leves teleports still require permission and use the fare limit. Enable Leves production in Workshop → Plugins. Workshop permissions also apply.");
        if(changed){plan.Normalize();nextRanking=0;review=null;Persist();}
    }

    private static void MaterialsPage()
    {
        RefreshJobs();
        var n=Needs(false);
        Label($"{n.Runs} entries · {n.Allowances} allowances · {n.HandIns} deliveries · {n.Ready} stocked repetitions");
        if(ImGui.Button("Recalculate Requirements"))previewRequested=true;
        Fit("Workshop");if(ImGui.Button("Workshop"))OpenProduction();
        ImGui.BeginDisabled(!Editing);
        if(ImGui.CollapsingHeader("Acquisition, HQ, jobs and spending"))Policies();
        ImGui.BeginDisabled(n.Items.Length==0);
        if(ImGui.Button("Craft Missing Items"))requestedStart="Prepare";
        Fit("Gather Missing Materials");
        if(ImGui.Button("Gather Missing Materials")){plan.Gather=true;requestedStart="Prepare";}
        if(ImGui.Button("Retrieve From Storage")){plan.Storage=true;requestedStart="Prepare";}
        Fit("Purchase Missing Materials");
        ImGui.BeginDisabled(!RouteLedger.MayBuy(plan.Buy,plan.MaxGil,plan.Mode,plan.Acquisition));
        if(ImGui.Button("Purchase Missing Materials"))requestedStart="Prepare";
        ImGui.EndDisabled();ImGui.EndDisabled();ImGui.EndDisabled();
        Label("These actions start preparation with the selected permissions. Check observed storage before gathering.");
        if(review is {} r)
        {
            if(ImGui.SmallButton("Refresh Exchange costs"))
                foreach(var part in r.Materials.Where(p=>p.Short>0).Take(32))CheckPrices(part.Item);
            Label("Gil estimates use verified bundle sizes where available. Price lookup never purchases or travels.");
            Label(r.Message);
            Label($"Workshop estimate · {r.Crafts} crafts · {r.Seconds/60d:0.#} min · "+(r.Cost>=0?$"{r.Cost:N0} gil":"cost unknown"));
            if(ImGui.CollapsingHeader("Workshop inputs and reservations"))
                foreach(var part in r.Materials)
                {
                    Label($"{NameOf(part.Item)} · {part.Required} required · {part.Held} held · {(part.Stored<0?"?":part.Stored)} last seen · {part.Reserved} reserved · {part.Short} missing · {part.Route}");
                    if(part.Short<=0)continue;
                    if(prices.TryGetValue(part.Item,out var row) && Environment.TickCount64-row.CheckedAt<=60000 &&
                        RouteLedger.VendorEstimate(part.Short,0,0,row.Offers) is {} total)
                        Label($"Estimated NPC cost · {total:N0} gil before travel");
                    if(ImGui.SmallButton("Find vendors##missing"+part.Item))TryOpen(Production.VendorSearch,part.Item);
                }
        }
        foreach(var demand in n.Items)
        {
            var i=atlas!.Rows[demand.Leve].Materials.First(x=>x.Id==demand.Item);
            int held=FinalStock(i);
            var (nq,hq)=balances[i.Id];
            icons.Draw(GameIconKind.Item,i.Id,new Vector2(Size*1.3f));Row();
            if(ImGui.TreeNode($"{i.Name} · {Math.Max(0,held)}/{demand.Quantity} available##product{i.Id}"))
            {
                try
                {
                    Label($"NQ {nq} · HQ {hq} · reserved {reservedFinal.GetValueOrDefault(i.Id)} · short {Math.Max(0,demand.Quantity-held)}");
                    Label(Storage(i.Id));
                    if(ImGui.SmallButton("Find in Atlas"))TryOpen(Production.AtlasLookup,i.Id);
                    Fit("Inventory");if(ImGui.SmallButton("Inventory"))TryOpen(Production.InventoryLookup,i.Id);
                    Tree(i.Id,Math.Max(0,demand.Quantity-held),Expedition.JobOf(atlas.Rows[demand.Leve]),new(),new());
                }finally{ImGui.TreePop();}
            }
        }
    }

    private static string NameOf(uint id)=>sheets.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault(id)?.Name.ExtractText()??$"Item {id}";
    private static void TryOpen(string key,uint id)
    {
        try{if(host.plugin.GetIpcSubscriber<uint,bool>(key).InvokeFunc(id))return;}catch{}
        message="Integration unavailable. Check the owning plugin.";
    }
    private static void OpenProduction()
    {
        try{var service=host.plugin.InstalledPlugins.FirstOrDefault(x=>x.InternalName=="SentinelWorkshop" && x.IsLoaded);if(service?.HasMainUi==true){service.OpenMainUi();return;}}catch{}
        message="Enable Sentinel Workshop.";
    }
    private static void Tree(uint item,int count,int job,HashSet<uint> parents,Dictionary<uint,int> left)
    {
        if(count<=0 || parents.Count>=12 || !parents.Add(item))return;
        try
        {
            var f=FormulaFor(item,job);
            if(f==null){Label("Check gathering, storage or a vendor.");return;}
            int crafts=Expedition.YieldOperations(count,0,f.Yield);
            Label($"{Expedition.Code(f.Job)} Lv. {f.Level} · {crafts} × yield {f.Yield} · recipe #{f.Id}");
            foreach(var part in f.Parts)
            {
                var (nq,hq)=Count(part.Id);
                int held=left.GetValueOrDefault(part.Id,Math.Max(0,nq+(plan.PreserveHq?0:hq)-reservedFinal.GetValueOrDefault(part.Id)));
                int need=part.Amount*crafts;
                left[part.Id]=Math.Max(0,held-need);
                if(ImGui.TreeNode($"{NameOf(part.Id)} · {Math.Min(need,held)}/{need}##mat{part.Id}"))
                {
                    try
                    {
                        if(ImGui.SmallButton("Find vendors"))TryOpen(Production.VendorSearch,part.Id);
                        Tree(part.Id,need-held,job,parents,left);
                    }
                    finally{ImGui.TreePop();}
                }
            }
        }finally{parents.Remove(item);}
    }
}
