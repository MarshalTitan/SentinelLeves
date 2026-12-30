using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using ObsidianStyle = SentinelCore.UI.ObsidianStyle;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace SentinelLeves;

public static partial class World
{
    private static RouteLedger ledger = new();
    private static string ledgerFile = "", ledgerWarning = "", routeText = "";
    private static long saveLedgerAt, rankAt;
    private static ushort leftRoute, rightRoute;
    private static int rankBy, goalFilter, failurePart;
    private static bool includePartial;
    private static Entry[] ranked = Array.Empty<Entry>();
    private static readonly Dictionary<uint, Quote> prices = new();
    private static readonly string[] rankings = {
        "Job and level", "XP per allowance", "Gil per allowance", "XP per minute",
        "Gil per minute", "Shortest duration", "Most observed rewards", "Recurring problems"
    };
    private static readonly string[] failureSteps = { "Pickup", "Travel", "Activation", "Objective", "Delivery", "Reward" };
    private sealed record Quote(int Estimate, GilOffer[] Offers, long CheckedAt);

    private static void SwitchLedger(string queueFile)
    {
        FlushLedger();
        ledger = new();
        rankAt = saveLedgerAt = 0;
        leftRoute = rightRoute = 0;
        rankBy = goalFilter = failurePart = 0;
        includePartial = false;
        prices.Clear();
        ranked = Array.Empty<Entry>();
        routeText = ledgerWarning = ledgerFile = "";
        if (queueFile.Length == 0) return;
        try
        {
            ledgerFile = Path.ChangeExtension(queueFile, ".history.json");
            ledger = RouteLedger.Read(ledgerFile);
        }
        catch
        {
            ledgerFile = "";
            ledgerWarning = "Cannot read the history file. The original is preserved. New observations are temporary.";
        }
    }

    private static void LedgerChanged()
    {
        rankAt = 0;
        if (saveLedgerAt == 0) saveLedgerAt = Environment.TickCount64 + 1000;
    }

    private static void FlushLedger()
    {
        if (ledgerFile.Length == 0 || saveLedgerAt == 0) return;
        try
        {
            ledger.Save(ledgerFile);
            ledgerWarning = "";
            saveLedgerAt = 0;
        }
        catch
        {
            ledgerWarning = "History could not be saved. Check the configuration folder. The queue uses a separate file.";
            saveLedgerAt = Environment.TickCount64 + 30000;
        }
    }

    private static void Record(ushort id, RouteOutcome outcome, RoutePart part = RoutePart.None)
    {
        if (owner != 0 && ledger.Note(id, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Environment.TickCount64, outcome, part))
            LedgerChanged();
    }

    // The native workflow owns the receipt check for both local and dispatched
    // battle routes. Only assisted routes are recorded by the separate journal gate.
    private static void NativeObservation(ushort id, Phase step, bool blocked)
    {
        if (!IsLive) return;
        if (blocked)
        {
            var part = step switch
            {
                Phase.Pickup or Phase.Accept or Phase.ConfirmAcceptance or Phase.LeavePickup => RoutePart.Pickup,
                Phase.StartPoint or Phase.Return => RoutePart.Journey,
                Phase.Initiate or Phase.ConfirmActivation => RoutePart.Activation,
                Phase.Fight or Phase.SettleResult => RoutePart.Objective,
                _ => RoutePart.Reward
            };
            Record(id, RouteOutcome.Retry, part);
        }
        else if (step == Phase.ConfirmAcceptance) ledger.Begin(id, Environment.TickCount64);
        else if (step == Phase.ConfirmReward) Record(id, state.Active ? RouteOutcome.FieldReward : RouteOutcome.LocalReward);
        else if (step is Phase.Idle or Phase.Stopped or Phase.Finished) ledger.ResetTimers();
    }

    private static void DrawEfficiency()
    {
        if (ledgerWarning.Length > 0) Label(ledgerWarning);
        DrawBudget();
        ImGui.Separator();
        Label("Compare levequests · current job and level");
        ImGui.SetNextItemWidth(Width);
        if (ImGui.InputTextWithHint("##rank-query", "Search by leve, item, location or ID", ref routeText, 100)) rankAt = 0;
        ImGui.SetNextItemWidth(Math.Min(Width, Size * 16));
        if (ImGui.Combo("Rank by", ref rankBy, rankings, rankings.Length)) rankAt = 0;
        if (Number("Related achievement ID · 0 for all", ref goalFilter, 65535)) rankAt = 0;
        if (plan.Goal > 0 && ImGui.SmallButton("Use stop goal"))
        {
            goalFilter = plan.Goal;
            rankAt = 0;
        }
        if (goalFilter > 0)
        {
            Label(atlas!.Achievements.GetValueOrDefault((uint)goalFilter, "No matching leve achievement found.")
                + (Complete(goalFilter) ? " · completed" : ""));
            Label("Achievement matches use the objective category. Verify any unique, area or rank requirements in game.");
        }
        if (ObsidianStyle.Checkbox("Include partial routes requiring supervision", ref includePartial)) rankAt = 0;
        Label("Rankings use mapped, eligible assignments. Verify actual offers and stock. Zero sheet rewards and missing times are unknown.");
        if (Environment.TickCount64 >= rankAt) RankRoutes();
        if (ranked.Length == 0) Label("No eligible matches. Check your job, allowance limits, journal space and filters.");
        foreach (var row in ranked)
        {
            ImGui.PushID((int)row.Id);
            try
            {
                if (ImGui.SmallButton("A")) leftRoute = row.Id;
                Row();
                if (ImGui.SmallButton("B")) rightRoute = row.Id;
                Row();
                Label($"Lv. {row.Level} · {row.Title} · {row.Site} · {row.Coverage} · {ScoreText(row)}");
            }
            finally { ImGui.PopID(); }
        }
        Label("Choose A and B to compare, or open a leve in Browser for a direct comparison.");
        if (atlas!.Rows.TryGetValue(leftRoute, out var a)) RouteCard(a, "A");
        if (rightRoute != leftRoute && atlas.Rows.TryGetValue(rightRoute, out var b)) RouteCard(b, "B");
        if (ImGui.CollapsingHeader("Recent history and recurring problems")) DrawRouteHistory();
    }

    private static unsafe void DrawBudget()
    {
        var manager = QuestManager.Instance();
        if (manager == null || !client.Available) { Label("Allowance readings unavailable."); return; }
        int held = manager->NumLeveAllowances;
        int spendable = Math.Max(0, held - state.Reserve);
        int spent = state.Active ? state.Spent : 0;
        if (plan.Spend > 0) spendable = Math.Min(spendable, Math.Max(0, plan.Spend - spent));
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long nextTick = QuestManager.GetNextLeveAllowancesUnixTimestamp();
        var cap = RouteLedger.CapAt(held, nextTick, now);
        Label($"{held}/100 allowances · {state.Reserve} reserved · {spendable} spendable");
        Label(held == 100 ? "At cap. Further allowances cannot accrue."
            : cap.HasValue ? $"Next three in {TimeSpan.FromSeconds(nextTick - now):g} · cap in {TimeSpan.FromSeconds(cap.Value - now):g} if unused"
            : "Next regeneration and cap time unavailable.");
        var queue = state.Active ? state.Queue : plan.Items;
        if (queue.Count == 0) return;
        var counted = new HashSet<ushort>();
        int cost = 0, count = 0;
        bool unknown = false;
        int remaining = plan.Limit > 0 ? Math.Max(0, plan.Limit - (state.Active ? state.Done : 0)) : queue.Count;
        foreach (var id in queue.Skip(state.Active ? state.Index : 0).Take(remaining))
        {
            count++;
            if (counted.Add(id) && JournalHas(id)) continue;
            if (atlas!.Rows.TryGetValue(id, out var row) && row.Cost > 0) cost += row.Cost;
            else unknown = true;
        }
        Label($"This pass · {count} entries · {(unknown ? "at least " : "")}{cost} allowances · " +
            (cost > spendable ? $"{cost - spendable} above current budget" :
                unknown ? "some costs unknown" : $"{spendable - cost} remaining above limits"));
        Label("Adjust reserves in Limits & presets. Forecast excludes future loops, early stops and newly earned allowances.");
    }

    private static double? Score(Entry e)
    {
        var stats = ledger.Stats(e.Id);
        double duration = ledger.Duration(e.Id);
        return rankBy switch
        {
            1 => RouteLedger.Rate(e.Xp, e.Cost),
            2 => RouteLedger.Rate(e.Gil, e.Cost),
            3 => RouteLedger.Rate(e.Xp, duration / 60),
            4 => RouteLedger.Rate(e.Gil, duration / 60),
            5 => duration > 0 ? -duration : null,
            6 => stats.Receipts,
            7 => stats.ReportedFailures + stats.Interruptions + stats.RetryEvents,
            _ => e.Level + (e.Prepared ? 200 : 0) + (e.Issuer?.Point.Territory == client.Territory ? 2 : 0)
        };
    }

    private static string ScoreText(Entry e)
    {
        if (rankBy == 0) return e.Job;
        var score = Score(e);
        if (!score.HasValue) return "unknown";
        return rankBy == 5 ? $"~{-score.Value / 60:N1} min" : $"{score.Value:N1}";
    }

    private static void RankRoutes()
    {
        rankAt = Environment.TickCount64 + 5000;
        if (!client.Available) { ranked = Array.Empty<Entry>(); return; }
        uint job = player.ClassJob.RowId;
        int level = player.Level;
        bool Eligible(Entry row)
        {
            if (!row.Fits(job, level) || row.Issuer == null || (!includePartial && !row.Prepared)) return false;
            if (goalFilter != 0 && !row.Goals.Contains((uint)goalFilter)) return false;
            if (routeText.Length != 0 && !row.Search.Contains(routeText, StringComparison.OrdinalIgnoreCase)) return false;
            bool accepted = JournalHas(row.Id);
            return (accepted || plan.WithinBudget(state.Active ? state.Spent : 0, row.Cost)) && Blocked(row, accepted) == null;
        }
        ranked = atlas!.Rows.Values.Where(Eligible).OrderByDescending(Score)
            .ThenByDescending(x => x.Prepared).ThenByDescending(x => x.Level).ThenBy(x => x.Id).Take(8).ToArray();
    }

    private static void RouteCard(Entry e, string slot)
    {
        ImGui.Separator();
        ImGui.PushID(slot);
        ImGui.PushID((int)e.Id);
        try
        {
            Label($"{slot} · #{e.Id} · {e.Title} · {e.Job} Lv. {e.Level} · {e.Site}");
            Label($"{e.Coverage} · {e.Method}");
            Label(Blocked(e, JournalHas(e.Id)) ?? "Check current availability with the issuer.");
            var stats = ledger.Stats(e.Id);
            Label($"{stats.Receipts} verified hand-ins · {stats.Interruptions} interruptions · {stats.RetryEvents} retry events · {stats.ReportedFailures} reported failures");
            if (stats.Timed > 0)
                Label($"Observed acceptance to receipt · {stats.Timed} timed · median {stats.MedianSeconds / 60:N1} min · best {TimeSpan.FromSeconds(stats.BestSeconds):g}");
            int minutes = ledger.Minutes.GetValueOrDefault(e.Id);
            if (Number("Estimate in minutes · 0 uses history", ref minutes, 1440))
            {
                if (minutes == 0) ledger.Minutes.Remove(e.Id);
                else ledger.Minutes[e.Id] = minutes;
                LedgerChanged();
            }
            double duration = ledger.Duration(e.Id) / 60;
            static string Rate(uint amount, double divisor) => RouteLedger.Rate(amount, divisor)?.ToString("N1") ?? "unknown";
            Label($"{e.Cost} allowances · XP per allowance {Rate(e.Xp, e.Cost)} · gil per allowance {Rate(e.Gil, e.Cost)}");
            Label((duration > 0 ? $"~{duration:N1} min ({(minutes > 0 ? "entered" : "median")})" : "Duration unknown")
                + $" · XP/min {Rate(e.Xp, duration)} · gil/min {Rate(e.Gil, duration)}");
            Label("Rates use base sheet rewards. Times include waiting and other entries in the same batch after acceptance.");
            if (e.Delivery && e.Materials.Length > 0) DeliveryPrices(e);
            ImGui.BeginDisabled(state.Active || native.Running || path == "" || e.Issuer == null || plan.Items.Count >= 250);
            try
            {
                if (ImGui.Button("Add to queue"))
                {
                    plan.Items.Add(e.Id);
                    if (!Persist()) plan.Items.RemoveAt(plan.Items.Count - 1);
                    else message = "Queued " + e.Title + ".";
                }
            }
            finally { ImGui.EndDisabled(); }
            if (ImGui.CollapsingHeader("Record a failed objective"))
            {
                ImGui.Combo("Step", ref failurePart, failureSteps, failureSteps.Length);
                if (ImGui.SmallButton("Confirm manual failure"))
                    Record(e.Id, RouteOutcome.ReportedFailure, (RoutePart)(failurePart + 1));
                Label("Manual reports affect this history only. They do not change any completion or stop the queue.");
            }
        }
        finally { ImGui.PopID(); ImGui.PopID(); }
    }

    private static void CheckPrices(uint item)
    {
        int estimate = -1;
        GilOffer[] offers = Array.Empty<GilOffer>();
        try
        {
            var read = host.plugin.GetIpcSubscriber<uint, int>("Sentinel.SentinelInventory.Estimate.v1");
            if (read.HasFunction) estimate = read.InvokeFunc(item);
        }
        catch { /* Optional provider can be absent or unloading. */ }
        try
        {
            var read = host.plugin.GetIpcSubscriber<uint, string>("Sentinel.SentinelExchange.Cost.v1");
            if (read.HasFunction && read.InvokeFunc(item) is { Length: > 1 and <= 65536 } json)
                offers = (JsonSerializer.Deserialize<GilOffer[]>(json) ?? Array.Empty<GilOffer>())
                    .Where(x => x is { Currency: 1, Cost: > 0, Yield: > 0 }).Take(64).ToArray();
        }
        catch { /* Price stays unknown until a price or manual estimate is available. */ }
        prices[item] = new(estimate, offers, Environment.TickCount64);
    }

    private static void DeliveryPrices(Entry e)
    {
        if (ImGui.SmallButton("Read Inventory and Exchange prices"))
            foreach (var material in e.Materials) CheckPrices(material.Id);
        Label("Unit cost in gil · −1 uses an Inventory estimate or an Exchange gil bundle. Check vendor access before buying.");
        decimal? baseCost = 0m, order = 0m, shortage = 0m;
        int copies = plan.AllDeliveries ? 1 + e.Repeats : 1;
        foreach (var item in e.Materials)
        {
            int units = copies * item.Count;
            var (nq, hq) = Count(item.Id);
            int manual = ledger.Prices.GetValueOrDefault(item.Id, -1);
            ImGui.SetNextItemWidth(Size * 8);
            if (ImGui.InputInt($"{item.Name}##cost{item.Id}", ref manual, 0, 0))
            {
                manual = Math.Clamp(manual, -1, 999999999);
                if (manual == -1) ledger.Prices.Remove(item.Id);
                else ledger.Prices[item.Id] = manual;
                LedgerChanged();
            }
            var quote = prices.GetValueOrDefault(item.Id);
            if (quote != null && Environment.TickCount64 - quote.CheckedAt > 60000) quote = null;
            decimal? Cost(int n) => RouteLedger.Price(n, manual, quote?.Estimate ?? -1, quote?.Offers ?? Array.Empty<GilOffer>());
            baseCost += Cost(item.Count);
            order += Cost(units);
            string source = manual >= 0 ? "manual" : quote?.Estimate > 0 ? "Inventory estimate" :
                quote?.Offers.Length > 0 ? "Exchange gil offer" : "price unknown";
            if (nq >= 0 && hq >= 0)
            {
                int missing = Math.Max(0, units - nq - hq);
                shortage += Cost(missing);
                Label($"{units} needed · {nq} NQ · {hq} HQ · {missing} missing · {source}");
            }
            else
            {
                shortage = null;
                Label($"{units} needed · stock unknown · {source}");
            }
        }
        static string Gil(decimal? amount) => amount.HasValue ? $"~{amount.Value:N0} gil" : "unknown";
        decimal? net = e.Gil > 0 ? (decimal)e.Gil - baseCost : null;
        Label($"First turn-in · materials {Gil(baseCost)} · estimated net {Gil(net)}");
        Label($"{copies} planned turn-in(s) · full cost {Gil(order)} · shortfall cost {Gil(shortage)}");
        Label("Prices expire after one minute. Net excludes travel, reservations, quality bonuses and repeat rewards.");
    }

    private static string RouteTitle(ushort id) => atlas!.Rows.GetValueOrDefault(id)?.Title ?? $"#{id}";

    private static void DrawRouteHistory()
    {
        Label("Last 1,000 events for this character. Verified rewards may include manual assistance and do not certify an unattended route.");
        if (ledger.History.Count == 0) { Label("No route observations yet."); return; }
        var recurring = ledger.History
            .Where(x => !x.Confirmed && x.Result != RouteOutcome.Skipped)
            .GroupBy(x => (x.Id, x.Part, x.Result))
            .Where(g => g.Count() > 1)
            .OrderByDescending(g => g.Count()).Take(8);
        foreach (var group in recurring)
            Label($"{group.Count()} × {RouteTitle(group.Key.Id)} · {group.Key.Part} · {OutcomeText(group.Key.Result)}");
        Label("Retries are counted once per blocked step per run. A skip, interruption or retry does not prove failure.");
        foreach (var x in ledger.History.AsEnumerable().Reverse().Take(30))
        {
            string part = x.Part == RoutePart.None ? "" : $" · {x.Part}";
            string elapsed = x.Seconds == 0 ? "" : $" · {TimeSpan.FromSeconds(x.Seconds):g}";
            Label($"{DateTimeOffset.FromUnixTimeSeconds(x.At).LocalDateTime:g} · {RouteTitle(x.Id)} · {OutcomeText(x.Result)}{part}{elapsed}");
        }
    }

    private static string OutcomeText(RouteOutcome outcome) => outcome switch
    {
        RouteOutcome.LocalReward => "local reward verified",
        RouteOutcome.FieldReward => "field reward verified",
        RouteOutcome.AssistedReward => "assisted reward verified",
        RouteOutcome.MissingReceipt => "receipt unverified",
        RouteOutcome.Interrupted => "interrupted",
        RouteOutcome.ReportedFailure => "reported failure",
        RouteOutcome.Skipped => "skipped",
        _ => "retry"
    };
}
