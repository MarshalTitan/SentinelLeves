using System;
using System.Numerics;
using SentinelLeves;

var checks = 0;
void Check(bool valid, string label)
{
    if (!valid) throw new InvalidOperationException(label);
    checks++;
}

var spot = new RoutePoint(147, 0, Vector3.Zero);
var leve = new LeveRoute(645, "Bait", 0, spot, spot, spot, [1738, 1739])
    { Objective = new FieldObjective(2000610, 2000872, 1738, 1739) };
var auto = new RunSettings([leve], 0, 1, 0, true, "", 0);
var pull = new BaitPullRecovery();
bool Ready(long ms, uint job = 31, RunSettings? settings = null, bool fighting = false,
    ulong selection = 12, ulong enemy = 12) =>
    pull.BeginCheck(10000 + ms, ms, job, settings ?? auto, fighting, enemy, selection);

Check(BaitPullRecovery.IsBaitSource(leve, 645, 1738, 0, false), "Confirmed bait source");
Check(!BaitPullRecovery.IsBaitSource(leve, 645, 1739, 0, false), "Leave the spawned target to normal combat");
Check(!BaitPullRecovery.IsBaitSource(leve, 645, 1738, 1, false), "Use carried bait first");
Check(!BaitPullRecovery.IsBaitSource(leve, 645, 1738, 0, true), "Allow spawn to resolve");
Check(!BaitPullRecovery.IsBaitSource(leve, 0, 1738, 0, false), "Inactive");
Check(!BaitPullRecovery.IsBaitSource(leve with { Id = 644 }, 644, 1738, 0, false), "Other leve");
Check(!BaitPullRecovery.IsBaitSource(leve with { EnemyNames = [] }, 645, 1738, 0, false), "Roster");
Check(!LeveRules.IsLeveEnemy(leve, 1738, 0, false), "Unmarked bystander");
Check(!LeveRules.IsLeveEnemy(leve, 1738, 71244, true, otherEvent: true), "Other director");
Check(LeveRules.IsLeveEnemy(leve, 1738, 71244, false), "Own marker");
Check(LeveRules.IsLeveEnemy(leve, 1738, 0, true), "Own director");
Check(!Ready(3499), "Give the normal shot time");
Check(!Ready(3500, settings: auto with { Manual = true }), "Manual");
Check(!Ready(3500, settings: auto with { BossPreset = "rotation" }), "BossMod");
foreach (var job in new uint[] {0, 5, 23, 25, 38})
    Check(!Ready(3500, job), "Do not use a range alias as a job ID");
Check(!Ready(3500, selection: 11), "Changed target");
Check(!Ready(3500, selection: 0, enemy: 0), "No actor");
Check(!Ready(3500, selection: 0xe0000000, enemy: 0xe0000000), "Empty game object");
Check(!Ready(25000), "Preserve the outer timeout");
Check(BaitPullRecovery.IsShot(2866) && BaitPullRecovery.IsShot(7411) &&
    !BaitPullRecovery.IsShot(0) && !BaitPullRecovery.IsShot(12345), "Only base and upgraded shot");

// A close target stays inside every distance threshold, so movement alone
// never breaks the old 25-second loop. Simulate one missed first shot,
// an accepted recovery and the next update with damage at different tick rates.
foreach (float gap in new[] { 3f, 6.5f, 9f, 24f })
foreach (int tick in new[] { 16, 59, 250, 900 })
foreach (bool armed in new[] { true, false })
{
    pull.Reset();
    var position = new Vector3(gap + 1, 0, 0);
    long sent = -1;
    int count = 0;
    for (int ms = 0; ms < 25000; ms += tick)
    {
        if (sent >= 0 && ms >= sent + 300) pull.Progress();
        bool inRange = FieldDecisions.CanAttack(31, Vector3.Zero, position, .5f, ms);
        if (!inRange || !Ready(ms)) continue;
        count++;
        sent = ms;
        pull.Sent(10000 + ms);
    }
    Check(LeveRules.NeedsAutoAttack(auto, true, armed) == !armed && count == 1 && sent >= 3500 && sent < 4500,
        "Recovery must be independent of the toggle and stop on damage");
}

pull.Reset();
Check(!Ready(4000, fighting:true) && !Ready(7000), "No weaponskill after combat starts");
pull.Reset();
Check(Ready(3500), "First opportunity");
pull.Blocked("game status 582");
Check(!Ready(4999) && Ready(5000) && pull.Detail.Contains("582"), "Throttle rejected requests and preserve status");
pull.Sent(15000);
Check(!Ready(10999) && Ready(11000), "Wait for effect before retrying");
pull.Sent(21000);
Check(!Ready(20000), "Two accepted attempts at most");
pull.Reset();
int rejects = 0;
for (int ms = 0; ms < 25000; ms += 20)
    if (Ready(ms)) { pull.Blocked("declined"); rejects++; }
Check(rejects == 5, "Bound checks even at high frame rates");
pull.Reset();
Check(pull.Detail == "" && Ready(4000), "New target has its own budget");

var input = new ManualActivity();
bool Active(long now, ushort sequence, bool key = false) => input.Sample(now, false, key, 12, 12, sequence, true);
Check(!Active(0, 25), "Baseline");
input.OwnAction(25, 26);
Check(!Active(100, 26), "Own shot does not yield");
Check(Active(200, 27) && Active(2999, 27) && !Active(3000, 27), "Next manual action still yields");
input.OwnAction(28, 29);
Check(Active(3100, 29), "Never hide a preceding manual action");
Check(Active(6200, 29, true), "Attack key wins");
Check(!Active(9100, 29), "Resume after inactivity");
input.OwnAction(29, 29);
Check(Active(9200, 30), "No blind exemption for a later request");
Console.WriteLine($"Bait-source pull, action limits and manual handoff passed {checks} checks.");
