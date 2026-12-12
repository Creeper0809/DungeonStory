using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Hauling;

namespace DungeonStory.World.Equipment
{
    public sealed partial class EquipmentRuntime
    {
        public void BindOutfitContext(Func<string, EquipmentOutfitContext> read) => wardrobe.BindOutfitContext(read);
    }

    internal sealed partial class EquipmentWardrobe
    {
        private Func<string, EquipmentOutfitContext> outfitContext;
        internal void BindOutfitContext(Func<string, EquipmentOutfitContext> read)
        {
            if (outfitContext != null) throw new InvalidOperationException("Equipment outfit context already bound.");
            outfitContext = read ?? throw new ArgumentNullException(nameof(read));
        }
        public bool IsAlwaysArmed(string actor) => outfits?.IsAlwaysArmed(actor) == true;
        public bool TrySetAlwaysArmed(string actor, bool enabled, out string reason) =>
            OutfitPolicies.SetAlwaysArmed(actor, enabled, out reason);
        internal void OutfitConfigure(EquipmentPolicyDefinition[] definitions) => OutfitPolicies.Configure(definitions);
        internal void BindSupplyRoutes(IEquipmentSupplyRoutes routes)
        { if(routes==null || OutfitPolicies.Routes!=null)throw new InvalidOperationException("Supply routes already bound or missing.");OutfitPolicies.Routes=routes; }
        private Outfitter outfits;
        private Outfitter OutfitPolicies => outfits ??= new Outfitter(this);
        public IReadOnlyList<EquipmentPolicyDefinition> Policies => outfits?.Definitions ?? Array.Empty<EquipmentPolicyDefinition>();
        public EquipmentPolicyAssignment ReadPolicy(string actor) => outfits?.Read(actor) ?? default;
        public bool TryAssignPolicy(IReadOnlyList<string> actors,string policy,double minimumCondition,out string reason)
            => OutfitPolicies.Assign(actors,policy,minimumCondition,out reason);
        public bool HasWork(string actor) => actor!=null && !HoldsCombatSwitch(actor) && (orders.ContainsKey(actor) || outfits?.HasWork(actor)==true);
        internal bool CheckAutoWear(long task, string actor, out string reason)
        {
            reason = null;
            if (!FindTask(task, actor, out var order) || !order.Automatic || OutfitPolicies.IsRequested(actor, order.Definition.Item)) return true;
            CancelOrder(order);
            if (items.TryRead(order.Instance, out var item) && item.Container == bag(actor))
                OutfitPolicies.EnqueueReturn(actor, order.Instance);
            return Reject("상황이 바뀌어 자동 착용을 중단했습니다.", out reason);
        }
        public bool TryBeginWork(string actor,out string reason)
        {
            if(actor==null)return Reject("장비 작업을 맡을 주민이 필요합니다.",out reason);
            if(HoldsCombatSwitch(actor))return Reject("무기 교체가 진행 중입니다.",out reason);
            if(orders.ContainsKey(actor)){reason=null;return true;}
            return OutfitPolicies.Begin(actor,out reason);
        }
        public void FailWork(string actor,string reason)
        {
            if(actor==null)return;
            bool active=orders.TryGetValue(actor,out var order);
            if(active && order.Automatic)CancelOrder(order);
            bool returning=outfits?.CancelReturn(actor)==true;
            // A replaced policy can expire the executor's old task between world ticks.
            // Its stale failure must not invalidate a newly selected supply plan.
            if(active || returning)outfits?.Blocked(actor,reason);
        }

        // Policy preferences and return obligations have their own lifetime. Physical claims
        // remain in Inventory and normal fitting/completion remain in EquipmentWardrobe.
        private sealed class Outfitter
        {
            private sealed class Assignment
            {
                internal EquipmentPolicyDefinition Policy;
                internal double Minimum;
                internal bool Manual;
                internal string Status;
                internal (long stock,long body,(long World,long Position) routes,long owner,bool wartime,int band) Stamp;
                internal bool Sampled;
                internal Plan Candidate;
            }
            private sealed class Plan
            {
                internal string Instance, Destination;
                internal string[] Replacing;
                internal bool RemoveWorn;
                internal bool Return => Destination!=null;
            }
            private sealed class ReturnTrip
            {
                internal string Actor, Instance, Destination;
                internal bool Removing => Destination == null;
                internal long Id;
                internal ItemInstanceReservation Claim;
                internal ReservedIndividualDelivery Delivery;
            }
            private readonly EquipmentWardrobe owner;
            private readonly Dictionary<string,EquipmentPolicyDefinition> definitions=new(StringComparer.Ordinal);
            private readonly Dictionary<string,Assignment> assignments=new(StringComparer.Ordinal);
            private readonly HashSet<string> alwaysArmed = new(StringComparer.Ordinal);
            private readonly Dictionary<string,List<string>> returns=new(StringComparer.Ordinal);
            private readonly Dictionary<string,ReturnTrip> trips=new(StringComparer.Ordinal);
            private readonly List<ItemInstanceView> candidates=new();
            private readonly Dictionary<string,List<ItemInstanceView>> availableByItem=new(StringComparer.Ordinal);
            private long stockRevision=-1;
            private bool configured;
            internal IEquipmentSupplyRoutes Routes;
            internal IReadOnlyList<EquipmentPolicyDefinition> Definitions {get;private set;}=Array.Empty<EquipmentPolicyDefinition>();
            internal Outfitter(EquipmentWardrobe owner)=>this.owner=owner;
            internal void Configure(EquipmentPolicyDefinition[] values)
            {
                if(configured || values==null)throw new ArgumentException("Equipment policies already configured or missing.");
                var staged=new Dictionary<string,EquipmentPolicyDefinition>(StringComparer.Ordinal);
                foreach(var policy in values)
                {
                    if(policy==null || !staged.TryAdd(policy.Id,policy))throw new ArgumentException("Missing or duplicate equipment policy.");
                    foreach(var rule in policy.Rules)foreach(var item in rule.Items)
                        if(!owner.byItem.ContainsKey(item))throw new ArgumentException("Unregistered policy equipment: "+item);
                }
                foreach(var row in staged)definitions.Add(row.Key,row.Value);
                Definitions=Array.AsReadOnly((EquipmentPolicyDefinition[])values.Clone());configured=true;
            }
            internal EquipmentPolicyAssignment Read(string actor)=>actor!=null && assignments.TryGetValue(actor,out var entry)
                ? new(entry.Policy.Id,entry.Minimum,entry.Manual,entry.Status) : default;
            internal bool IsAlwaysArmed(string actor) => alwaysArmed.Contains(actor);
            internal bool IsRequested(string actor, string item)
            {
                if (!assignments.TryGetValue(actor, out var entry) || entry.Manual) return false;
                if (!entry.Policy.UsesContext) return true;
                var context = Context(actor, entry);
                foreach (var rule in entry.Policy.Rules)
                    if (Includes(rule.Items, item)) return rule.Condition.Applies(context.Wartime, context.OutdoorTemperature);
                return false;
            }
            internal bool SetAlwaysArmed(string actor, bool enabled, out string reason)
            {
                if (!owner.CanCommand(actor) || owner.bag(actor) == null)
                    return Reject("지금 지휘할 수 있는 주민의 상시무장만 변경할 수 있습니다.", out reason);
                if (enabled ? alwaysArmed.Add(actor) : alwaysArmed.Remove(actor))
                {
                    owner.Revision++;
                    owner.record?.Invoke(actor, enabled ? "상시무장 켬" : "상시무장 해제");
                }
                reason = null;
                return true;
            }
            private EquipmentOutfitContext Context(string actor, Assignment entry)
            {
                if (!entry.Policy.UsesContext) return default;
                var read = owner.outfitContext ?? throw new InvalidOperationException("Conditional equipment policy requires an outfit context.");
                var context = read(actor);
                return new EquipmentOutfitContext(context.Wartime || IsAlwaysArmed(actor), context.OutdoorTemperature);
            }
            private (long,long,(long,long),long,bool,int) Stamp(string actor, Assignment entry, EquipmentOutfitContext context) =>
                (owner.items.Revision,owner.bodies.AttachmentRevision(actor),Routes.Revision(actor),owner.Revision,
                    context.Wartime,entry.Policy.TemperatureBand(context.OutdoorTemperature));
            internal bool Assign(IReadOnlyList<string> actors,string policy,double minimum,out string reason)
            {
                EquipmentPolicyDefinition definition=null;
                if(!owner.acceptsCommands() || actors==null || actors.Count==0 || !double.IsFinite(minimum) || minimum<0 || minimum>1 ||
                    policy!=null && !definitions.TryGetValue(policy,out definition))return Reject("주민과 등록된 장비 정책, 내구도 0~100%가 필요합니다.",out reason);
                if (definition?.UsesContext == true && owner.outfitContext == null)
                    return Reject("온도·전시 조건을 확인할 수 없는 월드입니다.", out reason);
                var ids=new HashSet<string>(StringComparer.Ordinal);
                foreach(var actor in actors)if(!owner.CanControl(actor) || !ids.Add(actor))return Reject("현재 지휘 가능한 서로 다른 주민만 선택하세요.",out reason);
                foreach(var actor in actors)
                {
                    if(owner.orders.TryGetValue(actor,out var order) && order.Automatic)owner.CancelOrder(order);
                    CancelReturn(actor);
                    if(definition==null)assignments.Remove(actor);
                    else assignments[actor]=new Assignment{Policy=definition,Minimum=minimum,Status="자동 장비 확인 대기"};
                }
                owner.Revision++;reason=null;return true;
            }
            internal void Suspend(string actor)
            {if(assignments.TryGetValue(actor,out var entry)){entry.Manual=true;entry.Sampled=false;entry.Status="수동 지시 우선 · 정책을 다시 적용하면 자동 재개";}}
            internal void EnqueueReturn(string actor,string instance)
            {
                if(!assignments.ContainsKey(actor))return;
                if(!returns.TryGetValue(actor,out var list))returns.Add(actor,list=new());
                if(!list.Contains(instance))list.Add(instance);
            }
            internal void SelectedForWear(string actor,string instance)
            {
                if(returns.TryGetValue(actor,out var list))
                {list.Remove(instance);if(list.Count==0)returns.Remove(actor);}
            }
            internal bool HasWork(string actor)=>actor!=null && (trips.ContainsKey(actor) || FindPlan(actor)!=null);
            private Plan FindPlan(string actor)
            {
                if(Routes==null || !owner.CanControl(actor))return null;
                assignments.TryGetValue(actor,out var entry);
                // Return obligations survive policy removal and manual overrides.
                if(returns.TryGetValue(actor,out var waiting))
                    foreach(var id in waiting)
                        if(owner.items.TryRead(id,out var item) && item.Container==owner.bag(actor) && !item.Reserved &&
                            Routes.TryFindStorage(actor,item,out var destination,out _))
                            return new Plan{Instance=id,Destination=destination};
                if(entry==null || entry.Manual)return null;
                var context = Context(actor, entry);
                var stamp = Stamp(actor, entry, context);
                if(entry.Sampled && entry.Stamp==stamp)return entry.Candidate;
                entry.Sampled=true;entry.Stamp=stamp;entry.Candidate=null;
                var worn=owner.ReadLoadout(actor);
                entry.Status=waiting?.Count > 0 ? "반환할 장비 소지 중 · 수납 가능한 창고 대기" : "장비 정책 충족";
                Dictionary<string,long?> costs=null;
                for (int ruleIndex = 0; ruleIndex < entry.Policy.Rules.Count; ruleIndex++)
                {
                    var rule = entry.Policy.Rules[ruleIndex];
                    if (!rule.Condition.Applies(context.Wartime, context.OutdoorTemperature)) continue;
                    if (IsSatisfied(rule, worn, entry.Minimum)) continue;
                    RefreshAvailableItems();
                    Plan chosen=null;long best=long.MaxValue;
                    foreach(var itemId in rule.Items)
                    {
                        if(!availableByItem.TryGetValue(itemId,out var matching))continue;
                        foreach(var item in matching)
                        {
                            if(item.Condition<entry.Minimum ||
                                owner.acceptsSource?.Invoke(actor,item)==false)continue;
                            List<string> replacing=null;
                            var decision=owner.EvaluateFit(actor,item.Id,null);
                            if(!decision.Allowed)
                                foreach(var old in worn)
                                {
                                    if(!Conflicts(owner.byItem[itemId],old) ||
                                        ProtectsEarlierRule(old, worn, replacing, entry, context, ruleIndex))continue;
                                    (replacing??=new List<string>()).Add(old.Instance);
                                    decision=owner.EvaluateFitMany(actor,item.Id,replacing);
                                    if(decision.Allowed)break;
                                }
                            if(!decision.Allowed)continue;
                            costs??=new Dictionary<string,long?>(StringComparer.Ordinal);
                            if(!costs.TryGetValue(item.Container,out var route))
                            {route=item.Container==owner.bag(actor)?0:Routes.TryPickupCost(actor,item.Container,out var cost)?cost:null;costs[item.Container]=route;}
                            if(!route.HasValue || route.Value>=best)continue;
                            best=route.Value;chosen=new Plan{Instance=item.Id,Replacing=replacing?.ToArray()??Array.Empty<string>()};
                        }
                        if(chosen!=null)break;
                    }
                    if(chosen!=null){entry.Status="장비 수거 대기 · "+rule.Label;return entry.Candidate=chosen;}
                    entry.Status="조건에 맞고 접근 가능한 장비 대기 · "+rule.Label;
                    // An unavailable weapon does not prevent obtaining another required garment.
                }
                foreach (var rule in entry.Policy.Rules)
                {
                    if (rule.Condition.Applies(context.Wartime, context.OutdoorTemperature)) continue;
                    foreach (var item in worn)
                    {
                        if (!Includes(rule.Items, item.Definition.Item) || KeepsPlaceForReplacement(item, worn, entry, context)) continue;
                        entry.Status = "장비 탈착 대기 · " + rule.Label;
                        return entry.Candidate = new Plan { Instance = item.Instance, RemoveWorn = true };
                    }
                }
                return null;
            }
            private static bool ProtectsEarlierRule(EquippedItemView old, IReadOnlyList<EquippedItemView> worn,
                List<string> replacing, Assignment entry, EquipmentOutfitContext context, int ruleIndex)
            {
                if (!old.Usable || old.Condition < entry.Minimum) return false;
                for (int i = 0; i < ruleIndex; i++)
                {
                    var earlier = entry.Policy.Rules[i];
                    if (!earlier.Condition.Applies(context.Wartime, context.OutdoorTemperature) ||
                        !Includes(earlier.Items, old.Definition.Item)) continue;
                    bool retained = false;
                    foreach (var other in worn)
                        if (other.Instance != old.Instance && replacing?.Contains(other.Instance) != true && other.Usable &&
                            other.Condition >= entry.Minimum && Includes(earlier.Items, other.Definition.Item))
                        { retained = true; break; }
                    if (!retained) return true;
                }
                return false;
            }
            private bool KeepsPlaceForReplacement(EquippedItemView old, IReadOnlyList<EquippedItemView> worn,
                Assignment entry, EquipmentOutfitContext context)
            {
                foreach (var rule in entry.Policy.Rules)
                {
                    if (!rule.Condition.Applies(context.Wartime, context.OutdoorTemperature)) continue;
                    if (IsSatisfied(rule, worn, entry.Minimum)) continue;
                    foreach (var item in rule.Items)
                        if (Conflicts(owner.byItem[item], old)) return true;
                }
                return false;
            }
            private static bool IsSatisfied(EquipmentPolicyRule rule, IReadOnlyList<EquippedItemView> worn, double minimum)
            {
                foreach (var item in worn)
                    if (item.Usable && item.Condition >= minimum && Includes(rule.Items, item.Definition.Item)) return true;
                return false;
            }
            private void RefreshAvailableItems()
            {
                if(stockRevision==owner.items.Revision)return;
                owner.items.Collect(null,candidates);availableByItem.Clear();
                foreach(var item in candidates)
                {
                    if(item.Reserved || item.Condition<=0 || !owner.byItem.ContainsKey(item.Item))continue;
                    if(!availableByItem.TryGetValue(item.Item,out var list))availableByItem.Add(item.Item,list=new());
                    list.Add(item);
                }
                stockRevision=owner.items.Revision;
            }
            private static bool Includes(IReadOnlyList<string> values,string item)
            {foreach(var value in values)if(value==item)return true;return false;}
            private static bool Conflicts(EquipmentDefinition candidate,EquippedItemView old)
            {
                if(candidate.Layer.Id!=old.Definition.Layer.Id && !(candidate.ExclusiveMounts && old.Definition.ExclusiveMounts))return false;
                foreach(var mount in candidate.Mounts)foreach(var binding in old.Bindings)if(mount.Kind==binding.Kind)return true;
                return false;
            }
            internal bool Begin(string actor,out string reason)
            {
                if(trips.ContainsKey(actor)){reason=null;return true;}
                var plan=FindPlan(actor);
                if(plan==null)return Reject("진행할 자동 장비 작업이 없습니다.",out reason);
                if (plan.RemoveWorn)
                {
                    trips.Add(actor,new ReturnTrip{Actor=actor,Instance=plan.Instance,Id=++owner.sequence});
                    owner.Revision++;reason=null;return true;
                }
                if(!plan.Return)return owner.Request(actor,plan.Instance,null,false,out reason,plan.Replacing,true);
                if(!owner.items.TryRead(plan.Instance,out var item) || item.Container!=owner.bag(actor) ||
                    !owner.items.TryReserve(plan.Instance,ReturnOwner(actor,plan.Instance),plan.Destination,out var claim))return Reject("장비나 창고 입고 공간을 예약할 수 없습니다.",out reason);
                trips.Add(actor,new ReturnTrip{Actor=actor,Instance=plan.Instance,Destination=plan.Destination,Claim=claim,Id=++owner.sequence});
                owner.Revision++;reason=null;return true;
            }
            private static string ReturnOwner(string actor,string instance)=>"equipment-return:"+actor+":"+instance;
            internal bool TryRead(string actor,out EquipmentTask task)
            {
                task=default;if(actor==null || !trips.TryGetValue(actor,out var trip))return false;
                if (trip.Removing)
                {
                    string bag = owner.bag(actor);
                    task = new EquipmentTask(trip.Id, actor, trip.Instance, bag, bag, 0, EquipmentTaskKind.Unequip);
                    return true;
                }
                task=new EquipmentTask(trip.Id,actor,trip.Instance,owner.bag(actor),trip.Destination,0,EquipmentTaskKind.Return);return true;
            }
            internal bool FinishReturn(long task,string actor,out string reason)
            {
                if(!trips.TryGetValue(actor,out var trip) || trip.Id!=task)return Reject("반환 작업이 만료됐습니다.",out reason);
                if (trip.Removing)
                {
                    if (!owner.items.TryRead(trip.Instance, out var worn) || IsRequested(actor, worn.Item))
                    {
                        CancelReturn(actor);
                        return Reject("장비 탈착 조건이 바뀌었습니다.", out reason);
                    }
                    if (!owner.RemoveWorn(actor, trip.Instance)) return Reject("현재 착용 중인 장비를 벗을 수 없습니다.", out reason);
                    trips.Remove(actor);
                    EnqueueReturn(actor, trip.Instance);
                    owner.record?.Invoke(actor, "정책에 따라 장비를 벗어 소지품에 넣었다.");
                    reason=null;return true;
                }
                if(!owner.items.TryRead(trip.Instance,out var item) || item.Container!=owner.bag(actor))return Reject("반환할 실물을 소지하고 있지 않습니다.",out reason);
                trip.Delivery??=new ReservedIndividualDelivery(actor,item.Item,trip.Claim);
                if(!trip.Delivery.TryCollect(actor,trip.Destination,1))return Reject("예약한 창고에 장비를 입고할 수 없습니다.",out reason);
                if(!trip.Claim.Release())throw new InvalidOperationException("Lost returned equipment reservation.");
                trips.Remove(actor);returns[actor].Remove(trip.Instance);owner.Revision++;
                owner.record?.Invoke(actor,"장비 반환 완료 · "+owner.byItem[item.Item].Label);reason=null;return true;
            }
            internal bool CancelReturn(string actor,bool forget=false)
            {
                if(!trips.TryGetValue(actor,out var trip))return false;
                if(!trip.Removing && !trip.Claim.Release())throw new InvalidOperationException("Lost return reservation during cancellation.");
                trips.Remove(actor);if(forget && returns.TryGetValue(actor,out var waiting))waiting.Remove(trip.Instance);owner.Revision++;return true;
            }
            internal void Blocked(string actor,string reason)
            {
                if(assignments.TryGetValue(actor,out var entry))
                {
                    entry.Status=reason;entry.Candidate=null;entry.Sampled=true;
                    entry.Stamp=Stamp(actor, entry, Context(actor, entry));
                }
            }
            internal void EndActor(string actor){CancelReturn(actor);returns.Remove(actor);assignments.Remove(actor);alwaysArmed.Remove(actor);}
            internal void Capture(EquipmentCheckpoint data)
            {
                data.alwaysArmed = new string[alwaysArmed.Count];
                alwaysArmed.CopyTo(data.alwaysArmed);
                var policies=new List<SavedEquipmentPolicy>();var cargo=new List<SavedEquipmentReturn>();
                foreach(var pair in assignments)policies.Add(new SavedEquipmentPolicy{actor=pair.Key,policy=pair.Value.Policy.Id,minimum=pair.Value.Minimum,manual=pair.Value.Manual});
                foreach(var pair in returns)foreach(var id in pair.Value)
                {
                    trips.TryGetValue(pair.Key,out var trip);bool active=trip?.Instance==id;
                    cargo.Add(new SavedEquipmentReturn{actor=pair.Key,instance=id,destination=active?trip.Destination:null,task=active?trip.Id:0});
                }
                data.policies=policies.ToArray();data.returns=cargo.ToArray();
            }
            internal void Restore(EquipmentCheckpoint data,IReadOnlyDictionary<string,string> restoredWearers,IReadOnlyDictionary<string,EquipmentWorkOrder> restoredOrders)
            {
                foreach (var actor in data.alwaysArmed ?? Array.Empty<string>())
                    if (string.IsNullOrWhiteSpace(actor) || owner.bag(actor) == null || !alwaysArmed.Add(actor))
                        throw new ArgumentException("Invalid saved always-armed resident.");
                foreach(var row in data.policies ?? Array.Empty<SavedEquipmentPolicy>())
                {
                    if(row==null || row.actor==null || assignments.ContainsKey(row.actor) || owner.bag(row.actor)==null ||
                        !definitions.TryGetValue(row.policy??"",out var definition) || !double.IsFinite(row.minimum) || row.minimum<0 || row.minimum>1)throw new ArgumentException("Invalid saved equipment policy.");
                    assignments.Add(row.actor,new Assignment{Policy=definition,Minimum=row.minimum,Manual=row.manual,Status="복원 후 장비 확인 대기"});
                }
                var ids=new HashSet<string>(StringComparer.Ordinal);var tasks=new HashSet<long>();
                foreach(var row in data.returns ?? Array.Empty<SavedEquipmentReturn>())
                {
                    if(row==null || row.actor==null || !ids.Add(row.instance??"") || !owner.items.TryRead(row.instance,out var item) ||
                        item.Container!=owner.bag(row.actor) || restoredWearers.ContainsKey(row.instance) || row.task<0 || row.task>data.sequence)throw new ArgumentException("Invalid saved equipment return intent.");
                    if(!returns.TryGetValue(row.actor,out var list))returns.Add(row.actor,list=new());list.Add(row.instance);
                    if(row.task==0){if(item.Reserved || !string.IsNullOrEmpty(row.destination))throw new ArgumentException("Unbound return intent has a reservation.");continue;}
                    if(trips.ContainsKey(row.actor) || restoredOrders.ContainsKey(row.actor) || !tasks.Add(row.task) || string.IsNullOrEmpty(row.destination) ||
                        !owner.items.TryResumeReservation(row.instance,ReturnOwner(row.actor,row.instance),out var claim) || !claim.ExpectsDestination(row.destination))throw new ArgumentException("Invalid saved equipment return trip.");
                    foreach(var order in restoredOrders.Values)if(order.Id==row.task)throw new ArgumentException("Duplicate saved equipment task ID.");
                    trips.Add(row.actor,new ReturnTrip{Actor=row.actor,Instance=row.instance,Destination=row.destination,Id=row.task,Claim=claim});
                }
                foreach(var order in restoredOrders.Values)if(order.Automatic && !assignments.ContainsKey(order.Actor))throw new ArgumentException("Automatic equipment work has no policy.");
            }
        }
    }
}
