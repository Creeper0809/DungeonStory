using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Combat;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class WeaponWorldMigrationTests
    {
        public static readonly string[] Crew = { "한별" };
        [Test] public static void ActualOutfittingAndFortCombatKeepAmmoAndPhysicalWeaponAcrossReload()
        { foreach (var _ in Frames()) { } }
        public static IEnumerable<(GridWorld world, string moment)> Frames()
        {
            var world = ExpeditionContractTests.CreateWorld();
            var bow = world.EquipmentQuery.Definitions.First(d => d.Features.Any(f => f.Weapon?.Id == "weapon:longbow"));
            var spec = bow.Features.Select(f => f.Weapon).First(s => s != null);
            string ammo = spec.Ammunition[0].Item;
            foreach (string id in Crew) Assert.That(world.TryGrantStartingEquipmentForSetup(id, new[] { bow.Item }), Is.True);
            var identities = Crew.Select(id => world.EquipmentQuery.ReadLoadout(id).Single().Instance).ToArray();
            // Fuel boxes also dispatch stock, but accept only their authored fuel.
            var storage = world.Facilities.Definitions.Single(d => d.Id == "warehouse");
            Assert.That(storage.IsDispatchStorage && storage.Seats == 0 && !storage.IsConveyor, Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("weapon-ammo-stock", storage.Id, new CellCoord(10,0), 0, out var why), Is.True, why);
            Assert.That(world.Facilities.TryDepositItem("weapon-ammo-stock", ammo, 6), Is.True, storage.Id + " must accept six " + ammo + " for the real ammunition haul.");
            Assert.That(world.Outfitting.TryPrepare(ExpeditionContractTests.Fort, Crew, ExpeditionMode.Direct,
                new[] { new ProvisionRequest("weapon-ammo-stock", ammo, 6) }, new CellCoord(7,0), out why), Is.True, why);
            yield return (world, "real-ammunition-haul");
            int steps = 0;
            while (!world.Outfitting.View.Ready) { Assert.That(steps++, Is.LessThan(1800)); world.Tick(.1, new EnvironmentStepInputs(20,70)); }
            Assert.That(world.Outfitting.TryDepart(out why), Is.True, why);
            while (world.Campaign.Phase != ExpeditionPhase.Siege) { Assert.That(steps++, Is.LessThan(2400)); world.Tick(.1, new EnvironmentStepInputs(20,70)); }
            yield return (world, "bows-arrived-at-fort");
            Assert.That(world.Campaign.TryDeploy(ExpeditionContractTests.Lower, Crew, ExpeditionOrder.Assault, out why), Is.True, why);
            var outcomes = new List<WeaponOutcome>();
            bool saved = false; int fired = 0, hits = 0;
            for (int i = 0; i < 600 && world.Campaign.Phase == ExpeditionPhase.Siege; i++)
            {
                world.Tick(.1, new EnvironmentStepInputs(20,70));
                world.EquipmentQuery.CollectWeaponOutcomes(0, outcomes);
                fired = outcomes.Count(o => Crew.Contains(o.Actor) && o.Kind is WeaponOutcomeKind.Hit or WeaponOutcomeKind.Miss or WeaponOutcomeKind.Evaded or WeaponOutcomeKind.Covered);
                hits = outcomes.Count(o => Crew.Contains(o.Actor) && o.Kind == WeaponOutcomeKind.Hit);
                if (!saved && Crew.Any(id => world.EquipmentQuery.TryReadWeapon(id, out var w) && w.Reserved > 0))
                {
                    var before = Crew.Select(id => { world.EquipmentQuery.TryReadWeapon(id,out var w); return w; }).ToArray();
                    yield return (world, "reload-reserved-before-save");
                    world = Reload(world); saved = true;
                    for (int n = 0; n < Crew.Length; n++) { Assert.That(world.EquipmentQuery.TryReadWeapon(Crew[n], out var w), Is.True); Assert.That(w.Instance, Is.EqualTo(identities[n])); Assert.That(w.Reserved, Is.EqualTo(before[n].Reserved)); Assert.That(w.Loaded, Is.EqualTo(before[n].Loaded)); }
                    yield return (world, "reload-restored");
                }
                if (i % 20 == 0) yield return (world, "ranged-combat-" + i.ToString("D3"));
                if (hits >= 3) break;
            }
            Assert.That(saved, Is.True, "An actual character must begin reloading its carried ammunition.");
            Assert.That(fired, Is.GreaterThan(0)); Assert.That(hits, Is.GreaterThan(0));
            Assert.That(world.Residents.GetRecentActivity(Crew[0]).Any(e => e.Description.Contains("장전 완료")), Is.True, "Expedition reload completion must reach the same character journal.");
            Assert.That(outcomes.Where(o => Crew.Contains(o.Actor) && o.Kind == WeaponOutcomeKind.Hit).All(o => o.Damage.Amount > 1), Is.True);
            yield return (world, "verified-ranged-body-hits");
            var restored = Reload(world);
            for (int n = 0; n < Crew.Length; n++) { Assert.That(restored.EquipmentQuery.TryReadWeapon(Crew[n], out var w), Is.True); Assert.That(w.Instance, Is.EqualTo(identities[n])); }
            yield return (restored, "final-save-restored");
        }
        private static GridWorld Reload(GridWorld world)
        {
            string json = JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(json), world, out var restored, out string reason), Is.True, reason);
            return restored;
        }
    }
}
