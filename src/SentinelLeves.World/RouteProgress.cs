using System;
using System.Linq;
using Dalamud.Bindings.ImGui;
using ObsidianStyle = SentinelCore.UI.ObsidianStyle;

namespace SentinelLeves;

internal sealed partial class Plan
{
    public bool AllowLarge;
    public int InteractionDelay = 700;
    public int ResponseSeconds = 20;
    public int InteractionRetries = 2;

    private void RouteNormalize()
    {
        InteractionDelay = Math.Clamp(InteractionDelay, 500, 3000);
        ResponseSeconds = Math.Clamp(ResponseSeconds, 10, 90);
        InteractionRetries = Math.Clamp(InteractionRetries, 0, 5);
    }
}

// Save the exact bag counts and intended split before firing the irreversible action.
// One slot may be HQ and the next NQ, including three copies of the same equipment.
internal sealed record HandInProof(uint Id, int Nq, int Hq, int SentNq, int SentHq);
internal sealed partial class State
{
    public int AcceptedCount;
    public int Deliveries;
    public int ItemsSubmitted;
    public int CurrentDeliveries;
    public int CurrentHq;
    public HandInProof[]? PendingHandIn;
    public ushort PendingLeve;
    public ushort AwaitingAcceptance;
    public ushort AwaitingReceipt;

    public void ResetRouteCounters()
    {
        AcceptedCount = Deliveries = ItemsSubmitted = 0;
        NextRoute();
    }

    internal void NextRoute()
    {
        Seen = false;
        CurrentHq = CurrentDeliveries = 0;
        PendingLeve = AwaitingAcceptance = AwaitingReceipt = 0;
        PendingHandIn = null;
    }

    internal int HandInsRemaining(Entry e) => e.Delivery
        ? RouteGuards.Remaining(e.Repeats, Selected.AllDeliveries, Current == e.Id ? CurrentDeliveries : 0)
        : 0;

    internal int VerifyDelivery(Entry e, Func<uint,(int Nq,int Hq)> read)
    {
        if (PendingHandIn == null) return 0;
        if (e.Id != PendingLeve || e.Id != Current || !Seen || HandInsRemaining(e) <= 0 ||
            PendingHandIn.Length is < 1 or > 5 || PendingHandIn.Length != e.Materials.Length) return -1;
        for (int i = 0; i < PendingHandIn.Length; i++)
        {
            var p = PendingHandIn[i];
            if (p == null || p.Id != e.Materials[i].Id || e.Materials[i].Count != (long)p.SentNq + p.SentHq) return -1;
            var live = read(p.Id);
            int delta = RouteGuards.Delta(p.Nq, p.Hq, p.SentNq, p.SentHq, live.Nq, live.Hq);
            if (delta != 1) return delta;
        }
        CurrentHq += PendingHandIn.Sum(p => p.SentHq);
        ItemsSubmitted += PendingHandIn.Sum(p => p.SentNq+p.SentHq);
        CurrentDeliveries++;
        Deliveries++;
        PendingHandIn = null;
        PendingLeve = 0;
        return 1;
    }
}

public static partial class World
{
    private static long waitSince, nextInteraction;
    private static int retry, priorStage;
    private static bool settled;

    // Fixed IPC reason codes for Rewind. Never pass dialogue, NPC or item names
    // through the diagnostic channel. A normal wait is not a failed interaction.
    private static string RouteDiagnostic()
    {
        if (!state.Active) return "None";
        return message switch
        {
            "The leve list did not come from the selected levemete." or
            "The open menu belongs to another conversation." or
            "The reward window came from a different interaction." or
            "The reward picker belongs to another conversation." or
            "The open reward menu belongs to another conversation." or
            "The active dialogue does not match the verified recipient." => "NpcMismatch",
            "Review the inventory choice. No suitable regular bag item was verified." or
            "Review the active item request. The leve, items or destination could not be verified." or
            "Bag changes disagree with the saved delivery. Review the journal and items. No duplicate hand-in will be sent." => "ItemMismatch",
            "Free at least two inventory slots for production and rewards." => "Capacity",
            "Journal entry missing without a verified reward. Review before skipping." => "Reward",
            "Unconfirmed hand-in. Complete or cancel the pending request manually and verify inventory before resuming." => "HandIn",
            "No verified response. Check the journal, inventory and active dialogue before resuming." =>
                state.AwaitingAcceptance != 0 ? "Acceptance" : state.AwaitingReceipt != 0 ? "Reward" :
                state.PendingHandIn != null ? "HandIn" : "Dialogue",
            _ => "None"
        };
    }

    private static void ResetInteraction()
    {
        waitSince = nextInteraction = 0;
        retry = priorStage = 0;
        settled = false;
    }

    private static bool RouteSettings()
    {
        bool changed = ObsidianStyle.Checkbox("Permit supported large-scale pickup (10 allowances each)", ref plan.AllowLarge);
        Label("Large-scale leves require supervision. An unknown price, special objective or prompt stops automatic pickup.");
        changed |= ImGui.SliderInt("Interaction delay (ms)", ref plan.InteractionDelay, 500, 3000);
        changed |= ImGui.SliderInt("Response timeout (seconds)", ref plan.ResponseSeconds, 10, 90);
        changed |= ImGui.SliderInt("Interaction retries", ref plan.InteractionRetries, 0, 5);
        if (changed) plan.Normalize();
        return changed;
    }

    // Bound each conversation independently. A timeout never replays Accept,
    // Hand Over or Complete. Only an uncommitted approach can be retried.
    private static bool CanInteract(Entry e, int stage, long now)
    {
        if (stage != priorStage)
        {
            waitSince = now;
            priorStage = stage;
            retry = 0;
        }
        if (now - waitSince > plan.ResponseSeconds * 1000L)
        {
            Record(e.Id, RouteOutcome.Retry, stage == 1 ? RoutePart.Pickup : RoutePart.Reward);
            if (retry++ >= plan.InteractionRetries || state.PendingHandIn != null ||
                state.AwaitingAcceptance != 0 || state.AwaitingReceipt != 0)
            {
                Pause("No verified response. Check the journal, inventory and active dialogue before resuming.");
                return false;
            }
            waitSince = now;
        }
        if (now < nextInteraction) return false;
        nextInteraction = now + plan.InteractionDelay;
        return true;
    }

    private static void ReviewDelivery(Entry e)
    {
        if (!paused || state.PendingHandIn is not { Length:1 } pending ||
            state.PendingLeve != e.Id || pending[0] is not {} proof ||
            !state.Seen || !IsLive || !client.Available || !JournalHas(e.Id) ||
            client.DialogueOpen || client.InCombat || client.Dead || FreeSlots() < 0 ||
            Count(proof.Id) != (proof.Nq, proof.Hq)) return;
        Label("Inventory is unchanged. Only clear this request if you cancelled the hand-in in game.");
        if (!ImGui.Button("I cancelled the pending hand-in")) return;
        state.PendingHandIn = null;
        state.PendingLeve = 0;
        if (!Persist())
        {
            state.PendingHandIn = pending;
            state.PendingLeve = e.Id;
            message = "Could not save the cancellation.";
            return;
        }
        ResetStep();
        message = "Cancelled hand-in cleared. Resume to check the recipient again.";
    }

    private static bool ReconcileHandIn(Entry e, long now)
    {
        if (state.PendingHandIn == null) return true;
        // Until all four bags are loaded, an unread container may look empty.
        // IsLive verifies the saved character even before GameClient.Prepare.
        if (!IsLive || FreeSlots() < 0)
        {
            Wait("Waiting for this character's inventory before checking the pending hand-in.");
            return false;
        }
        int delta = state.VerifyDelivery(e, Count);
        if (delta < 0)
        {
            Pause("Bag changes disagree with the saved delivery. Review the journal and items. No duplicate hand-in will be sent.");
            return false;
        }
        if (delta == 0)
        {
            // The HQ confirmation can precede the stock deduction.
            if (Delivery.Submitting(e.Id, now, plan.ResponseSeconds)) return true;
            Pause("Unconfirmed hand-in. Complete or cancel the pending request manually and verify inventory before resuming.");
            return false;
        }
        priorStage = 0;
        if (Persist()) return true;
        Pause("Could not checkpoint a verified hand-in.");
        return false;
    }
}
