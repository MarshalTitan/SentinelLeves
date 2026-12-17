# Sentinel Leves

Sentinel Leves runs selected battleleves offered by Rurubana in Camp Bluefog, Northern Thanalan. Version 0.1.1.1 adjusts Machinist range and item use in Don’t Forget to Cry. In-game verification is pending.

## Install or update

Use the [MarshalTitan Sentinel catalog](https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json) in Dalamud under **Settings → Experimental → Custom Plugin Repositories**. Open `/xlplugins` and install or update **Sentinel Leves**. Open it with `/sentinelleves`. Stop with the Stop button or `/sentinelleves stop`.

## Try one batch

1. Load vnavmesh. Enable TextAdvance to advance NPC conversations automatically. Without it, advance ordinary dialogue yourself.
2. At Rurubana, choose the four-leve shortcut. Set **Run reward limit** to **4** and choose **Auto-attack**. Set the desired difficulty from +0 to +4. Ground movement is sufficient for this test.
3. Press Start. The plugin checks the journal after each pickup. It takes available selected titles up to the reward limit, free journal slots and spendable allowances. It declines the game’s return offer between objectives and accepts after the last leve. It then claims the batch and repeats until a limit is reached or no selected offers remain.
4. If the run stops, check **Diagnostics**. Resolve unrelated windows before restarting. Start can resume a selected active leve or a batch in the journal. A reward counts when its own completion action and journal removal are observed.

**Run reward limit** sets the maximum number of turn-ins across a run. **Allowances to save** sets the amount to leave unused. With 51 available and 4 saved, 47 new pickups are possible before any allowance regeneration. Already accepted leves cost no additional allowance.

**Auto-attack** targets matching marked enemies. Machinist stops at a gap of 25 yalms or fires from the current position if closer. If the target takes no damage for six seconds, Sentinel tries a shorter range. **BossMod** uses a named rotation preset with automatic targeting and AI positioning off. An empty preset falls back to normal auto-attack. **Manual** waits for the player to fight. Disable competing movement and targeting automation before starting.

## Don’t Forget to Cry

Sentinel clears nearby marked enemies and prioritizes an attacking enemy or a spawned Balor. With Tears of Nepenthe in the bag, it selects a Prime Location and stays still while using the item. It waits for the bottle count to drop before choosing the next spot. When the supply runs out, it waits briefly for a spawn, then looks for a marked Balor’s Bell. Three unconfirmed item attempts stop the run with a diagnostic message.

[Release notes](https://github.com/MarshalTitan/SentinelLeves/releases/tag/v0.1.1.1)
