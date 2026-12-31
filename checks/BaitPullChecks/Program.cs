using System;
using System.Numerics;
using SentinelLeves;

var checks = 0;
void Check(bool valid, string label)
{
    if (!valid) throw new InvalidOperationException(label);
    checks++;
}

Check(FieldDecisions.ReadyForFollowup(10, 50, 50, false, false, false), "Confirmed dismount unblocks next action");
Check(!FieldDecisions.ReadyForFollowup(10, 50, 50, true, false, false), "Mount animation");
Check(!FieldDecisions.ReadyForFollowup(10, 50, 50, false, true, false), "Still mounted");
Check(!FieldDecisions.ReadyForFollowup(10, 50, 50, false, false, true), "Still flying");
Check(!FieldDecisions.ReadyForFollowup(10, 60, 50, false, false, false), "Unrelated action timer");
foreach (var (elapsed, expected) in new[] { (0, 23), (6000, 20), (12000, 13), (18000, 6) })
{
    var aim = FieldDecisions.RangedApproach(new Vector3(75, 10, 0), Vector3.Zero, elapsed);
    Check(aim.X == expected && aim.Y == 0 && FieldDecisions.InShotRange(aim, Vector3.Zero, 0, elapsed),
        "Ranged approach respects the current no-damage window");
}
var spot = new RoutePoint(147, 0, Vector3.Zero);
var leve = new LeveRoute(645, "Bait", 0, spot, spot, spot, [1738, 1739])
    { Objective = new FieldObjective(2000610, 2000872, 1738, 1739) };
var auto = new RunSettings([leve], 0, 1, 0, true, "", 0);
var pull = new MarkedPullRecovery();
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
Check(MarkedPullRecovery.IsShot(2866) && MarkedPullRecovery.IsShot(7411) &&
    !MarkedPullRecovery.IsShot(0) && !MarkedPullRecovery.IsShot(12345), "Only base and upgraded shot");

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

// Subduing the Subprime has a normal enemy roster and no bait objective.
// Use a synthetic name ID to ensure the check follows the runtime roster.
const uint guard = 12345;
var subprime = new LeveRoute(643, "Subduing the Subprime", 1, spot, spot, spot, [guard]);
var marked = new MarkedPull(subprime, guard, 0, false);
Check(marked.Matches(643, guard), "Normal defeat target with no field objective");
Check(!marked.Matches(644, guard) && !marked.Matches(0, guard), "Wrong or missing leve");
Check(!marked.Matches(643, guard + 1), "Revalidate the same actor type");
Check(!new MarkedPull(subprime, guard + 1, 0, false).Matches(643, guard + 1), "Wrong roster");
Check(!LeveRules.IsLeveEnemy(subprime, guard, 0, false), "Unmarked guard");
Check(!LeveRules.IsLeveEnemy(subprime, guard, 71244, true, otherEvent:true), "FATE guard");
Check(!LeveRules.IsLeveEnemy(subprime, guard, 71244, true, hostile:false), "Friendly actor");
foreach (uint rule in new uint[] { 1, 2, 3, 8, 10 })
    Check((marked with { Route = subprime with { Rule = rule } }).Matches(643, guard), "Defeat rule");
foreach (uint rule in new uint[] { 0, 4, 5, 6, 7, 9, 11, 99 })
    Check(!(marked with { Route = subprime with { Rule = rule } }).Matches(643, guard), "No unsafe rule");
foreach (uint category in new uint[] { 13, 14, 15 })
    Check((marked with { Route = subprime with { Category = category } }).Matches(643, guard), "Company interception");
Check(!(marked with { Route = subprime with { Category = 2 } }).Matches(643, guard), "No tradecraft");
var page = subprime with { Id = 644, Rule = 6, Objective = new FieldObjective(2001098) };
Check(new MarkedPull(page, guard, 0, false).Matches(644, guard), "Verified parchment objective");
var bait = new MarkedPull(leve, 1738, 0, false);
Check(bait.Matches(645, 1738), "Bait recovery remains reachable");
Check(!(bait with { Bottles = 1 }).Matches(645, 1738), "Do not interrupt item use");
Check(!(bait with { WaitingForSpawn = true }).Matches(645, 1738), "Wait for spawn");
Check(!(bait with { NameId = 1739 }).Matches(645, 1739), "Preserve spawned Balor handling");

var toggle = new AutoAttackControl();
toggle.Requested(12, true, false);
toggle.Observe(false);
Check(toggle.Detail.Contains("still off") && toggle.Relinquish() == 0, "Accepted but suppressed");
toggle.Requested(12, false, false);
Check(toggle.Detail.Contains("declined") && toggle.Relinquish() == 0, "Declined");
toggle.Requested(12, true, true);
toggle.Observe(false);
Check(toggle.Detail.Contains("switched off") && toggle.Relinquish() == 0, "Lost after activation");
toggle.Observe(true);
Check(toggle.Relinquish() == 0, "Never claim a player attack");
toggle.Requested(12, true, true);
Check(toggle.Relinquish() == 12 && toggle.Detail.Length == 0, "Release only a confirmed start");
toggle.Observe(true);
Check(toggle.Relinquish() == 0, "Manual takeover and resume on the same target");

// Include the 850 ms native attempt throttle in a complete stalled pull.
// A successful return with no state change must still reach the opener.
foreach (bool accepted in new[] { true, false })
foreach (bool on in new[] { false, true })
foreach (int tick in new[] { 16, 59, 250, 900 })
{
    pull.Reset();
    long next = 0, sent = -1;
    int shots = 0;
    var run = auto with { Routes = [subprime] };
    for (int ms = 0; ms < 25000; ms += tick)
    {
        if (sent >= 0 && ms >= sent + 300) pull.Progress();
        if (ms >= next && marked.Matches(643, guard) &&
            LeveRules.IsLeveEnemy(subprime, guard, 71244, false) && Ready(ms, settings:run))
        {
            sent = ms;
            next = ms + 1000;
            shots++;
            pull.Sent(10000 + ms);
        }
        toggle.Observe(on);
        if (ms >= next && LeveRules.NeedsAutoAttack(run, true, on))
        {
            toggle.Requested(12, accepted, on);
            next = ms + 850;
        }
    }
    Check(shots == 1 && sent >= 3500 && sent < 5000, "Recover a stalled guard pull and stop on damage");
    toggle.Relinquish();
}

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
Console.WriteLine($"Marked pulls, auto-attack state, action limits and manual handoff passed {checks} checks.");
