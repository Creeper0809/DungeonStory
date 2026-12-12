using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.JourneyCare;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;
using Care = DungeonStory.World.JourneyCare.JourneyCare;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class JourneyCareContractTests
    {
        private static StockLifecycle PurchaseLife()
        {
            var life = new StockLifecycle();
            Assert.That(life.TryRegisterDefinition("food", new PerishabilityDefinition("journey-food", 10,
                new TemperatureAgeRate(20, 1))), Is.True);
            life.ObserveClimate("warm", 20);
            return life;
        }

        private static Care UnassistedCare(TravelSimulation travel, Characters characters, StockLifecycle life,
            Dictionary<string, StockInventory> packs, Func<string, int> mass = null)
        {
            var care = new Care(travel.Parties, characters, mass ?? (_ => 1000), item => item == "food" || item == "water", () => true,
                (stock, actor, saved) =>
                {
                    if (saved == null) life.Bind(stock, "warm");
                    else life.BindRestored(stock, "warm", saved);
                    packs.Add(actor, stock);
                });
            care.Configure(Array.Empty<JourneyCareDefinition>());
            return care;
        }

        [Test]
        public void UnassistedTraveller_PurchasedFoodKeepsItsLotAndAgeAcrossJsonRestore()
        {
            var travel = Travel();
            Start(travel, "buyer");
            var life = PurchaseLife();
            var packs = new Dictionary<string, StockInventory>();
            var care = UnassistedCare(travel, new Characters(), life, packs);
            care.Advance(0);
            Assert.That(packs.ContainsKey("buyer"), Is.True);
            Assert.That(packs["buyer"].Total, Is.Zero);
            var purchases = new StockInventory(4);
            life.Bind(purchases, "warm");
            Assert.That(purchases.TryAdd("food", 2), Is.True);
            life.Advance(6);
            long id = purchases.ReadLot(0).Id;
            Assert.That(care.ReceivePurchases("buyer", purchases, true), Is.True);
            Assert.That(purchases.Total, Is.Zero);
            Assert.That(packs["buyer"].ReadLot(0).Id, Is.EqualTo(id));
            Assert.That(packs["buyer"].ReadLot(0).RemainingFraction, Is.EqualTo(.4).Within(1e-9));
            var saved = RoundTrip(care);
            var restoredTravel = Travel(); restoredTravel.Restore(travel.Capture());
            var restoredLife = PurchaseLife();
            var restoredPacks = new Dictionary<string, StockInventory>();
            var restored = UnassistedCare(restoredTravel, new Characters(), restoredLife, restoredPacks);
            restored.Restore(saved);
            Assert.That(restoredPacks["buyer"].ReadLot(0).Id, Is.EqualTo(id));
            Assert.That(restoredPacks["buyer"].Count("food"), Is.EqualTo(2));
            Assert.That(restoredPacks["buyer"].ReadLot(0).RemainingFraction, Is.EqualTo(.4).Within(.001));
            restoredLife.Advance(5);
            Assert.That(restoredPacks["buyer"].SpoiledCount("food"), Is.EqualTo(2));
        }

        [Test]
        public void ReceivePurchases_MixedMassOrReservedUnitsRejectWithoutPartialTransfer_ThenValidCargoFits()
        {
            var travel = Travel(); Start(travel, "buyer");
            var life = PurchaseLife();
            var packs = new Dictionary<string, StockInventory>();
            int Mass(string item) => item == "food" ? 15000 : 12000;
            var care = UnassistedCare(travel, new Characters(), life, packs, Mass);
            care.Advance(0);
            var purchases = new StockInventory(40, massGrams: Mass);
            life.Bind(purchases, "warm");
            Assert.That(purchases.TryAdd("food", 1), Is.True);
            Assert.That(purchases.TryAdd("water", 1), Is.True);
            Assert.That(care.ReceivePurchases("buyer", purchases, true), Is.False);
            Assert.That(purchases.Count("food"), Is.EqualTo(1));
            Assert.That(purchases.Count("water"), Is.EqualTo(1));
            Assert.That(packs["buyer"].Total, Is.Zero);
            Assert.That(purchases.TryReserve("remove-water", "water", 1, out var water), Is.True);
            Assert.That(water.Consume(), Is.True);
            Assert.That(purchases.TryReserve("other-owner", "food", 1, out var held), Is.True);
            Assert.That(care.ReceivePurchases("buyer", purchases, true), Is.False);
            Assert.That(held.Holds("food", 1), Is.True);
            Assert.That(purchases.Count("food"), Is.EqualTo(1));
            Assert.That(packs["buyer"].Total, Is.Zero);
            Assert.That(held.Release(), Is.True);
            Assert.That(care.ReceivePurchases("buyer", purchases, true), Is.True);
            Assert.That(purchases.Total, Is.Zero);
            Assert.That(packs["buyer"].Count("food"), Is.EqualTo(1));
        }

        [Test]
        public void ReceiveOwnedPurchases_AfterCarryingFactorDrops_RepackagesWithinBaseCapacity()
        {
            var travel = Travel(); Start(travel, "buyer");
            var life = PurchaseLife();
            var characters = new Characters();
            var packs = new Dictionary<string, StockInventory>();
            var care = UnassistedCare(travel, characters, life, packs);
            care.Advance(0);
            Assert.That(care.PurchaseAllowance("buyer").Value.FreeUnitsFor("food"), Is.GreaterThan(0));
            var purchases = new StockInventory(4);
            life.Bind(purchases, "warm");
            Assert.That(purchases.TryAdd("food", 2), Is.True);
            life.Advance(6);
            long id = purchases.ReadLot(0).Id;
            characters.CarryFactor = 0;
            Assert.That(care.PurchaseAllowance("buyer").Value.FreeUnitsFor("food"), Is.Zero);
            Assert.That(care.ReceivePurchases("buyer", purchases, true), Is.True);
            Assert.That(purchases.Total, Is.Zero);
            Assert.That(packs["buyer"].Count("food"), Is.EqualTo(2));
            Assert.That(packs["buyer"].ReadLot(0).Id, Is.EqualTo(id));
            Assert.That(packs["buyer"].ReadLot(0).RemainingFraction, Is.EqualTo(.4).Within(1e-9));
            Assert.That(care.PurchaseAllowance("buyer").Value.FreeUnitsFor("food"), Is.Zero);
        }

        private static TravelSimulation Travel()
        {
            var map = HexWorld.Generate(new HexWorldDefinition(4, 3, 1, "plain",
                new[] { new HexTerrain("plain", "평지", 1, 1, true, 0x669944) },
                new[] { new HexSiteRule("goal", "목표", 1, 3, true) }), 81);
            var travel = new TravelSimulation(_ => 1);
            travel.Configure(map, new[] { new TravelPartyDefinition("scouts", "답사대", "settlement", new TravelProfile("walking", 1)) });
            return travel;
        }

        private static string Start(TravelSimulation travel, params string[] members)
        {
            Assert.That(travel.Parties.TryStart("scouts", members, new HexCoord(-2, 0), new HexCoord(2, 0), out var id, out var reason), Is.True, reason);
            return id;
        }

        private static Care Configure(TravelSimulation travel, Characters characters, bool automaticCamp = true,
            JourneySupply[] supplies = null, double efficiency = 1)
        {
            var care = new Care(travel.Parties, characters, _ => 1000, item => item == "food" || item == "medicine", () => true);
            care.Configure(new[] { new JourneyCareDefinition("scouts", supplies ?? Array.Empty<JourneySupply>(), automaticCamp, 1, 25, efficiency) });
            return care;
        }

        private static JourneyCareView Read(Care care, string party)
        {
            Assert.That(care.TryRead(party, out var view), Is.True);
            return view;
        }

        private static int Supplies(Care care, string party)
        {
            int total = 0;
            foreach (var stack in Read(care, party).Supplies) total += stack.Count;
            return total;
        }

        private static JourneyCareCheckpoint RoundTrip(Care care) =>
            JsonUtility.FromJson<JourneyCareCheckpoint>(JsonUtility.ToJson(care.Capture()));

        [Test]
        public void CampPausesTravelButEncounterHoldInterruptsWithoutCompletingRest()
        {
            var travel = Travel(); var characters = new Characters { WantsRest = true, RestSeconds = 10 };
            string party = Start(travel, "a"), opponent = Start(travel, "b");
            var care = Configure(travel, characters);
            care.Advance(.25);
            Assert.That(Read(care, party).Camping, Is.True);
            travel.Advance(2);
            Assert.That(travel.Parties.TryRead(party, out var view), Is.True);
            Assert.That(view.Cell, Is.EqualTo(new HexCoord(-2, 0)));
            Assert.That(view.Fraction, Is.Zero);
            Assert.That(travel.Parties.TryHoldPair(party, opponent, "ambush", out _, out var reason), Is.True, reason);
            care.Advance(.25);
            Assert.That(Read(care, party).Camping, Is.False);
            Assert.That(travel.Parties.TryRead(party, out view), Is.True);
            Assert.That(view.Held, Is.True);
            Assert.That(view.Resting, Is.False);
            Assert.That(characters.CompletedLogs, Is.Zero);
        }

        [Test]
        public void ConsumedNpcSuppliesStayConsumedAcrossJsonRestore()
        {
            var travel = Travel(); var characters = new Characters(); string party = Start(travel, "npc");
            var supplies = new[] { new JourneySupply("food", 1) };
            var care = Configure(travel, characters, false, supplies);
            care.Advance(0); care.Advance(2);
            Assert.That(characters.BodyEffects, Is.EqualTo(1));
            Assert.That(Supplies(care, party), Is.Zero);
            var restoredTravel = Travel(); restoredTravel.Restore(travel.Capture());
            var restoredCharacters = new Characters();
            var restored = Configure(restoredTravel, restoredCharacters, false, supplies);
            restored.Restore(RoundTrip(care));
            restored.Advance(2);
            Assert.That(Supplies(restored, party), Is.Zero);
            Assert.That(restoredCharacters.BodyEffects, Is.Zero);
            Assert.That(restored.Capture().packs.Length, Is.EqualTo(1), "An empty personal pack still prevents starting supplies from being issued again.");
        }

        [Test]
        public void ResidentsShareOriginalStockAndOnlyOneConsumesItsLastUnit()
        {
            var travel = Travel(); var characters = new Characters { Residents = true, SharedPack = new Pack() };
            Assert.That(characters.SharedPack.Stock.TryAdd("food", 1), Is.True);
            string party = Start(travel, "a", "b");
            var care = Configure(travel, characters, false, new[] { new JourneySupply("food", 0) });
            care.Advance(0); care.Advance(2);
            Assert.That(characters.SharedPack.Stock.Count("food"), Is.Zero);
            Assert.That(characters.SharedPack.Stock.Available("food"), Is.Zero);
            Assert.That(characters.BodyEffects, Is.EqualTo(1));
            Assert.That(care.Capture().packs, Is.Empty, "Resident bags remain owned by the resident inventory module.");
            Assert.That(Read(care, party).Camping, Is.False);
        }

        [Test]
        public void RestUsesElapsedTimeAndJsonRestoreCompletesOnlyOnce()
        {
            var travel = Travel(); var characters = new Characters { WantsRest = true, RestSeconds = 1 };
            string party = Start(travel, "a"); var care = Configure(travel, characters, efficiency: .5);
            care.Advance(.5);
            var saved = RoundTrip(care);
            Assert.That(saved.camps[0].rests[0].elapsed, Is.EqualTo(.25).Within(1e-9));
            Assert.That(characters.CompletedLogs, Is.Zero);
            var restoredTravel = Travel(); restoredTravel.Restore(travel.Capture());
            var restoredCharacters = new Characters { WantsRest = true, RestSeconds = 1 };
            var restored = Configure(restoredTravel, restoredCharacters, efficiency: .5);
            restored.Restore(saved);
            restored.Advance(1.5);
            Assert.That(restoredCharacters.LastElapsed, Is.EqualTo(1).Within(1e-9));
            Assert.That(restoredCharacters.CompletedLogs, Is.EqualTo(1));
            Assert.That(Read(restored, party).Camping, Is.False);
            restored.Advance(5);
            var finalTravel = Travel(); finalTravel.Restore(restoredTravel.Capture());
            var finalCharacters = new Characters(); var final = Configure(finalTravel, finalCharacters, efficiency: .5);
            final.Restore(RoundTrip(restored)); final.Advance(5);
            Assert.That(restoredCharacters.CompletedLogs, Is.EqualTo(1));
            Assert.That(finalCharacters.CompletedLogs, Is.Zero);
        }

        [Test]
        public void InvalidPackOrCampRejectsBeforeInstallingAnySavedCare()
        {
            var travel = Travel(); var characters = new Characters { WantsRest = true, RestSeconds = 10 };
            string party = Start(travel, "npc");
            var supplies = new[] { new JourneySupply("food", 2) };
            var care = Configure(travel, characters, supplies: supplies); care.Advance(.25);
            foreach (bool invalidCamp in new[] { false, true })
            {
                var candidateTravel = Travel(); candidateTravel.Restore(travel.Capture());
                var candidate = Configure(candidateTravel, new Characters { WantsRest = true, RestSeconds = 10 }, supplies: supplies);
                var malformed = RoundTrip(care);
                if (invalidCamp) malformed.camps[0].rests[0].actor = "outsider";
                else malformed.packs[0].stock[0].units = -1;
                Assert.Throws<ArgumentException>(() => candidate.Restore(malformed));
                Assert.That(candidate.Capture().packs, Is.Empty);
                Assert.That(candidate.Capture().camps, Is.Empty);
                Assert.That(Read(candidate, party).Camping, Is.False);
                Assert.That(candidateTravel.Parties.TryRead(party, out var view), Is.True);
                Assert.That(view.Resting, Is.True, "A rejected care restore must leave the travel candidate unchanged.");
                candidate.Restore(RoundTrip(care));
                Assert.That(Read(candidate, party).Camping, Is.True);
                Assert.That(Supplies(candidate, party), Is.EqualTo(1));
            }
        }

        [Test]
        public void TreatmentInterruptionEndsClaimWithoutReportingCompletion()
        {
            var travel = Travel(); var characters = new Characters { WantsRest = true, RestSeconds = 10, Treat = true };
            string party = Start(travel, "doctor", "patient"), opponent = Start(travel, "opponent");
            var care = Configure(travel, characters, supplies: new[] { new JourneySupply("medicine", 1, "field-aid") });
            care.Advance(.25);
            Assert.That(Read(care, party).Treating, Is.True);
            Assert.That(characters.Treatment, Is.Not.Null);
            Assert.That(Supplies(care, party), Is.EqualTo(1), "One unit is claimed by the active treatment.");
            care.Advance(.25);
            Assert.That(characters.Treatment.WorkSeconds, Is.EqualTo(.5));
            Assert.That(travel.Parties.TryHoldPair(party, opponent, "attack", out _, out var reason), Is.True, reason);
            care.Advance(.25);
            Assert.That(characters.Treatment.EndCalls, Is.EqualTo(1));
            Assert.That(characters.Treatment.Completions, Is.Zero);
            Assert.That(Read(care, party).Treating, Is.False);
            Assert.That(Supplies(care, party), Is.EqualTo(2), "Interrupted treatment returns the unspent claim.");
            Assert.That(characters.CompletedLogs, Is.Zero);
        }

        private sealed class Pack : ITravelPack
        {
            internal readonly StockInventory Stock = new(25);
            public int Available(string item) => Stock.Available(item);
            public int FreeUnits(string item) => Stock.RemainingLoad().FreeUnitsFor(item);
            public bool TryReceive(StockInventory.TransferPort source, string item, int units) => source.TryTransferTo(Stock.Transfers, item, units);
            public bool TryGiveTo(StockInventory.TransferPort destination, string item, int units) => Stock.Transfers.TryTransferTo(destination, item, units);
            public bool TryReserve(string owner, string item, int units, out StockReservation reservation) => Stock.TryReserve(owner, item, units, out reservation);
        }

        private sealed class Characters : IJourneyCareCharacters
        {
            internal bool Residents, WantsRest, Treat;
            internal double RestSeconds = 10, LastElapsed, CarryFactor = 1;
            internal int BodyEffects, CompletedLogs;
            internal Pack SharedPack;
            internal Treatment Treatment;
            private readonly HashSet<string> served = new();
            public bool IsDeployed(string actor) => false;
            public bool Exists(string actor) => true;
            public bool IsResident(string actor) => Residents;
            public bool CanAct(string actor) => true;
            public double CarryingFactor(string actor) => CarryFactor;
            public bool NeedsTreatment(string patient, string procedure) => Treat && patient == "patient";
            public bool CanTreat(string clinician, string procedure) => Treat && clinician == "doctor";
            public bool NeedsServing(string actor, string item) => !served.Contains(actor);
            public bool TryReadResidentPack(string actor, out ITravelPack pack) { pack = SharedPack; return pack != null; }
            public bool TryServe(string actor, ITravelPack donor, string item)
            {
                if (served.Contains(actor) || !donor.TryReserve(actor, item, 1, out var claim)) return false;
                bool consumed = claim.TryConsumeIf(() => { BodyEffects++; served.Add(actor); return true; });
                if (!consumed) claim.Release();
                return consumed;
            }
            public string SelectRest(string actor, bool force) => WantsRest && (!Treat || actor == "patient") ? "sleep" : null;
            public bool AdvanceRest(string actor, string activity, double seconds, ref double elapsed, out bool completed)
            {
                elapsed += seconds; LastElapsed = elapsed; completed = elapsed >= RestSeconds;
                if (completed) WantsRest = false;
                return true;
            }
            public bool CanResumeRest(string activity, double elapsed, bool completed) => activity == "sleep" && double.IsFinite(elapsed) && elapsed >= 0 && (!completed || elapsed >= RestSeconds);
            public IJourneyTreatment TryBeginTreatment(string clinician, string patient, ITravelPack donor, string procedure)
            {
                if (!Treat || clinician != "doctor" || patient != "patient" || Treatment != null ||
                    !donor.TryReserve("treatment", "medicine", 1, out var claim)) return null;
                Treatment = new Treatment(claim); return Treatment;
            }
            public void Record(string actor, string detail) { if (detail == "야영에서 수면을 마쳤다.") CompletedLogs++; }
        }

        private sealed class Treatment : IJourneyTreatment
        {
            private readonly StockReservation claim;
            private bool spent;
            internal int EndCalls, Completions;
            internal double WorkSeconds;
            internal Treatment(StockReservation claim) => this.claim = claim;
            public bool Advance(double seconds, ref uint random)
            {
                WorkSeconds += seconds;
                if (WorkSeconds < 10) return true;
                Assert.That(claim.Consume(), Is.True); spent = true; Completions++; return false;
            }
            public void End() { EndCalls++; if (!spent) Assert.That(claim.Release(), Is.True); }
        }
    }
}
