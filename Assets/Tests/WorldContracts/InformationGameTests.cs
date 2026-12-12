using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Intelligence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Trade;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public static class InformationGameTests
    {
        private static readonly EnvironmentStepInputs Air = new(20,70);
        public const string Agent = "information-agent";
        public static GridWorld NewGame(bool regionalOnly = false) => CreateGame(regionalOnly, false);
        private static GridWorld InterviewWorld() => CreateGame(true, true);
        private static GridWorld CreateGame(bool regionalOnly, bool informedGuests)
        {
            var catalog = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
            ResidentRoutineSO routine = null;
            UnityEngine.Object patronage = null;
            try
            {
                using var settings = new SerializedObject(catalog);
                routine = UnityEngine.Object.Instantiate((ResidentRoutineSO)settings.FindProperty("residentRoutine").objectReferenceValue);
                using (var needs = new SerializedObject(routine))
                {
                    // Isolate information, payment and transport contracts with stable needs.
                    // This fixture does not demonstrate sustained survival operations.
                    ResidentNeedTests.HoldNeedsAtFraction(needs);
                    needs.ApplyModifiedPropertiesWithoutUndo();
                }
                settings.FindProperty("residentRoutine").objectReferenceValue = routine;
                if (informedGuests)
                {
                    using var informationSettings = new SerializedObject(settings.FindProperty("information").objectReferenceValue);
                    var profiles = informationSettings.FindProperty("profiles");
                    var origins = new List<UnityEngine.Object>();
                    for (int i = 0; i < profiles.arraySize; i++)
                    {
                        using var profile = new SerializedObject(profiles.GetArrayElementAtIndex(i).objectReferenceValue);
                        var origin = profile.FindProperty("guestOrigin").objectReferenceValue;
                        if (origin != null && !origins.Contains(origin)) origins.Add(origin);
                    }
                    Assert.That(origins.Count, Is.GreaterThan(0), "The interview requires authored guest information contacts.");
                    patronage = UnityEngine.Object.Instantiate(settings.FindProperty("patronage").objectReferenceValue);
                    using var visitors = new SerializedObject(patronage);
                    var registered = visitors.FindProperty("origins");
                    registered.arraySize = origins.Count;
                    for (int i = 0; i < origins.Count; i++) registered.GetArrayElementAtIndex(i).objectReferenceValue = origins[i];
                    visitors.ApplyModifiedPropertiesWithoutUndo();
                    settings.FindProperty("patronage").objectReferenceValue = patronage;
                }
                settings.ApplyModifiedPropertiesWithoutUndo();
                var cell = new CellData(TerrainKind.Ground, CellArea.Interior);
                var world = regionalOnly ? catalog.CreateRegionalWorld(32, 9, cell, seed: 111) : catalog.CreateNewGame(32, 9, cell, seed: 111);
                Assert.That(world.Construction.Workforce.TryAdd(Agent, new CellCoord(5,0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(Agent), Is.True);
                foreach (string kind in ResidentWorkKinds.Supported)
                    Assert.That(world.Residents.TrySetWorkPriority(Agent,kind,kind == ResidentWorkKinds.Intelligence ? 1 : 0), Is.True);
                return world;
            }
            finally
            {
                if (patronage != null) UnityEngine.Object.DestroyImmediate(patronage);
                if (routine != null) UnityEngine.Object.DestroyImmediate(routine);
                UnityEngine.Object.DestroyImmediate(catalog);
            }
        }
        private static void Place(GridWorld world,string id,string kind,int x) =>
            Assert.That(world.Facilities.TryPlaceForSetup(id,kind,new CellCoord(x,0),0,out var reason),Is.True,reason);
        public static IEnumerable<(GridWorld world,string moment)> Frames(Action<InformationOffer> requestInPanel = null)
        {
            var world = InterviewWorld();
            Assert.That(world.Information.Knowledge.HasSite("fort:human-capital"),Is.False);
            Place(world,"shelf","shop-shelf",3); Place(world,"checkout","shop-checkout",8);
            Place(world,"store","warehouse",16);
            Assert.That(world.Facilities.TryDepositItem("store","wood",5),Is.True);
            Assert.That(world.Facilities.TryDepositItem("shelf","drinking-water",10),Is.True);
            Assert.That(world.Shops.TryAdmit(new CellCoord(0,0),10,1),Is.True);
            Assert.That(world.Defense.TryPlanRaid("warehouse-raid","store","invader:scout",new CellCoord(0,0),2,10,300,out var reason),Is.True,reason);
            var guestStates = new Dictionary<string, string>();
            Until(world, () =>
            {
                foreach (var guest in world.Shops.Customers)
                {
                    bool hasPatron = world.Patrons.TryRead(guest.CharacterId, out var patron);
                    guestStates[guest.CharacterId] = guest.CharacterId + " phase=" + guest.Phase + " cell=" + guest.Cell +
                        " next=" + guest.NextCell + " arrivalOffset=" + guest.ArrivalOffsetX + " progress=" + guest.TravelFraction + " speed=" + guest.WalkingCellsPerSecond +
                        " shelf=" + guest.ShelfId + " checkout=" + guest.CheckoutId + " kitchen=" + guest.KitchenId +
                        " converse=" + world.Shops.CanConverseWith(guest.CharacterId) + " patron=" + hasPatron +
                        " visiting=" + patron.IsVisiting + " origin=" + patron.OriginId + " favor=" + patron.Favor;
                }
                return world.Information.Offers("information:guest").Any(o => o.Subject.StartsWith("raid:"));
            }, "Guest did not stop at a shop station.", () => "activeGuests=" + world.Shops.Customers.Count + " lastObserved=" + string.Join(";", guestStates.Values));
            yield return(world,"before-interview");
            var offered = world.Information.Offers("information:guest").First(o=>o.Subject.StartsWith("raid:"));
            if (requestInPanel == null) Assert.That(world.Information.TryRequest("information:guest",offered.SourceId,offered.Subject,out reason),Is.True,reason);
            else { requestInPanel(offered); Assert.That(world.Information.Requests.Count,Is.EqualTo(1)); }
            Until(world,()=>world.Information.Requests.Count>0 && world.Information.Requests[0].Worker != null,"Resident did not claim the interview.");
            yield return(world,"interview-claimed");
            var cancelled = HexCampaignTests.Reload(world);
            Assert.That(cancelled.Information.TryCancel(cancelled.Information.Requests[0].Id,out reason),Is.True,reason);
            cancelled.Tick(.2,Air);
            Assert.That(cancelled.Information.Requests.Count,Is.Zero);
            Assert.That(cancelled.Information.Knowledge.Reports.Any(r=>r.Subject==offered.Subject),Is.False);
            world = HexCampaignTests.Reload(world);
            Until(world,()=>world.Information.Requests.Count==0,"Resident interview did not finish after reload.");
            Assert.That(world.Information.Knowledge.TryReadForecast(offered.Subject,out var forecast),Is.True);
            Assert.That(forecast.IndependentSources,Is.EqualTo(1));
            Assert.That(world.Information.Knowledge.Reports.Count(r=>r.Subject==offered.Subject),Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(Agent).Any(r=>r.Description.Contains("정보 수집")),Is.True);
            yield return(world,"interview-completed");
            Assert.That(world.Information.TryRequest("information:guest",offered.SourceId,offered.Subject,out _),Is.False);
            world = HexCampaignTests.Reload(world);
            Assert.That(world.Information.Knowledge.Reports.Count(r=>r.Subject==offered.Subject),Is.EqualTo(1));
            Assert.That(world.Defense.TryReadPlan(out var plan),Is.True);
            Assert.That(plan.PreparationRemaining,Is.GreaterThan(0));
            yield return(world,"report-reloaded");

            world = NewGame();
            string target = world.Campaign.Region.Sites.First(s=>!s.IsPrimary).Id;
            int before = world.Campaign.Region.Cells.Count(c=>world.Information.Knowledge.IsKnown(c.Cell));
            Assert.That(world.Campaign.TryDepart(target,new[]{Agent},ExpeditionMode.Reconnaissance,out reason),Is.True,reason);
            Until(world,()=>world.Campaign.TravelCell!=world.Campaign.Region.Home,"Scout did not reach another hex.");
            yield return(world,"scout-outbound");
            world = HexCampaignTests.Reload(world);
            bool enteredBattle = false;
            for(int i=0;i<2400 && world.Campaign.Phase!=ExpeditionPhase.Home;i++)
            {
                world.Tick(.1,Air); enteredBattle |= world.Campaign.Phase==ExpeditionPhase.Siege;
                if(i%50==0) yield return(world,"scouting-"+i);
            }
            Assert.That(world.Campaign.Phase,Is.EqualTo(ExpeditionPhase.Home));
            Assert.That(enteredBattle,Is.False);
            Assert.That(world.Campaign.Region.Cells.Count(c=>world.Information.Knowledge.IsKnown(c.Cell)),Is.GreaterThan(before));
            Assert.That(world.Information.Knowledge.Reports.Count(r=>r.SourceLabel.StartsWith("답사")),Is.EqualTo(1));
            world = HexCampaignTests.Reload(world);
            Assert.That(world.Information.Knowledge.Reports.Count(r=>r.SourceLabel.StartsWith("답사")),Is.EqualTo(1));
            Assert.That(world.Campaign.CanDepart(Agent),Is.True);
            yield return(world,"scout-returned");
        }
        [Test] public static void RealResidentInterviewsAndScoutsAcrossSave() { foreach(var _ in Frames()) {} }
        [Test] public static void MerchantPurchaseUsesActualRevenueAndCannotChargeTwice()
        {
            var world=NewGame(regionalOnly: true); Place(world,"store","warehouse",16);
            Assert.That(world.Facilities.TryDepositItem("store","ingot",10),Is.True);
            Assert.That(world.Trade.TryRequestVisit(CaravanTradeTests.Caravan,new CellCoord(0,0),out var reason),Is.True,reason);
            Until(world,()=>world.Trade.ActiveId==CaravanTradeTests.Caravan,"The registered caravan did not arrive at the local entrance.");
            var offer=world.Information.Offers("information:purchase").First(o=>o.Subject=="site:fort:human-capital");
            Assert.That(world.Information.TryRequest("information:purchase",offer.SourceId,offer.Subject,out _),Is.False);
            Assert.That(world.Information.Knowledge.HasSite("fort:human-capital"),Is.False);
            Assert.That(world.Residents.TrySetWorkPriority(Agent,ResidentWorkKinds.Hauling,1),Is.True);
            Assert.That(world.Trade.TrySell("ingot",10,"store",out reason),Is.True,reason);
            Until(world,()=>world.Trade.Balance>=70,"Physical ingot handovers did not settle.");
            long balance=world.Trade.Balance;
            Assert.That(world.Information.TryRequest("information:purchase",offer.SourceId,offer.Subject,out reason),Is.True,reason);
            Assert.That(world.Trade.Balance,Is.EqualTo(balance-40));
            Assert.That(world.Information.Knowledge.HasSite("fort:human-capital"),Is.True);
            world=HexCampaignTests.Reload(world);
            Assert.That(world.Information.TryRequest("information:purchase",offer.SourceId,offer.Subject,out _),Is.False);
            Assert.That(world.Trade.Balance,Is.EqualTo(balance-40));
        }
        [Test] public static void PrisonerCanOnlyReportTheCapturedMission()
        {
            var world=NewGame(regionalOnly: true); Place(world,"store","warehouse",12); Place(world,"prison","prison-workshop",5);
            Assert.That(world.Facilities.TryDepositItem("store","wood",2),Is.True);
            Assert.That(world.Defense.TryAnnounceRaid("warehouse-raid","store",out var notice),Is.True);
            Assert.That(world.Defense.TrySendRaider(notice,"invader:scout",new CellCoord(5,0)),Is.True);
            string id=world.Defense.ReadInvader(0).CharacterId;
            Assert.That(world.Bodies.TryInjure(id, "leg:left", 100), Is.True);
            Assert.That(world.Bodies.TryInjure(id, "leg:right", 100), Is.True);
            Assert.That(world.Bodies.TryReadVitals(id, out var downed) && downed.IsDowned && downed.IsConscious, Is.True,
                "The interview fixture requires a conscious captive with mobility injuries.");
            Assert.That(world.TryCaptureInvader(id,"prison",out var reason),Is.True,reason);
            Until(world, () => world.Captivity.TryRead(id, out var prisoner) && !prisoner.InTransit,
                "The captured raider did not complete the reserved escort into prison.",
                () => world.Captivity.TryRead(id, out var prisoner)
                    ? "prisoner=" + id + " transit=" + prisoner.InTransit + " escort=" + prisoner.EscortResidentId +
                        " together=" + prisoner.EscortTogether + " blocked=" + prisoner.EscortBlocked + " manual=" + prisoner.AwaitingManualEscort
                    : "missing prisoner=" + id);
            Assert.That(world.Captivity.TryRead(id,out var before),Is.True);
            Assert.That(before.HasIntel,Is.False);
            Assert.That(before.InTransit, Is.False, "The captive must be inside the authored prison before interviewing.");
            Assert.That(before.IsConscious && before.CanIntimidate, Is.True, "The captive must be conscious and available for mission interrogation.");
            var offer=world.Information.Offers("information:prisoner").Single(o=>o.Subject=="captured-mission");
            Assert.That(world.Information.TryRequest("information:prisoner",id,offer.Subject,out reason),Is.True,reason);
            world=HexCampaignTests.Reload(world);
            Until(world,()=>world.Information.Requests.Count==0,"Prison interview did not finish.");
            var report=world.Information.Knowledge.Reports.Single(r=>r.Subject=="captured-mission");
            Assert.That(world.Captivity.TryRead(id,out var after),Is.True);
            Assert.That(after.HasIntel,Is.True);
            Assert.That(report.SourceLabel,Does.Contain("warehouse-raid").And.Contain("store"));
            Assert.That(report.EarliestArrival,Is.Null);
            var location=world.Information.Offers("information:prisoner").Single(o=>o.Subject=="site:fort:human-capital");
            Assert.That(world.Information.Knowledge.HasSite("fort:human-capital"),Is.False);
            Assert.That(world.Information.TryRequest("information:prisoner",id,location.Subject,out reason),Is.True,reason);
            Until(world,()=>world.Information.Requests.Count==0,"Prisoner map disclosure did not finish.");
            Assert.That(world.Information.Knowledge.HasSite("fort:human-capital"),Is.True);
        }
        [Test] public static void LegacyWorldRejectsReconnaissanceBeforeDeparture()
        {
            var catalog=AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var world=catalog.CreateWorld(32,9,new CellData(TerrainKind.Ground,CellArea.Interior));
            Assert.That(world.Campaign.Region,Is.Null);
            Assert.That(world.Construction.Workforce.TryAdd(Agent,new CellCoord(5,0),4),Is.True);
            Assert.That(world.Residents.TryEnroll(Agent),Is.True);
            Assert.That(world.Campaign.TryDepart(ExpeditionContractTests.Fort,new[]{Agent},ExpeditionMode.Reconnaissance,out var reason),Is.False);
            Assert.That(reason,Is.Not.Empty); Assert.That(world.Campaign.Phase,Is.EqualTo(ExpeditionPhase.Home));
            Assert.That(world.Campaign.CanDepart(Agent),Is.False);
        }
        private static void Until(GridWorld world,Func<bool> done,string message,Func<string> diagnostic = null)
        {
            for(int i=0;i<1800&&!done();i++)world.Tick(.1,Air);
            if (done()) return;
            world.Residents.TryRead(Agent, out var resident);
            Assert.Fail(message + " " + diagnostic?.Invoke() + " balance=" + world.Trade.Balance + " action=" + resident.Action + " target=" + resident.TargetId +
                " care=" + resident.SelfCareStatus + " hunger=" + ResidentNeedTests.Read(world, Agent, "need:hunger") +
                " thirst=" + ResidentNeedTests.Read(world, Agent, "need:thirst") + " " +
                string.Join(";",world.Information.Requests.Select(s=>s.Label+":"+s.Worker+":"+s.Problem)));
        }
    }
}
