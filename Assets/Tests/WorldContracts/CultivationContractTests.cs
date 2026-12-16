using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Cultivation;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class CultivationContractTests
    {
        private sealed class AuthoredClimate : ICultivationConditions
        {
            internal double Temperature = 28, Light = 70;
            public bool TryRead(string channel, CellCoord cell, out double value)
            {
                value = channel == EnvironmentChannels.Temperature ? Temperature : Light;
                return channel == EnvironmentChannels.Temperature || channel == EnvironmentChannels.Light;
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AuthoredSunGrainSurvivesWateredSummerDayAndNightButDiesInExtremeHeat(bool extremeHeat)
        {
            var world = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(
                "Assets/Settings/World/SandboxContent/WorldCatalog.asset").CreateWorld(8, 3,
                new CellData(TerrainKind.Ground, CellArea.Exterior));
            var crop = world.Crops.Definitions.SelectMany(site => site.Slots).SelectMany(slot => slot.Crops)
                .First(definition => definition.Id == "sun-grain");
            var resources = new Resources(12, new[] { new InventoryStack(crop.WaterItem, crop.WaterUnits) });
            var climate = new AuthoredClimate();
            var simulation = new CultivationSimulation(resources, climate, () => true, (_, _) => 1,
                (_, _, _) => { }, (_, _, _, _) => { });
            simulation.Configure(new[] { new CultivationSiteDefinition("planter", new[]
            { new CultivationSlot("one", new CellCoord(0, 0), new[] { crop }) }) });
            simulation.Install("bed", "planter");
            Assert.That(simulation.Commands.TrySelectCrop("bed", "one", crop.Id, out var reason), Is.True, reason);
            void Work(double seconds)
            {
                Assert.That(simulation.TryClaimStation("farmer", ResidentWorkKinds.Cultivation, _ => true), Is.True);
                Assert.That(simulation.TryGetAssignedStation("farmer", out var station), Is.True);
                simulation.ReportPresence("farmer", station, new CellCoord(2, 0));
                simulation.Advance(seconds);
            }
            CultivationPlotView Read()
            { Assert.That(simulation.Commands.TryRead("bed", "one", out var plot), Is.True); return plot; }
            Work(crop.SowWork);
            Assert.That(Read().Job, Is.EqualTo(CultivationJob.Water));
            Work(crop.WaterWork);
            Assert.That(resources.Exchange.Inventory.Count(crop.WaterItem), Is.Zero, "Only one actual watering is supplied.");
            Assert.That(Read().Moisture, Is.EqualTo(crop.WaterGain));

            if (extremeHeat)
            {
                climate.Temperature = 45;
                simulation.Advance(10);
                Assert.That(Read().GrowingCrop, Is.EqualTo(crop.Id));
                Assert.That(Read().Damage, Is.GreaterThan(.1), "Extreme heat must still damage the authored crop.");
                for (int second = 0; second < 100 && Read().GrowingCrop != null; second++) simulation.Advance(1);
                Assert.That(Read().GrowingCrop, Is.Null);
                Assert.That(Read().Harvests, Is.Zero);
                Assert.That(Read().Job, Is.EqualTo(CultivationJob.Sow));
                foreach (var output in crop.Harvest)
                    Assert.That(resources.Exchange.Inventory.Count(output.Item), Is.Zero, "A dead crop cannot produce a harvest.");
                return;
            }

            // A 600-second summer day covers the authored 28 +/- 4 degree range.
            for (int second = 0; second < 600; second++)
            {
                bool daylight = second < 300;
                climate.Light = daylight ? 70 : 5;
                climate.Temperature = daylight ? 28 + 4 * Math.Sin(Math.PI * second / 300) :
                    28 - 4 * Math.Sin(Math.PI * (second - 300) / 300);
                simulation.Advance(1);
                var plot = Read();
                Assert.That(plot.GrowingCrop, Is.EqualTo(crop.Id), $"Summer second {second}, temperature {climate.Temperature:F2}, moisture {plot.Moisture:F3}, damage {plot.Damage:F3}.");
            }
            var survived = Read();
            Assert.That(survived.Moisture, Is.GreaterThan(0));
            Assert.That(survived.Damage, Is.LessThan(.1));
            Assert.That(survived.Stage != crop.Stages[0].Key || survived.Growth > 0, Is.True, "The surviving crop must actually grow in daylight.");
            Assert.That(survived.Harvests, Is.Zero, "Growth alone does not perform the farmer's harvest work.");
        }

        private sealed class Conditions : ICultivationConditions
        {
            internal double Heat = 1, Light = 1, Gas, RainUnitsPerSecond;
            internal string RainFluid = "water";
            public bool TryRead(string channel, CellCoord cell, out double value)
            { value = channel == "heat" ? Heat : channel == "gas" ? Gas : Light; return channel == "heat" || channel == "light" || channel == "gas"; }
            public double ReadOutdoorRainUnitsPerSecond(CellCoord cell, string fluidKind) =>
                fluidKind == RainFluid ? RainUnitsPerSecond : 0;
        }

        private sealed class Resources : ICultivationResources
        {
            internal bool AcceptTargets = true;
            internal readonly StockExchange Exchange;
            internal readonly List<InventoryStack> Targets = new();
            internal Resources(int capacity, InventoryStack[] contents = null, FluidStock tank = null) =>
                Exchange = new StockExchange(capacity, _ => true, _ => false, contents ?? Array.Empty<InventoryStack>(), tank);
            public bool TryLocate(string facility, string definition, CellCoord localSlot, out WorkplaceApproach location)
            {
                location = new WorkplaceApproach(facility, 1, new CellCoord(2, 0),
                    new Footprint(new[] { new CellCoord(0, 0) }, OccupancyLayer.Structure));
                return facility == "bed" && definition == "planter";
            }
            public bool TryReserve(string facility, string owner, StockLoad inputs, StockLoad outputs, string fluid, int fluidUnits,
                out IStockOperation reservation, CellCoord? groundOutput = null)
            {
                reservation = null;
                if (groundOutput.HasValue || !Exchange.TryReserve(owner, inputs, outputs, out var held, fluid, fluidUnits)) return false;
                reservation = held; return true;
            }
            public StockExchangeAvailability Availability(string facility, StockLoad inputs, StockLoad outputs, string fluid, int fluidUnits,
                CellCoord? groundOutput = null) => groundOutput.HasValue ? StockExchangeAvailability.InvalidRequest :
                Exchange.Availability(inputs, outputs, fluid, fluidUnits);
            public bool TrySetTargets(string facility, IReadOnlyList<InventoryStack> targets)
            {
                if (!AcceptTargets) return false;
                Targets.Clear();
                foreach (var row in targets) Targets.Add(row);
                return true;
            }
        }

        private sealed class MultiSlotFixture
        {
            internal readonly Resources Resources;
            internal readonly CultivationSimulation Simulation;
            internal MultiSlotFixture(InventoryStack[] contents = null, bool seedless = false, Predicate<string> hasKnowledge = null)
            {
                Resources = new Resources(24, contents ?? new[]
                { new InventoryStack("seed", 3), new InventoryStack("berry-seed", 3), new InventoryStack("water", 3) });
                CropDefinition Crop(string id, string seed) => new CropDefinition(id, id,
                    seedless ? Array.Empty<InventoryStack>() : new[] { new InventoryStack(seed, 1) }, new[] { new InventoryStack("food", 2) },
                    new[] { new CropStage("growing", 4) }, Array.Empty<CropGrowthRule>(),
                    "water", 1, 1, 0, 0, 2, 1, 2, 20,
                    requiredResearch: seedless && id == "berry" ? "cultivar:berry" : null,
                    researchLabel: seedless && id == "berry" ? "특수 딸기 재배" : null);
                var grain = Crop("grain", "seed"); var berry = Crop("berry", "berry-seed");
                Simulation = new CultivationSimulation(Resources, new Conditions(), () => true, (_, _) => 1,
                    (_, _, _) => { }, (_, _, _, _) => { }, hasKnowledge);
                Simulation.Configure(new[] { new CultivationSiteDefinition("planter", new[]
                {
                    new CultivationSlot("one", new CellCoord(0, 0), new[] { grain, berry }),
                    new CultivationSlot("two", new CellCoord(1, 0), new[] { grain, berry }),
                    new CultivationSlot("three", new CellCoord(2, 0), new[] { grain })
                }) });
                Simulation.Install("bed", "planter");
            }
            internal CultivationPlotView Read(string slot)
            { Assert.That(Simulation.Commands.TryRead("bed", slot, out var plot), Is.True); return plot; }
            internal void ClaimPresent(string worker)
            {
                Assert.That(Simulation.TryClaimStation(worker, ResidentWorkKinds.Cultivation, _ => true), Is.True);
                Assert.That(Simulation.TryGetAssignedStation(worker, out var station), Is.True);
                Simulation.ReportPresence(worker, station, new CellCoord(2, 0));
            }
            internal int Target(string item) => Resources.Targets.Where(row => row.Item == item).Sum(row => row.Count);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WateringConsumesRawItemOrPipeFluidAccordingToSiteAndPreservesOtherWater(bool pipe)
        {
            var tank = new FluidStock(4);
            Assert.That(tank.TryFill("water", new FluidLot("spring", "raw", 2)), Is.True);
            var resources = new Resources(12, new[] { new InventoryStack("raw-water", 1), new InventoryStack("water", 1) }, tank);
            var crop = new CropDefinition("grain", "Grain", Array.Empty<InventoryStack>(),
                new[] { new InventoryStack("food", 1) }, new[] { new CropStage("growing", 4) },
                Array.Empty<CropGrowthRule>(), "raw-water", 1, 1, 0, 0, 1, 1, 1, 20, pipeWater: "water");
            var simulation = new CultivationSimulation(resources, new Conditions(), () => true, (_, _) => 1,
                (_, _, _) => { }, (_, _, _, _) => { });
            simulation.Configure(new[] { new CultivationSiteDefinition("planter", new[]
            { new CultivationSlot("one", new CellCoord(0, 0), new[] { crop }) }, usesPipeWater: pipe) });
            simulation.Install("bed", "planter");
            Assert.That(simulation.Commands.TrySelectCrop("bed", "one", "grain", out var reason), Is.True, reason);
            Assert.That(resources.Targets.Where(t => t.Item == "raw-water").Sum(t => t.Count), Is.EqualTo(pipe ? 0 : 1));
            void Work()
            {
                Assert.That(simulation.TryClaimStation("farmer", ResidentWorkKinds.Cultivation, _ => true), Is.True);
                Assert.That(simulation.TryGetAssignedStation("farmer", out var station), Is.True);
                simulation.ReportPresence("farmer", station, new CellCoord(2, 0)); simulation.Advance(1);
            }
            Work();
            Assert.That(simulation.Commands.TryRead("bed", "one", out var planted), Is.True);
            Assert.That(planted.Job, Is.EqualTo(CultivationJob.Water));
            if (pipe) Assert.That(tank.TryDrain("water", 2), Is.True);
            else Assert.That(resources.Exchange.Inventory.TryTake("raw-water", 1), Is.True);
            Assert.That(simulation.TryClaimStation("farmer", ResidentWorkKinds.Cultivation, _ => true), Is.False,
                "The other water representation must not satisfy the required irrigation input.");
            Assert.That(simulation.Commands.TryRead("bed", "one", out var waiting), Is.True);
            Assert.That(waiting.Moisture, Is.Zero);
            if (pipe) Assert.That(tank.TryFill("water", new FluidLot("spring", "raw", 2)), Is.True);
            else Assert.That(resources.Exchange.Inventory.TryAdd("raw-water", 1), Is.True);
            Work();
            Assert.That(simulation.Commands.TryRead("bed", "one", out var watered), Is.True);
            Assert.That(watered.Moisture, Is.EqualTo(1));
            Assert.That(resources.Exchange.Inventory.Count("raw-water"), Is.EqualTo(pipe ? 1 : 0));
            Assert.That(resources.Exchange.Inventory.Count("water"), Is.EqualTo(1));
            Assert.That(tank.Units, Is.EqualTo(pipe ? 1 : 2));
            var legacy = new CropDefinition("legacy", "Legacy", Array.Empty<InventoryStack>(),
                new[] { new InventoryStack("food", 1) }, new[] { new CropStage("growing", 4) },
                Array.Empty<CropGrowthRule>(), "water", 1, 1, 0, 0, 1, 1, 1, 20);
            Assert.That(legacy.PipeWater, Is.EqualTo("water"));
        }

        [Test]
        public void BasicSeedlessCropHarvestsAndSowsAgainWithoutResearchOrSeedStock()
        {
            var f = new MultiSlotFixture(new[] { new InventoryStack("water", 3) }, seedless: true);
            Assert.That(f.Simulation.Commands.CanGrow("grain", out _), Is.True);
            Assert.That(f.Simulation.Commands.TrySelectCrop("bed", "one", "grain", out var reason), Is.True, reason);
            Assert.That(f.Target("seed"), Is.Zero);
            f.ClaimPresent("farmer"); f.Simulation.Advance(2);
            Assert.That(f.Read("one").GrowingCrop, Is.EqualTo("grain"));
            if (f.Read("one").Job == CultivationJob.Water)
            { f.ClaimPresent("farmer"); f.Simulation.Advance(1); }
            f.Simulation.Advance(4);
            Assert.That(f.Read("one").Stage, Is.EqualTo("ripe"));
            f.ClaimPresent("farmer"); f.Simulation.Advance(2);
            Assert.That(f.Read("one").Harvests, Is.EqualTo(1));
            Assert.That(f.Resources.Exchange.Inventory.Count("food"), Is.EqualTo(2));
            Assert.That(f.Read("one").Job, Is.EqualTo(CultivationJob.Sow));
            f.ClaimPresent("farmer"); f.Simulation.Advance(2);
            Assert.That(f.Read("one").GrowingCrop, Is.EqualTo("grain"));
            Assert.That(f.Resources.Exchange.Inventory.Count("seed"), Is.Zero);
        }

        [Test]
        public void SpecialCropRequiresKnowledgeForSingleAndMultiSelectionAndKeepsUnlockedPlansAfterRestore()
        {
            bool learned = false;
            bool Knowledge(string id) => learned && id == "cultivar:berry";
            var f = new MultiSlotFixture(seedless: true, hasKnowledge: Knowledge);
            Assert.That(f.Simulation.Commands.TrySelectCrops("bed", new[] { "one", "two" }, "grain", out _), Is.True);
            var targets = f.Resources.Targets.ToArray();
            Assert.That(f.Simulation.Commands.CanGrow("berry", out var reason), Is.False);
            Assert.That(reason, Does.Contain("특수 딸기 재배"));
            Assert.That(f.Simulation.Commands.TrySelectCrop("bed", "one", "berry", out _), Is.False);
            Assert.That(f.Simulation.Commands.TrySelectCrops("bed", new[] { "one", "two" }, "berry", out _), Is.False);
            Assert.That(f.Read("one").SelectedCrop, Is.EqualTo("grain"));
            Assert.That(f.Read("two").SelectedCrop, Is.EqualTo("grain"));
            Assert.That(f.Resources.Targets, Is.EqualTo(targets));
            learned = true;
            Assert.That(f.Simulation.Commands.CanGrow("berry", out _), Is.True);
            Assert.That(f.Simulation.Commands.TrySelectCrop("bed", "one", "berry", out _), Is.True);
            Assert.That(f.Simulation.Commands.TrySelectCrops("bed", new[] { "one", "two" }, "berry", out _), Is.True);
            Assert.That(f.Target("berry-seed"), Is.Zero);
            var saved = JsonUtility.FromJson<CultivationCheckpoint>(JsonUtility.ToJson(f.Simulation.Capture()));
            var restored = new MultiSlotFixture(f.Resources.Exchange.Inventory.CaptureDurableStock(), true, Knowledge);
            restored.Simulation.Restore(saved);
            Assert.That(restored.Simulation.Commands.CanGrow("berry", out _), Is.True);
            Assert.That(restored.Read("one").SelectedCrop, Is.EqualTo("berry"));
            Assert.That(restored.Read("two").SelectedCrop, Is.EqualTo("berry"));
            Assert.That(restored.Read("one").Repeat, Is.True);
            restored.ClaimPresent("farmer"); restored.Simulation.Advance(2);
            Assert.That(restored.Read("one").GrowingCrop, Is.EqualTo("berry"));
            Assert.That(restored.Target("berry-seed"), Is.Zero);
        }

        [Test]
        public void ResumeTokenRetainsProgressAndRejectsChangedCropOperation()
        {
            var f = new MultiSlotFixture();
            Assert.That(f.Simulation.Commands.TrySelectCrops("bed", new[] { "one" }, "grain", out _, false), Is.True);
            f.ClaimPresent("one"); f.Simulation.Advance(.5);
            IResidentResumableStationWork resumable = f.Simulation;
            Assert.That(resumable.TryCaptureWork("one", out var token), Is.True);
            f.Simulation.ReleaseStationClaim("one");
            Assert.That(f.Simulation.TryClaimSpecifiedStation("two", ResidentWorkKinds.Cultivation, token.Station, _ => true), Is.True);
            Assert.That(resumable.HasWork("one", token), Is.True);
            Assert.That(resumable.TryResumeWork("one", token, _ => true), Is.False);
            f.Simulation.ReleaseStationClaim("two");
            Assert.That(resumable.TryResumeWork("one", token, _ => true), Is.True);
            Assert.That(f.Read("one").Work, Is.EqualTo(.5));
            f.Simulation.ReleaseStationClaim("one");
            var restored = new MultiSlotFixture();
            restored.Simulation.Restore(f.Simulation.Capture());
            Assert.That(((IResidentResumableStationWork)restored.Simulation).HasWork("one", token), Is.True);
            Assert.That(((IResidentResumableStationWork)restored.Simulation).TryResumeWork("one", token, _ => true), Is.True);
            Assert.That(restored.Read("one").Work, Is.EqualTo(.5));
            Assert.That(f.Simulation.Commands.TrySelectCrops("bed", new[] { "one" }, "berry", out _, false), Is.True);
            Assert.That(resumable.HasWork("one", token), Is.False);
            Assert.That(resumable.TryResumeWork("one", token, _ => true), Is.False);
        }

        [Test]
        public void MultiSelect_TwoSlotsCommitTogether_WithSummedTargetsAndUntouchedThirdSlot()
        {
            var f = new MultiSlotFixture();
            Assert.That(f.Simulation.Commands.TrySelectCrops("bed", new[] { "one", "two" }, "berry", out var reason, false), Is.True, reason);
            Assert.That(f.Read("one").SelectedCrop, Is.EqualTo("berry"));
            Assert.That(f.Read("two").SelectedCrop, Is.EqualTo("berry"));
            Assert.That(f.Read("three").SelectedCrop, Is.Null);
            Assert.That(f.Read("one").Repeat, Is.False);
            Assert.That(f.Target("berry-seed"), Is.EqualTo(2));
            Assert.That(f.Target("seed"), Is.Zero);
            Assert.That(f.Target("water"), Is.EqualTo(2));
            var targets = f.Resources.Targets.ToArray();
            Assert.That(f.Simulation.Commands.TrySelectCrops("bed", new[] { "one", "three" }, "berry", out _), Is.False);
            Assert.That(f.Read("one").SelectedCrop, Is.EqualTo("berry"));
            Assert.That(f.Read("one").Repeat, Is.False);
            Assert.That(f.Read("three").SelectedCrop, Is.Null);
            Assert.That(f.Resources.Targets, Is.EqualTo(targets));
        }

        [Test]
        public void MultiSelect_InvalidKeysOrRejectedTargets_PreserveEveryOriginalPlanAndTarget()
        {
            var f = new MultiSlotFixture();
            Assert.That(f.Simulation.Commands.TrySelectCrops("bed", new[] { "one", "two", "three" }, "grain", out _), Is.True);
            var targets = f.Resources.Targets.ToArray();
            foreach (var keys in new[] { new[] { "one", "one" }, new[] { "one", "missing" }, new[] { "one", "" }, Array.Empty<string>(), null })
            {
                Assert.That(f.Simulation.Commands.TrySelectCrops("bed", keys, "berry", out _), Is.False);
                Assert.That(f.Read("one").SelectedCrop, Is.EqualTo("grain"));
                Assert.That(f.Read("two").SelectedCrop, Is.EqualTo("grain"));
                Assert.That(f.Read("three").SelectedCrop, Is.EqualTo("grain"));
                Assert.That(f.Resources.Targets, Is.EqualTo(targets));
            }
            f.Resources.AcceptTargets = false;
            Assert.That(f.Simulation.Commands.TrySelectCrops("bed", new[] { "one", "two" }, "berry", out _), Is.False);
            Assert.That(f.Read("one").SelectedCrop, Is.EqualTo("grain"));
            Assert.That(f.Read("two").SelectedCrop, Is.EqualTo("grain"));
            Assert.That(f.Resources.Targets, Is.EqualTo(targets));
        }

        [Test]
        public void MultiSelect_ChangingSelectedSowReleasesItsClaim_AndKeepsUnselectedWorkersProgressAndReservation()
        {
            var f = new MultiSlotFixture();
            Assert.That(f.Simulation.Commands.TrySelectCrops("bed", new[] { "one", "two" }, "grain", out _), Is.True);
            f.ClaimPresent("a"); f.ClaimPresent("b"); f.Simulation.Advance(.5);
            Assert.That(f.Read("one").Worker, Is.EqualTo("a"));
            Assert.That(f.Read("two").Worker, Is.EqualTo("b"));
            Assert.That(f.Resources.Exchange.Inventory.Available("seed"), Is.EqualTo(1));
            Assert.That(f.Simulation.Commands.TrySelectCrops("bed", new[] { "one" }, "berry", out _), Is.True);
            Assert.That(f.Read("one").Worker, Is.Null);
            Assert.That(f.Read("one").Work, Is.Zero);
            Assert.That(f.Simulation.HoldsAssignment("a", null), Is.False);
            Assert.That(f.Read("two").Worker, Is.EqualTo("b"));
            Assert.That(f.Read("two").Work, Is.EqualTo(.5));
            Assert.That(f.Simulation.HoldsAssignment("b", null), Is.True);
            Assert.That(f.Resources.Exchange.Inventory.Available("seed"), Is.EqualTo(2));
            f.Simulation.Advance(1.5);
            Assert.That(f.Read("two").GrowingCrop, Is.EqualTo("grain"));
            Assert.That(f.Resources.Exchange.Inventory.Count("seed"), Is.EqualTo(2));
            Assert.That(f.Read("one").SelectedCrop, Is.EqualTo("berry"));
        }

        [Test]
        public void MultiSelect_JsonRestoreKeepsOncePlansPartialWorkAndExclusiveAssignment()
        {
            var source = new MultiSlotFixture();
            Assert.That(source.Simulation.Commands.TrySelectCrops("bed", new[] { "one", "two" }, "berry", out _, false), Is.True);
            source.ClaimPresent("a"); source.Simulation.Advance(.75);
            var saved = JsonUtility.FromJson<CultivationCheckpoint>(JsonUtility.ToJson(source.Simulation.Capture()));
            var restored = new MultiSlotFixture(source.Resources.Exchange.Inventory.CaptureDurableStock());
            restored.Simulation.Restore(saved);
            Assert.That(restored.Read("one").SelectedCrop, Is.EqualTo("berry"));
            Assert.That(restored.Read("two").SelectedCrop, Is.EqualTo("berry"));
            Assert.That(restored.Read("three").SelectedCrop, Is.Null);
            Assert.That(restored.Read("one").Repeat, Is.False);
            Assert.That(restored.Read("two").Repeat, Is.False);
            Assert.That(restored.Read("one").Work, Is.EqualTo(.75));
            Assert.That(restored.Read("one").Worker, Is.EqualTo("a"));
            Assert.That(restored.Resources.Exchange.Inventory.Available("berry-seed"), Is.EqualTo(2));
            Assert.That(restored.Simulation.TryGetAssignedStation("a", out var station), Is.True);
            Assert.That(restored.Simulation.TryClaimSpecifiedStation("b", ResidentWorkKinds.Cultivation, station, _ => true), Is.False);
            restored.Simulation.ReportPresence("a", station, new CellCoord(2, 0)); restored.Simulation.Advance(1.25);
            Assert.That(restored.Read("one").GrowingCrop, Is.EqualTo("berry"));
            Assert.That(restored.Resources.Exchange.Inventory.Count("berry-seed"), Is.EqualTo(2));
            Assert.That(restored.Read("two").GrowingCrop, Is.Null);
        }

        private sealed class Fixture
        {
            internal readonly Resources Resources;
            internal readonly Conditions Conditions = new();
            internal readonly CultivationSimulation Simulation;
            internal readonly CropDefinition Crop;
            internal StockInventory Stock => Resources.Exchange.Inventory;
            internal Fixture(bool regrow = false, int capacity = 12, InventoryStack[] contents = null,
                CropGrowthRule[] extraRules = null, CropDefinition alternative = null)
            {
                Resources = new Resources(capacity, contents ?? new[] { new InventoryStack("seed", 1), new InventoryStack("water", 1) });
                Crop = new CropDefinition(regrow ? "berry" : "grain", "Test crop", new[] { new InventoryStack("seed", 1) },
                    new[] { new InventoryStack("food", 2), new InventoryStack("straw", 1) },
                    new[] { new CropStage("growing", 4) }, new CropGrowthRule[]
                    {
                        new ChannelGrowthRule("heat", new[] { (0d, 0d), (1d, 1d) }),
                        new ChannelGrowthRule("light", new[] { (0d, 0d), (1d, 1d) }),
                        new MoistureGrowthRule(0, 1)
                    }.Concat(extraRules ?? Array.Empty<CropGrowthRule>()).ToArray(), "water", 1, 1, 0, 0, 2, 1, 2, 20, regrow ? "growing" : null);
                Simulation = new CultivationSimulation(Resources, Conditions, () => true, (_, _) => 1,
                    (_, _, _) => { }, (_, _, _, _) => { });
                Simulation.Configure(new[] { new CultivationSiteDefinition("planter", new[]
                { new CultivationSlot("slot", new CellCoord(0, 0), alternative == null ? new[] { Crop } : new[] { Crop, alternative }) }) });
                Simulation.Install("bed", "planter");
            }
            internal CultivationPlotView Read()
            {
                Assert.That(Simulation.Commands.TryRead("bed", "slot", out var plot), Is.True);
                return plot;
            }
            internal void Select() => Assert.That(Simulation.Commands.TrySelectCrop("bed", "slot", Crop.Id, out var reason), Is.True, reason);
            internal bool Claim(string worker = "a") => Simulation.TryClaimStation(worker, ResidentWorkKinds.Cultivation, _ => true);
            internal void Present(string worker = "a")
            {
                Assert.That(Simulation.TryGetAssignedStation(worker, out var station), Is.True);
                Simulation.ReportPresence(worker, station, new CellCoord(2, 0));
            }
            internal void Work(double seconds, string worker = "a")
            { Assert.That(Claim(worker), Is.True); Present(worker); Simulation.Advance(seconds); }
            internal void GrowRipe()
            { Select(); Work(2); Work(1); Simulation.Advance(4); Assert.That(Read().Stage, Is.EqualTo("ripe")); }
        }

        [Test]
        public void SowingAndWatering_ConsumeRealMaterialsOnce_AndRejectSecondWorkerClaim()
        {
            var f = new Fixture();
            Assert.That((object)f.Simulation.Commands, Is.Not.InstanceOf<CultivationSimulation>());
            f.Select();
            Assert.That(f.Resources.Targets.Exists(row => row.Item == "seed" && row.Count == 1), Is.True);
            Assert.That(f.Resources.Targets.Exists(row => row.Item == "water" && row.Count == 1), Is.True);
            Assert.That(f.Claim(), Is.True);
            Assert.That(f.Claim("b"), Is.False);
            Assert.That(f.Stock.Count("seed"), Is.EqualTo(1));
            Assert.That(f.Stock.Available("seed"), Is.Zero);
            f.Present(); f.Simulation.Advance(2);
            Assert.That(f.Stock.Count("seed"), Is.Zero);
            Assert.That(f.Read().Job, Is.EqualTo(CultivationJob.Water));
            f.Work(1);
            Assert.That(f.Stock.Count("water"), Is.Zero);
            Assert.That(f.Read().Moisture, Is.EqualTo(1));
            Assert.That(f.Claim(), Is.False);
            Assert.That(f.Stock.Count("seed"), Is.Zero);
        }

        [TestCase("heat")]
        [TestCase("gas")]
        public void EnvironmentalStress_UsesSameRuleContractForHeatAndGas_AndDamageSlowsGrowth(string channel)
        {
            var rule = new ChannelGrowthRule(channel, new[] { (0d, 0d), (1d, .2d) }, CropGrowthEffect.Stress);
            var f = new Fixture(extraRules: new CropGrowthRule[] { rule });
            f.Conditions.Heat = 0; f.Select(); f.Work(2); f.Work(1);
            f.Conditions.Heat = 1;
            if (channel == "gas") f.Conditions.Gas = 1;
            f.Simulation.Advance(1);
            Assert.That(f.Read().Damage, Is.EqualTo(.2).Within(1e-9));
            double before = f.Read().Growth;
            f.Simulation.Advance(1);
            Assert.That(f.Read().Damage, Is.EqualTo(.4).Within(1e-9));
            Assert.That(f.Read().Growth - before, Is.GreaterThan(0).And.LessThan(1));
            Assert.That(f.Stock.Count("seed"), Is.Zero);
            Assert.That(f.Stock.Count("food"), Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ExpiredSowingClaim_IsClosedSoAnotherWorkerCanSowFreshSeedAtTheSameSlot(bool present)
        {
            var f = new Fixture();
            var life = new StockLifecycle();
            Assert.That(life.TryRegisterDefinition("seed", new PerishabilityDefinition("short-seed-life", 3,
                new TemperatureAgeRate(20, 1))), Is.True);
            life.ObserveClimate("warm", 20); life.Bind(f.Stock, "warm");
            f.Select();
            Assert.That(f.Claim("a"), Is.True);
            if (present) f.Present("a");
            Assert.That(f.Stock.Available("seed"), Is.Zero);
            life.Advance(4);
            f.Simulation.Advance(.1);
            Assert.That(f.Read().Worker, Is.Null);
            Assert.That(f.Simulation.HoldsAssignment("a", null), Is.False);
            Assert.That(f.Read().GrowingCrop, Is.Null);
            Assert.That(f.Stock.SpoiledCount("seed"), Is.EqualTo(1));
            Assert.That(f.Stock.TryAdd("seed", 1), Is.True);
            f.Work(2, "b");
            Assert.That(f.Read().GrowingCrop, Is.EqualTo(f.Crop.Id));
            Assert.That(f.Stock.Count("seed"), Is.EqualTo(1));
            Assert.That(f.Stock.SpoiledCount("seed"), Is.EqualTo(1));
            Assert.That(f.Stock.UsableCount("seed"), Is.Zero);
            Assert.That(f.Read().Harvests, Is.Zero);
            Assert.That(f.Stock.Count("food"), Is.Zero);
            Assert.That(f.Stock.Count("water"), Is.EqualTo(1));
            Assert.That(f.Stock.Available("water"), Is.EqualTo(1));
        }

        [Test]
        public void ClearedUnplannedPlot_JsonRestorePreservesRemainingMoistureWithoutAPlantOrHarvest()
        {
            var source = new Fixture(); source.Select(); source.Work(2); source.Work(1);
            Assert.That(source.Simulation.Commands.TrySelectCrop("bed", "slot", null, out var reason), Is.True, reason);
            Assert.That(source.Simulation.Commands.TryClearPlant("bed", "slot", out reason), Is.True, reason);
            Assert.That(source.Read().SelectedCrop, Is.Null);
            Assert.That(source.Read().GrowingCrop, Is.Null);
            Assert.That(source.Read().Harvests, Is.Zero);
            Assert.That(source.Read().Moisture, Is.EqualTo(1));
            var saved = JsonUtility.FromJson<CultivationCheckpoint>(JsonUtility.ToJson(source.Simulation.Capture()));
            Assert.That(saved.plots.Length, Is.EqualTo(1));
            var restored = new Fixture(contents: source.Stock.CaptureDurableStock());
            restored.Simulation.Restore(saved);
            Assert.That(restored.Read().SelectedCrop, Is.Null);
            Assert.That(restored.Read().GrowingCrop, Is.Null);
            Assert.That(restored.Read().Harvests, Is.Zero);
            Assert.That(restored.Read().Moisture, Is.EqualTo(1));
        }

        [Test]
        public void StressRecovery_AcceptsNegativeStressAndClampsDamageAtZero()
        {
            var f = new Fixture(extraRules: new CropGrowthRule[]
            { new ChannelGrowthRule("gas", new[] { (-1d, -.2d), (0d, 0d), (1d, .2d) }, CropGrowthEffect.Stress) });
            f.Select(); f.Work(2); f.Work(1);
            f.Conditions.Gas = 1; f.Simulation.Advance(1);
            Assert.That(f.Read().Damage, Is.EqualTo(.2).Within(1e-9));
            f.Conditions.Gas = -1; f.Simulation.Advance(1);
            Assert.That(f.Read().Damage, Is.Zero.Within(1e-9));
            f.Simulation.Advance(1);
            Assert.That(f.Read().Damage, Is.Zero.Within(1e-9));
            Assert.That(f.Read().GrowingCrop, Is.EqualTo(f.Crop.Id));
            Assert.Throws<ArgumentException>(() => new ChannelGrowthRule("gas", new[] { (0d, -1d), (1d, 1d) }));
            Assert.Throws<ArgumentException>(() => new ChannelGrowthRule("gas", new[] { (0d, -1d), (1d, 1d) }, CropGrowthEffect.WaterLoss));
        }

        [Test]
        public void ExtraWaterLoss_UsesOnlyAvailableMoisture_AndScalesGrowthByActualWaterSupply()
        {
            var f = new Fixture(extraRules: new CropGrowthRule[]
            { new ChannelGrowthRule("gas", new[] { (0d, 0d), (1d, 2d) }, CropGrowthEffect.WaterLoss) });
            f.Select(); f.Work(2); f.Work(1);
            Assert.That(f.Read().Moisture, Is.EqualTo(1));
            f.Conditions.Gas = 1; f.Simulation.Advance(1);
            Assert.That(f.Read().Moisture, Is.Zero);
            Assert.That(f.Read().Growth, Is.GreaterThan(0).And.LessThanOrEqualTo(.5 + 1e-9));
            Assert.That(f.Read().Damage, Is.Zero);
            Assert.That(f.Read().Job, Is.EqualTo(CultivationJob.Water));
            Assert.That(f.Stock.Count("water"), Is.Zero);
        }

        [Test]
        public void DrynessDeath_ReleasesHeldWaterWithoutOutputOrExtraSeedConsumption_AndKeepsRepeatPlan()
        {
            var f = new Fixture(extraRules: new CropGrowthRule[]
            { new MoistureGrowthRule(0, 1, CropGrowthEffect.Stress, invert: true, strength: .6) });
            f.Select(); f.Work(2);
            Assert.That(f.Claim(), Is.True);
            Assert.That(f.Stock.Count("water"), Is.EqualTo(1));
            Assert.That(f.Stock.Available("water"), Is.Zero);
            f.Simulation.Advance(2);
            Assert.That(f.Read().GrowingCrop, Is.Null);
            Assert.That(f.Read().SelectedCrop, Is.EqualTo(f.Crop.Id));
            Assert.That(f.Read().Repeat, Is.True);
            Assert.That(f.Read().Worker, Is.Null);
            Assert.That(f.Simulation.HoldsAssignment("a", null), Is.False);
            Assert.That(f.Stock.Count("seed"), Is.Zero);
            Assert.That(f.Stock.Available("water"), Is.EqualTo(1));
            Assert.That(f.Stock.Count("food"), Is.Zero);
            Assert.That(f.Read().Harvests, Is.Zero);
            Assert.That(f.Stock.TryAdd("seed", 1), Is.True);
            f.Work(2);
            Assert.That(f.Read().GrowingCrop, Is.EqualTo(f.Crop.Id));
            Assert.That(f.Read().Damage, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GrowingPlanChange_PreservesDamage_AndHarvestDistinguishesLivingRegrowthFromNewPlant(bool regrow)
        {
            var alternative = new Fixture(regrow: !regrow).Crop;
            var f = new Fixture(regrow: regrow, extraRules: new CropGrowthRule[]
            { new ChannelGrowthRule("gas", new[] { (0d, 0d), (1d, .2d) }, CropGrowthEffect.Stress) }, alternative: alternative);
            f.Select(); f.Work(2); f.Work(1);
            f.Conditions.Gas = 1; f.Simulation.Advance(1);
            Assert.That(f.Read().Damage, Is.EqualTo(.2).Within(1e-9));
            Assert.That(f.Simulation.Commands.TrySelectCrop("bed", "slot", alternative.Id, out var reason), Is.True, reason);
            Assert.That(f.Read().GrowingCrop, Is.EqualTo(f.Crop.Id));
            Assert.That(f.Read().SelectedCrop, Is.EqualTo(alternative.Id));
            Assert.That(f.Read().Damage, Is.EqualTo(.2).Within(1e-9));
            f.Conditions.Gas = 0; f.Simulation.Advance(5);
            Assert.That(f.Read().Stage, Is.EqualTo("ripe"));
            f.Work(2);
            Assert.That(f.Read().Harvests, Is.EqualTo(1));
            Assert.That(f.Read().Damage, Is.EqualTo(regrow ? .2 : 0).Within(1e-9));
            Assert.That(f.Stock.Count("food"), Is.EqualTo(2));
            Assert.That(f.Stock.Count("straw"), Is.EqualTo(1));
            if (regrow) Assert.That(f.Read().GrowingCrop, Is.EqualTo(f.Crop.Id));
            else
            {
                Assert.That(f.Read().GrowingCrop, Is.Null);
                Assert.That(f.Stock.TryAdd("seed", 1), Is.True);
                f.Work(2);
                Assert.That(f.Read().GrowingCrop, Is.EqualTo(alternative.Id));
                Assert.That(f.Read().Damage, Is.Zero);
            }
        }

        [Test]
        public void DamageJsonRestore_PreservesQuantizedDamage_RejectsInvalidOrEmptyPlantDamage_AndDefaultsMissingFieldToZero()
        {
            var rules = new CropGrowthRule[] { new ChannelGrowthRule("gas", new[] { (0d, 0d), (1d, .2345d) }, CropGrowthEffect.Stress) };
            var source = new Fixture(extraRules: rules); source.Select(); source.Work(2); source.Work(1);
            source.Conditions.Gas = 1; source.Simulation.Advance(1);
            string json = JsonUtility.ToJson(source.Simulation.Capture());
            var saved = JsonUtility.FromJson<CultivationCheckpoint>(json);
            var restored = Target(); restored.Simulation.Restore(saved);
            Assert.That(restored.Read().Damage, Is.EqualTo(source.Read().Damage).Within(.001));
            Assert.That(restored.Read().GrowingCrop, Is.EqualTo(source.Crop.Id));
            foreach (int invalid in new[] { -1, 1000 })
            {
                var bad = JsonUtility.FromJson<CultivationCheckpoint>(json); bad.plots[0].damage = invalid;
                var target = Target();
                Assert.Throws<ArgumentException>(() => target.Simulation.Restore(bad));
                Assert.That(target.Read().GrowingCrop, Is.Null);
                Assert.That(target.Read().Damage, Is.Zero);
            }
            var empty = new Fixture();
            empty.Select();
            var emptySave = empty.Simulation.Capture(); emptySave.plots[0].damage = 1;
            var emptyTarget = new Fixture();
            Assert.Throws<ArgumentException>(() => emptyTarget.Simulation.Restore(emptySave));
            string legacy = json.Replace("\"damage\":" + saved.plots[0].damage, "\"legacyDamage\":" + saved.plots[0].damage);
            Assert.That(legacy, Is.Not.EqualTo(json));
            var legacyTarget = Target(); legacyTarget.Simulation.Restore(JsonUtility.FromJson<CultivationCheckpoint>(legacy));
            Assert.That(legacyTarget.Read().Damage, Is.Zero);

            Fixture Target() => new Fixture(contents: source.Stock.CaptureDurableStock(), extraRules: rules);
        }

        [Test]
        public void OneTimeSowing_ClearsTheNextPlanAndSupplyTargets_AndDoesNotReplantAfterReload()
        {
            var f = new Fixture();
            Assert.That(f.Simulation.Commands.TrySelectCrop("bed", "slot", f.Crop.Id, out var reason, false), Is.True, reason);
            var saved = JsonUtility.FromJson<CultivationCheckpoint>(JsonUtility.ToJson(f.Simulation.Capture()));
            var restored = new Fixture(); restored.Simulation.Restore(saved);
            Assert.That(restored.Read().Repeat, Is.False);
            restored.Work(2);
            Assert.That(restored.Read().SelectedCrop, Is.Null);
            Assert.That(restored.Resources.Targets.Single(r => r.Item == "seed").Count, Is.Zero);
            restored.Work(1); restored.Simulation.Advance(4); restored.Work(2);
            Assert.That(restored.Read().Harvests, Is.EqualTo(1));
            Assert.That(restored.Stock.TryAdd("seed", 1), Is.True);
            Assert.That(restored.Claim(), Is.False);
            Assert.That(restored.Resources.Targets.Single(r => r.Item == "water").Count, Is.Zero);
        }

        [Test]
        public void WorkStatusQueries_DoNotReserveStock_AndReportMissingInputs()
        {
            var f = new Fixture(); f.Select();
            Assert.That(f.Read().Status, Is.EqualTo(CultivationStatus.AwaitingWorker));
            Assert.That(f.Read().Status, Is.EqualTo(CultivationStatus.AwaitingWorker));
            Assert.That(f.Stock.Available("seed"), Is.EqualTo(1));
            Assert.That(f.Stock.TryTake("seed", 1), Is.True);
            Assert.That(f.Read().Status, Is.EqualTo(CultivationStatus.MissingInputs));
            Assert.That(f.Read().Worker, Is.Null);
        }

        [Test]
        public void WorkerChange_ReleasesInputsButKeepsPartialWork_ForTheNextWorker()
        {
            var f = new Fixture(); f.Select();
            Assert.That(f.Claim(), Is.True); f.Present(); f.Simulation.Advance(.75);
            f.Simulation.ReleaseStationClaim("a");
            Assert.That(f.Read().Work, Is.EqualTo(.75));
            Assert.That(f.Stock.Available("seed"), Is.EqualTo(1));
            Assert.That(f.Read().Worker, Is.Null);
            f.Work(1.25, "b");
            Assert.That(f.Read().GrowingCrop, Is.EqualTo(f.Crop.Id));
            Assert.That(f.Stock.Count("seed"), Is.Zero);
            Assert.That(f.Simulation.HoldsAssignment("a", null), Is.False);
        }

        [Test]
        public void Growth_RequiresHeatLightAndMoisture_AndResumesWhenConditionsRecover()
        {
            var f = new Fixture(); f.Select(); f.Work(2);
            f.Simulation.Advance(2);
            Assert.That(f.Read().Growth, Is.Zero, "Dry plants cannot grow.");
            f.Work(1);
            f.Conditions.Heat = 0; f.Simulation.Advance(2);
            Assert.That(f.Read().Growth, Is.Zero);
            f.Conditions.Heat = 1; f.Conditions.Light = 0; f.Simulation.Advance(2);
            Assert.That(f.Read().Growth, Is.Zero);
            f.Conditions.Light = 1; f.Simulation.Advance(2);
            Assert.That(f.Read().Growth, Is.EqualTo(2));
            f.Simulation.Advance(2);
            Assert.That(f.Read().Stage, Is.EqualTo("ripe"));
        }

        [Test]
        public void RipePlant_AgesAndDiesEvenWhenGrowthConditionsBecomeZero()
        {
            var f = new Fixture(); f.GrowRipe();
            f.Conditions.Heat = 0; f.Conditions.Light = 0;
            f.Simulation.Advance(7);
            Assert.That(f.Read().Stage, Is.EqualTo("ripe"));
            Assert.That(f.Read().RipeAge, Is.EqualTo(7));
            f.Simulation.Advance(13);
            Assert.That(f.Read().GrowingCrop, Is.Null);
            Assert.That(f.Read().Harvests, Is.Zero);
            Assert.That(f.Stock.Count("food"), Is.Zero);
        }

        [Test]
        public void MixedHarvest_WaitsForSharedOutputSpace_ThenDepositsEachOutputExactlyOnce()
        {
            var f = new Fixture(capacity: 4); f.GrowRipe();
            Assert.That(f.Stock.TryAdd("filler", 3), Is.True);
            Assert.That(f.Claim(), Is.False);
            Assert.That(f.Read().Harvests, Is.Zero);
            Assert.That(f.Stock.TryReserve("clear", "filler", 2, out var clear), Is.True);
            Assert.That(clear.Consume(), Is.True);
            f.Work(2);
            Assert.That(f.Read().Harvests, Is.EqualTo(1));
            Assert.That(f.Stock.Count("food"), Is.EqualTo(2));
            Assert.That(f.Stock.Count("straw"), Is.EqualTo(1));
            Assert.That(f.Stock.Count("filler"), Is.EqualTo(1));
            f.Simulation.Advance(1);
            Assert.That(f.Stock.Count("food"), Is.EqualTo(2));
            Assert.That(f.Read().Harvests, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CropCycle_UsesSameContractForReseedingAndRegrowth(bool regrow)
        {
            var f = new Fixture(regrow); f.GrowRipe(); f.Work(2);
            Assert.That(f.Read().Harvests, Is.EqualTo(1));
            if (regrow)
            {
                Assert.That(f.Read().GrowingCrop, Is.EqualTo(f.Crop.Id));
                Assert.That(f.Read().Stage, Is.EqualTo("growing"));
                f.Simulation.Advance(4);
            }
            else
            {
                Assert.That(f.Read().GrowingCrop, Is.Null);
                Assert.That(f.Claim(), Is.False, "The next sowing needs another actual seed.");
                Assert.That(f.Stock.TryAdd("seed", 1), Is.True);
                f.Work(2); f.Simulation.Advance(4);
            }
            Assert.That(f.Read().Stage, Is.EqualTo("ripe"));
            f.Work(2);
            Assert.That(f.Read().Harvests, Is.EqualTo(2));
            Assert.That(f.Stock.Count("seed"), Is.Zero);
            Assert.That(f.Stock.Count("food"), Is.EqualTo(4));
            Assert.That(f.Stock.Count("straw"), Is.EqualTo(2));
        }

        [Test]
        public void JsonRestore_ReclaimsPendingInputsAndKeepsWorkOwnerAndHarvestCount()
        {
            var original = new Fixture(); original.Select();
            Assert.That(original.Claim(), Is.True); original.Present(); original.Simulation.Advance(.75);
            var restored = Restore(original);
            Assert.That(restored.Read().Work, Is.EqualTo(.75));
            Assert.That(restored.Read().Worker, Is.EqualTo("a"));
            Assert.That(restored.Stock.Count("seed"), Is.EqualTo(1));
            Assert.That(restored.Stock.Available("seed"), Is.Zero);
            Assert.That(restored.Claim("b"), Is.False);
            restored.Present(); restored.Simulation.Advance(1.25);
            Assert.That(restored.Stock.Count("seed"), Is.Zero);
            restored.Work(1); restored.Simulation.Advance(4); restored.Work(2);
            Assert.That(restored.Read().Harvests, Is.EqualTo(1));
            var afterHarvest = Restore(restored);
            Assert.That(afterHarvest.Read().Harvests, Is.EqualTo(1));
            Assert.That(afterHarvest.Stock.Count("food"), Is.EqualTo(2));
            Assert.That(afterHarvest.Stock.Count("straw"), Is.EqualTo(1));
            Assert.That(afterHarvest.Claim(), Is.False);
            afterHarvest.Simulation.Advance(1);
            Assert.That(afterHarvest.Read().Harvests, Is.EqualTo(1));
            Assert.That(afterHarvest.Stock.Count("food"), Is.EqualTo(2));

            Fixture Restore(Fixture source)
            {
                var saved = JsonUtility.FromJson<CultivationCheckpoint>(JsonUtility.ToJson(source.Simulation.Capture()));
                var target = new Fixture(contents: source.Stock.CaptureDurableStock());
                target.Simulation.Restore(saved);
                return target;
            }
        }

        [Test]
        public void Restore_UnknownStageOrSlot_RejectsWithoutChangingInstalledPlot_ThenValidRipeSaveSucceeds()
        {
            var original = new Fixture(); original.GrowRipe();
            var saved = JsonUtility.FromJson<CultivationCheckpoint>(JsonUtility.ToJson(original.Simulation.Capture()));
            Assert.That(saved.plots.Length, Is.EqualTo(1));
            Assert.That(string.IsNullOrEmpty(saved.plots[0].stage), Is.True, "Ripe state uses the public checkpoint's absent-stage representation.");
            var restored = new Fixture(contents: original.Stock.CaptureDurableStock());
            saved.plots[0].stage = "unknown-stage";
            Assert.Throws<ArgumentException>(() => restored.Simulation.Restore(saved));
            Assert.That(restored.Read().GrowingCrop, Is.Null);
            Assert.That(restored.Read().SelectedCrop, Is.Null);
            Assert.That(restored.Read().Worker, Is.Null);
            saved.plots[0].stage = null;
            saved.plots[0].slot = "unknown-slot";
            Assert.Throws<ArgumentException>(() => restored.Simulation.Restore(saved));
            Assert.That(restored.Read().GrowingCrop, Is.Null);
            Assert.That(restored.Stock.Total, Is.Zero);
            saved.plots[0].slot = "slot";
            Assert.DoesNotThrow(() => restored.Simulation.Restore(saved));
            Assert.That(restored.Read().Stage, Is.EqualTo("ripe"));
            restored.Work(2);
            Assert.That(restored.Read().Harvests, Is.EqualTo(1));
            Assert.That(restored.Stock.Count("food"), Is.EqualTo(2));
            Assert.That(restored.Stock.Count("straw"), Is.EqualTo(1));
        }

        [Test]
        public void OutdoorRainReplenishesPlotMoistureAndCancelsPendingWateringJob()
        {
            var resources = new Resources(12, new[] { new InventoryStack("water", 1) });
            var conditions = new Conditions();
            var crop = new CropDefinition("grain", "Grain", Array.Empty<InventoryStack>(),
                new[] { new InventoryStack("food", 2) }, new[] { new CropStage("growing", 20) },
                new CropGrowthRule[] { new MoistureGrowthRule(0, 0.5) },
                "water", 1, 0.6, 0.3, 0, 1, 1, 1, 60);
            var simulation = new CultivationSimulation(resources, conditions, () => true, (_, _) => 1,
                (_, _, _) => { }, (_, _, _, _) => { });
            simulation.Configure(new[] { new CultivationSiteDefinition("planter", new[]
            { new CultivationSlot("one", new CellCoord(0, 0), new[] { crop }) }) });
            simulation.Install("bed", "planter");
            Assert.That(simulation.Commands.TrySelectCrop("bed", "one", crop.Id, out var reason), Is.True, reason);
            Assert.That(simulation.TryClaimStation("farmer", ResidentWorkKinds.Cultivation, _ => true), Is.True);
            Assert.That(simulation.TryGetAssignedStation("farmer", out var sowStation), Is.True);
            simulation.ReportPresence("farmer", sowStation, new CellCoord(2, 0));
            simulation.Advance(crop.SowWork);

            Assert.That(simulation.Commands.TryRead("bed", "one", out var dry), Is.True);
            Assert.That(dry.Job, Is.EqualTo(CultivationJob.Water));
            Assert.That(dry.Moisture, Is.Zero);
            Assert.That(simulation.TryClaimStation("farmer", ResidentWorkKinds.Cultivation, _ => true), Is.True);
            Assert.That(resources.Exchange.Inventory.Available("water"), Is.Zero, "Pending manual watering holds one water unit.");

            // Mismatched fluid rain must not water a crop expecting "water".
            conditions.RainFluid = "oil";
            conditions.RainUnitsPerSecond = 0.05;
            simulation.Advance(10);
            Assert.That(simulation.Commands.TryRead("bed", "one", out var stillDry), Is.True);
            Assert.That(stillDry.Moisture, Is.Zero);
            Assert.That(stillDry.Job, Is.EqualTo(CultivationJob.Water));

            // Matching outdoor rain replenishes moisture and cancels the pending manual watering job.
            conditions.RainFluid = "water";
            simulation.Advance(12);
            Assert.That(simulation.Commands.TryRead("bed", "one", out var watered), Is.True);
            Assert.That(watered.Moisture, Is.EqualTo(0.36).Within(1e-6));
            Assert.That(watered.Job, Is.EqualTo(CultivationJob.None));
            Assert.That(watered.Worker, Is.Null);
            Assert.That(resources.Exchange.Inventory.Available("water"), Is.EqualTo(1), "Rain auto-watering releases unused manual water reservation.");

            // Continued rain clamps cleanly at 1.0.
            simulation.Advance(60);
            Assert.That(simulation.Commands.TryRead("bed", "one", out var soaked), Is.True);
            Assert.That(soaked.Moisture, Is.EqualTo(1).Within(1e-6));

            // Negative outdoor rain rate must fail loudly.
            conditions.RainUnitsPerSecond = -0.1;
            Assert.Throws<InvalidOperationException>(() => simulation.Advance(1));
        }
    }
}
