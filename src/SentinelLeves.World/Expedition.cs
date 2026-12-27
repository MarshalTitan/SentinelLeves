using System;
using System.Collections.Generic;
using System.Linq;

namespace SentinelLeves;

// Version-tolerant extension of the existing JSON queue. All permissions are off on migration.
internal sealed partial class Plan
{
    public bool UpgradeGear, StockOnly, PauseAtReserve, AdvancePrep;
    public int[] UpgradeSets=new int[19];
    public int QueueSort;
    public bool RequireHq, PreserveHq, Gather, Hunt, Storage, Buy, AutoEquip, BetterSet, Supporting;
    public bool StopAccepted, Recurring, WaitReserve, AutoLevel, ReadyFirst, Defer, PrepareAll;
    public int BatchSize = 10, MaxGil, MinGil, SessionMinutes, Daily, Weekly, NetTarget, StopHour = -1;
    public int Acquisition, Mode, OrderMode, StartAt = 90, EndAt = 20, FailLimit = 3;
    public int[] Targets = new int[11], Priority = Enumerable.Range(8,11).ToArray();
    public int[] Weights = [40,20,20,10,10];

    public void SetTargets(int target)
    {
        bool some=Targets.Any(x=>x>0);
        for(int i=0;i<11;i++)if(!some || Targets[i]>0)Targets[i]=Math.Clamp(target,0,255);
    }

    private void CopyExtra(Plan copy)
    {
        copy.UpgradeSets=(int[])UpgradeSets.Clone();
        copy.Targets = (int[])Targets.Clone();
        copy.Priority = (int[])Priority.Clone();
        copy.Weights = (int[])Weights.Clone();
    }

    private void NormalizeExtra()
    {
        if(UpgradeSets?.Length!=19){UpgradeGear=false;UpgradeSets=new int[19];}
        for(int i=0;i<19;i++)if(UpgradeSets[i] is <0 or >100)UpgradeSets[i]=0;
        QueueSort=Math.Clamp(QueueSort,0,6);
        if (Targets?.Length != 11) Targets = new int[11];
        for (int i=0;i<11;i++) Targets[i]=Math.Clamp(Targets[i],0,255);
        if (Priority?.Length != 11 || Priority.Any(i=>i<8||i>18) || Priority.Distinct().Count()!=11)
            Priority=Enumerable.Range(8,11).ToArray();
        if (Weights?.Length != 5) Weights=[40,20,20,10,10];
        for (int i=0;i<5;i++) Weights[i]=Math.Clamp(Weights[i],0,100);
        BatchSize=Math.Clamp(BatchSize,1,250);
        Mode=Math.Clamp(Mode,0,7);
        if(Acquisition is <0 or >7)Acquisition=0;
        OrderMode=Math.Clamp(OrderMode,0,6);
        MaxGil=Math.Clamp(MaxGil,0,999999999);
        MinGil=Math.Clamp(MinGil,0,999999999);
        NetTarget=Math.Clamp(NetTarget,0,999999999);
        Daily=Math.Clamp(Daily,0,9999);
        Weekly=Math.Clamp(Weekly,0,9999);
        StartAt=Math.Clamp(StartAt,1,100);
        EndAt=Math.Clamp(EndAt,0,StartAt-1);
        StopHour=Math.Clamp(StopHour,-1,23);
        SessionMinutes=Math.Clamp(SessionMinutes,0,10080);
        FailLimit=Math.Clamp(FailLimit,1,20);
        if (PreserveHq) RequireHq=PreferHq=false;
        if (RequireHq) PreferHq=true;
    }
}

internal sealed partial class State
{
    public HashSet<ushort> Stars = new();
    public Dictionary<ushort,Sample> Observed=new();
    public bool NeedsReview, FutureReady, WholeQueue;
    public int Deferred, PickedLevel, PreparedWindow;
    public long NetAtEnd, EndTime;
    public bool Tracker, Locked, Leveling, PrepareOnly, Full, Armed, ResumeAfterReload;
    public long SessionStart, StopAt, GilAtStart=-1, SpentGil, Day, Week, LastStart;
    public int CompletedDay, CompletedWeek, Failed, Job, Target, OrderSpend, Runs;
    public string BatchId="", OrderState="", OrderMessage="";
    public List<Demand> Requested=new();
    public Dictionary<int,int> Support=new();
    public List<ushort> Excluded=new();
    public Dictionary<int,long> StartXp=new();
    public int OrderDone, OrderTotal;
    public long LastTick;
    public long BaseXp=-1;
    public void ResetSession()
    {
        PickedLevel=Deferred=0;NeedsReview=FutureReady=false;NetAtEnd=EndTime=0;
        Leveling=PrepareOnly=Full=WholeQueue=false;
        Job=Target=OrderDone=OrderTotal=OrderSpend=Failed=Runs=0;
        SpentGil=0;
        GilAtStart=BaseXp=-1;
        SessionStart=StopAt=0;
        Support.Clear(); StartXp.Clear(); Excluded.Clear();
        BatchId=OrderState=OrderMessage="";
        Requested.Clear();
    }
    public void Calendar(long now)
    {
        // UTC calendar limits, Monday through Sunday.
        long day=now/86400, week=(day+3)/7;
        if(day!=Day) { Day=day; CompletedDay=0; }
        if(week!=Week) { Week=week; CompletedWeek=0; }
    }
    public int Reserve => Armed ? Math.Max(Selected.Reserve,Selected.EndAt) : Selected.Reserve;
    public string? LimitReason(long now,long balance)
    {
        Calendar(now);
        var p=Selected;
        if(p.SessionMinutes>0 && SessionStart>0 && now-SessionStart>=60L*p.SessionMinutes) return "Session time reached.";
        if(StopAt>0 && now>=StopAt) return "Scheduled stop reached.";
        if(p.Daily>0 && CompletedDay>=p.Daily) return "Daily reward limit reached.";
        if(p.Weekly>0 && CompletedWeek>=p.Weekly) return "Weekly reward limit reached.";
        if(p.Limit>0 && Done>=p.Limit) return "Verified reward target reached.";
        if(p.NetTarget>0 && GilAtStart>=0 && balance-GilAtStart>=p.NetTarget) return "Net gil target reached.";
        if(p.MinGil>0 && balance<p.MinGil) return "Minimum gil balance reached or balance unavailable.";
        if(p.MaxGil>0 && SpentGil>=p.MaxGil) return "Session gil limit reached.";
        return null;
    }
    public bool CanSpend(long amount,long balance) => amount>=0 && balance-amount>=Selected.MinGil &&
        (amount==0 || Selected.MaxGil==0 || SpentGil+amount<=Selected.MaxGil);
}

internal sealed record Sample(int Count,long Experience,long Seconds);
internal sealed record Demand(uint Item,int Quantity,ushort Leve);
internal sealed record BatchPlan(int Allowances,int HandIns,int Ready,int Runs,Demand[] Items);
internal sealed record Estimate(Entry Leve,int Job,int Target,int Level,long Xp,int Seconds,int Cost,int Short,
    int Stocked,int Stored,int Crafts,double Score,string Reason);
internal sealed record Component(uint Item,int Required,int Held,int Stored,int Reserved,int Short,string Route);
internal sealed class BatchReply
{
    public string Id="", State="", Message="";
    public int Done, Total, Spent, Seconds, Cost=-1, Missing, Crafts, SupportJob, SupportLevel;
    public bool Blocked, HasRecipe;
    public Demand[] Reserved=Array.Empty<Demand>();
    public Component[] Materials=Array.Empty<Component>();
}

internal static class Expedition
{
    public static readonly string[] Names={"CRP","BSM","ARM","GSM","LTW","WVR","ALC","CUL","MIN","BTN","FSH"};
    public static readonly string[] Modes={"Balanced","Fastest","XP per allowance","Cheapest","Self-sufficient","Owned materials first","Profitable","Custom"};
    public static readonly string[] Strategies={"One job at a time","Level evenly","Lowest first","Most efficient","Supporting jobs","Owned materials","Custom priority"};
    public static string Code(int job)=>job is >=8 and <=18 ? Names[job-8] : "";
    public static int JobOf(Entry e)=>e.Category switch { >=2 and <=4 => (int)e.Category+14, >=5 and <=12 => (int)e.Category+3, _=>0 };
    public static int Eligible(Plan p,Ingredient i,int nq,int hq)
        => nq<0 || hq<0 ? -1 : p.PreserveHq ? nq : p.RequireHq && i.Hq ? hq : nq+hq;
    public static BatchPlan Calculate(IEnumerable<Entry> queue,Plan p,Func<Ingredient,int> stock,int firstRemaining=-1,Func<ushort,bool>? journal=null)
    {
        var accepted=new HashSet<ushort>();
        var demand=new Dictionary<uint,Demand>();
        var balances=new Dictionary<uint,int>();
        int cost=0,hand=0,ready=0,runs=0;
        foreach(var e in queue)
        {
            int repeat=e.Delivery ? (runs==0 && firstRemaining>=0 ? firstRemaining : p.AllDeliveries ? e.Repeats+1 : 1) : 0;
            hand+=repeat;
            if(journal==null || !accepted.Add(e.Id) || !journal(e.Id)) cost+=e.Cost;
            runs++;
            if(!e.Delivery || e.Materials.Length==0) continue;
            bool enough=true;
            foreach(var i in e.Materials)
            {
                if(!balances.ContainsKey(i.Id)) balances[i.Id]=stock(i);
                int q=checked(i.Count*repeat);
                if(q==0)continue;
                demand[i.Id]=new(i.Id,checked((demand.GetValueOrDefault(i.Id)?.Quantity??0)+q),e.Id);
                if(balances[i.Id]<q) enough=false;
            }
            if(!enough)continue;
            foreach(var i in e.Materials) balances[i.Id]-=i.Count*repeat;
            ready++;
        }
        return new(cost,hand,ready,runs,demand.Values.ToArray());
    }
    public static bool Received(IEnumerable<Demand> products,Func<Demand,int> read)
    {
        var grouped=products.GroupBy(x=>x.Item).ToArray();
        return grouped.Length>0 && grouped.All(group=>group.All(x=>x.Quantity>0) &&
            read(group.First())>=group.Sum(x=>(long)x.Quantity));
    }
    public static int YieldOperations(int demand,int available,int yield)
        => demand<=available ? 0 : checked(1+(demand-available-1)/Math.Max(1,yield));
    public static double Score(Plan p,long xp,int seconds,int gil,int allowances,int missing,int owned,int stored,long gross,int levelGap)
    {
        double rate=xp/(double)Math.Max(1,seconds);
        double efficiency=xp/(double)Math.Max(1,allowances);
        double economy=xp/(1d+Math.Max(0,gil));
        double stock=(owned+.5*stored)/Math.Max(1,owned+missing);
        double margin=(gross-Math.Max(0,gil))/(double)Math.Max(1,seconds);
        double balance=0.55*Math.Log(1+rate)+.25*Math.Log(1+efficiency)+.12*Math.Log(1+economy)+stock-.04*levelGap;
        return p.Mode switch {
            1=>rate, 2=>efficiency, 3=>economy, 4=>balance-(missing>0?2:0),
            5=>stock*1000000+balance, 6=>margin+Math.Log(1+rate),
            7=>p.Weights[0]*Math.Log(1+rate)+p.Weights[1]*Math.Log(1+efficiency)+
               p.Weights[2]*Math.Log(1+economy)+p.Weights[3]*stock+p.Weights[4]*Math.Asinh(margin), _=>balance
        };
    }
}
