using System;
using System.Text.RegularExpressions;

namespace SentinelLeves;

internal static class LeveRules
{
    public const uint Fernehalwes = 1008u;

    private static string Normalize(string text)
    {
        return Regex.Replace(text, "\\s+", " ").Trim();
    }

    public static bool SameTitle(string left, string right)
    {
        return string.Equals(Normalize(left).TrimEnd(new char[2] { '.', '。' }), Normalize(right).TrimEnd(new char[2] { '.', '。' }), StringComparison.OrdinalIgnoreCase);
    }

    public static bool HomeWarning(ushort selected, ushort requested, bool sent, string actual, string expected)
    {
        if (selected != 0 && requested == selected && sent && !string.IsNullOrWhiteSpace(expected))
        {
            return string.Equals(Normalize(actual), Normalize(expected), StringComparison.Ordinal);
        }
        return false;
    }

    public static int? Difficulty(int min, int max, int offset)
    {
        if (offset < 0 || offset > 4 || (long)min + (long)offset > max)
        {
            return null;
        }
        return min + offset;
    }

    public static bool ReturnPrompt(string prompt, string expected)
    {
        string text = Normalize(prompt);
        string text2 = Normalize(expected);
        if (text2.Length < 5)
        {
            return false;
        }
        if (SameTitle(text, text2))
        {
            return true;
        }
        if (text2.EndsWith(" ?", StringComparison.Ordinal) && text.EndsWith('?'))
        {
            string text3 = text2;
            if (text.StartsWith(text3.Substring(0, text3.Length - 1), StringComparison.OrdinalIgnoreCase))
            {
                text3 = text;
                int num = text2.Length - 1;
                string text4 = text3.Substring(num, text3.Length - 1 - num);
                num = text4.Length;
                if (num > 0 && num <= 80)
                {
                    return text4.IndexOfAny(new char[3] { '?', '!', '.' }) < 0;
                }
                return false;
            }
        }
        return false;
    }

    public static bool NoTarget(ulong id)
    {
        if (id == 0L || id == 3758096384u)
        {
            return true;
        }
        return false;
    }

    public static bool OnRoster(LeveRoute route, uint nameId)
    {
        if (!route.EnemyNames.Contains(nameId))
        {
            if (route.Id == 644)
            {
                return nameId == 1008;
            }
            return false;
        }
        return true;
    }

    public static Threat SelfDefense(ulong player, uint entity, ulong target, ulong cast, bool fighting, bool hostile, bool listed, bool otherEvent)
    {
        if (!hostile && !listed)
        {
            return Threat.None;
        }
        if (otherEvent && !(listed && fighting))
        {
            return Threat.None;
        }
        if (Me(cast))
        {
            return Threat.Cast;
        }
        if (Me(target) && (fighting || listed))
        {
            return Threat.Target;
        }
        if (!otherEvent && fighting && listed && NoTarget(target) && NoTarget(cast))
        {
            return Threat.EnemyList;
        }
        return Threat.None;
        bool Me(ulong id)
        {
            if (!NoTarget(id))
            {
                if (id != player)
                {
                    return id == entity;
                }
                return true;
            }
            return false;
        }
    }

    public static bool IsLeveEnemy(LeveRoute route, uint nameId, uint icon, bool sameDirector, bool pageSpawn = false, bool otherEvent = false, bool hostile = true)
    {
        if (otherEvent || !hostile || !OnRoster(route, nameId))
        {
            return false;
        }
        bool flag = icon == 71244 || sameDirector;
        if (!flag)
        {
            bool flag2 = route.Id == 644;
            if (flag2)
            {
                bool flag3 = nameId - 1735 <= 2;
                flag2 = flag3;
            }
            flag = flag2 && pageSpawn;
        }
        return flag;
    }

    public static bool NeedsAutoAttack(RunSettings run, bool targetConfirmed, bool active)
    {
        if (!run.Manual && targetConfirmed)
        {
            return !active;
        }
        return false;
    }

    public static int Spendable(int allowances, int reserve)
    {
        return Math.Max(0, allowances - reserve);
    }

    public static string CombatMode(bool manual, bool boss, string preset)
    {
        if (!manual)
        {
            if (!boss || string.IsNullOrWhiteSpace(preset))
            {
                return "Auto-attack";
            }
            return "BossMod";
        }
        return "Manual combat";
    }
}
