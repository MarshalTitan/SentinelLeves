using System;
using System.Text;
using System.Text.RegularExpressions;

namespace SentinelLeves;

// The dynamic allowance payload is stripped from the localized sheet string.
// Match the whole localized label with exactly one decimal number inserted.
// Never choose a menu item by position, partial title, or an unpriced label.
internal static class RouteGuards
{
    internal static bool LargeMenu(string text, string template)
    {
        static string Clean(string s) => Regex.Replace(s.Normalize(NormalizationForm.FormKC), @"\s+", "").TrimEnd('.', '。');
        var expected = Clean(template);
        if (expected.Length < 4) return false;
        var actual = Clean(text);
        var prices = Regex.Matches(actual, @"\d+");
        if (prices.Count != 1 || prices[0].Value != "10") return false;
        var cost = prices[0];
        return cost.Index > 0 && string.Equals(actual.Remove(cost.Index, cost.Length), expected, StringComparison.Ordinal);
    }

    internal static bool PermitCost(int cost, bool allowLarge, bool hasHandler) =>
        cost == 1 || (cost == 10 && allowLarge && hasHandler);

    internal static bool IsDirectTarget(bool roster, bool verifiedThreat, bool exclusive, float distanceSquared) =>
        !exclusive && (roster || verifiedThreat) && distanceSquared is >= 0 and <= 1225f;

    internal static bool UsableQuality(bool hq, bool canHq, bool requiresHq, bool preserveHq, bool gameHq) =>
        (!hq || !preserveHq) && (hq || !(gameHq || (canHq && requiresHq)));

    // 0 means a pending change, 1 means a fully verified withdrawal, -1 is a conflict.
    internal static int Delta(int beforeNq, int beforeHq, int needNq, int needHq, int nowNq, int nowHq)
    {
        if (beforeNq < 0 || beforeHq < 0 || needNq < 0 || needHq < 0 ||
            (needNq == 0 && needHq == 0) || needNq > beforeNq || needHq > beforeHq) return -1;
        if (nowNq < 0 || nowHq < 0) return 0;
        int nq = beforeNq - nowNq, hq = beforeHq - nowHq;
        if (nq < 0 || hq < 0 || nq > needNq || hq > needHq) return -1;
        return nq == needNq && hq == needHq ? 1 : 0;
    }

    internal static int Remaining(int repeats, bool all, int completed)
        => Math.Max(0, (all ? Math.Clamp(repeats, 0, 255) + 1 : 1) - Math.Max(0, completed));

    internal static bool NeedEventItem(uint id, int required, int? owned)
        => id is >= 2_000_000 and < 3_000_000 && (required == 0 || (required > 0 && owned is >= 0 && owned < required));

    internal static bool CrossZoneBattle(uint rule, int cost) =>
        (cost == 1 || cost == 10) && rule is 1 or 2 or 3 or 6 or 8 or 10 or 11;
}
