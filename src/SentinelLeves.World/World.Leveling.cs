using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Player;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;
using SentinelCore.Ipc;

namespace SentinelLeves;

public static partial class World
{
    private sealed record Formula(uint Id, int Job, int Level, int Yield, bool Hq, (uint Id,int Amount)[] Parts);
    private static Dictionary<uint,List<Formula>> recipes = new();
    private static System.Threading.Tasks.Task<Dictionary<uint,List<Formula>>>? recipeLoad;
    private static long[] thresholds = Array.Empty<long>();
    private static int MaxLevel => thresholds.Length>1 ? thresholds.Length-1 : 100;
    private static readonly Dictionary<int,(int Level,int Xp,int Slot,int Quality)> knownJobs=new();
    private static readonly Dictionary<uint,(int Nq,int Hq)> balances=new();
    private static readonly Dictionary<uint,int> observedStock=new();
    private static Estimate[] available=Array.Empty<Estimate>();
    private static long refreshed, nextChange, nextRanking, recoveringAt, selectionAt;
    private static int changes, lastGear;
    private static string blocker="";
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    private static void BeginIndex()
    {
        if(recipeLoad!=null)return;
        var data=sheets;
        recipeLoad=System.Threading.Tasks.Task.Run(()=>
        {
            var index=new Dictionary<uint,List<Formula>>();
            foreach(var r in data.GetExcelSheet<Recipe>())
            {
                if(r.ItemResult.RowId==0 || r.AmountResult==0 || r.CraftType.RowId>7 ||
                    r.RecipeLevelTable.ValueNullable is not {} lv || r.IsExpert ||
                    r.MaxAdjustableJobLevel.RowId!=0 || r.ItemRequired.RowId!=0 || r.StatusRequired.RowId!=0 ||
                    r.CollectableMetadata.RowId!=65535 && r.ItemResult.ValueNullable is {IsCollectable:true})continue;
                var parts=new List<(uint,int)>();
                for(int i=0;i<r.Ingredient.Count;i++)
                    if(r.Ingredient[i].RowId!=0 && r.AmountIngredient[i]>0)
                        parts.Add((r.Ingredient[i].RowId,r.AmountIngredient[i]));
                if(!index.TryGetValue(r.ItemResult.RowId,out var list)) index[r.ItemResult.RowId]=list=new();
                list.Add(new(r.RowId,(int)r.CraftType.RowId+8,lv.ClassJobLevel,r.AmountResult,r.CanHq,parts.ToArray()));
            }
            return index;
        });
        var costs=new List<long>{0,0};
        var grow=sheets.GetExcelSheet<ParamGrow>();
        // The cap row also has a non-zero entry. Only count contiguous populated rows.
        for(uint i=1;i<255 && grow.TryGetRow(i,out var row) && row.ExpToNext>0;i++)
            costs.Add(costs[^1]+row.ExpToNext);
        if(costs.Count>2) { costs.RemoveAt(costs.Count-1); thresholds=costs.ToArray(); }
    }

    private static unsafe long Balance()
    {
        var bag=InventoryManager.Instance();
        return bag==null ? -1 : bag->GetGil();
    }

    private static unsafe int FreeSlots()
    {
        var inv=InventoryManager.Instance();
        if(inv==null)return -1;
        int slots=0;
        for(int p=0;p<4;p++)
        {
            var bag=inv->GetInventoryContainer((InventoryType)p);
            if(bag==null || !bag->IsLoaded || bag->Items==null || bag->Size is <=0 or >256)return -1;
            for(int i=0;i<bag->Size;i++) if(bag->Items[i].ItemId==0)slots++;
        }
        return slots;
    }

    private static unsafe void RefreshJobs(bool force=false)
    {
        long now=Environment.TickCount64;
        if(!IsLive || (!force && now<refreshed))return;
        refreshed=now+900;
        if(recipeLoad is { IsCompletedSuccessfully:true })recipes=recipeLoad.Result;
        knownJobs.Clear();balances.Clear();
        var jobs=sheets.GetExcelSheet<ClassJob>();
        foreach(int job in Enumerable.Range(8,11))
        {
            var row=jobs.GetRow((uint)job);
            knownJobs[job]=(player.GetClassJobLevel(row),player.GetClassJobExperience(row),-1,0);
        }
        var module=RaptureGearsetModule.Instance();
        if(module==null)return;
        for(int i=0;i<module->Entries.Length;i++)
        {
            if(!module->IsValidGearset(i))continue;
            var set=module->GetGearset(i);
            if(set==null || !knownJobs.TryGetValue(set->ClassJob,out var old) ||
                (set->Flags & (RaptureGearsetModule.GearsetFlag.Exists | RaptureGearsetModule.GearsetFlag.MainHandMissing))!=RaptureGearsetModule.GearsetFlag.Exists ||
                set->Items[0].ItemId==0 || (old.Slot>=0 && old.Quality>=set->ItemLevel))continue;
            bool missing=false;
            foreach(var item in set->Items) missing|=(item.Flags & RaptureGearsetModule.GearsetItemFlag.ItemMissing)!=0;
            if(!missing)knownJobs[set->ClassJob]=(old.Level,old.Xp,i,set->ItemLevel);
        }
    }
    private static long JobXp(int job)
    {
        var (level,xp,_,_)=knownJobs.GetValueOrDefault(job);
        return level<=0 || level>=thresholds.Length || xp<0 ? -1 : thresholds[level]+(level==MaxLevel?0:xp);
    }
    private static long ToTarget(int job,int target)
    {
        long xp=JobXp(job);
        return xp<0 || target<=0 || target>=thresholds.Length ? -1 : Math.Max(0,thresholds[target]-xp);
    }
    private static int Desired(int job)=>Math.Min(MaxLevel,Math.Max(plan.Targets[job-8],state.Leveling && state.EndTime==0?state.Support.GetValueOrDefault(job):0));
    private static int EligibleStock(Ingredient i)
    {
        if(!balances.TryGetValue(i.Id,out var x))balances[i.Id]=x=Count(i.Id);
        return Expedition.Eligible(plan,i,x.Nq,x.Hq);
    }
    private static unsafe bool CanSelect(Entry e,int job,int level)
    {
        if(!e.Prepared || e.Cost!=1 || !e.Fits((uint)job,level) || state.Leveling && state.Active && state.Excluded.Contains(e.Id))return false;
        if(JournalHas(e.Id)) return true;
        if(e.Unlocks.Length>0 && !e.Unlocks.Any(u=>QuestManager.IsQuestComplete(u.Id)))return false;
        if(plan.Goal>0 && atlas!.Achievements.ContainsKey((uint)plan.Goal) &&
           (!e.Goals.Contains((uint)plan.Goal) || atlas.UniqueGoals.Contains((uint)plan.Goal) && History(e.Id)))return false;
        if(!plan.Teleport && (e.Issuer?.Point.Territory!=client.Territory || e.Destination?.Point.Territory!=client.Territory))return false;
        return true;
    }

    private static Formula? FormulaFor(uint id,int job,bool hq=false) =>
        recipes.GetValueOrDefault(id)?.Where(f=>!hq || f.Hq)
            .OrderByDescending(f=>knownJobs.GetValueOrDefault(f.Job).Level>=f.Level)
            .ThenByDescending(f=>f.Job==job).ThenBy(f=>f.Level).ThenBy(f=>f.Id).FirstOrDefault();

    private static Estimate? EvaluateRoute(Entry e,int job,int target,int level)
    {
        if(!CanSelect(e,job,level))return null;
        int copies=plan.AllDeliveries ? 1+e.Repeats : 1;
        int owned=0,shortage=0,crafts=0,stored=0,materials=0,priced=0;
        double chance=1;
        var ingredients=new Dictionary<uint,int>();
        foreach(var i in e.Materials)
        {
            int qty=i.Count*copies, held=FinalStock(i);
            if(held<0)return null;
            int need=Math.Max(0,qty-held);
            shortage+=need; owned+=Math.Min(qty,held);
            var remote=plan.Storage?Math.Min(need,observedStock.GetValueOrDefault(i.Id)):0;
            stored+=remote;
            if(i.Hq && balances[i.Id].Hq<qty && !plan.RequireHq)
                chance=Math.Min(chance,plan.PreserveHq || !plan.PreferHq ? 0 : Math.Clamp(.45+.03*(level-e.Level),.25,.95));
            if(!i.Hq)chance=0;
            if(need==0)continue;
            var f=FormulaFor(i.Id,job,plan.RequireHq && i.Hq);
            if(e.Trade && (f==null || knownJobs.GetValueOrDefault(f.Job).Level<f.Level) && remote<need && !plan.Buy && !plan.Supporting)
                return null;
            if(f!=null)
            {
                int actions=Expedition.YieldOperations(qty,held,f.Yield);
                crafts+=actions;
                foreach(var part in f.Parts)
                {
                    if(!balances.TryGetValue(part.Id,out var bag))balances[part.Id]=bag=Count(part.Id);
                    int used=ingredients.GetValueOrDefault(part.Id);
                    int heldNow=Math.Max(0,bag.Nq+(plan.PreserveHq?0:bag.Hq)-reservedFinal.GetValueOrDefault(part.Id));
                    int required=part.Amount*actions;
                    materials+=Math.Max(0,required-Math.Max(0,heldNow-used));
                    ingredients[part.Id]=used+required;
                }
            }
            if(f==null && prices.TryGetValue(i.Id,out var quote) && quote.Estimate>0 && Environment.TickCount64-quote.CheckedAt<=60000)
                priced+=(int)Math.Min(10000000L,need*(long)quote.Estimate);
        }
        if(RouteLedger.MayBuy(plan.Buy,plan.MaxGil,plan.Mode,plan.Acquisition))
        {
            foreach(var (id,quantity) in ingredients)
            {
                if(id<=19)continue;
                long now=Environment.TickCount64;
                if((!prices.TryGetValue(id,out var q) || now-q.CheckedAt>60000) && quoteBudget>0)
                {
                    quoteBudget--;CheckPrices(id);q=prices.GetValueOrDefault(id);
                }
                var carried=balances[id];
                if(q!=null && now-q.CheckedAt<=60000 &&
                    RouteLedger.VendorEstimate(quantity,carried.Nq+(plan.PreserveHq?0:carried.Hq),
                        reservedFinal.GetValueOrDefault(id),q.Offers) is {} known)
                    priced=(int)Math.Min(1000000000m,priced+known);
            }
        }
        int zones=(e.Issuer!.Point.Territory==client.Territory?0:1)+(e.Issuer.Point.Territory==e.Destination!.Point.Territory?0:1);
        int cost=(plan.Teleport ? zones*plan.Fare : 0)+(plan.Buy ? priced : 0);
        double duration=ledger.Duration(e.Id);
        int seconds=Math.Max(1,(int)(duration>0?duration:(e.Gather?240:45+15*copies)+zones*50)+crafts*35+materials*6+(shortage>0?40:0));
        long reward=(long)Math.Max(1u,e.Xp)*copies;
        if(e.Delivery)reward+=(long)(reward*chance);
        if(state.Observed.TryGetValue(e.Id,out var seen) && seen.Count>0 && seen.Experience>0)
            reward=seen.Experience/seen.Count;
        long needXp=ToTarget(job,target);
        if(needXp>0)reward=Math.Min(needXp,reward);
        double score=Expedition.Score(plan,reward,seconds,cost,e.Cost,shortage,owned,stored,(long)e.Gil*copies,level-e.Level);
        if(JournalHas(e.Id))score+=1e12;
        return new(e,job,target,level,reward,seconds,cost,shortage,owned,stored,crafts,score,
            $"{Expedition.Modes[plan.Mode]} · ~{reward:N0} XP · ~{60d*reward/seconds:N0} XP/min · {owned} held · {shortage} short · {crafts} final crafts · {zones} zone changes");
    }

    private static int quoteBudget;
    private static Estimate[] RankJobs()
    {
        quoteBudget=8;
        RefreshJobs(true);
        RefreshStock();
        var candidates=new List<Estimate>();
        var failures=new List<string>();
        foreach(int job in plan.Priority)
        {
            int target=Desired(job);
            if(target<=0)continue;
            var (level,_,slot,_)=knownJobs.GetValueOrDefault(job);
            string reason=level<=0 ? "job locked" : level>=target ? "complete" :
                slot<0 && job!=player.ClassJob.RowId ? "save a complete gearset" : "";
            if(reason!=""){ failures.Add(Expedition.Code(job)+" "+reason); continue; }
            int before=candidates.Count;
            foreach(var e in atlas!.Rows.Values)
            {
                if(Expedition.JobOf(e)!=job || e.Level>level)continue;
                var score=EvaluateRoute(e,job,target,level);
                if(score!=null)candidates.Add(score);
            }
            if(before==candidates.Count)
            {
                var locks=atlas.Rows.Values.Where(x=>Expedition.JobOf(x)==job && x.Level<=level && x.Prepared && !UnlockReady(x))
                    .OrderByDescending(x=>x.Level).SelectMany(x=>x.Unlocks.Select(u=>u.Name)).Distinct().Take(2).ToArray();
                failures.Add(Expedition.Code(job)+(locks.Length>0?" · check "+string.Join(" / ",locks):" · check travel, recipe, goal and materials"));
            }
        }
        blocker=string.Join(" · ",failures);
        // Prefer an accepted route before spending another allowance. A short supporting
        // job detour runs first and is removed as soon as its requirement is met.
        return candidates.OrderByDescending(x=>x.Score>=1e12)
            .ThenByDescending(x=>state.Support.GetValueOrDefault(x.Job)>x.Level)
            .ThenBy(x=>plan.OrderMode switch {
                1=>(double)x.Level/x.Target, 2=>x.Level, 3=>-x.Score,
                4=>x.Crafts, 5=>x.Short, _=>Array.IndexOf(plan.Priority,x.Job)})
            .ThenByDescending(x=>x.Score).ThenBy(x=>x.Leve.Id).ToArray();
    }

    private static bool PickNext(bool initial)
    {
        if(atlas==null)return false;
        if(recipeLoad is {IsCompleted:false}) { Wait("Checking recipe data.");return false; }
        if(recipeLoad is {IsFaulted:true}){if(!initial)Pause("Could not load the recipe index.");else message="Could not load the recipe index.";return false;}
        RefreshJobs(true);
        foreach(var pair in state.Support.ToArray())
            if(knownJobs.GetValueOrDefault(pair.Key).Level>=pair.Value) {state.Support.Remove(pair.Key);state.Excluded.Clear();}
        available=RankJobs();nextRanking=Environment.TickCount64+5000;
        if(available.Length==0)
        {
            string reason=plan.Targets.Any(t=>t>0) && plan.Priority.All(j=>Desired(j)<=knownJobs.GetValueOrDefault(j).Level)
                ? "All selected job targets reached." : "No eligible route. "+blocker;
            if(!initial)End(reason);else message=reason;
            return false;
        }
        var choice=available[0];
        state.Leveling=state.Full=true;
        state.Job=choice.Job;state.Target=choice.Target;state.PickedLevel=choice.Level;
        state.Queue=new(){choice.Leve.Id};state.Index=0;state.Active=true;
        state.NextRoute();
        state.WaitingOrder=false;
        state.BaseXp=JobXp(state.Job);
        ResetStep();changes=lastGear=0;
        selectionAt=Now;
        if(!Persist()){Pause("Could not checkpoint the next leveling route.");return false;}
        Run(choice.Reason);
        return true;
    }

    private static unsafe bool ChangeJob(Entry e,long now)
    {
        int job=Expedition.JobOf(e);
        if(job==0)return true;
        bool designated=job<=15 && plan.UpgradeGear && plan.UpgradeSets[job]>0;
        if(!plan.AutoEquip && !state.Leveling && !designated)return true;
        RefreshJobs();
        int slot=knownJobs.GetValueOrDefault(job).Slot;
        bool improve=plan.BetterSet && job<=15 && lastGear!=job && slot>=0;
        var module=RaptureGearsetModule.Instance();
        if(designated)
        {
            slot=plan.UpgradeSets[job]-1;
            if(module==null || slot>=module->Entries.Length || !module->IsValidGearset(slot))
            {Pause("Check the designated upgrade gearset.");return false;}
            var preferred=module->GetGearset(slot);
            if(preferred==null || preferred->ClassJob!=job || preferred->Items[0].ItemId==0 ||
                (preferred->Flags & RaptureGearsetModule.GearsetFlag.MainHandMissing)!=0)
            {Pause("Designated set does not match the requested crafting job and tool.");return false;}
            foreach(var part in preferred->Items)
                if((part.Flags & RaptureGearsetModule.GearsetItemFlag.ItemMissing)!=0)
                {Pause("Missing item in designated gearset.");return false;}
            improve=true;
        }
        if(player.ClassJob.RowId==job && (!improve || module==null || module->CurrentGearsetIndex==slot))
        { changes=0;lastGear=job;return true; }
        if(slot<0 || module==null){Wait("Save a complete "+Expedition.Code(job)+" gearset.");return false;}
        if(now<nextChange || client.InCombat || client.DialogueOpen || !client.Overworld)
        {Wait("Waiting for safe job change.");return false;}
        if(!lease.TryAcquire()){Wait("Another workflow is active.");return false;}
        if(++changes>2){Pause("Gearset switch failed. Verify equipment and job restrictions.");return false;}
        nextChange=now+4000;
        var gear=module->GetGearset(slot);
        if(gear==null || gear->ClassJob!=job || module->EquipGearset(slot,0)<0)
        {Pause("Unable to equip the verified saved gearset.");return false;}
        lastGear=job;
        Wait("Equipping "+Expedition.Code(job)+".");
        return false;
    }
}
