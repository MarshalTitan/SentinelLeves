# Sentinel Leves

Sentinel Leves indexes the installed game sheets and adds a character-specific worldwide queue. **Open `/sentinelleves` and check the route status before spending allowances.** Use **Local battle batches** to keep the previous Northern Thanalan workflow and preferences.

## Start a delivery queue

1. Install or update through [the MarshalTitan Dalamud feed](https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json). For production use **Workshop 0.4.0.1 or later**. Update before resuming a batch so earlier purchases still count toward its order limit. In **Workshop → Plugins** enable **Allow Leves batches after local orders finish**. Configure sources, inn travel, gearsets, material reserves and HQ rules in Workshop. First use a small supervised batch.
2. Open **Sentinel Hub → Leves** or `/sentinelleves`. Choose **Browser**, select a delivery and set **Repetitions** to 50 for a 50-entry run. Review **Queue**, **Limits & presets** and **Allowances**. Each entry is one acceptance. **Include every extra hand-in** changes product demand per entry. The live journal can cover the first acceptance only.
3. In **Materials → Acquisition, HQ, jobs and spending**, configure saved gearset changes, storage, gathering and permitted purchases. Enable travel if needed. Leves paid teleports remain controlled by their toggle and fare limit. A positive session gil ceiling also applies to travel and linked orders combined. Zero blocks paid Workshop actions. Choose **Group consecutive delivery products** to prepare more than one entry together. The default batch limit is ten. Increase it to 50 to request all 50 together if your stock, bag space and allowance budget permit.
4. **Recalculate Requirements** previews the current plan. **Start Available Leves** uses carried stock. **Prepare Entire Queue** attempts one permitted delivery batch without accepting a new leve. If space, the journal, limits or the next objective restrict that batch, check the remaining rows. **Start Full Automation** works through successive supported batches. It still requires every separate acquisition permission.
5. The floating **Tracker** and Hub show progress. Pause between actions. **Stop** ends the queue. To reconcile an interrupted submission, check Workshop and use **Cancel this production order**. An unavailable receipt never authorizes a second order. After a reload, verify the journal and bags before resuming. Automatic recovery is off by default and does not override a deliberate pause, uncertain hand-in or pending reward.

Example from the delivery tests. Twenty acceptances of a three-item, three-hand-in delivery need 180 items. With 72 eligible carried, eight entries are ready and 108 items remain. The queue needs 20 allowances before journal credit, even with 60 hand-ins.

## Ingredient sourcing

In **Materials**, choose a Workshop acquisition strategy. Automatic follows the leveling optimization for Cheapest or Fastest. Either Self-Sufficient selection prevents material purchases. Review the missing inputs and select **Refresh Exchange costs** to compare complete gil bundles across up to 32 lines. Find vendors opens Exchange without traveling or spending. Estimates are advisory and do not bypass item, location, balance or authorization checks.

For automatic fixed-shop gil purchases, allow configured vendors and a positive session budget in Leves. Separately authorize material purchases, travel and limits in **Workshop → Material vendors**. The stricter limits apply. Keep both plugins and Exchange current. Unsupported counters, manually reviewed items, blocked travel and unresolved purchase receipts can require intervention.

## Job Leveling

**Select All Crafting Jobs** selects CRP through CUL. **Level All to Maximum** applies the cap from the current game data to the selection. With no jobs selected it sets all 11. Select gathering jobs or enter individual targets as needed. Zero skips a job. Review the projected route, set acquisition permissions, save a profile and use **Start Leveling Queue**. This mode switches saved gearsets and requests production for eligible work. Manage the manual queue separately. Use **Use leveling targets for Hub and scheduled starts** to choose the default start behavior.

- Estimates combine recipe yields, available ingredients, known prices, travel, level gaps, repeat counts and observed timing. Bonuses, unidentified offers and unquoted costs can change the outcome. A successful craft that reaches a target can avoid another pickup. Leveling chooses one regular entry at a time. A supporting-job detour requires explicit permission and a verified Workshop requirement.
- **Automatic Gear Upgrades** is optional. Enter the one-based gearset number for each eligible crafting job. The active equipped items must match the designated set. Unmodified Armoury Chest suggestions must improve crafting stats without a stat loss. A set is saved only after verifying the actual change. Protected and complex equipment is skipped. No gear is bought, sold or discarded.
- Character presets support duplication, renaming and clipboard export. Import for review clears permissions. Hub preference snapshots carry target levels, weights and priorities when idle. Existing display-only backups remain accepted. No production orders, financial authorizations or character IDs are shared.
- The allowances page supports a reserve, timed sessions, a local stop hour, daily limits and Monday-based weekly limits in UTC. Recurring starts require explicit arming. At reserve, stop, pause or wait. Advance preparation applies to fixed deliveries only. Existing Scheduler reminders require opt-in before they can start a queue.
- **Goals** matches current game achievement keys, including unique, count and gil goals. Missing progress stays unknown. The 37 legacy criteria are excluded. **Report Issue** opens Rewind for review. Only the player decides whether to copy a report.

## Navigation for local and worldwide runs

Add `https://love.puni.sh/ment.json` to the Dalamud custom repositories and enable **[MappingTheRealm](https://github.com/PunishXIV/MappingTheRealm) (MTR) 2.0+** from Puni.sh. Leves uses native IPC. Open **Coverage** to check readiness and open settings. Only missing installs show the repository. Disabled and outdated copies show how to enable or update MappingTheRealm in Dalamud. Let the territory mesh finish building. A projected landing or objective still needs a usable path at the right height. Review the journal and resume after a failed route. Stop or pause through Hub or use the local controls.

### Blocked routes

Hub’s global or per-plugin **Fly over blocked routes** setting can also prevent flight. Both Leves and Hub must allow it. If automatic dismount is disabled, or Mount Roulette is off without a selected mount while on foot, Leves will keep to ground recovery.

Local and worldwide leves use the same obstacle recovery for supported movement, including enemy approaches, field objectives, gathering nodes, pickups and hand-ins. When a ground route stops short or stalls, Leves checks nearby ground to either side and validates both legs with MappingTheRealm. It tries up to two detours subject to Hub recovery limits. Small changes in an enemy's position no longer cancel each attempt. Leves still checks live attack range.

**Fly over blocked routes** defaults on in **Leves → Settings** and **Hub → Leves → Limits & presets**. It applies even on short trips, independently of **Use flight for long trips**. If ground recovery fails, Leves can use an existing mount, the Hub mount selection or Mount Roulette. It checks character and mesh flight availability, Hub movement preferences and a landing point before takeoff. It waits for actual flight before following a calculated path, verifies touchdown and dismounts before rechecking the objective. A single recovery flight is allowed per approach. Leves will not mount in combat.

If the route remains blocked, check the pause reason, move to clear ground and select **Resume**. A detour or flight never counts as collecting an item or defeating an enemy. Unsupported objectives and manual steps still require your input.

Worldwide travel checks attunement, current gil and your saved maximum fare before casting a teleport. Lifestream still handles the specific city transfers. Leves retains objective-specific NPC, enemy and object checks before interaction. It never uses an unconstrained cross-zone route to bypass those checks. Supervise first runs, particularly landings, city travel and objective handoffs.

## Efficiency and route assistance

Open **Run → Efficiency** in the worldwide browser. Use **Compare A** and **Compare B** on individual entries to compare XP and gil per allowance or per minute. Rank by current job, level or related achievement. The allowance forecast uses the game timer and excludes future loops. The persisted queue reserve and spending limits remain independent of Hub's planning reserve.

- Estimates use observed acceptance-to-receipt medians or manually entered minutes. A batch can overlap several timers. A hand-in confirms a reward, but cannot certify that the full route ran without manual help. Unknown timings and variable rewards stay unpriced.
- Check delivery prices from Inventory and Exchange or enter a unit cost. Estimated net gil uses the first base reward and materials. Travel, quality bonuses, repeat rewards and reservations can change the result.
- History keeps up to 1,000 local receipt, retry, interruption, skip and reported failure events per character alongside the queue. Missing receipts never count as a clear. Previously saved queues keep their schema.
- **Limits & presets → Assist marked enemies on supported partial routes** starts disabled. It adds nearby combat assistance to eligible company defense and breakthrough objectives and eligible elimination, pursuit, wave and drop steps. The active director, leve ID, territory, enemy identity and job controls must match. Manual combat still takes priority. Remain present for special mechanics. Large-scale entries still cost ten allowances and stay partial.
- Hub uses the same embedded pages as Leves and can propose configured routes in its planner. Material and achievement lookups open a preview.

## Editable source and reproducible build

This repository contains both the local battle host and the worldwide extension. Open [SentinelLeves.slnx](SentinelLeves.slnx) with the .NET 10.0.405 SDK or run `python build.py` from a clean checkout on Windows x64 with Python 3.12 and the exact SDK in `global.json`. The build downloads the reviewed Dalamud API 15 archive and Core packages, verifies their SHA-256 digests and builds both projects. No game installation, private repository, old plugin binary or reference implementation is needed for compilation. The test step then downloads the original public 0.2.0.0 ZIP as a comparison fixture.

Run `dotnet run --project checks/NavigationChecks -c Release` for a simulated navigation test without Dalamud. In game, check a moving enemy, a parchment and a gathering node. Verify both side routes, short-distance takeoff, touchdown, dismount, disabled flight, manual takeover and Pause/Resume. Confirm that only an actual interaction advances the objective.

The tested ZIP is `.bin/SentinelLeves.zip`. Its source stamp comes from the current clean Git checkout. Compare independent builds with `Get-FileHash .bin/SentinelLeves.zip`. Publication requires two matching clean builds, all tests, and a main branch push with the explicit release marker. It creates a new immutable tag, downloads the ZIP anonymously and advances the existing public manifest.

The two assemblies reference each other. HostReference compiles the actual host source to metadata only. World compiles against that metadata, then the final host links against the real World assembly. Only the final two runtime assemblies and approved dependencies go into the plugin. The verifier resolves both sides of the boundary and prepares the method bodies.

### Recovery record

The original v0.2.0.0 tag is preserved. Its packaging commit did not contain the two editable projects. The replacement source was reconstructed from the published Sentinel assemblies with ILSpy 10.0.0.8330 and reviewed against the pinned release. This recovers behavior and public contracts. It cannot restore the author's original source formatting, comments or local variable names.

[Windows comparison run](https://github.com/MarshalTitan/SentinelLeves/actions/runs/50947420885) checked 300 API contracts and 2,825 observations including 239 simulated workflow ticks. Coverage includes settings, save and reload, budget limits, job matching, targeting, navigation decisions and ten simulated workflow scenarios. No live game session was used. The tests cannot prove all game hooks, menu layouts or navigation paths work in a live client.

[Third-party notices](THIRD-PARTY-NOTICES.txt) cover bundled Core and Lato. Neither Dalamud nor the recovery tools are redistributed.

## Worldwide coverage

[Per-leve coverage matrix](coverage.csv) · [Installation package and release notes](https://github.com/MarshalTitan/SentinelLeves/releases/tag/v0.3.1.0)

| Leve type | Named entries | Implemented, awaiting live testing | Partial |
| --- | ---: | ---: | ---: |
| Battlecraft | 191 | 121 | 70 |
| Grand Company | 66 | 32 | 34 |
| Tradecraft | 1,120 | 1,000 | 120 |
| Fieldcraft including Fisher | 380 | 335 | 45 |
| Total | 1,757 | 1,488 | 269 |

No newly added route has a verified in-game completion. These counts reflect the installed sheets used for development. Availability changes with the job, rank, unlocks, level, allowances, journal capacity and current NPC rotation. The game determines actual rewards and currently offered leves. Entries with variable XP or gil do not match positive reward minimums.

- Implemented battle routes use the existing combat workflow for confirmed titles, objectives and rewards. Extra handlers cover drops, objects, parchment and bait. Grand Company automation covers interception and mapped defense entries. Escort, weakening and unsupported field mechanics require manual help.
- Miner and botanist routes use leve-specific gathering points and item slots. Fisher and tradecraft use the delivery workflow. Workshop can attempt supported fish sources. Supply other fish manually. Orders can select HQ items and repeat hand-ins when enabled. Handle any unidentified prompt or incompatible item request manually.
- All 180 large-scale entries are partial. Explicit opt-in enables guarded steps on 176. The four without a safe handler block automatic pickup. The menu may require manual selection. Check the exact title and 10-allowance cost. Partial entries can spend allowances if pickup succeeds. Remain available to finish their outstanding steps.
- All new routes require supervised testing. Local checks exercised the data joins, item counts, node mapping, queue limits and persistence, and 252 simulated field runs with and without receipt confirmation.

## Using the worldwide queue

1. Search **Browser** by assignment, item, objective or issuer. Use **Filters** for the expansion, zone, job, cost, rewards and eligibility. Select **Add to queue** for each chosen entry. **Start this leve** replaces the selection with a single run.
2. In **Queue**, reorder entries or repeat individual rows. In **Limits & presets** set the allowance reserve, spending limit, level, achievement or completed journal entry target. Zero disables a limit. Review any preset before starting. Saved character queues return paused after a reload unless safe recovery was explicitly enabled.
3. Enable paid teleports and set a maximum fare if desired. Movement needs MappingTheRealm 2.0+. The flight, combat and optional BossMod settings are shared with local batches. Certain district transfers also need Lifestream. Travel manually when there is no suitable route.
4. **Start queue** checks eligibility and routes to the issuer. For a missing offer, check the NPC category or choose **Skip current leve** after closing dialogue. A skipped entry earns no credit. A defeat waits for revival. Select **Pause** or **Stop** to take control. `/sentinelleves stop` also stops the run.
5. **Check storage** reads the optional Sentinel Inventory observations. Workshop can move suitable whole stacks through open storage and optionally open saddlebags. Select retainers yourself. Oversized stacks, gear and crystals need manual handling. Check [Workshop setup and limits](https://github.com/MarshalTitan/SentinelWorkshop#leve-deliveries).
6. Hub can read the queue and use Start, Pause, Resume and Stop. Hub is optional. The existing local batch controls remain available without it.

## Reference review

[CORE](https://gitlab.com/xivganon/CORE/-/blob/master/aa.lua) separates settings and runtime state. [LEDE](https://gitlab.com/xivganon/LEDE/-/blob/master/LEDE.lua) filters by job, item and name, searches bag slots, and prefers a stocked route. Its [builder](https://gitlab.com/xivganon/LEDE/-/blob/master/LeveListBuilder.js) and [database](https://gitlab.com/xivganon/LEDE/-/blob/master/DB.lua) use a triple-delivery flag. Sentinel resolves every item slot, repeat count, destination and allowance price from current game data. The historical issuer totals differed from the current sheets. Neither Lua code nor database rows are bundled. The upstream projects publish their own [CORE license](https://gitlab.com/xivganon/CORE/-/blob/master/LICENSE) and [LEDE license](https://gitlab.com/xivganon/LEDE/-/blob/master/LICENSE).

## Earlier versions

Sentinel Leves 0.1.1.8 connects the shared window controls to **Sentinel Hub → Appearance → Theme Manager**. The local theme remains available when Hub is closed or disabled. The package updates the shared Core libraries and version metadata. The 0.1.1.7 gameplay methods are unchanged. Supervised in-game appearance checks remain pending.

Sentinel Leves 0.1.1.7 displays MTitan as the author in Dalamud. Gameplay, preferences and the Obsidian icon are unchanged.

Sentinel Leves 0.1.1.6 updates the installer and bundled icon to the shared Obsidian shield. Existing preferences and gameplay behavior are unchanged.

Sentinel Leves 0.1.1.5 reports workflow transitions and reward confirmations to optional local Sentinel listeners. Sentinel Goals counts a battleleve only after the journal and reward receipt agree. No NPC or player names, dialogue, coordinates or chat are sent.

Version 0.1.1.4 adds Modern 3 / Obsidian and an adjustable text size. Choose Obsidian or Modern 2 under **Settings**. Self-defense and the wanted target Fernehalwes retain the changes from 0.1.1.3. In-game verification is pending.

## Install or update

Use the [MarshalTitan Sentinel catalog](https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json) in Dalamud under **Settings → Experimental → Custom Plugin Repositories**. Open `/xlplugins` and install or update **Sentinel Leves**. Open it with `/sentinelleves`. Stop with the Stop button or `/sentinelleves stop`.

## Try one local battle batch

1. Select **Local battle batches**. Load MappingTheRealm 2.0+. Enable TextAdvance to advance NPC conversations automatically. Without it, advance ordinary dialogue yourself.
2. At Rurubana, choose the four-leve shortcut. Set **Run reward limit** to **4** and choose **Auto-attack**. Set the desired difficulty from +0 to +4. Ground movement is sufficient for this test.
3. Press Start. The plugin checks the journal after each pickup. It takes available selected titles up to the reward limit, free journal slots and spendable allowances. It declines the game’s return offer between objectives and accepts after the last leve. It then claims the batch and repeats until it reaches your reward limit or you press Stop.
4. While a local battle batch is running, use **Pause**, **Resume** or **Stop** directly on **Run**. Movement input during a local battle objective yields control and discards the old path. After movement stops and a quiet second passes, Leves rechecks the active objective. Deliberate pauses, failed paths and other queue types still require review.
5. Check **Diagnostics** if the run is waiting. Resolve unrelated windows in game. Start can resume a selected active leve or a batch in the journal. A reward counts when its own completion action and journal removal are observed.

**Run reward limit** sets the maximum number of turn-ins across a run. **Allowances to save** sets the amount to leave unused. With 51 available and 4 saved, 47 new pickups are possible before any allowance regeneration. Already accepted leves cost no additional allowance.

## Taking control during a run

Move or attack whenever you need to. Sentinel releases its path and waits about one second after movement or 2.8 seconds after a manual attack or target change. It then rechecks the leve and plans from your current position. The batch and reward counter stay intact.

**Waiting** keeps your run open. At the allowance reserve or with a full journal, Sentinel waits for capacity. If no selected offers are available, it checks again once a minute. It also waits during loading, defeat, unexpected prompts or travel outside the leve territory. It will only resume on the character who started the run. Stop remains available while waiting. Use it before leaving the game unattended. A plugin reload ends the current session.

## Necrologos and combat

During **Necrologos: Pale Oblation**, Sentinel can engage Fernehalwes before you collect the first page. It also recognizes the Butcher Basilisk, Hungry Dreadwolf and Void Slave. After combat it continues collecting pages from your current position.

On any active battleleve, an enemy targeting you in combat or casting at you takes priority over objectives. Your enemy list covers gaps between attacks. For a FATE or another leve, Sentinel requires both a direct attack and an entry on your enemy list. It does not level sync you. A nearby idle monster needs a valid leve objective to qualify. **Diagnostics** shows the last selected enemy and why it was chosen.

**Auto-attack** and **BossMod** also defend you during ground travel and resume your route when combat ends. Machinist stops at a gap of 25 yalms or fires from the current position if closer. If the target takes no damage for six seconds, Sentinel tries a shorter range. **BossMod** uses a named rotation preset with automatic targeting and AI positioning off. An empty preset falls back to normal auto-attack. **Manual** waits for the player to fight. Disable competing movement and targeting automation before starting.

## When auto-attack fails to start

In **Auto-attack** mode on Machinist, Leves waits 3.5 seconds for an initial hit on a verified defeat target. If combat has not started and the target has taken no damage, Leves rechecks the active leve, target, range and game action status before trying Split Shot or Heated Split Shot. It allows one more accepted shot after six seconds without progress. The usual 25-second timeout still applies.

The run panel and Diagnostics distinguish a declined auto-attack request, an accepted request that left auto-attack off, and a toggle that switched off later. A separate message reports the game’s response to the recovery shot. If right-click also fails, check whether another plugin manages auto-attacks outside combat. Leves leaves other plugins’ settings alone.

To verify **Subduing the Subprime**, watch both marked Baert Trading Company Guards. Each should take damage without a manual opener. Manual input gives control back to the player, including on the same target. Recovery is disabled in Manual mode, with a configured BossMod rotation, on other jobs, during travel defence and for partial or pacification objectives.

## Don’t Forget to Cry

A marked Balor’s Bell qualifies for the same recovery only while out of Tears of Nepenthe with no spawn pending. The spawned Balor keeps its normal combat handling. To verify in game, start out of bait on Machinist, confirm the Bell is defeated from range and check that the next bottle is used at a Prime Location.

Sentinel clears nearby marked enemies and prioritizes an attacking enemy or a spawned Balor. With Tears of Nepenthe in the bag, it selects a Prime Location and stays still while using the item. It waits for the bottle count to drop before choosing the next spot. When the supply runs out, it waits briefly for a spawn, then looks for a marked Balor’s Bell. After three unconfirmed item attempts, item use waits for you to resolve the location manually.

[Previous release notes](https://github.com/MarshalTitan/SentinelLeves/releases/tag/v0.1.1.8)


## 0.3.1.1 · Appearance

Embedded Leves settings now use Hub’s active theme, switches and scale. Independent settings and automation preferences stay intact.
