# Sentinel Leves

Sentinel Leves 0.2.2.1 indexes the installed game sheets and adds a character-specific worldwide queue. **Open `/sentinelleves` and check the route status before spending allowances.** Use **Local battle batches** to keep the previous Northern Thanalan workflow and preferences.

## Navigation for local and worldwide runs

Add `https://love.puni.sh/ment.json` to the Dalamud custom repositories and enable **[MappingTheRealm](https://github.com/PunishXIV/MappingTheRealm) (MTR) 2.0+** from Puni.sh. Leves uses native IPC. Open **Coverage** to check readiness and open settings. Only missing installs show the repository. Disabled and outdated copies show how to enable or update MappingTheRealm in Dalamud. Let the territory mesh finish building. A projected landing or objective still needs a usable path at the right height. Review the journal and resume after a failed route. Stop or pause through Hub or use the local controls.

Worldwide travel checks attunement, current gil and your saved maximum fare before casting a teleport. Lifestream still handles the specific city transfers. Leves retains objective-specific NPC, enemy and object checks before interaction. It never uses an unconstrained cross-zone route to bypass those checks. Supervise first runs, particularly landings, city travel and objective handoffs.

## Efficiency and route assistance

Open **Run → Efficiency** in the worldwide browser. Use **Compare A** and **Compare B** on individual entries to compare XP and gil per allowance or per minute. Rank by current job, level or related achievement. The allowance forecast uses the game timer and excludes future loops. The persisted queue reserve and spending limits remain independent of Hub's planning reserve.

- Estimates use observed acceptance-to-receipt medians or manually entered minutes. A batch can overlap several timers. A hand-in confirms a reward, but cannot certify that the full route ran without manual help. Unknown timings and variable rewards stay unpriced.
- Check delivery prices from Inventory and Exchange or enter a unit cost. Estimated net gil uses the first base reward and materials. Travel, quality bonuses, repeat rewards and reservations can change the result.
- History keeps up to 1,000 local receipt, retry, interruption, skip and reported failure events per character alongside the queue. Missing receipts never count as a clear. Previously saved queues keep their schema.
- **Limits & presets → Assist marked enemies on supported partial routes** starts disabled. It adds nearby combat assistance to eligible company defense and breakthrough objectives and eligible elimination, pursuit, wave and drop steps. The active director, leve ID, territory, enemy identity and job controls must match. Manual combat still takes priority. Remain present for special mechanics. Large-scale entries still cost ten allowances and stay partial.
- Hub can read a proposed first entry, estimated queue time when known and display preferences. Material lookup only opens the browser. Starting still requires the configured queue. **Report Issue** opens local Rewind review when available.

## Editable source and reproducible build

This repository contains both the local battle host and the worldwide extension. Open [SentinelLeves.slnx](SentinelLeves.slnx) with the .NET 10.0.405 SDK or run `python build.py` from a clean checkout on Windows x64 with Python 3.12 and the exact SDK in `global.json`. The build downloads the reviewed Dalamud API 15 archive and Core packages, verifies their SHA-256 digests and builds both projects. No game installation, private repository, old plugin binary or reference implementation is needed for compilation. The test step then downloads the original public 0.2.0.0 ZIP as a comparison fixture.

The tested ZIP is `.bin/SentinelLeves.zip`. Its source stamp comes from the current clean Git checkout. Compare independent builds with `Get-FileHash .bin/SentinelLeves.zip`. Publication requires two matching clean builds, all tests, and a main branch push with the explicit release marker. It creates a new immutable tag, downloads the ZIP anonymously and advances the existing public manifest.

The two assemblies reference each other. HostReference compiles the actual host source to metadata only. World compiles against that metadata, then the final host links against the real World assembly. Only the final two runtime assemblies and approved dependencies go into the plugin. The verifier resolves both sides of the boundary and prepares the method bodies.

### Recovery record

The original v0.2.0.0 tag is preserved. Its packaging commit did not contain the two editable projects. The replacement source was reconstructed from the published Sentinel assemblies with ILSpy 10.0.0.8330 and reviewed against the pinned release. This recovers behavior and public contracts. It cannot restore the author's original source formatting, comments or local variable names.

[Windows comparison run](https://github.com/MarshalTitan/SentinelLeves/actions/runs/50947420885) checked 300 API contracts and 2,825 observations including 239 simulated workflow ticks. Coverage includes settings, save and reload, budget limits, job matching, targeting, navigation decisions and ten simulated workflow scenarios. No live game session was used. The tests cannot prove all game hooks, menu layouts or navigation paths work in a live client.

[Third-party notices](THIRD-PARTY-NOTICES.txt) cover bundled Core and Lato. Neither Dalamud nor the recovery tools are redistributed.

## Worldwide coverage

[Per-leve coverage matrix](coverage.csv) · [Installation package and release notes](https://github.com/MarshalTitan/SentinelLeves/releases/tag/v0.2.1.0)

| Leve type | Named entries | Implemented, awaiting live testing | Partial |
| --- | ---: | ---: | ---: |
| Battlecraft | 191 | 110 | 81 |
| Grand Company | 66 | 16 | 50 |
| Tradecraft | 1,120 | 1,000 | 120 |
| Fieldcraft including Fisher | 380 | 335 | 45 |
| Total | 1,757 | 1,461 | 296 |

No newly added route has a verified in-game completion. These counts reflect the installed sheets used for development. Availability changes with the job, rank, unlocks, level, allowances, journal capacity and current NPC rotation. The game determines actual rewards and currently offered leves. Entries with variable XP or gil do not match positive reward minimums.

- Implemented battle routes use the existing combat workflow for confirmed titles, objectives and rewards. Extra handlers cover drops, objects, parchment and bait. Grand Company automation covers interception. Escort, defense, weakening and other unsupported field objectives require manual help.
- Miner and botanist routes use leve-specific gathering points and item slots. Fisher and tradecraft use the delivery workflow. For Fisher, supply the fish before starting. Orders can select HQ items and repeat hand-ins when enabled. Handle any unidentified prompt or incompatible item request manually.
- All 180 large-scale entries are partial. The menu may require manual selection. Check the exact title and 10-allowance cost. Partial entries can spend allowances if pickup succeeds. Remain available to finish their outstanding steps.
- All new routes require supervised testing. Local checks exercised the data joins, item counts, node mapping, queue limits and persistence, and 252 simulated field runs with and without receipt confirmation.

## Using the worldwide queue

1. Search **Browser** by assignment, item, objective or issuer. Use **Filters** for the expansion, zone, job, cost, rewards and eligibility. Select **Add to queue** for each chosen entry. **Start this leve** replaces the selection with a single run.
2. In **Queue**, reorder entries or repeat individual rows. In **Limits & presets** set the allowance reserve, spending limit, level, achievement or completed journal entry target. Zero disables a limit. Review any preset before starting. Saved character queues return paused after a reload.
3. Enable paid teleports and set a maximum fare if desired. Movement needs MappingTheRealm 2.0+. The flight, combat and optional BossMod settings are shared with local batches. Certain district transfers also need Lifestream. Travel manually when there is no suitable route.
4. **Start queue** checks eligibility and routes to the issuer. For a missing offer, check the NPC category or choose **Skip current leve** after closing dialogue. A skipped entry earns no credit. A defeat waits for revival. Select **Pause** or **Stop** to take control. `/sentinelleves stop` also stops the run.
5. Delivery stock checks use carried items. **Check storage** reads the optional Sentinel Inventory observations. Retrieve stored items manually. **Open Workshop** prepares a draft. To automate eligible missing crafts, enable order creation in Leves and allow Leves orders in Workshop's Plugins page. Workshop must have an empty queue. A submitted order is managed separately in Workshop and can consume materials. Leves rechecks actual inventory before travel.
6. Hub can read the queue and use Start, Pause, Resume and Stop. Hub is optional. The existing local batch controls remain available without it.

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
4. Check **Diagnostics** if the run is waiting. Resolve unrelated windows in game. Start can resume a selected active leve or a batch in the journal. A reward counts when its own completion action and journal removal are observed.

**Run reward limit** sets the maximum number of turn-ins across a run. **Allowances to save** sets the amount to leave unused. With 51 available and 4 saved, 47 new pickups are possible before any allowance regeneration. Already accepted leves cost no additional allowance.

## Taking control during a run

Move or attack whenever you need to. Sentinel releases its path and waits about one second after movement or 2.8 seconds after a manual attack or target change. It then rechecks the leve and plans from your current position. The batch and reward counter stay intact.

**Waiting** keeps your run open. At the allowance reserve or with a full journal, Sentinel waits for capacity. If no selected offers are available, it checks again once a minute. It also waits during loading, defeat, unexpected prompts or travel outside the leve territory. It will only resume on the character who started the run. Stop remains available while waiting. Use it before leaving the game unattended. A plugin reload ends the current session.

## Necrologos and combat

During **Necrologos: Pale Oblation**, Sentinel can engage Fernehalwes before you collect the first page. It also recognizes the Butcher Basilisk, Hungry Dreadwolf and Void Slave. After combat it continues collecting pages from your current position.

On any active battleleve, an enemy targeting you in combat or casting at you takes priority over objectives. Your enemy list covers gaps between attacks. For a FATE or another leve, Sentinel requires both a direct attack and an entry on your enemy list. It does not level sync you. A nearby idle monster needs a valid leve objective to qualify. **Diagnostics** shows the last selected enemy and why it was chosen.

**Auto-attack** and **BossMod** also defend you during ground travel and resume your route when combat ends. Machinist stops at a gap of 25 yalms or fires from the current position if closer. If the target takes no damage for six seconds, Sentinel tries a shorter range. **BossMod** uses a named rotation preset with automatic targeting and AI positioning off. An empty preset falls back to normal auto-attack. **Manual** waits for the player to fight. Disable competing movement and targeting automation before starting.

## Don’t Forget to Cry

Sentinel clears nearby marked enemies and prioritizes an attacking enemy or a spawned Balor. With Tears of Nepenthe in the bag, it selects a Prime Location and stays still while using the item. It waits for the bottle count to drop before choosing the next spot. When the supply runs out, it waits briefly for a spawn, then looks for a marked Balor’s Bell. After three unconfirmed item attempts, item use waits for you to resolve the location manually.

[Previous release notes](https://github.com/MarshalTitan/SentinelLeves/releases/tag/v0.1.1.8)

