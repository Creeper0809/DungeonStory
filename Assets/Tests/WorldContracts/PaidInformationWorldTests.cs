using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Trade;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class PaidInformationWorldTests
    {
        private const string Agent = "paid-information-worker", Store = "information-store", Method = "information:purchase";
        private const string Subject = "site:fort:human-capital";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        private static GridWorld NewWorld()
        {
            var catalog = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
            var copies = new List<UnityEngine.Object> { catalog };
            try
            {
                using var settings = new SerializedObject(catalog);
                var routine = UnityEngine.Object.Instantiate((ResidentRoutineSO)settings.FindProperty("residentRoutine").objectReferenceValue);
                copies.Add(routine);
                using (var needs = new SerializedObject(routine))
                { ResidentNeedTests.HoldNeedsAtFraction(needs); needs.ApplyModifiedPropertiesWithoutUndo(); }
                settings.FindProperty("residentRoutine").objectReferenceValue = routine;
                var information = UnityEngine.Object.Instantiate(settings.FindProperty("information").objectReferenceValue);
                copies.Add(information);
                using (var input = new SerializedObject(information))
                {
                    var methods = input.FindProperty("methods"); bool found = false;
                    for (int i = 0; i < methods.arraySize; i++)
                    {
                        var original = methods.GetArrayElementAtIndex(i).objectReferenceValue;
                        using var read = new SerializedObject(original);
                        if (read.FindProperty("id").stringValue != Method) continue;
                        var method = UnityEngine.Object.Instantiate(original); copies.Add(method);
                        using var edit = new SerializedObject(method);
                        edit.FindProperty("requiredWork").doubleValue = 6;
                        edit.FindProperty("lifetime").doubleValue = 600;
                        edit.ApplyModifiedPropertiesWithoutUndo();
                        methods.GetArrayElementAtIndex(i).objectReferenceValue = method; found = true;
                    }
                    Assert.That(found, Is.True); input.ApplyModifiedPropertiesWithoutUndo();
                }
                settings.FindProperty("information").objectReferenceValue = information;
                settings.ApplyModifiedPropertiesWithoutUndo();
                var world = catalog.CreateRegionalWorld(32, 9, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 111);
                Assert.That(world.Construction.Workforce.TryAdd(Agent, new CellCoord(5, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(Agent), Is.True);
                foreach (var kind in ResidentWorkKinds.Supported)
                    Assert.That(world.Residents.TrySetWorkPriority(Agent, kind, kind == ResidentWorkKinds.Hauling ? 1 : 0), Is.True);
                Assert.That(world.Facilities.TryPlaceForSetup(Store, "warehouse", new CellCoord(16, 0), 0, out var reason), Is.True, reason);
                return world;
            }
            finally { for (int i = copies.Count - 1; i >= 0; i--) UnityEngine.Object.DestroyImmediate(copies[i]); }
        }
        private static void Until(GridWorld world, Func<bool> done, string message)
        {
            for (int i = 0; i < 1800 && !done(); i++) world.Tick(.1, Air);
            world.Residents.TryRead(Agent, out var resident);
            Assert.That(done(), Is.True, message + ": " + resident.Action + " / " + resident.TargetId + " / " +
                string.Join(";", world.Information.Requests.Select(r => r.Worker + ":" + r.Progress + ":" + r.Problem)));
        }
        private static string Visit(GridWorld world, int x)
        {
            Assert.That(world.Trade.TryRequestVisit(CaravanTradeTests.Caravan, new CellCoord(x, 0), out var id, out var reason), Is.True, reason);
            Until(world, () => world.Trade.TryReadVisit(id, out var row) && row.IsVisiting, "Selected caravan must reach its entrance");
            return id;
        }
        private static GridWorld Reload(GridWorld world)
        {
            var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out var restored, out var reason), Is.True, reason);
            return restored;
        }
        private static bool HasReport(GridWorld world) => world.Information.Knowledge.Reports.Any(r => r.Subject == Subject);

        [Test]
        public void ResidentWalksToSelectedVisitAndPaysOnceAfterWorkAcrossJson()
        {
            var world = NewWorld(); string first = Visit(world, 0);
            Assert.That(world.Facilities.TryDepositItem(Store, "ingot", 10), Is.True);
            Assert.That(world.Trade.TrySell(first, "ingot", 10, Store, out var reason), Is.True, reason);
            Until(world, () => world.Trade.Balance == 70, "Real shipment must fund the purchase");
            string second = Visit(world, 31);
            var offers = world.Information.Offers(Method).Where(o => o.Subject == Subject).ToArray();
            Assert.That(offers.Select(o => o.SourceId), Is.EquivalentTo(new[] { first, second }));
            Assert.That(world.Information.TryRequest(Method, CaravanTradeTests.Caravan, Subject, out _), Is.False, "Definition alias is ambiguous");
            Assert.That(world.Information.TryRequest(Method, second, Subject, out reason), Is.True, reason);
            world.Tick(.1, Air);
            Assert.That(world.Information.Requests.Single().Progress, Is.Zero);
            Assert.That(world.Trade.Balance, Is.EqualTo(70));
            Assert.That(world.Residents.TrySetWorkPriority(Agent, ResidentWorkKinds.Intelligence, 1), Is.True);
            Assert.That(world.Residents.TrySetWorkPriority(Agent, ResidentWorkKinds.Hauling, 0), Is.True);
            Until(world, () => world.Information.Requests.Single().Progress > 0, "Resident must walk and work at the selected contact");
            var worker = world.Construction.Workforce.WorkerSnapshots.Single(w => w.Id == Agent);
            Assert.That(worker.Cell.X, Is.InRange(30, 31));
            Assert.That(world.Trade.Balance, Is.EqualTo(70)); Assert.That(HasReport(world), Is.False);

            var cancelled = Reload(world);
            Assert.That(cancelled.Information.TryCancel(cancelled.Information.Requests.Single().Id, out reason), Is.True, reason);
            for (int i = 0; i < 80; i++) cancelled.Tick(.1, Air);
            Assert.That(cancelled.Trade.Balance, Is.EqualTo(70)); Assert.That(HasReport(cancelled), Is.False);

            var departed = Reload(world);
            Assert.That(departed.Trade.TryDepart(second, out reason), Is.True, reason);
            for (int i = 0; i < 80; i++) departed.Tick(.1, Air);
            Assert.That(departed.Information.Requests.Single().Problem, Is.Not.Empty);
            Assert.That(departed.Trade.Balance, Is.EqualTo(70)); Assert.That(HasReport(departed), Is.False);
            Assert.That(departed.Trade.TryReadVisit(first, out var survivor) && survivor.IsVisiting, Is.True);

            world = Reload(world);
            Until(world, () => world.Information.Requests.Count == 0, "Restored worker must finish and settle during the normal world tick");
            Assert.That(world.Trade.Balance, Is.EqualTo(30));
            Assert.That(world.Information.Knowledge.Reports.Count(r => r.Subject == Subject), Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(Agent).Count(r => r.Description.Contains("정보 구매")), Is.EqualTo(1));
            world = Reload(world);
            Assert.That(world.Information.TryRequest(Method, second, Subject, out _), Is.False);
            Assert.That(world.Trade.Balance, Is.EqualTo(30));
            Assert.That(world.Residents.GetRecentActivity(Agent).Count(r => r.Description.Contains("정보 구매")), Is.EqualTo(1));
        }

        [Test]
        public void InsufficientFundsAtWorkCompletionCannotIssueReport()
        {
            var world = NewWorld(); string visit = Visit(world, 31);
            Assert.That(world.Information.TryRequest(Method, visit, Subject, out var reason), Is.True, reason);
            Assert.That(world.Residents.TrySetWorkPriority(Agent, ResidentWorkKinds.Intelligence, 1), Is.True);
            Until(world, () => world.Information.Requests.Single().Problem != null, "Payment refusal after real contact work");
            Assert.That(world.Trade.Balance, Is.Zero); Assert.That(HasReport(world), Is.False);
            Assert.That(world.Information.Requests.Single().Progress, Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(Agent).Any(r => r.Description.Contains("정보 구매")), Is.False);
            world = Reload(world);
            Assert.That(world.Information.TryCancel(world.Information.Requests.Single().Id, out reason), Is.True, reason);
            Assert.That(world.Trade.Balance, Is.Zero); Assert.That(HasReport(world), Is.False);
        }

        [Test] public void ExistingInstantPurchaseStillUsesThePhysicalTradeBalance() => InformationGameTests.MerchantPurchaseUsesActualRevenueAndCannotChargeTwice();
        [Test] public void PaymentExecutionPortStillEnforcesItsCallerPermission() => new ReviewExecutionPortTests().InformationPayment_RequiresActiveSourceAndFunds_AndUsesSameBalance();
    }
}
