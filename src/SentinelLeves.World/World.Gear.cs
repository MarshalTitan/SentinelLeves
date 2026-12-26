using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Player;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Gear = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureGearsetModule;
using Flags = FFXIVClientStructs.FFXIV.Client.Game.InventoryItem.ItemFlags;

namespace SentinelLeves;

public static partial class World
{
    // Use the game's own recommendation and update functions. Never write native
    // item or gearset memory. No pointers survive a framework tick.
    private sealed record GearCheck(ulong Owner,int Job,int Slot,int Level,string Name,
        uint[] Original,int Skill,int Control,int Cp,long Deadline)
    {
        public uint[]? Expected;
        public bool Saving;
    }
    private static GearCheck? upgrade;
    private static string upgradeMessage="";
    private static (ulong Owner,int Job,int Slot,int Level) lastUpgrade;
    private static long gearWait;

    private static void ClearUpgrade()
    {
        gearWait=0;upgrade=null;lastUpgrade=default;upgradeMessage="";
    }
    private static bool GearStop(string reason)
    {
        ClearUpgrade();
        Pause(reason);
        upgradeMessage=reason;
        return false;
    }

    // Protect quality-dependent and special stats too. Reject a downgrade in
    // any attribute and require an improvement in a crafting stat.
    internal static bool GearGain(Dictionary<uint,int> before,Dictionary<uint,int> after)
    {
        if(before.Any(pair=>after.GetValueOrDefault(pair.Key)<pair.Value))return false;
        // BaseParam row IDs for CP, craftsmanship and control.
        return new uint[]{11,70,71}.Any(key=>after.GetValueOrDefault(key)>before.GetValueOrDefault(key));
    }
    private static unsafe bool Standard(InventoryItem* item) => item!=null && !item->IsSymbolic &&
        (item->ItemId==0 || item->Quantity==1 && (item->Flags & ~Flags.HighQuality)==0 &&
            item->GlamourId==0 && !item->Materia.ContainsAnyExcept((ushort)0) &&
            !item->Stains.ContainsAnyExcept((byte)0));

    private static unsafe uint GearItem(InventoryItem* item) =>
        item->ItemId+((item->Flags & Flags.HighQuality)!=0?1_000_000u:0);

    private static bool GearStats(uint item,int level,out Dictionary<uint,int> stats)
    {
        stats=new();
        if(item==0)return true;
        var index=item%1_000_000;
        if(!sheets.GetExcelSheet<Lumina.Excel.Sheets.Item>().TryGetRow(index,out var row) ||
            row.LevelEquip>level || row.EquipSlotCategory.RowId==0 || row.Rarity>2 ||
            row.ItemSpecialBonus.RowId!=0 || row.IsCollectable)return false;
        for(int i=0;i<row.BaseParam.Count;i++)
        {
            var id=row.BaseParam[i].RowId;
            if(id!=0)stats[id]=stats.GetValueOrDefault(id)+row.BaseParamValue[i];
        }
        if(item>=1_000_000)
            for(int i=0;i<row.BaseParamSpecial.Count;i++)
            {
                var id=row.BaseParamSpecial[i].RowId;
                if(id!=0)stats[id]=stats.GetValueOrDefault(id)+row.BaseParamValueSpecial[i];
            }
        return stats.Count>0;
    }

    private static unsafe bool AtRest()
    {
        var status=Conditions.Instance();
        var units=RaptureAtkUnitManager.Instance();
        var stage=AtkStage.Instance();
        var map=AgentMap.Instance();
        if(status==null || units==null || stage==null || map==null || map->IsPlayerMoving ||
            !status->Normal || status->Occupied || status->TradeOpen || status->Crafting ||
            status->Gathering || status->Casting || status->Mounted || status->OccupiedSummoningBell ||
            stage->DragDropManager.IsDragging || stage->DragDropManager.ReclickToDrop)return false;
        foreach(var name in new[]{"RecommendEquip","GearSetList","GearSetPreview","Character","ContextMenu",
            "ContentsFinderConfirm","MiragePrismMiragePlate","Repair","InventoryBuddy","SelectOk","Trade"})
        {
            var unit=units->GetAddonByName(name);
            if(unit!=null && unit->IsVisible)return false;
        }
        return true;
    }

    private static readonly InventoryType[] GearBags={
        InventoryType.ArmoryMainHand,InventoryType.ArmoryOffHand,InventoryType.ArmoryHead,
        InventoryType.ArmoryBody,InventoryType.ArmoryHands,InventoryType.ArmoryWaist,
        InventoryType.ArmoryLegs,InventoryType.ArmoryFeets,InventoryType.ArmoryEar,
        InventoryType.ArmoryNeck,InventoryType.ArmoryWrist,InventoryType.ArmoryRings,
        InventoryType.ArmoryRings,InventoryType.ArmorySoulCrystal
    };

    private static unsafe uint[]? Proposal(RecommendEquipModule* rec,InventoryManager* inventory,
        InventoryContainer* live,GearCheck check)
    {
        if(rec->ClassJob!=check.Job || rec->Level!=check.Level || rec->IsSetupForDifferentClassJob ||
            rec->RecommendedItems.Length!=14)return null;
        var result=(uint[])check.Original.Clone();
        var used=new HashSet<nint>();
        bool changed=false;
        for(int i=0;i<14;i++)
        {
            InventoryItem* target=rec->RecommendedItems[i].Value;
            var old=live->GetInventorySlot(i);
            if(target==old || target==null && check.Original[i]==0)continue;
            // Only inspect a pointer after resolving it to a live, matching
            // Armoury slot. Never authorize unequipping, ring swaps or crystals.
            if(target==null || i is 5 or 13 || !used.Add((nint)target))return null;
            var bag=inventory->GetInventoryContainer(GearBags[i]);
            if(bag==null || !bag->IsLoaded)return null;
            bool found=false;
            for(int n=0;n<bag->Size;n++)if(bag->GetInventorySlot(n)==target){found=true;break;}
            if(!found || !Standard(target) || target->ItemId==0 || target->Condition<5000)return null;
            uint id=GearItem(target);
            if(id==check.Original[i] || !GearStats(check.Original[i],check.Level,out var before) ||
                !GearStats(id,check.Level,out var after) || !GearGain(before,after))return null;
            changed=true;
            result[i]=id;
        }
        return changed?result:null;
    }

    private static unsafe bool UpgradeEquipment(int job)
    {
        try
        {
            int slot=plan.UpgradeGear && job is >=8 and <=15 &&
                plan.UpgradeSets is {Length:19}?plan.UpgradeSets[job]-1:-1;
            if(slot<0)return upgrade==null || GearStop("Upgrade permission changed. Check equipped gear.");
            int level=knownJobs.GetValueOrDefault(job).Level;
            var key=(owner,job,slot,level);
            if(upgrade==null && lastUpgrade==key)return true;

            long now=Environment.TickCount64;
            bool Skip(string why)
            {
                lastUpgrade=key;upgradeMessage=why;gearWait=0;upgrade=null;
                return true;
            }
            bool Pending(string why)
            {
                if(gearWait==0)gearWait=now+12000;
                if(now>(upgrade?.Deadline??gearWait))
                    return upgrade?.Expected!=null ? GearStop("Upgrade unconfirmed. Inspect gear and the designated set.") :
                        Skip("No automatic gear change. "+why);
                Wait(why);
                return false;
            }
            if(!IsLive || !state.Active || paused || player.ClassJob.RowId!=job || level<=0 ||
                upgrade is {} held && (held.Owner,held.Job,held.Slot,held.Level)!=key)
                return GearStop("Job or character changed. Recheck the designated set.");
            if(!lease.IsHeld && !lease.TryAcquire())return Pending("Waiting for activity control.");
            if(!client.Available || client.InCombat || !client.Overworld || client.DialogueOpen ||
                client.Dead || state.BatchId.Length!=0 || now<nextChange || !AtRest())
                return Pending("Waiting for a safe gear check.");

            var sets=Gear.Instance();
            var inventory=InventoryManager.Instance();
            var rec=RecommendEquipModule.Instance();
            if(sets==null || inventory==null || rec==null)return Pending("Waiting for equipment data.");
            if(slot>=sets->Entries.Length || !sets->IsValidGearset(slot))
                return GearStop("Designated crafting set unavailable.");
            var set=sets->GetGearset(slot);
            if(set==null || set->ClassJob!=job || (set->Flags & Gear.GearsetFlag.Exists)==0 ||
                (set->Flags & Gear.GearsetFlag.MainHandMissing)!=0)
                return GearStop("Check the job and main tool of the designated set.");
            if(sets->CurrentGearsetIndex!=slot)
                return upgrade!=null ? GearStop("Active gearset changed during upgrade.") :
                    Skip("Upgrade skipped. Equip the designated set first.");
            var live=inventory->GetInventoryContainer(InventoryType.EquippedItems);
            if(live==null || !live->IsLoaded || live->Size<14 || set->Items.Length!=14)
                return Pending("Waiting for all equipped slots.");

            bool special=set->GlamourSetLink!=0 || set->BannerIndex!=0 ||
                set->GlassesIds.ContainsAnyExcept((ushort)0) || set->Items[13].ItemId!=0;
            var current=new uint[14];
            var saved=new uint[14];
            for(int i=0;i<14;i++)
            {
                var entry=set->Items[i];
                if((entry.Flags & Gear.GearsetItemFlag.ItemMissing)!=0)
                    return GearStop("A designated gearset item is missing.");
                var item=live->GetInventorySlot(i);
                if(item==null || item->IsSymbolic)return Pending("Waiting for equipped item identities.");
                special|=!Standard(item) || entry.GlamourId!=0 || entry.Stain0Id!=0 || entry.Stain1Id!=0 ||
                    entry.Materia.ContainsAnyExcept((ushort)0);
                current[i]=GearItem(item);saved[i]=entry.ItemId;
            }
            if(special)return upgrade!=null ? GearStop("Protected gear detected during an upgrade.") :
                Skip("Protected, melded, portrait or specialist gear left unchanged.");
            int skill=player.GetAttribute(PlayerAttribute.Craftsmanship);
            int control=player.GetAttribute(PlayerAttribute.Control);
            int cp=(int)(objects.LocalPlayer?.MaxCp??0);
            if(skill<=0 || control<=0 || cp<=0 || current[0]==0)return Pending("Waiting for crafting attributes.");
            if(upgrade==null)
            {
                if(!current.SequenceEqual(saved))return Skip("Unsaved equipment changes left untouched.");
                if(rec->IsUpdating || !rec->SetupForClassJob((byte)job))return Pending("Checking available equipment.");
                upgrade=new(owner,job,slot,level,set->NameString,current,skill,control,cp,now+12000);
                return Pending("Reviewing the game's recommended crafting gear.");
            }
            var step=upgrade;
            if(step.Name!=set->NameString)return GearStop("The designated set changed during an upgrade.");
            if(step.Saving)
            {
                if(!current.SequenceEqual(step.Expected!))return GearStop("Gear changed during save. Verify the designated set.");
                if(!saved.SequenceEqual(current))return Pending("Verifying the updated gearset.");
                RefreshJobs(true);
                return Skip("Equipped and verified improved crafting gear in set "+(slot+1)+".");
            }
            if(!saved.SequenceEqual(step.Original))return GearStop("The saved gearset changed during verification.");
            if(now>step.Deadline)return Pending("Equipment verification timed out.");
            if(step.Expected==null)
            {
                if(rec->IsUpdating)return Pending("Reviewing recommended gear.");
                if(!current.SequenceEqual(step.Original) || skill!=step.Skill || control!=step.Control || cp!=step.Cp)
                    return Skip("Equipment or stats changed. No upgrade applied.");
                var proposed=Proposal(rec,inventory,live,step);
                if(proposed==null)return Skip("No verified Armoury upgrades for this level.");
                step.Expected=proposed;
                rec->EquipRecommendedGear();
                return Pending("Verifying upgraded equipment.");
            }
            if(!current.SequenceEqual(step.Expected) || skill<step.Skill || control<step.Control || cp<step.Cp ||
                skill==step.Skill && control==step.Control && cp==step.Cp)
                return Pending("Waiting for exact equipped items and improved crafting stats.");
            step.Saving=true;
            if(sets->UpdateGearset(slot)<0)return GearStop("Gearset update rejected. Check your equipment.");
            return Pending("Confirming the saved crafting set.");
        }
        catch {return GearStop("Gear verification interrupted. Check equipped items before continuing.");}
    }
}
