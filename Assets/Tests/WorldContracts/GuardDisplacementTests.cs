using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using DungeonStory.World.Travel;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class GuardDisplacementTests
    {
        internal sealed class Fixture
        {
            private sealed class Roster : IExpeditionRoster
            {
                private readonly HashSet<string> away = new(StringComparer.Ordinal);
                public double Walking(string id) => 1;
                public void AdvanceNeeds(string id, double seconds, bool working) { }
                public bool CanLeave(string id) => !away.Contains(id);
                public bool TryLeave(string id) => away.Add(id);
                public bool TryRestoreAway(string id) => away.Add(id);
                public void Return(string id) => away.Remove(id);
                public bool TryHit(string id, uint seed, double fraction) => true;
                public bool TryReadCondition(string id, out bool down, out bool wounded) { down = wounded = false; return true; }
                public void Record(string id, string detail, (string site, CellCoord cell)? field) { }
            }
            private sealed class Guards : IExpeditionGuards, IExpeditionGuardFormation
            {
                internal bool Defeated;
                private readonly HashSet<string> bound = new(StringComparer.Ordinal);
                public void Bind(string id, string fort, string entry, bool expectExisting, string species = null) => bound.Add(id);
                public void BindFormation(string id,string fort,string entry,IReadOnlyList<string> equipment,bool expectExisting,int equipmentCapacity=8,string species=null) => Bind(id,fort,entry,expectExisting);
                public string SelectAtPost(string id, double seconds, string food, bool foodAvailable, bool bedAvailable, bool working, out string servingActivity)
                { servingActivity = null; return CharacterActionKeys.Patrol; }
                public string BeginRest(string id) => null;
                public bool AdvanceRest(string id, string activity, double seconds, ref double elapsed, out bool completed) { completed = false; return false; }
                public bool TryRead(string id, out ExpeditionGuardCondition state)
                { state = new ExpeditionGuardCondition(Defeated, false, false, Defeated?0:1, 1, 1); return bound.Contains(id); }
                public bool TryHit(string id, uint seed, double fraction) => bound.Contains(id);
                public bool TryEat(string id, string item, string activity, string fort, CellCoord cell) => false;
                public bool CanCapture(string id, string prison, string escort) => false;
                public bool TryCapture(string id, string fort, string escort, CellCoord cell, string prison, out string reason) { reason = "Capture is outside this displacement fixture."; return false; }
                public bool ReturnCaptured(string id, Predicate<string> returningEscort) => false;
                public void RestoreLegacyReadiness(string id, double remainingFraction) { }
            }
            internal readonly ExpeditionSimulation Simulation;
            internal ExpeditionMap Map => Simulation.Map;
            internal bool AcceptsCommands = true;
            private readonly IReadOnlyList<FortDefinition> forts;
            private readonly Guards guardBodies=new();
            private readonly TravelSimulation travel;
            internal void DefeatGuards() => guardBodies.Defeated=true;
            internal Fixture() : this(Array.Empty<FortDefinition>()) { }

            private static FortDefinition[] CompileGuardForts()
            {
                var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
                Assert.That(catalog, Is.Not.Null);
                using var content = new SerializedObject(catalog);
                HashSet<T> Registered<T>(string property) where T : UnityEngine.Object
                {
                    var list = content.FindProperty(property); var result = new HashSet<T>();
                    for (int i = 0; i < list.arraySize; i++) result.Add((T)list.GetArrayElementAtIndex(i).objectReferenceValue);
                    return result;
                }
                var items = Registered<WorldItemSO>("items");
                var species = Registered<CharacterSpeciesSO>("species");
                var sourceMap = (WorldMapGenerationSO)content.FindProperty("worldMapGeneration").objectReferenceValue;
                var forts = CampaignContentCompiler.EnumerateFortSites(sourceMap).ToArray();
                var result = new FortDefinition[forts.Length];
                for (int i = 0; i < forts.Length; i++)
                {
                    var fort = UnityEngine.Object.Instantiate(forts[i]);
                    GarrisonProfileSO garrison = null;
                    try
                    {
                        using var settings = new SerializedObject(fort);
                        settings.FindProperty("recruitmentProfile").objectReferenceValue = null;
                        settings.FindProperty("recruitmentProfiles").arraySize = 0;
                        settings.FindProperty("economyProfile").objectReferenceValue = null;
                        settings.FindProperty("supplyRoutes").arraySize = 0;
                        var roster = settings.FindProperty("garrisonProfile");
                        if (roster.objectReferenceValue)
                        {
                            garrison = UnityEngine.Object.Instantiate((GarrisonProfileSO)roster.objectReferenceValue);
                            roster.objectReferenceValue = garrison;
                            using var units = new SerializedObject(garrison);
                            var rows = units.FindProperty("units");
                            for (int j = 0; j < rows.arraySize; j++) rows.GetArrayElementAtIndex(j).FindPropertyRelative("recruitment").objectReferenceValue = null;
                            units.ApplyModifiedPropertiesWithoutUndo();
                        }
                        settings.ApplyModifiedPropertiesWithoutUndo();
                        result[i] = CampaignContentCompiler.CompileFort(fort, items.Contains, value => species.Contains(value)
                            ? value.Id : throw new ArgumentException("Unregistered guard species."));
                    }
                    finally
                    {
                        if (garrison) UnityEngine.Object.DestroyImmediate(garrison);
                        UnityEngine.Object.DestroyImmediate(fort);
                    }
                }
                return result;
            }
            internal Fixture(IReadOnlyList<FortDefinition> forts)
            {
                var authored = CompileGuardForts().ToDictionary(f => f.Id, StringComparer.Ordinal);
                foreach (var fort in forts) authored[fort.Id] = fort;
                this.forts = authored.Values.ToArray();
                var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
                using var settings = new SerializedObject(catalog);
                var source = settings.FindProperty("travelParties");
                var definitions = new TravelPartySO[source.arraySize];
                for (int i = 0; i < definitions.Length; i++) definitions[i] = (TravelPartySO)source.GetArrayElementAtIndex(i).objectReferenceValue;
                var parties = CampaignContentCompiler.CompileTravelParties(definitions);
                string expeditionId = ((TravelPartySO)settings.FindProperty("expeditionTravel").objectReferenceValue).Id;
                var region = catalog.CreateRegion(111);
                travel = new TravelSimulation(_ => 1);
                travel.Configure(region, parties);
                Simulation = new ExpeditionSimulation(new Roster(), () => AcceptsCommands, guardBodies, travel);
                Simulation.Configure(this.forts, region, parties.Single(p => p.Id == expeditionId));
            }
            internal void Advance(double seconds) { travel.Advance(seconds); Simulation.Advance(seconds); }
            internal void Depart()
            {
                Assert.That(Map.TryDepart(ExpeditionContractTests.Fort, ExpeditionContractTests.ScoutCompany, ExpeditionMode.Direct, out var reason), Is.True, reason);
                for (int i = 0; i < 2000 && Map.Phase != ExpeditionPhase.Siege; i++) Advance(.1);
                Assert.That(Map.Phase, Is.EqualTo(ExpeditionPhase.Siege));
            }
            internal Fixture Reload()
            {
                var next = new Fixture(forts);
                var travelState = JsonUtility.FromJson<TravelCheckpoint>(JsonUtility.ToJson(travel.Capture()));
                next.travel.Restore(travelState);
                next.Simulation.Restore(JsonUtility.FromJson<ExpeditionCheckpoint>(JsonUtility.ToJson(Simulation.Capture())), WorldCheckpoint.CurrentVersion, travelState);
                next.AcceptsCommands = AcceptsCommands;
                return next;
            }
        }
        [Test]
        public void StationaryAndPatrollingGuardsKeepPositionAcrossPullAndReload()
        {
            var f = new Fixture();
            f.Depart();
            var guards = f.Map.Guards.ToArray(); Assert.That(guards.Length, Is.GreaterThanOrEqualTo(2));
            Assert.That(guards.Any(g => g.IsPatrol), Is.True);
            Assert.That(guards.Any(g => !g.IsPatrol), Is.True);
            foreach (var original in guards)
            {
                var before = f.Map.Guards.Single(g => g.Id == original.Id);
                bool moved = false;
                foreach (int direction in new[] { -1, 1 })
                {
                    var toward = new CellCoord(before.Cell.X + direction, before.Cell.Y);
                    if (!f.Simulation.TryPull(ExpeditionContractTests.Fort, before.Id, toward)) continue;
                    moved = true;
                    Assert.That(f.Map.Guards.Single(g => g.Id == before.Id).Cell, Is.EqualTo(toward));
                    f = f.Reload();
                    Assert.That(f.Map.Guards.Single(g => g.Id == before.Id).Cell, Is.EqualTo(toward));
                    break;
                }
                Assert.That(moved, Is.True, "Fixture guard must have an adjacent walkable cell.");
            }
            var guard = f.Map.Guards.First();
            Assert.That(f.Simulation.TryPull(ExpeditionContractTests.Fort, guard.Id, guard.Cell), Is.False);
            Assert.That(f.Map.Guards.First(g => g.Id == guard.Id).Cell, Is.EqualTo(guard.Cell));
            for (int i = 0; i < 10; i++) f.Advance(.1);
            Assert.DoesNotThrow(() => f.Reload());
        }
    }
}

