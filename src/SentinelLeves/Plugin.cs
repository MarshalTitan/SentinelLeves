using System;
using System.Collections.Generic;
using System.IO;
using Dalamud.Game;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using Lumina.Data;
using SentinelCore.Diagnostics;
using SentinelCore.UI;

namespace SentinelLeves;

public sealed class Plugin : IDalamudPlugin, IDisposable
{
    public readonly IDalamudPluginInterface plugin;

    private readonly IFramework framework;

    private readonly ICommandManager commands;

    public readonly IPluginLog log;

    public readonly GameClient client;

    public readonly SentinelSignals signals;

    private readonly ICallGateProvider<bool>? busy;

    public readonly Workflow workflow;

    public readonly LevesWindow window;

    private readonly WindowSystem windows = new WindowSystem("SentinelLeves");

    private long nextTick;

    public Plugin(IDalamudPluginInterface plugin, IFramework framework, ICommandManager commands, IPluginLog log, IClientState state, ICondition condition, IPlayerState playerState, IObjectTable objects, ITargetManager target, IGameGui gui, IDataManager data, ITextureProvider textures)
    {
        Plugin plugin2 = this;
        this.plugin = plugin;
        this.framework = framework;
        this.commands = commands;
        this.log = log;
        Settings config = (plugin.GetPluginConfig() as Settings) ?? new Settings();
        Settings settings = config;
        if (settings.Design == null)
        {
            ObsidianOptions obsidianOptions = (settings.Design = new ObsidianOptions());
        }
        settings = config;
        if (settings.Leves == null)
        {
            List<ushort> list = (settings.Leves = new List<ushort>());
        }
        settings = config;
        if (settings.BossPreset == null)
        {
            string text = (settings.BossPreset = "");
        }
        Language language = data.Language switch
        {
            ClientLanguage.Japanese => Language.Japanese,
            ClientLanguage.German => Language.German,
            ClientLanguage.French => Language.French,
            _ => Language.English,
        };
        LeveCatalog catalog = new LeveCatalog(data.GameData, language);
        client = new GameClient(plugin, state, condition, playerState, objects, target, gui, catalog);
        client.ConfigureObstacleFlight(config);
        workflow = new Workflow(client, TimeProvider.System);
        signals = new SentinelSignals(plugin, SignalSource.Leves);
        window = new LevesWindow(config, catalog, client, workflow, Start, Stop, delegate
        {
            plugin.SavePluginConfig(config);
        }, new SentinelPluginCrest(textures, Path.Combine(plugin.AssemblyLocation.DirectoryName, "assets", "leves-crest.png")))
        {
            Fonts = new ObsidianFonts(plugin)
        };
        windows.AddWindow(window);
        plugin.UiBuilder.Draw += windows.Draw;
        plugin.UiBuilder.OpenMainUi += Open;
        plugin.UiBuilder.OpenConfigUi += Open;
        framework.Update += Update;
        commands.AddHandler("/sentinelleves", new CommandInfo(Command)
        {
            HelpMessage = "Open Sentinel Leves. Use /sentinelleves stop to stop a run."
        });
        try
        {
            ICallGateProvider<bool> ipcProvider = plugin.GetIpcProvider<bool>("SentinelLeves.Workflow.IsBusy");
            ipcProvider.RegisterFunc(() => World.Busy(plugin2.workflow.Running));
            busy = ipcProvider;
        }
        catch
        {
            signals.Emit(SignalKind.DependencyFailed);
        }
        World.Attach(this, data, playerState, objects, textures);
    }

    public void Dispose()
    {
        World.Detach();
        commands.RemoveHandler("/sentinelleves");
        plugin.UiBuilder.Draw -= windows.Draw;
        plugin.UiBuilder.OpenMainUi -= Open;
        plugin.UiBuilder.OpenConfigUi -= Open;
        framework.Update -= Update;
        try
        {
            busy?.UnregisterFunc();
        }
        catch
        {
        }
        Stop();
        client.nav.Provider.Dispose();
        signals.Dispose();
        windows.RemoveAllWindows();
        window.Dispose();
    }

    private void Open()
    {
        window.OpenExpanded();
    }

    private void Command(string _, string args)
    {
        if (args.Trim().Equals("stop", StringComparison.OrdinalIgnoreCase))
        {
            Stop();
        }
        else
        {
            Open();
        }
    }

    public void Start(RunSettings settings)
    {
        if (World.DenyStart())
        {
            return;
        }
        try
        {
            if (!client.Prepare(settings, out string message))
            {
                signals.Emit(SignalKind.Rejected);
                workflow.Stop(message);
            }
            else if (workflow.Start(settings))
            {
                signals.Emit(SignalKind.Started);
                signals.Emit(SignalKind.Busy);
                ReportPhase();
            }
            else
            {
                signals.Emit(SignalKind.Rejected);
            }
        }
        catch (Exception ex)
        {
            signals.Emit(SignalKind.Error);
            log.Error(ex, "Sentinel Leves could not start.");
            workflow.Stop("Start checks failed (" + ex.GetType().Name + "). Check the MappingTheRealm connection and plugin log.");
        }
    }

    public void Stop()
    {
        World.Cancel();
        client.nav.Provider.Release();
        if (workflow.Running)
        {
            workflow.Stop();
            signals.Emit(SignalKind.Stopped);
        }
        else
        {
            client.ReleaseControls();
        }
    }

    private void Update(IFramework _)
    {
        client.nav.Tick();
        if (World.Hold())
        {
            return;
        }
        long tickCount = Environment.TickCount64;
        if (!workflow.Running || tickCount < nextTick)
            return;
        nextTick = tickCount + 160;
        if (client.nav.Provider.Blocked || !client.nav.Provider.Reserve("Levequests"))
        {
            workflow.MovementBlocked();
            return;
        }
        Phase phase = workflow.Phase;
        bool waiting = workflow.Waiting;
        int num = workflow.Pending + workflow.AwaitingReward;
        int completed = workflow.Completed;
        try
        {
            workflow.Tick();
        }
        catch (Exception ex)
        {
            if (!waiting)
            {
                signals.Emit(SignalKind.Error);
            }
            log.Error(ex, "Sentinel Leves waiting during {Phase}.", workflow.Phase);
            try
            {
                workflow.Defer("Plugin integration unavailable (" + ex.GetType().Name + "). See the Dalamud log.");
            }
            catch (Exception exception)
            {
                log.Error(exception, "Could not release all controls.");
            }
        }
        finally
        {
            if (workflow.Completed > completed)
            {
                signals.Emit(SignalKind.LeveCompleted);
            }
            if (workflow.Pending + workflow.AwaitingReward != num)
            {
                signals.Emit(SignalKind.QueueCount, workflow.Pending + workflow.AwaitingReward);
            }
            if (workflow.Phase != phase)
            {
                ReportPhase();
            }
            if (workflow.Running && waiting != workflow.Waiting)
            {
                signals.Emit(workflow.Waiting ? SignalKind.Waiting : SignalKind.Resumed);
            }
        }
    }

    private void ReportPhase()
    {
        switch (workflow.Phase)
        {
        case Phase.Pickup:
        case Phase.StartPoint:
        case Phase.Return:
            signals.Emit(SignalKind.NavigationRequested);
            break;
        case Phase.Accept:
        case Phase.Initiate:
        case Phase.Reward:
            signals.Emit(SignalKind.Arrived);
            break;
        case Phase.Fight:
            signals.Emit(SignalKind.CombatStarted);
            break;
        case Phase.SettleResult:
            signals.Emit(SignalKind.CombatEnded);
            break;
        case Phase.Finished:
            signals.Emit(SignalKind.ActivityCompleted);
            signals.Emit(SignalKind.Idle);
            break;
        case Phase.Stopped:
            signals.Emit(SignalKind.Stopped);
            break;
        default:
            signals.Emit(SignalKind.StateChanged, (int)workflow.Phase);
            break;
        }
    }
}
