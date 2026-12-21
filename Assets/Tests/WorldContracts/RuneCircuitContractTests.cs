using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Combat;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Exploration;
using DungeonStory.World.Industry;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.Quests.Integration;
using DungeonStory.World.Residents;
using DungeonStory.World.Runes;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using static DungeonStory.Tests.WorldContracts.TacticalControlTests;

namespace DungeonStory.Tests.WorldContracts
{
    [TestFixture]
    public sealed class RuneCircuitContractTests
    {
        private const string Actor = EquipmentWorldTests.Actor, Other = EquipmentWorldTests.Other;
        private const string Legend = "legendary-movable-6", Fork = "starter-y-3", Line = "highrisk-indiscriminate-3";
        private const string TestTrap = "contract:rune-trap";
        private static readonly CircuitHostKey Trap = new(CircuitHostKind.Trap, "trap");
        private static readonly CircuitHostKey Hit = new(CircuitHostKind.Character, Actor, CharacterTriggerSlot.OnHit);
        private readonly List<ScriptableObject> assets = new();

        [TearDown]
        public void Cleanup()
        {
            for (int i = assets.Count - 1; i >= 0; --i) Object.DestroyImmediate(assets[i]);
            assets.Clear();
        }

        private T Asset<T>(Action<SerializedObject> configure = null, T source = null) where T : ScriptableObject
        {
            var asset = source ? Object.Instantiate(source) : ScriptableObject.CreateInstance<T>();
            assets.Add(asset);
            if (configure != null)
            {
                using var data = new SerializedObject(asset);
                configure(data);
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            return asset;
        }

        private static void Refs(SerializedProperty list, params Object[] values)
        {
            list.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        private static RuneCatalog Catalog(RuneEngravingPolicy policy = null)
        {
            var demo = RuneDefaultCatalogFactory.CreateDefaultDemoCatalog();
            if (policy == null) return demo;
            return new RuneCatalog(demo.Runes.Values, demo.Patterns.Values, demo.Materials.Values,
                policy, demo.StarterKit, demo.ReactionHints);
        }

        private static void Bind(IRuneWorkshopCommands commands, CircuitHostKey host, string pattern)
        {
            Assert.That(commands.TryGrantPattern(pattern, host.HostId, out var reason), Is.True, reason);
            Assert.That(commands.TryBindPattern(host, host.HostId, out reason), Is.True, reason);
        }

        private static void Equip(IRuneWorkshopCommands commands, CircuitHostKey host, int slot,
            string rune, string first = null, string second = null)
        {
            Assert.That(commands.TryGrantRune(rune, 1, out var reason), Is.True, reason);
            Assert.That(commands.TryEquipRune(host, slot, rune, out reason, first, second), Is.True, reason);
        }

        private static CircuitExecutionReport Fire(GridWorld world, CircuitHostKey host, string target, long cause = 1)
        {
            Assert.That(world.TryTriggerRuneHost(new CircuitTriggerContext(host, target, 5, 0, cause), out var report),
                Is.True, report?.Status.ToString());
            return report;
        }

        private static GridWorld Restore(GridWorld world, GridWorldSaveData save = null)
        {
            save ??= JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out var reason), Is.True, reason);
            return restored;
        }

        private static FacilitySnapshot Read(GridWorld world, string id)
        {
            Assert.That(world.Facilities.TryGetSnapshot(id, out var value), Is.True, id);
            return value;
        }

        private static void Place(GridWorld world, string id, int x, string definition = TestTrap) =>
            Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, 0), 0, out var reason), Is.True, reason);

        private static void Resident(GridWorld world, string id, int x)
        {
            Assert.That(world.Construction.Workforce.TryAdd(id, new CellCoord(x, 0), 32, bodyPlanId: "body:human",
                origin: new CharacterOriginProfile(91, Array.Empty<InitialProficiency>(), id, "beastfolk")), Is.True);
            Assert.That(world.Residents.TryEnroll(id), Is.True);
        }

        private static void Enclose(GridWorld world)
        {
            void Edge(int x, int y, BoundaryAxis axis, BoundaryKind kind) =>
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(x, y, axis), new CellBoundary(kind),
                    out _, out var error), Is.True, error.ToString());
            Edge(1, 0, BoundaryAxis.Vertical, BoundaryKind.OpenDoor);
            Edge(1, 1, BoundaryAxis.Vertical, BoundaryKind.OpenDoor);
            Edge(10, 0, BoundaryAxis.Vertical, BoundaryKind.OpenDoor);
            Edge(10, 1, BoundaryAxis.Vertical, BoundaryKind.OpenDoor);
            for (int x = 1; x < 10; x++) Edge(x, 2, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            Assert.That(world.Rooms.IsExterior(new CellCoord(5, 0)), Is.False);
        }

        private static string Invader(GridWorld world, int x)
        {
            Assert.That(world.Defense.TryEnter("combat-invader:formation-0", new CellCoord(x, 0), new CellCoord(x == 0 ? 19 : 8, 0)), Is.True);
            return world.Defense.ReadInvader(0).CharacterId;
        }

        // A heat emitter has no intrinsic body damage or combat keyword. Any such change comes from the circuit.
        private GridWorld Demo(uint seed = 1, bool magazine = false, QuestCatalogSO quests = null)
        {
            var original = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var catalog = Asset<WorldContentCatalogSO>(data =>
            {
                data.FindProperty("campaignScenario").objectReferenceValue = null;
                if (quests) data.FindProperty("quests").objectReferenceValue = quests;
                var stone = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Stone.asset");
                var water = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Water.asset");
                var acid = Asset<WorldItemSO>(a => a.FindProperty("id").stringValue = "poison-mushroom");
                var items = data.FindProperty("items");
                items.arraySize++;
                items.GetArrayElementAtIndex(items.arraySize - 1).objectReferenceValue = acid;
                var tag = data.FindProperty("tags").GetArrayElementAtIndex(0).objectReferenceValue;
                var heat = Asset<TrapHeatEffectSO>();
                var frame = Asset<TrapFrameSO>(f =>
                {
                    f.FindProperty("id").stringValue = "contract:rune-frame";
                    f.FindProperty("area").objectReferenceValue = Asset<DefenseSensorSO>();
                    f.FindProperty("trigger").objectReferenceValue = Asset<DefensePresenceSO>();
                    f.FindProperty("target").objectReferenceValue = Asset<DefenseNearestTargetSO>();
                    f.FindProperty("eligibility").objectReferenceValue = Asset<DefenseEligibilitySO>();
                    f.FindProperty("rearmSeconds").doubleValue = .2;
                    if (!magazine) { Refs(f.FindProperty("fixedEffects"), heat); return; }
                    f.FindProperty("magazineShots").intValue = 3;
                    var payload = Asset<TrapPayloadSO>(p =>
                    {
                        p.FindProperty("id").stringValue = "contract:charge";
                        p.FindProperty("item").objectReferenceValue = stone;
                        p.FindProperty("disposition").enumValueIndex = (int)TrapPayloadDisposition.Consume;
                        Refs(p.FindProperty("compatibleFeatures"), tag);
                        Refs(p.FindProperty("effects"), heat);
                    });
                    Refs(f.FindProperty("allowedPayloads"), payload);
                    var slots = f.FindProperty("slots");
                    slots.arraySize = 1;
                    var row = slots.GetArrayElementAtIndex(0);
                    row.FindPropertyRelative("id").stringValue = "charge";
                    row.FindPropertyRelative("maximumUnits").intValue = 1;
                    row.FindPropertyRelative("defaultUnits").intValue = 1;
                    row.FindPropertyRelative("defaultPayload").objectReferenceValue = payload;
                    Refs(row.FindPropertyRelative("compatibleFeatures"), tag);
                });
                var inventory = Asset<FacilityInventorySO>(i =>
                {
                    i.FindProperty("capacity").intValue = 32;
                    i.FindProperty("offersHauling").boolValue = true;
                    Refs(i.FindProperty("allowedItems"), stone, water, acid);
                });
                var feature = Asset<FacilityTrapSO>(t => t.FindProperty("frame").objectReferenceValue = frame);
                var blueprint = Asset<FacilityBlueprintSO>(b =>
                {
                    b.FindProperty("id").stringValue = TestTrap;
                    b.FindProperty("blocksMovement").boolValue = false;
                    Refs(b.FindProperty("features"), inventory, feature, Asset<FacilityDurabilitySO>());
                    var costs = b.FindProperty("materials");
                    costs.arraySize = 1;
                    costs.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = stone;
                    costs.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
                });
                var facilities = data.FindProperty("facilities");
                facilities.arraySize++;
                facilities.GetArrayElementAtIndex(facilities.arraySize - 1).objectReferenceValue = blueprint;
            }, original);
            var world = catalog.CreateNewGame(24, 5, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 207,
                naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water"), Array.Empty<LiquidCellVolume>(), null, null));
            world.ConfigureRunes(Catalog(), seed, false);
            Place(world, Trap.HostId, 5);
            return world;
        }

        private sealed class Trace : IRuneHostWorldPort, IRuneTrapRelayPort
        {
            public readonly List<RuneStepExecutionRequest> Calls = new();
            public readonly List<CircuitTriggerContext> Signals = new();
            public int Oil = 1;
            public bool TryActivateTrap(in CircuitTriggerContext signal, out string reason)
            { Signals.Add(signal); reason = null; return true; }
            public bool TryConsumeMaterial(CircuitHostKey host, string item, int units, out string reason)
            {
                reason = null;
                if (item != "oil" || units > Oil) { reason = "기름 부족"; return false; }
                Oil -= units;
                return true;
            }
            public void CollectTargets(CircuitHostKey host, bool room, bool allies, bool exclude,
                string target, List<string> output) => output.Add(target);
            public bool TryExecuteStep(in RuneStepExecutionRequest request, out RuneStepExecutionOutcome outcome)
            { Calls.Add(request); outcome = default; return true; }
            public bool TryApplyBioSiphon(CircuitHostKey host, double health, double fear, out string reason) =>
                throw new InvalidOperationException();
            public void ApplyOverloadBacklash(in RuneBacklashRequest request) => Assert.Fail("예상하지 않은 역류");
        }

        [Test]
        public void MovingStarChangesAllegianceAndRoomTargets()
        {
            var world = Demo();
            string enemy = Invader(world, 0);
            Until(world, () => world.TryReadActorCell(enemy, out var cell) && cell.X >= 2, 150);
            Enclose(world);
            Resident(world, Actor, 3);
            Resident(world, Other, 7);
            Assert.That(world.TryReadActorCell(enemy, out var enemyCell) &&
                world.Rooms.AreInSameRoom(new CellCoord(5, 0), enemyCell), Is.True);
            var commands = world.RuneWorkshopCommands;
            Bind(commands, Trap, Legend);
            Assert.That(commands.TryMoveTrigger("trap", 2, out var reason), Is.True, reason);
            Equip(commands, Trap, 1, "friend-foe");
            Equip(commands, Trap, 4, "freeze");
            CompiledCircuit Circuit() => world.RuneWorkshopQueries.HostBindings[Trap].CompiledCircuit;
            Assert.That(Circuit().InvertAllegianceToAlly, Is.True);
            Assert.That(Fire(world, Trap, enemy).Slots.Single().Status, Is.EqualTo(RuneSlotExecutionStatus.NoTargets));
            Assert.That(Fire(world, Trap, Actor, 2).Slots.Single().Status, Is.EqualTo(RuneSlotExecutionStatus.Executed));
            Assert.That(world.Bodies.ReadCombatStatus(Actor, "#combat-freeze"), Is.Positive);
            Assert.That(commands.TryMoveTrigger("trap", 0, out reason), Is.True, reason);
            Equip(commands, Trap, 2, "room-resonance");
            Assert.That(Circuit().InvertAllegianceToAlly, Is.False);
            Assert.That(Circuit().Steps.Single().ExcludeAlliesAndCaptives, Is.True);
            Assert.That(Circuit().Steps.Single().RoomWide, Is.True);
            Assert.That(Fire(world, Trap, Other, 3).Slots.Single().Invocations, Is.EqualTo(1));
            Assert.That(world.Bodies.ReadCombatStatus(Other, "#combat-freeze"), Is.Zero);
            Assert.That(world.Bodies.ReadCombatStatus(enemy, "#combat-freeze"), Is.Positive);
            foreach (string pattern in new[] { "linear-2", "rare-merge-4" })
            {
                Assert.That(commands.TryGrantPattern(pattern, pattern, out reason), Is.True, reason);
                Assert.That(commands.TryMoveTrigger(pattern, 0, out reason), Is.False);
                Assert.That(reason, Is.Not.Empty);
            }
        }

        [Test]
        public void CaptiveIsExcludedFromDirectEffects()
        {
            var world = ResidentNeedTests.World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                routine.FindProperty("workSeconds").floatValue = 120;
                routine.FindProperty("freeSeconds").floatValue = 0;
            }, height: 3);
            Assert.That(world.Construction.Workforce.SetPaused(ResidentNeedTests.Person, true), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("warehouse", "warehouse", new CellCoord(2, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup("prison", "prison-workshop", new CellCoord(11, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem("warehouse", "wood", 2), Is.True);
            Assert.That(world.Defense.TryAnnounceRaid("warehouse-raid", "warehouse", out var notice), Is.True);
            Assert.That(world.Defense.TrySendRaider(notice, "invader:scout", new CellCoord(5, 0)), Is.True);
            var target = world.Defense.ReadInvader(0).CharacterId;
            CharacterRecruitmentTests.WoundForSurrender(world, target);
            Assert.That(world.TryCaptureInvader(target, "prison", out reason), Is.True, reason);
            Assert.That(world.Captivity.Prisoners.Any(p => p.CharacterId == target), Is.True);
            world.ConfigureRunes(Catalog(), grantStarterKit: false);
            var host = new CircuitHostKey(CircuitHostKind.Character, world.Residents.EnrolledResidents.First(), CharacterTriggerSlot.OnHit);
            Bind(world.RuneWorkshopCommands, host, Legend);
            Equip(world.RuneWorkshopCommands, host, 2, "friend-foe");
            Equip(world.RuneWorkshopCommands, host, 4, "explode");
            Assert.That(Fire(world, host, target).Slots.Single().Status, Is.EqualTo(RuneSlotExecutionStatus.NoTargets));
        }

        [Test]
        public void ForkExecutesOilThenIgniteWithoutDelay()
        {
            var ledger = new RuneWorkshopLedger(Catalog());
            Bind(ledger, Trap, Fork);
            Equip(ledger, Trap, 3, "ignite");
            Equip(ledger, Trap, 2, "spray", "oil");
            var trace = new Trace();
            var report = new CircuitExecutionEngine(ledger).Trigger(new CircuitTriggerContext(Trap, "enemy", 0, 0, 1), trace);
            Assert.That(report.Status, Is.EqualTo(CircuitExecutionStatus.Executed));
            Assert.That(report.Slots.Select(s => s.SlotIndex), Is.EqualTo(new[] { 2, 3 }));
            Assert.That(trace.Calls.Select(c => c.Step.RuneId), Is.EqualTo(new[] { "spray", "ignite" }));
            Assert.That(trace.Calls[0].Step.PrimaryItem.ItemId, Is.EqualTo("oil"));
            Assert.That(trace.Oil, Is.Zero);
        }

        [Test]
        public void MagazineHaulsThreeChargesAndStopsRestockingDuringRaid()
        {
            var world = Demo(magazine: true);
            Place(world, "warehouse", 1, "warehouse");
            Assert.That(world.Facilities.TryDepositItem("warehouse", "stone", 6), Is.True);
            Resident(world, Actor, 2);
            Assert.That(world.Residents.TrySetWorkPriority(Actor, ResidentWorkKinds.Hauling, 1), Is.True);
            var light = Enumerable.Repeat(100f, world.Grid.CellCount).ToArray();
            world.Exploration.UpdateIllumination(light, 1);
            world.Exploration.AllowInitialArea(Enumerable.Range(0, 24).Select(x => new CellCoord(x, 0)));
            int Shots() => world.DefenseTuning.Read("trap").BufferedShots;
            Assert.That(world.DefenseTuning.Read("trap").MagazineCapacity, Is.EqualTo(3));
            Assert.That(Shots(), Is.Zero);
            Until(world, () => world.Facilities.IncomingUnits("trap", "stone") > 0, 300);
            Assert.That(world.Facilities.RequestedStock("trap", "stone"), Is.EqualTo(3));
            Until(world, () => Shots() == 3, 400);
            Assert.That(Read(world, "warehouse").Inventory.Count("stone"), Is.EqualTo(3));
            Assert.That(world.DefenseTuning.TrySetArmed("trap", true, out var reason), Is.True, reason);
            Place(world, "dummy", 6);
            Assert.That(world.TryRegisterTrainingDummy("dummy"), Is.True);
            Invader(world, 23);
            Assert.That(world.Defense.RaidInProgress, Is.True);
            for (int left = 2; left >= 0; --left)
            {
                Assert.That(world.TryTriggerTrapManually("trap", out reason), Is.True, reason);
                Assert.That(Shots(), Is.EqualTo(left));
                Assert.That(Read(world, "trap").Inventory.Count("stone"), Is.EqualTo(left));
                Until(world, () => world.DefenseTuning.Read("trap").Cooldown <= 1e-10, 5);
            }
            Assert.That(world.TryTriggerTrapManually("trap", out reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(world.Defense.Shots, Is.EqualTo(3));
            for (int i = 0; i < 15; i++)
            {
                Tick(world);
                Assert.That(world.Facilities.IncomingUnits("trap", "stone"), Is.Zero);
            }
            Assert.That(world.Defense.RaidInProgress, Is.True);
            Assert.That(Read(world, "warehouse").Inventory.Available("stone"), Is.EqualTo(3));
            Assert.That(world.Facilities.IncomingUnits("trap", "stone"), Is.Zero);
            Assert.That(Shots(), Is.Zero);
        }

        [Test]
        public void WeaponSensorAcceptsWoundedAllyAndRejectsHostile()
        {
            var world = ArmedCarrier(out _);
            world.ConfigureRunes(Catalog(), grantStarterKit: false);
            Assert.That(world.Equipment.TryReloadWeapon(Actor, out var reason), Is.True, reason);
            Until(world, () => world.EquipmentQuery.TryReadWeapon(Actor, out var w) && w.Loaded > 0);
            Assert.That(world.EquipmentQuery.TryReadWeapon(Actor, out var weapon), Is.True);
            var host = new CircuitHostKey(CircuitHostKind.Weapon, weapon.Instance);
            Bind(world.RuneWorkshopCommands, host, Legend);
            Equip(world.RuneWorkshopCommands, host, 0, "friend-foe");
            Equip(world.RuneWorkshopCommands, host, 2, "explode");
            var enemy = EnterOpponent(world);
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor, new OrderTarget("tactics", enemy, "attack"),
                out reason), Is.False);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            Assert.That(world.Bodies.TryInjure(Other, "leg:left", 2), Is.True);
            double health = BodyHealth(world, Other);
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor, new OrderTarget("tactics", Other, "attack"),
                out reason), Is.True, reason);
            Until(world, () => BodyHealth(world, Other) > health);
            var outcomes = new List<WeaponOutcome>();
            world.EquipmentQuery.CollectWeaponOutcomes(0, outcomes);
            Assert.That(outcomes.Any(o => o.Instance == host.HostId && o.Engagement.Defender == Other &&
                o.Damage.Amount == 0), Is.True);
        }

        [Test]
        public void EmptyRuneStillAllowsARealWeaponHit()
        {
            var world = ArmedCarrier(out _);
            world.ConfigureRunes(Catalog(), grantStarterKit: false);
            Assert.That(world.Equipment.TryReloadWeapon(Actor, out var reason), Is.True, reason);
            Until(world, () => world.EquipmentQuery.TryReadWeapon(Actor, out var w) && w.Loaded > 0);
            Assert.That(world.EquipmentQuery.TryReadWeapon(Actor, out var weapon), Is.True);
            var host = new CircuitHostKey(CircuitHostKind.Weapon, weapon.Instance);
            Bind(world.RuneWorkshopCommands, host, "starter-weapon-2");
            Equip(world.RuneWorkshopCommands, host, 1, "launch", "stone");
            var enemy = EnterOpponent(world);
            double before = BodyHealth(world, enemy);
            var report = Fire(world, host, enemy);
            Assert.That(report.BaseHostActionPreserved, Is.True);
            Assert.That(report.Slots.Single().Status, Is.EqualTo(RuneSlotExecutionStatus.InsufficientMaterial));
            Assert.That(report.Slots.Single().Reason, Is.Not.Null.And.Not.Empty);
            Assert.That(BodyHealth(world, enemy), Is.EqualTo(before));
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor, new OrderTarget("tactics", enemy, "attack"),
                out reason), Is.True, reason);
            Until(world, () => BodyHealth(world, enemy) < before);
            var results = new List<WeaponOutcome>();
            world.EquipmentQuery.CollectWeaponOutcomes(0, results);
            Assert.That(results.Any(r => r.Kind == WeaponOutcomeKind.Hit && r.Instance == weapon.Instance &&
                r.Engagement.Defender == enemy && r.Damage.Amount > 0), Is.True);
            Assert.That(world.Construction.Workforce.TryReadWorker(Actor, out var worker), Is.True);
            Assert.That(worker.Bag.Count("stone"), Is.Zero);
            Assert.That(world.Residents.GetRecentActivity(Actor).Any(e => e.Description.Contains("재료 부족")), Is.True);
        }

        [Test]
        public void MixedShotRejectsBothStacksWhenOneIsMissing()
        {
            var world = Demo();
            var commands = world.RuneWorkshopCommands;
            Bind(commands, Trap, Legend);
            Equip(commands, Trap, 2, "double-mix");
            Equip(commands, Trap, 4, "launch", "stone", "water");
            Equip(commands, Trap, 3, "freeze");
            Assert.That(world.Facilities.TryDepositItem("trap", "stone", 1), Is.True);
            var enemy = Invader(world, 0);
            for (int i = 1; i <= 2; i++)
            {
                var slots = Fire(world, Trap, enemy, i).Slots;
                Assert.That(slots[0].Status, Is.EqualTo(RuneSlotExecutionStatus.InsufficientMaterial));
                Assert.That(slots[0].Reason, Is.Not.Null.And.Not.Empty);
                Assert.That(slots[1].Status, Is.EqualTo(RuneSlotExecutionStatus.Executed));
                var stock = Read(world, "trap").Inventory;
                Assert.That(stock.Count("stone"), Is.EqualTo(1));
                Assert.That(stock.Available("stone"), Is.EqualTo(1));
                Assert.That(stock.Count("water"), Is.Zero);
            }
        }

        [TestCase("freeze", "ignite", "#combat-freeze", TestName = "ThermalFractureConsumesFreeze")]
        [TestCase("freeze", "shock", "#combat-freeze", TestName = "ConductionConsumesFreeze")]
        [TestCase("corrosion", "freeze", "#combat-corrosion", TestName = "ShatterConsumesCorrosion")]
        public void ForkTriggersOneCombatReaction(string first, string second, string consumed)
        {
            var world = Demo();
            var commands = world.RuneWorkshopCommands;
            Resident(world, Actor, 4);
            const string enemy = Actor;
            Bind(commands, Trap, Fork);
            if (first == "corrosion")
            {
                Assert.That(world.Facilities.TryDepositItem("trap", "poison-mushroom", 1), Is.True);
                Equip(commands, Trap, 2, "spray", "poison-mushroom");
            }
            else Equip(commands, Trap, 2, first);
            Equip(commands, Trap, 3, second);
            double before = BodyHealth(world, enemy);
            var result = Fire(world, Trap, enemy);
            Assert.That(result.Slots.Select(s => s.Status), Is.EqualTo(new[]
                { RuneSlotExecutionStatus.Executed, RuneSlotExecutionStatus.Executed }));
            Assert.That(result.Slots.Select(s => s.Invocations), Is.EqualTo(new[] { 1, 1 }));
            Assert.That(world.Bodies.ReadCombatStatus(enemy, consumed), Is.Zero);
            if (second == "shock") Assert.That(world.Bodies.ReadCombatStatus(enemy, "#combat-stun"), Is.Positive);
            var after = BodyHealth(world, enemy);
            Assert.That(after, Is.LessThan(before));
            Assert.That(world.TryTriggerRuneHost(new CircuitTriggerContext(Trap, enemy, 5, 0, 1), out var duplicate), Is.False);
            Assert.That(duplicate.Status, Is.EqualTo(CircuitExecutionStatus.DuplicateEvent));
            Assert.That(BodyHealth(world, enemy), Is.EqualTo(after));
        }

        [Test]
        public void BioSiphonFundsNonlethalShotAndAbsorptionConsumesStatus()
        {
            var world = Demo();
            Resident(world, Actor, 2);
            var enemy = Invader(world, 0);
            var commands = world.RuneWorkshopCommands;
            Bind(commands, Hit, Line);
            Equip(commands, Hit, 1, "bio-siphon");
            Equip(commands, Hit, 2, "nonlethal-stun");
            Equip(commands, Hit, 3, "launch", "stone");
            double health = BodyHealth(world, Actor);
            Assert.That(Fire(world, Hit, enemy).Slots.Single().Status, Is.EqualTo(RuneSlotExecutionStatus.Executed));
            Assert.That(BodyHealth(world, Actor), Is.EqualTo(health - 1).Within(1e-6));
            Assert.That(world.Bodies.ReadCombatStatus(Actor, "#combat-fear"), Is.EqualTo(1));
            Assert.That(world.Bodies.TryReadCombatVitals(enemy, out var vitals), Is.True);
            Assert.That(vitals.Consciousness, Is.Zero);
            Assert.That(world.Bodies.IsWeaponDamageExhausted(enemy), Is.False);
            Bind(commands, Trap, Legend);
            Equip(commands, Trap, 2, "absorb-convert");
            Equip(commands, Trap, 4, "freeze");
            Assert.That(Fire(world, Trap, Actor, 2).Slots[1].Status, Is.EqualTo(RuneSlotExecutionStatus.Executed));
            Assert.That(world.Bodies.ReadCombatStatus(Actor, "#combat-fear"), Is.Zero);
            Assert.That(world.Bodies.ReadCombatStatus(Actor, "#combat-freeze"), Is.EqualTo(2));
        }

        [Test]
        public void ManualDummyStrikeDamagesOnlyTheDummyWithoutARaid()
        {
            var world = Demo();
            Enclose(world);
            Place(world, "dummy", 6);
            Assert.That(world.TryRegisterTrainingDummy("dummy"), Is.True);
            Assert.That(world.Rooms.AreInSameRoom(new CellCoord(5, 0), new CellCoord(6, 0)), Is.True);
            Bind(world.RuneWorkshopCommands, Trap, Fork);
            Equip(world.RuneWorkshopCommands, Trap, 2, "explode");
            Assert.That(world.DefenseTuning.TrySetArmed("trap", true, out var reason), Is.True, reason);
            double before = Read(world, "dummy").Durability;
            Assert.That(world.TryTriggerTrapManually("trap", out reason), Is.True, reason);
            Assert.That(world.Defense.Shots, Is.EqualTo(1));
            Assert.That(Read(world, "dummy").Durability, Is.EqualTo(before - 1));
            Assert.That(world.Defense.RaidInProgress, Is.False);
        }

        [Test]
        public void RelayGraphRejectsCyclesAndFourthHopWithoutRebinding()
        {
            var ledger = new RuneWorkshopLedger(Catalog());
            var hosts = "ABCDE".Select(c => new CircuitHostKey(CircuitHostKind.Trap, c.ToString())).ToArray();
            foreach (var host in hosts)
            {
                Bind(ledger, host, Fork);
                Equip(ledger, host, 3, "relay");
            }
            Assert.That(ledger.Catalog.EngravingPolicy.MaxRelayHops, Is.EqualTo(3));
            for (int i = 0; i < 3; i++)
                Assert.That(ledger.TrySetRelayTarget(hosts[i], hosts[i + 1], out var reason), Is.True, reason);
            long revision = ledger.Revision;
            foreach (var (from, to) in new[] { (0, 0), (1, 0), (3, 4) })
            {
                Assert.That(ledger.TrySetRelayTarget(hosts[from], hosts[to], out var reason), Is.False);
                Assert.That(reason, Is.Not.Null.And.Not.Empty);
                Assert.That(ledger.Revision, Is.EqualTo(revision));
            }
            for (int i = 0; i < 3; i++) Assert.That(ledger.HostBindings[hosts[i]].RelayTargetHost, Is.EqualTo(hosts[i + 1]));
            Assert.That(ledger.HostBindings[hosts[3]].RelayTargetHost, Is.Null);
        }

        [Test]
        public void RelayForwardsOneSignalWithoutModifiers()
        {
            var ledger = new RuneWorkshopLedger(Catalog());
            var next = new CircuitHostKey(CircuitHostKind.Trap, "next");
            Bind(ledger, Trap, Line);
            Equip(ledger, Trap, 1, "friend-foe");
            Equip(ledger, Trap, 2, "unstable-amplify");
            Equip(ledger, Trap, 3, "relay");
            Bind(ledger, next, Fork);
            Equip(ledger, next, 2, "explode");
            Assert.That(ledger.TrySetRelayTarget(Trap, next, out var reason), Is.True, reason);
            var trace = new Trace();
            var engine = new CircuitExecutionEngine(ledger);
            var result = engine.Trigger(new CircuitTriggerContext(Trap, "target", 9, 7, 42, RuneDamageSource.Friendly, 1), trace);
            Assert.That(result.Slots.Count(s => s.Status == RuneSlotExecutionStatus.RelayForwarded), Is.EqualTo(1));
            var signal = trace.Signals.Single();
            Assert.That(signal.Host, Is.EqualTo(next));
            Assert.That(signal.PrimaryTargetId, Is.EqualTo("target"));
            Assert.That((signal.OriginX, signal.OriginY, signal.CauseEventId, signal.RelayHopDepth), Is.EqualTo((9, 7, 42L, 2)));
            Assert.That(signal.DamageSource, Is.EqualTo(RuneDamageSource.Environment));
            var call = trace.Calls.Single();
            Assert.That(call.Context, Is.EqualTo(signal));
            Assert.That(call.Step.ExcludeAlliesAndCaptives, Is.False);
            Assert.That(call.Step.PowerMultiplier, Is.EqualTo(1));
            Assert.That(ledger.HostBindings[Trap].CompiledCircuit.TotalInstabilityChance, Is.Positive);
            Assert.That(ledger.HostBindings[Trap].CompiledCircuit.Steps.Single().ExcludeAlliesAndCaptives, Is.True);
            Assert.That(ledger.HostBindings[next].CompiledCircuit.TotalInstabilityChance, Is.Zero);
            Assert.That(engine.Trigger(signal, trace).Status, Is.EqualTo(CircuitExecutionStatus.DuplicateEvent));
        }

        [Test]
        public void TrapRelayActivatesReceiverOnceAndItsSensorSelectsAllies()
        {
            var world = Demo();
            var receiver = new CircuitHostKey(CircuitHostKind.Trap, "receiver");
            Place(world, receiver.HostId, 6);
            Resident(world, Actor, 4);
            var commands = world.RuneWorkshopCommands;
            Bind(commands, Trap, Fork);
            Equip(commands, Trap, 2, "relay");
            Bind(commands, receiver, Fork);
            Equip(commands, receiver, 0, "friend-foe");
            Equip(commands, receiver, 2, "freeze");
            Assert.That(commands.TrySetRelayTarget(Trap, receiver, out var reason), Is.True, reason);
            Assert.That(world.DefenseTuning.TrySetArmed("trap", true, out reason), Is.True, reason);
            Assert.That(world.DefenseTuning.TrySetArmed(receiver.HostId, true, out reason), Is.True, reason);
            Assert.That(world.TryTriggerTrapManually("trap", out reason), Is.True, reason);
            Assert.That(world.Defense.Shots, Is.EqualTo(2));
            Assert.That(world.Bodies.ReadCombatStatus(Actor, "#combat-freeze"), Is.EqualTo(1));
            Until(world, () => world.Defense.Shots > 2, 5);
            Assert.That(world.Defense.Shots, Is.EqualTo(3));
            Assert.That(world.Bodies.ReadCombatStatus(Actor, "#combat-freeze"), Is.GreaterThan(1));
        }

        [Test]
        public void OnHitBlocksFriendlyBacklashDuplicatesAndCooldown()
        {
            var ledger = new RuneWorkshopLedger(Catalog());
            Bind(ledger, Hit, "starter-resident-1");
            Equip(ledger, Hit, 1, "freeze");
            var trace = new Trace();
            var engine = new CircuitExecutionEngine(ledger);
            CircuitExecutionStatus Trigger(long cause, RuneDamageSource source = RuneDamageSource.Hostile) =>
                engine.Trigger(new CircuitTriggerContext(Hit, Other, 0, 0, cause, source), trace).Status;
            Assert.That(Trigger(1, RuneDamageSource.Friendly), Is.EqualTo(CircuitExecutionStatus.BlockedFriendlyOrBacklashLoop));
            Assert.That(Trigger(1, RuneDamageSource.Backlash), Is.EqualTo(CircuitExecutionStatus.BlockedFriendlyOrBacklashLoop));
            Assert.That(Trigger(1), Is.EqualTo(CircuitExecutionStatus.Executed));
            Assert.That(Trigger(2), Is.EqualTo(CircuitExecutionStatus.Cooldown));
            engine.AdvanceTime(ledger.Catalog.EngravingPolicy.DefaultOnHitCooldownSeconds, trace);
            Assert.That(Trigger(1), Is.EqualTo(CircuitExecutionStatus.DuplicateEvent));
            Assert.That(Trigger(2), Is.EqualTo(CircuitExecutionStatus.Executed));
            Assert.That(trace.Calls.Count, Is.EqualTo(2));
        }

        [Test]
        public void BacklashDamagesFacilityOrResidentAndLogsOnce()
        {
            var world = Demo(seed: 0);
            Resident(world, Actor, 3);
            foreach (var host in new[] { Trap, Hit })
            {
                Bind(world.RuneWorkshopCommands, host, Legend);
                Equip(world.RuneWorkshopCommands, host, 2, "unstable-amplify");
                Equip(world.RuneWorkshopCommands, host, 4, "freeze");
            }
            double before = Read(world, "trap").Durability;
            Assert.That(Fire(world, Trap, Actor).Status, Is.EqualTo(CircuitExecutionStatus.Overloaded));
            Assert.That(Read(world, "trap").Durability, Is.EqualTo(before - 1));
            Assert.That(world.Bodies.ReadCombatStatus(Actor, "#combat-freeze"), Is.Zero);
            Assert.That(Fire(world, Hit, Actor, 2).Status, Is.EqualTo(CircuitExecutionStatus.Overloaded));
            Assert.That(world.Bodies.ReadCombatStatus(Actor, "#combat-freeze"), Is.EqualTo(1));
            int Count() => world.Residents.GetRecentActivity(Actor).Count(e => e.Description.Contains("역류"));
            Assert.That(Count(), Is.EqualTo(1));
            Assert.That(world.TryTriggerRuneHost(new CircuitTriggerContext(Hit, Actor, 5, 0, 2), out var retry), Is.False);
            Assert.That(retry.Status, Is.EqualTo(CircuitExecutionStatus.DuplicateEvent));
            Assert.That(Count(), Is.EqualTo(1));
            world = Restore(world);
            Assert.That(Count(), Is.EqualTo(1));
            Assert.That(Read(world, "trap").Durability, Is.EqualTo(before - 1));
        }

        private static GridWorld Workshop(uint seed, double tagBonus = 2)
        {
            var world = EquipmentWorldTests.Create();
            var catalyst = new RuneCatalystPolicy(mineralItemId: "wood", mineralUnits: 1,
                tagMatchWeightBonus: tagBonus, legendaryBaseChance: 0);
            world.ConfigureRunes(Catalog(new RuneEngravingPolicy(catalyst, reengraveCost: 1, corruptCost: 1)), seed, false);
            return world;
        }

        [Test]
        public void CatalystWeightsTheRollAndCommitsAllCostsTogether()
        {
            string Transmute(double bonus)
            {
                var world = Workshop(1, bonus);
                var commands = world.RuneWorkshopCommands;
                var q = world.RuneWorkshopQueries;
                var inputs = new[] { "launch", "launch", "launch" };
                var tags = q.Catalog.Materials["stone"].Tags;
                Assert.That(commands.TryGrantRune("launch", 3, out var reason), Is.True, reason);
                Assert.That(world.Facilities.TryDepositItem(EquipmentWorldTests.Storage, "wood", 1), Is.True);
                long revision = q.Revision;
                Assert.That(commands.TryTransmuteCatalyst(inputs, "stone", tags, 3, out _, out reason), Is.False);
                Assert.That(reason, Is.Not.Empty);
                Assert.That(world.ReadAvailableWarehouseItemStock("wood"), Is.EqualTo(1));
                Assert.That(world.Facilities.TryDepositItem(EquipmentWorldTests.Storage, "stone", 1), Is.True);
                Assert.That(commands.TryTransmuteCatalyst(inputs, "stone", tags, 2, out _, out reason), Is.False);
                Assert.That(q.Revision, Is.EqualTo(revision));
                Assert.That(q.GetRuneCount("launch"), Is.EqualTo(3));
                Assert.That(commands.TryTransmuteCatalyst(inputs, "stone", tags, 3, out var result, out reason), Is.True, reason);
                Assert.That(q.GetRuneCount(result), Is.EqualTo(1));
                Assert.That(q.GetRuneCount("launch"), Is.Zero);
                Assert.That(world.ReadAvailableWarehouseItemStock("wood"), Is.Zero);
                Assert.That(world.ReadAvailableWarehouseItemStock("stone"), Is.Zero);
                return result;
            }
            Assert.That(Transmute(0), Is.Not.EqualTo("shockwave"));
            Assert.That(Transmute(100), Is.EqualTo("shockwave"));
        }

        [TestCase(0, RuneReengraveOutcome.ExtraSlot)]
        [TestCase(10, RuneReengraveOutcome.CrackedSlot)]
        [TestCase(1, RuneReengraveOutcome.Rerolled)]
        public void FreeAndPaidReengravingKeepEquippedRunes(int seed, RuneReengraveOutcome expected)
        {
            var world = Workshop((uint)seed);
            var commands = world.RuneWorkshopCommands;
            var q = world.RuneWorkshopQueries;
            Bind(commands, Hit, Line);
            Equip(commands, Hit, 1, "freeze");
            Assert.That(commands.TryGrantCharges(1, 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem(EquipmentWorldTests.Storage, "wood", 1), Is.True);
            Assert.That(commands.TryReengravePattern(Actor, 2, true, out _, out reason), Is.False);
            Assert.That(q.FreeReengraveCharges, Is.EqualTo(1));
            Assert.That(commands.TryReengravePattern(Actor, 3, true, out var outcome, out reason), Is.True, reason);
            Assert.That(outcome, Is.EqualTo(expected));
            var pattern = q.PatternInstances[Actor];
            Assert.That(pattern.ExtraSlots, Is.EqualTo(expected == RuneReengraveOutcome.ExtraSlot ? 1 : 0));
            Assert.That(pattern.CrackedSlotIndices.Count, Is.EqualTo(expected == RuneReengraveOutcome.CrackedSlot ? 1 : 0));
            Assert.That(q.FreeReengraveCharges, Is.Zero);
            Assert.That(world.ReadAvailableWarehouseItemStock("wood"), Is.EqualTo(1));
            Assert.That(commands.TryReengravePattern(Actor, 3, false, out _, out reason), Is.True, reason);
            Assert.That(world.ReadAvailableWarehouseItemStock("wood"), Is.Zero);
            Assert.That(q.PatternInstances[Actor].RerollCount, Is.EqualTo(2));
            Assert.That(q.HostBindings[Hit].SlotRunes[1], Is.EqualTo("freeze"));
            Assert.That(q.HostBindings[Hit].CompiledCircuit.Steps.Single().RuneId, Is.EqualTo("freeze"));
            Assert.That(q.GetRuneCount("freeze"), Is.Zero);
        }

        [TestCase(4, RuneCorruptionOutcome.CorruptedBonus)]
        [TestCase(1, RuneCorruptionOutcome.CursedLocked)]
        [TestCase(6, RuneCorruptionOutcome.Shattered)]
        public void ForbiddenEngravingCommitsAndLogsOnlyOnce(int seed, RuneCorruptionOutcome expected)
        {
            var world = Workshop((uint)seed);
            var commands = world.RuneWorkshopCommands;
            var q = world.RuneWorkshopQueries;
            Bind(commands, Hit, Legend);
            Equip(commands, Hit, 2, "freeze");
            Assert.That(commands.TryGrantCharges(1, 2, out var reason), Is.True, reason);
            int Count() => world.Residents.GetRecentActivity(Actor).Count(e => e.Description.Contains("금기 각인"));
            Assert.That(commands.TryCorruptEngraving(Actor, 2, true, out _, out reason), Is.False);
            Assert.That(Count(), Is.Zero);
            Assert.That(commands.TryCorruptEngraving(Actor, 3, true, out var result, out reason), Is.True, reason);
            Assert.That(result, Is.EqualTo(expected));
            long revision = q.Revision;
            Assert.That(commands.TryCorruptEngraving(Actor, 3, true, out _, out reason), Is.False);
            Assert.That(q.FreeCorruptCharges, Is.EqualTo(1));
            if (result == RuneCorruptionOutcome.Shattered)
            {
                Assert.That(q.PatternInstances.ContainsKey(Actor), Is.False);
                Assert.That(q.HostBindings.ContainsKey(Hit), Is.False);
                Assert.That(q.GetRuneCount("freeze"), Is.EqualTo(1));
            }
            else if (result == RuneCorruptionOutcome.CursedLocked)
            {
                Assert.That(q.PatternInstances[Actor].IsLocked, Is.True);
                Assert.That(commands.TryMoveTrigger(Actor, 0, out reason), Is.False);
                Assert.That(commands.TryUnequipRune(Hit, 2, out reason), Is.False);
                Assert.That(commands.TryReengravePattern(Actor, 3, true, out _, out reason), Is.False);
            }
            else Assert.That(q.PatternInstances[Actor].CorruptionBonusKind, Is.Not.EqualTo(CorruptionBonusKind.None));
            Assert.That(q.Revision, Is.EqualTo(revision));
            Assert.That(Count(), Is.EqualTo(1));
            world = Restore(world);
            Assert.That(Count(), Is.EqualTo(1));
            Assert.That(world.RuneWorkshopQueries.PatternInstances.ContainsKey(Actor), Is.EqualTo(result != RuneCorruptionOutcome.Shattered));
            if (result != RuneCorruptionOutcome.Shattered)
            {
                var restored = world.RuneWorkshopQueries.PatternInstances[Actor];
                Assert.That(restored.CorruptionState, Is.EqualTo(q.PatternInstances[Actor].CorruptionState));
                Assert.That(restored.CorruptionBonusKind, Is.EqualTo(q.PatternInstances[Actor].CorruptionBonusKind));
            }
        }

        [Test]
        public void Version126RecompilesLockedMixedCircuitAndResumesAccumulation()
        {
            var world = Demo(seed: 10);
            Resident(world, Actor, 3);
            var commands = world.RuneWorkshopCommands;
            Bind(commands, Trap, Legend);
            Bind(commands, Hit, "starter-resident-1");
            Equip(commands, Hit, 1, "freeze");
            Assert.That(commands.TryMoveTrigger("trap", 0, out var reason), Is.True, reason);
            Equip(commands, Trap, 1, "accumulate-compress");
            Equip(commands, Trap, 2, "double-mix");
            Equip(commands, Trap, 4, "launch", "stone", "water");
            Equip(commands, Trap, 6, "relay");
            Assert.That(commands.TrySetRelayTarget(Trap, Hit, out reason), Is.True, reason);
            Assert.That(commands.TryGrantCharges(1, 1, out reason), Is.True, reason);
            Assert.That(commands.TryGrantRune("shock", 5, out reason), Is.True, reason);
            Assert.That(commands.TryReengravePattern("trap", 3, true, out var roll, out reason), Is.True, reason);
            Assert.That(roll, Is.EqualTo(RuneReengraveOutcome.CrackedSlot));
            Assert.That(commands.TryCorruptEngraving("trap", 3, true, out var curse, out reason), Is.True, reason);
            Assert.That(curse, Is.EqualTo(RuneCorruptionOutcome.CursedLocked));
            Assert.That(world.Facilities.TryDepositItem("trap", "stone", 1), Is.True);
            Assert.That(world.Facilities.TryDepositItem("trap", "water", 1), Is.True);
            Assert.That(Fire(world, Trap, Actor).Status, Is.EqualTo(CircuitExecutionStatus.Accumulating));
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(save.version, Is.EqualTo(126));
            Assert.That(save.hasRunes, Is.True);
            var restored = Restore(world, JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(save)));
            var q = restored.RuneWorkshopQueries;
            var pattern = q.PatternInstances["trap"];
            Assert.That(pattern.TriggerSlotIndex, Is.Zero);
            Assert.That(pattern.RerollCount, Is.EqualTo(1));
            Assert.That(pattern.CrackedSlotIndices, Is.EqualTo(world.RuneWorkshopQueries.PatternInstances["trap"].CrackedSlotIndices));
            Assert.That(pattern.IsLocked, Is.True);
            Assert.That(q.GetRuneCount("shock"), Is.EqualTo(5));
            var binding = q.HostBindings[Trap];
            Assert.That(binding.CompiledCircuit, Is.Not.SameAs(world.RuneWorkshopQueries.HostBindings[Trap].CompiledCircuit));
            Assert.That(binding.AccumulationCount, Is.EqualTo(1));
            Assert.That(binding.RelayTargetHost, Is.EqualTo(Hit));
            Assert.That(binding.SlotPrimaryItemIds[4], Is.EqualTo("stone"));
            Assert.That(binding.SlotSecondaryItemIds[4], Is.EqualTo("water"));
            foreach (var candidate in new[] { world, restored })
            {
                Assert.That(Fire(candidate, Trap, Actor, 2).Status, Is.EqualTo(CircuitExecutionStatus.Accumulating));
                var slots = Fire(candidate, Trap, Actor, 3).Slots;
                Assert.That(slots.Select(s => s.Status), Is.EqualTo(new[] { RuneSlotExecutionStatus.Executed,
                    RuneSlotExecutionStatus.Executed, RuneSlotExecutionStatus.RelayForwarded }));
                Assert.That(Read(candidate, "trap").Inventory.Count("stone"), Is.Zero);
                Assert.That(Read(candidate, "trap").Inventory.Count("water"), Is.Zero);
                Assert.That(candidate.Bodies.ReadCombatStatus(Actor, "#combat-freeze"), Is.EqualTo(1));
                Assert.That(candidate.RuneWorkshopQueries.HostBindings[Trap].AccumulationCount, Is.Zero);
            }
        }

        [Test]
        public void Legacy125RestoresWithoutRuneData()
        {
            var world = EquipmentWorldTests.Create();
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            save.version = 125;
            save.hasRunes = false;
            save.runes = null;
            world.ConfigureRunes(Catalog());
            var restored = Restore(world, save);
            Assert.That(restored.Residents.TryRead(Actor, out _), Is.True);
            Assert.That(restored.RuneWorkshopQueries.HostBindings, Is.Empty);
            Assert.That(world.RuneWorkshopQueries.GetRuneCount("launch"), Is.EqualTo(1));
        }

        [TestCase("unknown")]
        [TestCase("slot")]
        [TestCase("cycle")]
        public void MalformedCheckpointPreservesLiveWorldAndLedger(string fault)
        {
            var world = Workshop(1);
            var commands = world.RuneWorkshopCommands;
            var other = new CircuitHostKey(CircuitHostKind.Character, Other, CharacterTriggerSlot.OnHit);
            foreach (var host in new[] { Hit, other })
            {
                Bind(commands, host, Legend);
                Equip(commands, host, 4, "relay");
            }
            Assert.That(commands.TrySetRelayTarget(Hit, other, out var reason), Is.True, reason);
            Assert.That(commands.TryGrantRune("freeze", 2, out reason), Is.True, reason);
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            var q = world.RuneWorkshopQueries;
            long revision = q.Revision;
            var ledger = new RuneWorkshopLedger(q.Catalog);
            ledger.Restore(save.runes);
            long before = ledger.Revision;
            save.runes.OwnedRunes.Single(x => x.RuneId == "freeze").Count = 40;
            if (fault == "unknown") save.runes.Hosts[0].Slots[0].RuneId = "unknown";
            if (fault == "slot") save.runes.Hosts[0].Slots[0].SlotIndex = 999;
            if (fault == "cycle") save.runes.Relays.Add(new SavedRelayLink
            {
                SourceKind = other.Kind, SourceHostId = Other, SourceTriggerSlot = other.TriggerSlot,
                TargetKind = Hit.Kind, TargetHostId = Actor, TargetTriggerSlot = Hit.TriggerSlot
            });
            Assert.Throws<InvalidOperationException>(() => ledger.Restore(save.runes));
            Assert.That(ledger.Revision, Is.EqualTo(before));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var rejected, out reason), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            Assert.That(q.Revision, Is.EqualTo(revision));
            Assert.That(world.Residents.TryRead(Actor, out _), Is.True);
            foreach (var owner in new IRuneWorkshopQueries[] { ledger, q })
            {
                Assert.That(owner.GetRuneCount("freeze"), Is.EqualTo(2));
                Assert.That(owner.HostBindings[Hit].RelayTargetHost, Is.EqualTo(other));
                Assert.That(owner.HostBindings[other].RelayTargetHost, Is.Null);
            }
        }

        [Test]
        public void PreviewPredictsStepsReactionAndBacklashWithoutWriting()
        {
            var world = Workshop(1);
            var commands = world.RuneWorkshopCommands;
            var q = world.RuneWorkshopQueries;
            Bind(commands, Hit, Legend);
            Equip(commands, Hit, 2, "unstable-amplify");
            Equip(commands, Hit, 4, "freeze");
            Equip(commands, Hit, 5, "ignite");
            Equip(commands, Hit, 6, "launch", "stone");
            Assert.That(world.Facilities.TryDepositItem(EquipmentWorldTests.Storage, "stone", 3), Is.True);
            long revision = q.Revision;
            double health = BodyHealth(world, Actor);
            var result = RunePreviewSimulator.Simulate(q.HostBindings[Hit].CompiledCircuit, q.Catalog);
            Assert.That(result.Steps.Select(s => s.StepOrder), Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(result.Steps.Select(s => s.RuneId), Is.EqualTo(new[] { "freeze", "ignite", "launch" }));
            Assert.That(result.Steps[1].TriggeredReactions, Does.Contain("열충격"));
            Assert.That(result.EstimatedOverloadBacklashSummary, Does.Contain("#combat-freeze"));
            Assert.That(result.InstabilityPercent, Is.EqualTo(25));
            Assert.That(result.TotalMaterialUnits, Is.EqualTo(1));
            Assert.That(q.Revision, Is.EqualTo(revision));
            Assert.That(world.ReadAvailableWarehouseItemStock("stone"), Is.EqualTo(3));
            Assert.That(BodyHealth(world, Actor), Is.EqualTo(health));
        }

        [Test]
        public void DelayReleasesExactlyOnceAtTheDeadline()
        {
            var ledger = new RuneWorkshopLedger(Catalog());
            Bind(ledger, Trap, Fork);
            Equip(ledger, Trap, 0, "delay");
            Equip(ledger, Trap, 2, "ignite");
            var trace = new Trace();
            var engine = new CircuitExecutionEngine(ledger);
            var context = new CircuitTriggerContext(Trap, Actor, 5, 0, 1);
            Assert.That(engine.Trigger(context, trace).Status, Is.EqualTo(CircuitExecutionStatus.Scheduled));
            double half = ledger.Catalog.Runes["delay"].DelaySeconds / 2;
            engine.AdvanceTime(half, trace);
            Assert.That(trace.Calls, Is.Empty);
            Assert.That(engine.AdvanceTime(half, trace).Slots.Single().Status, Is.EqualTo(RuneSlotExecutionStatus.Executed));
            engine.AdvanceTime(1, trace);
            Assert.That(trace.Calls.Single().Step.RuneId, Is.EqualTo("ignite"));
        }

        [Test]
        public void QuestRewardGrantsRunePatternAndChargesOnlyOnce()
        {
            var reward = Asset<QuestRuneRewardSO>(r =>
            {
                r.FindProperty("key").stringValue = "workshop";
                r.FindProperty("label").stringValue = "공방 보상";
                r.FindProperty("rune").objectReferenceValue = Asset<RuneDefinitionSO>(a => a.FindProperty("id").stringValue = "freeze");
                r.FindProperty("count").intValue = 2;
                r.FindProperty("pattern").objectReferenceValue = Asset<CircuitPatternSO>(a => a.FindProperty("id").stringValue = Fork);
                r.FindProperty("reengraveCharges").intValue = 3;
                r.FindProperty("corruptCharges").intValue = 1;
            });
            var objective = Asset<HoldConditionObjectiveSO>(o =>
            {
                o.FindProperty("key").stringValue = "resident";
                o.FindProperty("label").stringValue = "주민 유지";
                o.FindProperty("required").doubleValue = 1;
                o.FindProperty("condition").objectReferenceValue = Asset<QuestResidentConditionSO>();
            });
            var quest = Asset<QuestDefinitionSO>(q =>
            {
                q.FindProperty("id").stringValue = "quest:workshop";
                q.FindProperty("title").stringValue = "공방";
                var stages = q.FindProperty("stages");
                stages.arraySize = 1;
                var stage = stages.GetArrayElementAtIndex(0);
                stage.FindPropertyRelative("key").stringValue = "stage";
                Refs(stage.FindPropertyRelative("objectives"), objective);
                Refs(q.FindProperty("rewards"), reward);
            });
            var world = Demo(quests: Asset<QuestCatalogSO>(q => Refs(q.FindProperty("quests"), quest)));
            Resident(world, Actor, 2);
            Assert.That(world.TryOfferQuest("quest:workshop", Actor, "", out var reason), Is.True, reason);
            Assert.That(world.QuestCommands.TryAccept("quest:1", out reason), Is.True, reason);
            for (int i = 0; i < 12; i++) Tick(world);
            Assert.That(world.QuestCommands.TryClaimRewards("quest:1", out reason), Is.True, reason);
            world = Restore(world);
            Assert.That(world.QuestCommands.TryClaimRewards("quest:1", out _), Is.False);
            var ledger = world.RuneWorkshopQueries;
            Assert.That(ledger.GetRuneCount("freeze"), Is.EqualTo(2));
            Assert.That(ledger.PatternInstances.Values.Single().PatternId, Is.EqualTo(Fork));
            Assert.That(ledger.FreeReengraveCharges, Is.EqualTo(3));
            Assert.That(ledger.FreeCorruptCharges, Is.EqualTo(1));
        }

        [Test]
        public void RuinDiscoveryPaysOnlyOnFirstObservation()
        {
            var world = Demo();
            var anchor = new CellCoord(22, 4);
            var table = new RuneDropTableDefinition(new[] { new RuneDropEntry(RuneDropKind.Rune, "shock", 2) });
            world.Exploration.BindRuin(anchor, table, 23);
            var lit = Enumerable.Repeat(100f, world.Grid.CellCount).ToArray();
            world.Exploration.UpdateIllumination(lit, 1);
            Assert.That(world.RuneWorkshopQueries.GetRuneCount("shock"), Is.EqualTo(2));
            world.Exploration.UpdateIllumination(new float[lit.Length], 1);
            world.Exploration.UpdateIllumination(lit, 1);
            Assert.That(world.RuneWorkshopQueries.GetRuneCount("shock"), Is.EqualTo(2));
            world = Restore(world);
            world.Exploration.UpdateIllumination(lit, 1);
            Assert.That(world.RuneWorkshopQueries.GetRuneCount("shock"), Is.EqualTo(2));
        }

        [Test]
        public void FarmingSiteBanksStagedDropOnlyAfterReturningHome()
        {
            var world = ExpeditionContractTests.CreateWorld();
            world.ConfigureRunes(Catalog(), grantStarterKit: false);
            var map = world.Campaign;
            var table = new RuneDropTableDefinition(new[] { new RuneDropEntry(RuneDropKind.Pattern, Fork) });
            const string fort = ExpeditionContractTests.Fort;
            map.BindFarmingSite(fort, table, floorDepth: 2, stageRewards: true);
            var scouts = ExpeditionContractTests.ScoutCompany;
            Assert.That(map.TryDepart(fort, scouts, ExpeditionMode.Direct, out var reason), Is.True, reason);
            Until(world, () => map.Phase == ExpeditionPhase.Siege);
            Assert.That(map.TryDeploy(ExpeditionContractTests.Upper, scouts, ExpeditionOrder.OpenGateQuietly, out reason), Is.True, reason);
            Until(world, () => map.IsGateOpen(fort));
            Assert.That(map.TryWithdraw(out reason), Is.True, reason);
            Until(world, () => map.Phase == ExpeditionPhase.Home);

            var team = scouts.Concat(ExpeditionContractTests.AssaultCompany).ToArray();
            var melee = world.EquipmentQuery.Definitions.FirstOrDefault(d =>
                d.Features.Any(f => f.Weapon != null && f.Weapon.Verbs.Any(v => v.Kind == WeaponAttackKind.Melee)));
            var armor = world.EquipmentQuery.Definitions.FirstOrDefault(d =>
                d.Features.Any(f => f.Defense(BodyDamageKind.Slash) > 0) && d.Features.All(f => f.Weapon == null && f.ProjectileShield == null));
            foreach (string member in team)
            {
                if (melee != null) Assert.That(world.TryGrantStartingEquipmentForSetup(member, new[] { melee.Item }), Is.True, member);
                if (armor != null) world.TryGrantStartingEquipmentForSetup(member, new[] { armor.Item });
            }
            Assert.That(map.TryDepart(fort, team, ExpeditionMode.Automatic, out reason), Is.True, reason);
            Until(world, () => map.Phase == ExpeditionPhase.Siege, 3600);
            for (int step = 0; step < 3600 && map.Phase == ExpeditionPhase.Siege; step++) Tick(world);
            Assert.That(map.IsCaptured(fort), Is.True,
                $"phase={map.Phase} obj={map.ObjectiveProgress:0.##} lastCap={map.LastCaptured} logs={string.Join(" || ", team.Select(id => id + ":" + string.Join(";", world.Residents.GetRecentActivity(id).Select(a => a.Description))))}");
            Assert.That(map.PendingRuneDropCount, Is.EqualTo(1));
            var pending = map.PendingRuneDropAt(0);
            Assert.That(pending.FloorDepth, Is.EqualTo(2));
            Assert.That(map.TryBankRuneDrops(out reason), Is.False);
            Assert.That(world.RuneWorkshopQueries.PatternInstances, Is.Empty);
            if (map.ReturnTransferSite != null)
            {
                Until(world, () => map.AwaitingTransfer);
                Assert.That(map.TryTransferHome(out reason), Is.True, reason);
            }
            Until(world, () => map.Phase == ExpeditionPhase.Home);
            Assert.That(map.TryBankRuneDrops(out reason), Is.True, reason);
            Assert.That(map.PendingRuneDropCount, Is.Zero);
            Assert.That(world.RuneWorkshopQueries.PatternInstances[pending.PatternInstanceId].PatternId, Is.EqualTo(Fork));
            world = Restore(world);
            Assert.That(world.Campaign.TryBankRuneDrops(out reason), Is.False);
            Assert.That(world.RuneWorkshopQueries.PatternInstances.Count, Is.EqualTo(1));
        }

        [Test]
        public void ChainExpandsNearbyTargetsRespectingFriendFoe_AndBounceRepeatsImpactsWithoutSiblingLeak()
        {
            var world = Demo();
            // Place 1 ally right next to trap, 3 nearby invaders within chain range, and 1 far invader out of range.
            Resident(world, Actor, 4);
            string SpawnInvader(int x)
            {
                int idx = world.Defense.ActiveCount;
                Assert.That(world.Defense.TryEnter("combat-invader:formation-0", new CellCoord(x, 0), new CellCoord(19, 0)), Is.True);
                return world.Defense.ReadInvader(idx).CharacterId;
            }
            string hostileA = SpawnInvader(5);
            string hostileB = SpawnInvader(6);
            string hostileC = SpawnInvader(7);
            string hostileFar = SpawnInvader(16);

            var commands = world.RuneWorkshopCommands;
            Bind(commands, Trap, Legend);
            // Move trigger to slot 0 so slot 1 (friend-foe) feeds Branch A (2:chain -> 4:freeze) and Branch B (3:bounce -> 6:explode).
            Assert.That(commands.TryMoveTrigger("trap", 0, out var reason), Is.True, reason);
            Equip(commands, Trap, 1, "friend-foe");
            Equip(commands, Trap, 2, "chain");
            Equip(commands, Trap, 4, "freeze");
            Equip(commands, Trap, 3, "bounce");
            Equip(commands, Trap, 6, "explode");

            var circuit = world.RuneWorkshopQueries.HostBindings[Trap].CompiledCircuit;
            Assert.That(circuit.ValidationError, Is.Null);
            var freezeStep = circuit.Steps.Single(s => s.RuneId == "freeze");
            var explodeStep = circuit.Steps.Single(s => s.RuneId == "explode");
            Assert.That(freezeStep.ChainTargets, Is.EqualTo(3));
            Assert.That(freezeStep.BounceCount, Is.EqualTo(0), "Bounce must not leak to sibling branch");
            Assert.That(explodeStep.BounceCount, Is.EqualTo(3));
            Assert.That(explodeStep.ChainTargets, Is.EqualTo(0), "Chain must not leak to sibling branch");

            double healthABefore = BodyHealth(world, hostileA);
            double healthBBefore = BodyHealth(world, hostileB);
            var report = Fire(world, Trap, hostileA, cause: 701);
            Assert.That(report.Status, Is.EqualTo(CircuitExecutionStatus.Executed));

            // Freeze chained to hostileA, hostileB, hostileC (1 hit each), skipped ally (Actor) and out-of-range hostileFar!
            Assert.That(world.Bodies.ReadCombatStatus(hostileA, "#combat-freeze"), Is.EqualTo(1));
            Assert.That(world.Bodies.ReadCombatStatus(hostileB, "#combat-freeze"), Is.EqualTo(1));
            Assert.That(world.Bodies.ReadCombatStatus(hostileC, "#combat-freeze"), Is.EqualTo(1));
            Assert.That(world.Bodies.ReadCombatStatus(Actor, "#combat-freeze"), Is.Zero);
            Assert.That(world.Bodies.ReadCombatStatus(hostileFar, "#combat-freeze"), Is.Zero);

            // Bounce executed 1 + 3 = 4 repeated explode impacts on primary target hostileA only (no chain leak)!
            var explodeResult = report.Slots.Single(s => s.SlotIndex == 6);
            Assert.That(explodeResult.Invocations, Is.EqualTo(4));
            Assert.That(BodyHealth(world, hostileA), Is.LessThan(healthABefore));
            Assert.That(BodyHealth(world, hostileB), Is.EqualTo(healthBBefore));

            // Verify Spray(oil) -> Ignite predicts the fuel deflagration synergy in workshop preview!
            var sprayTrap = new CircuitHostKey(CircuitHostKind.Trap, "spray-trap");
            Place(world, sprayTrap.HostId, 6);
            Bind(commands, sprayTrap, Fork);
            Equip(commands, sprayTrap, 2, "spray", "oil");
            Equip(commands, sprayTrap, 3, "ignite");
            var sprayCircuit = world.RuneWorkshopQueries.HostBindings[sprayTrap].CompiledCircuit;
            Assert.That(sprayCircuit.PredictedSynergies, Does.Contain("유막/분진 폭연"));
        }

        [Test]
        public void ModifierConsumesAfterOneLinearAction_ButSharesAcrossYForkBranches()
        {
            var ledger = new RuneWorkshopLedger(Catalog());

            // 1. Deep linear pattern (6 nodes, 0 branches -> depth 5, no artificial depth-3 cap):
            // 0(★) -> 1(unstable-amplify) -> 2(friend-foe) -> 3(explode) -> 4(delay) -> 5(freeze)
            Assert.That(ledger.TryGrantRandomPattern("linear-2", "deep-linear", nodeCount: 6, branchCount: 0,
                out var reason, preTriggerSlots: 0, seed: 7), Is.True, reason);
            var linearPattern = ledger.PatternInstances["deep-linear"];
            Assert.That(CircuitPatternGenerator.MaxDepth(linearPattern.Slots), Is.EqualTo(5));
            Assert.That(CircuitPatternGenerator.CountBranchNodes(linearPattern.Slots), Is.Zero);
            Assert.That(ledger.TryBindPattern(Trap, "deep-linear", out reason), Is.True, reason);
            Equip(ledger, Trap, 1, "unstable-amplify");
            Equip(ledger, Trap, 2, "friend-foe");
            Equip(ledger, Trap, 3, "explode");
            Equip(ledger, Trap, 4, "delay");
            Equip(ledger, Trap, 5, "freeze");

            var linearCircuit = ledger.HostBindings[Trap].CompiledCircuit;
            Assert.That(linearCircuit.ValidationError, Is.Null);
            var linearExplode = linearCircuit.Steps[0];
            var linearFreeze = linearCircuit.Steps[1];
            Assert.That(linearExplode.RuneId, Is.EqualTo("explode"));
            Assert.That(linearExplode.PowerMultiplier, Is.EqualTo(2).Within(1e-9));
            Assert.That(linearExplode.RangeMultiplier, Is.EqualTo(2).Within(1e-9));
            Assert.That(linearExplode.ExcludeAlliesAndCaptives, Is.True);
            Assert.That(linearExplode.DelaySeconds, Is.Zero);

            Assert.That(linearFreeze.RuneId, Is.EqualTo("freeze"));
            Assert.That(linearFreeze.PowerMultiplier, Is.EqualTo(1).Within(1e-9), "Modifier must be consumed by first linear action");
            Assert.That(linearFreeze.RangeMultiplier, Is.EqualTo(1).Within(1e-9));
            Assert.That(linearFreeze.ExcludeAlliesAndCaptives, Is.False);
            Assert.That(linearFreeze.DelaySeconds, Is.EqualTo(ledger.Catalog.Runes["delay"].DelaySeconds).Within(1e-9));

            // 2. Cumulative delay across two linear actions:
            // 0(★) -> 1(delay) -> 2(explode) -> 3(delay) -> 4(freeze)
            var delayHost = new CircuitHostKey(CircuitHostKind.Trap, "delay-chain");
            Assert.That(ledger.TryGrantRandomPattern("linear-2", "delay-linear", nodeCount: 5, branchCount: 0,
                out reason, preTriggerSlots: 0, seed: 11), Is.True, reason);
            Assert.That(ledger.TryBindPattern(delayHost, "delay-linear", out reason), Is.True, reason);
            Equip(ledger, delayHost, 1, "delay");
            Equip(ledger, delayHost, 2, "explode");
            Equip(ledger, delayHost, 3, "delay");
            Equip(ledger, delayHost, 4, "freeze");
            var delaySteps = ledger.HostBindings[delayHost].CompiledCircuit.Steps;
            double d = ledger.Catalog.Runes["delay"].DelaySeconds;
            Assert.That(delaySteps[0].DelaySeconds, Is.EqualTo(d).Within(1e-9));
            Assert.That(delaySteps[1].DelaySeconds, Is.EqualTo(2 * d).Within(1e-9));

            // 3. Y-fork pattern (Legend: 1(★) -> 2(unstable-amplify) -< 4(explode) / 5(freeze)):
            // Pre-fork modifier copies into BOTH branches!
            var forkHost = new CircuitHostKey(CircuitHostKind.Trap, "y-fork");
            Bind(ledger, forkHost, Legend);
            Equip(ledger, forkHost, 2, "unstable-amplify");
            Equip(ledger, forkHost, 4, "explode");
            Equip(ledger, forkHost, 5, "freeze");
            var forkSteps = ledger.HostBindings[forkHost].CompiledCircuit.Steps;
            Assert.That(forkSteps.Select(s => s.RuneId), Is.EqualTo(new[] { "explode", "freeze" }));
            Assert.That(forkSteps[0].PowerMultiplier, Is.EqualTo(2).Within(1e-9));
            Assert.That(forkSteps[1].PowerMultiplier, Is.EqualTo(2).Within(1e-9), "Y-fork must share pre-fork modifier to both branches");
            Assert.That(forkSteps[0].RangeMultiplier, Is.EqualTo(2).Within(1e-9));
            Assert.That(forkSteps[1].RangeMultiplier, Is.EqualTo(2).Within(1e-9));
        }

        [Test]
        public void RandomPatternGeneratorBuildsExactNodesAndBranchesBeyondDepthThree_AndRoundtrips()
        {
            // Verify exact (nodeCount, branchCount) invariants and structural variety across seeds.
            var topologies = new HashSet<string>();
            for (uint s = 0; s < 16; s++)
            {
                var slots = CircuitPatternGenerator.GenerateSlots(nodeCount: 8, branchCount: 2, seed: s, preTriggerSlots: 1);
                Assert.That(slots.Count, Is.EqualTo(8));
                Assert.That(CircuitPatternGenerator.CountBranchNodes(slots), Is.EqualTo(2));
                Assert.That(slots.Count(n => n.ChildIndices.Count == 0), Is.EqualTo(3));
                Assert.That(slots.All(n => n.ChildIndices.Count <= 2), Is.True);
                Assert.That(slots[0].ParentIndex, Is.EqualTo(-1));
                Assert.That(slots[1].ParentIndex, Is.EqualTo(0));
                topologies.Add(string.Join(",", slots.Select(n => n.ParentIndex)));
            }
            Assert.That(topologies.Count, Is.GreaterThan(1), "Different seeds must produce varied tree shapes");

            // Verify invalid bounds are rejected cleanly without mutating ledger state.
            var world = Demo(seed: 19);
            var commands = world.RuneWorkshopCommands;
            var q = world.RuneWorkshopQueries;
            long revBefore = q.Revision;
            Assert.That(commands.TryGrantRandomPattern(Legend, "bad-too-small", 1, 0, out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(commands.TryGrantRandomPattern(Legend, "bad-too-large", CircuitPatternDefinition.MaxSlotCount + 1, 0, out reason), Is.False);
            Assert.That(commands.TryGrantRandomPattern(Legend, "bad-too-many-forks", 7, 4, out reason), Is.False);
            Assert.That(commands.TryGrantRandomPattern(Legend, "bad-pre-trigger", 6, 0, out reason, preTriggerSlots: 5), Is.False);
            Assert.That(q.Revision, Is.EqualTo(revBefore));
            Assert.That(q.PatternInstances, Is.Empty);

            // Grant procedural 8-node, 2-branch pattern (with 1 pre-trigger slot), bind, equip, fire, and save/restore!
            Assert.That(commands.TryGrantRandomPattern(Legend, "proc-trap", nodeCount: 8, branchCount: 2,
                out reason, preTriggerSlots: 1, seed: 42), Is.True, reason);
            Assert.That(commands.TryBindPattern(Trap, "proc-trap", out reason), Is.True, reason);
            var pattern = q.PatternInstances["proc-trap"];
            Assert.That(pattern.IsProceduralShape, Is.True);
            Assert.That(pattern.InitialSlotCount, Is.EqualTo(8));
            Assert.That(pattern.ExtraSlots, Is.Zero);
            Assert.That(pattern.TriggerSlotIndex, Is.EqualTo(1));
            Assert.That(CircuitPatternGenerator.CountBranchNodes(pattern.Slots), Is.EqualTo(2));

            // Find a fork node downstream of trigger and equip unstable-amplify + two actions on its leaf descendants.
            var forkNode = pattern.Slots.First(n => n.Index > pattern.TriggerSlotIndex && n.ChildIndices.Count == 2);
            int LeafUnder(int start)
            {
                int cur = start;
                while (pattern.Slots[cur].ChildIndices.Count > 0) cur = pattern.Slots[cur].ChildIndices[0];
                return cur;
            }
            int leafA = LeafUnder(forkNode.ChildIndices[0]);
            int leafB = LeafUnder(forkNode.ChildIndices[1]);
            Equip(commands, Trap, forkNode.Index, "unstable-amplify");
            Equip(commands, Trap, leafA, "freeze");
            Equip(commands, Trap, leafB, "ignite");

            var beforeSave = q.HostBindings[Trap].CompiledCircuit;
            Assert.That(beforeSave.Steps.Count, Is.EqualTo(2));
            Assert.That(beforeSave.Steps[0].PowerMultiplier, Is.EqualTo(2).Within(1e-9));
            Assert.That(beforeSave.Steps[1].PowerMultiplier, Is.EqualTo(2).Within(1e-9));

            // Save & restore full world and verify procedural pattern shape + compiled circuit survive cleanly!
            var restored = Restore(world);
            var restoredPattern = restored.RuneWorkshopQueries.PatternInstances["proc-trap"];
            Assert.That(restoredPattern.IsProceduralShape, Is.True);
            Assert.That(restoredPattern.InitialSlotCount, Is.EqualTo(8));
            Assert.That(restoredPattern.ExtraSlots, Is.Zero);
            Assert.That(restoredPattern.Slots.Select(n => n.ParentIndex),
                Is.EqualTo(pattern.Slots.Select(n => n.ParentIndex)));
            var restoredCircuit = restored.RuneWorkshopQueries.HostBindings[Trap].CompiledCircuit;
            Assert.That(restoredCircuit.Steps.Count, Is.EqualTo(2));
            Assert.That(restoredCircuit.Steps[0].PowerMultiplier, Is.EqualTo(2).Within(1e-9));
            Assert.That(restoredCircuit.Steps[1].PowerMultiplier, Is.EqualTo(2).Within(1e-9));
        }

        [Test]
        public void AnyWorldItemIncludingDirtAndStoneCanBeSocketedIntoAnyMaterialRune_WithImprovisedEffects()
        {
            var world = Demo();
            string invader = Invader(world, 6);
            var commands = world.RuneWorkshopCommands;
            var q = world.RuneWorkshopQueries;

            // 1. Stone in Spray (gravel sandblast: allowed as improvised solid, +10% instability, #combat-darkness + blunt damage!)
            Bind(commands, Trap, Fork);
            Equip(commands, Trap, 2, "spray", "stone");
            Equip(commands, Trap, 3, "explode", "stone");

            var circuit = q.HostBindings[Trap].CompiledCircuit;
            Assert.That(circuit.ValidationError, Is.Null);
            var sprayStone = circuit.Steps[0];
            var explodeStone = circuit.Steps[1];
            Assert.That(sprayStone.ForcedMaterialImprovisation, Is.True);
            Assert.That(sprayStone.AppliedKeywords, Does.Contain("#combat-darkness"));
            Assert.That(sprayStone.EnvironmentalTags, Does.Contain("#dust"));
            Assert.That(explodeStone.ForcedMaterialImprovisation, Is.True);
            Assert.That(explodeStone.EnvironmentalTags, Does.Contain("#shrapnel"));
            Assert.That(circuit.TotalInstabilityChance, Is.EqualTo(0.10).Within(1e-9));

            // Deposit 2 stones into trap and fire live against invader!
            Assert.That(world.Facilities.TryDepositItem("trap", "stone", 2), Is.True);
            double healthBefore = BodyHealth(world, invader);
            var report = Fire(world, Trap, invader, cause: 901);
            Assert.That(report.Status, Is.EqualTo(CircuitExecutionStatus.Executed));
            Assert.That(report.Slots.All(s => s.Status == RuneSlotExecutionStatus.Executed), Is.True);
            Assert.That(BodyHealth(world, invader), Is.LessThan(healthBefore));

            // 2. Dirt in Vaporize (+15% instability, #combat-darkness dust cloud) vs Water in Vaporize (0% fluid steam!)
            var ledger = new RuneWorkshopLedger(Catalog());
            var dirtHost = new CircuitHostKey(CircuitHostKind.Trap, "dirt-vapor");
            var waterHost = new CircuitHostKey(CircuitHostKind.Trap, "water-vapor");
            Bind(ledger, dirtHost, Fork);
            Equip(ledger, dirtHost, 2, "vaporize", "dirt");
            Equip(ledger, dirtHost, 3, "immunity", "dirt");
            var dirtCircuit = ledger.HostBindings[dirtHost].CompiledCircuit;
            Assert.That(dirtCircuit.Steps[0].ForcedMaterialImprovisation, Is.True);
            Assert.That(dirtCircuit.Steps[0].AppliedKeywords, Does.Contain("#combat-darkness"));
            Assert.That(dirtCircuit.TotalInstabilityChance, Is.EqualTo(0.15).Within(1e-9));

            Bind(ledger, waterHost, Fork);
            Equip(ledger, waterHost, 2, "vaporize", "water");
            var waterCircuit = ledger.HostBindings[waterHost].CompiledCircuit;
            Assert.That(waterCircuit.Steps[0].ForcedMaterialImprovisation, Is.True);
            Assert.That(waterCircuit.TotalInstabilityChance, Is.Zero, "Boiling a fluid like water should not add solid-grinding instability");

            // 3. Reject unknown item IDs or socketing items into non-material runes (e.g. delay).
            Assert.That(ledger.TryGrantRune("delay", 1, out var reason), Is.True, reason);
            Assert.That(ledger.TryEquipRune(waterHost, 3, "delay", out reason, primaryItemId: "dirt"), Is.False);
            Assert.That(ledger.TryGrantRune("spray", 1, out reason), Is.True, reason);
            Assert.That(ledger.TryEquipRune(waterHost, 3, "spray", out reason, primaryItemId: "not-a-real-item"), Is.False);
        }

        [Test]
        public void BurstFiresStaggeredShotsWithPerShotConsumption_AndResetsLinearlyWhileSharingAcrossYFork()
        {
            var catalog = Catalog();
            Assert.That(catalog.Runes.ContainsKey("burst"), Is.True);
            var ledger = new RuneWorkshopLedger(catalog);
            var engine = new CircuitExecutionEngine(ledger);

            // 1. Linear: [burst] -> [spray(oil)] -> [ignite] on a true linear 5-slot pattern (0:pre -> 1:trigger -> 2 -> 3 -> 4)
            //    Spray emits 3 staggered shots (0.00s, 0.15s, 0.30s), while Ignite fires ONCE (linear reset!).
            Assert.That(ledger.TryGrantRandomPattern(Legend, "burst-linear", nodeCount: 5, branchCount: 0, out var reason, preTriggerSlots: 1, seed: 77), Is.True, reason);
            Assert.That(ledger.TryBindPattern(Trap, "burst-linear", out reason), Is.True, reason);
            Equip(ledger, Trap, 2, "burst");
            Equip(ledger, Trap, 3, "spray", "oil");
            Equip(ledger, Trap, 4, "ignite");

            var circuit = ledger.HostBindings[Trap].CompiledCircuit;
            Assert.That(circuit.ValidationError, Is.Null);
            var spraySteps = circuit.Steps.Where(s => s.RuneId == "spray").ToArray();
            var igniteSteps = circuit.Steps.Where(s => s.RuneId == "ignite").ToArray();
            Assert.That(spraySteps.Length, Is.EqualTo(3));
            Assert.That(igniteSteps.Length, Is.EqualTo(1), "Burst must reset after the immediately following action on a linear path.");
            Assert.That(spraySteps.Select(s => s.DelaySeconds), Is.EqualTo(new[] { 0.0, 0.15, 0.30 }).Within(1e-9));
            Assert.That(spraySteps.Select(s => s.BurstIndex), Is.EqualTo(new[] { 0, 1, 2 }));
            Assert.That(circuit.MaterialRequirements.Single(m => m.ItemId == "oil").Units, Is.EqualTo(3));

            // Execute with ONLY 2 units of oil: Shot 0 fires on Trigger, Shot 1 fires at +0.15s, Shot 2 stops gracefully with InsufficientMaterial at +0.30s!
            var trace = new Trace { Oil = 2 };
            var triggerReport = engine.Trigger(new CircuitTriggerContext(Trap, Actor, 5, 0, 1001), trace);
            Assert.That(triggerReport.Status, Is.EqualTo(CircuitExecutionStatus.Scheduled));
            Assert.That(trace.Calls.Count(c => c.Step.RuneId == "spray"), Is.EqualTo(1));
            Assert.That(trace.Calls.Count(c => c.Step.RuneId == "ignite"), Is.EqualTo(1));
            Assert.That(trace.Oil, Is.EqualTo(1));

            var shot1 = engine.AdvanceTime(0.15, trace);
            Assert.That(shot1.Status, Is.EqualTo(CircuitExecutionStatus.Scheduled));
            Assert.That(trace.Calls.Count(c => c.Step.RuneId == "spray"), Is.EqualTo(2));
            Assert.That(trace.Oil, Is.EqualTo(0));

            var shot2 = engine.AdvanceTime(0.15, trace);
            Assert.That(shot2.Status, Is.EqualTo(CircuitExecutionStatus.Executed));
            Assert.That(shot2.Slots.Single().Status, Is.EqualTo(RuneSlotExecutionStatus.InsufficientMaterial));
            Assert.That(trace.Calls.Count(c => c.Step.RuneId == "spray"), Is.EqualTo(2));

            // 2. Y-Fork sharing: [burst] before fork (slot 2 -> children 4 and 5 in Legend) applies to BOTH child branches!
            var forkHost = new CircuitHostKey(CircuitHostKind.Trap, "burst-fork");
            Bind(ledger, forkHost, Legend);
            Equip(ledger, forkHost, 2, "burst");
            Equip(ledger, forkHost, 4, "ignite");
            Equip(ledger, forkHost, 5, "shock");
            var forkCircuit = ledger.HostBindings[forkHost].CompiledCircuit;
            Assert.That(forkCircuit.Steps.Count(s => s.RuneId == "ignite"), Is.EqualTo(3));
            Assert.That(forkCircuit.Steps.Count(s => s.RuneId == "shock"), Is.EqualTo(3));

            // 3. Burst + MultiSplit stacking: 3 staggered volleys × 2 simultaneous splits = 6 oil units & 3 preview traces!
            var comboHost = new CircuitHostKey(CircuitHostKind.Trap, "burst-split");
            Assert.That(ledger.TryGrantRandomPattern(Legend, "burst-combo", nodeCount: 5, branchCount: 0, out reason, preTriggerSlots: 1, seed: 78), Is.True, reason);
            Assert.That(ledger.TryBindPattern(comboHost, "burst-combo", out reason), Is.True, reason);
            Equip(ledger, comboHost, 2, "burst");
            Equip(ledger, comboHost, 3, "multi-split");
            Equip(ledger, comboHost, 4, "spray", "oil");
            var comboCircuit = ledger.HostBindings[comboHost].CompiledCircuit;
            Assert.That(comboCircuit.Steps.Count, Is.EqualTo(3));
            Assert.That(comboCircuit.Steps.All(s => s.SplitCount == 2 && s.UnitsPerItem == 2), Is.True);
            Assert.That(comboCircuit.MaterialRequirements.Single(m => m.ItemId == "oil").Units, Is.EqualTo(6));
            var preview = RunePreviewSimulator.Simulate(comboCircuit, catalog);
            Assert.That(preview.Steps.Count, Is.EqualTo(3));
            Assert.That(preview.Steps[0].Notes, Does.Contain("연발 1/3"));
            Assert.That(preview.Steps[2].Notes, Does.Contain("연발 3/3"));
        }

        [Test]
        public void WaterAndOilMaterialsApplyWetAndOilKeywordsDirectlyOnSpray()
        {
            var catalog = Catalog();
            Assert.That(catalog.Materials["water"].PrimaryKeyword, Is.EqualTo("#wet"));
            Assert.That(catalog.Materials["oil"].PrimaryKeyword, Is.EqualTo("#oil"));

            var ledger = new RuneWorkshopLedger(catalog);
            Bind(ledger, Trap, Fork);
            Equip(ledger, Trap, 2, "spray", "water");
            Equip(ledger, Trap, 3, "spray", "oil");
            var circuit = ledger.HostBindings[Trap].CompiledCircuit;
            Assert.That(circuit.Steps[0].AppliedKeywords, Does.Contain("#wet"));
            Assert.That(circuit.Steps[1].AppliedKeywords, Does.Contain("#oil"));
        }

        [Test]
        public void BounceTracesReal2DWallReflectionAndHitsSecondaryInvaderAlongRicochetPath()
        {
            // 1. Pure 2D reflection tracer: shoot right from (2,0) against solid vertical wall at x=6 -> reflects left back through (5,0),(4,0),(3,0),(2,0)!
            var trace = new List<BounceTraceStep>();
            CircuitBounceTracer.Trace(
                startX: 2, startY: 0, dirX: 1, dirY: 0, maxBounces: 2, maxSteps: 14,
                isInside: (x, y) => x >= 0 && x < 10 && y >= 0 && y < 4,
                isVerticalBoundarySolid: (x, y) => x == 0 || x == 6,
                isHorizontalBoundarySolid: (x, y) => y == 0 || y == 4,
                output: trace);
            Assert.That(trace.Any(s => s.Reflected && s.CellX == 5 && s.BounceIndex == 1), Is.True,
                "Projectile must reflect off solid vertical wall at x=6.");
            Assert.That(trace.Any(s => s.BounceIndex == 1 && s.CellX == 3), Is.True,
                "Reflected leg must travel back left through (3,0).");

            // 2. Live GridWorld integration: trap at (5,0), primary training dummy RIGHT at (7,0), solid wall at x=9,
            //    secondary real invader BEHIND the trap LEFT at (0,0)!
            //    When trap fires [bounce] -> [explode] right toward (7,0), the forward leg hits (7,0) and bounces off wall x=9;
            //    only the reflected leg traveling left reaches (0,0) and damages the secondary invader behind the trap!
            var world = Demo();
            Place(world, "dummy-primary", 7);
            Assert.That(world.TryRegisterTrainingDummy("dummy-primary"), Is.True);
            string secondary = Invader(world, 0);
            Assert.That(world.Defense.ReadInvader(0).Cell, Is.EqualTo(new CellCoord(0, 0)));
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(9, 0, BoundaryAxis.Vertical),
                new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);

            var commands = world.RuneWorkshopCommands;
            Assert.That(commands.TryGrantRandomPattern(Legend, "bounce-linear", nodeCount: 4, branchCount: 0,
                out var reason, preTriggerSlots: 1, seed: 88), Is.True, reason);
            Assert.That(commands.TryBindPattern(Trap, "bounce-linear", out reason), Is.True, reason);
            Equip(commands, Trap, 2, "bounce");
            Equip(commands, Trap, 3, "explode");

            double dummyBefore = Read(world, "dummy-primary").Durability;
            double hpSecondaryBefore = BodyHealth(world, secondary);
            var report = Fire(world, Trap, "dummy-primary", cause: 1101);
            Assert.That(report.Status, Is.EqualTo(CircuitExecutionStatus.Executed));
            Assert.That(Read(world, "dummy-primary").Durability, Is.LessThan(dummyBefore),
                "Primary target right of the trap must be struck on the forward leg.");
            Assert.That(BodyHealth(world, secondary), Is.LessThan(hpSecondaryBefore),
                "Secondary invader standing behind the trap at (0,0) must be struck via 2D wall reflection off x=9!");
        }
    }
}
