using System;
using System.Linq;
using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace SentinelLeves;

public static partial class World
{
    private static string newName="";
    private static void ProfileTools()
    {
        ImGui.Combo("Starting profile",ref presetKind,presets,presets.Length);
        if(ImGui.Button("Apply to current queue"))
        {
            var next=new Plan{Items=plan.Items.ToList(),Reserve=plan.Reserve,Spend=plan.Spend,Limit=plan.Limit,MinGil=plan.MinGil};
            switch(presetKind)
            {
                case 0: next.Mode=6;next.Items=next.Items.OrderByDescending(i=>atlas!.Rows[i].Gil).ToList();break;
                case 1: next.Mode=2;next.Items=next.Items.OrderByDescending(i=>atlas!.Rows[i].Xp).ToList();break;
                case 2: next.Goal=plan.Goal;tab=8;break;
                case 3: next.Recurring=true;next.EndAt=80;next.StartAt=97;break;
                case 4:case 5: next.AutoLevel=true;Array.Fill(next.Targets,MaxLevel,presetKind==4?0:8,presetKind==4?8:3);tab=5;break;
                case 6: next.Items=next.Items.Where(i=>atlas!.Rows[i].Category==4).ToList();break;
                case 7: next.StockOnly=true;next.ReadyFirst=true;break;
                case 8: next.Mode=5;next.ReadyFirst=true;break;
                case 9: next.Fare=0;next.Mode=4;break;
                case 10:next.PrepareAll=true;next.AutoWorkshop=true;next.AllDeliveries=true;tab=6;break;
            }
            state.Selected=next;state.Armed=false;nextRanking=0;
            preset=presets[presetKind];review=null;Persist();ClearFilter();
        }
        Fit("Export current");
        if(ImGui.Button("Export current"))ImGui.SetClipboardText(JsonSerializer.Serialize(plan,State.Json));
        Fit("Import for review");
        if(ImGui.Button("Import for review"))
        {
            try
            {
                var raw=ImGui.GetClipboardText();
                if(raw.Length>16384)throw new FormatException();
                var p=JsonSerializer.Deserialize<Plan>(raw,State.Json)??throw new FormatException();
                if(p.Items==null || p.Items.Count>250 || p.Items.Any(id=>!atlas!.Rows.ContainsKey(id)))throw new FormatException();
                p.Normalize();
                p.Buy=p.Gather=p.Hunt=p.AutoEquip=p.BetterSet=p.Supporting=p.Teleport=p.AllowLarge=p.Storage=false;
                p.UpgradeGear=p.AdvancePrep=p.AutoWorkshop=p.AssistPartial=p.Loop=p.AutoLevel=p.Recurring=false;
                p.MaxGil=0;
                state.Selected=p;state.Armed=state.ResumeAfterReload=false;
                nextRanking=0;review=null;Persist();ClearFilter();message="Imported for review. Recheck permissions and limits.";
            }catch{message="Invalid Leves profile or unrecognized leve ID.";}
        }
        ImGui.InputTextWithHint("##newName","New profile name",ref newName,50);
        var key=newName.Trim();
        ImGui.BeginDisabled(key.Length==0 || state.Presets.ContainsKey(key));
        if(ImGui.Button("Duplicate current")){state.Presets[key]=plan.Copy();Persist();}
        if(state.Presets.ContainsKey(preset))
        {
            Fit("Rename saved profile");
            if(ImGui.Button("Rename saved profile"))
            {state.Presets[key]=state.Presets[preset];state.Presets.Remove(preset);preset=key;Persist();}
        }
        ImGui.EndDisabled();
        Label("Applying a starting profile resets permissions and can filter or reorder your queue. Save a copy first to keep it.");
        ImGui.Separator();
    }
}
