using System;
using System.Linq;
using DungeonStory.World.Inventory;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FoodExposureContractTests
    {
        public static void Verify()
        {
            MarkingSplitsOnlyNewestUnitsWithoutChangingAgeOrQuantity();
            ReservedSharesKeepTheirDoseAcrossPartialTransfers();
            ExposureRoundTripPreservesConcentrationsAndLegacyLots();
            InvalidMarkAndSavedDuplicatesLeaveStockUnchanged();
            EqualAgeCleanAndExposedFoodDoNotMerge();
        }
        [Test] public static void PublicFoodExposureContracts() => Verify();
        [TestCase(false)]
        [TestCase(true)]
        public static void FreshMergedOutputIsMarkedInsteadOfOlderReservedOrExposedLot(bool reserveOld)
        {
            var f = new Fixture();
            Assert.That(f.Source.TryAdd("meal", 4), Is.True);
            Assert.That(f.Source.TryMarkFoodExposure("meal", 1, new[] { new FoodExposure("old", .2) }), Is.True);
            StockReservation held = default;
            if (reserveOld) Assert.That(f.Source.TryReserve("old-claim", "meal", 4, out held), Is.True);
            // Release only the clean lot by transferring it back from another container.
            if (reserveOld)
            {
                Assert.That(held.CollectPortion("meal", 3, f.Store), Is.True);
                Assert.That(f.Store.TryTransferTo(f.Source, "meal", 3), Is.True);
            }
            Assert.That(f.Source.TryAdd("meal", 2), Is.True);
            Assert.That(f.Source.TryMarkFoodExposure("meal", 2, new[] { new FoodExposure("new", .3) }), Is.True);
            if (reserveOld)
            {
                Assert.That(Dose(held, "old"), Is.EqualTo(.2).Within(1e-12));
                Assert.That(Dose(held, "new"), Is.Zero);
                Assert.That(held.Release(), Is.True);
            }
            Assert.That(f.Source.TryReserve("all-after", "meal", 6, out var all), Is.True);
            Assert.That(Dose(all, "old"), Is.EqualTo(.2).Within(1e-12));
            Assert.That(Dose(all, "new"), Is.EqualTo(.6).Within(1e-12));
        }
        private sealed class Fixture
        {
            internal readonly StockLifecycle Life = new();
            internal readonly StockInventory Source = new(30), Store = new(30);
            internal Fixture()
            {
                Assert.That(Life.TryRegisterDefinition("meal", new PerishabilityDefinition("meal-life", 100, new TemperatureAgeRate(20, 1))), Is.True);
                Life.ObserveClimate("room",20); Life.Bind(Source,"room"); Life.Bind(Store,"room");
            }
        }
        private static double Dose(StockReservation claim,string pathogen) => claim.ReadFoodExposures().Where(e=>e.Pathogen==pathogen).Sum(e=>e.Dose);
        private static void MarkingSplitsOnlyNewestUnitsWithoutChangingAgeOrQuantity()
        {
            var f=new Fixture(); Assert.That(f.Source.TryAdd("meal",5),Is.True); f.Life.Advance(10);
            double age=f.Source.ReadLot(0).RemainingFraction;
            var values=new[]{new FoodExposure("food-fever",.4)};
            Assert.That(f.Source.TryMarkFoodExposure("meal",2,values),Is.True);
            values[0]=new FoodExposure("other",1);
            Assert.That(f.Source.Count("meal"),Is.EqualTo(5)); Assert.That(f.Source.LotCount,Is.EqualTo(2));
            for(int i=0;i<f.Source.LotCount;i++)Assert.That(f.Source.ReadLot(i).RemainingFraction,Is.EqualTo(age).Within(1e-12));
            Assert.That(f.Source.TryReserve("eat-all","meal",5,out var claim),Is.True);
            var snapshot=claim.ReadFoodExposures();Assert.That(Dose(claim,"food-fever"),Is.EqualTo(.8).Within(1e-12));
            Assert.That(snapshot.Any(e=>e.Pathogen=="other"),Is.False);
            Assert.That(claim.Consume(),Is.True);Assert.That(claim.ReadFoodExposures(),Is.Empty);
            Assert.That(snapshot.Single().Dose,Is.EqualTo(.8).Within(1e-12));
        }
        private static void ReservedSharesKeepTheirDoseAcrossPartialTransfers()
        {
            var f=new Fixture();Assert.That(f.Source.TryAdd("meal",5),Is.True);
            Assert.That(f.Source.TryReserve("clean","meal",2,out var clean),Is.True);
            Assert.That(f.Source.TryMarkFoodExposure("meal",3,new[]{new FoodExposure("food-fever",.4)}),Is.True);
            Assert.That(clean.ReadFoodExposures(),Is.Empty);
            Assert.That(f.Source.TryReserve("carrier","meal",3,out var carrier),Is.True);
            Assert.That(f.Source.TryMarkFoodExposure("meal",4,new[]{new FoodExposure("other",1)}),Is.False);
            Assert.That(Dose(carrier,"food-fever"),Is.EqualTo(1.2).Within(1e-12));
            Assert.That(carrier.CollectPortion("meal",1,f.Store),Is.True);
            Assert.That(Dose(carrier,"food-fever"),Is.EqualTo(.8).Within(1e-12));
            Assert.That(carrier.Collect(f.Store),Is.True);
            Assert.That(f.Store.TryReserve("diner","meal",3,out var diner),Is.True);
            Assert.That(Dose(diner,"food-fever"),Is.EqualTo(1.2).Within(1e-12));
            Assert.That(clean.ReadFoodExposures(),Is.Empty);Assert.That(clean.Release(),Is.True);
        }
        private static StockLifecycle Life()
        {
            var life=new StockLifecycle();Assert.That(life.TryRegisterDefinition("meal",new PerishabilityDefinition("meal-life",100,new TemperatureAgeRate(20,1))),Is.True);
            life.ObserveClimate("room",20);return life;
        }
        private static void ExposureRoundTripPreservesConcentrationsAndLegacyLots()
        {
            var f=new Fixture();Assert.That(f.Source.TryAdd("meal",3),Is.True);
            Assert.That(f.Source.TryMarkFoodExposure("meal",2,new[]{new FoodExposure("a",.2),new FoodExposure("b",.3)}),Is.True);
            var saved=f.Source.CaptureLots();var loaded=new StockInventory(30);Assert.That(loaded.TryAdd("meal",3),Is.True);
            Life().BindRestored(loaded,"room",saved);
            Assert.That(loaded.TryReserve("eat","meal",3,out var claim),Is.True);
            Assert.That(Dose(claim,"a"),Is.EqualTo(.4).Within(1e-12));Assert.That(Dose(claim,"b"),Is.EqualTo(.6).Within(1e-12));
            var legacy=new StockInventory(30);Assert.That(legacy.TryAdd("meal",1),Is.True);
            Life().BindRestored(legacy,"room",new[]{new SavedStockLot{id=100,item="meal",units=1,remaining=1000,exposures=null}});
            Assert.That(legacy.TryReserve("old","meal",1,out var old),Is.True);Assert.That(old.ReadFoodExposures(),Is.Empty);
        }
        private static void InvalidMarkAndSavedDuplicatesLeaveStockUnchanged()
        {
            var f=new Fixture();Assert.That(f.Source.TryAdd("meal",2),Is.True);long revision=f.Source.Revision;
            Assert.That(f.Source.TryMarkFoodExposure("meal",1,new[]{default(FoodExposure)}),Is.False);
            Assert.That(f.Source.TryMarkFoodExposure("meal",1,new[]{new FoodExposure("a",.2),new FoodExposure("a",.3)}),Is.False);
            Assert.That(f.Source.TryMarkFoodExposure("unknown",1,new[]{new FoodExposure("a",.2)}),Is.False);
            Assert.That(f.Source.Revision,Is.EqualTo(revision));Assert.That(f.Source.LotCount,Is.EqualTo(1));
            var saved=f.Source.CaptureLots();saved[0].exposures=new[]{new SavedFoodExposure{pathogen="a",dosePerUnit=.2},new SavedFoodExposure{pathogen="a",dosePerUnit=.3}};
            var target=new StockInventory(30);Assert.That(target.TryAdd("meal",2),Is.True);var life=Life();
            Assert.Throws<ArgumentException>(()=>life.BindRestored(target,"room",saved));
            Assert.That(target.Count("meal"),Is.EqualTo(2));Assert.That(target.LotCount,Is.Zero);
            saved[0].exposures=null;life.BindRestored(target,"room",saved);Assert.That(target.LotCount,Is.EqualTo(1));
        }
        private static void EqualAgeCleanAndExposedFoodDoNotMerge()
        {
            var f=new Fixture();Assert.That(f.Source.TryAdd("meal",3),Is.True);
            Assert.That(f.Source.TryMarkFoodExposure("meal",1,new[]{new FoodExposure("a",.4)}),Is.True);
            Assert.That(f.Source.TryAdd("meal",2),Is.True);Assert.That(f.Source.LotCount,Is.EqualTo(2));
            Assert.That(f.Source.TryReserve("all","meal",5,out var claim),Is.True);Assert.That(Dose(claim,"a"),Is.EqualTo(.4).Within(1e-12));
        }
    }
}
