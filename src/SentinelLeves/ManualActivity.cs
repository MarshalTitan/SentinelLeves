using System;

namespace SentinelLeves;

internal sealed class ManualActivity
{
    private long until;

    private ushort? lastSequence;

    private ulong lastTarget;

    // Only consume a sequence change observed synchronously inside our own
    // successful request. Never mask an earlier or subsequent player action.
    internal void OwnAction(ushort before, ushort after)
    {
        if (lastSequence == before && after != before)
            lastSequence = after;
    }

    public bool Sample(long now, bool moving, bool attackKey, ulong target, ulong assigned, ushort? sequence, bool watchActions)
    {
        bool flag = target != 0L && target != assigned && target != lastTarget;
        bool flag2 = watchActions && sequence.HasValue && lastSequence.HasValue && sequence != lastSequence;
        lastSequence = sequence;
        lastTarget = target;
        if (moving)
        {
            until = Math.Max(until, now + 1000);
        }
        if (attackKey || flag || flag2)
        {
            until = Math.Max(until, now + 2800);
        }
        return now < until;
    }
}
