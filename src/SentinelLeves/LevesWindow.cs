using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using SentinelCore.UI;

namespace SentinelLeves;

public sealed class LevesWindow : Window, IDisposable
{
    private static readonly SentinelModernNavItem[] Pages = new SentinelModernNavItem[3]
    {
        new SentinelModernNavItem("run", "▶", "Run"),
        new SentinelModernNavItem("settings", "⚙", "Settings"),
        new SentinelModernNavItem("diagnostics", "≡", "Diagnostics")
    };

    private static readonly ObsidianPage[] ObsidianPages = new ObsidianPage[3]
    {
        new ObsidianPage(0, "Run", ObsidianIcon.Play),
        new ObsidianPage(1, "Settings", ObsidianIcon.Gear),
        new ObsidianPage(2, "Diagnostics", ObsidianIcon.Pulse)
    };

    private ObsidianStyle.Scope obsidianScope;

    private bool usingObsidian;

    public readonly Settings settings;

    public readonly LeveCatalog catalog;

    private readonly GameClient client;

    private readonly Workflow workflow;

    private readonly Action<RunSettings> start;

    private readonly Action stop;

    private readonly Action save;

    private readonly SentinelPluginCrest crest;

    private bool collapsed;

    private Vector2 expandedSize = new Vector2(690f, 565f);

    private Vector2? pendingSize;

    private static readonly Vector2 Minimum = new Vector2(465f, 405f);

    private static readonly Vector2 Maximum = new Vector2(1500f, 1200f);

    private readonly SentinelModernAppShellState shell = new SentinelModernAppShellState();

    private readonly SentinelModernStyleScope style = new SentinelModernStyleScope();

    public readonly LeveRoute[] routes;

    public string page = "run";

    private string filter = "";

    private bool localOnly = true;

    public ObsidianFonts? Fonts { get; init; }

    private float HeaderHeight
    {
        get
        {
            if (Appearance.Resolve(settings.Theme) != Obsidian.Theme)
            {
                return SentinelModernAppLayoutOptions.Compact.HeaderHeight;
            }
            return 48f;
        }
    }

    public LevesWindow(Settings settings, LeveCatalog catalog, GameClient client, Workflow workflow, Action<RunSettings> start, Action stop, Action save, SentinelPluginCrest crest)
        : base("Sentinel Leves###SentinelLeves", SentinelModernWindowChrome.UseCustomHeader(ImGuiWindowFlags.NoCollapse))
    {
        this.settings = settings;
        this.catalog = catalog;
        this.client = client;
        this.workflow = workflow;
        this.start = start;
        this.stop = stop;
        this.save = save;
        this.crest = crest;
        routes = (from x in catalog.Load()
            orderby x.Pickup.Territory
            select x).ThenBy<LeveRoute, string>((LeveRoute x) => x.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        base.Size = new Vector2(690f, 565f);
        base.SizeCondition = ImGuiCond.FirstUseEver;
        base.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = Minimum,
            MaximumSize = Maximum
        };
    }

    public override void PreDraw()
    {
        usingObsidian = Appearance.Resolve(settings.Theme) == Obsidian.Theme;
        style.PushAppShell(ImGuiHelpers.GlobalScale);
        obsidianScope = (usingObsidian ? ObsidianStyle.Push(settings.Design, Fonts) : default(ObsidianStyle.Scope));
        base.Flags = SentinelModernWindowChrome.UseCustomHeader((ImGuiWindowFlags)(0x20 | (collapsed ? 258 : 0)));
        if (usingObsidian)
        {
            base.Flags |= ImGuiWindowFlags.NoBackground;
        }
        SentinelWindowOpacity.Prepare(settings.WindowOpacity, customCanvas: true);
        float headerHeight = HeaderHeight;
        base.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = (collapsed ? new Vector2(Minimum.X, headerHeight) : Minimum),
            MaximumSize = (collapsed ? new Vector2(Maximum.X, headerHeight) : Maximum)
        };
        Vector2? vector = pendingSize;
        if (vector.HasValue)
        {
            Vector2 valueOrDefault = vector.GetValueOrDefault();
            base.Size = valueOrDefault;
            base.SizeCondition = ImGuiCond.Always;
            pendingSize = null;
        }
        else
        {
            if (usingObsidian && !collapsed)
            {
                base.Size = Vector2.Clamp(ImGui.GetIO().DisplaySize / ImGuiHelpers.GlobalScale - new Vector2(32f), Minimum, new Vector2(924f, 658f));
            }
            base.SizeCondition = ImGuiCond.FirstUseEver;
        }
    }

    public void OpenExpanded()
    {
        if (collapsed)
        {
            ToggleCollapse();
        }
        base.IsOpen = true;
    }

    private void ToggleCollapse()
    {
        collapsed = !collapsed;
        pendingSize = (collapsed ? new Vector2(expandedSize.X, HeaderHeight) : expandedSize);
    }

    private static void DrawDefaultCrest(SentinelModernIconDrawContext context)
    {
        Vector2 pos = (context.Minimum + context.Maximum - ImGui.CalcTextSize("L")) * 0.5f;
        ImGui.GetWindowDrawList().AddText(pos, ImGui.GetColorU32(ImGuiCol.Text), "L");
    }

    public void Dispose()
    {
        shell.Dispose();
        style.Dispose();
        Fonts?.Dispose();
    }

    public override void PostDraw()
    {
        obsidianScope.Dispose();
        obsidianScope = default(ObsidianStyle.Scope);
        style.Pop();
    }

    public override void Draw()
    {
        if (!collapsed)
        {
            expandedSize = ImGui.GetWindowSize() / ImGuiHelpers.GlobalScale;
        }
        if (usingObsidian)
        {
            string text = page;
            int num = ((text == "settings") ? 1 : ((text == "diagnostics") ? 2 : 0));
            int index = num;
            string status = (World.IsPaused ? "Paused" : workflow.Waiting ? "Waiting" : (workflow.Running ? "Running" : ((workflow.Phase == Phase.Stopped) ? "Stopped" : "Ready")));
            uint color = (workflow.Waiting ? 16762460u : ((workflow.Phase == Phase.Stopped) ? 13357268u : 5304757u));
            ObsidianWindow.Draw("Sentinel Leves", ImGuiHelpers.GlobalScale, settings.Design, new SentinelWindowOpacity(settings.WindowOpacity, delegate(float value)
            {
                settings.WindowOpacity = value;
            }, save), collapsed, ToggleCollapse, delegate
            {
                base.IsOpen = false;
            }, status, ObsidianPages, index, delegate(int next)
            {
                page = Pages[next].Id;
            }, [new ObsidianSignal(status, color, workflow.Status)], delegate(ObsidianCanvas canvas)
            {
                canvas.Text(ObsidianPages[index].Label, 6f, 42f, 34f, canvas.Width - 196f, 16119543u, bold: true);
                canvas.Pill(status, canvas.Width - 177f, 20f, 174f, 44f, color, dot: true);
                canvas.Cursor(4f, 82f);
                DrawPage();
            });
            return;
        }
        SentinelModernAppShell.Draw(new SentinelModernAppShellOptions("sentinelleves", "Sentinel Leves", page)
        {
            Layout = SentinelModernAppLayoutOptions.Compact,
            DrawPluginIcon = delegate(SentinelModernIconDrawContext context)
            {
                crest.Draw(context, DrawDefaultCrest);
            },
            WindowOpacity = new SentinelWindowOpacity(settings.WindowOpacity, delegate(float value)
            {
                settings.WindowOpacity = value;
            }, save),
            CanvasOpacity = SentinelWindowOpacity.Normalize(settings.WindowOpacity),
            RequestCollapse = ToggleCollapse,
            CollapseTooltip = (collapsed ? "Expand" : "Minimize"),
            IsCollapsed = collapsed,
            Status = new SentinelModernStatusPillOptions(World.IsPaused ? "Paused" : workflow.Waiting ? "Waiting" : (workflow.Running ? "Running" : ((workflow.Phase == Phase.Stopped) ? "Stopped" : "Ready"))),
            RequestClose = delegate
            {
                base.IsOpen = false;
            },
            EnableWindowDragging = true,
            DeltaTime = ImGui.GetIO().DeltaTime,
            Scale = ImGuiHelpers.GlobalScale
        }, shell, Pages, delegate(string selected)
        {
            page = selected;
        }, delegate
        {
            if (!collapsed)
            {
                DrawPage();
            }
        });
    }

    private void DrawPage()
    {
        if (World.Render())
        {
            return;
        }
        if (page == "settings")
        {
            DrawSettings();
            return;
        }
        if (page == "diagnostics")
        {
            ImU8String text = new ImU8String(8, 1);
            text.AppendLiteral("State · ");
            text.AppendFormatted(Workflow.Title(workflow.Phase));
            ImGui.TextUnformatted(text);
            ImGui.TextWrapped(workflow.Status);
            ImU8String text2 = new ImU8String(30, 2);
            text2.AppendLiteral("Territory · ");
            text2.AppendFormatted(client.Territory);
            text2.AppendLiteral("   Journal · ");
            text2.AppendFormatted(client.JournalCount);
            text2.AppendLiteral(" / 16");
            ImGui.TextWrapped(text2);
            ImU8String text3 = new ImU8String(33, 2);
            text3.AppendLiteral("In field · ");
            text3.AppendFormatted(workflow.Pending);
            text3.AppendLiteral("   Awaiting rewards · ");
            text3.AppendFormatted(workflow.AwaitingReward);
            ImGui.TextWrapped(text3);
            ImU8String text4 = new ImU8String(9, 1);
            text4.AppendLiteral("Combat · ");
            text4.AppendFormatted(LeveRules.CombatMode(settings.ManualCombat, settings.UseBossMod, settings.BossPreset));
            ImGui.TextWrapped(text4);
            if (client.EncounterDetail.Length > 0)
            {
                ImGui.TextWrapped(client.EncounterDetail);
                if (client.AutoAttackDetail.Length > 0) ImGui.TextWrapped(client.AutoAttackDetail);
            }
            ImU8String text5 = new ImU8String(26, 1);
            text5.AppendLiteral("Supported in-zone leves · ");
            text5.AppendFormatted(routes.Count((LeveRoute r) => r.Pickup.Territory == client.Territory));
            ImGui.TextWrapped(text5);
            ImGui.Separator();
            {
                foreach (string item in workflow.History.Reverse())
                {
                    ImGui.TextWrapped(item);
                }
                return;
            }
        }
        string runStatus = World.IsPaused ? World.PauseReason : workflow.Status;
        if (usingObsidian)
        {
            SentinelStatusCard.Draw("run", "Battleleves", World.IsPaused ? "Paused" : Workflow.Title(workflow.Phase), World.IsPaused || workflow.Waiting ? SentinelCardTone.Warning : (workflow.Running ? SentinelCardTone.Enabled : SentinelCardTone.Neutral), ObsidianStyle.Scale, runStatus);
        }
        else
        {
            ImGui.TextWrapped(runStatus);
        }
        if (workflow.Current.Length > 0)
        {
            ImGui.TextWrapped(workflow.Current);
        }
        int num = Math.Clamp(settings.Repeat, 1, 100);
        float fraction = Math.Clamp((float)workflow.Completed / (float)num, 0f, 1f);
        Vector2 sizeArg = new Vector2(-1f, 0f);
        ImU8String overlay = new ImU8String(11, 2);
        overlay.AppendFormatted(workflow.Completed);
        overlay.AppendLiteral(" / ");
        overlay.AppendFormatted(num);
        overlay.AppendLiteral(" claimed");
        ImGui.ProgressBar(fraction, sizeArg, overlay);
        string value = LeveRules.CombatMode(settings.ManualCombat, settings.UseBossMod, settings.BossPreset);
        if (client.Available)
        {
            int allowances = client.Allowances;
            int value2 = LeveRules.Spendable(allowances, Math.Clamp(settings.Reserve, 0, 100));
            ImU8String text6 = new ImU8String(31, 3);
            text6.AppendLiteral("Allowances · ");
            text6.AppendFormatted(allowances);
            text6.AppendLiteral("   Spendable · ");
            text6.AppendFormatted(value2);
            text6.AppendLiteral("   ");
            text6.AppendFormatted(value);
            ImGui.TextWrapped(text6);
        }
        if (workflow.Running)
        {
            ImU8String text7 = new ImU8String(39, 2);
            text7.AppendLiteral("Left to finish · ");
            text7.AppendFormatted(workflow.Pending);
            text7.AppendLiteral("   Awaiting rewards · ");
            text7.AppendFormatted(workflow.AwaitingReward);
            ImGui.TextWrapped(text7);
        }
        else if (!client.Available)
        {
            ImGui.TextWrapped("Log in and finish loading to start.");
        }
        else if (settings.Leves.Count == 0)
        {
            ImGui.TextWrapped("Select a leve below to enable Start.");
        }
        else if (num < settings.Leves.Count)
        {
            ImU8String text8 = new ImU8String(75, 2);
            text8.AppendLiteral("The run limit allows ");
            text8.AppendFormatted(num);
            text8.AppendLiteral(" of ");
            text8.AppendFormatted(settings.Leves.Count);
            text8.AppendLiteral(" selections. Raise it in Settings to collect more.");
            ImGui.TextWrapped(text8);
        }
        if (workflow.Running)
        {
            if (ImGui.Button(World.IsPaused ? "Resume" : "Pause"))
                World.TogglePause();
        }
        else
        {
            ImGui.BeginDisabled(settings.Leves.Count == 0 || !client.Available);
            if (ImGui.Button("Start"))
            {
                LeveRoute[] array = settings.Leves.Select((ushort num3) => routes.FirstOrDefault((LeveRoute leveRoute) => leveRoute.Id == num3)).OfType<LeveRoute>().DistinctBy((LeveRoute leveRoute) => leveRoute.Id)
                    .ToArray();
                start(new RunSettings(array, Math.Clamp(settings.Difficulty, 0, 4), num, Math.Clamp(settings.Reserve, 0, 100), settings.Fly, settings.UseBossMod ? settings.BossPreset.Trim() : "", (uint)Math.Max(0, settings.OpenerAction), settings.ManualCombat));
            }
            ImGui.EndDisabled();
        }
        ImGui.SameLine();
        ImGui.BeginDisabled(!workflow.Running);
        if (ImGui.Button("Stop"))
        {
            stop();
        }
        ImGui.EndDisabled();
        ImGui.Separator();
        ImGui.BeginDisabled(workflow.Running);
        if (client.Territory == 147 && ImGui.Button("Select Rurubana's four leves"))
        {
            ushort[] array2 = new ushort[4] { 646, 645, 643, 644 };
            foreach (ushort id in array2)
            {
                if (!settings.Leves.Contains(id) && routes.Any((LeveRoute leveRoute) => leveRoute.Id == id))
                {
                    settings.Leves.Add(id);
                }
            }
            save();
        }
        ObsidianStyle.Checkbox("Current territory only", ref localOnly);
        ImGui.SetNextItemWidth(-1f);
        ImGui.InputTextWithHint("##leve-filter", "Find a leve by title, ID, or levemete", ref filter, 100);
        LeveRoute[] array3 = routes;
        foreach (LeveRoute route in array3)
        {
            if (localOnly && client.Territory != route.Pickup.Territory)
            {
                continue;
            }
            string text9 = catalog.NpcName(route.Pickup.NpcId);
            if (filter.Length > 0 && !route.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) && !text9.Contains(filter, StringComparison.OrdinalIgnoreCase) && !route.Id.ToString().Contains(filter, StringComparison.Ordinal))
            {
                continue;
            }
            bool value3 = settings.Leves.Contains(route.Id);
            if (!ObsidianStyle.Checkbox($"{route.Name} · {text9}##leve-{route.Id}", ref value3))
            {
                continue;
            }
            if (value3)
            {
                settings.Leves.Add(route.Id);
            }
            else
            {
                settings.Leves.RemoveAll((ushort num3) => num3 == route.Id);
            }
            save();
        }
        ImGui.EndDisabled();
    }

    private static void FitControl(string label)
    {
        if (ObsidianStyle.Active)
        {
            float y = ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(label).X - ImGui.GetStyle().ItemInnerSpacing.X;
            ImGui.SetNextItemWidth(MathF.Max(72f * ObsidianStyle.Scale, y));
        }
    }

    private void DrawAppearance()
    {
        int theme = Appearance.Resolve(settings.Theme);
        if (usingObsidian)
        {
            ImGui.SetNextItemWidth(Math.Max(80f, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize("Window theme").X - ImGui.GetStyle().ItemInnerSpacing.X));
        }
        if (ObsidianStyle.SelectTheme(ref theme, classic: false))
        {
            settings.Theme = theme;
            save();
        }
        if (usingObsidian)
        {
            settings.Design.DrawTextSize(save);
            bool value = settings.Design.IconRail;
            if (ObsidianStyle.Checkbox("Icons only in sidebar", ref value))
            {
                settings.Design.IconRail = value;
                save();
            }
        }
    }

    internal void DrawObstacleFlight()
    {
        bool enabled = settings.FlyOverObstacles;
        if (ObsidianStyle.Checkbox("Fly over blocked routes", ref enabled))
        {
            settings.FlyOverObstacles = enabled;
            save();
        }
        ImGui.TextWrapped("If ground detours fail, mount and fly when permitted outside combat. This also applies to short trips.");
    }

    private void DrawSettings()
    {
        if (usingObsidian)
        {
            float num = ObsidianWindow.Unit(ImGui.GetWindowWidth(), ImGuiHelpers.GlobalScale);
            float x = ImGui.GetContentRegionAvail().X;
            float num2 = 3f * ImGui.GetFrameHeightWithSpacing() + ImGui.GetTextLineHeightWithSpacing() + 28f * num;
            ObsidianCanvas obsidianCanvas = new ObsidianCanvas(ImGui.GetCursorScreenPos(), num, x / num, 61f + num2 / num);
            obsidianCanvas.Card("Appearance", ObsidianIcon.Palette);
            obsidianCanvas.Cursor(16f, 73f);
            bool flag = ImGui.BeginChild("##Appearance", new Vector2(Math.Max(1f, x - 32f * num), num2 - 12f * num));
            try
            {
                if (flag)
                {
                    DrawAppearance();
                }
            }
            finally
            {
                ImGui.EndChild();
            }
            ImGui.Spacing();
            SentinelModernUi.SectionHeader("Battleleves");
        }
        else
        {
            DrawAppearance();
            ImGui.Separator();
        }
        ImGui.BeginDisabled(workflow.Running);
        int v = settings.Difficulty;
        int v2 = settings.Repeat;
        int v3 = settings.Reserve;
        bool value = settings.Fly;
        bool flag2 = settings.UseBossMod;
        bool flag3 = settings.ManualCombat;
        string buf = settings.BossPreset ?? "";
        int data = settings.OpenerAction;
        FitControl("Difficulty increase");
        bool flag4 = ImGui.SliderInt("Difficulty increase", ref v, 0, 4, "+%d");
        FitControl("Run reward limit");
        flag4 |= ImGui.SliderInt("Run reward limit", ref v2, 1, 100);
        FitControl("Allowances to save");
        flag4 |= ImGui.SliderInt("Allowances to save", ref v3, 0, 100);
        ImGui.TextWrapped("Pick up all available selections that fit the run limit and journal. Finish the batch, claim rewards together, then repeat.");
        if (client.Available)
        {
            int allowances = client.Allowances;
            int value2 = LeveRules.Spendable(allowances, Math.Clamp(v3, 0, 100));
            ImU8String text = new ImU8String(35, 3);
            text.AppendFormatted(allowances);
            text.AppendLiteral(" available · ");
            text.AppendFormatted(value2);
            text.AppendLiteral(" spendable · ");
            text.AppendFormatted(Math.Clamp(v3, 0, 100));
            text.AppendLiteral(" reserved");
            ImGui.TextWrapped(text);
        }
        flag4 |= ObsidianStyle.Checkbox("Use flight for long trips", ref value);
        DrawObstacleFlight();
        ImGui.Separator();
        ImGui.TextUnformatted("Combat");
        if (ImGui.RadioButton("Auto-attack", !flag3 && !flag2))
        {
            flag2 = (flag3 = false);
            flag4 = true;
        }
        if (ImGui.GetContentRegionAvail().X >= 370f * ObsidianStyle.Scale)
        {
            ImGui.SameLine();
        }
        if (ImGui.RadioButton("BossMod", flag2 && !flag3))
        {
            flag2 = true;
            flag3 = false;
            flag4 = true;
        }
        if (ImGui.GetContentRegionAvail().X >= 370f * ObsidianStyle.Scale)
        {
            ImGui.SameLine();
        }
        if (ImGui.RadioButton("Manual", flag3))
        {
            flag3 = true;
            flag2 = false;
            flag4 = true;
        }
        if (flag3)
        {
            ImGui.TextWrapped("Sentinel targets leve enemies and attackers during the leve and waits for you to fight.");
        }
        else if (flag2)
        {
            FitControl("BossMod preset");
            flag4 |= ImGui.InputText("BossMod preset", ref buf, 100);
            if (string.IsNullOrWhiteSpace(buf))
            {
                ImGui.TextWrapped("Empty preset. Start will use normal auto-attack and leave BossMod alone.");
            }
            else
            {
                FitControl("Optional opener action ID");
                flag4 |= ImGui.InputInt("Optional opener action ID", ref data);
                ImGui.TextWrapped("Choose a job rotation preset with automatic targeting and AI positioning off.");
            }
        }
        else
        {
            ImGui.TextWrapped("Fight attackers first, then leve enemies. Machinist shoots from up to 25 yalms away. If auto-attack stalls for 3.5 seconds on a verified defeat target, Machinist tries Split Shot.");
        }
        if (flag4)
        {
            settings.Difficulty = Math.Clamp(v, 0, 4);
            settings.Repeat = Math.Clamp(v2, 1, 100);
            settings.Reserve = Math.Clamp(v3, 0, 100);
            settings.Fly = value;
            settings.UseBossMod = flag2;
            settings.ManualCombat = flag3;
            settings.BossPreset = buf;
            settings.OpenerAction = Math.Max(data, 0);
            save();
        }
        ImGui.EndDisabled();
    }
}
