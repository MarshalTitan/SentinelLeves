using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SentinelCore.Ipc;
using SentinelCore.UI;

namespace SentinelLeves;

public static partial class World
{
    private static PlanningPort? planning;
    private static uint findMaterial;
    private static long nextEstimate;
    private static int remaining = -1;

    // Never send a private preset, player name, location string, or NPC dialogue.
    // Only propose the first configured entry. Hub cannot change the active queue.
    private static IEnumerable<ActivityOffer> Suggestions()
    {
        if (!IsLive || !client.Available || client.Dead || state.Active || native.Running ||
            atlas == null || !client.Overworld || state.BatchId.Length>0) yield break;
        if(plan.AutoLevel)
        {
            if(recipeLoad is not { IsCompletedSuccessfully:true } || Complete(plan.Goal))yield break;
            if(Environment.TickCount64>=nextRanking)
            {nextRanking=Environment.TickCount64+5000;available=RankJobs();}
            if(available.FirstOrDefault() is {} choice &&
               (JournalHas(choice.Leve.Id) || client.Allowances-choice.Leve.Cost>=state.Reserve))
            {
                yield return new ActivityOffer("Leve",$"Level {Expedition.Code(choice.Job)} to {choice.Target}",
                    $"{choice.Leve.Title} · review the configured leveling queue.",
                    $"Estimated {choice.Xp:N0} XP per run · {choice.Stocked} held · {choice.Short} missing",
                    Math.Clamp((choice.Seconds+59)/60,1,1440),client.Allowances>=97?92:50,65,
                    RowId:choice.Leve.Id,Territory:choice.Leve.Issuer!.Point.Territory,Job:(uint)choice.Job,Level:choice.Level);
            }
            yield break;
        }
        if(plan.Items.Count==0)yield break;
        var first = plan.Order(atlas.Rows, client.Territory).FirstOrDefault();
        if (!atlas.Rows.TryGetValue(first, out var e) || !e.Prepared) yield break;
        bool accepted = JournalHas(first);
        if (Blocked(e, accepted) != null || (!accepted && !plan.WithinBudget(0, e.Cost))) yield break;
        if (plan.StopReason(0, 0, player.Level, Complete(plan.Goal)) != null) yield break;
        double seconds = ledger.Duration(first);
        bool timed = seconds > 0;
        string basis = timed ? ledger.Minutes.ContainsKey(first) ? "Entered duration" : "Median receipt time" :
            "Two-minute review only. Duration unknown";
        string cost = accepted ? "In journal" : $"{e.Cost} allowance(s), offer unconfirmed";
        string xp = e.Xp > 0 ? $"{e.Xp:N0} base XP" : "variable XP";
        string gil = e.Gil > 0 ? $"{e.Gil:N0} base gil" : "variable gil";
        yield return new ActivityOffer("Leve", timed ? e.Title : "Review " + e.Title,
            $"{cost}. {basis}. Starting runs the configured queue.", $"{xp}, {gil}",
            timed ? Math.Clamp((int)Math.Ceiling(seconds / 60d), 1, 1440) : 2,
            client.Allowances >= 97 && !accepted ? 90 : 30, 60,
            plan.Goal > 0 && e.Goals.Contains((uint)plan.Goal) ? 2 : 1,
            e.Id, Territory: e.Issuer.Point.Territory, Job: player.ClassJob.RowId, Level: e.Level);
    }

    private static int Remaining()
    {
        if (!state.Active || state.Index < 0 || state.Index >= state.Queue.Count ||
            (plan.Loop && !state.Leveling) || !IsLive) return -1;
        if (Environment.TickCount64 < nextEstimate) return remaining;
        nextEstimate = Environment.TickCount64 + 5000;
        remaining = -1;
        if(state.Leveling)
        {
            var option=available.FirstOrDefault(x=>x.Job==state.Job && x.Leve.Id==state.Current);
            long left=ToTarget(state.Job,state.Target);
            if(option==null || left<0 || option.Xp<=0)return -1;
            return remaining=(int)Math.Clamp(Math.Ceiling((double)left/option.Xp)*option.Seconds,1,int.MaxValue);
        }
        int count = state.Queue.Count - state.Index;
        if (plan.Limit > 0) count = Math.Min(count, plan.Limit - state.Done);
        if (count <= 0) return -1;
        double total = 0;
        for (int i = 0; i < count; i++)
        {
            double seconds = ledger.Duration(state.Queue[state.Index + i]);
            if (seconds <= 0) return -1;
            total += seconds;
        }
        return remaining = (int)Math.Ceiling(total);
    }

    private static bool FindDelivery(uint item)
    {
        if (item == 0 || !IsLive) return false;
        if (atlas != null && !atlas.Rows.Values.Any(e => e.Materials.Any(i => i.Id == item)))
            return false;
        legacy = false;
        host.window.page = "run";
        host.window.OpenExpanded();
        EnsureIndex();
        Array.Clear(selected);
        query = rewards = "";
        low = high = minimumXp = minimumGil = 0;
        findMaterial = item;
        tab = 0;
        ClearFilter();
        return true;
    }

    // Project numbers and display choices only. A shared profile never carries
    // orders, queue history, permissions, money limits, or character identifiers.
    private static string DisplaySnapshot()
    {
        var fields=new Dictionary<string,object>{{"WindowOpacity",settings.WindowOpacity},{"IconRail",settings.Design.IconRail}};
        if(IsLive && path!="" && Editing)
        {
            fields["RouteMode"]=plan.Mode;fields["JobOrder"]=plan.OrderMode;
            for(int i=0;i<11;i++){fields["Target"+i]=plan.Targets[i];fields["Priority"+i]=plan.Priority[i];}
            for(int i=0;i<5;i++)fields["Weight"+i]=plan.Weights[i];
        }
        return JsonSerializer.Serialize(fields);
    }

    private static bool RestoreDisplay(string json,bool apply)
    {
        if(!loaded || !PreferencePart.Safe(json))return false;
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        int count=root.EnumerateObject().Count();
        if(count is not (2 or 31) ||
            !root.TryGetProperty("WindowOpacity",out var alpha) || alpha.ValueKind!=JsonValueKind.Number ||
            !alpha.TryGetSingle(out float opacity) || !float.IsFinite(opacity) || opacity is <0.1f or >1 ||
            !root.TryGetProperty("IconRail",out var rail) || rail.ValueKind is not (JsonValueKind.True or JsonValueKind.False))return false;
        bool Read(string field,int max,out int value)
        {
            value=0;
            return root.TryGetProperty(field,out var v) && v.ValueKind==JsonValueKind.Number &&
                v.TryGetInt32(out value) && value>=0 && value<=max;
        }
        var next=plan.Copy();
        if(count==31)
        {
            if(!IsLive || !Editing || path=="" || state.Armed || !Read("RouteMode",7,out next.Mode) ||
               !Read("JobOrder",6,out next.OrderMode))return false;
            for(int i=0;i<11;i++)
                if(!Read("Target"+i,255,out next.Targets[i]) || !Read("Priority"+i,18,out next.Priority[i]) || next.Priority[i]<8)
                    return false;
            if(next.Priority.Distinct().Count()!=11)return false;
            for(int i=0;i<5;i++)if(!Read("Weight"+i,100,out next.Weights[i]))return false;
        }
        if(!apply)return true;
        var old=(settings.WindowOpacity,settings.Design.IconRail);
        var before=plan;
        try
        {
            if(count==31)
            {
                state.Selected=next;
                if(!Persist()){state.Selected=before;return false;}
                nextRanking=liveUntil=0;
            }
            settings.WindowOpacity=opacity;settings.Design.IconRail=rail.GetBoolean();
            host.plugin.SavePluginConfig(settings);return true;
        }
        catch
        {
            (settings.WindowOpacity,settings.Design.IconRail)=old;
            if(count==31){state.Selected=before;Persist();}
            return false;
        }
    }
}
