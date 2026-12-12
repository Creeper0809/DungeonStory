using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Authoring;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class BoundaryRefactorVerification
    {
        internal static void Verify(string reportPath)
        {
            using var report = new StreamWriter(reportPath);
            var tools = typeof(FacilityGridAuthoring).Assembly;
            var verification = typeof(GridSandboxVerification).Assembly;
            Assert.That(tools.GetName().Name, Is.EqualTo("DungeonStory.World.Editor"));
            Assert.That(verification.GetName().Name, Is.EqualTo("DungeonStory.World.Verification.Editor"));
            Assert.That(tools.GetReferencedAssemblies().Select(a => a.Name), Does.Not.Contain(verification.GetName().Name));
            Assert.That(tools.GetReferencedAssemblies().Any(a => a.Name.Contains("Tests") || a.Name.StartsWith("nunit", StringComparison.OrdinalIgnoreCase)), Is.False);
            foreach (var domain in new[] { typeof(FacilitySystem).Assembly, typeof(WorkforceSimulation).Assembly })
            {
                var friends = domain.GetCustomAttributes<InternalsVisibleToAttribute>().Select(a => new AssemblyName(a.AssemblyName).Name).ToArray();
                Assert.That(friends, Is.EquivalentTo(new[] { verification.GetName().Name }));
                Assert.That(friends, Does.Not.Contain(typeof(LocalWorldFactoryTests).Assembly.GetName().Name));
            }
            Assert.That(typeof(LocalWorldFactory).Assembly, Is.SameAs(typeof(GridWorld).Assembly));
            Assert.That(typeof(LocalTerrainProfileSO).Assembly, Is.SameAs(typeof(GridWorld).Assembly));
            Assert.That(typeof(GridWorld).Assembly.GetReferencedAssemblies().Select(a => a.Name), Does.Not.Contain(typeof(GridWorldBehaviour).Assembly.GetName().Name));
            report.WriteLine("PASS actual loaded assembly ownership, no tools->verification/tests edge, domain friend restricted to verification, public contracts have no friend, creation has no Presentation dependency.");

            var tests = new LocalWorldFactoryTests();
            tests.CreationCopiesLayoutInputAndNeedsNoPresentationObject();
            tests.InvalidRegionRejectsAndTheSameFactoryCanCreateAValidSize();
            tests.EmptyFactoryDoesNotPublishImplicitContent();
            report.WriteLine("PASS public factory contracts: copied region input, fixed world creation, invalid layout/retry and no implicit content.");

            const string catalog = "Assets/Resources/FacilityArtCatalog.asset";
            string before = ReadAssetValues(catalog);
            PixelEnvironmentAuthoring.Install();
            Assert.That(ReadAssetValues(catalog), Is.EqualTo(before), "Latest art install must retain all entry settings and sprite identities.");
            FacilityGridAuthoring.Apply();
            Assert.That(ReadAssetValues(catalog), Is.EqualTo(before), "Repeated grid application must be idempotent.");
            report.WriteLine("PASS latest art install and repeated apply preserve all serialized catalog settings and GUID/fileID references.");
        }

        private static string ReadAssetValues(string path)
        {
            using var data = new SerializedObject(AssetDatabase.LoadMainAssetAtPath(path));
            var entry = data.GetIterator();
            var values = new StringBuilder();
            while (entry.Next(true))
            {
                if (entry.propertyPath == "m_Script") continue;
                values.Append(entry.propertyPath).Append('=');
                if (entry.propertyType == SerializedPropertyType.ObjectReference)
                {
                    if (entry.objectReferenceValue)
                    {
                        Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(entry.objectReferenceValue, out string guid, out long file), Is.True);
                        values.Append(guid).Append('/').Append(file);
                    }
                }
                else if (entry.propertyType != SerializedPropertyType.Generic)
                    values.Append(entry.boxedValue);
                values.AppendLine();
            }
            return values.ToString();
        }

        internal static GridWorld RestorePreviousWorld(GridWorld current, string reportPath)
        {
            const string path = "Artifacts/QA/Runs/2026-12/RoofJunction/play-02/grid-state.json";
            var previous = JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(path));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(previous, current, out var restored, out var reason), Is.True, reason);
            var roundTrip = GridWorldPersistence.Capture(restored);
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(reportPath),"previous-restored.json"),JsonUtility.ToJson(roundTrip));
            Assert.That(roundTrip.width, Is.EqualTo(previous.width));
            Assert.That(roundTrip.height, Is.EqualTo(previous.height));
            Assert.That(roundTrip.cells, Is.EqualTo(previous.cells));
            Assert.That(roundTrip.vertical, Is.EqualTo(previous.vertical));
            Assert.That(roundTrip.horizontal, Is.EqualTo(previous.horizontal));
            Assert.That(roundTrip.industry.facilities.Select(f => f.id), Is.EquivalentTo(previous.industry.facilities.Select(f => f.id)));
            foreach (var facility in previous.industry.facilities)
            {
                var copy = roundTrip.industry.facilities.Single(f => f.id == facility.id);
                Assert.That(copy.stock.Select(s => (s.item,s.count)), Is.EquivalentTo(facility.stock.Select(s => (s.item,s.count))));
                Assert.That(copy.food.Select(s => (s.item,s.units,s.remaining,s.spoiled)), Is.EquivalentTo(facility.food.Select(s => (s.item,s.units,s.remaining,s.spoiled))));
                Assert.That(copy.units, Is.EqualTo(facility.units));
                Assert.That(copy.definition, Is.EqualTo(facility.definition));
            }
            Assert.That(roundTrip.itemInstances.Select(i => i.id), Is.EquivalentTo(previous.itemInstances.Select(i => i.id)));
            foreach (var item in previous.itemInstances)
            {
                var copy = roundTrip.itemInstances.Single(i => i.id == item.id);
                Assert.That(copy.item, Is.EqualTo(item.item),item.id+" item");
                Assert.That(copy.container, Is.EqualTo(item.container),item.id+" container");
                // ItemInstances.Restore intentionally decodes absent optional strings to null.
                Assert.That(copy.reservation, Is.EqualTo(string.IsNullOrEmpty(item.reservation)?null:item.reservation),item.id+" reservation");
                Assert.That(copy.destination, Is.EqualTo(string.IsNullOrEmpty(item.destination)?null:item.destination),item.id+" destination");
                Assert.That(copy.condition, Is.EqualTo(item.condition).Within(.000001));
            }
            Assert.That(roundTrip.residents.actors.Select(a => a.id), Is.EquivalentTo(previous.residents.actors.Select(a => a.id)));
            foreach(var actor in previous.residents.actors)
            {
                var copy = roundTrip.residents.actors.Single(a => a.id == actor.id);
                Assert.That(copy.needs.Select(n => (n.id,n.value)), Is.EquivalentTo(actor.needs.Select(n => (n.id,n.value))));
            }
            foreach(var worker in previous.construction.workers)
            {
                var copy = roundTrip.construction.workers.Single(w => w.id == worker.id);
                Assert.That(JsonUtility.ToJson(copy.body), Is.EqualTo(JsonUtility.ToJson(worker.body)));
            }
            File.AppendAllText(reportPath,"PASS pre-refactor actual Demo checkpoint restores without terrain regeneration, geometry/resource/individual-item loss or duplicate facilities.\n");
            return restored;
        }
    }
}
