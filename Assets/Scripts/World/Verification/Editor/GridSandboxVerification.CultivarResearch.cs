using System;
using System.IO;
using System.Linq;
using System.Text;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Content;
using DungeonStory.World.Cultivation;
using DungeonStory.World.Environment;
using DungeonStory.World.Residents;
using DungeonStory.World.Liquids;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Trade;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        public static void VerifyCultivarResearchBatch()
        {
            const string destination = "Artifacts/QA/Runs/2026-12/CultivarResearch/integration-report.txt";
            var report = new StringBuilder("Controlled authored-content integration; existing cultivation fixture freezes need decay. Actual resident AI performs cultivation, delivery and research. No Player rendering/performance claim.\n");
            try
            {
                CultivarResearchAuthoring.Apply();
                ResearchContractTests.ResearchSampleIsSubmittedOnceAcrossCancellationAndRestore();
                ResearchContractTests.SampleSubmissionRechecksInventoryAndRejectsInvalidProgressAtomically();
                var contracts = new CultivationContractTests();
                contracts.BasicSeedlessCropHarvestsAndSowsAgainWithoutResearchOrSeedStock();
                contracts.SpecialCropRequiresKnowledgeForSingleAndMultiSelectionAndKeepsUnlockedPlansAfterRestore();
                report.AppendLine("PASS four public contract tests.");
                foreach (string path in new[] { "Assets/Settings/World/SandboxContent/WorldCatalog.asset", "Assets/Settings/World/Demo/DemoCatalog.asset" })
                {
                    var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(path);
                    Assert.That(catalog, Is.Not.Null, path);
                    var candidate = catalog.CreateWorld(24, 1, new CellData(TerrainKind.Ground, CellArea.Interior),
                        naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water"), null, null, null));
                    var grain = candidate.Crops.Definitions.Single(d => d.FacilityDefinition == "soil-planter").Slots[0].Crops[0];
                    var mushroom = candidate.Crops.Definitions.Single(d => d.FacilityDefinition == "mushroom-bed").Slots[0].Crops[0];
                    Assert.That(grain.Seeds, Is.Empty); Assert.That(grain.RequiredResearch, Is.Null);
                    Assert.That(candidate.Crops.CanGrow(grain.Id, out _), Is.True);
                    Assert.That(mushroom.Seeds, Is.Empty);
                    Assert.That(candidate.Crops.CanGrow(mushroom.Id, out _), Is.False);
                    Assert.That(candidate.Research.Projects.Single(d => d.Id == mushroom.RequiredResearch).Materials.Select(m => m.Item),
                        Is.EqualTo(new[] { "seed:mushroom-spores" }));
                    report.AppendLine("PASS CreateWorld authored gates: " + path);
                }
                var world = CultivationWorld(24, false);
                var ambient = new EnvironmentStepInputs(20, 0).WithSources(new[]
                { new EnvironmentSource(new CellCoord(11, 0), EnvironmentChannels.Light, 100, 3, "qa-cultivar-light") });
                void Place(string id, string definition, int x) => Assert.That(world.Facilities.TryPlaceForSetup(id, definition,
                    new CellCoord(x, 0), 0, out var error), Is.True, error);
                void Until(Func<bool> done, string message)
                {
                    for (int i = 0; i < 2400 && !done(); i++) CultivationTick(world, .25, ambient);
                    Assert.That(done(), Is.True, message);
                }
                CultivationPlotView Plot(string facility)
                {
                    Assert.That(world.Crops.TryRead(facility, "slot-1", out var plot), Is.True);
                    return plot;
                }
                int Stock(string item)
                {
                    Assert.That(world.Facilities.TryGetSnapshot("cultivar-store", out var store), Is.True);
                    return store.Inventory.Count(item);
                }
                Place("cultivar-store", "warehouse", 19);
                Place("cultivar-grain", "soil-planter", 10);
                Place("cultivar-mushroom", "mushroom-bed", 4);
                Place("cultivar-bench", "research-bench", 15);
                Place("cultivar-core", "dungeon-core", 22);
                Assert.That(world.Facilities.TryDepositItem("cultivar-store", "raw-water", 40), Is.True);
                Assert.That(world.Facilities.TryDepositItem("cultivar-store", "ingot", 4), Is.True);
                var basic = world.Crops.Definitions.Single(d => d.FacilityDefinition == "soil-planter").Slots[0].Crops[0];
                var special = world.Crops.Definitions.Single(d => d.FacilityDefinition == "mushroom-bed").Slots[0].Crops[0];
                Assert.That(world.Crops.TrySelectCrop("cultivar-mushroom", "slot-1", special.Id, out _), Is.False);
                Assert.That(world.Crops.TrySelectCrop("cultivar-grain", "slot-1", basic.Id, out var reason), Is.True, reason);
                Until(() => Plot("cultivar-grain").Harvests >= 1, "Real AI did not harvest seedless grain.");
                Until(() => Plot("cultivar-grain").GrowingCrop == basic.Id, "Real AI did not repeat seedless grain sowing.");
                Assert.That(Stock("seed:grain"), Is.Zero);
                Assert.That(world.Crops.TrySelectCrop("cultivar-grain", "slot-1", null, out _), Is.True);
                report.AppendLine("PASS actual AI seedless grain harvest and repeat sow; no seed stock provided.");
                var merchant = world.Trade.Definitions.First(d => d.Offers.Any(o => o.Item == "seed:mushroom-spores" && o.Direction == TradeDirection.Buy));
                Assert.That(world.Trade.TryRequestVisit(merchant.Id, new CellCoord(0, 0), out reason), Is.True, reason);
                Until(() => world.Trade.ActiveId == merchant.Id, "Actual merchant did not arrive.");
                Assert.That(world.Trade.VisitingOffers.Single(o => o.Item == "ingot" && o.Direction == TradeDirection.Sell).UnitPrice, Is.EqualTo(7));
                Assert.That(world.Trade.TrySell("ingot", 4, "cultivar-store", out reason), Is.True, reason);
                Until(() => world.Trade.Pending("ingot") == 0 && world.Trade.Balance >= 28, "AI shipment did not settle four ingots.");
                long balance = world.Trade.Balance;
                Assert.That(world.Trade.TryBuy("seed:mushroom-spores", 1, out reason), Is.True, reason);
                Assert.That(world.Trade.Balance, Is.EqualTo(balance - 20));
                Assert.That(world.Construction.Ground.PileSnapshots.Sum(pile => pile.Inventory.Count("seed:mushroom-spores")), Is.EqualTo(1));
                Assert.That(world.Research.CanQueue(special.RequiredResearch, out _), Is.False,
                    "Ground purchase requires normal transport into a stock supply before research submission.");
                Assert.That(world.Facilities.TryRequestStock("cultivar-store", "seed:mushroom-spores", 1), Is.True);
                Until(() => Stock("seed:mushroom-spores") == 1, "AI did not carry the purchased sample from ground to warehouse.");
                Assert.That(world.Facilities.TryRequestStock("cultivar-store", "seed:mushroom-spores", 0), Is.True);
                Assert.That(world.Research.TryQueue(special.RequiredResearch, out reason), Is.True, reason);
                Assert.That(Stock("seed:mushroom-spores"), Is.Zero);
                Assert.That(world.Research.TryRemove(special.RequiredResearch), Is.True);
                world = CultivationReload(world);
                Assert.That(world.Research.TryQueue(special.RequiredResearch, out reason), Is.True, reason);
                Assert.That(Stock("seed:mushroom-spores"), Is.Zero);
                foreach (string resident in Growers)
                    Assert.That(world.Residents.TrySetWorkPriority(resident, ResidentWorkKinds.Research, 1), Is.True);
                Until(() => world.Research.HasKnowledge(special.RequiredResearch), "AI researcher did not complete the paid sample research.");
                Assert.That(world.Research.CompletionLog.Count(c => c.ProjectId == special.RequiredResearch), Is.EqualTo(1));
                Assert.That(world.Crops.CanGrow(special.Id, out _), Is.True);
                Assert.That(world.Crops.TrySelectCrop("cultivar-mushroom", "slot-1", special.Id, out reason), Is.True, reason);
                Until(() => Plot("cultivar-mushroom").Harvests >= 1, "Unlocked mushroom was not harvested by resident AI.");
                // This authored mushroom regrows after harvesting. Clear it through the public
                // player command to prove that a new planting also needs no additional sample.
                Assert.That(world.Crops.TryClearPlant("cultivar-mushroom", "slot-1", out reason), Is.True, reason);
                Until(() => Plot("cultivar-mushroom").GrowingCrop == special.Id, "Unlocked mushroom did not repeat sow without another sample.");
                world = CultivationReload(world);
                Assert.That(world.Crops.CanGrow(special.Id, out _), Is.True);
                Assert.That(Plot("cultivar-mushroom").SelectedCrop, Is.EqualTo(special.Id));
                Assert.That(Plot("cultivar-mushroom").Repeat, Is.True);
                Assert.That(Stock("seed:mushroom-spores"), Is.Zero);
                report.AppendLine("PASS ingot4 sale at7 settled by AI -> sample1 purchase at20 -> ground-to-warehouse AI haul -> one submission -> cancellation/JSON/requeue -> AI research -> mushroom harvest/repeat -> JSON knowledge/plan retained.");
                report.AppendLine("Ground itself is not a research submission source; normal warehouse transport is required and verified. Content authoring and CreateWorld covered both catalogs; actual operating chain covered Sandbox.");
                Directory.CreateDirectory(Path.GetDirectoryName(destination)); File.WriteAllText(destination, report.ToString());
                Debug.Log("CULTIVAR_INTEGRATION=PASS\n" + report);
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                report.AppendLine("FAIL " + error);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)); File.WriteAllText(destination, report.ToString());
                Debug.LogException(error); EditorApplication.Exit(1);
            }
        }
    }
}
