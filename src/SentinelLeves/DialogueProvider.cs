using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc.Exceptions;

namespace SentinelLeves;

internal sealed class DialogueProvider(IDalamudPluginInterface plugin)
{
    private sealed record TextAdvanceOptions
    {
        public bool EnableTalkSkip => true;

        public bool EnableQuestAccept => false;

        public bool EnableQuestComplete => false;

        public bool EnableRewardPick => false;

        public bool EnableRequestHandin => false;

        public bool EnableCutsceneEsc => false;

        public bool EnableCutsceneSkipConfirm => false;

        public bool EnableRequestFill => false;

        public bool EnableAutoInteract => false;
    }

    private const string Owner = "SentinelLeves";

    private bool ownsTextAdvance;

    private HashSet<string>? yesAlreadyStops;

    public bool IsSkippingTalk => ownsTextAdvance;

    private void HoldConfirmations()
    {
        if (yesAlreadyStops == null && plugin.TryGetData<HashSet<string>>("YesAlready.StopRequests", out HashSet<string> data) && data != null)
        {
            data.Add("SentinelLeves");
            yesAlreadyStops = data;
        }
    }

    public void FieldControl()
    {
        HoldConfirmations();
        ReleaseTalk();
    }

    public bool Acquire()
    {
        HoldConfirmations();
        if (!plugin.InstalledPlugins.Any((IExposedPlugin p) => p.IsLoaded && p.InternalName == "TextAdvance"))
        {
            return true;
        }
        if (!ownsTextAdvance)
        {
            ownsTextAdvance = plugin.GetIpcSubscriber<string, TextAdvanceOptions, bool>("TextAdvance.EnableExternalControl").InvokeFunc("SentinelLeves", new TextAdvanceOptions());
        }
        if (ownsTextAdvance)
        {
            return plugin.GetIpcSubscriber<bool>("TextAdvance.IsInExternalControl").InvokeFunc();
        }
        return false;
    }

    public void Release()
    {
        yesAlreadyStops?.Remove("SentinelLeves");
        yesAlreadyStops = null;
        ReleaseTalk();
    }

    private void ReleaseTalk()
    {
        if (!ownsTextAdvance)
        {
            return;
        }
        ownsTextAdvance = false;
        try
        {
            plugin.GetIpcSubscriber<string, bool>("TextAdvance.DisableExternalControl").InvokeFunc("SentinelLeves");
        }
        catch (IpcError)
        {
        }
    }
}
