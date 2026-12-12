using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Equipment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureHygieneEquipment()
        {
            const string core = "demo-dungeon-stone", toilet = "proof-hygiene-toilet", basin = "proof-hygiene-basin",
                shower = "proof-hygiene-shower", warehouse = "proof-equipment-warehouse", rack = "proof-equipment-rack",
                smith = "proof-equipment-smith", tailor = "proof-equipment-tailor", cuirass = "equipment-item:armor:cuirass",
                shirt = "equipment-item:clothing:shirt";
            var world = host.World; var camera = host.WorldCamera;
            Assert.That(world.Facilities.TryGetSnapshot(core, out var stone), Is.True);
            var people = world.Construction.Workforce.WorkerSnapshots.Select(row => row.Id).Where(id => world.Residents.TryRead(id, out _)).ToArray();
            Assert.That(people.Length, Is.EqualTo(3), "Use the actual Demo's original three residents.");
            string actor = people[0];
            Assert.That(world.Construction.Workforce.TryReadWorker(actor, out var first), Is.True);
            var origin = first.Cell;
            using var log = new StreamWriter(EvidencePath("hygiene-equipment-play.txt")) { AutoFlush = true };
            using var trace = new StreamWriter(EvidencePath("hygiene-equipment-frames.tsv")) { AutoFlush = true };
            trace.WriteLine("clip\tframe\trealtime\tgame\tactor\tcell\tactivity\tuseSeconds\tdirtyHands\tbody\tequipment\tservice");
            log.WriteLine("CONTROLLED FIXTURE: actual Demo world, original three people and central stone; initial valid need/checkpoint values, added stations/materials and damaged individual items. This does not prove natural early-game acquisition, construction or economy.");
            log.WriteLine("No position, route, task progress, completion, repair outcome or physical-item identity injection. Actual world clock, movement, service and equipment commands drive completion.");
            log.WriteLine("START core=" + stone.Cell + " actor=" + actor + " origin=" + origin);
            var previousTarget = camera.targetTexture; float previousSize = camera.orthographicSize;
            float previousAspect = camera.aspect;
            var previousPosition = camera.transform.position;
            string continuation = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HYGIENE_EQUIPMENT_CONTINUE");
            string compactMode = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_COMPACT_HYGIENE");
            bool compact = !string.IsNullOrEmpty(compactMode);
            var target = new RenderTexture(1280, 720, 24); target.Create();
            var pixels = new Texture2D(1280, 720, TextureFormat.RGBA32, false);
            byte[] bitmap = new byte[54 + 1280 * 720 * 4];
            using (var writer = new BinaryWriter(new MemoryStream(bitmap)))
            { writer.Write((ushort)0x4d42); writer.Write(bitmap.Length); writer.Write(0); writer.Write(54); writer.Write(40); writer.Write(1280); writer.Write(720); writer.Write((ushort)1); writer.Write((ushort)32); writer.Write(0); writer.Write(1280 * 720 * 4); writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0); }
            camera.orthographicSize = 4;
            camera.aspect = 1280f / 720;
            bool completed = false;
            try
            {
                IEnumerator wait, clip;
                if (string.IsNullOrEmpty(continuation))
                {
                host.SetSimulationSpeed(0);
                Place(toilet, "toilet", origin.X + (compact ? 8 : 3));
                Assert.That(world.Facilities.TryGetSnapshot(toilet, out var toiletPlace), Is.True);
                Place(basin, "wash-tub", toiletPlace.Cell.X + 2);
                Place(shower, "shower", toiletPlace.Cell.X + (compact ? 4 : 6));
                Deposit(basin, "drinking-water", 3);
                Assert.That(world.Facilities.TryFillReservoir(shower, "supply", "water", 15), Is.True);
                if (compact)
                {
                    foreach (string fixture in new[] { toilet, basin, shower })
                    {
                        Assert.That(world.Facilities.TryGetSnapshot(fixture, out var size), Is.True);
                        Assert.That(size.Definition.Shape.Count, Is.EqualTo(1));
                        Assert.That(size.Definition.Shape.MaxX, Is.Zero); Assert.That(size.Definition.Shape.MaxY, Is.Zero);
                        log.WriteLine("SIZE " + fixture + "=1x1");
                    }
                    camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(toiletPlace.Cell.X + 2.5f, origin.Y + 2.2f, -10));
                    for (int frame = 0; frame < 20; frame++) yield return null;
                    Render(); File.WriteAllBytes(EvidencePath("compact-hygiene-before-use.png"), pixels.EncodeToPNG());
                    if (compactMode == "art")
                    {
                        log.WriteLine("PASS final art-only screenshot and three 1x1 placements; no behavior rerun claimed.");
                        completed = true; yield break;
                    }
                }
                var initial = Checkpoint();
                foreach (var resident in initial.residents.actors)
                    foreach (var need in resident.needs) need.value = resident.id == actor && need.id == "need:excretion" ? .1f : .8f;
                Reload(initial, "controlled initial needs; all positions and progress preserved");
                host.SetSimulationSpeed(1);
                wait = Wait(() => Resident(actor).ActivityId == "activity:toilet" && Resident(actor).UsingFacility &&
                    Resident(actor).FacilityUseDuration - Resident(actor).FacilityUseSeconds <= 2, "actual toilet use nearing completion");
                while (wait.MoveNext()) yield return wait.Current;
                clip = Clip("01-toilet-hands", actor, 10); while (clip.MoveNext()) yield return clip.Current;
                wait = Wait(() => Uses(actor, toilet) == 1 && Uses(actor, basin) == 1 && !Hygiene(actor).DirtyHands, "toilet followed by one nearby two-second handwash");
                while (wait.MoveNext()) yield return wait.Current;
                Assert.That(Stock(basin, "drinking-water"), Is.EqualTo(2));
                Assert.That(Stock(toilet, "raw-feces"), Is.EqualTo(1));
                Assert.That(world.TryApplyCombatHitForSetup(actor, 421u, .001, out _), Is.True);
                Assert.That(Hygiene(actor).Body, Is.EqualTo(BodyCleanliness.Foul));
                log.WriteLine("COMBAT actual tiny hit caused Foul; no hygiene outcome assigned by the fixture.");
                wait = Wait(() => Resident(actor).ActivityId == "activity:wash" && Resident(actor).UsingFacility, "foul actor arrives at shower");
                while (wait.MoveNext()) yield return wait.Current;
                Assert.That(Resident(actor).FacilityUseDuration, Is.EqualTo(20).Within(1e-6));
                clip = Clip("02-shower", actor, 8); while (clip.MoveNext()) yield return clip.Current;
                int showerWater = ShowerSupply();
                double showerProgress = Resident(actor).FacilityUseSeconds;
                RoundTrip("mid-shower");
                Assert.That(ShowerSupply(), Is.EqualTo(showerWater));
                Assert.That(Resident(actor).FacilityUseSeconds, Is.EqualTo(showerProgress).Within(.01));
                wait = Wait(() => Hygiene(actor).Body == BodyCleanliness.Fresh && Uses(actor, shower) == 1, "remaining actual shower time finishes once after reload");
                while (wait.MoveNext()) yield return wait.Current;
                Assert.That(ShowerSupply(), Is.EqualTo(showerWater - 5));
                Assert.That(world.Facilities.TryGetSnapshot(shower, out var usedShower), Is.True);
                Assert.That(usedShower.FluidUnits, Is.EqualTo(5));
                log.WriteLine("PASS actual toilet->nearby handwash; combat Foul->20-second shower; mid-shower reload consumes no second water or completion.");
                if (compact)
                {
                    host.SetSimulationSpeed(0);
                    camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(toiletPlace.Cell.X + 2.5f, origin.Y + 2.2f, -10));
                    Render(); File.WriteAllBytes(EvidencePath("compact-hygiene.png"), pixels.EncodeToPNG());
                    log.WriteLine("PASS compact three-fixture appearance, actual use and same-shape save restore. No frame-performance claim.");
                    completed = true; yield break;
                }

                // Clothing and workshops enter the scene only after the hygiene evidence is complete.
                host.SetSimulationSpeed(0);
                Place(warehouse, "warehouse", origin.X + 12);
                Place(rack, "equipment-rack", origin.X + 23);
                var policy = world.EquipmentQuery.Policies.Single(row => row.Id == "outfitting-policy:workwear");
                var initiallyWorn = world.EquipmentQuery.ReadLoadout(actor).Select(row => row.Definition.Item).ToHashSet();
                var warItems = policy.Rules.Where(row => row.Condition.Duty == EquipmentDuty.War).SelectMany(row => row.Items).Distinct().ToArray();
                Assert.That(warItems.Length, Is.GreaterThan(0), "The authored workwear policy must contain actual wartime rules.");
                var peaceRules = policy.Rules.Where(row => row.Condition.Duty == EquipmentDuty.Peace).ToArray();
                Assert.That(peaceRules.Length, Is.GreaterThan(0), "The authored workwear policy must contain an observable peace outfit.");
                foreach (string item in policy.Rules.SelectMany(row => row.Items).Distinct())
                {
                    if (initiallyWorn.Contains(item)) continue;
                    string destination = warItems.Contains(item) ? rack : warehouse;
                    Assert.That(world.TryCreateIndividualItemForSetup(destination, item, out _), Is.True, item);
                }
                Assert.That(world.Equipment.TryAssignPolicy(new[] { actor }, policy.Id, .5, out var reason), Is.True, reason);
                Assert.That(world.Residents.TrySetWorkPriority(actor, ResidentWorkKinds.Hauling, 1), Is.True);
                host.SetSimulationSpeed(1);
                wait = Wait(() => peaceRules
                    .All(rule => world.EquipmentQuery.ReadLoadout(actor).Any(w => rule.Items.Contains(w.Definition.Item))), "actual worker equips peace policy from physical stock");
                while (wait.MoveNext()) yield return wait.Current;
                log.WriteLine("PEACE worn=" + string.Join(",", world.EquipmentQuery.ReadLoadout(actor).Select(row => row.Definition.Id)));
                var warIds = new Dictionary<string, string>();
                Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor, true, out reason), Is.True, reason);
                wait = Wait(() => world.EquipmentQuery.TryReadTask(actor, out var task) && task.Kind == EquipmentTaskKind.Equip &&
                    task.Progress > 0 && world.IndividualItems.TryRead(task.Instance, out var piece) && piece.Item == cuirass,
                    "actual armor pickup reaches the existing timed wear operation");
                while (wait.MoveNext()) yield return wait.Current;
                clip = Clip("03-war-rack", actor, 8); while (clip.MoveNext()) yield return clip.Current;
                wait = Wait(() => warItems.All(item => world.EquipmentQuery.ReadLoadout(actor).Any(w => w.Definition.Item == item)), "drafted resident physically equips the rack's war items");
                while (wait.MoveNext()) yield return wait.Current;
                foreach (var worn in world.EquipmentQuery.ReadLoadout(actor).Where(row => warItems.Contains(row.Definition.Item))) warIds.Add(worn.Instance, worn.Definition.Item);
                Assert.That(warIds.Count, Is.GreaterThan(0));
                Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor, false, out reason), Is.True, reason);
                clip = Clip("04-peace-return", actor, 6); while (clip.MoveNext()) yield return clip.Current;
                wait = Wait(() => warIds.Keys.All(id => world.IndividualItems.TryRead(id, out var item) &&
                    item.Container == IndividualContainerKey.Facility(rack) && !item.Reserved), "peace returns the same war items to the rack");
                while (wait.MoveNext()) yield return wait.Current;
                log.WriteLine("PASS actual policy work, draft/rack outfitting and peace return preserve war IDs=" + string.Join(",", warIds.Keys));
                }
                else
                {
                    host.SetSimulationSpeed(0);
                    Reload(JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(continuation)), "continued actual workshop checkpoint");
                    log.WriteLine("CONTINUATION input=" + continuation + "; prior hygiene and outfit clips remain in their original evidence run.");
                }

                host.SetSimulationSpeed(0);
                Assert.That(world.Facilities.TryGetSnapshot(warehouse, out var supply), Is.True);
                if (!world.Facilities.TryGetSnapshot(smith, out _)) Place(smith, "blacksmith-workbench", origin.X - 12);
                Place(tailor, "tailoring-workbench", origin.X - 8);
                Deposit(smith, "ore", 1);
                Assert.That(world.TryCreateIndividualItemForSetup(warehouse, cuirass, out string repairId), Is.True);
                Assert.That(world.TryCreateIndividualItemForSetup(warehouse, shirt, out string recycleId), Is.True);
                var damaged = Checkpoint();
                damaged.itemInstances.Single(row => row.id == repairId).condition = .35;
                damaged.itemInstances.Single(row => row.id == recycleId).condition = .1;
                Reload(damaged, "controlled worn workpieces, original physical IDs retained in warehouse");
                foreach (string person in people)
                {
                    Assert.That(world.Residents.TrySetWorkPriority(person, ResidentWorkKinds.Hauling, 1), Is.True);
                    Assert.That(world.Residents.TrySetWorkPriority(person, ResidentWorkKinds.Production, person == actor ? 1 : 0), Is.True);
                }
                Assert.That(world.Facilities.TryRequestStock(smith, cuirass, 1), Is.True);
                host.SetSimulationSpeed(1);
                wait = Wait(() => Service(smith)?.instance == repairId && Service(smith).progress > 0, "physical warehouse->smith delivery and actual repair work");
                while (wait.MoveNext()) yield return wait.Current;
                string repairWorker = Service(smith).worker;
                Assert.That(repairWorker, Is.Not.Null.And.Not.Empty);
                clip = Clip("05-smith-repair", repairWorker, 7); while (clip.MoveNext()) yield return clip.Current;
                var repairBefore = Service(smith);
                Assert.That(repairBefore, Is.Not.Null, "Mid-service capture must precede the actual 20-second completion.");
                RoundTrip("mid-equipment-repair");
                Assert.That(Service(smith).instance, Is.EqualTo(repairId));
                Assert.That(Service(smith).progress, Is.EqualTo(repairBefore.progress).Within(1e-6));
                Assert.That(Checkpoint().itemInstances.Count(row => row.id == repairId), Is.EqualTo(1));
                wait = Wait(() => world.IndividualItems.TryRead(repairId, out var item) && item.Condition == 1, "same armor finishes real repair after JSON reload");
                while (wait.MoveNext()) yield return wait.Current;
                Assert.That(Stock(smith, "ore"), Is.Zero);
                Assert.That(world.IndividualItems.TryRead(repairId, out var repaired), Is.True);
                Assert.That(repaired.Container, Is.EqualTo(IndividualContainerKey.Facility(smith)));
                Assert.That(world.Facilities.TryRequestStock(tailor, shirt, 1), Is.True);
                wait = Wait(() => Service(tailor)?.instance == recycleId && Service(tailor).progress > 0, "physical warehouse->tailor delivery and actual recycling work");
                while (wait.MoveNext()) yield return wait.Current;
                string recycler = Service(tailor).worker;
                int clothBefore = Stock(tailor, "material:cloth");
                clip = Clip("06-tailor-recycle", recycler, 7); while (clip.MoveNext()) yield return clip.Current;
                RoundTrip("mid-equipment-recycle");
                Assert.That(Checkpoint().itemInstances.Count(row => row.id == recycleId), Is.EqualTo(1));
                wait = Wait(() => !world.IndividualItems.TryRead(recycleId, out _), "actual 20-second recycling consumes that one shirt");
                while (wait.MoveNext()) yield return wait.Current;
                Assert.That(Stock(tailor, "material:cloth"), Is.EqualTo(clothBefore + 1));
                RoundTrip("completed-equipment-services");
                Assert.That(world.IndividualItems.TryRead(repairId, out repaired) && repaired.Condition == 1, Is.True);
                Assert.That(world.IndividualItems.TryRead(recycleId, out _), Is.False);
                Assert.That(Stock(tailor, "material:cloth"), Is.EqualTo(clothBefore + 1));
                log.WriteLine("PASS same armor ID repaired with one ore; same shirt ID recycled into one cloth; mid-service JSON checkpoints preserve work and physical quantity.");
                host.SetSimulationSpeed(0); Follow(actor); Render();
                File.WriteAllBytes(EvidencePath("hygiene-equipment-final.png"), pixels.EncodeToPNG());
                log.WriteLine(string.IsNullOrEmpty(continuation)
                    ? "PASS hygiene-equipment play completed. Six 1280x720 BMP clips scheduled at 20fps over 46 seconds; actual frame counts/times are recorded in the trace. Final PNG. No natural acquisition or frame-performance claim."
                    : "PASS continued workshop play completed. Two 1280x720 BMP clips scheduled at 20fps over 14 seconds; previous hygiene/outfit evidence is preserved at its original source. Actual counts/times are in the trace. No natural acquisition or frame-performance claim.");
                completed = true;
            }
            finally
            {
                if (!completed)
                {
                    try
                    {
                        File.WriteAllText(EvidencePath("hygiene-equipment-interrupted-world.json"), JsonUtility.ToJson(Checkpoint()));
                        Follow(actor); Render(); File.WriteAllBytes(EvidencePath("hygiene-equipment-interrupted.png"), pixels.EncodeToPNG());
                        log.WriteLine("INTERRUPTED: preserved current world and actual rendered frame; no completion claim.");
                    }
                    catch (Exception evidenceFailure) { log.WriteLine("EVIDENCE ERROR " + evidenceFailure); }
                }
                camera.targetTexture = previousTarget; camera.orthographicSize = previousSize; camera.aspect = previousAspect; camera.transform.position = previousPosition;
                target.Release(); UnityEngine.Object.Destroy(target); UnityEngine.Object.Destroy(pixels);
            }

            void Place(string id, string definition, int start)
            {
                string failure = null;
                for (int offset = 0; offset < 25; offset++)
                {
                    var cell = new CellCoord(start + offset, origin.Y);
                    if (!world.Facilities.TryPlaceForSetup(id, definition, cell, 0, out failure)) continue;
                    log.WriteLine("FIXTURE station=" + id + " definition=" + definition + " cell=" + cell); return;
                }
                throw new InvalidOperationException("No valid nearby fixture placement for " + id + ": " + failure);
            }
            void Deposit(string id, string item, int count)
            { Assert.That(world.Facilities.TryDepositItem(id, item, count), Is.True, id + "/" + item); log.WriteLine("FIXTURE input " + id + "/" + item + "=" + count); }
            int Stock(string id, string item)
            { Assert.That(world.Facilities.TryGetSnapshot(id, out var state), Is.True, id); return state.Inventory.Count(item); }
            int ShowerSupply()
            { Assert.That(world.Facilities.TryGetSnapshot(shower, out var state), Is.True); return state.Reservoirs.Single(row => row.Key == "supply").Units; }
            ResidentSnapshot Resident(string id)
            { Assert.That(world.Residents.TryRead(id, out var state), Is.True, id); return state; }
            HygieneReading Hygiene(string id)
            { Assert.That(world.Residents.TryReadHygiene(id, out var state) && state.Enabled, Is.True, id); return state; }
            int Uses(string id, string facility) => world.Residents.GetRecentActivity(id).Where(row => row.KindId == "journal:facility-use" && row.Description.Contains(facility)).Sum(row => row.Count);
            SavedItemService Service(string id) => Checkpoint().industry.facilities.Single(row => row.id == id).production?.itemService;
            GridWorldSaveData Checkpoint() => GridWorldPersistence.CaptureForSceneReload(world);
            void Reload(GridWorldSaveData data, string phase)
            {
                string json = JsonUtility.ToJson(data);
                File.WriteAllText(EvidencePath(phase.StartsWith("controlled", StringComparison.Ordinal) ? "controlled-input.json" : phase.Replace(' ', '-') + ".json"), json);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(json), world, out var restored, out var reason), Is.True, reason);
                world = restored; host.ReplaceWorld(world, host.Coordinates); log.WriteLine("RELOAD " + phase);
            }
            void RoundTrip(string phase)
            { host.SetSimulationSpeed(0); Reload(Checkpoint(), phase); host.SetSimulationSpeed(1); }
            IEnumerator Wait(Func<bool> ready, string phase)
            {
                double start = Time.realtimeSinceStartupAsDouble, next = start;
                while (!ready() && Time.realtimeSinceStartupAsDouble - start < 80)
                {
                    if (Time.realtimeSinceStartupAsDouble >= next)
                    {
                        log.WriteLine("WAIT " + phase + " game=" + world.Facilities.SimulatedSeconds);
                        foreach (string person in people)
                        {
                            var state = Resident(person);
                            world.Construction.Workforce.TryReadWorker(person, out var worker);
                            log.WriteLine($"CAUSE {person} {worker.Cell} {worker.Stage} activity={state.ActivityId} target={state.TargetId} seconds={state.FacilityUseSeconds:R} care={state.SelfCareStatus} equipmentTask={world.EquipmentQuery.TryReadTask(person,out _)}");
                        }
                        var checkpoint = Checkpoint();
                        foreach (string station in new[] { basin, shower, warehouse, rack, smith, tailor })
                        {
                            if (!world.Facilities.TryGetSnapshot(station, out var facility)) continue;
                            var node = checkpoint.industry.facilities.Single(row => row.id == station);
                            var service = node.production?.itemService;
                            log.WriteLine($"STATION {station} {facility.Cell} drinking-water={facility.Inventory.Count("drinking-water")} ore={facility.Inventory.Count("ore")} cloth={facility.Inventory.Count("material:cloth")} service={service?.instance} worker={service?.worker} progress={service?.progress}");
                            foreach (var physical in checkpoint.itemInstances.Where(row => row.container == IndividualContainerKey.Facility(station)))
                                log.WriteLine($"PHYSICAL {physical.id} {physical.item} condition={physical.condition:R} container={physical.container} claim={physical.reservation}");
                        }
                        next += 10;
                    }
                    Follow(actor); yield return null;
                }
                if (!ready())
                {
                    File.WriteAllText(EvidencePath("hygiene-equipment-failed-world.json"), JsonUtility.ToJson(Checkpoint()));
                    Follow(actor); Render(); File.WriteAllBytes(EvidencePath("hygiene-equipment-failed.png"), pixels.EncodeToPNG());
                    log.WriteLine("FAILED " + phase);
                }
                Assert.That(ready(), Is.True, phase);
            }
            void Follow(string person)
            {
                Assert.That(world.Construction.Workforce.TryReadWorker(person, out var worker), Is.True, person);
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(worker.Cell.X + .5f, worker.Cell.Y + 2.5f, -10));
            }
            void Render()
            {
                camera.targetTexture = target;
                UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera, new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = target });
                var active = RenderTexture.active;
                try { RenderTexture.active = target; pixels.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); pixels.Apply(); }
                finally { RenderTexture.active = active; camera.targetTexture = previousTarget; }
            }
            IEnumerator Clip(string phase, string person, int seconds)
            {
                Assert.That(person, Is.Not.Null.And.Not.Empty);
                string folder = EvidencePath(phase + "-frames"); Directory.CreateDirectory(folder);
                host.SetSimulationSpeed(1);
                double start = Time.realtimeSinceStartupAsDouble, next = start; int frame = 0;
                while (Time.realtimeSinceStartupAsDouble - start < seconds)
                {
                    if (Time.realtimeSinceStartupAsDouble < next) { yield return null; continue; }
                    Follow(person); Render();
                    var data = pixels.GetRawTextureData<byte>();
                    for (int i = 0; i < data.Length; i += 4) { bitmap[54 + i] = data[i + 2]; bitmap[55 + i] = data[i + 1]; bitmap[56 + i] = data[i]; bitmap[57 + i] = 255; }
                    File.WriteAllBytes(Path.Combine(folder, frame.ToString("D5") + ".bmp"), bitmap);
                    var state = Resident(person); var clean = Hygiene(person);
                    world.Construction.Workforce.TryReadWorker(person, out var worker);
                    trace.WriteLine($"{phase}\t{frame}\t{Time.realtimeSinceStartupAsDouble:R}\t{world.Facilities.SimulatedSeconds:R}\t{person}\t{worker.Cell}\t{state.ActivityId}\t{state.FacilityUseSeconds:R}\t{clean.DirtyHands}\t{clean.Body}\t{string.Join(",",world.EquipmentQuery.ReadLoadout(person).Select(row=>row.Definition.Id))}\t{state.TargetId}");
                    frame++; next = start + frame * .05; yield return null;
                }
                log.WriteLine("CLIP " + phase + " frames=" + frame + " actualSeconds=" + (Time.realtimeSinceStartupAsDouble - start));
            }
        }
    }
}
