using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Player;
using SentinelCore.UI;

namespace SentinelLeves;

public static partial class World
{
    private static void LevelPage()
    {
        RefreshJobs();
        ImGui.BeginDisabled(!Editing);
        bool change=ObsidianStyle.Checkbox("Use leveling targets for Hub and scheduled starts",ref plan.AutoLevel);
        change|=ImGui.Combo("Optimization",ref plan.Mode,Expedition.Modes,Expedition.Modes.Length);
        change|=ImGui.Combo("Job order",ref plan.OrderMode,Expedition.Strategies,Expedition.Strategies.Length);
        if(plan.Mode==7)
        {
            var weights=new[]{"XP per minute","XP per allowance","XP per gil","Owned stock","Profit"};
            for(int i=0;i<5;i++)change|=Number(weights[i],ref plan.Weights[i],100);
        }
        change|=ObsidianStyle.Checkbox("Level supporting jobs when Workshop identifies a requirement",ref plan.Supporting);
        change|=ObsidianStyle.Checkbox("Leave accepted leve in journal on reaching target",ref plan.StopAccepted);
        Number("Shared target",ref allTarget,MaxLevel);
        if(ImGui.Button("Select All Crafting Jobs")){Array.Clear(plan.Targets);Array.Fill(plan.Targets,Math.Max(1,allTarget),0,8);change=true;}
        Fit("Select All Gathering Jobs");
        if(ImGui.Button("Select All Gathering Jobs")){Array.Fill(plan.Targets,Math.Max(1,allTarget),8,3);change=true;}
        Fit("Set All Target Levels");
        if(ImGui.Button("Set All Target Levels")){plan.SetTargets(allTarget);change=true;}
        Fit("Level All to Maximum");
        if(ImGui.Button("Level All to Maximum")){plan.SetTargets(MaxLevel);change=true;}
        if(ImGui.Button("Optimize Leveling Order")){plan.OrderMode=3;change=true;}
        Fit("Clear targets");
        if(ImGui.Button("Clear targets")){Array.Clear(plan.Targets);change=true;}
        Label($"Bulk targets apply to selected jobs or all 11 if none are selected. Target 0 skips a job. The game cap is {MaxLevel}. Leveling switches saved sets and requests Workshop production. Review Materials before starting.");
        ImGui.EndDisabled();
        if(knownJobs.Count>0 && Environment.TickCount64>=nextRanking)
        {
            nextRanking=Environment.TickCount64+5000;
            available=RankJobs();
        }
        var targets=plan.Priority.Where(j=>Desired(j)>0).ToArray();
        if(targets.Length>0)
        {
            int reached=targets.Count(j=>knownJobs.GetValueOrDefault(j).Level>=Desired(j));
            Label($"{reached} of {targets.Length} targets reached · {client.Allowances} allowances · {state.Reserve} reserved");
            if(available.FirstOrDefault() is {} first && !change)
                Label($"Next recommendation · {Expedition.Code(first.Job)} · {first.Leve.Title} · {first.Leve.Site}");
            if(state.Active && state.Leveling)
            {
                if(ImGui.Button("Recalculate at safe handoff"))recalc=true;
                Fit("Production progress");
                if(ImGui.Button("Production progress"))tab=6;
            }
        }
        if(player.ClassJob.RowId is >=8 and <=15)
            Label($"Equipped · Craftsmanship {player.GetAttribute(PlayerAttribute.Craftsmanship)} · Control {player.GetAttribute(PlayerAttribute.Control)} · CP {objects.LocalPlayer?.MaxCp}");
        int shift=-1;
        for(int k=0;k<plan.Priority.Length;k++)
        {
            int j=plan.Priority[k];
            var (lvl,xp,slot,ilvl)=knownJobs.GetValueOrDefault(j);
            ImGui.PushID(j);
            try
            {
                ImGui.Separator();
                icons.Draw(GameIconKind.Job,(uint)j,new Vector2(Size*1.3f));Row();
                ImGui.BeginDisabled(!Editing);
                change|=Number(Expedition.Code(j),ref plan.Targets[j-8],MaxLevel);
                if(k>0){Fit("Move up");if(ImGui.SmallButton("Move up"))shift=k;}
                ImGui.EndDisabled();
                string gear=slot>=0?$"set {slot+1} · iLv {ilvl}":player.ClassJob.RowId==j?"equipped":"save a complete gearset";
                int goal=Desired(j);
                if(lvl<=0){Label("Locked or not available");continue;}
                long current=JobXp(j),left=ToTarget(j,goal),gain=state.StartXp.TryGetValue(j,out long start) && start>=0 ? Math.Max(0,current-start) : 0;
                Label($"Lv. {lvl} · {gear}"+(goal>0?$" · goal {goal} · +{gain:N0} XP":""));
                if(goal==0 || left<0)continue;
                long required=lvl>=MaxLevel ? 0 : thresholds[lvl+1]-thresholds[lvl];
                ImGui.ProgressBar(required<=0?1:Math.Clamp(xp/(float)required,0,1),new Vector2(-1,Size*1.3f),
                    left==0?"Target reached":$"{xp:N0} / {required:N0} XP · {left:N0} to target");
                var routes=available.Where(x=>x.Job==j).Take(4).ToArray();
                if(left==0 || routes.Length==0)continue;
                var pick=routes[0];
                long runs=(long)Math.Ceiling((double)left/Math.Max(1,pick.Xp));
                Label($"{pick.Leve.Title} · {pick.Reason}");
                Label($"At this rate ~{runs:N0} allowances · ~{runs*pick.Seconds/60d:N0} min · ~{runs*pick.Cost:N0} known gil. Rechecked after every reward.");
                if(ImGui.TreeNode("Compare alternatives and upcoming unlocks"))
                {
                    foreach(var x in routes.Skip(1))Label(x.Leve.Title+" · "+x.Reason);
                    foreach(var row in atlas!.Rows.Values.Where(x=>Expedition.JobOf(x)==j && x.Prepared && x.Level>lvl && x.Level<goal)
                        .GroupBy(x=>x.Level).OrderBy(x=>x.Key).Take(6))
                        Label($"Lv. {row.Key} · {row.OrderByDescending(e=>e.Xp).First().Title} · {row.Count()} candidates");
                    ImGui.TreePop();
                }
            }
            finally{ImGui.PopID();}
        }
        if(shift>0){var a=plan.Priority;(a[shift],a[shift-1])=(a[shift-1],a[shift]);plan.OrderMode=6;change=true;}
        if(blocker.Length>0)Label(blocker);
        if(!plan.Teleport)Label("Leveling is limited to the current territory. Enable travel below for other regions.");
        Label("Estimates include travel, carried stock and crafting time. Prices and HQ rates may be incomplete.");
        ImGui.BeginDisabled(!Editing);
        Policies();
        ImGui.InputTextWithHint("##levelPreset","Leveling profile name",ref preset,50);
        if(ImGui.Button("Save Leveling Profile") && preset.Trim().Length>0)
        {plan.AutoLevel=true;state.Presets[preset.Trim()]=plan.Copy();change=true;}
        Fit("Start Leveling Queue");
        if(ImGui.Button("Start Leveling Queue")){plan.AutoLevel=true;requestedStart="Level";change=true;}
        ImGui.EndDisabled();
        if(change){nextRanking=liveUntil=0;Persist();}
    }

    private static void AllowancePage()
    {
        DrawBudget();
        Label($"Completed · {state.CompletedDay} today · {state.CompletedWeek} this week");
        ImGui.BeginDisabled(!Editing);
        bool edit=Number("Allowances to keep",ref plan.Reserve,100);
        edit|=Number("Spend at most",ref plan.Spend,9999);
        edit|=Number("Daily reward limit",ref plan.Daily,9999);
        edit|=Number("Weekly reward limit",ref plan.Weekly,9999);
        edit|=Number("Run for minutes",ref plan.SessionMinutes,10080);
        edit|=Number("Net gil target",ref plan.NetTarget,999999999);
        edit|=Number("Failed alternatives limit",ref plan.FailLimit,20);
        bool timed=plan.StopHour>=0;
        if(ObsidianStyle.Checkbox("Stop at local time",ref timed)){plan.StopHour=timed?22:-1;edit=true;}
        if(timed)edit|=Number("Local hour (0–23)",ref plan.StopHour,23);
        edit|=ObsidianStyle.Checkbox("Pause at reserve until manually resumed",ref plan.PauseAtReserve);
        if(plan.PauseAtReserve)plan.WaitReserve=false;
        edit|=ObsidianStyle.Checkbox("Prepare one fixed delivery batch while waiting",ref plan.AdvancePrep);
        Label("Advance preparation requires Wait, a manual queue and a production-enabled start. Leveling waits to confirm the next route.");
        edit|=ObsidianStyle.Checkbox("Wait for allowance recovery at reserve",ref plan.WaitReserve);
        edit|=ObsidianStyle.Checkbox("Resume interrupted work after login",ref state.ResumeAfterReload);
        edit|=ObsidianStyle.Checkbox("Repeat on allowance recovery",ref plan.Recurring);
        if(plan.WaitReserve)plan.PauseAtReserve=false;
        if(plan.Recurring)
        {
            edit|=Number("Start at",ref plan.StartAt,100);
            edit|=Number("Stop at",ref plan.EndAt,99);
        }
        ImGui.EndDisabled();
        if(plan.Recurring)edit|=ObsidianStyle.Checkbox("Arm recurring starts for this character",ref state.Armed);
        else if(state.Armed){state.Armed=false;edit=true;}
        Label("Zero disables a limit. A recurring run needs both switches. Stop disarms the schedule.");
        if(edit){plan.Normalize();Persist();}
    }

    private static void TrackerPage()
    {
        bool changed=ObsidianStyle.Checkbox("Show live tracker",ref state.Tracker);
        changed|=ObsidianStyle.Checkbox("Lock tracker position",ref state.Locked);
        Label("Drag the title bar to move the unlocked tracker. Closing it keeps your run active.");
        if(changed)Persist();
    }

    private static long goalRefresh;
    private static string goalCounter="";
    private static unsafe void GoalPage()
    {
        var book=FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement.Instance();
        bool known=book!=null && book->IsLoaded();
        if(!known)Label("Achievement status unknown. Open your game Achievements window to refresh it.");
        ImGui.InputTextWithHint("##goalQuery","Achievement name or ID",ref goalQuery,80);
        if(plan.Goal>0 && atlas!.Achievements.TryGetValue((uint)plan.Goal,out var name))
        {
            uint id=(uint)plan.Goal;
            if(Environment.TickCount64>=goalRefresh)
            {
                goalRefresh=Environment.TickCount64+3000;goalCounter="";
                try
                {
                    var gate=host.plugin.GetIpcSubscriber<uint,string>("Sentinel.SentinelGoals.LeveProgress.v1");
                    if(gate.HasFunction)goalCounter=gate.InvokeFunc(id)??"";
                }catch{}
            }
            var progress=goalCounter.Split('|');
            int left=progress.Length==2 && int.TryParse(progress[0],out var have) && have>=0 &&
                int.TryParse(progress[1],out var total) && total>0 ? Math.Max(0,total-have) : -1;
            bool complete=known && Complete(plan.Goal);
            Label($"{name} · "+(complete?"Complete":left>=0?$"{left} remaining":"Count unavailable"));
            if(ImGui.Button("Open in Goals"))TryOpen("Sentinel.SentinelGoals.Achievement.v1",id);
            Fit("Clear stop condition");if(Editing && ImGui.Button("Clear stop condition")){plan.Goal=0;Persist();return;}
            Label(atlas.GoalDescriptions.GetValueOrDefault(id,""));
            bool unique=atlas.UniqueGoals.Contains(id);
            var matches=atlas.Rows.Values.Where(e=>e.Goals.Contains(id) && e.Prepared && e.Cost==1 &&
                (!unique || !History(e.Id) && !plan.Items.Contains(e.Id)))
                .OrderBy(e=>History(e.Id)).ThenByDescending(StockReady).ThenByDescending(e=>e.Issuer?.Point.Territory==client.Territory).ToArray();
            Label($"{matches.Length} supported candidates. Review the achievement conditions before starting. Verified completion stops new pickups.");
            ImGui.BeginDisabled(!Editing || complete || matches.Length==0);
            if(ImGui.Button("Add to Leves Queue"))Append(matches[0].Id.ToString());
            Fit("Prepare Achievement Route");
            if(ImGui.Button("Prepare Achievement Route"))
            {
                int pending=plan.Items.Count(i=>atlas.Rows.TryGetValue(i,out var e)&&e.Goals.Contains(id));
                int count=Math.Min(250-plan.Items.Count,left>0 && (unique||atlas.CountGoals.Contains(id))?left-pending:1);
                if(count>0)Append(string.Join(",",unique?matches.Take(count).Select(x=>x.Id):Enumerable.Repeat(matches[0].Id,count)));
            }
            ImGui.EndDisabled();
            if(ImGui.Button("Calculate allowances and materials")){previewRequested=true;tab=6;}
            ImGui.BeginDisabled(!known || complete || !Editing || plan.Items.Count==0 || plan.Items.Any(i=>!atlas.Rows.TryGetValue(i,out var match) || !match.Goals.Contains(id) || unique && History(i)));
            if(ImGui.Button("Start Achievement Workflow"))requestedStart="Full";
            ImGui.EndDisabled();
            ImGui.Separator();
        }
        ImGui.BeginDisabled(!Editing);
        foreach(var pair in atlas!.Achievements.Where(x=>x.Value.Contains(goalQuery,StringComparison.OrdinalIgnoreCase)||x.Key.ToString().Contains(goalQuery)))
        {
            string status=!known?"Unknown":Complete((int)pair.Key)?"Complete":"Open";
            if(ImGui.Selectable($"{pair.Value} · {status}##goal{pair.Key}",plan.Goal==pair.Key))
            {plan.Goal=(int)pair.Key;goalRefresh=0;Persist();ClearFilter();}
        }
        ImGui.EndDisabled();
    }
}
