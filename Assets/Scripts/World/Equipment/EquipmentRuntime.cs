using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Combat;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Equipment
{
    // Only composition retains the lifecycle handle. UI and AI receive the narrow player/work ports.
    public sealed partial class EquipmentRuntime
    {
        private readonly EquipmentWardrobe wardrobe;
        public IEquipmentCommands Commands { get; }
        public IEquipmentQuery Query { get; }
        public IEquipmentWork Work { get; }
        public IBodyProtection Protection { get; }
        public ICharacterArmament Armament { get; }
        public ICharacterWeaponUse WeaponUse { get; }
        // Composition invokes these in the resident decision phase, after UI validation.
        public bool TryBeginResidentWork(string actor,string instance,out string reason)=>wardrobe.RequestWork(actor,instance,out reason);
        public bool TryCancelResidentWork(string actor,out string reason)=>wardrobe.CancelWork(actor,out reason);
        public bool TryReadWeaponWearer(string instance, out string actor) => wardrobe.TryReadWeaponWearer(instance, out actor);
        public void BindWeapons(IWeaponWorld world) => wardrobe.Arsenal.Bind(world);
        public void AdvanceWeapons(double seconds) => wardrobe.Arsenal.AdvanceTime(seconds);
        public long ReadLoadedAmmunitionMassGrams(string actor,Func<string,int> itemMassGrams) => wardrobe.ReadLoadedAmmunitionMassGrams(actor,itemMassGrams);
        public bool TryDropWeapon(string actor, string instance, string site, int x, int y) => wardrobe.DropWeapon(actor, instance, site, x, y);
        public EquipmentRuntime(ItemInstances items, IBodyAttachments bodies, Func<string, string> bag,
            Func<bool> acceptsCommands, Action<string, string> record, Func<string, ItemInstanceView, bool> acceptsSource = null,
            Predicate<string> controlledActor = null, Func<string, double> carryingFactor = null)
        {
            wardrobe = new EquipmentWardrobe(items, bodies, bag, acceptsCommands, record, acceptsSource, controlledActor, carryingFactor);
            Commands = EquipmentPorts.Commands(wardrobe);
            Query = EquipmentPorts.Query(wardrobe);
            Work = EquipmentPorts.Work(wardrobe);
            Protection = EquipmentPorts.Protection(wardrobe);
            Armament = EquipmentPorts.Armament(wardrobe);
            WeaponUse = EquipmentPorts.WeaponUse(wardrobe.Arsenal);
        }
        public void Configure(EquipmentDefinition[] definitions) => wardrobe.Configure(definitions);
        public void ConfigurePolicies(EquipmentPolicyDefinition[] definitions) => wardrobe.OutfitConfigure(definitions);
        public void BindSupplyRoutes(IEquipmentSupplyRoutes routes) => wardrobe.BindSupplyRoutes(routes);
        public void BindMovementChanged(Action<string> changed) => wardrobe.BindMovementChanged(changed);
        public EquipmentCheckpoint Capture() => wardrobe.Capture();
        public void Restore(EquipmentCheckpoint checkpoint, bool legacyWeaponMounts = false) => wardrobe.Restore(checkpoint, legacyWeaponMounts);
        public bool TryWearInitial(string actor, string instance, out string reason) => wardrobe.TryWearInitial(actor, instance, out reason);
        public bool TryWearInitialSet(string actor, IReadOnlyList<string> instances, out string reason) => wardrobe.TryWearInitialSet(actor, instances, out reason);
        public bool TryGrantInitial(string actor, IReadOnlyList<string> definitions) => wardrobe.TryGrantInitial(actor, definitions);
        public bool CanEndActor(string actor) => wardrobe.CanEndActor(actor);
        public void EndActor(string actor) => wardrobe.EndActor(actor);
        public IReadOnlyList<string> ReadItemDefinitions(string actor) => wardrobe.ReadItemDefinitions(actor);
    }

    internal sealed partial class EquipmentWardrobe : IEquipmentCommands, IEquipmentQuery, IEquipmentWork, IBodyDamageProtection, ICharacterArmament
    {
        internal WeaponArsenal Arsenal { get; }
        private readonly ItemInstances items;
        private readonly IBodyAttachments bodies;
        private readonly Func<string, string> bag;
        private readonly Func<bool> acceptsCommands;
        private readonly Action<string, string> record;
        private readonly Func<string, ItemInstanceView, bool> acceptsSource;
        private readonly Predicate<string> controlledActor;
        private readonly Func<string, double> carryingFactor;
        private Action<string> movementChanged;
        internal void BindMovementChanged(Action<string> changed)
        {
            if (changed == null || movementChanged != null) throw new InvalidOperationException("Equipment movement invalidation must bind once.");
            movementChanged = changed;
            foreach (string actor in loadouts.Keys) movementChanged(actor);
        }
        private readonly Dictionary<string, EquipmentDefinition> byItem = new(StringComparer.Ordinal);
        private readonly Dictionary<string, EquipmentLoadout> loadouts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, EquipmentWorkOrder> orders = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> wornBy = new(StringComparer.Ordinal);
        private readonly List<BodyAttachmentPoint> points = new();
        private long sequence;
        private bool configured;
        public long Revision { get; private set; }
        public IReadOnlyList<EquipmentDefinition> Definitions { get; private set; } = Array.Empty<EquipmentDefinition>();
        internal EquipmentWardrobe(ItemInstances items, IBodyAttachments bodies, Func<string, string> bag,
            Func<bool> acceptsCommands, Action<string, string> record, Func<string, ItemInstanceView, bool> acceptsSource, Predicate<string> controlledActor, Func<string, double> carryingFactor)
        {
            this.items = items ?? throw new ArgumentNullException(nameof(items));
            this.bodies = bodies ?? throw new ArgumentNullException(nameof(bodies));
            this.bag = bag ?? throw new ArgumentNullException(nameof(bag));
            this.acceptsCommands = acceptsCommands ?? throw new ArgumentNullException(nameof(acceptsCommands));
            this.record = record;
            this.acceptsSource = acceptsSource;
            this.controlledActor = controlledActor;
            this.carryingFactor = carryingFactor ?? (_ => 1);
            Arsenal = new WeaponArsenal(items, FindWeapon, FindWeaponSpec, CanCommand,
                PrepareCombatWeapon, CancelCombatSwitch, AdvanceWeaponHandling,EngagementWeapon);
            items.Changed += InstanceChanged;
        }
        internal void Configure(EquipmentDefinition[] definitions)
        {
            if (definitions == null || configured || loadouts.Count != 0 || orders.Count != 0) throw new InvalidOperationException("Equipment is already configured.");
            var copy = (EquipmentDefinition[])definitions.Clone(); var ids = new HashSet<string>(StringComparer.Ordinal);
            var staged = new Dictionary<string, EquipmentDefinition>(StringComparer.Ordinal);
            var layers = new Dictionary<string, EquipmentLayer>(StringComparer.Ordinal);
            foreach (var definition in copy)
            {
                if (definition == null || !ids.Add(definition.Id) || !staged.TryAdd(definition.Item, definition)) throw new ArgumentException("Duplicate equipment item or definition.");
                if (layers.TryGetValue(definition.Layer.Id, out var existing) &&
                    (existing.Order != definition.Layer.Order || existing.Capacity != definition.Layer.Capacity))
                    throw new ArgumentException("Conflicting equipment wear-layer definition: " + definition.Layer.Id);
                layers[definition.Layer.Id] = definition.Layer;
            }
            foreach (var pair in staged) byItem.Add(pair.Key, pair.Value);
            configured = true;
            Definitions = Array.AsReadOnly(copy);
        }
        internal long ReadLoadedAmmunitionMassGrams(string actor,Func<string,int> itemMassGrams) => Arsenal.ReadLoadedAmmunitionMassGrams(bag(actor),itemMassGrams);
        private EquipmentLoadout Loadout(string actor)
        {
            if (!loadouts.TryGetValue(actor, out var loadout)) loadouts.Add(actor, loadout = new EquipmentLoadout());
            return loadout;
        }
        private void InstanceChanged(string instance)
        {
            if (wornBy.TryGetValue(instance, out var actor)) { loadouts[actor].Dirty = true; Revision++; movementChanged?.Invoke(actor); }
        }
        private bool Functional(string actor, IReadOnlyList<EquipmentBinding> bindings)
        {
            for (int i = 0; i < bindings.Count; i++)
                if (!bodies.HasAttachment(actor, bindings[i].Slot, bindings[i].Kind) ||
                    !bodies.CanUseAttachment(actor, bindings[i].Slot, bindings[i].MinimumFunction)) return false;
            return true;
        }
        public IReadOnlyList<EquippedItemView> ReadLoadout(string actor)
        {
            if (actor == null || !loadouts.TryGetValue(actor, out var loadout)) return Array.Empty<EquippedItemView>();
            long bodyRevision = bodies.AttachmentRevision(actor);
            if (!loadout.Dirty && loadout.BodyRevision == bodyRevision) return loadout.Snapshot;
            var rows = new EquippedItemView[loadout.Items.Count];
            for (int i = 0; i < rows.Length; i++)
            {
                var worn = loadout.Items[i];
                if (!items.TryRead(worn.Instance, out var item)) throw new InvalidOperationException("The equipped item lost its physical identity.");
                rows[i] = new EquippedItemView(worn.Instance, worn.Definition, worn.Bindings, item.Condition,
                    item.Condition > 0 && Functional(actor, worn.Bindings));
            }
            loadout.Snapshot = Array.AsReadOnly(rows); loadout.BodyRevision = bodyRevision; loadout.Dirty = false; return loadout.Snapshot;
        }
        public EquipDecision EvaluateEquip(string actor, string instance, string replacing = null)
            => CanControl(actor) ? EvaluateFit(actor, instance, replacing) : new EquipDecision("직접 지휘할 수 있는 주민에게만 착용을 지시할 수 있습니다.");
        private bool CanControl(string actor) => actor != null && controlledActor?.Invoke(actor) != false;
        private bool CanCommand(string actor) => acceptsCommands() && CanControl(actor);
        private EquipDecision EvaluateFit(string actor, string instance, string replacing) => EvaluateFitMany(actor,instance,replacing==null?Array.Empty<string>():new[]{replacing});
        private EquipDecision EvaluateFitMany(string actor, string instance, IReadOnlyList<string> replacing)
        {
            if (actor == null || bag(actor) is not { } destination || !items.HasContainer(destination) ||
                !items.TryRead(instance, out var item) || item.Reserved || !byItem.TryGetValue(item.Item, out var definition)) return new EquipDecision("이 장비를 확보하거나 착용할 수 없습니다.");
            if (acceptsSource != null && !acceptsSource(actor, item)) return new EquipDecision("자기 소지품이나 공유 창고의 장비만 가져올 수 있습니다.");
            if (item.Condition <= 0) return new EquipDecision("파손된 장비를 착용할 수 없습니다.");
            if (item.Container != destination && !items.CanReceive(destination, item.Item, carryingFactor(actor)))
                return new EquipDecision("현재 신체의 운반 한도나 소지 공간이 부족합니다.");
            if (orders.ContainsKey(actor) || outfits?.TryRead(actor,out _)==true) return new EquipDecision("먼저 진행 중인 착용 지시를 마치거나 취소하세요.");
            foreach(var old in replacing) if (!wornBy.TryGetValue(old, out var wearer) || wearer != actor) return new EquipDecision("교체할 기존 장비가 이 인물의 장비가 아닙니다.");
            var chosen = new List<EquipmentBinding>();
            return TryCollectBindings(actor, definition, replacing, chosen)
                ? new EquipDecision(null, chosen.ToArray()) : new EquipDecision("사용 가능한 신체 부위나 착용 공간이 부족합니다.");
        }
        private bool TryCollectBindings(string actor, EquipmentDefinition definition, IReadOnlyList<string> replacing, List<EquipmentBinding> chosen)
        {
            chosen.Clear();
            foreach (var requirement in definition.Mounts)
            {
                bodies.CollectCompatibleAttachments(actor, requirement.Kind, requirement.MinimumFunction, points);
                int count = 0;
                foreach (var point in points)
                {
                    bool blocked = false;
                    foreach (var binding in chosen) if (binding.Slot == point.Slot) blocked = true;
                    loadouts.TryGetValue(actor, out var loadout);
                    if (blocked || !HasMountSpace(loadout, definition, point.Slot, replacing)) continue;
                    chosen.Add(new EquipmentBinding(point.Slot, requirement.Kind, requirement.MinimumFunction));
                    if (++count == requirement.Count) break;
                }
                if (count < requirement.Count) return false;
            }
            return true;
        }
        private static string ClaimOwner(string actor, string instance) => "equipment:" + actor + ":" + instance;
        internal bool CanEndActor(string actor)
        {
            if (actor == null) return false;
            if(outfits?.TryRead(actor,out _)==true)return false;
            return items.CanRetireContainer(bag(actor), id =>
                wornBy.TryGetValue(id, out var wearer) && wearer == actor ||
                orders.TryGetValue(actor, out var order) && order.Instance == id);
        }
        internal void EndActor(string actor)
        {
            if (!CanEndActor(actor)) throw new InvalidOperationException("Personal possessions are still reserved by another activity: " + actor);
            outfits?.EndActor(actor);
            Arsenal.ForgetActor(actor, bag(actor));
            if (orders.TryGetValue(actor, out var order)) CancelOrder(order);
            if (loadouts.TryGetValue(actor, out var loadout))
                while (loadout.Items.Count > 0)
                    if (!RemoveWorn(actor, loadout.Items[loadout.Items.Count - 1].Instance)) throw new InvalidOperationException("Cannot release departing outfit.");
            if (!items.TryRetireContainer(bag(actor))) throw new InvalidOperationException("Cannot retire departing possessions: " + actor);
            loadouts.Remove(actor);guardFacing.Remove(actor); Revision++;
        }
        public bool TryRequestEquip(string actor, string instance, out string reason, string replacing = null)
            => Request(actor, instance, replacing, true, out reason);
        internal bool RequestWork(string actor,string instance,out string reason)
        {
            if(!CanControl(actor))return Reject("지휘 가능한 주민의 착용 작업만 시작할 수 있습니다.",out reason);
            return Request(actor,instance,null,false,out reason);
        }
        internal bool CancelWork(string actor,out string reason)
        {
            if(CanControl(actor) && outfits?.CancelReturn(actor)==true){reason=null;return true;}
            if(!CanControl(actor) || !orders.TryGetValue(actor,out var order))return Reject("취소할 착용 작업이 없습니다.",out reason);
            CancelOrder(order);reason=null;return true;
        }
        private bool Request(string actor, string instance, string replacing, bool playerCommand, out string reason, string[] replacements=null, bool automatic=false, bool combatSwitch=false)
        {
            reason = null;
            if (playerCommand && !acceptsCommands()) return Reject("현재 착용 지시를 변경할 수 없습니다.", out reason);
            if (playerCommand && !CanControl(actor)) return Reject("직접 지휘할 수 있는 주민에게만 착용을 지시할 수 있습니다.", out reason);
            replacements ??= replacing==null?Array.Empty<string>():new[]{replacing};
            var decision = EvaluateFitMany(actor, instance, replacements);
            if (!decision.Allowed) return Reject(decision.Reason, out reason);
            items.TryRead(instance, out var item); string destination = bag(actor);
            if (!items.TryReserve(instance, ClaimOwner(actor, instance), item.Container == destination ? null : destination, out var claim, carryingFactor(actor)))
                return Reject("장비나 소지 공간을 예약할 수 없습니다. 현재 상태를 확인하세요.", out reason);
            orders.Add(actor, new EquipmentWorkOrder(++sequence, actor, instance, replacements, byItem[item.Item], decision.Bindings, claim){Automatic=automatic,CombatSwitch=combatSwitch});
            outfits?.SelectedForWear(actor,instance);
            if(!automatic && !combatSwitch)outfits?.Suspend(actor);
            Revision++; return true;
        }
        public bool TryCancelEquipOrder(string actor, out string reason)
        {
            if(CanCommand(actor) && outfits?.CancelReturn(actor,true)==true){outfits.Suspend(actor);reason=null;return true;}
            if (!CanCommand(actor) || !orders.TryGetValue(actor, out var order)) return Reject("지휘 가능한 주민의 착용 지시만 취소할 수 있습니다.", out reason);
            outfits?.Suspend(actor);
            CancelOrder(order); reason = null; return true;
        }
        private void CancelOrder(EquipmentWorkOrder order)
        {
            if (!order.SelectionOnly && !order.Claim.Release()) throw new InvalidOperationException("Lost equipment order reservation during cancellation.");
            orders.Remove(order.Actor); Revision++;
        }
        public bool TryReadTask(string actor, out EquipmentTask task)
        {
            task = default;
            if(outfits?.TryRead(actor,out task)==true)return true;
            if (actor == null || !orders.TryGetValue(actor, out var order) || !items.TryRead(order.Instance, out var item)) return false;
            task = new EquipmentTask(order.Id, actor, order.Instance, item.Container, bag(actor),
                order.Definition.WearSeconds == 0 ? 1 : Math.Min(1, order.Elapsed / order.Definition.WearSeconds),
                order.CombatSwitch ? EquipmentTaskKind.WeaponSwitch : EquipmentTaskKind.Equip); return true;
        }
        public bool Collect(long task, string actor, double capacityFactor, out string reason)
        {
            if(outfits?.TryRead(actor,out var returning)==true && returning.Id==task){reason=null;return true;}
            if (!FindTask(task, actor, out var order)) return Reject("착용 작업이 만료됐습니다.", out reason);
            if(order.CombatSwitch)return Reject("무기 교체는 전투 실행기가 진행합니다.",out reason);
            if (!Functional(actor, order.Bindings)) return Reject("착용에 필요한 부위를 사용할 수 없습니다.", out reason);
            if (!items.TryRead(order.Instance, out var item)) throw new InvalidOperationException("Lost equipment cargo.");
            if (item.Container != bag(actor))
            {
                order.Delivery ??= new DungeonStory.World.Hauling.ReservedIndividualDelivery(actor, item.Item, order.Claim);
                if (!order.Delivery.TryCollect(actor, bag(actor), capacityFactor)) return Reject("장비를 가방에 넣을 수 없습니다.", out reason);
            }
            reason = null; return true;
        }
        public bool AdvanceWear(long task, string actor, double seconds, out bool completed, out string reason)
            => AdvanceWearCore(task,actor,seconds,out completed,out reason,false);
        private bool AdvanceWearCore(long task, string actor, double seconds, out bool completed, out string reason,bool combatSwitch)
        {
            completed = false;
            if(!double.IsFinite(seconds) || seconds<0)return Reject("착용 경과 시간이 유효하지 않습니다.",out reason);
            if(outfits?.TryRead(actor,out var returning)==true && returning.Id==task){completed=outfits.FinishReturn(task,actor,out reason);return completed;}
            if (!double.IsFinite(seconds) || seconds < 0 || !FindTask(task, actor, out var order) ||
                !items.TryRead(order.Instance, out var item) || item.Container != bag(actor)) return Reject("실제 장비를 소지한 뒤 착용할 수 있습니다.", out reason);
            if(order.CombatSwitch!=combatSwitch)return Reject("이 실행기가 진행할 착용 작업이 아닙니다.",out reason);
            if (item.Condition <= 0) return Reject("파손된 장비를 착용할 수 없습니다.", out reason);
            if (!Functional(actor, order.Bindings)) return Reject("착용에 필요한 부위를 사용할 수 없습니다.", out reason);
            order.Elapsed = Math.Min(order.Definition.WearSeconds, order.Elapsed + seconds);
            if (order.Elapsed >= order.Definition.WearSeconds)
            {
                if(order.CombatSwitch)orders.Remove(actor);
                if(order.SelectionOnly)
                {
                    ActivateCombatWeapon(actor,order.Instance);
                    Revision++; completed=true;
                    record?.Invoke(actor,"무기 교체 · "+order.Definition.Label);
                    reason=null;return true;
                }
                foreach(var old in order.Replacements)
                {
                    if(!RemoveWorn(actor,old))throw new InvalidOperationException("Lost equipment being replaced.");
                    if(!order.CombatSwitch)outfits?.EnqueueReturn(actor,old);
                }
                var loadout = Loadout(actor);
                loadout.Items.Add(new EquipmentLoadout.Worn(order.Instance, order.Definition, order.Bindings, order.Claim));
                SortLayers(loadout);
                loadout.Dirty = true; wornBy.Add(order.Instance, actor); orders.Remove(actor); Revision++; completed = true;
                movementChanged?.Invoke(actor);
                if(WeaponOf(order.Definition)!=null)ActivateCombatWeapon(actor,order.Instance);
                record?.Invoke(actor, (order.CombatSwitch ? "무기 교체 · " : "착용 완료 · ") + order.Definition.Label);
            }
            reason = null; return true;
        }
        private bool FindTask(long id, string actor, out EquipmentWorkOrder order)
        { order = null; return actor != null && orders.TryGetValue(actor, out order) && order.Id == id; }
        private bool RemoveWorn(string actor, string instance)
        {
            if (!loadouts.TryGetValue(actor, out var loadout)) return false;
            int index = loadout.Items.FindIndex(worn => worn.Instance == instance);
            if (index < 0) return false;
            Arsenal.InterruptWeapon(actor);
            if (!loadout.Items[index].Claim.Release()) throw new InvalidOperationException("Lost equipped-item claim.");
            if(loadout.ActiveWeapon==instance){loadout.ActiveWeapon=null;loadout.WeaponHoldRemaining=0;}
            loadout.Items.RemoveAt(index); wornBy.Remove(instance); loadout.Dirty = true; Revision++; movementChanged?.Invoke(actor); return true;
        }
        public bool TryUnequip(string actor, string instance, out string reason)
        {
            if (!CanCommand(actor) || orders.ContainsKey(actor) || outfits?.TryRead(actor,out _)==true || !RemoveWorn(actor, instance)) return Reject("지금 이 장비를 벗을 수 없습니다.", out reason);
            outfits?.Suspend(actor);outfits?.EnqueueReturn(actor,instance);
            record?.Invoke(actor, "장비를 벗어 소지품에 넣었다."); reason = null; return true;
        }
        internal bool TryWearInitialSet(string actor, IReadOnlyList<string> instances, out string reason)
        {
            reason = "Initial equipment requires an empty loadout and actual instances.";
            if (instances == null || ReadLoadout(actor).Count != 0) return false;
            var worn = new List<string>();
            foreach (var instance in instances)
            {
                if (TryWearInitial(actor, instance, out reason)) { worn.Add(instance); continue; }
                for (int i=worn.Count-1;i>=0;i--)
                    if (!RemoveWorn(actor,worn[i])) throw new InvalidOperationException("Cannot release refused initial equipment.");
                return false;
            }
            reason = null; return true;
        }
        internal bool TryWearInitial(string actor, string instance, out string reason)
        {
            if (!items.TryRead(instance, out var initial) || initial.Container != bag(actor)) return Reject("초기 장비는 같은 인물의 실물이어야 합니다.", out reason);
            if (!Request(actor, instance, null, false, out reason) || !TryReadTask(actor, out var task)) return false;
            bool worn = Collect(task.Id, actor, 1, out reason) && AdvanceWear(task.Id, actor, byItem[ReadItem(instance)].WearSeconds, out _, out reason);
            if (!worn && orders.TryGetValue(actor, out var pending)) CancelOrder(pending);
            return worn;
        }
        internal bool TryGrantInitial(string actor, IReadOnlyList<string> definitions)
        {
            var container = bag(actor);
            if (container == null || definitions == null || items.HasItems(container)) return false;
            for (int i = 0; i < definitions.Count; i++) if (definitions[i] == null || !byItem.ContainsKey(definitions[i])) return false;
            if (!items.TryCreateBatch(container, definitions, out var instances, carryingFactor(actor))) return false;
            for (int i = 0; i < instances.Count; i++)
                if (!TryWearInitial(actor, instances[i], out var reason)) record?.Invoke(actor, "소지품으로 보관 · " + reason);
            return true;
        }
        private static void SortLayers(EquipmentLoadout loadout) => loadout.Items.Sort((a, b) =>
        {
            int order = a.Definition.Layer.Order.CompareTo(b.Definition.Layer.Order);
            return order != 0 ? order : string.CompareOrdinal(a.Definition.Id, b.Definition.Id);
        });
        private string ReadItem(string instance) => items.TryRead(instance, out var item) ? item.Item : null;
        internal IReadOnlyList<string> ReadItemDefinitions(string actor)
        {
            var worn = ReadLoadout(actor); var result = new string[worn.Count];
            for (int i = 0; i < result.Length; i++) result[i] = worn[i].Definition.Item;
            return Array.AsReadOnly(result);
        }
        public bool TryReadAttack(string actor, out CharacterAttack attack)
        {
            var active=FindWeapon(actor);
            if(active.Spec!=null)
            {
                var verb=active.Spec.Verbs[Arsenal.SelectedVerb(active.Instance)];
                attack=new CharacterAttack(Math.Min(1,verb.Damage/100),verb.Seconds,active.Spec.EffectiveRange);return true;
            }
            var loadout = ReadLoadout(actor);
            for (int i = 0; i < loadout.Count; i++)
            {
                var worn = loadout[i]; if (!worn.Usable) continue;
                for (int f = 0; f < worn.Definition.Features.Count; f++)
                    if (worn.Definition.Features[f].Weapon==null && worn.Definition.Features[f].Attack(worn.Condition) is { } selected) { attack = selected; return true; }
            }
            attack = default; return false;
        }
        public double ReadWarmth(string actor)
        {
            double value = 0;
            var loadout = ReadLoadout(actor);
            for (int i = 0; i < loadout.Count; i++)
                if (loadout[i].Usable) for (int f = 0; f < loadout[i].Definition.Features.Count; f++) value += loadout[i].Definition.Features[f].Warmth(loadout[i].Condition);
            return value;
        }
        public double ResolveInjury(string actor, string slot, double incomingFraction)
        {
            var worn = ReadLoadout(actor); double remaining = incomingFraction;
            // Actual outer-to-inner order follows authored wear layers, independently of drawing bands.
            for (int layer = worn.Count - 1; layer >= 0; layer--)
            {
                var item = worn[layer]; if (!item.Usable || !Covers(actor, item, slot)) continue;
                if (remaining <= 0) break;
                double wear = 0, layerIncoming = remaining;
                for (int f = 0; f < item.Definition.Features.Count; f++)
                { var feature = item.Definition.Features[f]; remaining = feature.Protect(remaining, item.Condition); wear += feature.ImpactWear(layerIncoming); }
                if (wear > 0 && !items.TryWear(item.Instance, wear)) throw new InvalidOperationException("Lost struck armor instance.");
            }
            return remaining;
        }
        internal double ResolveBurn(string actor, string slot, double incomingDamage)
        {
            if (!double.IsFinite(incomingDamage) || incomingDamage < 0)
                throw new ArgumentOutOfRangeException(nameof(incomingDamage), "Burn damage must be finite and nonnegative.");
            var worn = ReadLoadout(actor);
            double remaining = incomingDamage;
            for (int layer = worn.Count - 1; layer >= 0 && remaining > 0; layer--)
            {
                var item = worn[layer];
                if (!item.Usable || !Covers(actor, item, slot)) continue;
                for (int f = 0; f < item.Definition.Features.Count; f++)
                {
                    double resistance = item.Definition.Features[f].FireResistance(item.Condition);
                    if (!double.IsFinite(resistance) || resistance < 0 || resistance > 1)
                        throw new InvalidOperationException("Invalid effective equipment fire resistance: " + item.Definition.Id);
                    remaining *= 1 - resistance;
                }
            }
            return remaining;
        }
        private WornWeapon FindWeapon(string actor)
        {
            if(actor==null)return default;
            var rows = ReadLoadout(actor);
            if(loadouts.TryGetValue(actor,out var loadout) && loadout.WeaponSelectionInitialized)
            {
                foreach(var item in rows)
                    if(item.Instance==loadout.ActiveWeapon && item.Usable && WeaponOf(item.Definition) is {} weapon)
                        return new WornWeapon(item.Instance,weapon,item.Condition);
                return default;
            }
            for (int i = 0; i < rows.Count; i++) { var item = rows[i]; if (!item.Usable) continue;
                for (int f = 0; f < item.Definition.Features.Count; f++) if (item.Definition.Features[f].Weapon != null) return new WornWeapon(item.Instance, item.Definition.Features[f].Weapon, item.Condition);
            }
            return default;
        }
        internal bool TryReadWeaponWearer(string instance, out string actor)
        {
            actor = null;
            return instance != null && wornBy.TryGetValue(instance, out actor) && FindWeaponSpec(instance) != null;
        }
        private WeaponSpec FindWeaponSpec(string instance)
        {
            if (items.TryRead(instance, out var item) && byItem.TryGetValue(item.Item, out var def))
                for (int i = 0; i < def.Features.Count; i++)
                    if (def.Features[i].Weapon != null) return def.Features[i].Weapon;
            return null;
        }
        internal bool DropWeapon(string actor, string instance, string site, int x, int y)
        {
            if (!loadouts.TryGetValue(actor, out var loadout)) return false;
            var item = loadout.Items.Find(w => w.Instance == instance);
            if (item == null || !item.Claim.DropAt(site, x, y)) return false;
            return RemoveWorn(actor, instance);
        }
        public bool TryReadWeapon(string actor, out WeaponUseView view) => Arsenal.TryReadWeapon(actor, out view);
        public void CollectWeaponOutcomes(long after, List<WeaponOutcome> output) => Arsenal.CollectOutcomes(after, output);
        public bool TrySelectWeaponMode(string actor, WeaponFireMode mode, int verb, out string reason) => Arsenal.TrySelectWeaponMode(actor, mode, verb, out reason);
        public bool TrySelectAmmunition(string actor, string item, out string reason) => Arsenal.TrySelectAmmunition(actor, item, out reason);
        public bool TryReloadWeapon(string actor, out string reason) => Arsenal.TryReloadWeapon(actor, out reason);
        public bool TryCancelWeaponReload(string actor, out string reason) => Arsenal.TryCancelWeaponReload(actor, out reason);
        public bool TryUnloadWeapon(string actor, out string reason) => Arsenal.TryUnloadWeapon(actor, out reason);
        public double ResolveDamage(string actor, string slot, BodyDamage damage, double tissueMaximum)
        {
            double remaining = damage.Amount, penetration = damage.Penetration;
            var worn = ReadLoadout(actor);
            for (int i = worn.Count - 1; i >= 0 && remaining > 0; i--) {
                var item = worn[i]; if (!item.Usable || !Covers(actor, item, slot)) continue;
                double wear = 0;
                foreach (var f in item.Definition.Features) {
                    double incoming = remaining, defense = f.Defense(damage.Kind) * item.Condition * damage.ProtectionScale;
                    if (defense > 0) {
                        remaining = WeaponRules.PenetratedDamage((WeaponDamageKind)damage.Kind, remaining, ref penetration, defense);
                        wear += Math.Max(.15, incoming * (.035 + .05 * item.Condition)) * damage.ArmorWear / f.MaximumDurability;
                    }
                    remaining = f.Protect(remaining, item.Condition);
                    wear += f.ImpactWear(incoming / tissueMaximum) * damage.ArmorWear;
                }
                if (wear > 0 && !items.TryWear(item.Instance, wear)) throw new InvalidOperationException("Lost armor during weapon strike.");
            }
            return damage.Amount == 0 ? 0 : Math.Max(.5, remaining);
        }
        private bool Covers(string actor, EquippedItemView item, string slot)
        {
            var definition = item.Definition;
            if (definition.ProtectBoundSlotsOnly)
            {
                bool attached = false;
                for (int i = 0; i < item.Bindings.Count; i++)
                    if (item.Bindings[i].Slot == slot) { attached = true; break; }
                if (!attached) return false;
            }
            for (int k = 0; k < definition.ProtectionKinds.Count; k++)
            {
                bodies.CollectCompatibleAttachments(actor, definition.ProtectionKinds[k], 0, points);
                foreach (var point in points) if (point.Slot == slot) return true;
            }
            return false;
        }
        private static bool Reject(string message, out string reason) { reason = message; return false; }

        internal EquipmentCheckpoint Capture()
        {
            var equipped = new List<SavedEquippedItem>(); var work = new List<SavedEquipmentWork>();
            var selections = new List<SavedWeaponSelection>();
            foreach (var pair in loadouts) foreach (var item in pair.Value.Items)
                equipped.Add(new SavedEquippedItem { actor = pair.Key, instance = item.Instance, bindings = SaveBindings(item.Bindings) });
            foreach (var order in orders.Values) work.Add(new SavedEquipmentWork { id = order.Id, actor = order.Actor, instance = order.Instance,
                replacements = (string[])order.Replacements.Clone(), automatic=order.Automatic, combatSwitch=order.CombatSwitch, selectionOnly=order.SelectionOnly,
                elapsed = order.Elapsed, bindings = SaveBindings(order.Bindings) });
            foreach(var pair in loadouts)if(pair.Value.WeaponSelectionInitialized)
                selections.Add(new SavedWeaponSelection{actor=pair.Key,instance=pair.Value.ActiveWeapon,holdRemaining=pair.Value.WeaponHoldRemaining});
            var data = new EquipmentCheckpoint { weapons = Arsenal.Capture(), weaponSequence = Arsenal.Sequence, sequence = sequence,
                equipped = equipped.ToArray(), work = work.ToArray(),weaponSelections=selections.ToArray(),guardFacing=CaptureGuardFacing() };
            outfits?.Capture(data);return data;
        }
        private static SavedEquipmentBinding[] SaveBindings(IReadOnlyList<EquipmentBinding> bindings)
        {
            var rows = new SavedEquipmentBinding[bindings.Count];
            for (int i = 0; i < rows.Length; i++) rows[i] = new SavedEquipmentBinding { slot = bindings[i].Slot, kind = bindings[i].Kind, minimumFunction = bindings[i].MinimumFunction };
            return rows;
        }
        private IReadOnlyList<EquipmentBinding> ReadBindings(string actor, EquipmentDefinition definition, SavedEquipmentBinding[] rows, bool legacyWeaponMounts)
        {
            if (rows == null) throw new ArgumentException("Missing equipment body bindings.");
            var result = new List<EquipmentBinding>(); var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var requirement in definition.Mounts)
            {
                int count = 0;
                foreach (var row in rows)
                {
                    if (row == null) throw new ArgumentException("Missing equipment body binding.");
                    if (row.kind != requirement.Kind) continue;
                    bool exists = bodies.HasAttachment(actor, row.slot, requirement.Kind);
                    // Valid transient loss after injury may be unusable; saved keys still must belong to this anatomy.
                    if (!exists || row.minimumFunction != requirement.MinimumFunction || !keys.Add(row.slot)) throw new ArgumentException("Invalid equipment body binding.");
                    count++;
                    if (count <= requirement.Count) result.Add(new EquipmentBinding(row.slot, row.kind, row.minimumFunction));
                }
                if (count != requirement.Count && !(legacyWeaponMounts && count > requirement.Count && HasWeapon(definition))) throw new ArgumentException("Wrong number of equipment mounts.");
            }
            if (result.Count != rows.Length && !(legacyWeaponMounts && HasWeapon(definition))) throw new ArgumentException("Unexpected equipment body binding.");
            return result.AsReadOnly();
        }
        private static bool HasWeapon(EquipmentDefinition definition) { foreach (var f in definition.Features) if (f.Weapon != null) return true; return false; }
        internal void Restore(EquipmentCheckpoint saved, bool legacyWeaponMounts)
        {
            if (saved == null || saved.equipped == null || saved.work == null || saved.sequence < 0 || loadouts.Count != 0 || orders.Count != 0) throw new ArgumentException("Invalid equipment checkpoint.");
            var restoredFacing=ValidateGuardFacing(saved.guardFacing);
            var restoredLoadouts = new Dictionary<string, EquipmentLoadout>(StringComparer.Ordinal);
            var restoredWearers = new Dictionary<string, string>(StringComparer.Ordinal);
            var restoredOrders = new Dictionary<string, EquipmentWorkOrder>(StringComparer.Ordinal);
            foreach (var row in saved.equipped)
            {
                if (row == null || row.actor == null || !items.TryRead(row.instance, out var item) || item.Container != bag(row.actor) ||
                    !byItem.TryGetValue(item.Item, out var definition) || restoredWearers.ContainsKey(row.instance) ||
                    !items.TryResumeReservation(row.instance, ClaimOwner(row.actor, row.instance), out var claim)) throw new ArgumentException("Invalid equipped physical item.");
                var bindings = ReadBindings(row.actor, definition, row.bindings, legacyWeaponMounts);
                if (!restoredLoadouts.TryGetValue(row.actor, out var loadout)) restoredLoadouts.Add(row.actor, loadout = new EquipmentLoadout());
                RequireFreeBindings(loadout, definition, bindings, null);
                loadout.Items.Add(new EquipmentLoadout.Worn(row.instance, definition, bindings, claim));
                SortLayers(loadout);
                restoredWearers.Add(row.instance, row.actor);
            }
            var ids = new HashSet<long>();
            foreach (var row in saved.work)
            {
                string[] replacing = row?.replacements ?? (string.IsNullOrEmpty(row?.replacing)?Array.Empty<string>():new[]{row.replacing});
                var uniqueReplacing=new HashSet<string>(StringComparer.Ordinal);
                foreach(var old in replacing) if(old==null || !uniqueReplacing.Add(old) || !restoredWearers.TryGetValue(old,out var wearer) || wearer!=row.actor)throw new ArgumentException("Invalid replacement equipment.");
                if (row == null || row.id <= 0 || row.id > saved.sequence || !ids.Add(row.id) || row.actor == null || restoredOrders.ContainsKey(row.actor) ||
                    !items.TryRead(row.instance, out var item) || !byItem.TryGetValue(item.Item, out var definition) || restoredWearers.ContainsKey(row.instance) && !row.selectionOnly ||
                    acceptsSource != null && !acceptsSource(row.actor, item) ||
                    row.elapsed > 0 && item.Container != bag(row.actor) ||
                    !double.IsFinite(row.elapsed) || row.elapsed < 0 || row.elapsed > definition.WearSeconds ||
                    !items.TryResumeReservation(row.instance, ClaimOwner(row.actor, row.instance), out var claim) ) throw new ArgumentException("Invalid equipment work order.");
                var bindings = ReadBindings(row.actor, definition, row.bindings, legacyWeaponMounts);
                if(row.selectionOnly && (!row.combatSwitch || replacing.Length!=0 ||
                    !restoredWearers.TryGetValue(row.instance,out var selectedWearer) || selectedWearer!=row.actor))
                    throw new ArgumentException("Invalid equipped weapon switch.");
                if(row.combatSwitch && (row.automatic || item.Container!=bag(row.actor) || WeaponOf(definition)==null))
                    throw new ArgumentException("Invalid combat weapon switch.");
                if(row.combatSwitch)
                    foreach(var replaced in replacing)
                    {
                        bool weapon=false;
                        foreach(var worn in restoredLoadouts[row.actor].Items)
                            if(worn.Instance==replaced && WeaponOf(worn.Definition)!=null){weapon=true;break;}
                        if(!weapon)throw new ArgumentException("Combat weapon switching cannot remove other equipment.");
                    }
                if (restoredLoadouts.TryGetValue(row.actor, out var loadout))
                {
                    RequireFreeBindings(loadout, definition, bindings, row.selectionOnly?new[]{row.instance}:replacing);
                    if(row.selectionOnly)
                    {
                        EquipmentLoadout.Worn existing=null;
                        foreach(var worn in loadout.Items)if(worn.Instance==row.instance){existing=worn;break;}
                        if(existing==null || existing.Bindings.Count!=bindings.Count)throw new ArgumentException("Weapon switch bindings do not match its equipped item.");
                        foreach(var binding in bindings)
                        {
                            bool match=false;
                            foreach(var old in existing.Bindings)if(old.Slot==binding.Slot && old.Kind==binding.Kind && old.MinimumFunction==binding.MinimumFunction){match=true;break;}
                            if(!match)throw new ArgumentException("Weapon switch changed its equipped bindings.");
                        }
                    }
                }
                restoredOrders.Add(row.actor, new EquipmentWorkOrder(row.id, row.actor, row.instance, replacing, definition, bindings, claim)
                    { Elapsed = row.elapsed, Automatic=row.automatic,CombatSwitch=row.combatSwitch,SelectionOnly=row.selectionOnly });
            }
            var selectionActors=new HashSet<string>(StringComparer.Ordinal);
            foreach(var row in saved.weaponSelections ?? throw new ArgumentException("Missing weapon selections."))
            {
                string selected=string.IsNullOrEmpty(row?.instance)?null:row.instance;
                if(row==null || string.IsNullOrWhiteSpace(row.actor) || !selectionActors.Add(row.actor) || !items.HasContainer(bag(row.actor)) ||
                    !double.IsFinite(row.holdRemaining) || row.holdRemaining<0 || selected==null && row.holdRemaining!=0)
                    throw new ArgumentException("Invalid saved weapon selection.");
                if(!restoredLoadouts.TryGetValue(row.actor,out var loadout))restoredLoadouts.Add(row.actor,loadout=new EquipmentLoadout());
                if(selected!=null)
                {
                    bool found=false;
                    foreach(var worn in loadout.Items)if(worn.Instance==selected && WeaponOf(worn.Definition)!=null){found=true;break;}
                    if(!found)throw new ArgumentException("Selected weapon is not equipped by its actor.");
                }
                loadout.WeaponSelectionInitialized=true;loadout.ActiveWeapon=selected;loadout.WeaponHoldRemaining=row.holdRemaining;
            }
            foreach (var state in saved.weapons ?? Array.Empty<SavedWeaponUse>())
                if (state != null && state.reserved > 0 && (!restoredWearers.TryGetValue(state.instance ?? "", out var wearer) || wearer != state.actor)) throw new ArgumentException("Reload reservation does not belong to its wearer.");
            var restoredOutfits = new Outfitter(this) { Routes = outfits?.Routes };
            var policyDefinitions = new EquipmentPolicyDefinition[Policies.Count];
            for(int i=0;i<policyDefinitions.Length;i++)policyDefinitions[i]=Policies[i];
            restoredOutfits.Configure(policyDefinitions);
            restoredOutfits.Restore(saved, restoredWearers, restoredOrders);
            foreach(var pair in restoredFacing)
            {
                bool shield=false;
                if(restoredLoadouts.TryGetValue(pair.Key,out var equipped))foreach(var worn in equipped.Items)foreach(var feature in worn.Definition.Features)if(feature.ProjectileShield!=null)shield=true;
                if(!shield)throw new ArgumentException("Saved guard facing has no equipped shield.");
            }
            Arsenal.Restore(saved.weapons, saved.weaponSequence);
            foreach (var pair in restoredLoadouts) loadouts.Add(pair.Key, pair.Value);
            foreach(var pair in restoredFacing)guardFacing.Add(pair.Key,pair.Value);
            foreach (var pair in restoredWearers) wornBy.Add(pair.Key, pair.Value);
            foreach (var pair in restoredOrders) orders.Add(pair.Key, pair.Value);
            sequence = saved.sequence;outfits = restoredOutfits; Revision++;
            foreach (string actor in restoredLoadouts.Keys) movementChanged?.Invoke(actor);
        }
        private static void RequireFreeBindings(EquipmentLoadout loadout, EquipmentDefinition definition,
            IReadOnlyList<EquipmentBinding> bindings, IReadOnlyList<string> replacing)
        {
            foreach (var binding in bindings)
                if (!HasMountSpace(loadout, definition, binding.Slot, replacing)) throw new ArgumentException("Equipment claims an occupied attachment or wear layer.");
        }
        private static bool HasMountSpace(EquipmentLoadout loadout, EquipmentDefinition definition, string slot, IReadOnlyList<string> replacing)
        {
            int sameLayer = 0;
            if (loadout == null) return true;
            foreach (var worn in loadout.Items)
            {
                bool ignored=false;
                if(replacing!=null)foreach(var old in replacing)if(worn.Instance==old){ignored=true;break;}
                if(ignored)continue;
                foreach (var existing in worn.Bindings)
                    if (existing.Slot == slot)
                    {
                        if (definition.ExclusiveMounts && worn.Definition.ExclusiveMounts) return false;
                        if (worn.Definition.Layer.Id == definition.Layer.Id) sameLayer++;
                    }
            }
            return sameLayer < definition.Layer.Capacity;
        }
    }
}
