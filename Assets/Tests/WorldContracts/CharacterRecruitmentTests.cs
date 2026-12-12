using System;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class CharacterRecruitmentTests
    {
        public const string Quartermaster = "trait:quartermaster";
        private const string Water = "drinking-water";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        public static void Verify()
        {
            HungryCustomerConsumesOnlyPaidMerchandise();
            HungryInvaderConsumesOnlyEdibleLoot();
            CustomerTreeOnInvaderLeavesTheRaidActionUnselected();
            RecruitingAShopperReturnsTheRealBasketAndPreservesTheirHistory();
            RecruitingADinerReleasesTheReservedSeatAndIngredients();
            RecruitingALooterSwitchesTheirTraitFromPlunderToReplenishment();
            VisitingBodiesBindOnceAndLegacyPositionsResume();
            BodylessRaiderKeepsItsRoleWithoutSyntheticWounds();
            CaptivityContractTests.Verify();
            MonsterAppearanceTests.PrisonFormUsesAuthoredPartsAcrossReload();
            MonsterAppearanceTests.MigratedMothMatchesLegacyShape();
            OpenEntranceBringsBackARealCustomerAcrossReload();
        }

        private const string PreservedFood = "survival:preserved_food";

        [Test]
        public static void CustomerTreeOnInvaderLeavesTheRaidActionUnselected()
        {
            var world = ResidentNeedTests.World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                ResidentNeedTests.ConfigureNeed(routine, ResidentNeedTests.Hunger, .9f, .02f);
                routine.FindProperty("invaderTree").objectReferenceValue = routine.FindProperty("customerTree").objectReferenceValue;
            });
            var entry = new CellCoord(0, 0);
            var destination = new CellCoord(18, 0);
            Assert.That(world.Defense.TryEnter("invader:scout", entry, destination), Is.True);
            string id = world.Defense.ReadInvader(0).CharacterId;
            double before = ResidentNeedTests.Read(world, id, ResidentNeedTests.Hunger);
            world.Tick(1, Ambient);
            Assert.That(world.Defense.ReadInvader(0).X, Is.Zero);
            Assert.That(ResidentNeedTests.Read(world, id, ResidentNeedTests.Hunger), Is.LessThan(before));

            var ordinary = World();
            Assert.That(ordinary.Defense.TryEnter("invader:scout", entry, destination), Is.True);
            ordinary.Tick(1, Ambient);
            Assert.That(ordinary.Defense.ReadInvader(0).X, Is.GreaterThan(0));
        }

        [Test]
        public static void HungryCustomerConsumesOnlyPaidMerchandise()
        {
            var world = World();
            Place(world, "shelf", "shop-shelf", 3);
            Place(world, "checkout", "shop-checkout", 12);
            Assert.That(world.Facilities.TryConfigureShelf("shelf", PreservedFood, 1, out var error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem("shelf", PreservedFood, 1), Is.True);
            Assert.That(world.Shops.TryAssignCashier("checkout", ResidentNeedTests.Person), Is.True);
            Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10, 1), Is.True);
            string id = world.Shops.Customers.Single().CharacterId;
            world = RestoreHungryVisitor(world, id);
            Until(world, () => world.Shops.Customers.Single().BasketUnits == 1);
            Assert.That(Journal(world, id, "journal:meal"), Is.Zero);
            Until(world, () => world.Shops.CompletedSales == 1);
            Assert.That(ResidentNeedTests.Read(world, id, ResidentNeedTests.Hunger), Is.EqualTo(.4).Within(1e-6));
            Assert.That(ResidentNeedTests.Save(world).shops.customers.Single().boughtItems, Is.EqualTo(new[] { PreservedFood }));
            world = Reload(world);
            world.Tick(.1, Ambient);
            double after = ResidentNeedTests.Read(world, id, ResidentNeedTests.Hunger);
            Assert.That(after, Is.GreaterThan(.4));
            Assert.That(Journal(world, id, "journal:meal"), Is.EqualTo(1));
            var carried = ResidentNeedTests.Save(world).shops.customers.Single();
            Assert.That(carried.boughtItems, Is.Empty);
            Assert.That(carried.nonCarriedPurchases, Is.EqualTo(1));
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
            world = Reload(world);
            world.Tick(.1, Ambient);
            Assert.That(ResidentNeedTests.Read(world, id, ResidentNeedTests.Hunger), Is.EqualTo(after).Within(1e-6));
            Assert.That(Journal(world, id, "journal:meal"), Is.EqualTo(1));
        }

        [Test]
        public static void HungryInvaderConsumesOnlyEdibleLoot()
        {
            const string content = "Assets/Settings/World/SandboxContent/";
            var objective = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<ScriptableObject>(content + "Warehouse raid.asset"));
            GridWorld world;
            try
            {
                using var settings = new SerializedObject(objective);
                settings.FindProperty("item").objectReferenceValue = AssetDatabase.LoadAssetAtPath<WorldItemSO>(content + "PreservedFood.asset");
                settings.ApplyModifiedPropertiesWithoutUndo();
                world = ResidentNeedTests.World(routine => ResidentNeedTests.HoldNeedsAtFraction(routine), catalog =>
                {
                    var objectives = catalog.FindProperty("raidObjectives");
                    objectives.arraySize = 1;
                    objectives.GetArrayElementAtIndex(0).objectReferenceValue = objective;
                });
            }
            finally { UnityEngine.Object.DestroyImmediate(objective); }
            Place(world, "warehouse", "warehouse", 6);
            Assert.That(world.Facilities.TryDepositItem("warehouse", PreservedFood, 2), Is.True);
            Assert.That(world.Defense.TryAnnounceRaid("warehouse-raid", "warehouse", out var notice), Is.True);
            Assert.That(world.Defense.TrySendRaider(notice, "invader:scout", new CellCoord(0, 0)), Is.True);
            string id = world.Defense.ReadInvader(0).CharacterId;
            world = RestoreHungryVisitor(world, id);
            Until(world, () => world.Defense.LootTaken == 2);
            Assert.That(world.Defense.LootConsumed, Is.Zero);
            Assert.That(world.Defense.ReadInvader(0).CargoUnits, Is.EqualTo(2));
            world = Reload(world);
            world.Tick(.1, Ambient);
            Assert.That(world.Defense.ReadInvader(0).CargoUnits, Is.EqualTo(1));
            Assert.That(world.Defense.LootConsumed, Is.EqualTo(1));
            Assert.That(ResidentNeedTests.Read(world, id, ResidentNeedTests.Hunger), Is.GreaterThan(.4));
            Assert.That(Journal(world, id, "journal:meal"), Is.EqualTo(1));
            var invalid = ResidentNeedTests.Save(world);
            invalid.defense.lootConsumed++;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid, world, out _, out _), Is.False);
            world = Reload(world);
            Until(world, () => world.Defense.Escaped == 1);
            Assert.That(world.Defense.LootEscaped, Is.EqualTo(1));
            Assert.That(world.Defense.LootConsumed, Is.EqualTo(1));
            Assert.That(Stock(world, "warehouse", PreservedFood), Is.Zero);
        }

        private static GridWorld RestoreHungryVisitor(GridWorld world, string id)
        {
            var save = ResidentNeedTests.Save(world);
            save.residents.visitors.Single(visitor => visitor.id == id).needs.Single(need => need.id == ResidentNeedTests.Hunger).value = .4;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out var error), Is.True, error);
            return loaded;
        }

        internal static GridWorldSaveData SaveAsV25(GridWorld world)
        {
            var data = ResidentNeedTests.Save(world);
            var others = data.otherActors.ToList();
            foreach (var visitor in data.visitingBodies)
            {
                Assert.That(world.TryReadActorCell(visitor.id, out var cell), Is.True);
                others.Add(new SavedWorldActor { id = visitor.id, cell = new SavedCell(cell), body = visitor.body });
            }
            data.otherActors = others.ToArray();
            data.visitingBodies = null;
            // Version 25 stored local visitors alongside their otherActors bodies. Modern
            // restores also register remote fort guards, whose later membership/body format
            // did not exist then; those profiles cannot belong to this historical fixture.
            data.residents.visitors = data.residents.visitors.Where(visitor =>
                others.Any(actor => actor.id == visitor.id)).ToArray();
            data.residents.relationships = data.residents.relationships.Where(link =>
                world.Construction.Workforce.TryReadWorker(link.first, out _) &&
                world.Construction.Workforce.TryReadWorker(link.second, out _)).ToArray();
            ResidentNeedTests.WriteLegacySandboxNeeds(data, 25);
            return data;
        }

        [Test]
        public static void VisitingBodiesBindOnceAndLegacyPositionsResume()
        {
            var world = VisitingShopper();
            var guest = world.Shops.Customers.Single();
            Place(world, "spare", "table", 17);
            Assert.That(world.Facilities.TryReserveSeat("spare", guest.CharacterId, out _), Is.False);
            var legacy = SaveAsV25(world);
            legacy.industry.facilities.Single(f => f.id == "spare").seats[0] = guest.CharacterId;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacy, world, out var loaded, out var error), Is.True, error);
            Assert.That(loaded.TryReadActorCell(guest.CharacterId, out var position), Is.True);
            Assert.That(position, Is.EqualTo(guest.Cell));
            Assert.That(loaded.Facilities.TryGetSnapshot("spare", out var spare), Is.True);
            Assert.That(spare.OccupiedSeats, Is.Zero);
            Assert.That(loaded.TryRecruitCharacter(guest.CharacterId), Is.False, "A v25 customer starts without a promise to join.");
            var broken = ResidentNeedTests.Save(world);
            broken.visitingBodies = Array.Empty<SavedVisitingBody>();
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(broken, world, out _, out _), Is.False);
            Assert.That(world.Shops.Customers.Single().BasketUnits, Is.EqualTo(1));
        }

        [Test]
        public static void BodylessRaiderKeepsItsRoleWithoutSyntheticWounds()
        {
            var world = BodylessPrisonWorld();
            Assert.That(world.Defense.TryEnter("invader:scout", new CellCoord(0, 0), new CellCoord(18, 0)), Is.True);
            var state = ResidentNeedTests.Save(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(state, world, out var loaded, out var error), Is.True, error);
            var id = loaded.Defense.ReadInvader(0).CharacterId;
            Assert.That(loaded.Bodies.GetPartCount(id), Is.Zero);
            Place(loaded, "prison", "prison-workshop", 0);
            Assert.That(loaded.TryCaptureInvader(id, "prison", out var reason), Is.False);
            Assert.That(reason, Does.Contain("physiology"));
            AssertSide(loaded, id, CharacterAllegiance.Hostile);
            Assert.That(loaded.Bodies.TryInjure(id, "brain", 1), Is.False);
            Assert.That(Reload(loaded).Defense.ReadInvader(0).Readiness, Is.Zero);
            Assert.That(Reload(loaded).Defense.ReadInvader(0).IsDowned, Is.False);
        }

        private static GridWorld BodylessPrisonWorld()
        {
            var catalog = ScriptableObject.CreateInstance<WorldContentCatalogSO>();
            var copies = new System.Collections.Generic.List<UnityEngine.Object>();
            try
            {
                using var data = new SerializedObject(catalog);
                void Set(string field, params string[] names)
                {
                    var entries = data.FindProperty(field);
                    entries.arraySize = names.Length;
                    for (int i = 0; i < names.Length; i++)
                    {
                        var asset = AssetDatabase.LoadMainAssetAtPath("Assets/Settings/World/SandboxContent/" + names[i] + ".asset");
                        Assert.That(asset, Is.Not.Null, names[i]);
                        entries.GetArrayElementAtIndex(i).objectReferenceValue = asset;
                    }
                }
                Set("invaders", "Scout invader");
                Set("facilities", "Prison workshop");
                var facilitySlot = data.FindProperty("facilities").GetArrayElementAtIndex(0);
                var prison = UnityEngine.Object.Instantiate(facilitySlot.objectReferenceValue);
                copies.Add(prison);
                facilitySlot.objectReferenceValue = prison;
                using (var blueprint = new SerializedObject(prison))
                {
                    var features = blueprint.FindProperty("features");
                    for (int i = 0; i < features.arraySize; i++)
                    {
                        var slot = features.GetArrayElementAtIndex(i);
                        using var original = new SerializedObject(slot.objectReferenceValue);
                        if (original.FindProperty("workPerformance") == null) continue;
                        var feature = UnityEngine.Object.Instantiate(original.targetObject);
                        copies.Add(feature);
                        using var rule = new SerializedObject(feature);
                        foreach (string key in new[] { "workPerformance", "secondaryWorkSkill", "carryPerformance" })
                            rule.FindProperty(key).objectReferenceValue = null;
                        rule.ApplyModifiedPropertiesWithoutUndo();
                        slot.objectReferenceValue = feature;
                    }
                    blueprint.ApplyModifiedPropertiesWithoutUndo();
                }
                Set("constructionSkills", "Electrical installation");
                Set("monsterForms", "Moth warden");
                Set("items", "Longsword", "Wood", "Stone", "Dressed stone");
                Set("tags", "Harvestable");
                data.ApplyModifiedPropertiesWithoutUndo();
                return catalog.CreateWorld(20, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            }
            finally
            {
                foreach (var copy in copies) UnityEngine.Object.DestroyImmediate(copy);
                UnityEngine.Object.DestroyImmediate(catalog);
            }
        }

        [Test]
        public static void RecruitingAShopperReturnsTheRealBasketAndPreservesTheirHistory()
        {
            var world = ReturnToShop(false);
            var priorSales = world.Shops.CompletedSales;
            var priorRevenue = world.Shops.Revenue;
            var guest = world.Shops.Customers.Single();
            string id = guest.CharacterId;
            AssertSide(world, id, CharacterAllegiance.Neutral);
            Assert.That(world.Residents.TryGainTrait(id, Quartermaster), Is.True);
            Assert.That(world.Residents.TryLoseTrait(id, Quartermaster), Is.True);
            Assert.That(world.Residents.TryGainTrait(id, Quartermaster), Is.True);
            world = Reload(world);
            Assert.That(world.Shops.Customers.Single().CharacterId, Is.EqualTo(id));
            Assert.That(world.Shops.Customers.Single().BasketUnits, Is.EqualTo(1));
            Assert.That(Journal(world, id, "journal:trait-change"), Is.EqualTo(3));
            var blocked = Reload(world);
            Assert.That(blocked.Construction.Ground.TryDrop(guest.Cell, Water, int.MaxValue), Is.True);
            Assert.That(blocked.TryRecruitCharacter(id), Is.False, "A full pile cannot accept the unpaid item.");
            AssertSide(blocked, id, CharacterAllegiance.Neutral);
            Assert.That(blocked.Residents.TryRead(id, out _), Is.False);
            Assert.That(blocked.Shops.Customers.Single().BasketUnits, Is.EqualTo(1));
            Assert.That(blocked.Shops.TotalRecruited, Is.Zero);
            Assert.That(blocked.Shops.ReturnedUnits, Is.Zero);
            Assert.That(Journal(blocked, id, "journal:recruited"), Is.Zero);
            Assert.That(world.TryRecruitCharacter("missing-character"), Is.False);
            Assert.That(world.TryRecruitCharacter(id), Is.True);
            Assert.That(world.TryRecruitCharacter(id), Is.False);
            AssertRecruited(world, id);
            Assert.That(world.Construction.Workforce.TryReadWorker(id, out var worker), Is.True);
            Assert.That(worker.Cell, Is.EqualTo(guest.Cell));
            Assert.That(world.Shops.Customers, Is.Empty);
            Assert.That(world.Shops.TotalRecruited, Is.EqualTo(1));
            Assert.That(world.Shops.ReturnedUnits, Is.EqualTo(1));
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(priorSales));
            Assert.That(world.Shops.Revenue, Is.EqualTo(priorRevenue));
            Assert.That(world.Construction.Ground.ReadPilesAt(guest.Cell).Sum(pile => pile.Inventory.Count(Water)), Is.EqualTo(1));
            Assert.That(Stock(world, "shelf", Water), Is.Zero);
            var recruitedTraits = world.Residents.GetTraits(id).Select(trait => trait.Id).ToArray();
            world = Reload(world);
            AssertRecruited(world, id);
            Assert.That(world.Residents.GetTraits(id).Select(trait => trait.Id), Is.EquivalentTo(recruitedTraits));
            Assert.That(Journal(world, id, "journal:trait-change"), Is.EqualTo(3));
            Assert.That(world.Shops.Customers, Is.Empty);
            Assert.That(world.Shops.TotalRecruited, Is.EqualTo(1));
            Assert.That(world.Shops.ReturnedUnits, Is.EqualTo(1));
        }

        [Test]
        public static void RecruitingADinerReleasesTheReservedSeatAndIngredients()
        {
            var world = ServedPatronAtHome();
            var priorRevenue = world.Shops.Revenue;
            Assert.That(world.TryRemove("checkout", out _, out _), Is.True);
            Place(world, "kitchen", "restaurant-kitchen", 6);
            Place(world, "table", "table", 15);
            Assert.That(world.Shops.TryAssignCook("kitchen", ResidentNeedTests.Person), Is.True);
            Assert.That(world.Shops.TrySetMenuPrice("kitchen", "ration-plate", 3), Is.True);
            Assert.That(world.Facilities.TryDepositItem("kitchen", "survival:preserved_food", 1), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(0, 0), 10, "kitchen", "ration-plate"), Is.True);
            string id = world.Shops.Customers.Single().CharacterId;
            Assert.That(world.Facilities.TryWithdrawItem("kitchen", "survival:preserved_food", 1), Is.False);
            Assert.That(world.Facilities.TryGetSnapshot("table", out var table), Is.True);
            Assert.That(table.OccupiedSeats, Is.EqualTo(1));
            Assert.That(world.TryRecruitCharacter(id), Is.True);
            Assert.That(world.Facilities.TryGetSnapshot("table", out table), Is.True);
            Assert.That(table.OccupiedSeats, Is.Zero);
            Assert.That(world.Facilities.TryWithdrawItem("kitchen", "survival:preserved_food", 1), Is.True);
            Assert.That(world.Shops.Revenue, Is.EqualTo(priorRevenue));
            Assert.That(world.Shops.Customers, Is.Empty);
        }

        [Test]
        public static void RecruitingALooterSwitchesTheirTraitFromPlunderToReplenishment()
        {
            var world = CapturableRaider();
            string id = world.Defense.ReadInvader(0).CharacterId;
            AssertSide(world, id, CharacterAllegiance.Hostile);
            var ordinary = Reload(world);
            Assert.That(world.Residents.TryGainTrait(id, Quartermaster), Is.True);
            world = Reload(world);
            Assert.That(world.Defense.ReadInvader(0).CharacterId, Is.EqualTo(id));
            Assert.That(world.Residents.GetTraits(id).Single().Id, Is.EqualTo(Quartermaster));
            double ordinarySeconds = Until(ordinary, () => ordinary.Defense.LootTaken == 2);
            double traitSeconds = Until(world, () => world.Defense.LootTaken == 2);
            Assert.That(traitSeconds, Is.EqualTo(ordinarySeconds / 1.5).Within(.1), "The scout begins beside the store and must finish the same plunder faster.");
            Assert.That(world.Defense.ReadInvader(0).CargoUnits, Is.EqualTo(2));
            Assert.That(Journal(world, id, "journal:plunder"), Is.EqualTo(1));
            Assert.That(world.TryRecruitCharacter(id), Is.False);
            var gear = world.GetEquippedItems(id).ToArray();
            Assert.That(gear, Does.Contain("equipment-item:weapon:longsword"));
            Assert.That(world.TryCaptureInvader(id, "prison", out var error), Is.True, error);
            Assert.That(world.TryConvertPrisoner(id, out _), Is.False);
            world = Reload(world);
            Assert.That(world.Captivity.TryRead(id, out var captive), Is.True);
            Assert.That(captive.HumanSkills, Does.Contain("electrical-installation"));
            Assert.That(world.GetEquippedItems(id), Is.EqualTo(gear));
            Until(world, () =>
            {
                world.TryPersuadePrisoner(id, out _);
                return world.Captivity.TryRead(id, out var held) && held.WillMutate;
            });
            Assert.That(world.TryConvertPrisoner(id, out error), Is.True, error);
            Assert.That(world.GetEquippedItems(id), Is.EqualTo(gear));
            Assert.That(world.TryRecruitCharacter(id), Is.False);
            AssertRecruited(world, id);
            Assert.That(world.Defense.ActiveCount, Is.Zero);
            Assert.That(world.Defense.Captured, Is.EqualTo(1));
            Assert.That(world.Defense.LootDropped, Is.EqualTo(2));
            Assert.That(world.Defense.LootEscaped, Is.Zero);
            Assert.That(Stock(world, "warehouse", "wood"), Is.Zero);
            Assert.That(world.Construction.Ground.PileSnapshots.Sum(pile => pile.Inventory.Count("wood")), Is.EqualTo(2));
            world = Reload(world);
            AssertRecruited(world, id);
            Assert.That(Journal(world, id, "journal:plunder"), Is.EqualTo(1));
            Assert.That(world.Residents.GetRumors(id).Any(memory => memory.IsDirect && memory.OriginResidentId == id), Is.True);
            Assert.That(world.Defense.Captured, Is.EqualTo(1));
            Assert.That(world.TryReadKinAppearance(id, out var form), Is.True);
            Assert.That(form.FormId, Is.EqualTo("form:moth-warden"));
            Assert.That(world.GetEquippedItems(id), Is.EqualTo(gear));
            Assert.That(world.Construction.Workforce.TryReadWorker(id, out var convertedWorker), Is.True);
            Assert.That(convertedWorker.Qualifications.Includes("electrical-installation"), Is.True);
            var control = Reload(world);
            Assert.That(control.Residents.TryLoseTrait(id, Quartermaster), Is.True);
            double regularDistance = Restock(control, id);
            double traitDistance = Restock(world, id);
            Assert.That(traitDistance, Is.EqualTo(regularDistance * 1.25).Within(.05), "Compare the same cargo, walking surface and delivery interval.");
        }

        [Test]
        public static void OpenEntranceBringsBackARealCustomerAcrossReload()
        {
            var world = ServedPatronAtHome();
            var entry = new CellCoord(0, 0);
            Assert.That(world.Facilities.TryDepositItem("shelf", Water, 1), Is.True);
            Assert.That(world.TryOpenPatronEntrance(entry, 10, out var why), Is.True, why);
            world.Tick(.5, Ambient);
            world = Reload(world);
            Assert.That(world.PatronEntrance, Is.EqualTo(entry));
            world.Shops.BeginEvacuation();
            world.Tick(12, Ambient);
            Assert.That(world.Shops.TotalAdmitted, Is.EqualTo(1));
            Assert.That(world.Shops.TryReopen(), Is.True);
            Until(world, () => world.Shops.TotalAdmitted == 2);
            Assert.That(world.Patrons.TryRead(world.Shops.Customers.Single().CharacterId, out var returning), Is.True);
            Assert.That(returning.Visits, Is.EqualTo(2));
            world.ClosePatronEntrance();
            Assert.That(Reload(world).PatronEntrance, Is.Null);
            Until(world, () => world.Shops.CompletedSales == 2);
        }

        public static GridWorld WoundedRaiderOutsidePrison()
        {
            var world = World();
            Assert.That(world.Construction.Workforce.SetPaused(ResidentNeedTests.Person, true), Is.True);
            Place(world, "warehouse", "warehouse", 2);
            Place(world, "prison", "prison-workshop", 11);
            Place(world, "annex", "prison-workshop", 15);
            Assert.That(world.Facilities.TryDepositItem("warehouse", "wood", 2), Is.True);
            Assert.That(world.Defense.TryAnnounceRaid("warehouse-raid", "warehouse", out var notice), Is.True);
            Assert.That(world.Defense.TrySendRaider(notice, "invader:scout", new CellCoord(5, 0)), Is.True);
            var state = ResidentNeedTests.Save(world);
            WoundForSurrender(world, world.Defense.ReadInvader(0).CharacterId);
            state = ResidentNeedTests.Save(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(state, world, out var loaded, out var error), Is.True, error);
            return loaded;
        }

        internal static void WoundForSurrender(GridWorld world, string id)
        {
            Assert.That(world.Bodies.TryReadPart(id, "brain", out var brain), Is.True);
            if (brain.Health > brain.MaxHealth * .5)
                Assert.That(world.Bodies.TryInjure(id, "brain", brain.Health - brain.MaxHealth * .5), Is.True);
        }

        private static GridWorld CapturableRaider()
        {
            var world = ArrivingRaider();
            Place(world, "prison", "prison-workshop", 5);
            return world;
        }

        public static GridWorld ReturningPatronWithOffer() => ReturnToShop(true);
        public static GridWorld ReturningPatronBeforeArrival() => ServedPatronAtHome();

        private static GridWorld ReturnToShop(bool pay)
        {
            var world = ServedPatronAtHome();
            Assert.That(world.Facilities.TryDepositItem("shelf", Water, 1), Is.True);
            Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10, 1), Is.True);
            var id = world.Shops.Customers.Single().CharacterId;
            Until(world, () => pay ? world.Shops.CompletedSales == 2 : world.Shops.Customers.Single().BasketUnits == 1);
            Assert.That(world.Patrons.TryRead(id, out var patron), Is.True);
            Assert.That(patron.Visits, Is.EqualTo(2));
            Assert.That(patron.HasOffer, Is.True);
            return world;
        }

        private static GridWorld ServedPatronAtHome()
        {
            var world = PatronageTests.World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                routine.FindProperty("workSeconds").floatValue = 120;
                routine.FindProperty("freeSeconds").floatValue = 0;
            });
            Place(world, "shelf", "shop-shelf", 3);
            Place(world, "checkout", "shop-checkout", 12);
            Assert.That(world.Facilities.TryDepositItem("shelf", Water, 1), Is.True);
            Assert.That(world.Shops.TryAssignCashier("checkout", ResidentNeedTests.Person), Is.True);
            Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10, 1), Is.True);
            Until(world, () => world.Shops.TotalExited == 1);
            return Reload(world);
        }

        private static GridWorld VisitingShopper()
        {
            var world = World();
            Place(world, "shelf", "shop-shelf", 3);
            Place(world, "checkout", "shop-checkout", 12);
            Assert.That(world.Facilities.TryDepositItem("shelf", Water, 1), Is.True);
            Assert.That(world.Shops.TryAssignCashier("checkout", ResidentNeedTests.Person), Is.True);
            Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10), Is.True);
            Until(world, () => world.Shops.Customers.Count == 1 && world.Shops.Customers[0].BasketUnits == 1);
            return world;
        }

        internal static GridWorld ArrivingRaider()
        {
            var world = World();
            Assert.That(world.Construction.Workforce.SetPaused(ResidentNeedTests.Person, true), Is.True);
            Place(world, "warehouse", "warehouse", 6);
            Assert.That(world.Facilities.TryDepositItem("warehouse", "wood", 2), Is.True);
            Assert.That(world.Defense.TryAnnounceRaid("warehouse-raid", "warehouse", out var notice), Is.True);
            Assert.That(world.Defense.TrySendRaider(notice, "invader:scout", new CellCoord(5, 0)), Is.True);
            return world;
        }

        private static double Restock(GridWorld world, string id)
        {
            Place(world, "distant-shelf", "shop-shelf", 18);
            Assert.That(world.Facilities.TryConfigureShelf("distant-shelf", Water, 1, out var error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem("warehouse", Water, 1), Is.True);
            Until(world, () => Worker().Stage == ConstructionWorkerStage.ToRestockDestination && Worker().Bag.Count(Water) == 1);
            double start = Position();
            world.Tick(2, Ambient);
            Assert.That(Worker().Stage, Is.EqualTo(ConstructionWorkerStage.ToRestockDestination));
            double distance = Position() - start;
            Assert.That(distance, Is.GreaterThan(0));
            Until(world, () => Stock(world, "distant-shelf", Water) == 1);
            Assert.That(Stock(world, "warehouse", Water), Is.Zero);
            Assert.That(Worker().Bag.Count(Water), Is.Zero);
            return distance;

            ConstructionWorkerSnapshot Worker()
            {
                Assert.That(world.Construction.Workforce.TryReadWorker(id, out var worker), Is.True);
                return worker;
            }

            double Position()
            {
                var worker = Worker();
                return worker.Cell.X + ((worker.NextCell?.X ?? worker.Cell.X) - worker.Cell.X) * worker.TravelFraction;
            }
        }

        private static void AssertRecruited(GridWorld world, string id)
        {
            AssertSide(world, id, CharacterAllegiance.Ally);
            Assert.That(world.Residents.TryRead(id, out _), Is.True);
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Count(worker => worker.Id == id), Is.EqualTo(1));
            Assert.That(world.Residents.GetTraits(id).Count(trait => trait.Id == Quartermaster), Is.EqualTo(1));
            Assert.That(Journal(world, id, "journal:recruited"), Is.EqualTo(1));
        }

        private static void AssertSide(GridWorld world, string id, CharacterAllegiance side)
        {
            Assert.That(world.Residents.TryReadAllegiance(id, out var actual), Is.True);
            Assert.That(actual, Is.EqualTo(side));
        }

        private static int Journal(GridWorld world, string id, string kind) =>
            world.Residents.GetRecentActivity(id).Where(entry => entry.KindId == kind).Sum(entry => entry.Count);

        private static GridWorld World() => ResidentNeedTests.World(routine =>
        {
            ResidentNeedTests.HoldNeedsAtFraction(routine);
            routine.FindProperty("workSeconds").floatValue = 120;
            routine.FindProperty("freeSeconds").floatValue = 0;
        });

        private static void Place(GridWorld world, string id, string kind, int x) =>
            Assert.That(world.Facilities.TryPlaceForSetup(id, kind, new CellCoord(x, 0), 0, out var reason), Is.True, reason);

        private static int Stock(GridWorld world, string id, string item)
        {
            Assert.That(world.Facilities.TryGetSnapshot(id, out var facility), Is.True);
            return facility.Inventory.Count(item);
        }

        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var loaded, out var error), Is.True, error);
            return loaded;
        }

        private static double Until(GridWorld world, Func<bool> done)
        {
            int steps = 0;
            while (!done() && steps < 500)
            {
                world.Tick(.1, Ambient);
                steps++;
            }
            Assert.That(done(), Is.True, "The expected shop, raid or delivery transition did not occur.");
            return steps * .1;
        }
    }
}
