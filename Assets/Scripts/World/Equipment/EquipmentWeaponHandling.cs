using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Equipment
{
    internal sealed partial class EquipmentWardrobe
    {
        private readonly List<ItemInstanceView> weaponItems = new();
        private readonly List<string> weaponReplacements = new();
        private readonly List<EquipmentBinding> weaponBindings = new();
        private readonly List<EquipmentWorkOrder> invalidWeaponSwitches = new();

        private static WeaponSpec WeaponOf(EquipmentDefinition definition)
        {
            foreach(var feature in definition.Features)if(feature.Weapon != null)return feature.Weapon;
            return null;
        }
        private EquipmentLoadout.Worn WornItem(string actor,string instance)
        {
            if(loadouts.TryGetValue(actor,out var loadout))
                foreach(var worn in loadout.Items)if(worn.Instance==instance)return worn;
            return null;
        }
        private void CollectWeaponReplacements(string actor)
        {
            weaponReplacements.Clear();
            if(loadouts.TryGetValue(actor,out var loadout))
                foreach(var worn in loadout.Items)if(WeaponOf(worn.Definition)!=null)weaponReplacements.Add(worn.Instance);
        }
        private bool UsableCarriedWeapon(string actor,ItemInstanceView item,out EquipmentDefinition definition,out WeaponSpec spec)
        {
            definition=null;spec=null;
            if(item.Condition<=0 || !byItem.TryGetValue(item.Item,out definition) || (spec=WeaponOf(definition))==null)return false;
            var equipped=WornItem(actor,item.Id);
            if(equipped!=null)return Functional(actor,equipped.Bindings);
            if(item.Reserved)return orders.TryGetValue(actor,out var pending) && pending.CombatSwitch &&
                pending.Instance==item.Id && Functional(actor,pending.Bindings);
            return TryCollectBindings(actor,definition,weaponReplacements,weaponBindings);
        }
        private bool HasWeaponSupply(string actor,string instance,WeaponSpec spec)
        {
            int verb=Arsenal.SelectedVerb(instance);
            if(spec.Verbs[verb].Kind!=WeaponAttackKind.Projectile || Arsenal.LoadedRounds(instance)>0 || Arsenal.ReservedRounds(instance)>0)return true;
            string selected=Arsenal.SelectedAmmunition(instance);
            foreach(var ammunition in spec.Ammunition)
                if((selected==null || selected==ammunition.Item) && items.AvailableContents(bag(actor),ammunition.Item)>0)return true;
            return false;
        }
        private double RangeScore(string actor,WornWeapon weapon,double distance)
        {
            if(weapon.Spec==null || !HasWeaponSupply(actor,weapon.Instance,weapon.Spec) ||
                !weapon.Spec.TryReadRange(distance,out var range))return 0;
            return range.Accuracy*range.Damage;
        }
        private WeaponSpec EngagementWeapon(string actor,double distance) => SelectCombatWeapon(actor,distance,out _).Spec;
        private WornWeapon SelectCombatWeapon(string actor,double distance,out EquipmentDefinition bestDefinition)
        {
            bestDefinition=null;
            var current=FindWeapon(actor);
            if(actor==null)return current;
            orders.TryGetValue(actor,out var procedure);
            if(procedure!=null && !procedure.CombatSwitch || outfits?.TryRead(actor,out _)==true)return current;
            if(procedure!=null && procedure.CombatSwitch)
            {
                if(items.TryRead(procedure.Instance,out var target) && target.Condition>0 && Functional(actor,procedure.Bindings) &&
                    HasWeaponSupply(actor,target.Id,WeaponOf(procedure.Definition)))
                    return new WornWeapon(target.Id,WeaponOf(procedure.Definition),target.Condition);
                return current;
            }
            if(current.Spec!=null && HasWeaponSupply(actor,current.Instance,current.Spec) &&
                loadouts.TryGetValue(actor,out var held) && held.WeaponHoldRemaining>0)return current;
            string container=bag(actor);
            if(container==null || !items.HasContainer(container))return current;
            double currentScore=RangeScore(actor,current,distance),bestScore=currentScore;
            WornWeapon best=currentScore>0?current:default;
            WornWeapon longest=current.Spec!=null && HasWeaponSupply(actor,current.Instance,current.Spec)?current:default;
            EquipmentDefinition longestDefinition=null;
            CollectWeaponReplacements(actor);
            items.Collect(container,weaponItems);
            foreach(var item in weaponItems)
            {
                if(item.Id==current.Instance || !UsableCarriedWeapon(actor,item,out var definition,out var spec) || !HasWeaponSupply(actor,item.Id,spec))continue;
                var candidate=new WornWeapon(item.Id,spec,item.Condition);
                if(longest.Spec==null || spec.EffectiveRange>longest.Spec.EffectiveRange || spec.EffectiveRange==longest.Spec.EffectiveRange &&
                    longest.Instance!=current.Instance && string.CompareOrdinal(candidate.Instance,longest.Instance)<0)
                {longest=candidate;longestDefinition=definition;}
                double score=RangeScore(actor,candidate,distance);
                if(score<=0 || score<bestScore || score==bestScore &&
                    (best.Instance==current.Instance || string.CompareOrdinal(candidate.Instance,best.Instance)>=0))continue;
                best=candidate;bestScore=score;bestDefinition=definition;
            }
            if(best.Spec==null){bestDefinition=longestDefinition;return longest.Spec!=null?longest:current;}
            if(currentScore>0 && bestScore<=currentScore*(1+current.Spec.Handling.SwitchAdvantage))return current;
            return best;
        }
        private bool PrepareCombatWeapon(WeaponEngagement context,double seconds)
        {
            string actor=context.Attacker;
            if(orders.TryGetValue(actor,out var pending))
            {
                if(!pending.CombatSwitch)return true;
                if(!HasWeaponSupply(actor,pending.Instance,WeaponOf(pending.Definition)))
                {CancelOrder(pending);return true;}
                if(AdvanceWearCore(pending.Id,actor,seconds,out bool done,out _,true))return done;
                CancelOrder(pending);return false;
            }
            var current=FindWeapon(actor);
            var best=SelectCombatWeapon(actor,context.Distance,out var definition);
            if(best.Spec==null || best.Instance==current.Instance)return true;
            if(!BeginCombatSwitch(actor,best.Instance,definition))return true;
            Arsenal.SuspendWeapon(actor);
            var order=orders[actor];
            if(AdvanceWearCore(order.Id,actor,seconds,out bool completed,out _,true))return completed;
            CancelOrder(order);return false;
        }
        private bool BeginCombatSwitch(string actor,string instance,EquipmentDefinition definition)
        {
            if(outfits?.TryRead(actor,out _)==true)return false;
            var worn=WornItem(actor,instance);
            if(worn!=null)
            {
                orders.Add(actor,new EquipmentWorkOrder(++sequence,actor,instance,Array.Empty<string>(),
                    definition,worn.Bindings,worn.Claim){CombatSwitch=true,SelectionOnly=true});
                Revision++;return true;
            }
            return Request(actor,instance,null,false,out _,weaponReplacements.ToArray(),combatSwitch:true);
        }
        private void ActivateCombatWeapon(string actor,string instance)
        {
            var loadout=Loadout(actor);
            loadout.WeaponSelectionInitialized=true;
            loadout.ActiveWeapon=instance;
            loadout.WeaponHoldRemaining=FindWeaponSpec(instance).Handling.MinimumHoldSeconds;
        }
        private bool HoldsCombatSwitch(string actor) => actor!=null && orders.TryGetValue(actor,out var order) && order.CombatSwitch;
        internal bool TryReadResidentEquipmentTask(string actor,out EquipmentTask task)
        {
            task=default;
            return !HoldsCombatSwitch(actor) && TryReadTask(actor,out task);
        }
        private void CancelCombatSwitch(string actor)
        {
            if(actor!=null && orders.TryGetValue(actor,out var order) && order.CombatSwitch)CancelOrder(order);
        }
        private void AdvanceWeaponHandling(double seconds)
        {
            foreach(var loadout in loadouts.Values)loadout.WeaponHoldRemaining=Math.Max(0,loadout.WeaponHoldRemaining-seconds);
            invalidWeaponSwitches.Clear();
            foreach(var order in orders.Values)
                if(order.CombatSwitch && (!items.TryRead(order.Instance,out var item) || item.Condition<=0 ||
                    item.Container!=bag(order.Actor) || !Functional(order.Actor,order.Bindings) || !Arsenal.CanContinueWeapon(order.Actor)))
                    invalidWeaponSwitches.Add(order);
            foreach(var order in invalidWeaponSwitches)CancelOrder(order);
            invalidWeaponSwitches.Clear();
        }
    }
}
