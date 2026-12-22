using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc.Exceptions;

namespace SentinelLeves;

internal sealed class CombatProvider(IDalamudPluginInterface plugin)
{
    private string? ownedPreset;

    public string Detail { get; private set; } = "Manual combat";

    private List<string> Active()
    {
        return plugin.GetIpcSubscriber<List<string>>("BossMod.Presets.GetActiveList").InvokeFunc();
    }

    private bool Check(string key)
    {
        return plugin.GetIpcSubscriber<bool>("BossMod." + key).InvokeFunc();
    }

    public bool Validate(string preset)
    {
        if (string.IsNullOrWhiteSpace(preset))
        {
            return true;
        }
        if (plugin.InstalledPlugins.Any(delegate(IExposedPlugin p)
        {
            bool flag = p.IsLoaded;
            if (flag)
            {
                bool flag2;
                switch (p.InternalName)
                {
                case "WrathCombo":
                case "RotationSolver":
                case "RotationSolverReborn":
                case "BossModReborn":
                    flag2 = true;
                    break;
                default:
                    flag2 = false;
                    break;
                }
                flag = flag2;
            }
            return flag;
        }))
        {
            Detail = "Disable Wrath Combo, Rotation Solver and BossMod Reborn before using BossMod rotation.";
            return false;
        }
        try
        {
            if (Check("AI.IsEnabled") || Check("Presets.GetForceDisabled") || Active().Count != 0)
            {
                Detail = "Turn off BossMod AI positioning, force disable and active presets before starting.";
                return false;
            }
            if (plugin.GetIpcSubscriber<List<string>>("BossMod.Presets.ListAll").InvokeFunc().Contains<string>(preset, StringComparer.Ordinal))
            {
                return true;
            }
            Detail = "BossMod preset '" + preset + "' is unavailable.";
        }
        catch (Exception ex)
        {
            Detail = "BossMod IPC unavailable: " + ex.GetType().Name + ".";
        }
        return false;
    }

    public bool Ensure(string preset)
    {
        if (ownedPreset == null)
        {
            if (!Validate(preset))
            {
                return false;
            }
            if (!plugin.GetIpcSubscriber<string, bool>("BossMod.Presets.Activate").InvokeFunc(preset))
            {
                Detail = "BossMod refused the selected preset.";
                return false;
            }
            ownedPreset = preset;
        }
        List<string> list = Active();
        if (list.Count != 1 || list[0] != ownedPreset || Check("AI.IsEnabled") || Check("Presets.GetForceDisabled"))
        {
            Detail = "BossMod ownership changed during combat.";
            return false;
        }
        if (!Check("Rotation.IsAutorotationActive") || Check("Rotation.IsAutoTargetActive"))
        {
            Detail = "Use a BossMod preset with a job rotation and no automatic targeting module.";
            return false;
        }
        Detail = "BossMod rotation · " + preset;
        return true;
    }

    public void Release()
    {
        string text = ownedPreset;
        ownedPreset = null;
        if (text == null)
        {
            return;
        }
        try
        {
            plugin.GetIpcSubscriber<string, bool>("BossMod.Presets.Deactivate").InvokeFunc(text);
        }
        catch (IpcError)
        {
        }
    }
}
