using System;
using System.Numerics;

namespace SentinelLeves;

internal sealed class PrimeLocation(ulong id, Vector3 position)
{
    private Vector3 stillAt;

    private long? stillSince;

    private long? sentAt;

    private long lastCasting;

    private int before;

    public ulong Id { get; } = id;

    public Vector3 Position { get; } = position;

    public int Attempts { get; private set; }

    public bool Pending => sentAt.HasValue;

    public bool Aiming => stillSince.HasValue;

    public bool Matches(ulong objectId, Vector3 location)
    {
        if (objectId == Id)
        {
            return Vector3.DistanceSquared(Position, location) < 0.25f;
        }
        return false;
    }

    public void Moving()
    {
        stillSince = null;
    }

    public bool Ready(long now, Vector3 player, bool targeted)
    {
        if (Pending || !targeted)
        {
            Moving();
            return false;
        }
        if (!stillSince.HasValue || Vector3.DistanceSquared(stillAt, player) > 0.01f)
        {
            stillSince = now;
            stillAt = player;
        }
        return now - stillSince.Value >= 350;
    }

    public void Sent(long now, int count)
    {
        before = count;
        sentAt = (lastCasting = now);
        Attempts++;
        Moving();
    }

    public BaitResult Observe(long now, int count, bool casting)
    {
        long num = sentAt ?? throw new InvalidOperationException("No outstanding bait action.");
        if (casting)
        {
            lastCasting = now;
        }
        if (now - num < 3200 || now - lastCasting < 500)
        {
            return BaitResult.Holding;
        }
        if (count < before)
        {
            sentAt = null;
            return BaitResult.Consumed;
        }
        if (now - num < 5500 || now - lastCasting < 1500)
        {
            return BaitResult.Holding;
        }
        sentAt = null;
        if (Attempts < 3)
        {
            return BaitResult.Retry;
        }
        return BaitResult.Failed;
    }
}
