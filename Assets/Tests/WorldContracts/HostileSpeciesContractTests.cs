using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class HostileSpeciesContractTests
    {
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        private readonly List<Object> temporary = new();
        private T Clone<T>(T source) where T : Object
        { Assert.That(source, Is.Not.Null); var copy = Object.Instantiate(source); temporary.Add(copy); return copy; }
        private static void Edit(Object target, Action<SerializedObject> change)
        { using var data = new SerializedObject(target); change(data); data.ApplyModifiedPropertiesWithoutUndo(); }
        private WorldContentCatalogSO Catalog() => Clone(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(
            "Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
        private static CharacterSpeciesSO Species(WorldContentCatalogSO catalog, string id)
        {
            using var data = new SerializedObject(catalog);
            var list = data.FindProperty("species");
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).objectReferenceValue is CharacterSpeciesSO species && species.Id == id) return species;
            throw new AssertionException("Missing authored test species: " + id);
        }
        private static GridWorld Create(WorldContentCatalogSO catalog) => catalog.CreateWorld(24, 12, new CellData(TerrainKind.Ground, CellArea.Interior));
        private static string ReadSpecies(GridWorld world, string actor)
        { Assert.That(world.Appearance.TryRead(actor, out var appearance), Is.True, actor); return appearance.Species; }
        private static GridWorld Reload(GridWorld source, GridWorld template = null)
        {
            var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(source)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, template ?? source, out var restored, out var reason), Is.True, reason);
            return restored;
        }
        private InvaderBlueprintSO Invader(WorldContentCatalogSO catalog, int index, CharacterSpeciesSO species)
        {
            InvaderBlueprintSO result = null;
            Edit(catalog, data =>
            {
                var entry = data.FindProperty("invaders").GetArrayElementAtIndex(index);
                result = Clone((InvaderBlueprintSO)entry.objectReferenceValue); entry.objectReferenceValue = result;
            });
            Edit(result, data => data.FindProperty("species").objectReferenceValue = species);
            return result;
        }
        [TearDown] public void Cleanup()
        { for (int i = temporary.Count - 1; i >= 0; i--) Object.DestroyImmediate(temporary[i]); temporary.Clear(); }

        [Test]
        public void DifferentRaiderBlueprintsCreateTheirOwnSpeciesAndReloadKeepsExistingBodies()
        {
            var catalog = Catalog(); var human = Species(catalog, "human"); var beast = Species(catalog, "beastfolk");
            var first = Invader(catalog, 0, human); var second = Invader(catalog, 1, beast);
            var world = Create(catalog);
            Assert.That(world.Defense.TryEnter(first.Id, new CellCoord(0, 0), new CellCoord(10, 0)), Is.True);
            Assert.That(world.Defense.TryEnter(second.Id, new CellCoord(23, 0), new CellCoord(12, 0)), Is.True);
            string a = world.Defense.ReadInvader(0).CharacterId, b = world.Defense.ReadInvader(1).CharacterId;
            Assert.That(ReadSpecies(world, a), Is.EqualTo(human.Id)); Assert.That(ReadSpecies(world, b), Is.EqualTo(beast.Id));
            Assert.That(world.Appearance.TryRead(a, out var original), Is.True);
            // A changed producer affects future identities, while a saved body retains its own species and form.
            Edit(first, data => data.FindProperty("species").objectReferenceValue = beast);
            var restored = Reload(world, Create(catalog));
            Assert.That(ReadSpecies(restored, a), Is.EqualTo(human.Id)); Assert.That(ReadSpecies(restored, b), Is.EqualTo(beast.Id));
            Assert.That(restored.Appearance.TryRead(a, out var appearance), Is.True);
            Assert.That(appearance.Form, Is.EqualTo(original.Form)); Assert.That(appearance.Dyes, Is.EqualTo(original.Dyes));
            Assert.That(restored.Defense.TryEnter(first.Id, new CellCoord(0, 0), new CellCoord(11, 0)), Is.True);
            Assert.That(ReadSpecies(restored, restored.Defense.ReadInvader(2).CharacterId), Is.EqualTo(beast.Id));
        }

        [TestCase(false)] [TestCase(true)]
        public void MissingOrUnregisteredSameIdSpeciesRejectsWithoutChangingTheLiveWorld(bool sameId)
        {
            var catalog = Catalog(); var human = Species(catalog, "human");
            var first = Invader(catalog, 0, human); var world = Create(catalog);
            Assert.That(world.Defense.TryEnter(first.Id, new CellCoord(0, 0), new CellCoord(10, 0)), Is.True);
            string actor = world.Defense.ReadInvader(0).CharacterId;
            Edit(first, data => data.FindProperty("species").objectReferenceValue = sameId ? Clone(human) : null);
            Assert.Throws<ArgumentException>(() => Create(catalog));
            Assert.That(world.Defense.ActiveCount, Is.EqualTo(1)); Assert.That(ReadSpecies(world, actor), Is.EqualTo(human.Id));
        }

        [Test]
        public void MixedGarrisonUnitsKeepTheirOwnSpeciesAcrossJsonRestore()
        {
            var catalog = Catalog(); var human = Species(catalog, "human"); var beast = Species(catalog, "beastfolk");
            FortressSiteSO fort = null; GarrisonProfileSO profile = null;
            WorldMapGenerationSO map = null;
            Edit(catalog, data =>
            {
                var entry = data.FindProperty("worldMapGeneration");
                map = Clone((WorldMapGenerationSO)entry.objectReferenceValue); entry.objectReferenceValue = map;
            });
            Edit(map, data =>
            {
                var placements = data.FindProperty("placements");
                for (int i = 0; i < placements.arraySize; i++)
                {
                    var entry = placements.GetArrayElementAtIndex(i).FindPropertyRelative("site");
                    if (entry.objectReferenceValue is FortressSiteSO source && source.Id == HexCampaignTests.Fort)
                    { fort = Clone(source); entry.objectReferenceValue = fort; }
                }
            });
            Assert.That(fort, Is.Not.Null);
            Edit(fort, data =>
            {
                var field = data.FindProperty("garrisonProfile"); profile = Clone((GarrisonProfileSO)field.objectReferenceValue); field.objectReferenceValue = profile;
            });
            Edit(profile, data =>
            {
                var units = data.FindProperty("units"); Assert.That(units.arraySize, Is.GreaterThanOrEqualTo(2));
                for (int i = 0; i < units.arraySize; i++) units.GetArrayElementAtIndex(i).FindPropertyRelative("species").objectReferenceValue = i % 2 == 0 ? human : beast;
            });
            var world = catalog.CreateRegionalWorld(24, 12, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 111);
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            SavedFortGarrison garrison = saved.campaign.fort == fort.Id ? saved.campaign : saved.campaign.otherGarrisons.Single(row => row.fort == fort.Id);
            var before = garrison.guards.ToDictionary(row => row.actor, row => ReadSpecies(world, row.actor));
            Assert.That(before.Values, Does.Contain(human.Id)); Assert.That(before.Values, Does.Contain(beast.Id));
            var restored = Reload(world);
            foreach (var row in before) Assert.That(ReadSpecies(restored, row.Key), Is.EqualTo(row.Value));
        }

        [Test]
        public void CampaignWithoutFirstRaidRoundTripsJsonAndRejectsAWrongPresenceMarker()
        {
            var world = CapitalSupplyTests.CreateWorld();
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(saved.strategicCampaign.hasFirstRaid, Is.False);
            Assert.That(saved.strategicCampaign.firstRaid, Is.Not.Null, "JsonUtility materializes an absent nested class as an empty object.");
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out _, out var reason), Is.True, reason);
            var originalItems = world.CaptureCheckpoint(false).itemInstances.Select(row => (row.id, row.container, row.reservation)).ToArray();
            saved.strategicCampaign.hasFirstRaid = true;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var rejected, out reason), Is.False);
            Assert.That(rejected, Is.Null); Assert.That(reason, Does.Contain("First raid policy presence"));
            Assert.That(world.CaptureCheckpoint(false).itemInstances.Select(row => (row.id, row.container, row.reservation)), Is.EquivalentTo(originalItems));
            saved.version = WorldCheckpoint.CurrentVersion - 1;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out rejected, out reason), Is.False);
            Assert.That(reason, Does.Contain("Unsupported"));
        }

        [Test]
        public void SupplyConvoyUsesItsOwnSpeciesAndReloadKeepsTheSameTravellingPeopleAndCargo()
        {
            var world = CapitalSupplyTests.CreateWorld(escortSpeciesId: "beastfolk");
            string party = null;
            for (int i = 0; i < 2400 && party == null; i++)
            {
                world.Tick(.1, Air);
                party = world.Campaign.Supplies.FirstOrDefault(route => route.Party != null).Party;
            }
            Assert.That(party, Is.Not.Null, "A real supply convoy must leave the producing fort.");
            var before = world.CaptureCheckpoint(false);
            var members = before.travel.parties.Single(row => row.id == party).members;
            Assert.That(members, Is.Not.Empty);
            foreach (string actor in members) Assert.That(ReadSpecies(world, actor), Is.EqualTo("beastfolk"));
            var restored = Reload(world); var after = restored.CaptureCheckpoint(false);
            Assert.That(after.travel.parties.Single(row => row.id == party).members, Is.EquivalentTo(members));
            foreach (string actor in members) Assert.That(ReadSpecies(restored, actor), Is.EqualTo("beastfolk"));
            Assert.That(after.itemInstances.Select(row => (row.id, row.item, row.container, row.reservation)),
                Is.EquivalentTo(before.itemInstances.Select(row => (row.id, row.item, row.container, row.reservation))));
        }

        [Test]
        public void TrainingUsesItsOwnSpeciesAfterCancellationAndReloadWithoutDuplicatingARecruit()
        {
            var world = FortRecruitmentTests.CreateWorld(additionalPersonnel: 1, recruitSpeciesId: "beastfolk");
            world.Tick(.1, Air);
            const string site = HexCampaignTests.Fort;
            Assert.That(world.GarrisonRecruitment.TryRead(site, out var start), Is.True);
            string cancelled = start.Trainee;
            Assert.That(world.GarrisonRecruitment.TrySetPaused(site, true, out var reason), Is.True, reason);
            Assert.That(world.Appearance.TryRead(cancelled, out _), Is.False);
            Assert.That(world.GarrisonRecruitment.TrySetPaused(site, false, out reason), Is.True, reason);
            world.Tick(.1, Air);
            Assert.That(world.GarrisonRecruitment.TryRead(site, out var active), Is.True);
            Assert.That(active.Trainee, Is.Not.EqualTo(cancelled));
            string actor = active.Trainee;
            world = Reload(world); world.Tick(2, Air);
            Assert.That(ReadSpecies(world, actor), Is.EqualTo("beastfolk"));
            Assert.That(world.GarrisonRecruitment.TryRead(site, out var end), Is.True);
            Assert.That(end.Personnel, Is.EqualTo(start.Personnel + 1));
            Assert.That(world.Residents.GetRecentActivity(actor).Where(row => row.Description.Contains("훈련을 마치고")).Sum(row => row.Count), Is.EqualTo(1));
            world = Reload(world);
            Assert.That(world.CaptureCheckpoint(false).fortBodies.Count(row => row.id == actor), Is.EqualTo(1));
            Assert.That(ReadSpecies(world, actor), Is.EqualTo("beastfolk"));
        }
    }
}
