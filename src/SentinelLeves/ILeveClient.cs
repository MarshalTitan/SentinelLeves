using System.Collections.Generic;

namespace SentinelLeves;

public interface ILeveClient
{
    bool Available { get; }

    bool SameCharacter { get; }

    bool Dead { get; }

    bool InCombat { get; }

    bool Overworld { get; }

    uint Territory { get; }

    int Allowances { get; }

    int JournalCount { get; }

    bool DialogueOpen { get; }

    string Detail { get; }

    bool PlayerActive(RunSettings settings);

    void YieldControl();

    bool AtPickup(LeveRoute route);

    Journal ReadJournal(ushort id);

    Step Approach(RoutePoint destination, bool fly);

    IReadOnlySet<string>? Offered(LeveRoute route);

    Step Accept(LeveRoute route);

    Step ClosePickup(LeveRoute route);

    Step Initiate(LeveRoute route, int difficulty);

    Step Defend(RunSettings settings);

    Step Fight(LeveRoute route, RunSettings settings);

    Step SettleResult(LeveRoute route, bool returnToNpc);

    ushort VisibleReward(IReadOnlyList<LeveRoute> queued);

    Step Claim(LeveRoute route);

    Step CloseTurnIn(LeveRoute route);

    bool RewardObserved(ushort id);

    void ReleaseControls(bool keepResultPrompt = false);
}
