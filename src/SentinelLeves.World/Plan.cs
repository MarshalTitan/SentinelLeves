using System;
using System.Collections.Generic;
using System.Linq;

namespace SentinelLeves;

internal sealed partial class Plan
{
    public bool Optimize;

    public bool Loop;

    public bool Teleport;

    public bool AllDeliveries;

    public bool AutoWorkshop;

    public bool AssistPartial;

    public bool PreferHq = true;

    public int Spend;

    public int Reserve;

    public int Limit;

    public int Level;

    public int Goal;

    public int Fare = 1000;

    public List<ushort> Items { get; set; } = new List<ushort>();

    public Plan Copy()
    {
        Plan obj = (Plan)MemberwiseClone();
        obj.Items = Items.ToList();
        CopyExtra(obj);
        return obj;
    }

    public void Normalize()
    {
        NormalizeExtra();
        RouteNormalize();
        Spend = Math.Clamp(Spend, 0, 9999);
        Reserve = Math.Clamp(Reserve, 0, 100);
        Limit = Math.Clamp(Limit, 0, 9999);
        Level = Math.Clamp(Level, 0, 100);
        Fare = Math.Clamp(Fare, 0, 99999);
        Goal = Math.Clamp(Goal, 0, 65535);
        Items = (Items ?? new List<ushort>()).Take(250).ToList();
    }

    public List<ushort> Order(IReadOnlyDictionary<ushort, Entry> rows, uint current)
    {
        if (!Optimize)
        {
            return Items.ToList();
        }
        return (from id in Items
            group id by (rows.GetValueOrDefault(id)?.Issuer?.Point.Territory).GetValueOrDefault() into @group
            orderby @group.Key == current descending
            select @group).SelectMany((IGrouping<uint, ushort> group) => (from id in @group
            group id by (rows.GetValueOrDefault(id)?.Issuer?.Point.NpcId).GetValueOrDefault()).SelectMany((IGrouping<uint, ushort> x) => x)).ToList();
    }

    public string? StopReason(int completed, int spent, int currentLevel, bool achievement)
    {
        if (Limit > 0 && completed >= Limit)
        {
            return "Turn-in limit reached.";
        }
        if (Level > 0 && currentLevel >= Level)
        {
            return "Level target reached.";
        }
        if (Goal > 0 && achievement)
        {
            return "Achievement complete.";
        }
        if (Spend > 0 && spent >= Spend)
        {
            return "Spending limit reached.";
        }
        return null;
    }

    public bool WithinBudget(int spent, int cost)
    {
        if (cost > 0)
        {
            if (Spend != 0)
            {
                return spent + cost <= Spend;
            }
            return true;
        }
        return false;
    }

    public bool CanPay(int live, int spent, int cost)
    {
        if (WithinBudget(spent, cost))
        {
            return live - cost >= Reserve;
        }
        return false;
    }
}
