using System.Reflection;
using System.Runtime.CompilerServices;
using Dalamud.Bindings.ImGui;

internal static class LeveSurfaceTests
{
    private const BindingFlags Static=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static;
    internal static unsafe void Run(Type world, Assembly ui)
    {
        FieldInfo Field(string name)=>world.GetField(name,Static) ?? throw new MissingFieldException(name);
        // Keep the real game client detached. The editable state needs only the
        // default idle phase field of Workflow. No service constructors are run.
        if ((bool)Field("loaded").GetValue(null)! || Field("atlas").GetValue(null)!=null)
            throw new Exception("Expected offline test fixture");
        var hostField=Field("host");
        var host=RuntimeHelpers.GetUninitializedObject(hostField.FieldType);
        var workflow=host.GetType().GetField("workflow")!;
        workflow.SetValue(host,RuntimeHelpers.GetUninitializedObject(workflow.FieldType));
        var stateField=Field("state");
        var original=stateField.GetValue(null);
        var sections=new[]{"NavigationTabs","QueuePolicies","Policies","ProfileTools","TrackerPage","MaterialsPage"};
        var pages=sections.Select(name=>world.GetMethod(name,Static)!.CreateDelegate<Action>()).ToArray();
        var themes=(System.Collections.IEnumerable)ui.GetType("SentinelCore.UI.ThemeSpec",true)!.GetProperty("BuiltIns")!.GetValue(null)!;
        var preview=ui.GetType("SentinelCore.UI.Appearance",true)!.GetMethod("Preview")!;
        var push=ui.GetType("SentinelCore.UI.ObsidianStyle",true)!.GetMethod("Push")!;
        var publish=ui.GetType("SentinelCore.UI.EmbeddedTheme",true)!.GetMethod("Publish")!;
        var drawHub=world.GetMethod("DrawHubSection",Static)!.CreateDelegate<Func<string,Func<bool>,bool>>();
        var tracker=world.GetMethod("TrackerPage",Static)!.CreateDelegate<Action>();
        var originalHubTab=Field("hubTab").GetValue(null);
        int count=0,styles=0;
        var ctx=ImGui.CreateContext();
        try
        {
            hostField.SetValue(null,host);
            var io=ImGui.GetIO();
            io.IniFilename=null;io.LogFilename=null;
            io.DisplaySize=new(1600,1200);io.DeltaTime=1f/60;
            io.Fonts.AddFontDefault();
            if(!io.Fonts.Build()) throw new Exception("Font atlas unavailable");
            // Enter the production Hub scope without connecting to the game.
            // Supply only the offline tracker controls in place of the live game index.
            var demo=Activator.CreateInstance(stateField.FieldType,true)!;
            stateField.SetValue(null,demo);
            demo.GetType().GetField("Tracker")!.SetValue(demo,true);
            var spec=ui.GetType("SentinelCore.UI.ThemeSpec",true)!;
            var palette=Activator.CreateInstance(spec)!;
            const uint marker=0xe34de3;
            spec.GetProperty("Toggle")!.SetValue(palette,marker);
            ImGui.NewFrame();
            ImGui.SetNextWindowSize(new(600,500));
            ImGui.Begin("Hub");
            ImGui.BeginChild("Tracker");
            IDisposable publication;
            using((IDisposable)preview.Invoke(null,[palette])!)
                publication=(IDisposable)publish.Invoke(null,[2,true])!;
            var draw=ImGui.GetWindowDrawList();
            int trackerStart=draw.VtxBuffer.Size;
            using(publication)
                if(!drawHub("tracker",()=>{tracker();return true;}))throw new Exception("Tracker was unavailable");
            bool painted=false;
            for(int i=trackerStart;i<draw.VtxBuffer.Size;i++)painted|=(draw.VtxBuffer[i].Col&0xffffff)==marker;
            if(!painted || (bool)Field("insideHub").GetValue(null)! ||
                (bool)ui.GetType("SentinelCore.UI.ObsidianStyle")!.GetProperty("Active")!.GetValue(null)!)
                throw new Exception("Leves did not apply and release the Hub switch style");
            ImGui.EndChild();
            ImGui.End();
            ImGui.Render();
            foreach(var theme in themes)
            {
                styles++;
                using var appearance=(IDisposable)preview.Invoke(null,[theme])!;
                foreach(int width in new[]{460,1190})
                foreach(bool active in new[]{false,true})
                {
                    var state=Activator.CreateInstance(stateField.FieldType,true)!;
                    stateField.SetValue(null,state);
                    state.GetType().GetField("Active")!.SetValue(state,active);
                    var plan=state.GetType().GetProperty("Selected")!.GetValue(state)!;
                    plan.GetType().GetField("UpgradeGear")!.SetValue(plan,active);
                    for(int i=0;i<pages.Length;i++)
                    {
                        ImGui.NewFrame();
                        var before=(ctx.StyleVarStack.Size,ctx.ColorStack.Size,ctx.FontStack.Size,ctx.CurrentWindowStack.Size);
                        using((IDisposable)push.Invoke(null,[null,null,1f])!)
                        {
                            ImGui.SetNextWindowPos(new(10,10));
                            ImGui.SetNextWindowSize(new(width,1040));
                            ImGui.Begin("Leves");
                            ImGui.BeginChild(sections[i]);
                            float start=ImGui.GetCursorPosY();
                            pages[i]();
                            if(ImGui.GetCursorPosY()<=start)throw new Exception("Empty controls on "+sections[i]);
                            ImGui.EndChild();
                            ImGui.End();
                        }
                        if(before!=(ctx.StyleVarStack.Size,ctx.ColorStack.Size,ctx.FontStack.Size,ctx.CurrentWindowStack.Size))
                            throw new Exception("Unbalanced stacks on "+sections[i]);
                        ImGui.Render();
                        if(ImGui.GetDrawData().TotalVtxCount<10)throw new Exception("Missing render for "+sections[i]);
                        count++;
                    }
                    if((bool)state.GetType().GetField("Active")!.GetValue(state)! != active ||
                        !string.IsNullOrEmpty((string?)Field("requestedStart").GetValue(null)))
                        throw new Exception("Rendering requested a start or changed the queue");
                }
            }
        }
        finally
        {
            hostField.SetValue(null,null);
            stateField.SetValue(null,original);
            Field("hubTab").SetValue(null,originalHubTab);
            ImGui.DestroyContext(ctx);
        }
        if(count==0)throw new Exception("No themes exercised");
        Console.WriteLine($"PASS {count} native Leves control frames across {styles} themes, two widths and idle/active states. Materials used an empty offline queue.");
    }
}
