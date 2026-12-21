# Sentinel Leves

Sentinel Leves runs selected battleleves offered by Rurubana in Camp Bluefog, Northern Thanalan.

Sentinel Leves 0.1.1.8 connects the shared window controls to **Sentinel Hub → Appearance → Theme Manager**. The local theme remains available when Hub is closed or disabled. The package updates the shared Core libraries and version metadata. The 0.1.1.7 gameplay methods are unchanged. Supervised in-game appearance checks remain pending.

Sentinel Leves 0.1.1.7 displays MTitan as the author in Dalamud. Gameplay, preferences and the Obsidian icon are unchanged.

Sentinel Leves 0.1.1.6 updates the installer and bundled icon to the shared Obsidian shield. Existing preferences and gameplay behavior are unchanged.

Sentinel Leves 0.1.1.5 reports workflow transitions and reward confirmations to optional local Sentinel listeners. Sentinel Goals counts a battleleve only after the journal and reward receipt agree. No NPC or player names, dialogue, coordinates or chat are sent.

Version 0.1.1.4 adds Modern 3 / Obsidian and an adjustable text size. Choose Obsidian or Modern 2 under **Settings**. Self-defense and the wanted target Fernehalwes retain the changes from 0.1.1.3. In-game verification is pending.

## Install or update

Use the [MarshalTitan Sentinel catalog](https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json) in Dalamud under **Settings → Experimental → Custom Plugin Repositories**. Open `/xlplugins` and install or update **Sentinel Leves**. Open it with `/sentinelleves`. Stop with the Stop button or `/sentinelleves stop`.

## Try one batch

1. Load vnavmesh. Enable TextAdvance to advance NPC conversations automatically. Without it, advance ordinary dialogue yourself.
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

[Release notes](https://github.com/MarshalTitan/SentinelLeves/releases/tag/v0.1.1.8)
