using System;
using System.IO;
using System.Linq;
using System.Collections;
using DungeonStory.World.Presentation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Content;
using UnityEditor;
using NUnit.Framework;
using UnityEngine;
using System.Collections.Generic;
using DungeonStory.Tests.WorldContracts;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerable CaptureFieldWork(DemoScenarioSO scenario)
        {
            Assert.That(host.World.Facilities.TryGetSnapshot(scenario.DemoCoreId, out var stone), Is.True);
            foreach (string item in new[] { "field-ladder", "field-rope" }) Assert.That(stone.Inventory.Count(item), Is.EqualTo(1));
            foreach (var frame in DemoRunFrames(6)) yield return frame;
            SaveDemoGame("field-start.png");
            var old = Time.captureDeltaTime;
            try
            {
                Time.captureFramerate = 20;
                foreach (bool down in new[] { false, true })
                {
                    string name = down ? "rope" : "ladder";
                    var world = FieldAccessTests.CreateCliff(down, capacity: 12);
                    using (var data = new SerializedObject(scenario))
                    {
                        var entries = data.FindProperty("personalEquipment");
                        var outfit = Enumerable.Range(0, entries.arraySize)
                            .Select(i => ((WorldItemSO)entries.GetArrayElementAtIndex(i).objectReferenceValue).Id).ToArray();
                        string resident = world.Construction.Workforce.WorkerSnapshots.Single().Id;
                        Assert.That(world.TryGrantStartingEquipmentForSetup(resident, outfit), Is.True);
                        Assert.That(world.EquipmentQuery.ReadLoadout(resident).Select(w => w.Definition.Item), Is.EquivalentTo(outfit));
                    }
                    host.ReplaceWorld(world, host.Coordinates, new DungeonStory.World.Environment.EnvironmentStepInputs(20, 70));
                    host.WorldCamera.orthographicSize = 5.1f;
                    host.WorldCamera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(12,4.1f,-10));
                    foreach (var wait in DemoRunFrames(8)) yield return wait;
                    int frameId = 0, installed = -1, arrived = -1;
                    int previous = Time.frameCount;
                    for (int step = 0; step < 700; step++)
                    {
                        world.Tick(.05, new DungeonStory.World.Environment.EnvironmentStepInputs(20,70));
                        yield return null;
                        while (Time.frameCount == previous) yield return null;
                        previous = Time.frameCount;
                        var worker = world.Construction.Workforce.WorkerSnapshots.Single();
                        if (installed < 0 && world.Navigation.Links.Any(l => l.InstalledItem != null)) installed = step;
                        if (installed < 0 && (worker.SourceId != null || worker.Cell.X < 9)) continue;
                        if (arrived < 0 && installed >= 0 && worker.Cell.X >= 13) arrived = step;
                        SaveDemoGame($"{name}-{frameId++:000}.png");
                        if (arrived >= 0 && step > arrived + 15) break;
                    }
                    Assert.That(installed, Is.GreaterThan(0), name + " deployment");
                    Assert.That(arrived, Is.GreaterThan(installed), name + " traversal");
                    File.AppendAllText(EvidencePath("field-capture.txt"), $"{name}: 20 fps at 1x, {frameId} frames, install at tick {installed}, far bank at tick {arrived}\n");
                }
            }
            finally { Time.captureDeltaTime = old; }
        }

        public static void VerifyFieldWork()
        {
            RequireBatch();
            string results = EvidencePath("field-work.txt");
            File.WriteAllText(results, "");
            var errors = new List<Exception>();
            void Run(string name, Action test)
            {
                try { test(); File.AppendAllText(results, "PASS " + name + "\n"); }
                catch (Exception e) { errors.Add(e); File.AppendAllText(results, "FAIL " + name + "\n" + e + "\n"); }
            }
            Run("ladder: reserve, carry, restore, deploy, mine and recover", () => FieldAccessTests.InstallAndRecover(false));
            Run("rope: reserve, carry, restore, deploy, mine and recover", () => FieldAccessTests.InstallAndRecover(true));
            Run("remote miner returns for sleep before the emergency threshold", FieldAccessTests.ReturnForSleep);
            Run("high construction: ladder, stone delivery and finished wall", FieldAccessTests.HighConstruction);
            Run("unavailable, overweight and cancelled", FieldAccessTests.MissingToolOverweightAndCancel);
            Run("eat and drink from bag, no repeat after restore", FieldAccessTests.FieldMealsAndPickup);
            Run("2kg bag carries ore before optional items", () => FieldAccessTests.PayloadWinsOverProvisions(2));
            Run("4kg bag packs rations without losing ore", () => FieldAccessTests.PayloadWinsOverProvisions(4));
            Run("distinct miner and hauler, ore conservation", FieldHaulDivisionTests.MinerDropsOreAndAnotherResidentStoresItAcrossJsonRestore);
            if (errors.Count > 0) throw new AggregateException(errors);
        }
    }
}
