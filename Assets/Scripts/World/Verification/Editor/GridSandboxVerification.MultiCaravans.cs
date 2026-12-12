using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using DungeonStory.World.Trade;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureMultipleCaravanVisits(Action<string> capture, string report)
        {
            var original = host.World; var mapping = host.Coordinates; var camera = host.WorldCamera;
            var position = camera.transform.position; float size = camera.orthographicSize;
            var controls = host.GetComponent<UIDocument>().rootVisualElement;
            var panel = controls.Q<Foldout>("trade-panel"); bool wasOpen = panel.value;
            try
            {
                var world = CaravanTradeTests.Frames().First().world;
                var visits = new List<CaravanVisitView>(); world.Trade.CollectVisits(visits);
                string firstVisit = visits.Single().Id;
                Assert.That(world.Trade.TryRequestVisit(CaravanTradeTests.Caravan, new CellCoord(2, 0), out var secondVisit, out var reason), Is.True, reason);
                host.ReplaceWorld(world, mapping); host.SetSimulationSpeed(0);
                camera.orthographicSize = 5.5f;
                camera.transform.position = mapping.CellToWorld.MultiplyPoint3x4(new Vector3(9, 1.8f, -10));
                panel.value = true;
                for (int i = 0; i < 8; i++) yield return null;
                var visitChoice = panel.Q<DropdownField>("trade-visit");
                var offer = panel.Q<DropdownField>("trade-offer");
                var source = panel.Q<DropdownField>("trade-source");
                var units = panel.Q<IntegerField>("trade-units");
                Assert.That(visitChoice.choices, Is.EquivalentTo(new[] { firstVisit, secondVisit }));
                ClearDemoUiTarget(); RenderOffscreenPanels();
                yield return null;
                SaveDemoGame("multi-caravan-layout-probe.png");
                var card = panel.Q("trade-card");
                var toolbar = controls.Q("toolbar");
                File.WriteAllText(EvidencePath("multi-caravan-layout.txt"), "root=" + controls.worldBound + " parent=" + toolbar.parent.worldBound +
                    " toolbar=" + toolbar.worldBound + " left=" + toolbar.resolvedStyle.left + " right=" + toolbar.resolvedStyle.right +
                    " inlineLeft=" + toolbar.style.left + " classes=" + string.Join(",", toolbar.GetClasses()) + " card=" + card.worldBound + "\n");
                Assert.That(card.worldBound.xMin, Is.GreaterThanOrEqualTo(controls.worldBound.xMin - 1));
                Assert.That(card.worldBound.xMax, Is.LessThanOrEqualTo(controls.worldBound.xMax + 1));
                Assert.That(card.worldBound.yMin, Is.GreaterThanOrEqualTo(controls.worldBound.yMin - 1));
                Assert.That(card.worldBound.yMax, Is.LessThanOrEqualTo(controls.worldBound.yMax + 1));
                Assert.That(visitChoice.worldBound.width, Is.GreaterThan(0));
                Assert.That(card.worldBound.Contains(visitChoice.worldBound.center), Is.True);
                foreach (var (visit, quantity) in new[] { (firstVisit, 6), (secondVisit, 4) })
                {
                    visitChoice.value = visit;
                    offer.value = TradeDirection.Sell + "/" + CaravanTradeTests.Ingot;
                    source.value = CaravanTradeTests.Store; units.value = quantity;
                    yield return null;
                    SelectTool("trade-order", false);
                    yield return null;
                    Assert.That(world.Trade.Pending(visit, CaravanTradeTests.Ingot), Is.EqualTo(quantity));
                }
                SaveDemoGame("multi-caravan-orders.png");
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MULTI_CARAVANS_UI_ONLY") == "1")
                {
                    for (int i = 0; i < 1000 && world.Trade.Pending(CaravanTradeTests.Ingot) != 0; i++) world.Tick(.1, new EnvironmentStepInputs(20, 70));
                    Assert.That(world.Trade.Pending(CaravanTradeTests.Ingot), Is.Zero);
                    Assert.That(world.Trade.Balance, Is.EqualTo(70));
                    for (int i = 0; i < 5; i++) yield return null;
                    SaveDemoGame("multi-caravan-complete.png");
                    File.AppendAllText(EvidencePath(report), "PASS actual trade card and visit selector remain inside the HUD viewport; explicit visit UI orders6+4 complete for balance70. Rendering-only follow-up: use the preserved 03 continuous gameplay capture.\n");
                    yield break;
                }
                // The live toolbar reserves its screen area by reducing the camera viewport.
                // Close it for the camera-only movie rather than retaining pixels outside that viewport.
                panel.value = false; RenderOffscreenPanels();
                for (int i = 0; i < 3; i++) yield return null;
                string directory = EvidencePath("multi-caravan-frames"); Directory.CreateDirectory(directory);
                using var times = new StreamWriter(Path.Combine(directory, "frames.tsv"));
                times.WriteLine("frame\trealtime\tinputGameSeconds\tbalance\tfirstPending\tsecondPending\tbag");
                double next = Time.realtimeSinceStartupAsDouble, firstTime = 0, last = 0;
                int frames = 0, tail = 0; bool restored = false;
                for (int frame = 0; frame < 1000; frame++)
                {
                    while (Time.realtimeSinceStartupAsDouble < next) yield return null;
                    next += .05;
                    world.Tick(.1, new EnvironmentStepInputs(20, 70));
                    int bag = world.Construction.Workforce.WorkerSnapshots.Sum(row => row.Bag.Count(CaravanTradeTests.Ingot));
                    if (!restored && bag > 0)
                    {
                        var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                        File.WriteAllText(EvidencePath("multi-caravan-loaded.json"), JsonUtility.ToJson(saved));
                        Assert.That(saved.trade.visits.Length, Is.EqualTo(2));
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out world, out reason), Is.True, reason);
                        host.ReplaceWorld(world, mapping); panel.value = false;
                        for (int i = 0; i < 3; i++) yield return null;
                        restored = true;
                    }
                    yield return null;
                    capture("multi-caravan-frames/frame-" + frame.ToString("D4"));
                    last = Time.realtimeSinceStartupAsDouble; if (frame == 0) firstTime = last;
                    times.WriteLine(string.Join("\t", frame, last.ToString("F6", CultureInfo.InvariantCulture),
                        ((frame + 1) * .1).ToString("F2", CultureInfo.InvariantCulture), world.Trade.Balance,
                        world.Trade.Pending(firstVisit, CaravanTradeTests.Ingot), world.Trade.Pending(secondVisit, CaravanTradeTests.Ingot), bag));
                    next = Math.Max(next, last); frames++;
                    if (world.Trade.Pending(CaravanTradeTests.Ingot) == 0 && ++tail >= 20) break;
                }
                Assert.That(restored, Is.True);
                Assert.That(world.Trade.Pending(CaravanTradeTests.Ingot), Is.Zero);
                Assert.That(world.Trade.Balance, Is.EqualTo(70));
                int records = world.Residents.GetRecentActivity(CaravanTradeTests.Porter)
                    .Where(row => row.KindId == "journal:shipment-delivered").Sum(row => row.Count);
                Assert.That(records, Is.EqualTo(3));
                panel.value = true;
                for (int i = 0; i < 3; i++) yield return null;
                panel.Q<DropdownField>("trade-visit").value = secondVisit;
                RenderOffscreenPanels(); yield return null;
                SaveDemoGame("multi-caravan-complete.png");
                File.AppendAllText(EvidencePath(report), "PASS actual two-visit UI commands reserve6+4 from10 physical ingots, porter pickup/walk/delivery, loaded JSON and three actual shipment records; balance70. Controlled local visit fixture, 2x game input; target20fps/measured " +
                    ((frames - 1) / (last - firstTime)).ToString("F2", CultureInfo.InvariantCulture) + "fps, " + frames + " captures.\n");
            }
            finally
            {
                host.ReplaceWorld(original, mapping); camera.transform.position = position; camera.orthographicSize = size; panel.value = wasOpen;
            }
        }
    }
}
