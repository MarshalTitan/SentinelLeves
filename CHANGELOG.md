# Sentinel Leves 0.3.1.8

- Apply Hub’s shared flight recovery, mount and dismount restrictions alongside existing Leves settings. Ground detours and objective checks stay in Leves so a blocked approach triggers only one recovery sequence.

## Sentinel Leves 0.3.1.7

- Enemy approaches now use ground detours, including short ranged approaches. Small target movements no longer reset every attempt.
- Added **Fly over blocked routes** for local and worldwide leves. When ground recovery fails, Leves can mount outside combat, confirm takeoff, fly to a checked landing and dismount before rechecking the objective.
- Enabled by default in Leves and Hub, independent of long-trip flight. Existing Hub restrictions still apply. Added simulated movement and settings checks. Live terrain verification is pending.

## Sentinel Leves 0.3.1.6

- When a ground route ends short or stalls, Leves checks side routes around the obstruction. It validates both legs with MappingTheRealm and respects Hub recovery limits.
- Keep the active parchment selected during a detour in Necrologos: Pale Oblation while it remains available. A blocked route now explains how to move clear and resume.
- Added simulated navigation checks. Live terrain verification is pending.

## Sentinel Leves 0.3.1.5

- Fixed a pause during local battle objectives such as Don't Forget to Cry. Movement input gives you control, then Leves checks the journal and resumes from your current position after a quiet second.
- Added Pause and Resume beside Stop in local battle batches. Deliberate pauses and route errors stay paused until reviewed. The run screen shows the reason.
- Updated the bundled navigation libraries to SentinelCore 0.13.0.3. Existing settings are unchanged. Live gameplay confirmation is pending.

## Sentinel Leves 0.3.1.4

Use the shared movement settings when choosing flight and mount thresholds. Resume the next step after a confirmed dismount or arrival. Approach ranged targets from a viable attack position with a fallback if the projected route fails. Preserve bait handling and combat ownership.

Live gameplay verification is pending.

## Sentinel Leves 0.3.1.3

- Recover stalled Machinist auto-attacks against marked defeat targets, including the guards in Subduing the Subprime. Leves checks for damage and combat before trying Split Shot or Heated Split Shot after 3.5 seconds.
- Show when the game accepts an auto-attack request but the toggle stays off. Leave player-controlled auto-attacks alone after manual takeover.
- Preserve the bait checks in Don’t Forget to Cry, manual combat and configured BossMod rotations. Added simulated pull and handoff checks. Live gameplay confirmation is pending.

## Sentinel Leves 0.3.1.2

- Fixed a stall during Don’t Forget to Cry when Machinist selected a marked Balor’s Bell but auto-attack never landed. With no bait left, Leves can use Split Shot or Heated Split Shot after 3.5 seconds without damage.
- Show the game’s response to a recovery shot in the run panel. Stop recovery on combat or damage and respect manual input. Manual mode and configured BossMod rotations are unchanged.
- Includes simulated combat and input tests. Live gameplay confirmation is pending.

## Sentinel Leves 0.3.1.1

Embedded Leves settings now use Hub’s active theme, switches and scale. Independent settings and automation preferences stay intact.

## Sentinel Leves 0.3.1.0

- Select a Workshop acquisition strategy in Materials, including through Hub. Self-Sufficient overrides purchase permissions. Automatic shopping also requires the current Workshop character’s explicit approval and budget.
- Review missing ingredient prices, bundle quantities and vendor locations in Exchange. Leveling estimates now consolidate shared ingredients and preserve protected stock.
- Recheck job level, target and allowance budget before handing off the next leveling batch and before accepting a new leve. Preserve existing receipt and quality checks.
- Synchronize appearance through SentinelCore 0.11.0.1. Native interactions, movement and real purchases require supervised game validation.

## Sentinel Leves 0.3.0.0

- Set targets for eight crafters and three gatherers. Compare eligible routes and recalculate after verified rewards or levels gained in Workshop.
- Queue repeated deliveries, review HQ and NQ stock and prepare supported products with Workshop 0.3.0.1. Enable batch access in Workshop first.
- Track allowances, hand-ins, receipts and spending across interruptions. Optional upgrades use designated crafting sets and suitable owned equipment.
- Use the same controls in Hub or Leves. Link achievement progress with Goals and review interruptions in Rewind.
- 1,488 of 1,757 named entries have implementations awaiting live testing. The other 269 need supervision, including every large-scale entry. Check Coverage before spending allowances.

## Sentinel Leves 0.2.2.1

- **Coverage** now offers the Puni.sh repository only if MappingTheRealm is missing. Check navigation readiness, open settings and see when to enable or update the installed plugin through Dalamud.
- Local batches, worldwide routes, saved settings and Hub controls are unchanged.

## Sentinel Leves 0.2.2.0

- Enable MappingTheRealm 2.0+ from Puni.sh for local batches and worldwide movement. Copy the repository and check status on Coverage.
- Cancel old calculations when changing zones. Check every waypoint and final elevation before following a route. Use Hub to pause, resume or stop owned movement.
- Saved queues, local settings and fare limits carry forward. Continue using Lifestream for supported city transfers. Supervised gameplay verification is pending.

## Sentinel Leves 0.2.1.1

Choose **Prism / Liquid Crystal** in the window theme picker or apply it across plugins from Sentinel Hub. The blue-violet glass, bright text and cyan controls match the default Sentinel Prism finish. Your current appearance stays selected until you change it.

## Sentinel Leves 0.2.1.0

- Compare XP, gil, duration and cost across two routes. See allowance regeneration, reserves, recorded hand-ins, retry causes and reported failures in **Efficiency**.
- Use optional Inventory and Exchange estimates or enter your own unit costs. Unknown prices and times stay visible.
- Review the first configured leve in Hub. Go directly to material matches or open a local Rewind report.
- Optionally assist nearby marked enemies on eligible partial battle and company objectives. This setting starts off. Confirm the route, supervise special steps and check allowance costs before starting.
- Both projects now build from editable public source. Existing Northern Thanalan settings and worldwide queues keep their formats.

Regression tests compare the original 0.2.0.0 binaries with simulated game inputs. In-game verification is pending.
