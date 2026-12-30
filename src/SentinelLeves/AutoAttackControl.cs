namespace SentinelLeves;

// A native request may report success while leaving the toggle off.
// Track only transitions we actually observed on our own selected target.
internal sealed class AutoAttackControl
{
    private const string On = "Auto-attack on";
    private ulong owner;
    internal string Detail { get; private set; } = "";

    internal void Observe(bool active)
    {
        if (active)
            Detail = On;
        else if (Detail == On)
            Detail = "Auto-attack switched off";
        else if (Detail.Length == 0)
            Detail = "Waiting for auto-attack";
        if (!active) owner = 0;
    }

    internal void Requested(ulong selected, bool accepted, bool active)
    {
        owner = accepted && active && !LeveRules.NoTarget(selected) ? selected : 0;
        Detail = active ? On :
            accepted ? "Auto-attack request accepted but still off" : "Auto-attack declined";
    }

    // Manual takeover discards ownership without touching the game flag.
    internal ulong Relinquish()
    {
        ulong previous = owner;
        owner = 0;
        Detail = "";
        return previous;
    }
}
