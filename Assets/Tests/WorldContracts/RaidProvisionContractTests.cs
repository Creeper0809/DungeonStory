using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using NUnit.Framework;
namespace DungeonStory.Tests.WorldContracts
{
    public sealed class RaidProvisionContractTests
    {
        [Test]
        public void PreparedDepartureTransfersRealStockToAllBagsBeforeObserversAndCannotCommitTwice()
        {
            var source=new StockInventory(20);source.TryAdd("wood",10);
            var first=new StockInventory(4);var second=new StockInventory(4);
            Assert.That(source.TryPrepareTransfers("departure",new[]{new StockTransferTarget(first.Transfers,"wood",2),new StockTransferTarget(second.Transfers,"wood",3)},out var batch),Is.True);
            using(batch)
            {
                Assert.That(source.Count("wood"),Is.EqualTo(10));Assert.That(source.Available("wood"),Is.EqualTo(5));
                Assert.That(first.TryAdd("stone",3),Is.False,"Reserved receiving space must protect the whole shipment.");
                int departureCalls=0,observations=0;
                source.ContentsChanged+=()=>{observations++;Assert.That(first.Count("wood"),Is.EqualTo(2));Assert.That(second.Count("wood"),Is.EqualTo(3));};
                Assert.That(batch.TryCommit(()=>{departureCalls++;return true;}),Is.True);
                Assert.That(source.Count("wood"),Is.EqualTo(5));Assert.That(first.Count("wood"),Is.EqualTo(2));Assert.That(second.Count("wood"),Is.EqualTo(3));
                Assert.That(departureCalls,Is.EqualTo(1));Assert.That(observations,Is.GreaterThan(0));Assert.That(batch.TryCommit(()=>true),Is.False);
            }
        }
        [Test]
        public void MaterialShortageReleasesEarlierSourceAndBagReservations()
        {
            var source=new StockInventory(20);source.TryAdd("wood",4);
            var first=new StockInventory(4);var second=new StockInventory(4);
            Assert.That(source.TryPrepareTransfers("short",new[]{new StockTransferTarget(first.Transfers,"wood",3),new StockTransferTarget(second.Transfers,"wood",3)},out var batch),Is.False);
            Assert.That(batch,Is.Null);Assert.That(source.Available("wood"),Is.EqualTo(4));Assert.That(first.TryAdd("stone",4),Is.True);Assert.That(second.TryAdd("stone",4),Is.True);
            Assert.That(source.Count("wood"),Is.EqualTo(4));
        }
        [Test]
        public void AFullLaterBagRejectsEntireShipmentWithoutLosingOrDuplicatingItems()
        {
            var source=new StockInventory(20);source.TryAdd("wood",8);var first=new StockInventory(4);var second=new StockInventory(1);
            Assert.That(source.TryPrepareTransfers("full",new[]{new StockTransferTarget(first.Transfers,"wood",2),new StockTransferTarget(second.Transfers,"wood",2)},out _),Is.False);
            Assert.That(source.Available("wood"),Is.EqualTo(8));Assert.That(first.Count("wood"),Is.Zero);Assert.That(second.Count("wood"),Is.Zero);Assert.That(first.TryAdd("stone",4),Is.True);
        }
        [Test]
        public void RejectedOrCancelledDepartureRetainsPhysicalStockAndReleasesAllClaims()
        {
            var source=new StockInventory(20);source.TryAdd("wood",8);var bag=new StockInventory(4);
            Assert.That(source.TryPrepareTransfers("cancel",new[]{new StockTransferTarget(bag.Transfers,"wood",4)},out var batch),Is.True);
            Assert.That(batch.TryCommit(()=>false),Is.False);Assert.That(source.Count("wood"),Is.EqualTo(8));Assert.That(bag.Count("wood"),Is.Zero);
            batch.Dispose();batch.Dispose();Assert.That(source.Available("wood"),Is.EqualTo(8));Assert.That(bag.TryAdd("stone",4),Is.True);
        }
        [Test]
        public void ActualRegisteredPersonalBagUsesItsWeightAndBodyCapacityFactor()
        {
            var items=new ItemInstances(_=>false);var bag=new StockInventory(10,massGrams:_=>1000);items.RegisterContainer("person",bag);
            Assert.That(items.TryCreateTransferTarget("person","wood",6,.5,out _),Is.False);
            Assert.That(items.TryCreateTransferTarget("person","wood",5,.5,out var target),Is.True);
            var source=new StockInventory(20);source.TryAdd("wood",6);
            Assert.That(source.TryPrepareTransfers("weighted",new[]{target},out var batch),Is.True);
            using(batch){Assert.That(batch.TryCommit(()=>true),Is.True);}
            Assert.That(items.AvailableContents("person","wood"),Is.EqualTo(5));Assert.That(source.Count("wood"),Is.EqualTo(1));
        }
        [Test]
        public void ExceptionBeforeDepartureCommitReleasesEveryReservation()
        {
            var source=new StockInventory(10);source.TryAdd("wood",5);var bag=new StockInventory(5);
            Assert.That(source.TryPrepareTransfers("exception",new[]{new StockTransferTarget(bag.Transfers,"wood",5)},out var batch),Is.True);
            using(batch)Assert.Throws<InvalidOperationException>(()=>batch.TryCommit(()=>throw new InvalidOperationException("departure rejected")));
            Assert.That(source.Available("wood"),Is.EqualTo(5));Assert.That(bag.Count("wood"),Is.Zero);Assert.That(bag.TryAdd("stone",5),Is.True);
        }
        [Test]
        public void AcceptedPlanPreservesImmutableProvisionTargetsWhenReduced()
        {
            var supplies=new[]{new RaidProvision("engineer","wood",12)};
            var plan=new RaidPlanDefinition("objective",new[]{new RaidRosterEntry("guard",2),new RaidRosterEntry("engineer",1)},default,2,1,supplies);
            supplies[0]=new RaidProvision("engineer","other",99);
            var reduced=plan.ForCount(2).WithPreparationWork(4);
            Assert.That(reduced.Provisions[0].Item,Is.EqualTo("wood"));Assert.That(reduced.Provisions[0].UnitsPerMember,Is.EqualTo(12));
            Assert.Throws<ArgumentException>(()=>new RaidPlanDefinition("objective",new[]{new RaidRosterEntry("engineer",1)},default,0,1,new[]{new RaidProvision("engineer","wood",1),new RaidProvision("engineer","wood",2)}));
        }
    }
}
