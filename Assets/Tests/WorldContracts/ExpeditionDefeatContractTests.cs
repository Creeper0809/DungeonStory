using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Travel;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ExpeditionDefeatContractTests
    {
        private const string Scout = HexCampaignTests.Scout, Fort = HexCampaignTests.Fort;
        private const string Sword = "equipment-item:weapon:longsword", Opener = "구조대 선봉", Rescuer = "구조대 본대", Reserve = "생존 예비대";
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        private readonly List<UnityEngine.Object> content = new();
        [TearDown] public void Cleanup() { foreach (var value in content) UnityEngine.Object.DestroyImmediate(value); content.Clear(); }
        private static void Until(GridWorld world, Func<bool> done, string reason)
        {
            for (int i = 0; i < 2400 && !done(); i++) world.Tick(.1, Air);
            Assert.That(done(), Is.True, reason + " / " + world.Campaign.Phase);
        }
        private static void Add(GridWorld world, string id, int x)
        {
            Assert.That(world.Construction.Workforce.TryAdd(id, new CellCoord(x, 0), 8), Is.True);
            Assert.That(world.Residents.TryEnroll(id), Is.True);
            Assert.That(world.TryGrantStartingEquipmentForSetup(id, new[] { Sword }), Is.True);
        }
        private static void Depart(GridWorld world, params string[] crew)
        {
            Assert.That(world.Campaign.TryDepart(Fort, crew, ExpeditionMode.Direct, out var reason), Is.True, reason);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Siege, "실제 요새 도착");
        }
        private static string GateApproach(GridWorld world) => world.Campaign.Forts.Single(fort => fort.Id == Fort)
            .Entrances.First(entry => !entry.RequiresGate && entry.TargetsGate).Id;
        private static void Down(GridWorld world, string actor)
        {
            bool hit = false;
            // Public combat damage mutates the actual participant body, including off-site residents and guards.
            for (uint seed = 1; seed <= 128; seed++)
            {
                Assert.That(world.Bodies.TryReadCombatVitals(actor, out var vitals), Is.True);
                if (vitals.Consciousness <= 0) break;
                hit |= world.TryApplyCombatHitForSetup(actor, seed, .5, out _);
            }
            Assert.That(hit, Is.True, actor);
            Assert.That(world.Bodies.TryReadCombatVitals(actor, out var final) && final.Consciousness <= 0, Is.True, actor);
        }
        private static (string slot, double health)[] Parts(GridWorld world, string actor) => Enumerable.Range(0, world.Bodies.GetPartCount(actor))
            .Select(index => { Assert.That(world.Bodies.TryReadPart(actor, index, out var part), Is.True); return (part.Id, part.Health); }).ToArray();
        private static List<TravelPartyView> Captives(GridWorld world)
        { var parties = new List<TravelPartyView>(); world.CollectCapturedParties(parties); return parties; }
        private static int CaptureRecords(GridWorld world, string actor) => world.Residents.GetRecentActivity(actor)
            .Where(row => row.Description.Contains("쓰러져") && row.Description.Contains("포로")).Sum(row => row.Count);
        private static void CheckItem(GridWorld world, string actor, string instance)
        {
            Assert.That(world.IndividualItems.TryRead(instance, out var item), Is.True);
            Assert.That(item.Item, Is.EqualTo(Sword));
            Assert.That(item.Container, Is.EqualTo(IndividualContainerKey.Character(actor)));
            Assert.That(item.Condition, Is.EqualTo(1));
            Assert.That(world.EquipmentQuery.ReadLoadout(actor).Select(row => row.Instance), Does.Contain(instance));
            var save = ResidentNeedTests.Save(world);
            Assert.That(save.itemInstances.Count(row => row.id == instance), Is.EqualTo(1));
            Assert.That(save.construction.workers.Count(row => row.id == actor), Is.EqualTo(1));
        }

        [Test]
        public void DefeatedResidentsKeepBodiesAndEquipmentAcrossCaptivityAndActualRescue()
        {
            var world = HexCampaignTests.NewGame(111);
            Assert.That(world.TryGrantStartingEquipmentForSetup(Scout, new[] { Sword }), Is.True);
            string sword = world.EquipmentQuery.ReadLoadout(Scout).Single(row => row.Definition.Item == Sword).Instance;
            Add(world, Opener, 3); Add(world, Rescuer, 4);
            Depart(world, Scout);
            Assert.That(world.Campaign.Guards.Any(guard => !guard.Down), Is.True);
            Assert.That(world.Campaign.TryDeploy(GateApproach(world), new[] { Scout }, ExpeditionOrder.OpenGateQuietly, out var reason), Is.True, reason);
            Down(world, Scout);
            world.Tick(.1, Air);
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Home));
            Assert.That(world.Campaign.Members, Is.Empty);
            var captive = Captives(world).Single(party => party.Members.Contains(Scout));
            Assert.That(captive.IsCaptive, Is.True); Assert.That(captive.CaptureSite, Is.EqualTo(Fort));
            Assert.That(world.Campaign.CaptivesAt(Fort), Is.EqualTo(1));
            Assert.That(captive.Members, Is.EqualTo(new[] { Scout }));
            Assert.That(captive.CaptorFaction, Is.EqualTo(world.Campaign.Forts.Single(fort => fort.Id == Fort).OwnerFaction));
            Assert.That(world.TryReadActorCell(Scout, out _), Is.False);
            Assert.That(world.Campaign.CanDepart(Scout), Is.False);
            var wounded = Parts(world, Scout); CheckItem(world, Scout, sword);
            Assert.That(CaptureRecords(world, Scout), Is.EqualTo(1));
            for (int i = 0; i < 2; i++)
            {
                world = HexCampaignTests.Reload(world);
                var actual = Parts(world, Scout);
                Assert.That(actual.Select(part => part.slot), Is.EqualTo(wounded.Select(part => part.slot)));
                for (int part = 0; part < actual.Length; part++)
                    Assert.That(actual[part].health, Is.EqualTo(wounded[part].health).Within(1e-9), actual[part].slot);
                CheckItem(world, Scout, sword);
                Assert.That(CaptureRecords(world, Scout), Is.EqualTo(1));
                Assert.That(Captives(world).Single(party => party.Id == captive.Id).Members, Is.EqualTo(new[] { Scout }));
                Assert.That(world.TryReadActorCell(Scout, out _), Is.False);
            }
            Depart(world, Opener, Rescuer);
            var guards = world.Campaign.Guards.Where(guard => !guard.Captured && !guard.Recruited).Select(guard => guard.Id).ToArray();
            Assert.That(guards, Is.Not.Empty);
            foreach (string guard in guards) Down(world, guard);
            world.Tick(.1, Air);
            Assert.That(world.Campaign.Guards.All(guard => guard.Down || guard.Captured || guard.Recruited), Is.True);
            Assert.That(world.Campaign.TryDeploy(GateApproach(world), new[] { Opener }, ExpeditionOrder.OpenGateQuietly, out reason), Is.True, reason);
            Until(world, () => world.Campaign.IsGateOpen(Fort), "구조대의 실제 개문");
            string assault = world.Campaign.Forts.Single(fort => fort.Id == Fort).Entrances.First(entry => entry.RequiresGate).Id;
            Assert.That(world.Campaign.TryDeploy(assault, new[] { Rescuer }, ExpeditionOrder.Assault, out reason), Is.True, reason);
            Until(world, () => world.Campaign.IsCaptured(Fort), "실제 피해로 제압한 수비대와 요새 점령");
            var recovered = Captives(world).Single(party => party.Id == captive.Id);
            Assert.That(recovered.IsCaptive, Is.False); Assert.That(recovered.Following, Is.EqualTo(world.Campaign.TravelPartyId));
            world = HexCampaignTests.Reload(world); CheckItem(world, Scout, sword);
            Assert.That(world.Campaign.TryTransferHome(out reason), Is.True, reason);
            world = HexCampaignTests.Reload(world);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Home && world.TryReadActorCell(Scout, out _), "포로 구조 후 같은 인물의 귀환");
            CheckItem(world, Scout, sword);
            Assert.That(Captives(world).Any(party => party.Members.Contains(Scout)), Is.False);
            Assert.That(world.Residents.EnrolledResidents.Count(id => id == Scout), Is.EqualTo(1));
            Assert.That(CaptureRecords(world, Scout), Is.EqualTo(1));
        }

        [Test]
        public void OneLivingReserveKeepsTheSiegeActive()
        {
            var world = HexCampaignTests.NewGame(222); Add(world, Reserve, 3);
            Depart(world, Scout, Reserve);
            Assert.That(world.Campaign.TryDeploy(GateApproach(world), new[] { Scout }, ExpeditionOrder.OpenGateQuietly, out var reason), Is.True, reason);
            Down(world, Scout); world.Tick(.1, Air);
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Siege));
            Assert.That(world.Campaign.Members.Single(member => member.Id == Scout).Down, Is.True);
            Assert.That(world.Campaign.Members.Single(member => member.Id == Reserve).Down, Is.False);
            Assert.That(Captives(world), Is.Empty);
        }

        [Test]
        public void StaffedFortRequiresItsRegisteredOwnerFactionReference()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            using var data = new SerializedObject(catalog);
            T[] Registered<T>(string name) where T : UnityEngine.Object => Enumerable.Range(0, data.FindProperty(name).arraySize)
                .Select(index => (T)data.FindProperty(name).GetArrayElementAtIndex(index).objectReferenceValue).ToArray();
            var items = Registered<WorldItemSO>("items"); var species = Registered<CharacterSpeciesSO>("species");
            var map = (WorldMapGenerationSO)data.FindProperty("worldMapGeneration").objectReferenceValue;
            var original = CampaignContentCompiler.EnumerateFortSites(map).Single(fort => fort.Id == Fort);
            var copy = UnityEngine.Object.Instantiate(original); content.Add(copy);
            using var fortData = new SerializedObject(copy);
            var owner = (CampaignFactionSO)fortData.FindProperty("ownerFaction").objectReferenceValue;
            Assert.That(owner, Is.Not.Null);
            fortData.FindProperty("ownerFaction").objectReferenceValue = null; fortData.ApplyModifiedPropertiesWithoutUndo();
            Assert.Throws<ArgumentException>(() => CampaignContentCompiler.CompileFort(copy, items.Contains, value => species.Contains(value) ? value.Id : throw new ArgumentException("미등록 종족")));
            var duplicate = UnityEngine.Object.Instantiate(owner); content.Add(duplicate);
            var parties = Registered<TravelPartySO>("travelParties");
            using (var duplicateData = new SerializedObject(duplicate))
                Assert.That(duplicateData.FindProperty("id").stringValue, Is.EqualTo(CampaignContentCompiler.ResolveFaction(owner, parties)));
            fortData.FindProperty("ownerFaction").objectReferenceValue = duplicate; fortData.ApplyModifiedPropertiesWithoutUndo();
            Assert.Throws<ArgumentException>(() => CampaignContentCompiler.CompileFort(copy, items.Contains,
                value => species.Contains(value) ? value.Id : throw new ArgumentException("미등록 종족"),
                value => CampaignContentCompiler.ResolveFaction(value, parties)));
        }
    }
}
