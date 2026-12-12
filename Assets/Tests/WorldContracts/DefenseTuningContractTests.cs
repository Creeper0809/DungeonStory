using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;
using DungeonStory.World.Fire;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class DefenseTuningContractTests
    {
        private static CellCoord At(int x) => new(x, 0);

        [TestCase(false)]
        [TestCase(true)]
        public void EqualScoresUseTheSmallerSortKeyAndSkipDownedTargets(bool frontmost)
        {
            var occupants = new RankedOccupants();
            occupants.Downed.Add("ranked:3");
            var f = new Fixture(target: frontmost ? DefenseTarget.Frontmost : DefenseTarget.Nearest, occupants: occupants);
            var hits = new List<string>();
            f.Simulation.Tuning.Hit += result => hits.Add(result.Character);
            f.Arm();

            f.Simulation.Advance(0);
            Assert.That(hits, Is.EqualTo(new[] { "ranked:2" }), "Equal scores must use SortKey rather than enumeration order.");
            occupants.Downed.Add("ranked:2");
            f.Simulation.Advance(1);
            Assert.That(hits, Is.EqualTo(new[] { "ranked:2", "ranked:1" }), "The next activation must read the current downed state.");
            occupants.Downed.Add("ranked:1");
            f.Simulation.Advance(1);
            Assert.That(f.Simulation.Defense.Shots, Is.EqualTo(2));
            Assert.That(f.Supply.Stock.Inventory.Count("stone"), Is.EqualTo(16), "No eligible target must leave the next activation's supplies untouched.");
        }

        [Test]
        public void SharedPreviewDrivesEveryActorAndEmitsHeatOnceFromOneReservedInput()
        {
            var f = new Fixture(); f.Arm();
            var preview = f.Simulation.Tuning.Preview("trap", f.Frame.DefaultLoadout);
            int observed = 0; var hitActors = new HashSet<string>(StringComparer.Ordinal); int observedHits = 0;
            f.Simulation.Tuning.Hit += _ => throw new InvalidOperationException("hit observer failure");
            f.Simulation.Tuning.Hit += result => { observedHits++; hitActors.Add(result.Character); };
            f.Simulation.Tuning.Activated += _ => throw new InvalidOperationException("observer failure");
            f.Simulation.Tuning.Activated += result => { observed++; Assert.That(result.TargetCount, Is.EqualTo(2)); };
            f.Simulation.Advance(0);
            Assert.That(f.Supply.Stock.Inventory.Count("stone"), Is.EqualTo(18));
            Assert.That(f.Effects.Impacts, Is.EqualTo(2));
            Assert.That(f.Effects.Damage, Is.EqualTo(preview.Effects[0].Amount));
            Assert.That(f.Effects.Heats, Is.EqualTo(1));
            Assert.That(f.Effects.Heat, Is.EqualTo(preview.Effects[1].Amount));
            Assert.That(observed, Is.EqualTo(1));
            Assert.That(f.Simulation.Defense.Hits, Is.EqualTo(2)); Assert.That(observedHits, Is.EqualTo(2));
            Assert.That(hitActors, Is.EquivalentTo(new[] { "actor:1", "actor:2" }));
            Assert.That(f.Simulation.Tuning.Read("trap").Reason, Does.Contain("observer failure"));
        }

        [Test]
        public void IgnitionRequiresACombustibleTargetAndLetsFireEmitFromItsOwnBurnedFuel()
        {
            double heat = 0, smoke = 0;
            var fire = new FireSimulation((_, _) => false, (_, emittedHeat, _, emittedSmoke) => { heat += emittedHeat; smoke += emittedSmoke; });
            var f = new Fixture(payloadEffects: new[] { TrapEffectDefinition.Ignition(1) });
            f.Effects.IgnitionOwner = fire; f.Arm();
            f.Simulation.Advance(0);
            Assert.That(f.Simulation.Defense.Shots, Is.Zero);
            Assert.That(f.Supply.Stock.Inventory.Count("stone"), Is.EqualTo(20));
            Assert.That(fire.Ignition.CanExposeAt(At(3), double.NaN), Is.False);
            var material = new FireMaterialDefinition("wood", 2, 2, 1, 4, 3, .5, gasChannel: "gas.test-smoke");
            Assert.That(fire.Register("table", At(3), material), Is.True);
            Assert.That(fire.Register("cloth", At(3), material), Is.True);
            Assert.That(fire.Register("adjacent", At(4), material), Is.True);
            Assert.That(fire.Ignition.CanExposeAt(At(3), 2), Is.True);
            Assert.That(fire.Ignition.CanExposeAt(At(6), 2), Is.False);
            f.Simulation.Advance(0);
            Assert.That(f.Supply.Stock.Inventory.Count("stone"), Is.EqualTo(18));
            Assert.That(fire.Query.BurningCount, Is.EqualTo(2));
            Assert.That(fire.Query.TryRead("adjacent", out var adjacent), Is.True); Assert.That(adjacent.Burning, Is.False);
            Assert.That(heat, Is.Zero); Assert.That(smoke, Is.Zero); Assert.That(f.Effects.Heats, Is.Zero);
            fire.Advance(1);
            Assert.That(heat, Is.EqualTo(8)); Assert.That(smoke, Is.EqualTo(6));
            Assert.That(fire.Query.TryRead("table", out var table), Is.True); Assert.That(table.Fuel, Is.EqualTo(1));
            fire.Advance(1);
            Assert.That(fire.Ignition.CanExposeAt(At(3), 2), Is.False);
            Assert.That(fire.Ignition.TryExposeAt(At(3), 2), Is.False);
        }

        [Test]
        public void PresenceProcessesEveryElapsedRearmWithoutATickShotLimit()
        {
            var f = new Fixture(rearm: .02); f.Arm(); f.Simulation.Advance(0);
            f.Simulation.Advance(.1);
            Assert.That(f.Simulation.Defense.Shots, Is.EqualTo(6));
            Assert.That(f.Supply.Stock.Inventory.Count("stone"), Is.EqualTo(8));
            Assert.That(f.Effects.Heats, Is.EqualTo(6));
        }

        [Test]
        public void MissingTargetPreflightFailureAndCompetingReservationNeverConsume()
        {
            var f = new Fixture(); f.Arm();
            f.Occupants.Active = false; f.Simulation.Advance(0);
            Assert.That(f.Supply.Stock.Inventory.Count("stone"), Is.EqualTo(20));
            f.Occupants.Active = true; f.Effects.Allowed = false; f.Simulation.Advance(0);
            Assert.That(f.Supply.Stock.Inventory.Count("stone"), Is.EqualTo(20));
            f.Effects.Allowed = true;
            var all = StockLoad.FromRequirements(new[] { new InventoryStack("stone", 20) }, row => (row.Item, row.Count));
            Assert.That(f.Supply.Stock.TryReserve("resident", all, default, out var resident), Is.True);
            f.Simulation.Advance(0);
            Assert.That(f.Supply.Stock.Inventory.Count("stone"), Is.EqualTo(20));
            Assert.That(f.Effects.Impacts, Is.Zero);
            Assert.That(resident.Release(), Is.True);
            f.Simulation.Advance(0);
            Assert.That(f.Supply.Stock.Inventory.Count("stone"), Is.EqualTo(18));
        }

        [Test]
        public void ConfigurationWaitsForPhysicalReadyAndRetainsExistingCooldown()
        {
            var f = new Fixture(); f.Arm(); f.Simulation.Advance(0);
            var selected = f.Loadout(1);
            f.Supply.Ready = false;
            Assert.That(f.Simulation.Tuning.TryConfigure("trap", selected, out _), Is.True);
            var waiting = f.Simulation.Tuning.Read("trap");
            Assert.That(waiting.Armed, Is.False); Assert.That(waiting.Pending, Is.True);
            Assert.That(waiting.Cooldown, Is.EqualTo(1));
            Assert.That(f.Simulation.Tuning.TrySetArmed("trap", true, out _), Is.False);
            f.Supply.Ready = true; f.Simulation.Advance(.25);
            Assert.That(f.Simulation.Tuning.Read("trap").Applied, Is.SameAs(selected));
            Assert.That(f.Simulation.Tuning.Read("trap").Cooldown, Is.EqualTo(.75));
            Assert.That(f.Simulation.Tuning.Read("trap").Armed, Is.False);
            Assert.That(f.Simulation.Tuning.TrySetArmed("trap", true, out _), Is.True);
            f.Simulation.Advance(.75);
            Assert.That(f.Supply.Stock.Inventory.Count("stone"), Is.EqualTo(17));
        }

        [Test]
        public void EntryRearmAndRestoreNeverReplayTheSavedActivation()
        {
            var f = new Fixture(true); f.Arm();
            f.Simulation.NotifyMovement("actor:1", At(0), At(3));
            f.Simulation.NotifyMovement("actor:1", At(0), At(3));
            Assert.That(f.Simulation.Defense.Shots, Is.EqualTo(1));
            var saved = f.Simulation.Capture();
            var restored = new Fixture(true);
            restored.Simulation.Restore(saved, 88);
            Assert.That(restored.Effects.Impacts, Is.Zero);
            restored.Simulation.NotifyMovement("actor:1", At(0), At(3));
            Assert.That(restored.Effects.Impacts, Is.Zero);
            restored.Simulation.Advance(1);
            Assert.That(restored.Effects.Impacts, Is.Zero);
            restored.Simulation.NotifyMovement("actor:1", At(0), At(3));
            Assert.That(restored.Effects.Impacts, Is.EqualTo(2));
        }

        [Test]
        public void JsonRoundTripPreservesUninstalledPendingLoadoutWithoutInventingAnEmptyInstallation()
        {
            var source = new Fixture(initiallyReady: false);
            var saved = UnityEngine.JsonUtility.FromJson<DefenseCheckpoint>(UnityEngine.JsonUtility.ToJson(source.Simulation.Capture()));
            var restored = new Fixture(initiallyReady: false);
            restored.Simulation.Restore(saved, 88);
            Assert.That(restored.Simulation.Tuning.Read("trap").Applied, Is.Null);
            Assert.That(restored.Simulation.Tuning.Read("trap").Pending, Is.True);
            Assert.That(restored.Simulation.Tuning.TrySetArmed("trap", true, out _), Is.False);
            Assert.That(restored.Supply.Stock.Inventory.Count("stone"), Is.EqualTo(20));
            restored.Supply.Ready = true; restored.Arm(); restored.Simulation.Advance(0);
            Assert.That(restored.Supply.Stock.Inventory.Count("stone"), Is.EqualTo(18));
        }

        [Test]
        public void UnknownPayloadAndWrongPolicyRestoreAreRejected()
        {
            var f = new Fixture();
            var saved = f.Simulation.Capture();
            saved.tuning[0].desired.slots[0].payload = "missing";
            Assert.Throws<ArgumentException>(() => new Fixture().Simulation.Restore(saved, 88));
            saved = f.Simulation.Capture(); saved.tuning[0].desired.area = 100;
            Assert.Throws<ArgumentException>(() => new Fixture().Simulation.Restore(saved, 88));
            Assert.That(f.Supply.Stock.Inventory.Count("stone"), Is.EqualTo(20));
        }

        [Test]
        public void CommittedEffectFailureIsExplicitAndDisarmsWithoutRefundOrReplay()
        {
            var f = new Fixture(); f.Arm(); f.Effects.FailApply = true;
            Assert.Throws<InvalidOperationException>(() => f.Simulation.Advance(0));
            Assert.That(f.Supply.Stock.Inventory.Count("stone"), Is.EqualTo(18));
            Assert.That(f.Simulation.Tuning.Read("trap").Armed, Is.False);
            Assert.That(f.Simulation.Tuning.Read("trap").Reason, Does.Contain("Committed"));
            f.Simulation.Advance(2);
            Assert.That(f.Supply.Stock.Inventory.Count("stone"), Is.EqualTo(18));
        }

        private sealed class Fixture
        {
            internal readonly DefenseSimulation Simulation;
            internal readonly Supply Supply = new();
            internal readonly Effects Effects = new();
            internal readonly Occupants Occupants = new();
            internal readonly TrapFrameDefinition Frame;
            private readonly TrapPayloadDefinition payload;
            internal Fixture(bool entry = false, double rearm = 1, TrapEffectDefinition[] payloadEffects = null, bool initiallyReady = true,
                DefenseTarget target = null, IDefenseOccupants occupants = null)
            {
                Supply.Ready = initiallyReady;
                var space = new WorldGridSimulation(8, 1, new CellData(TerrainKind.Ground, CellArea.Interior), ContractFacilityContent.CompileGases());
                payload = new TrapPayloadDefinition("stone-payload", "stone", false, 1000, new[] { "#impact" }, TrapPayloadDisposition.Consume,
                    payloadEffects ?? new[] { TrapEffectDefinition.Impact(new WeaponVerb(WeaponAttackKind.Melee, WeaponDamageKind.Blunt, 10, 1, 1, 0)), TrapEffectDefinition.Heat(3) });
                var area = DefenseArea.Circle(1); var trigger = entry ? DefenseTrigger.Entry : DefenseTrigger.Presence;
                var loadout = new TrapLoadoutDefinition(new[] { new TrapLoadoutSelection("load", payload, 2) }, area, trigger, target ?? DefenseTarget.All, DefenseEligibility.Hostile);
                Frame = new TrapFrameDefinition("stone-frame", new[] { new TrapSlotDefinition("load", new[] { "#impact" }, 4, true) }, 4000, 20, rearm, false, loadout);
                Simulation = new DefenseSimulation(space.Grid, space.Navigation, space.Rooms, new Facilities(), new Ground(), () => false, () => { }, new Characters(), (_, _) => 1);
                Simulation.BindOccupants(occupants ?? Occupants); Simulation.ConnectEffects(Effects);
                Simulation.Install(new Emplacement(Frame, Supply));
            }
            internal TrapLoadoutDefinition Loadout(int units) => new(new[] { new TrapLoadoutSelection("load", payload, units) },
                Frame.DefaultLoadout.Area, Frame.DefaultLoadout.Trigger, Frame.DefaultLoadout.Target, Frame.DefaultLoadout.Eligibility);
            internal void Arm() => Assert.That(Simulation.Tuning.TrySetArmed("trap", true, out var reason), Is.True, reason);
        }
        private sealed class Emplacement : IDefenseEmplacement, ITunableDefenseEmplacement
        {
            public string Id => "trap";
            public CellCoord Cell => At(3);
            public int Rotation => 0;
            public bool Powered => true;
            public TrapFrameDefinition Frame { get; }
            public IDefenseSupply Supply { get; }
            public DefenseWeapon Weapon { get; } = new(DefenseArea.Circle(1), DefenseTrigger.Presence, DefenseTarget.Nearest, 1, .5);
            internal Emplacement(TrapFrameDefinition frame, IDefenseSupply supply) { Frame = frame; Supply = supply; }
        }
        private sealed class Occupants : IDefenseOccupants
        {
            internal bool Active = true;
            public int Count => 2;
            public DefenseOccupant Read(int index) => new("actor:" + (index + 1), index + 1, At(3 + index), At(7), 3 + index, 0, Active, true, false);
            public bool IsDowned(string characterId) => false;
            public bool TryLegacyHit(string characterId, uint seed, double injuryFraction) => throw new InvalidOperationException("Tuned attack used legacy damage.");
        }
        private sealed class RankedOccupants : IDefenseOccupants
        {
            internal readonly HashSet<string> Downed = new(StringComparer.Ordinal);
            public int Count => 3;
            public DefenseOccupant Read(int index)
            {
                int x = index == 1 ? 4 : 2;
                return new DefenseOccupant("ranked:" + (index + 1), 30 - index * 10, At(x), At(3), x, 0, true, true, false);
            }
            public bool IsDowned(string characterId) => Downed.Contains(characterId);
            public bool TryLegacyHit(string characterId, uint seed, double injuryFraction) => throw new InvalidOperationException("Tuned attack used legacy damage.");
        }
        private sealed class Effects : IDefenseEffects
        {
            internal bool Allowed = true, FailApply;
            internal FireSimulation IgnitionOwner;
            internal int Impacts, Heats;
            internal double Damage, Heat;
            public bool CanApply(TrapEffectPreview effect, string actor, CellCoord cell, out string reason)
            {
                bool accepted = Allowed && (!effect.Ignites || IgnitionOwner != null && IgnitionOwner.Ignition.CanExposeAt(cell, effect.Amount));
                reason = accepted ? null : "Unsupported effect or missing combustible target."; return accepted;
            }
            public bool TryIgnite(CellCoord cell, double dose) => IgnitionOwner != null && IgnitionOwner.Ignition.TryExposeAt(cell, dose);
            public bool TryImpact(string actor, WeaponVerb verb, double damage, double penetration) { if (FailApply) return false; Impacts++; Damage = damage; return true; }
            public bool TryHeat(CellCoord cell, double amount) { Heats++; Heat = amount; return true; }
            public bool TryChannel(CellCoord cell, string channel, double amount) => true;
            public bool TryStatus(string actor, AmmunitionEffects status, double potency, double duration) => true;
        }
        private sealed class Supply : IDefenseSupply
        {
            internal readonly StockExchange Stock = new(40, item => item == "stone", _ => false, new[] { new InventoryStack("stone", 20) });
            internal bool Ready = true;
            public void RestoreProtection(TrapLoadoutDefinition loadout, bool installed) { }
            public bool TryRequestLoadout(TrapLoadoutDefinition loadout, out string reason) { reason = null; return true; }
            public bool TryReadReady(TrapLoadoutDefinition loadout, out string reason) { reason = Ready ? null : "Waiting for delivery."; return Ready; }
            public bool TryPrepare(TrapLoadoutDefinition loadout, string owner, out IDefenseActivationClaim claim, out string reason)
            {
                var inputs = StockLoad.FromRequirements(loadout.Selections, row => (row.Payload.ItemId, row.Units));
                if (!Stock.TryReserve(owner, inputs, default, out var reservation)) { claim = null; reason = "Missing stock."; return false; }
                claim = new Claim(reservation); reason = null; return true;
            }
            private sealed class Claim : IDefenseActivationClaim
            {
                private readonly StockExchange.Reservation reservation;
                internal Claim(StockExchange.Reservation reservation) => this.reservation = reservation;
                public bool Commit(out string reason) { bool success = reservation.Consume(); reason = success ? null : "Reservation rejected."; return success; }
                public void Release() => reservation.Release();
            }
        }
        private sealed class Facilities : IRaidFacilities
        {
            public IEnumerable<IRaidTarget> Targets => Array.Empty<IRaidTarget>();
            public bool TryGet(string id, out IRaidTarget target) { target = null; return false; }
            public bool TryDamageCore(IRaidTarget target, int damage) => false;
            public bool IsLootItem(string item) => false;
        }
        private sealed class Ground : IRaidLootGround
        {
            public long Revision => 0;
            public bool CanDrop(CellCoord cell, string item, int units) => false;
            public bool TryDrop(CellCoord cell, string item, int units, StockReservation goods) => false;
        }
        private sealed class Characters : IVisitingRaiders
        {
            public string Arrive(int serial, Func<CellCoord> cell) => "raider:" + serial;
            public string ArriveArmed(int serial, Func<CellCoord> cell, IReadOnlyList<string> equipment, string species = null) => Arrive(serial, cell);
            public string Resume(int serial, Func<CellCoord> cell, string savedId, double healthRatio) => savedId;
            public void Depart(string id) { }
            public double Walking(string id) => 1;
            public bool IsDowned(string id) => false;
            public double Readiness(string id) => 1;
            public double WorkRate(string id, string taskId) => 1;
            public bool ReceiveHit(string id, uint seed, double damageFraction) => false;
            public void AdvanceNeeds(string id, double elapsed, bool working) { }
            public string SelectAction(IReadOnlyList<string> available) => CharacterActionKeys.RaidObjective;
            public bool ExecuteRoleAction(IReadOnlyList<CharacterActionOffer> offers) => false;
            public bool SupportsServing(string item, string activityId = null) => false;
            public bool TrySelectServing(string id, string item, bool urgent, out string activityId) { activityId = null; return false; }
            public bool ConsumeSelectedServing(string id, string item, string activityId) => false;
            public void RecordPlunder(string id, string warehouse, CellCoord cell, int units) { }
        }
    }
}
