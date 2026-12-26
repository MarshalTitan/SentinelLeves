using System.Linq;

namespace SentinelLeves;

internal sealed record Entry(ushort Id, string Title, string Intro, int Level, uint Category, string Job, string Type, string Site, Place? Issuer, Place? Destination, RoutePoint? ObjectivePoint, uint Xp, uint Gil, int Cost, int Repeats, string Rewards, Ingredient[] Required, string Task, Unlock[] Unlocks, int Rank, LeveRoute? Route, string Search, uint Icon, uint[] Goals)
{
    public Ingredient[] Materials { get; } = (from i in Required
        group i by i.Id into g
        select g.First()with
        {
            Count = g.Sum((Ingredient x) => x.Count)
        }).ToArray();

    // World handles inter-territory travel. The local batch controller requires one zone.
    internal LeveRoute? FieldRoute { get; init; }
    internal System.Collections.Generic.Dictionary<uint, int>? EventTargets { get; init; }
    internal uint ObjectiveRule { get; init; }
    internal bool SupportedLarge => Cost == 10 && (FieldRoute != null ||
        (Gather && ObjectivePoint != null && ObjectiveRule is >= 1 and <= 4) ||
        (Delivery && SentinelLeves.Delivery.Supported(this)));

    internal uint[] MarkedEnemies { get; init; } = System.Array.Empty<uint>();

    public bool Trade
    {
        get
        {
            uint category = Category;
            if (category >= 5)
            {
                return category <= 12;
            }
            return false;
        }
    }

    public bool Delivery
    {
        get
        {
            if (!Trade)
            {
                return Category == 4;
            }
            return true;
        }
    }

    public bool Fighter
    {
        get
        {
            if (Category != 1)
            {
                return Category >= 13;
            }
            return true;
        }
    }

    public bool Gather
    {
        get
        {
            uint category = Category;
            if (category - 2 <= 1)
            {
                return true;
            }
            return false;
        }
    }

    public bool Prepared
    {
        get
        {
            if (Cost == 1 && Issuer != null && Destination != null)
            {
                if (Route == null && FieldRoute == null && (!Delivery || Required.Length == 0))
                {
                    if (Gather)
                    {
                        return ObjectivePoint != null;
                    }
                    return false;
                }
                return true;
            }
            return false;
        }
    }

    public string Coverage
    {
        get
        {
            if (!Prepared)
            {
                if (!(Issuer != null))
                {
                    return "Unsupported";
                }
                return "Partial";
            }
            return "Implemented · needs testing";
        }
    }

    public string Method
    {
        get
        {
            if (Cost <= 1)
            {
                return Details;
            }
            return SupportedLarge
                ? "10 allowances. Opt in and supervise the priced category, handoff and reward. " + Details
                : "10 allowances. Automatic pickup blocked. " + Details;
        }
    }

    private string Details
    {
        get
        {
            if (FieldRoute != null) return "Cross-zone pickup, objective travel, combat, return and verified reward. Test under supervision.";
            if (Route != null && Category >= 13 && ObjectiveRule == 1)
                return "Company defense, wave targeting, return and verified reward. Test under supervision.";
            if (!(Route != null))
            {
                if (!(Issuer == null))
                {
                    if (!Delivery)
                    {
                        if (!Gather)
                        {
                            return "Travel, pickup, initiation and reward assistance. Complete the field objective manually.";
                        }
                        return "Pickup, gathering points, matched slots and return. Handle tool or item mismatches in game.";
                    }
                    return "Pickup, inventory, recipient travel and delivery. Check repeat prompts and any unrecognized hand-in.";
                }
                return "Issuer not mapped. Reference only.";
            }
            return "Pickup, combat, return and verified reward. Test under supervision.";
        }
    }

    public bool Fits(uint job, int level) => Level <= level && (Category switch
    {
        2 => job == 16,
        3 => job == 17,
        4 => job == 18,
        >= 5 and <= 12 => job == Category + 3,
        _ => job is >= 1 and <= 7 or >= 19 and <= 42,
    });
}
