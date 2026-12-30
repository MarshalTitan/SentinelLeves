using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using ObsidianStyle = SentinelCore.UI.ObsidianStyle;

namespace SentinelLeves;

public static partial class World
{
    private static long inventoryRead, reservationsRead;
    private static bool reservesValid=true;
    private sealed record Remote(uint Item,string Location,long Nq,long Hq,bool Cached,long ObservedUnix);

    private static bool ReadReservations(bool force)
    {
        if(state.BatchId.Length!=0)return true;
        if(!force && Environment.TickCount64<reservationsRead)return reservesValid;
        reservationsRead=Environment.TickCount64+2000;
        reservesValid=false;
        try
        {
            var source=host.plugin.GetIpcSubscriber<string>("Sentinel.SentinelWorkshop.Reserved.v1");
            if(!source.HasFunction)return reservesValid=reservedFinal.Count==0;
            string raw=source.InvokeFunc();
            if(raw.Length is <2 or >512000)return false;
            if(JsonSerializer.Deserialize<Dictionary<uint,int>>(raw) is not {} values ||
                values.Any(x=>x.Value<0))return false;
            reservedFinal.Clear();
            foreach(var (id,q) in values)reservedFinal[id]=q;
            return reservesValid=true;
        }
        catch{return false;}
    }

    private static void RefreshStock(bool force=false)
    {
        if(!IsLive)return;
        ReadReservations(force);
        if(!force && Environment.TickCount64<inventoryRead)return;
        inventoryRead=Environment.TickCount64+15000;
        observedStock.Clear();
        if(!plan.Storage)return;
        try
        {
            var source=host.plugin.GetIpcSubscriber<string>("Sentinel.SentinelInventory.QualityStock.v1");
            if(!source.HasFunction)return;
            string raw=source.InvokeFunc();
            if(raw.Length is <2 or >4000000)return;
            foreach(var item in JsonSerializer.Deserialize<Remote[]>(raw)??[])
            {
                if(item==null || item.Item<=19 || item.ObservedUnix<=0 || item.Nq is <0 or >999999 ||
                    item.Hq is <0 or >999999 || item.Location==null ||
                    !item.Location.Contains("saddlebag",StringComparison.OrdinalIgnoreCase) &&
                    !(item.Location.StartsWith("Retainer ",StringComparison.Ordinal)&&item.Location.Contains(" · bag ")))continue;
                long n=plan.RequireHq?item.Hq:plan.PreserveHq?item.Nq:item.Hq+item.Nq;
                observedStock[item.Item]=(int)Math.Min(999999,observedStock.GetValueOrDefault(item.Item)+n);
            }
        }
        catch{observedStock.Clear();}
    }

    private static readonly string[] sorting={"Saved order","Nearby recipients and shared products","Craftable from bags","XP per minute","Gil per minute","Achievement progress","Shortest known time"};
    private static List<ushort> Sorted(IEnumerable<ushort> ids)
    {
        double Time(Entry x)=>ledger.Duration(x.Id)>0 ? ledger.Duration(x.Id) : double.PositiveInfinity;
        double Rank(Entry x)=>plan.QueueSort switch
        {
            2=>CanCraftFromBags(x)?1:0,
            3=>x.Xp*(plan.AllDeliveries?1+x.Repeats:1)/Time(x),
            4=>x.Gil*(plan.AllDeliveries?1+x.Repeats:1)/Time(x),
            5=>x.Goals.Contains((uint)plan.Goal)?History(x.Id)?1:2:0,
            6=>-Time(x),
            _=>x.Issuer?.Point.Territory==client.Territory?1:0
        };
        return ids.Select(id=>atlas!.Rows[id]).OrderByDescending(e=>JournalHas(e.Id)).ThenByDescending(Rank)
            .ThenBy(x=>x.Issuer?.Point.NpcId).ThenBy(x=>x.Destination?.Point.NpcId)
            .ThenBy(x=>x.Materials.FirstOrDefault()?.Id).Select(x=>x.Id).ToList();
    }

    private static void QueuePolicies()
    {
        ImGui.BeginDisabled(!Editing);
        bool edit=ImGui.Combo("Order at start",ref plan.QueueSort,sorting,sorting.Length);
        edit|=ObsidianStyle.Checkbox("Ready deliveries first",ref plan.ReadyFirst);
        edit|=ObsidianStyle.Checkbox("Carried deliveries only",ref plan.StockOnly);
        edit|=ObsidianStyle.Checkbox("Defer unavailable entries and return later",ref plan.Defer);
        if(edit)Persist();
        ImGui.EndDisabled();
    }

    private static bool Defer(Entry row,string reason)
    {
        if(state.Leveling || state.PrepareOnly || !plan.Defer || state.Seen || JournalHas(row.Id) ||
           state.BatchId.Length!=0 || opening || arrival || state.AwaitingAcceptance!=0 ||
           state.AwaitingReceipt!=0 || state.PendingHandIn!=null || client.DialogueOpen ||
           state.Deferred>=state.Queue.Count-state.Index-1)return false;
        state.Queue.RemoveAt(state.Index);
        state.Queue.Add(row.Id);
        state.Deferred++;
        GiveWay();ResetStep();
        if(!Persist())Pause("Could not checkpoint the deferred leve.");
        else Wait($"Deferred {row.Title} · {reason}");
        return true;
    }
}
