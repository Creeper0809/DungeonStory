using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using UnityEngine;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Spatial;
using NUnit.Framework;
namespace DungeonStory.Tests.ResourceSitesContracts
{
    public sealed class ResourceSiteContractTests
    {
        private static double[] Allocate(ResourceSiteSystem sites,double seconds,ResourceExtractionRequest[] requests)
        {var grants=new double[requests.Length];sites.Allocate(seconds,requests,grants);return grants;}
        private static ResourceSiteSystem Ore()
        {
            var sites=new ResourceSiteSystem();
            Assert.That(sites.RegisterDefinition(new ResourceSiteDefinition("ore-site","ore",6)),Is.True);
            Assert.That(sites.TryAdd("a","ore-site",new CellCoord(0,0)),Is.True);
            Assert.That(sites.TryAdd("b","ore-site",new CellCoord(1,0)),Is.True);
            return sites;
        }
        [Test]
        public void SharedSiteDividesRateProportionallyAndAnotherSiteRunsInParallel()
        {
            var sites=Ore();
            var grants=Allocate(sites,1,new[]{new ResourceExtractionRequest("a","first",8),new ResourceExtractionRequest("a","second",4),new ResourceExtractionRequest("b","third",8)});
            Assert.That(grants,Is.EqualTo(new[]{4d,2d,6d}));
            Allocate(sites,100,Array.Empty<ResourceExtractionRequest>());
            Assert.That(Allocate(sites,1,new[]{new ResourceExtractionRequest("a","first",100)})[0],Is.EqualTo(6));
            Assert.Throws<ArgumentException>(()=>Allocate(sites,1,new[]{new ResourceExtractionRequest("a","same",1),new ResourceExtractionRequest("b","same",1)}));
        }
        private sealed class Receiver:IResourceSourceReceiver
        {
            public bool AcceptsFluid(string fluidKind)=>fluidKind=="water";
            public int CapacityPerCell=>100;
            public int Units;
            public bool Reject;
            public int UnitsAt(CellCoord cell)=>Units;
            public int DepositCapacity(CellCoord cell,string fluidKind)=>AcceptsFluid(fluidKind)?100-Units:0;
            public bool TryDeposit(CellCoord cell,string fluidKind,int units)
            {if(Reject||units>DepositCapacity(cell,fluidKind))return false;Units+=units;return true;}
        }
        [Test]
        public void SpringRespectsHeadAndBlockedTimeDoesNotBecomeLaterInventory()
        {
            var sites=new ResourceSiteSystem();sites.RegisterDefinition(new ResourceSiteDefinition("spring","water",10,true,.5f));sites.TryAdd("s","spring",default);
            var receiver=new Receiver();
            Assert.That(sites.EmitSources(100,receiver),Is.EqualTo(50));
            Assert.That(sites.EmitSources(100,receiver),Is.Zero);
            receiver.Units=0;
            Assert.That(sites.EmitSources(.1,receiver),Is.EqualTo(1));
            receiver.Reject=true;
            Assert.That(sites.EmitSources(20,receiver),Is.Zero);
            receiver.Reject=false;
            Assert.That(sites.EmitSources(.1,receiver),Is.EqualTo(1));
        }
        [Test]
        public void GeyserPhaseAndSubUnitConversionResumeAndInvalidRestoreIsAtomic()
        {
            var sites=new ResourceSiteSystem();sites.RegisterDefinition(new ResourceSiteDefinition("geyser","water",3,true,1,4,1));sites.TryAdd("g","geyser",default);
            var receiver=new Receiver();
            Assert.That(sites.EmitSources(.5,receiver),Is.EqualTo(1));
            var saved=sites.CaptureCheckpoint();
            var candidate=ResourceSiteSystem.FromCheckpoint(saved,_=>true);
            Assert.That(candidate.EmitSources(.5,receiver),Is.EqualTo(2));
            Assert.That(candidate.EmitSources(3,receiver),Is.Zero);
            Assert.That(candidate.EmitSources(1,receiver),Is.EqualTo(3));
            var bad=candidate.Capture();bad[0].fractionalUnits=2;
            Assert.Throws<ArgumentException>(()=>candidate.Restore(bad,_=>true));
            Assert.That(candidate.Capture()[0].fractionalUnits,Is.LessThan(1));
            Assert.That(candidate.Capture()[0].id,Is.EqualTo("g"));
        }
        private sealed class TypedReceiver : IResourceSourceReceiver
        {
            internal readonly LiquidSimulation Liquids;
            internal int CapacityCalls, DepositCalls;
            internal TypedReceiver(params LiquidMaterialDefinition[] materials)
            {
                var space = new WorldGridSimulation(3, 1, new CellData(TerrainKind.Ground, CellArea.Interior), Array.Empty<GasDefinition>());
                Liquids = new LiquidSimulation(space.Grid, new LiquidDefinition(materials, 10, 10));
            }
            public bool AcceptsFluid(string kind) => Liquids.TryReadMaterial(kind, out _);
            public int CapacityPerCell => Liquids.CapacityPerCell;
            public int UnitsAt(CellCoord cell) => Liquids.UnitsAt(cell);
            public int DepositCapacity(CellCoord cell, string kind) { CapacityCalls++; return Liquids.DepositCapacity(cell, kind); }
            public bool TryDeposit(CellCoord cell, string kind, int units) { DepositCalls++; return Liquids.TryDeposit(cell, kind, units); }
        }
        [Test]
        public void WaterAndNonWaterSourcesEmitTheirOwnRegisteredMaterialsAndResumeFractions()
        {
            var sites = new ResourceSiteSystem();
            Assert.That(sites.RegisterDefinition(new ResourceSiteDefinition("spring", "water", 3, emitsLiquid: true)), Is.True);
            Assert.That(sites.RegisterDefinition(new ResourceSiteDefinition("seep", "oil", 5, emitsLiquid: true)), Is.True);
            Assert.That(sites.RegisterDefinition(new ResourceSiteDefinition("pumped", "unregistered-pumped-fluid", 4, pumpOnlyLiquid: true)), Is.True);
            Assert.That(sites.TryAdd("water-site", "spring", default), Is.True);
            Assert.That(sites.TryAdd("oil-site", "seep", new CellCoord(1, 0)), Is.True);
            Assert.That(sites.TryAdd("pump-only", "pumped", new CellCoord(2, 0)), Is.True);
            var receiver = new TypedReceiver(new LiquidMaterialDefinition("water", 1), new LiquidMaterialDefinition("oil", .8));
            Assert.That(sites.EmitSources(.5, receiver), Is.EqualTo(3));
            var resumed = ResourceSiteSystem.FromCheckpoint(sites.CaptureCheckpoint(), _ => true);
            Assert.That(resumed.EmitSources(.5, receiver), Is.EqualTo(5));
            Assert.That(receiver.Liquids.FluidAt(default), Is.EqualTo("water")); Assert.That(receiver.Liquids.UnitsAt(default), Is.EqualTo(3));
            Assert.That(receiver.Liquids.FluidAt(new CellCoord(1, 0)), Is.EqualTo("oil")); Assert.That(receiver.Liquids.UnitsAt(new CellCoord(1, 0)), Is.EqualTo(5));
            Assert.That(receiver.Liquids.UnitsAt(new CellCoord(2, 0)), Is.Zero);
            Assert.That(receiver.Liquids.TotalUnits, Is.EqualTo(8));
        }
        [TestCase(false)] [TestCase(true)]
        public void UnregisteredEmissionMaterialRejectsBeforeAnySourcePhaseFractionOrLiquidChanges(bool placed)
        {
            var sites = new ResourceSiteSystem();
            sites.RegisterDefinition(new ResourceSiteDefinition("registered-source", "water", 3, true, 1, 4, 1));
            sites.TryAdd("first", "registered-source", default);
            var receiver = new TypedReceiver(new LiquidMaterialDefinition("water", 1));
            Assert.That(sites.EmitSources(.25, receiver), Is.Zero);
            sites.RegisterDefinition(new ResourceSiteDefinition("invalid-source", "acid", 2, true, 1, 4, 1));
            if (placed) sites.TryAdd("second", "invalid-source", new CellCoord(1, 0));
            string before = JsonUtility.ToJson(sites.CaptureCheckpoint());
            long total = receiver.Liquids.TotalUnits; receiver.CapacityCalls = receiver.DepositCalls = 0;
            var error = Assert.Throws<InvalidOperationException>(() => sites.EmitSources(.5, receiver));
            Assert.That(error.Message, Does.Contain("acid").And.Contain("invalid-source"));
            Assert.That(JsonUtility.ToJson(sites.CaptureCheckpoint()), Is.EqualTo(before));
            Assert.That(receiver.CapacityCalls, Is.Zero); Assert.That(receiver.DepositCalls, Is.Zero);
            Assert.That(receiver.Liquids.TotalUnits, Is.EqualTo(total));
        }
        [Test]
        public void AnotherMaterialBlocksEmissionWithoutBankingRejectedProduction()
        {
            var sites = new ResourceSiteSystem();
            sites.RegisterDefinition(new ResourceSiteDefinition("source", "water", 1.5, true)); sites.TryAdd("s", "source", default);
            var receiver = new TypedReceiver(new LiquidMaterialDefinition("water", 1), new LiquidMaterialDefinition("oil", .8));
            Assert.That(receiver.Liquids.TryDeposit(default, "oil", 4), Is.True);
            Assert.That(sites.EmitSources(100, receiver), Is.Zero);
            Assert.That(receiver.Liquids.FluidAt(default), Is.EqualTo("oil")); Assert.That(receiver.Liquids.UnitsAt(default), Is.EqualTo(4));
            Assert.That(sites.Capture()[0].fractionalUnits, Is.Zero);
            Assert.That(receiver.Liquids.TryWithdraw(default, "oil", 4, () => true), Is.True);
            Assert.That(sites.EmitSources(.5, receiver), Is.Zero);
            Assert.That(sites.EmitSources(.5, receiver), Is.EqualTo(1));
            Assert.That(receiver.Liquids.FluidAt(default), Is.EqualTo("water")); Assert.That(receiver.Liquids.TotalUnits, Is.EqualTo(1));
        }
    }
}
