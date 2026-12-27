using System;
using System.IO;
using System.Linq;
using SentinelLeves;

int checks = 0;
void Check(bool passed, string label)
{
    if (!passed) throw new InvalidOperationException(label);
    checks++;
}

const string template = "Large-scale tradecraft ( allowances)";
Check(RouteGuards.LargeMenu("Large-scale tradecraft (10 allowances)", template), "priced large-scale category");
Check(RouteGuards.LargeMenu("大規模任務（１０枚）", "大規模任務（枚）"), "localized price");
foreach (string label in new[] { "", "Large-scale tradecraft ( allowances)", "Large-scale tradecraft (1 allowances)",
    "Other (10 allowances)", "Large-scale tradecraft (10 allowances) 10", "Large-scale tradecraft (100 allowances)" })
    Check(!RouteGuards.LargeMenu(label, template), "reject unknown or conflicting price");
for (int cost = 0; cost < 12; cost++)
for (int mask = 0; mask < 4; mask++)
    Check(RouteGuards.PermitCost(cost, (mask&1)!=0, (mask&2)!=0) == (cost == 1 || (cost == 10 && mask == 3)), "permission and handler");
foreach (int cost in new[] {1, 2, 10})
for (uint rule = 0; rule <= 12; rule++)
    Check(RouteGuards.CrossZoneBattle(rule, cost) == (cost != 2 && new uint[] {1,2,3,6,8,10,11}.Contains(rule)), "field handler list");
for (int flags = 0; flags < 8; flags++)
foreach (float distance in new float[] {0, 1225, 1226, -1, float.NaN})
    Check(RouteGuards.IsDirectTarget((flags&1)!=0, (flags&2)!=0, (flags&4)!=0, distance) ==
        (flags is >= 1 and <= 3 && distance >= 0 && distance <= 1225), "only nearby marked or attacking targets under automation");
Check(!RouteGuards.UsableQuality(false, true, true, false, false), "HQ requested");
Check(!RouteGuards.UsableQuality(false, false, false, false, true), "HQ game requirement");
Check(RouteGuards.UsableQuality(false, false, true, true, false), "non-HQ eligible fish");
Check(!RouteGuards.UsableQuality(true, true, false, true, false), "protect HQ stock");
Check(RouteGuards.UsableQuality(true, true, true, false, true), "HQ hand-in");
Check(RouteGuards.Delta(3, 2, 2, 1, 3, 2) == 0, "unconfirmed hand-in");
Check(RouteGuards.Delta(3, 2, 2, 1, 1, 2) == 0, "partial HQ/NQ decrement");
Check(RouteGuards.Delta(3, 2, 2, 1, 1, 1) == 1, "mixed slots verified");
Check(RouteGuards.Delta(3, 2, 2, 1, 0, 2) < 0, "wrong quality withdrawn");
Check(RouteGuards.Delta(3, 2, 2, 1, 4, 1) < 0, "intervening inventory growth");
Check(RouteGuards.Delta(3, 2, 2, 1, -1, -1) == 0, "inventory not ready");
Check(RouteGuards.Delta(1, 2, 2, 1, 1, 1) < 0, "invalid checkpoint");
Check(RouteGuards.Delta(3, 2, 0, 0, 3, 2) < 0, "empty checkpoint");
foreach (int max in new[]{1,3,6})
for (int i=0;i<=max+1;i++)
{
    Check(RouteGuards.Remaining(max-1, true, i) == Math.Max(0, max-i), "repeated deliveries after interruption");
    Check(RouteGuards.Remaining(max-1, false, i) == (i==0?1:0), "single hand-in");
}
Check(RouteGuards.NeedEventItem(2_000_001, 10, 9), "one gathering item left");
Check(!RouteGuards.NeedEventItem(2_000_001, 10, 10), "finished threshold");
Check(!RouteGuards.NeedEventItem(2_000_001, 10, null), "bags unavailable");
Check(!RouteGuards.NeedEventItem(1_000, 10, 5), "reject non-event item");

const long now = 1_780_000_000;
foreach (uint category in new uint[] {1, 2, 4, 7, 13, 14, 15, 16})
foreach (uint rule in Enumerable.Range(1, 11).Select(i => (uint)i))
foreach (int cost in new[] {0, 1, 10, 11})
{
    bool field = category == 1 && new uint[]{1, 2, 3, 8}.Contains(rule) && (cost == 1 || cost == 10);
    bool company = (category == 13 || category == 14 || category == 15) && cost == 1 && (rule == 1 || rule == 3);
    Check(PartialCombat.Supported(category, rule, cost) == (field || company), "exclude noncombat, escort and item objectives");
}
for (int mask = 0; mask < 32; ++mask)
{
    bool authorized = PartialCombat.MayEngage((mask & 1)!=0, (mask & 2)!=0, 644, (ushort)((mask & 4)!=0?644:645),
        147, (mask & 8)!=0?147u:0u, mask >> 4);
    Check(authorized == (mask == 29), "approval, manual control, journal, zone and enemies");
}
Check(RouteLedger.CapAt(-1, now + 60, now) == null, "unknown balance");
Check(RouteLedger.CapAt(101, now + 60, now) == null, "invalid balance");
Check(RouteLedger.CapAt(100, 0, now) == now, "already capped");
Check(RouteLedger.CapAt(99, 0, now) == null, "missing regeneration clock");
Check(RouteLedger.CapAt(99, now + 43201, now) == null, "stale clock");
for (int balance = 0; balance < 100; balance++)
{
    long time = now + 13;
    for (int total = balance + 3; total < 100; total += 3) time += 43200;
    Check(RouteLedger.CapAt(balance, now + 13, now) == time, $"cap at {balance}");
}
Check(RouteLedger.Rate(100, 10) == 10 && RouteLedger.Rate(100, 0.5) == 200, "rates");
Check(RouteLedger.Rate(0, 10) == null && RouteLedger.Rate(1, 0) == null, "variable reward or time");
GilOffer[] shops = { new(1, 90, 3), new(1, 50, 1), new(2, 3, 12), new(1, 5, 0) };
Check(RouteLedger.MaterialMode(0,0)==0 && RouteLedger.MaterialMode(1,0)==5 &&
    RouteLedger.MaterialMode(3,0)==4 && RouteLedger.MaterialMode(0,2)==2,"acquisition handoff");
Check(!RouteLedger.MayBuy(true,500,4,2) && !RouteLedger.MayBuy(true,500,0,6) &&
    !RouteLedger.MayBuy(false,500,1,2) && !RouteLedger.MayBuy(true,0,0,2) &&
    RouteLedger.MayBuy(true,500,0,0),"stricter permission wins");
Check(RouteLedger.VendorEstimate(6,4,1,shops)==90m &&
    RouteLedger.VendorEstimate(6,7,1,shops)==0m &&
    RouteLedger.VendorEstimate(6,-1,1,shops)==null,"only unreserved missing units");
Check(RouteLedger.Price(4, -1, 0, shops) == 180m, "whole vendor bundles");
Check(RouteLedger.Price(1, -1, -1, shops) == 50m, "small order alternate vendor");
Check(RouteLedger.Price(10, 0, 25, shops) == 0m, "explicit zero");
Check(RouteLedger.Price(10, -1, 25, shops) == 250m, "estimated unit price");
Check(RouteLedger.Price(1, -1, -1, Array.Empty<GilOffer>()) == null, "unpriced order");
Check(RouteLedger.Price(0, -1, -1, Array.Empty<GilOffer>()) == 0, "no missing units");
Check(RouteLedger.Price(int.MaxValue, 999999999, 0, shops) == (decimal)int.MaxValue * 999999999, "large quantities");

var log = new RouteLedger();
Check(log.Duration(21) == 0, "no evidence");
Check(!log.Note(0, now, 1, RouteOutcome.LocalReward), "missing ID");
log.Begin(21, 500);
log.Begin(21, 1000);
log.Begin(22, 800);
Check(log.Note(21, now, 2000, RouteOutcome.Retry, RoutePart.Objective), "observed blockage");
Check(!log.Note(21, now, 4000, RouteOutcome.Retry, RoutePart.Objective), "deduped blockage");
log.Note(22, now, 32000, RouteOutcome.MissingReceipt, RoutePart.Reward);
log.Note(21, now, 40500, RouteOutcome.LocalReward);
log.Begin(21, 41000);
log.Note(21, now + 60, 101000, RouteOutcome.AssistedReward);
Check(log.Stats(21) is { Receipts: 2, Timed: 2, MedianSeconds: 50, BestSeconds: 40, RetryEvents: 1 }, "median and best");
Check(log.Stats(22) is { Receipts: 0, Interruptions: 1 }, "receipt gate");
log.Note(21, now, 102000, RouteOutcome.ReportedFailure, RoutePart.Objective);
log.Note(21, now, 103000, RouteOutcome.Skipped);
Check(log.Stats(21).ReportedFailures == 1 && log.Stats(21).Receipts == 2, "skip separated");
log.ResetTimers();
log.Note(22, now, 120000, RouteOutcome.FieldReward);
Check(log.Stats(22) is { Timed: 0, Receipts: 1 }, "restored journal lacks accepted timestamp");
log.Minutes[21] = 4;
log.Prices[100] = 188;
Check(log.Duration(21) == 240, "manual duration takes priority");

string dir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
try
{
    string path = Path.Combine(dir, "one.json");
    log.Save(path);
    var first = RouteLedger.Read(path);
    Check(first.History.SequenceEqual(log.History) && first.Duration(21) == 240 && first.Prices[100] == 188, "round trip");
    Check(RouteLedger.Read(Path.Combine(dir, "two.json")).Stats(21).Receipts == 0, "isolated characters");
    for (int n = 0; n < RouteLedger.Capacity; n++) first.Note(23, now + n, 10, RouteOutcome.LocalReward);
    Check(first.History.Count == RouteLedger.Capacity && first.Stats(21).Receipts == 0, "retention invalidates cached counts");
    first.Save(path);
    Check(RouteLedger.Read(path).Stats(23).Receipts == RouteLedger.Capacity, "bounded save");
    const string future = """{"Schema":2}""";
    File.WriteAllText(path, future);
    bool rejected = false;
    try { RouteLedger.Read(path); }
    catch (InvalidDataException) { rejected = true; }
    Check(rejected && File.ReadAllText(path) == future, "future schema preserved");
}
finally
{
    if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
}
Console.WriteLine($"Leve efficiency and route history passed {checks} checks.");
