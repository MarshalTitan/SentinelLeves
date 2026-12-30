using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game;
using SentinelCore.Ipc;
using SentinelCore.UI;
using Dalamud.Interface.Utility;

namespace SentinelLeves;

public static partial class World
{
    private static bool insideHub;
    private static System.Action? disconnect;
    private static long liveUntil;
    private static string lastLive="";
    private static int hubTab=1;

    private static void ConnectHub()
    {
        host.plugin.UiBuilder.Draw+=DrawTracker;
        try
        {
            var goals=host.plugin.GetIpcProvider<uint,bool>("Sentinel.SentinelLeves.Achievement.v1");
            goals.RegisterFunc(OpenAchievement);
            disconnect+=goals.UnregisterFunc;
            var draw=host.plugin.GetIpcProvider<string,bool>("Sentinel.SentinelLeves.DrawHub.v1");
            draw.RegisterFunc(Embedded);
            disconnect+=draw.UnregisterFunc;
            var live=host.plugin.GetIpcProvider<string>("Sentinel.SentinelLeves.Live.v1");
            live.RegisterFunc(Live);
            disconnect+=live.UnregisterFunc;
            var queue=host.plugin.GetIpcProvider<string,bool>("Sentinel.SentinelLeves.Queue.v1");
            queue.RegisterFunc(Append);
            disconnect+=queue.UnregisterFunc;
        }
        catch(Exception ex){host.log.Error(ex,"Unable to register Leves controls.");}
    }
    private static void DisconnectHub()
    {
        host.plugin.UiBuilder.Draw-=DrawTracker;
        OrderControl("Pause");
        if(disconnect!=null)
            foreach(System.Action remove in disconnect.GetInvocationList())try{remove();}catch{}
        disconnect=null;
    }
    private static bool OpenAchievement(uint id)
    {
        if(!IsLive || id==0 || id>65535 || atlas!=null && !atlas.Achievements.ContainsKey(id))return false;
        EnsureIndex();legacy=false;host.window.page="run";
        tab=hubTab=8;goalQuery=id.ToString();
        host.window.OpenExpanded();return true;
    }

    private static bool Append(string csv)
    {
        if(!IsLive || !Editing || csv==null || csv.Length>1500 || path=="")return false;
        if(atlas==null){EnsureIndex();return false;}
        var ids=csv.Split(',');
        if(ids.Length+plan.Items.Count>250)return false;
        var nextItems=plan.Items.ToList();
        foreach(var token in ids)
        {
            if(!ushort.TryParse(token,out ushort id) || !atlas.Rows.ContainsKey(id))return false;
            nextItems.Add(id);
        }
        var old=plan.Items;
        bool auto=plan.AutoLevel;
        plan.Items=nextItems;plan.AutoLevel=false;
        bool armed=state.Armed;state.Armed=false;
        if(!Persist()){plan.Items=old;plan.AutoLevel=auto;state.Armed=armed;return false;}
        review=null;hubTab=1;liveUntil=0;
        return true;
    }

    private static bool Embedded(string slug) => loaded && DrawHubSection(slug, Render);

    private static bool DrawHubSection(string slug, Func<bool> render)
    {
        if(insideHub)return false;
        using var hostTheme = EmbeddedTheme.Inherit();
        hubTab=slug switch {
            "browse"=>0,"queue"=>1,"settings"=>2,"coverage"=>3,"efficiency"=>4,"job"=>5,
            "materials"=>6,"allowances"=>7,"goals"=>8,"history"=>9,"tracker"=>10,_=>hubTab
        };
        var keep=tab;
        insideHub=true;tab=hubTab;
        ImGui.PushID("LevesHubPanel");
        try{return render();}
        finally{ImGui.PopID();hubTab=tab;tab=keep;insideHub=false;}
    }

    private static string WorkflowCode()
    {
        if(!state.Active)return "Idle";
        if(state.BatchId.Length>0)return "Production";
        if(state.AwaitingReceipt>0 || receipt)return "Reward";
        if(state.PendingHandIn!=null || arrival)return "HandIn";
        if(state.AwaitingAcceptance>0 || (opening&&!closed&&!state.Seen))return "Pickup";
        if(state.WaitingOrder)return "Inventory";
        if(travelAt!=0 || NavigationService.Blocked)return "Navigation";
        if(client.Allowances<=state.Reserve && !state.Seen)return "Allowance";
        if(paused)return "Paused";
        return phase=="Waiting"?"Blocked":"Objective";
    }

    private static unsafe string Live()
    {
        if(!IsLive || !client.Available)return "";
        if(Environment.TickCount64<liveUntil)return lastLive;
        EnsureIndex();
        if(atlas==null)return "";
        RefreshJobs();
        var n=Needs(false);
        var job=state.Leveling && state.Active?state.Job:Item is {} current?Expedition.JobOf(current):plan.Priority.FirstOrDefault(i=>plan.Targets[i-8]>0);
        int missing=0;
        foreach(var x in n.Items)
        {
            var i=atlas.Rows[x.Leve].Materials.First(i=>i.Id==x.Item);
            missing+=Math.Max(0,x.Quantity-Math.Max(0,FinalStock(i)));
        }
        int target=job>0 ? Desired(job):0;
        var progress=knownJobs.GetValueOrDefault(job);
        long balance=Balance();
        string hint=client.Allowances>=97 ? "Allowances near cap. Review the queue." :
            n.Ready>0 ? $"{n.Ready} stocked entries ready for review." :
            missing>0 ? $"Workshop can review {missing} missing products." :
            target>progress.Level ? $"Plan {Expedition.Code(job)} to level {target}." : "Browse worldwide leves.";
        var result=JsonSerializer.Serialize(new{
            Acquisition=acquisitionModes[RouteLedger.MaterialMode(plan.Mode,plan.Acquisition)],
            RemainingGil=Math.Max(0,plan.MaxGil-state.SpentGil),state.OrderMessage,state.OrderSpend,
            state.Active,Paused=paused,Owner=state.BatchId.Length>0?"SentinelWorkshop":"SentinelLeves",
            Title=Item?.Title??"Levequests",Step=phase,Status=message,Code=WorkflowCode(),Diagnostic=RouteDiagnostic(),Retries=retry,
            Job=Expedition.Code(job),Level=progress.Level,Target=target,Xp=progress.Xp,RemainingXp=ToTarget(job,target),
            Allowances=client.Allowances,Reserve=state.Reserve,Required=n.Allowances,Missing=missing,state.Deliveries,
            state.Done,Total=state.Leveling&&state.Active ? 0:state.Active ? state.Queue.Count:plan.Items.Count,
            state.Spent,Profit=!state.Active && state.EndTime>0 ? (state.NetAtEnd==long.MinValue?0:state.NetAtEnd) : state.GilAtStart>=0 && balance>=0 ? balance-state.GilAtStart:0,Eta=Remaining(),
            Order=state.BatchId==""?"":$"{state.OrderState} {state.OrderDone}/{state.OrderTotal}",
            Destination=(state.Seen?Item?.Destination:Item?.Issuer)?.Zone??"",Recommendation=hint,state.Tracker,
            Accepted=state.AcceptedCount,NextAllowance=QuestManager.GetNextLeveAllowancesUnixTimestamp(),
            Jobs=plan.Priority.Where(i=>Desired(i)>0).Select(i=>new{Job=Expedition.Code(i),Level=knownJobs.GetValueOrDefault(i).Level,Target=Desired(i)}).ToArray()
        });
        liveUntil=Environment.TickCount64+700;return lastLive=result;
    }
    private static void DrawTracker()
    {
        if(!loaded || !IsLive || !state.Tracker || !state.Active)return;
        var flags=ImGuiWindowFlags.AlwaysAutoResize|ImGuiWindowFlags.NoCollapse|ImGuiWindowFlags.NoFocusOnAppearing;
        if(state.Locked)flags|=ImGuiWindowFlags.NoMove;
        using var style=new SentinelModernStyleScope();
        style.Push(ImGuiHelpers.GlobalScale);
        using var accent=Appearance.Resolve(settings.Theme)==Obsidian.Theme?ObsidianStyle.Push(settings.Design,host.window.Fonts):default;
        bool open=state.Tracker;
        bool show=ImGui.Begin("Leves & Workshop###SentinelLevesTracker"+owner.ToString("x"),ref open,flags);
        try
        {
            if(show)
            {
                ImGui.PushTextWrapPos(ImGui.GetFontSize()*20);
                try
                {
                    ImGui.TextUnformatted(Item?.Title??"Leves");
                    ImGui.TextUnformatted($"{state.Done} verified · {state.Deliveries} hand-ins · {client.Allowances} left");
                    if(state.BatchId!="")ImGui.TextUnformatted($"Workshop · {state.OrderDone}/{state.OrderTotal}");
                    ImGui.TextUnformatted(message);
                    if(ImGui.SmallButton(paused?"Resume":"Pause")) Control(paused?"Resume":"Pause");
                    Row();if(ImGui.SmallButton("Stop"))Control("Stop");
                    Row();if(ImGui.SmallButton("Details"))host.window.OpenExpanded();
                }
                finally{ImGui.PopTextWrapPos();}
            }
        }
        finally{ImGui.End();}
        if(!open){state.Tracker=false;Persist();}
    }
}
