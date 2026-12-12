using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class WorldSiteCapabilitiesContractTests
    {
        private readonly List<UnityEngine.Object> content = new();
        private T New<T>() where T : ScriptableObject
        { var value = ScriptableObject.CreateInstance<T>(); content.Add(value); return value; }
        private T Clone<T>(T source) where T : UnityEngine.Object
        { var value = UnityEngine.Object.Instantiate(source); content.Add(value); return value; }
        private static T Actual<T>() where T : UnityEngine.Object => AssetDatabase.FindAssets("t:" + typeof(T).Name, new[] { "Assets/Settings/World" })
            .Select(AssetDatabase.GUIDToAssetPath).Select(AssetDatabase.LoadAssetAtPath<T>).First(value => value);
        private static void Edit(UnityEngine.Object value, Action<SerializedObject> change)
        { using var data = new SerializedObject(value); change(data); data.ApplyModifiedPropertiesWithoutUndo(); }
        private static T Reference<T>(UnityEngine.Object value, string field) where T : UnityEngine.Object
        { using var data = new SerializedObject(value); return (T)data.FindProperty(field).objectReferenceValue; }
        private static void SetRef(UnityEngine.Object value, string field, UnityEngine.Object target) =>
            Edit(value, data => data.FindProperty(field).objectReferenceValue = target);
        [TearDown] public void Cleanup()
        { foreach (var value in content) UnityEngine.Object.DestroyImmediate(value); content.Clear(); }
        private CampaignFactionSO Faction(string id)
        {
            var faction = New<CampaignFactionSO>();
            Edit(faction, data => { data.FindProperty("id").stringValue = id; data.FindProperty("label").stringValue = id; });
            return faction;
        }
        private WorldCountrySO Country(CampaignFactionSO faction)
        {
            var country = New<WorldCountrySO>();
            Edit(country, data => { data.FindProperty("id").stringValue = "country:site-test"; data.FindProperty("label").stringValue = "검사 국가"; data.FindProperty("faction").objectReferenceValue = faction; });
            return country;
        }
        private void Site(WorldSiteSO site, string id, bool attack, bool caravan, bool patron, WorldCountrySO country = null, CampaignFactionSO owner = null)
        {
            Edit(site, data =>
            {
                data.FindProperty("id").stringValue = id; data.FindProperty("label").stringValue = id + " 표시";
                data.FindProperty("attackTarget").boolValue = attack;
                data.FindProperty("allowsCaravanOrigin").boolValue = caravan; data.FindProperty("allowsPatronHome").boolValue = patron;
                data.FindProperty("country").objectReferenceValue = country; data.FindProperty("ownerFaction").objectReferenceValue = owner;
            });
        }
        private WorldMapGenerationSO Map(params WorldSiteSO[] sites)
        {
            // Keep the authored terrain configuration; isolate placements and routes only on this temporary clone.
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var map = Clone(Reference<WorldMapGenerationSO>(catalog, "worldMapGeneration"));
            Edit(map, data =>
            {
                data.FindProperty("settlementPlacements").arraySize = 0;
                data.FindProperty("patronRoutes").arraySize = 0;
                var list = data.FindProperty("placements"); list.arraySize = sites.Length;
                for (int i = 0; i < sites.Length; i++)
                {
                    var row = list.GetArrayElementAtIndex(i); row.FindPropertyRelative("site").objectReferenceValue = sites[i];
                    row.FindPropertyRelative("minDistance").intValue = 1; row.FindPropertyRelative("maxDistance").intValue = 4;
                    row.FindPropertyRelative("primaryObjective").boolValue = false;
                }
            });
            return map;
        }
        private static HexWorld Generate(WorldMapGenerationSO map) => HexWorld.Generate(CampaignContentCompiler.CompileWorldMap(map, _ => true, out _), 111);

        [Test]
        public void CountryFortAndTwoSitesSharingItsBattlefieldKeepTheirOwnIdentityAndCapabilitiesAcrossJson()
        {
            var country = Country(Faction("faction:country")); var owner = Faction("faction:occupier");
            var template = Clone(Actual<FortressSiteSO>());
            Site(template, "site:fort", true, false, true, country, owner);
            var first = New<WorldSettlementSO>(); Site(first, "site:first", true, true, true, country, owner);
            var second = New<WorldSettlementSO>(); Site(second, "site:second", true, false, false, country, owner);
            SetRef(first, "battlefieldTemplate", template); SetRef(second, "battlefieldTemplate", template);
            Assert.That(first.Battlefield, Is.SameAs(template)); Assert.That(template.Battlefield, Is.SameAs(template));
            var map = Map(template, first, second);
            Assert.That(CampaignContentCompiler.EnumerateSites(map), Is.EquivalentTo(new WorldSiteSO[] { template, first, second }));
            var definition = CampaignContentCompiler.CompileWorldMap(map, _ => true, out var forts);
            Assert.That(forts.Select(fort => fort.Id), Is.EquivalentTo(new[] { template.Id, first.Id, second.Id }));
            foreach (var site in new WorldSiteSO[] { template, first, second })
            {
                var fort = forts.Single(value => value.Id == site.Id);
                Assert.That(fort.Label, Is.EqualTo(site.Label)); Assert.That(fort.OwnerFaction, Is.EqualTo("faction:occupier"));
                var direct = CampaignContentCompiler.CompileFort(site, _ => true);
                Assert.That((direct.Id, direct.Label), Is.EqualTo((site.Id, site.Label)));
            }
            var world = HexWorld.Generate(definition, 111);
            Assert.That(world.Sites.Single(site => site.Id == template.Id).AllowsPatronHome, Is.True);
            Assert.That(world.Sites.Single(site => site.Id == first.Id).AllowsCaravanOrigin, Is.True);
            Assert.That(world.Sites.Single(site => site.Id == second.Id).AllowsCaravanOrigin, Is.False);
            var saved = JsonUtility.FromJson<HexWorldCheckpoint>(JsonUtility.ToJson(world.Capture()));
            Assert.That(saved.Version, Is.EqualTo(4));
            var restored = HexWorld.Restore(saved);
            Assert.That(restored.Countries.Single().FactionId, Is.EqualTo("faction:country"));
            foreach (var site in world.Sites)
            {
                var copy = restored.Sites.Single(value => value.Id == site.Id);
                Assert.That(copy.OwnerFactionId, Is.EqualTo("faction:occupier"));
                Assert.That((copy.Cell, copy.CountryId, copy.IsAttackTarget, copy.AllowsCaravanOrigin, copy.AllowsPatronHome),
                    Is.EqualTo((site.Cell, country.Id, true, site.AllowsCaravanOrigin, site.AllowsPatronHome)));
            }
            saved.Version = 3; Assert.Throws<ArgumentException>(() => HexWorld.Restore(saved));
            Assert.That(world.Sites.Count, Is.EqualTo(3));
        }

        [Test]
        public void NeutralSettlementCanStartCaravansAndAttackableFortCanHostPatronsWhenExplicitlyAllowed()
        {
            var neutral = New<WorldSettlementSO>(); Site(neutral, "site:neutral", false, true, false);
            var caravan = Clone(Actual<CaravanRouteSO>()); SetRef(caravan, "origin", neutral);
            Assert.That(CampaignContentCompiler.CompileCaravanRoutes(new[] { caravan }, item => item.Id).Length, Is.EqualTo(1));
            var map = Generate(Map(neutral));
            Assert.That(map.Sites.Single().CountryId, Is.Null); Assert.That(map.Sites.Single().AllowsCaravanOrigin, Is.True);
            var neutralRestored = HexWorld.Restore(JsonUtility.FromJson<HexWorldCheckpoint>(JsonUtility.ToJson(map.Capture())));
            Assert.That(neutralRestored.Sites.Single().OwnerFactionId, Is.Null);
            Edit(neutral, data => data.FindProperty("allowsCaravanOrigin").boolValue = false);
            Assert.Throws<ArgumentException>(() => CampaignContentCompiler.CompileCaravanRoutes(new[] { caravan }, item => item.Id));
            var fort = Clone(Actual<FortressSiteSO>()); Site(fort, "site:patron-fort", true, false, true);
            var route = Clone(Actual<PatronRouteSO>()); SetRef(route, "settlement", fort);
            Assert.That(CampaignContentCompiler.CompilePatronRoutes(new[] { route }).Single().HomeSite, Is.EqualTo(fort.Id));
            Edit(fort, data => data.FindProperty("allowsPatronHome").boolValue = false);
            Assert.Throws<ArgumentException>(() => CampaignContentCompiler.CompilePatronRoutes(new[] { route }));
        }

        [Test]
        public void RegionalFactoryDispatchesActualCaravanPeopleFromAnAllowedNeutralSettlement()
        {
            var original = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var catalog = Clone(original);
            var map = Clone(Reference<WorldMapGenerationSO>(catalog, "worldMapGeneration"));
            CaravanRouteSO route;
            using (var fields = new SerializedObject(catalog))
                route = Clone((CaravanRouteSO)fields.FindProperty("caravanRoutes").GetArrayElementAtIndex(0).objectReferenceValue);
            var party = Reference<TravelPartySO>(route, "party");
            var source = CampaignContentCompiler.EnumerateSites(map).OfType<WorldSettlementSO>().First();
            var neutral = Clone(source);
            Edit(neutral, data =>
            {
                data.FindProperty("attackTarget").boolValue = false;
                data.FindProperty("allowsCaravanOrigin").boolValue = true;
            });
            Edit(map, data =>
            {
                var placements = data.FindProperty("placements"); int replaced = 0;
                for (int i = 0; i < placements.arraySize; i++)
                {
                    var site = placements.GetArrayElementAtIndex(i).FindPropertyRelative("site");
                    if (site.objectReferenceValue != source) continue;
                    site.objectReferenceValue = neutral; replaced++;
                }
                Assert.That(replaced, Is.EqualTo(1));
            });
            SetRef(route, "origin", neutral); SetRef(catalog, "worldMapGeneration", map);
            Edit(catalog, data => data.FindProperty("caravanRoutes").GetArrayElementAtIndex(0).objectReferenceValue = route);
            var world = catalog.CreateRegionalWorld(32, 9, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 111);
            var origin = world.Campaign.Region.Sites.Single(site => site.Id == neutral.Id);
            Assert.That(origin.IsAttackTarget, Is.False);
            var caravan = Reference<TradeCaravanSO>(route, "caravan");
            Assert.That(world.Trade.TryRequestVisit(caravan.Id, new CellCoord(0, 0), out var reason), Is.True, reason);
            var saved = GridWorldPersistence.Capture(world);
            var travelling = saved.travel.parties.Single(value => value.definition == party.Id);
            Assert.That(new HexCoord(travelling.originQ, travelling.originR), Is.EqualTo(origin.Cell));
            Assert.That(travelling.members, Is.Not.Empty);
            foreach (var member in travelling.members) Assert.That(world.Bodies.TryReadCombatVitals(member, out _), Is.True, member);
            Edit(neutral, data => data.FindProperty("allowsCaravanOrigin").boolValue = false);
            Assert.Throws<ArgumentException>(() => catalog.CreateRegionalWorld(32, 9, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 111));
            Assert.That(world.Campaign.Region.Sites.Single(site => site.Id == neutral.Id).AllowsCaravanOrigin, Is.True);
            var unchanged = GridWorldPersistence.Capture(world).travel.parties.Single(value => value.id == travelling.id);
            Assert.That(unchanged.members, Is.EqualTo(travelling.members));
            Assert.That((unchanged.originQ, unchanged.originR), Is.EqualTo((travelling.originQ, travelling.originR)));
        }

        [Test]
        public void MissingBattlefieldNonAttackPrimaryAndConflictingCountryReferencesAreRejected()
        {
            var site = New<WorldSettlementSO>(); Site(site, "site:no-layout", true, false, false);
            var map = Map(site);
            Assert.Throws<ArgumentException>(() => Generate(map));
            Edit(site, data => data.FindProperty("attackTarget").boolValue = false);
            Edit(map, data => data.FindProperty("placements").GetArrayElementAtIndex(0).FindPropertyRelative("primaryObjective").boolValue = true);
            Assert.Throws<ArgumentException>(() => Generate(map));
            var country = Country(Faction("faction:country")); var duplicate = Clone(country);
            var first = New<WorldSettlementSO>(); Site(first, "site:one", false, false, false, country);
            var second = New<WorldSettlementSO>(); Site(second, "site:two", false, false, false, duplicate);
            Assert.Throws<ArgumentException>(() => Generate(Map(first, second)));
            Assert.That(Generate(Map(first)).Countries.Single().Id, Is.EqualTo(country.Id));
        }
    }
}
