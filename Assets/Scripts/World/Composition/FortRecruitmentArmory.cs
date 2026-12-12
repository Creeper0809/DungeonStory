using System;
using System.Collections.Generic;
using DungeonStory.World.Equipment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Runtime
{
    // Only connects existing owners. Training quantities and time remain in Expeditions.
    internal sealed class FortRecruitmentArmory : IFortRecruitmentEquipment, IFortRecruitmentLoadoutEquipment
    {
        private readonly ItemInstances items;
        private readonly ActorPopulation actors;
        private readonly ResidentSimulation residents;
        private readonly EquipmentRuntime equipment;
        private readonly Action<string, int> ensureBag;
        private readonly Predicate<string> individual;
        private readonly Func<string, double> carrying;
        private readonly Func<string, CharacterOriginProfile> origin;
        private readonly Dictionary<string, DepotView> depots = new(StringComparer.Ordinal);
        private sealed class DepotView
        {
            internal readonly StockInventory Stock;
            internal readonly List<ItemInstanceView> Items = new();
            internal long Revision = -1;
            internal DepotView(StockInventory stock) => Stock = stock;
        }
        private List<ItemInstanceView> ReadDepot(string site)
        {
            var depot = depots[site];
            if (depot.Revision != depot.Stock.Revision)
            { items.Collect(Depot(site), depot.Items); depot.Revision = depot.Stock.Revision; }
            return depot.Items;
        }
        internal FortRecruitmentArmory(ItemInstances items, ActorPopulation actors, ResidentSimulation residents,
            EquipmentRuntime equipment, Action<string, int> ensureBag, Predicate<string> individual, Func<string, double> carrying, Func<string, CharacterOriginProfile> origin)
        { this.items = items; this.actors = actors; this.residents = residents; this.equipment = equipment; this.ensureBag = ensureBag; this.individual = individual; this.carrying = carrying; this.origin = origin; }
        private static string Depot(string site) => "fort-armory:" + site;
        public StockExchange CreateDepot(string site, FortDefinition definition, bool restoring, InventoryStack[] stock = null, SavedStockLot[] food = null)
        {
            var accepted = new HashSet<string>(StringComparer.Ordinal) { definition.RationItem };
            if(definition.Economy!=null)foreach(var initial in definition.Economy.InitialStock)accepted.Add(initial.Item);
            int weapons = 0;
            foreach (var program in definition.Recruitments)
            {
                if (!individual(program.WeaponItem)) throw new ArgumentException("Recruitment needs physical equipment: " + program.WeaponItem);
                bool weapon = false;
                foreach (var item in equipment.Query.Definitions) if (item.Item == program.WeaponItem)
                    foreach (var feature in item.Features) if (feature.Attack(1).HasValue) weapon = true;
                if (!weapon) throw new ArgumentException("Recruitment item has no registered weapon behavior: " + program.WeaponItem);
                accepted.Add(program.WeaponItem); weapons = checked(weapons + program.InitialWeapons);
                foreach (var extra in program.AdditionalEquipment)
                {
                    if (!individual(extra)) throw new ArgumentException("Recruitment needs physical equipment: " + extra);
                    bool registered = false; foreach (var gear in equipment.Query.Definitions) if (gear.Item == extra) registered = true;
                    if (!registered) throw new ArgumentException("Recruitment equipment has no registered behavior: " + extra);
                    accepted.Add(extra); weapons = checked(weapons + program.InitialWeapons);
                }
            }
            if (definition.Economy != null) foreach (var recipe in definition.Economy.Production)
            {
                for (int i=0;i<recipe.Inputs.StackCount;i++) accepted.Add(recipe.Inputs.StackAt(i).item);
                for (int i=0;i<recipe.Outputs.StackCount;i++) accepted.Add(recipe.Outputs.StackAt(i).item);
            }
            var contents = stock ?? Array.Empty<InventoryStack>();
            var exchange = new StockExchange(definition.Economy?.Capacity ?? weapons, accepted.Contains, individual, contents, food: food);
            items.RegisterContainer(Depot(site), exchange.Inventory); depots.Add(site, new DepotView(exchange.Inventory));
            if (!restoring) foreach (var program in definition.Recruitments)
                for (int i=0;i<program.InitialWeapons;i++)
                {
                    if (!items.TryCreate(Depot(site), program.WeaponItem, out _)) throw new ArgumentException("Cannot provision recruitment armory: " + site);
                    foreach (var extra in program.AdditionalEquipment)
                        if (!items.TryCreate(Depot(site), extra, out _)) throw new ArgumentException("Cannot provision recruitment clothing: " + site);
                }
            return exchange;
        }
        public int Available(string site, string weapon)
        {
            int count = 0;
            foreach (var cached in ReadDepot(site)) if (items.TryRead(cached.Id, out var item) && item.Container == Depot(site) && item.Item == weapon && !item.Reserved && item.Condition > 0) count++;
            return count;
        }
        public bool TryReserve(string site, string weapon, string actor, string owner, string savedInstance, out IFortRecruitmentKit kit, int equipmentCapacity=8, string species=null)
            => TryReserveLoadout(site,weapon,actor,owner,savedInstance,Array.Empty<string>(),null,out kit,equipmentCapacity,species);
        public bool TryReserveLoadout(string site, string weapon, string actor, string owner, string savedInstance,
            IReadOnlyList<string> additionalEquipment, IReadOnlyList<string> savedEquipment,
            out IFortRecruitmentKit kit, int equipmentCapacity=8, string species=null)
        {
            kit = null;
            if (actors.HasIdentity(actor) || additionalEquipment == null ||
                (savedInstance != null && additionalEquipment.Count != (savedEquipment?.Count ?? 0))) return false;
            if(savedInstance!=null)for(int i=0;i<additionalEquipment.Count;i++)if(string.IsNullOrWhiteSpace(savedEquipment[i]))return false;
            var instances = new List<string>(); var claims = new List<ItemInstanceReservation>();
            bool Reserve(string itemKind,string saved)
            {
                string instance=saved; ItemInstanceReservation claim;
                if (instance != null)
                {
                    if (!items.TryRead(instance,out var item) || item.Container!=Depot(site) || item.Item!=itemKind || item.Condition<=0 ||
                        instances.Contains(instance) || !items.TryResumeReservation(instance,owner,out claim) || !claim.ExpectsDestination(null)) return false;
                }
                else
                {
                    foreach(var cached in ReadDepot(site))
                        if(items.TryRead(cached.Id,out var item) && item.Container==Depot(site) && item.Item==itemKind && item.Condition>0 && !item.Reserved) { instance=item.Id;break; }
                    if(instance==null || !items.TryReserve(instance,owner,null,out claim)) return false;
                }
                instances.Add(instance); claims.Add(claim); return true;
            }
            bool complete=false;
            try
            {
                if(!Reserve(weapon,savedInstance)) return false;
                for(int i=0;i<additionalEquipment.Count;i++)
                    if(!Reserve(additionalEquipment[i],savedInstance==null?null:savedEquipment[i])) return false;
                kit=new Kit(this,site,actor,owner,instances,claims,equipmentCapacity,species); complete=true; return true;
            }
            finally
            {
                if(!complete) foreach(var claim in claims)
                    if(!claim.Release()) throw new InvalidOperationException("Cannot release refused recruitment loadout.");
            }
        }
        private sealed class Kit : IFortRecruitmentKit
        {
            private readonly FortRecruitmentArmory world;
            private readonly string site,actor,owner,species;
            private readonly int capacity;
            private readonly List<string> instances;
            private readonly List<ItemInstanceReservation> claims;
            private bool closed;
            public string Instance => instances[0];
            public IReadOnlyList<string> AdditionalInstances { get; }
            internal Kit(FortRecruitmentArmory world,string site,string actor,string owner,List<string> instances,List<ItemInstanceReservation> claims,int capacity,string species)
            {
                this.world=world;this.site=site;this.actor=actor;this.owner=owner;this.instances=instances;this.claims=claims;this.capacity=capacity;this.species=species;
                AdditionalInstances=Array.AsReadOnly(instances.GetRange(1,instances.Count-1).ToArray());
            }
            public bool Commission(out string reason)
            {
                reason="훈련 인물 또는 예약한 장비를 확인할 수 없습니다.";
                if(closed || world.actors.HasIdentity(actor)) return false;
                for(int i=0;i<instances.Count;i++)
                {
                    if(!world.items.TryRead(instances[i],out var item) || item.Container!=Depot(site) || item.Condition<=0 ||
                        !world.items.TryResumeReservation(instances[i],owner,out var claim) || !claim.ExpectsDestination(null)) return false;
                    claims[i]=claim;
                }
                if(!world.actors.TryRegisterRemote(actor,origin:world.origin(species))) return false;
                world.residents.RegisterVisitor(actor,CharacterAllegiance.Hostile);world.ensureBag(actor,capacity);
                for(int i=0;i<claims.Count;i++)
                    if(!claims[i].TransferTo(IndividualContainerKey.Character(actor),world.carrying(actor)))
                    { ReturnEquipment();RollbackPerson();reason="신체의 운반 한도로 장비를 받을 수 없습니다.";return false; }
                foreach(var claim in claims) if(!claim.Release()) throw new InvalidOperationException("Cannot release issued recruitment equipment.");
                if(!world.equipment.TryWearInitialSet(actor,instances,out reason))
                { ReturnEquipment();RollbackPerson();return false; }
                world.residents.RecordExpeditionOutcome(actor,"거점에서 훈련을 마치고 지급받은 장비로 수비대에 편입했다.",(site,default));
                reason=null;closed=true;return true;
            }
            private void ReturnEquipment()
            {
                for(int i=0;i<instances.Count;i++)
                {
                    if(!world.items.TryRead(instances[i],out var item)) throw new InvalidOperationException("Lost refused recruitment equipment.");
                    if(!world.items.TryResumeReservation(instances[i],owner,out var claim) && !world.items.TryReserve(instances[i],owner,null,out claim))
                        throw new InvalidOperationException("Cannot reclaim refused recruitment equipment.");
                    if(item.Container!=Depot(site) && !claim.TransferTo(Depot(site))) throw new InvalidOperationException("Cannot return refused recruitment equipment.");
                    claims[i]=claim;
                }
            }
            private void RollbackPerson()
            {
                world.equipment.EndActor(actor);
                if(!world.residents.EndVisit(actor)||!world.actors.TryEndRemoteVisit(actor))throw new InvalidOperationException("Cannot remove refused training character: "+actor);
            }
            public bool Release()
            {
                if(closed)return false;
                foreach(var claim in claims)if(!claim.Release())throw new InvalidOperationException("Cannot release recruitment loadout.");
                closed=true;return true;
            }
        }
    }
}
