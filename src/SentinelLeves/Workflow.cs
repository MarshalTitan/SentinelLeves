using System;
using System.Collections.Generic;
using System.Linq;

namespace SentinelLeves;

public sealed class Workflow(ILeveClient client, TimeProvider clock)
{
    // Read-only diagnostics. A consumer failure must never interrupt combat or a reward.
    internal event Action<ushort, Phase, bool>? Observation;
    private void Observe(Phase step, bool blocked = false)
    {
        try { Observation?.Invoke(route?.Id ?? 0, step, blocked); }
        catch { /* Best-effort local history. */ }
    }

    private long entered;

    private long? quietSince;

    private long? noOffersSince;

    private long? lastReceipt;

    private long? retrySince;

    private bool suspended;

    private bool playerControl;
    private bool movementHandoff;
    private long? quietInputAt;

    private int retrySeconds;

    private RunSettings? settings;

    private LeveRoute? route;

    private int nextIndex;

    private readonly List<LeveRoute> pending = new List<LeveRoute>();

    private readonly List<LeveRoute> turnIns = new List<LeveRoute>();

    private LeveRoute[] pool = Array.Empty<LeveRoute>();

    private int pickupBudget;

    private string? noOfferMessage;

    public Phase Phase { get; private set; }

    public int Completed { get; private set; }

    public int Pending => pending.Count;

    public int AwaitingReward => turnIns.Count;

    public string Status { get; private set; } = "Ready";

    public string Current
    {
        get
        {
            object obj;
            if (Phase != Phase.WaitForBatch)
            {
                obj = route?.Name;
                if (obj == null)
                {
                    return "";
                }
            }
            else
            {
                obj = "";
            }
            return (string)obj;
        }
    }

    public bool Waiting
    {
        get
        {
            if (Running)
            {
                if (Phase != Phase.WaitForBatch && !suspended && !playerControl)
                {
                    return retrySince.HasValue;
                }
                return true;
            }
            return false;
        }
    }

    public Queue<string> History { get; } = new Queue<string>();

    public bool Running
    {
        get
        {
            Phase phase = Phase;
            bool flag = ((phase == Phase.Idle || (uint)(phase - 15) <= 1u) ? true : false);
            return !flag;
        }
    }

    public bool Start(RunSettings run)
    {
        if (Running)
        {
            return false;
        }
        Observe(Phase.Idle);
        Completed = (nextIndex = 0);
        route = null;
        pending.Clear();
        turnIns.Clear();
        suspended = (playerControl = movementHandoff = false);
        quietInputAt = null;
        retrySince = null;
        retrySeconds = 0;
        if (run.Routes.Length == 0 || run.Repeat < 1 || run.Difficulty < 0 || run.Reserve < 0)
        {
            return Reject("Select at least one battleleve and valid run settings.");
        }
        if (!client.Available || !client.Overworld || client.Dead)
        {
            return Reject("Start alive and in the open world.");
        }
        if (run.Routes.Any((LeveRoute r) => run.Difficulty > r.MaxDifficulty))
        {
            return Reject("The selected difficulty exceeds a leve's limit.");
        }
        if (run.Routes.Any((LeveRoute r) => r.Pickup.Territory != client.Territory || r.Start.Territory != client.Territory || r.TurnIn.Territory != client.Territory))
        {
            return Reject("All selected leves must be in your current territory.");
        }
        settings = run with
        {
            Routes = run.Routes.DistinctBy((LeveRoute r) => r.Id).ToArray()
        };
        LeveRoute leveRoute = settings.Routes.FirstOrDefault((LeveRoute r) => client.ReadJournal(r.Id) == Journal.Active);
        if (leveRoute == null && (client.InCombat || client.DialogueOpen))
        {
            return Reject("Finish combat and close dialogue before starting.");
        }
        BeginBatch(leveRoute);
        return Running;
    }

    private void BeginBatch(LeveRoute? active = null)
    {
        RunSettings runSettings = settings;
        pending.Clear();
        turnIns.Clear();
        route = null;
        noOffersSince = (lastReceipt = null);
        noOfferMessage = null;
        if (Completed >= runSettings.Repeat)
        {
            Finish("Run reward limit reached.");
            return;
        }
        LeveRoute[] array = runSettings.Routes.Skip(nextIndex).Concat(runSettings.Routes.Take(nextIndex)).ToArray();
        LeveRoute anchor = active ?? array.FirstOrDefault((LeveRoute r) => client.ReadJournal(r.Id) != Journal.Missing) ?? array[0];
        pool = array.Where((LeveRoute r) => r.Pickup == anchor.Pickup && r.TurnIn == anchor.TurnIn && r.Category == anchor.Category).ToArray();
        if (active != null)
        {
            pending.Add(active);
        }
        LeveRoute[] array2 = pool;
        foreach (LeveRoute leveRoute in array2)
        {
            if (Completed + Pending + AwaitingReward >= runSettings.Repeat)
            {
                break;
            }
            switch (client.ReadJournal(leveRoute.Id))
            {
            case Journal.Accepted:
                pending.Add(leveRoute);
                break;
            case Journal.Changed:
                turnIns.Add(leveRoute);
                break;
            }
        }
        pickupBudget = Math.Min(runSettings.Repeat - Completed - Pending - AwaitingReward, Math.Min(16 - client.JournalCount, LeveRules.Spendable(client.Allowances, runSettings.Reserve)));
        if (active != null)
        {
            Choose(active, Phase.Fight, "Resuming the active battleleve.");
            return;
        }
        if (AwaitingReward == 0 && (Pending == 0 || client.AtPickup(anchor)))
        {
            LeveRoute leveRoute2 = NextPickup();
            if ((object)leveRoute2 != null)
            {
                Choose(leveRoute2, Phase.Pickup);
                return;
            }
        }
        StartFieldOrReturn();
    }

    private LeveRoute? NextPickup(IReadOnlySet<string>? offer = null)
    {
        if (pickupBudget <= 0 || client.Allowances <= settings.Reserve || client.JournalCount >= 16)
        {
            return null;
        }
        return pool.FirstOrDefault((LeveRoute r) => !pending.Contains(r) && !turnIns.Contains(r) && client.ReadJournal(r.Id) == Journal.Missing && (offer == null || offer.Contains(r.Name)));
    }

    private void StartFieldOrReturn()
    {
        if (Pending > 0)
        {
            Choose(pending[0], Phase.StartPoint);
            return;
        }
        if (AwaitingReward > 0)
        {
            Choose(turnIns[0], Phase.Return);
            return;
        }
        client.ReleaseControls();
        Choose(pool[0], Phase.WaitForBatch, BatchWaitReason());
    }

    private string BatchWaitReason()
    {
        if (noOfferMessage == null)
        {
            if (client.Allowances > settings.Reserve)
            {
                return "Waiting for a free leve journal slot.";
            }
            return $"Waiting for allowances above the reserve of {settings.Reserve}.";
        }
        return "Waiting for selected offers. Checking once a minute.";
    }

    private void Choose(LeveRoute selected, Phase phase, string? status = null)
    {
        route = selected;
        Enter(phase, status);
    }

    private void Finish(string reason)
    {
        client.ReleaseControls();
        Enter(Phase.Finished, reason);
        Observe(Phase.Finished);
    }

    public void Stop(string reason = "Stopped by user.")
    {
        try
        {
            client.ReleaseControls();
        }
        finally
        {
            Enter(Phase.Stopped, reason);
            Observe(Phase.Stopped);
        }
    }

    public void Defer(string reason)
    {
        if (Running)
        {
            retrySeconds = Math.Min(15, Math.Max(2, retrySeconds * 2));
            retrySince = clock.GetTimestamp();
            quietSince = (noOffersSince = null);
            Status = "Waiting during " + Title(Phase) + ". " + reason;
            client.ReleaseControls();
        }
    }

    private void Suspend(string reason)
    {
        quietInputAt = null;
        if (!suspended)
        {
            suspended = true;
            quietSince = (noOffersSince = null);
            client.ReleaseControls();
        }
        Status = reason;
    }

    // The navigation adapter can see a short movement pulse before this workflow ticks.
    // Share the regular manual takeover path, retaining the active batch and pending bait.
    internal bool YieldForMovement()
    {
        if (Phase != Phase.Fight || route == null || settings == null || !client.Available ||
            !client.SameCharacter || client.Dead || !client.Overworld || client.Territory != route.Pickup.Territory)
            return false;
        YieldToPlayer();
        movementHandoff = true;
        quietInputAt = null;
        return true;
    }

    private void YieldToPlayer()
    {
        if (!playerControl)
        {
            client.YieldControl();
            playerControl = true;
            quietSince = noOffersSince = null;
        }
        Status = "You have control. Resuming from your position after input stops.";
    }

    internal void MovementBlocked() => quietInputAt = null;

    internal void PauseForReview(string reason)
    {
        if (!Running) return;
        movementHandoff = false;
        quietInputAt = retrySince = quietSince = noOffersSince = null;
        playerControl = true;
        Status = reason;
        client.ReleaseControls();
    }

    public void Tick()
    {
        if (!Running || (object)route == null || (object)settings == null)
        {
            return;
        }
        long? num = retrySince;
        if (num.HasValue)
        {
            long valueOrDefault = num.GetValueOrDefault();
            if (Elapsed(valueOrDefault) < (double)retrySeconds)
            {
                return;
            }
            retrySince = null;
            entered = clock.GetTimestamp();
        }
        if (!client.Available || !client.SameCharacter)
        {
            Suspend("Waiting for the original character to finish loading.");
            return;
        }
        if (client.Dead || client.Territory != route.Pickup.Territory || !client.Overworld)
        {
            Suspend(client.Dead ? "Waiting for revival and the leve journal." : "Waiting for the original leve territory and duty.");
            return;
        }
        if (client.PlayerActive(settings))
        {
            quietInputAt = null;
            YieldToPlayer();
            return;
        }
        if (movementHandoff)
        {
            // Reserve blocks ticks while movement is held or the provider is still stopping.
            // Start the grace period on the first eligible tick, never at the original keypress.
            quietInputAt ??= clock.GetTimestamp();
            if (Elapsed(quietInputAt.Value) < 1.0) return;
            movementHandoff = false;
            quietInputAt = null;
        }
        if (suspended || playerControl)
        {
            suspended = (playerControl = false);
            entered = clock.GetTimestamp();
            retrySeconds = 0;
            Status = ((Phase == Phase.WaitForBatch) ? BatchWaitReason() : Title(Phase));
        }
        if (Phase == Phase.WaitForBatch)
        {
            if (!client.InCombat && !client.DialogueOpen && (noOfferMessage == null || !(Elapsed(entered) < 60.0)) && (noOfferMessage != null || (client.Allowances > settings.Reserve && client.JournalCount < 16)))
            {
                BeginBatch(settings.Routes.FirstOrDefault((LeveRoute r) => client.ReadJournal(r.Id) == Journal.Active));
            }
            return;
        }
        if (Elapsed(entered) > (double)Deadline(Phase))
        {
            Observe(Phase, blocked: true);
            Defer("Rechecking " + route.Name + " in the journal. " + client.Detail);
            return;
        }
        if (Phase == Phase.Reward && AwaitingReward > 1)
        {
            ushort offered = client.VisibleReward(turnIns);
            int num2 = turnIns.FindIndex((LeveRoute r) => r.Id == offered);
            if (num2 > 0)
            {
                List<LeveRoute> list = turnIns;
                List<LeveRoute> list2 = turnIns;
                int index = num2;
                LeveRoute value = turnIns[num2];
                LeveRoute value2 = turnIns[0];
                list[0] = value;
                list2[index] = value2;
                route = turnIns[0];
            }
        }
        Journal journal = client.ReadJournal(route.Id);
        bool flag = journal == Journal.Active;
        if (flag)
        {
            Phase phase = Phase;
            bool flag2 = ((phase == Phase.StartPoint || phase == Phase.SettleResult) ? true : false);
            flag = flag2;
        }
        if (flag)
        {
            Enter(Phase.Fight, "Resuming the active battleleve.");
            return;
        }
        flag = journal != Journal.Active;
        if (flag)
        {
            bool flag2;
            switch (Phase)
            {
            case Phase.Pickup:
            case Phase.Accept:
            case Phase.LeavePickup:
            case Phase.StartPoint:
            case Phase.Initiate:
            case Phase.SettleResult:
            case Phase.Return:
            case Phase.Reward:
            case Phase.LeaveTurnIn:
                flag2 = true;
                break;
            default:
                flag2 = false;
                break;
            }
            flag = flag2;
        }
        if (flag)
        {
            switch (client.Defend(settings))
            {
            case Step.Blocked:
                Defer(client.Detail);
                return;
            case Step.Waiting:
                entered = clock.GetTimestamp();
                Status = "Defending · " + client.Detail;
                return;
            }
        }
        if (Phase == Phase.Accept)
        {
            TryPickup();
            return;
        }
        Step step = Phase switch
        {
            Phase.Pickup => client.Approach(route.Pickup, settings.Fly),
            Phase.ConfirmAcceptance => (journal == Journal.Accepted) ? Step.Done : Step.Waiting,
            Phase.LeavePickup => Quiet(client.ClosePickup(route)),
            Phase.StartPoint => (journal == Journal.Accepted) ? client.Approach(route.Start, settings.Fly) : Step.Blocked,
            Phase.Initiate => journal switch
            {
                Journal.Active => Step.Done,
                Journal.Accepted => client.Initiate(route, settings.Difficulty),
                _ => Step.Blocked,
            },
            Phase.ConfirmActivation => (journal == Journal.Active) ? Step.Done : Step.Waiting,
            Phase.Fight => journal switch
            {
                Journal.Active => client.Fight(route, settings),
                Journal.Changed => Step.Done,
                _ => Step.Blocked,
            },
            Phase.SettleResult => (journal != Journal.Changed) ? Step.Blocked : client.SettleResult(route, Pending == 1),
            Phase.Return => (journal != Journal.Changed) ? Step.Blocked : client.Approach(route.TurnIn, settings.Fly),
            Phase.Reward => (journal != Journal.Changed) ? ((journal == Journal.Missing && client.RewardObserved(route.Id)) ? Step.Done : Step.Blocked) : client.Claim(route),
            Phase.ConfirmReward => (journal == Journal.Missing && client.RewardObserved(route.Id)) ? Step.Done : Step.Waiting,
            Phase.LeaveTurnIn => Quiet(client.CloseTurnIn(route)),
            _ => Step.Waiting,
        };
        if (step == Step.Blocked)
        {
            Observe(Phase, blocked: true);
            flag = journal == Journal.Missing;
            if (flag)
            {
                Phase phase = Phase;
                bool flag2 = ((phase == Phase.StartPoint || (uint)(phase - 8) <= 1u) ? true : false);
                flag = flag2;
            }
            Defer(flag ? "The leve is missing from the journal. Waiting for its return." : client.Detail);
            return;
        }
        retrySeconds = 0;
        if (step == Step.Waiting)
        {
            Status = Title(Phase) + " · " + client.Detail;
            return;
        }
        switch (Phase)
        {
        case Phase.ConfirmAcceptance:
        {
            pending.Add(route);
            Observe(Phase.ConfirmAcceptance);
            pickupBudget--;
            lastReceipt = clock.GetTimestamp();
            nextIndex = (Array.IndexOf<LeveRoute>(settings.Routes, route) + 1) % settings.Routes.Length;
            LeveRoute leveRoute = NextPickup();
            if ((object)leveRoute != null)
            {
                Choose(leveRoute, Phase.Accept);
            }
            else
            {
                Enter(Phase.LeavePickup);
            }
            return;
        }
        case Phase.LeavePickup:
            StartFieldOrReturn();
            return;
        case Phase.Fight:
            client.ReleaseControls(keepResultPrompt: true);
            break;
        case Phase.SettleResult:
            pending.RemoveAt(0);
            turnIns.Add(route);
            StartFieldOrReturn();
            return;
        case Phase.ConfirmReward:
            turnIns.RemoveAt(0);
            Completed++;
            Observe(Phase.ConfirmReward);
            if (AwaitingReward > 0)
            {
                Choose(turnIns[0], Phase.Reward);
                return;
            }
            break;
        case Phase.LeaveTurnIn:
            BeginBatch();
            return;
        }
        Enter(Phase + 1);
    }

    private void TryPickup()
    {
        if (lastReceipt.HasValue && Elapsed(lastReceipt.Value) < 1.0)
        {
            return;
        }
        if (NextPickup() == null)
        {
            Enter(Phase.LeavePickup);
            return;
        }
        IReadOnlySet<string> offer = client.Offered(route);
        LeveRoute leveRoute = NextPickup(offer);
        if (leveRoute == null)
        {
            long valueOrDefault = noOffersSince.GetValueOrDefault();
            if (!noOffersSince.HasValue)
            {
                valueOrDefault = clock.GetTimestamp();
                noOffersSince = valueOrDefault;
            }
            if (!(Elapsed(noOffersSince.Value) < 1.5))
            {
                noOfferMessage = "No more selected leves are currently offered here.";
                Enter(Phase.LeavePickup, noOfferMessage);
            }
            return;
        }
        noOffersSince = null;
        route = leveRoute;
        switch (client.Accept(route))
        {
        case Step.Done:
            Enter(Phase.ConfirmAcceptance);
            break;
        case Step.Blocked:
            Defer(client.Detail);
            Observe(Phase, blocked: true);
            break;
        default:
            Status = Title(Phase) + " · " + client.Detail;
            break;
        }
    }

    private Step Quiet(Step result)
    {
        if (result != Step.Done || client.DialogueOpen || client.InCombat)
        {
            quietSince = null;
            if (result != Step.Blocked)
            {
                return Step.Waiting;
            }
            return result;
        }
        long valueOrDefault = quietSince.GetValueOrDefault();
        if (!quietSince.HasValue)
        {
            valueOrDefault = clock.GetTimestamp();
            quietSince = valueOrDefault;
        }
        if (!(Elapsed(quietSince.Value) >= 1.5))
        {
            return Step.Waiting;
        }
        return Step.Done;
    }

    private double Elapsed(long timestamp)
    {
        return clock.GetElapsedTime(timestamp).TotalSeconds;
    }

    private bool Reject(string reason)
    {
        Enter(Phase.Stopped, reason);
        return false;
    }

    private void Enter(Phase phase, string? status = null)
    {
        Phase = phase;
        retrySeconds = 0;
        retrySince = null;
        entered = clock.GetTimestamp();
        quietSince = null;
        Status = status ?? Title(phase);
        History.Enqueue($"{clock.GetLocalNow():HH:mm:ss}  {Status}{((route == null) ? "" : (" · " + route.Name))}");
        if (History.Count > 80)
        {
            History.Dequeue();
        }
    }

    private static int Deadline(Phase phase)
    {
        switch (phase)
        {
        case Phase.Pickup:
        case Phase.StartPoint:
        case Phase.Return:
            return 180;
        case Phase.Fight:
            return 1200;
        case Phase.Accept:
        case Phase.Initiate:
        case Phase.SettleResult:
        case Phase.Reward:
            return 45;
        default:
            return 20;
        }
    }

    public static string Title(Phase phase)
    {
        return phase switch
        {
            Phase.WaitForBatch => "Waiting for the next batch",
            Phase.Pickup => "Approaching levemete",
            Phase.Accept => "Accepting available selections",
            Phase.ConfirmAcceptance => "Checking the journal for acceptance",
            Phase.LeavePickup => "Waiting for pickup dialogue to clear",
            Phase.StartPoint => "Heading to the leve area",
            Phase.Initiate => "Setting difficulty and initiating",
            Phase.ConfirmActivation => "Checking for the active leve",
            Phase.Fight => "Working on leve objectives",
            Phase.SettleResult => "Checking the leve result",
            Phase.Return => "Returning to the levemete",
            Phase.Reward => "Collecting the reward",
            Phase.ConfirmReward => "Checking reward receipt",
            Phase.LeaveTurnIn => "Waiting for reward dialogue to clear",
            _ => phase.ToString(),
        };
    }
}
