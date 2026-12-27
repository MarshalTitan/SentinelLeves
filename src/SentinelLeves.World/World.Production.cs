using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using SentinelCore;
using SentinelCore.Ipc;

namespace SentinelLeves;

public static partial class World
{
    private static long pollAt, productionAt, calendarAt;
    private static BatchReply? review;
    private static bool recalc, retryOrder, previewRequested;
    private static string requestedStart="";
    private static readonly Dictionary<uint,int> reservedFinal=new();

    private static void ResetProduction()
    {
        ClearUpgrade();
        reservationsRead=inventoryRead=0;reservesValid=true;
        knownJobs.Clear();balances.Clear();observedStock.Clear();reservedFinal.Clear();
        lastGear=changes=0;
        available=Array.Empty<Estimate>();review=null;
        selectionAt=nextChange=nextRanking=refreshed=recoveringAt=productionAt=pollAt=calendarAt=0;
        requestedStart=blocker="";
        recalc=retryOrder=previewRequested=false;
        query=rewards=preset=goalQuery="";
        liveUntil=goalRefresh=0;lastLive=newName=goalCounter="";recipientFilter=filterStock=0;starsOnly=false;
    }
    private static int FinalStock(Ingredient i)
    {
        var stock=EligibleStock(i);
        return stock<0 ? -1 : Math.Max(0,stock-reservedFinal.GetValueOrDefault(i.Id));
    }
    private static IReadOnlyList<Entry> RequiredRows(bool window,int windowCap=250)
    {
        var list=new List<Entry>();
        if(atlas==null)return list;
        int remaining=client.Allowances-state.Reserve;
        if(state.FutureReady)remaining=100-state.Reserve;
        int budget=plan.Spend>0 ? plan.Spend-(state.Active?state.Spent:0) : int.MaxValue;
        int limit=state.Leveling && state.Active ? 1 : Math.Min(state.WholeQueue && state.PrepareOnly ? 250:plan.BatchSize,windowCap);
        var taken=new HashSet<ushort>();
        foreach(ushort id in state.Active?state.Queue.Skip(state.Index):plan.Items)
        {
            if(!atlas.Rows.TryGetValue(id,out var row))continue;
            if(window)
            {
                if(!row.Delivery || !RouteGuards.PermitCost(row.Cost,plan.AllowLarge,row.SupportedLarge) || list.Count>=limit)break;
                if(!row.Prepared && row.Cost!=10)break;
                if(plan.Limit>0 && list.Count+(state.Active?state.Done:0)>=plan.Limit)break;
                if(plan.Daily>0 && list.Count+state.CompletedDay>=plan.Daily ||
                   plan.Weekly>0 && list.Count+state.CompletedWeek>=plan.Weekly)break;
                if(!taken.Add(id) || !JournalHas(id))
                {
                    remaining-=row.Cost;budget-=row.Cost;
                    if(remaining<0 || budget<0)break;
                }
                if(list.Count>0 && ((!plan.PrepareAll && !state.PrepareOnly) ||
                    plan.Level!=0 || plan.Goal!=0 || !UnlockReady(row)))break;
            }
            list.Add(row);
        }
        return list;
    }

    private static BatchPlan Needs(bool window)
    {
        var rows=RequiredRows(window);
        int remaining=state.Active && Item is {} e ? state.HandInsRemaining(e) : -1;
        return Expedition.Calculate(rows,plan,FinalStock,remaining,JournalHas);
    }

    private static unsafe bool UnlockReady(Entry row) => (row.Unlocks.Length==0 ||
        row.Unlocks.Any(u=>FFXIVClientStructs.FFXIV.Client.Game.QuestManager.IsQuestComplete(u.Id))) &&
        (Expedition.JobOf(row)==0 || knownJobs.GetValueOrDefault(Expedition.JobOf(row)).Level>=row.Level);

    private static BatchReply? BatchCall(string verb,IEnumerable<Demand>? items=null)
    {
        if(!IsLive)return null;
        try
        {
            var gate=host.plugin.GetIpcSubscriber<string,string>("Sentinel.SentinelWorkshop.LeveBatch.v1");
            if(!gate.HasFunction)return null;
            string key=verb=="Preview" ? Guid.NewGuid().ToString("D") : state.BatchId;
            if(!Guid.TryParseExact(key,"D",out _))return null;
            int budget=(int)Math.Max(0,plan.MaxGil-state.SpentGil);
            var json=JsonSerializer.Serialize(new {
                Action=verb, Id=key, Character=owner, Items=items??state.Requested,
                plan.Teleport,plan.Fare,plan.RequireHq,plan.PreferHq,plan.PreserveHq,plan.Gather,plan.Storage,plan.Hunt,
                Acquisition=RouteLedger.MaterialMode(plan.Mode,plan.Acquisition),
                Buy=RouteLedger.MayBuy(plan.Buy,budget,plan.Mode,plan.Acquisition), MaxGil=budget, plan.MinGil,
                Job=state.Active && state.Leveling ? state.Job:0, Target=state.Active && state.Leveling ? state.Target:0
            });
            string raw=gate.InvokeFunc(json);
            if(string.IsNullOrEmpty(raw) || raw.Length>256000)return null;
            var result=JsonSerializer.Deserialize<BatchReply>(raw,State.Json);
            if(result==null || !string.Equals(result.Id,key,StringComparison.OrdinalIgnoreCase) ||
               result.Spent<0 || result.Total<0 || result.Done<0 || result.Materials==null)return null;
            if(verb=="Preview" && result.State=="Preview")
            {
                reservesValid=true;reservationsRead=Environment.TickCount64+2000;
                reservedFinal.Clear();
                foreach(var item in result.Reserved)reservedFinal[item.Item]=Math.Max(0,item.Quantity);
                foreach(var part in result.Materials)
                    if(part.Stored>=0)observedStock[part.Item]=part.Stored;
            }
            return result;
        }
        catch {return null;}
    }

    private static void GiveWay()
    {
        if(lease.IsHeld)client.ReleaseControls();
        ReleaseLease();
    }

    private static bool FindAlternative(Entry entry,BatchReply? reply,string reason)
    {
        if(!state.Leveling || state.Seen || JournalHas(entry.Id) || state.BatchId.Length!=0 || opening ||
           state.PendingHandIn!=null || state.AwaitingAcceptance!=0 || state.Failed>=plan.FailLimit)return false;
        state.Failed++;
        if(plan.Supporting && reply is {SupportJob:>=8 and <=15,SupportLevel:>0} &&
            reply.SupportJob!=state.Job && !state.Support.ContainsKey(reply.SupportJob) &&
            !state.Support.ContainsKey(state.Job) && reply.SupportLevel<=MaxLevel &&
            knownJobs.GetValueOrDefault(reply.SupportJob).Level>0 &&
            knownJobs.GetValueOrDefault(reply.SupportJob).Level<reply.SupportLevel)
            state.Support[reply.SupportJob]=reply.SupportLevel;
        if(!state.Excluded.Contains(entry.Id))state.Excluded.Add(entry.Id);
        GiveWay();
        PickNext(false);
        message=reason+" · "+message;
        return true;
    }

    private static void EndOrder(string status)
    {
        state.OrderState=status;
        state.BatchId="";
        state.Requested.Clear();
        state.WaitingOrder=false;state.OrderSpend=0;
        retryOrder=false;balances.Clear();pollAt=0;
    }

    private static void OrderControl(string command)
    {
        if(state.BatchId.Length==0)return;
        var reply=BatchCall(command);
        if(reply==null)return;
        state.OrderMessage=reply.Message;
        state.OrderState=reply.State;
        if(reply.Spent>=state.OrderSpend)
        {state.SpentGil+=reply.Spent-state.OrderSpend;state.OrderSpend=reply.Spent;}
        if(reply.State=="Cancelled" || command=="Cancel" && reply.State is ("Complete" or "Target"))EndOrder(reply.State);
    }

    // An uncertain response never creates a fresh order. Persist the identity before
    // submitting and reconcile against Workshop's journal and actual bags on re-entry.
    private static bool CheckOrder(Entry e,long now)
    {
        if(state.BatchId.Length==0)return false;
        GiveWay();
        if(now<pollAt)return true;
        if(state.StopAt>0 && Now>=state.StopAt || plan.SessionMinutes>0 && Now-state.SessionStart>=60L*plan.SessionMinutes)
        {Pause("Scheduled stop during production. Check the saved Workshop batch.");return true;}
        pollAt=now+850;
        Wait("Reading Workshop order.");
        var reply=BatchCall(retryOrder?"Resume":"Status");
        retryOrder=false;
        if(reply==null || reply.State=="Unknown")
        {
            Pause("Workshop receipt unavailable. Verify its queue, then retry or cancel this order.");
            return true;
        }
        int delta=reply.Spent-state.OrderSpend;
        if(delta<0){Pause("Workshop reported an older spending receipt.");return true;}
        bool changed=state.OrderDone!=reply.Done || state.OrderState!=reply.State || delta>0;
        state.SpentGil+=delta;state.OrderSpend=reply.Spent;
        state.OrderDone=reply.Done;state.OrderTotal=reply.Total;state.OrderState=reply.State;
        state.OrderMessage=reply.Message;
        if(reply.State is "Complete" or "Target" or "Cancelled")
        {
            if(reply.State=="Complete")
            {
                if(FreeSlots()<0){Wait("Waiting to verify production against loaded bags.");return true;}
                var proof=BatchCall("Preview",state.Requested);
                if(proof?.State!="Preview")
                {Wait("Waiting for Workshop reservations before verifying products.");return true;}
                balances.Clear();
                if(state.Requested.Count==0 || state.Requested.Any(x=>!atlas!.Rows.TryGetValue(x.Leve,out var row) ||
                    !row.Materials.Any(m=>m.Id==x.Item)) ||
                    !Expedition.Received(state.Requested,d=>FinalStock(atlas!.Rows[d.Leve].Materials.First(m=>m.Id==d.Item))))
                {
                    Pause("Workshop receipt differs from available products. No automatic reorder. Review stock and reservations.");
                    return true;
                }
            }
            EndOrder(reply.State);
            if(!Persist()){Pause("Save failed after Workshop handoff.");return true;}
            RefreshJobs(true);
            if(reply.State=="Cancelled"){Pause("Workshop order cancelled. Review stock before resuming.");return true;}
            if(state.Leveling && !state.Seen && !JournalHas(e.Id))
            {
                if(knownJobs.GetValueOrDefault(state.Job).Level>=state.Target)
                {PickNext(false);return true;}
                if(client.Allowances-e.Cost<state.Reserve || !plan.WithinBudget(state.Spent,e.Cost))
                {End("Allowance limit reached after production. Products kept in bags.");return true;}
                if(state.PickedLevel!=knownJobs.GetValueOrDefault(state.Job).Level)
                {PickNext(false);return true;}
            }
            if(reply.State=="Target")
            {Pause("Recheck the leveling target and current job before continuing.");return true;}
            message="Production verified. Rechecking job, level and journal.";
            if(state.PrepareOnly)
                End(state.PreparedWindow<state.Queue.Count-state.Index
                    ? $"Verified a smaller batch of {state.PreparedWindow} entries. Review remaining products in Materials."
                    : "Preparation finished. All requested products verified in bags.");
            return true;
        }
        if(reply.State is "Paused" or "Blocked")
        {Pause("Workshop · "+reply.Message);return true;}
        if(changed && !Persist()){Pause("Could not checkpoint Workshop progress.");return true;}
        Wait($"Workshop · {reply.State} · {reply.Done}/{reply.Total} · {reply.Message}");
        return true;
    }

    private static bool Prepare(Entry e,long now)
    {
        if(!e.Delivery || state.PendingHandIn!=null || state.CurrentDeliveries>0 || arrival || opening && !state.Seen)return true;
        if(e.Materials.Length==0){Pause("No verified item list.");return false;}
        if(now<productionAt)return false;
        productionAt=now+750;
        if(FreeSlots()<0){Wait("Waiting for all four bags.");return false;}
        balances.Clear();
        ReadReservations(false);
        var required=Needs(true);
        if(required.Runs==0){Wait("Waiting for a permitted batch above reserve.");return false;}
        if(required.Items.Length==0)return true;
        BatchPlan Smaller()
        {
            var window=RequiredRows(true,Math.Max(1,required.Runs/2));
            return Expedition.Calculate(window,plan,FinalStock,state.HandInsRemaining(e),JournalHas);
        }
        while(required.Items.Length>128 && required.Runs>1)required=Smaller();
        if(required.Items.Any(x=>Count(x.Item).Nq<0)){Wait("Reading bags.");return false;}
        var preview=BatchCall("Preview",required.Items);
        while(required.Runs>1 && preview is { Blocked:true })
        {
            required=Smaller();
            preview=BatchCall("Preview",required.Items);
        }
        if(preview!=null)review=preview;
        if(!reservesValid)
        {GiveWay();Wait("Workshop reservations unavailable. Refresh the production plan.");return false;}
        state.PreparedWindow=required.Runs;
        bool need=required.Items.Any(d=>FinalStock(RequiredItem(d.Item))<d.Quantity);
        if(!need)
        {
            state.WaitingOrder=false;
            if(state.PrepareOnly){End($"Prepared {required.Runs} of {state.Queue.Count-state.Index} entries. Review Materials before starting.");return false;}
            return true;
        }
        if(plan.StockOnly || !state.Full && !plan.AutoWorkshop)
        {
            if(Defer(e,"missing products"))return false;
            GiveWay();
            state.WaitingOrder=true;
            var demand=required.Items.First(x=>FinalStock(RequiredItem(x.Item))<x.Quantity);
            Wait($"Missing {demand.Quantity-Math.Max(0,FinalStock(RequiredItem(demand.Item)))} × {RequiredItem(demand.Item).Name}. "+Storage(demand.Item));
            return false;
        }
        if(preview==null || preview.State=="Unknown")
        {GiveWay(); Wait("Enable Workshop 0.4.0.0 or later and allow Leves orders under Plugins.");return false;}
        if(preview.Blocked)
        {
            if(!Defer(e,preview.Message) && !FindAlternative(e,preview,preview.Message))Pause("Workshop · "+preview.Message);
            return false;
        }
        if(state.Leveling && !state.Seen && !JournalHas(e.Id))
        {
            RefreshJobs(true);
            int current=knownJobs.GetValueOrDefault(state.Job).Level;
            if(current>=state.Target || state.PickedLevel!=current){PickNext(false);return false;}
            if(client.Allowances-e.Cost<state.Reserve || !plan.WithinBudget(state.Spent,e.Cost))
            {End("Allowance limit reached before production.");return false;}
        }
        if(FreeSlots()<2){Pause("Free at least two inventory slots for production and rewards.");return false;}
        if(client.InCombat || client.DialogueOpen){Wait("Close unrelated windows and leave combat before production.");return false;}
        GiveWay();
        Wait("Requesting Workshop production.");
        state.BatchId=Guid.NewGuid().ToString("D");
        state.Requested=required.Items.ToList();
        state.WaitingOrder=true;state.OrderState="Submitting";state.OrderSpend=0;
        if(!Persist()){EndOrder("Unsent");Pause("Could not save the order. Nothing submitted.");return false;}
        var reply=BatchCall("Start");
        if(reply==null || reply.State=="Unknown")
        {Pause("Submission not confirmed. Check Workshop before continuing.");return false;}
        if(reply.State=="Blocked")
        {
            EndOrder("Blocked");
            if(!Defer(e,reply.Message) && !FindAlternative(e,reply,reply.Message))Pause(reply.Message);
            return false;
        }
        state.OrderMessage=reply.Message;state.OrderState=reply.State;
        if(!Persist())Pause("Unable to checkpoint submitted order.");
        return false;

        Ingredient RequiredItem(uint item)=>atlas!.Rows[required.Items.First(x=>x.Item==item).Leve].Materials.First(i=>i.Id==item);
    }

    private static void Completed(Entry e)
    {
        state.Calendar(Now);
        state.CompletedDay++;state.CompletedWeek++;
        state.Runs++;nextRanking=0;state.Failed=state.Deferred=0;state.FutureReady=false;state.Excluded.Clear();
        if(!state.Leveling || state.BaseXp<0)return;
        RefreshJobs(true);
        var xp=JobXp(state.Job);
        if(xp<=state.BaseXp)return;
        var past=state.Observed.GetValueOrDefault(e.Id)??new Sample(0,0,0);
        if(past.Count>=50)past=new(0,0,0);
        state.Observed[e.Id]=new(past.Count+1,past.Experience+xp-state.BaseXp,
            past.Seconds+Math.Clamp(Now-selectionAt,1,86400));
    }

    private static void IdleTick(long now)
    {
        if(!IsLive || atlas==null || !client.Available)return;
        if((plan.Recurring || state.Active) && now>=calendarAt)state.Calendar(Now);
        if(previewRequested)
        {
            previewRequested=false;
            RefreshJobs(true);
            var n=Needs(false);
            review=n.Items.Length>0 ? BatchCall("Preview",n.Items):null;
            message=review?.Message??"Showing carried quantities. Workshop preview unavailable.";
        }
        if(requestedStart!="" && (state.Active || native.Running))requestedStart="";
        if(!state.Active && !native.Running && requestedStart!="")
        {
            string intent=requestedStart;requestedStart="";
            if(!Control(intent) && message.Length==0)message="Start blocked. Check your character and active workflows.";
        }
        if(now<calendarAt || state.Active || native.Running || client.Dead || !client.Overworld || client.InCombat || client.DialogueOpen)return;
        calendarAt=now+5000;
        if(plan.Recurring && state.Armed && client.Allowances>=plan.StartAt && Now-state.LastStart>300)
        {
            state.LastStart=Now;
            if(!Persist() || !Control("Start")){state.Armed=false;Persist();}
        }
    }

    private static int StopLevel(Entry e)
        => state.Leveling ? 0 : Expedition.JobOf(e)==0 ? player.Level : knownJobs.GetValueOrDefault(Expedition.JobOf(e)).Level;

    private static bool BeforeQueue(Entry e,long now)
    {
        if(CheckOrder(e,now))return true;
        bool accepted=state.Seen || JournalHas(e.Id);
        if(batch || receipt || state.AwaitingAcceptance!=0 || state.AwaitingReceipt!=0 || state.PendingHandIn!=null || state.Seen && !JournalHas(e.Id))return false;
        if(!accepted && state.AwaitingAcceptance==0 && !opening)
        {
            var reason=state.LimitReason(Now,Balance());
            if(reason!=null){End(reason);return true;}
            if(state.Leveling && atlas!.UniqueGoals.Contains((uint)plan.Goal) && History(e.Id))recalc=true;
            if(state.Leveling || recalc)
            {
                RefreshJobs();
                if(state.Leveling && (recalc || knownJobs.GetValueOrDefault(state.Job).Level>=state.Target ||
                    state.PickedLevel!=knownJobs.GetValueOrDefault(state.Job).Level))
                {recalc=false;PickNext(false);return true;}
                recalc=false;
            }
            if(!plan.WithinBudget(state.Spent,e.Cost)){End("Allowance limit reached.");return true;}
            if(client.Allowances-e.Cost<state.Reserve)
            {
                GiveWay();
                if(plan.PauseAtReserve && !state.Armed){Pause("Allowance reserve reached.");return true;}
                if(plan.WaitReserve && !state.Armed && plan.AdvancePrep && !state.Leveling && !state.PrepareOnly &&
                   e.Delivery && (state.Full || plan.AutoWorkshop) && !state.FutureReady && plan.Goal==0 && plan.Level==0 &&
                   client.Overworld && !client.InCombat && !client.DialogueOpen && UnlockReady(e))
                {
                    state.FutureReady=true;
                    if(!Prepare(e,now) && state.BatchId.Length==0)state.FutureReady=false;
                    if(state.BatchId.Length!=0 || paused)return true;
                }
                if(plan.WaitReserve && !state.Armed)Wait("Allowance reserve reached. Waiting for replenishment.");
                else End("Allowance reserve reached.");
                return true;
            }
            state.FutureReady=false;
            if(!GoalReady(plan.Goal))return true;
            if(Complete(plan.Goal)){End("Achievement target reached.");return true;}
        }
        if(!accepted && e.Delivery && !Delivery.Supported(e))
        {
            if(!Defer(e,"unverified destination"))Pause("The game sheet has no verified recipient and product pairing.");
            return true;
        }
        if(accepted && state.Leveling && plan.StopAccepted && !arrival && !opening)
        {
            RefreshJobs();
            if(knownJobs.GetValueOrDefault(state.Job).Level>=state.Target)
            {End("Target reached. Accepted leve kept in journal.");return true;}
        }
        if(!accepted && !opening && plan.Goal>0 && atlas!.UniqueGoals.Contains((uint)plan.Goal) && History(e.Id))
        {
            if(!Defer(e,"already completed"))Pause("This unique target has already been completed. Skip it to preserve allowances.");
            return true;
        }
        if(!accepted && !opening && !UnlockReady(e) && Expedition.JobOf(e)!=0)
        {
            RefreshJobs(true);
            if(!UnlockReady(e)){if(Defer(e,"check unlocks"))return true;Wait($"Check the job level and unlocks for {e.Title}.");return true;}
        }
        if(!accepted && (!client.Overworld || client.InCombat))return false;
        if(!accepted && !opening)
        {
            if(!RouteGuards.PermitCost(e.Cost,plan.AllowLarge,e.SupportedLarge))
            {Pause("Unsupported or unapproved allowance cost. Check Limits.");return true;}
            if(client.JournalCount>=16){Wait("Free a leve journal slot.");return true;}
            RefreshJobs();
            if(plan.Level>0 && StopLevel(e)>=plan.Level){End("Level target reached.");return true;}
        }
        if(!prepared && !arrival && !opening)
        {
            int job=Expedition.JobOf(e);
            if(job is >=8 and <=15 && plan.UpgradeGear && plan.UpgradeSets[job]>0 && !state.PrepareOnly && (upgrade!=null || !client.DialogueOpen))
            {
                if(!ChangeJob(e,now) || !lease.TryAcquire() || !UpgradeEquipment(job))return true;
            }
            if(!Prepare(e,now))return true;
        }
        if(state.PrepareOnly){End("No production needed.");return true;}
        if(!prepared && !opening && !arrival && !ChangeJob(e,now))return true;
        return false;
    }
}
