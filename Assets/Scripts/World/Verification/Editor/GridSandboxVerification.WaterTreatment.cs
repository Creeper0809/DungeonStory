using System;
using System.Linq;
using System.Text;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static void VerifyAuthoredWaterTreatment()
        {
            const string person = "water-treatment-worker", bench = "water-research", stove = "water-stove", purifier = "water-purifier-qa";
            const string project = "research:water-purification", boilKey = "boil-drinking-water", purifyKey = "purify-drinking-water";
            const string purifierDefinition = "water-purifier";
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(WaterCycleAuthoring.CatalogPath);
            Assert.That(catalog, Is.Not.Null);
            var natural = new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>());
            var world = catalog.CreateWorld(24, 8, new CellData(TerrainKind.Ground, CellArea.Interior), naturalEnvironment: natural);
            var air = new EnvironmentStepInputs(20, 70);
            // Interior cell classification does not create a floor. Build one continuous supported work level.
            for (int x = 0; x < 24; x++)
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(x, 2, BoundaryAxis.Horizontal),
                    new CellBoundary(BoundaryKind.Floor), out _, out _), Is.True);
            Place("water-commons", "demo-commons-table", 1, 2);
            Deposit("water-commons", "ration-plate", 12); Deposit("water-commons", "drinking-water", 12);
            Place(bench, "research-bench", 4, 2);
            Assert.That(world.Construction.Workforce.TryAdd(person, new CellCoord(3, 2), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(person), Is.True);
            Assert.That(world.Residents.TrySetSchedule(person, 0, 24, ResidentScheduleSlot.Work), Is.True);
            Priority(ResidentWorkKinds.Production, 0); Priority(ResidentWorkKinds.Hauling, 0); Priority(ResidentWorkKinds.Research, 1);
            Assert.That(world.Facilities.IsConstructionUnlocked(purifierDefinition), Is.False);
            Assert.That(world.Facilities.IsRecipeUnlocked(purifierDefinition, purifyKey), Is.False);
            Assert.That(world.Research.TryQueue(project, out var error), Is.False, "Purification must wait for its authored prerequisite.");
            Assert.That(error, Is.Not.Empty);
            Assert.That(world.Construction.TryStart(purifier, purifierDefinition, new CellCoord(11, 2), 0, out error), Is.False);
            Assert.That(world.Construction.SiteSnapshots.Any(s => s.Id == purifier), Is.False);
            Assert.That(world.Research.TryQueue("research:field-medicine", out error), Is.True, error);
            Until(() => Completed("research:field-medicine"), "The actual resident did not complete prerequisite research.");
            Assert.That(world.Research.TryQueue(project, out error), Is.True, error);
            Until(() => Completed(project), "The actual resident did not complete water-purification research.");
            foreach (string id in new[] { "research:field-medicine", project })
            {
                var completion = world.Research.CompletionLog.Where(e => e.ProjectId == id).ToArray();
                Assert.That(completion.Length, Is.EqualTo(1));
                Assert.That(completion[0].ResearcherId, Is.EqualTo(person));
                Assert.That(completion[0].StationId, Is.EqualTo(bench));
            }
            Assert.That(world.Facilities.IsConstructionUnlocked(purifierDefinition), Is.True);
            Assert.That(world.Facilities.IsRecipeUnlocked(purifierDefinition, purifyKey), Is.True);
            // ConstructionWorkforce.TryWorkAt requires FieldWork.Hauling to deliver a site's missing materials.
            Priority(ResidentWorkKinds.Research, 0); Priority(ResidentWorkKinds.Construction, 1); Priority(ResidentWorkKinds.Hauling, 1);
            Assert.That(world.Construction.TryAddSupply("purifier-materials", new CellCoord(13, 2), 16, out error), Is.True, error);
            var build = world.Facilities.Definitions.Single(d => d.Id == purifierDefinition).Construction;
            foreach (string item in build.Items)
                Assert.That(world.Construction.TryDepositSupply("purifier-materials", item, build.Quantity(item)), Is.True);
            Assert.That(world.Construction.TryStart(purifier, purifierDefinition, new CellCoord(11, 2), 0, out error), Is.True, error);
            Until(() => world.Facilities.Contains(purifier), "The unlocked purifier was not actually built.");
            Priority(ResidentWorkKinds.Hauling, 0);
            Assert.That(world.Facilities.TryPauseProductionPlan(purifier, purifyKey), Is.True);
            Place(stove, "water-boiling-stove", 7, 2);
            Assert.That(world.Facilities.TryPauseProductionPlan(stove, boilKey), Is.True);
            Deposit(stove, "raw-water", 8); Deposit(stove, "wood", 2);
            Priority(ResidentWorkKinds.Construction, 0); Priority(ResidentWorkKinds.Production, 1);
            Assert.That(world.Facilities.TryQueueProduction(stove, boilKey, 4), Is.True);
            Until(() => Snapshot(stove).Progress > 0 && Snapshot(stove).Progress < 1, "The resident did not start boiling water.");
            Restore();
            Assert.That(world.Facilities.TryCancelProduction(stove), Is.True);
            Counts(stove, 8, 2, 0);
            Assert.That(world.Facilities.TryQueueProduction(stove, boilKey, 4), Is.True);
            Until(() => Snapshot(stove).Progress > 0, "The cancelled boiling order did not restart.");
            Restore();
            Until(() => Snapshot(stove).Inventory.Count("drinking-water") == 4, "The restored boiling order did not complete.");
            Counts(stove, 4, 1, 4);
            Assert.That(world.Facilities.ReadProductionQueue(stove), Is.Empty);
            // The authored generator firebox holds six logs. Start its fuel only when the electric recipe is ready.
            Place("water-power", "wood-generator", 10, 2); Deposit("water-power", "wood", 6);
            Deposit(purifier, "raw-water", 4);
            Assert.That(world.Facilities.TryQueueProduction(purifier, purifyKey, 4), Is.True);
            Until(() => Snapshot(purifier).Progress > 0, "The researched and powered purifier did not start.");
            Restore();
            Until(() => Snapshot(purifier).Inventory.Count("drinking-water") == 4, "The restored purifier order did not complete.");
            Assert.That(Snapshot(purifier).Inventory.Count("raw-water"), Is.Zero);
            Assert.That(Snapshot(purifier).Inventory.Count("drinking-water"), Is.EqualTo(4));
            Counts(stove, 4, 1, 4);
            for (int i = 0; i < 20; i++) world.Tick(.1, air);
            Assert.That(Snapshot(purifier).Inventory.Count("drinking-water"), Is.EqualTo(4), "A completed restored batch must not pay its output twice.");
            Assert.That(world.Research.CompletionLog.Count(e => e.ProjectId == project), Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(person).Any(e => e.Description.Contains("정수 설비")), Is.True);

            bool Completed(string id) => world.Research.TryRead(id, out var view) && view.IsCompleted;
            void Priority(string kind, int value) => Assert.That(world.Residents.TrySetWorkPriority(person, kind, value), Is.True);
            void Place(string id, string definition, int x, int y) =>
                Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, y), 0, out var reason), Is.True, reason);
            void Deposit(string id, string item, int units) => Assert.That(world.Facilities.TryDepositItem(id, item, units), Is.True, id + "/" + item);
            FacilitySnapshot Snapshot(string id)
            {
                Assert.That(world.Facilities.TryGetSnapshot(id, out var value), Is.True, id); return value;
            }
            void Counts(string id, int raw, int wood, int clean)
            {
                var inventory = Snapshot(id).Inventory;
                Assert.That(inventory.Count("raw-water"), Is.EqualTo(raw));
                Assert.That(inventory.Count("wood"), Is.EqualTo(wood));
                Assert.That(inventory.Count("drinking-water"), Is.EqualTo(clean));
            }
            void Restore()
            {
                var save = GridWorldPersistence.CaptureForSceneReload(world);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out var reason), Is.True, reason);
                world = loaded;
                Assert.That(world.Facilities.IsConstructionUnlocked(purifierDefinition), Is.True);
                Assert.That(world.Facilities.IsRecipeUnlocked(purifierDefinition, purifyKey), Is.True);
            }
            void Until(Func<bool> ready, string message)
            {
                for (int i = 0; i < 2400 && !ready(); i++) world.Tick(.1, air);
                if (!ready()) Assert.Fail(message + "\n" + Diagnostics());
            }
            string Diagnostics()
            {
                var log = new StringBuilder();
                log.AppendLine("work priorities: " + string.Join(", ", ResidentWorkKinds.Supported.Select(k => k + "=" + world.Residents.WorkPriority(person, k))));
                if (world.Residents.TryRead(person, out var actor))
                    log.AppendLine($"resident: activity={actor.ActivityId} action={actor.Action} target={actor.TargetId} care={actor.SelfCareStatus} mood={actor.Mood} fixation={actor.FixationCause}");
                if (world.Construction.Workforce.TryReadWorker(person, out var worker))
                    log.AppendLine($"worker: cell={worker.Cell} next={worker.NextCell} stage={worker.Stage} site={worker.SiteId} source={worker.SourceId} cargo={worker.Item}x{worker.Units} paused={worker.Paused} external={worker.ExternalDispatch} autonomy={worker.Autonomy} bagWood={worker.Bag.Count("wood")}");
                foreach (var site in world.Construction.SiteSnapshots)
                {
                    log.AppendLine($"site: {site.Id} at={site.Cell} work={site.WorkDone}/{site.WorkRequired} cancelled={site.IsCancelled}");
                    foreach (string item in site.MaterialItems)
                        log.AppendLine($" material={item} delivered={site.Delivered.Count(item)} consumed={site.Consumed(item)} remainingNeed={site.RemainingNeed(item)}");
                }
                foreach (var supply in world.Construction.SupplySnapshots)
                    log.AppendLine($"supply: {supply.Id} at={supply.Cell} wood={supply.Inventory.Count("wood")} availableWood={supply.Inventory.Available("wood")}");
                foreach (string id in new[] { bench, stove, purifier, "water-power" })
                    if (world.Facilities.TryGetSnapshot(id, out var facility))
                        log.AppendLine($"facility: {id} progress={facility.Progress} wood={facility.Inventory.Count("wood")} raw={facility.Inventory.Count("raw-water")} clean={facility.Inventory.Count("drinking-water")}");
                foreach (var entry in world.Residents.GetRecentActivity(person)) log.AppendLine("activity: " + entry.Description);
                return log.ToString();
            }
        }
    }
}
