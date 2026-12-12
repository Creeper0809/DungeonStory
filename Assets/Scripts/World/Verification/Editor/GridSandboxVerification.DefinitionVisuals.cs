using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureDefinitionVisuals(string report)
        {
            var original = host.World;
            var mapping = host.Coordinates;
            var camera = host.WorldCamera;
            float speed = host.SimulationSpeed, size = camera.orthographicSize;
            Vector3 position = camera.transform.position;
            Quaternion rotation = camera.transform.rotation;
            var target = camera.targetTexture;
            Color background = camera.backgroundColor;
            var selection = host.Selection.SelectedCell;
            long gridRevision = original.Grid.Revision, environmentRevision = original.Environment.Revision;
            var temporary = new List<Object>();
            try
            {
                host.SetSimulationSpeed(0);
                string baseline = JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(original));
                var saved = JsonUtility.FromJson<GridWorldSaveData>(baseline);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, original, out var doors, out var reason), Is.True, reason);
                var closed = new BoundaryTransmission(true, false, false, .04, .025f);
                var open = new BoundaryTransmission(true, true, true, .2, .55f);
                var profile2 = new BoundaryProfile("qa:visual-door-two", BoundaryKind.ClosedDoor, 2, closed, open);
                var profile3 = new BoundaryProfile("qa:visual-door-three", BoundaryKind.ClosedDoor, 3, closed, open);
                var fixture = DefinitionVisualDoorFixture(doors, profile2, profile3);
                var door2 = new BoundaryCoord(fixture.X + 3, fixture.Y, BoundaryAxis.Vertical);
                var door3 = new BoundaryCoord(fixture.X + 7, fixture.Y, BoundaryAxis.Vertical);
                host.ReplaceWorld(doors, mapping); host.SetSimulationSpeed(0);
                Focus();
                Assert.That(host.Selection.TrySelect(mapping.CellToWorld.MultiplyPoint3x4(new Vector3(door3.X + .001f, door3.Y + .3f, 0))), Is.True,
                    "The comparison must use an inspectable location in the actual Demo.");
                for (int frame = 0; frame < 12; frame++) yield return null;
                CheckDoors(doors, false);
                SaveDemoGame("door-height-controls.png");
                Assert.That(doors.TryChangeBoundary(door3, doors.Grid.GetBoundary(door3).WithDoorOpen(true), out _, out var failure), Is.True, failure.ToString());
                for (int frame = 0; frame < 8; frame++) yield return null;
                CheckDoors(doors, true);
                SaveDemoGame("door-height-open.png");
                Assert.That(doors.TryChangeBoundary(door3, doors.Grid.GetBoundary(door3).WithDoorOpen(false), out _, out failure), Is.True, failure.ToString());
                for (int frame = 0; frame < 8; frame++) yield return null;
                CheckDoors(doors, false);
                File.AppendAllText(EvidencePath(report), $"PASS actual Demo JSON candidate, public boundary placement and closed/open/closed commands; door heights 2/3 at {door2.X},{door2.Y} and {door3.X},{door3.Y}. Controlled visual fixture, not resident construction progression.\n");

                var clear = New<WeatherEventSO>();
                Write(clear, data => {
                    data.FindProperty("id").stringValue = "qa:visual-fair";
                    data.FindProperty("displayName").stringValue = "맑음";
                    data.FindProperty("kind").intValue = (int)WeatherKind.Clear;
                });
                var fog = New<WeatherEventSO>();
                Write(fog, data => {
                    data.FindProperty("id").stringValue = "qa:visual-dry-fog";
                    data.FindProperty("displayName").stringValue = "옅은 청록 안개";
                    data.FindProperty("kind").intValue = (int)WeatherKind.Clear;
                    data.FindProperty("fogOpacity").floatValue = .6f;
                    data.FindProperty("fogColor").colorValue = new Color(.58f, .78f, .74f, 1);
                });
                var profile = New<WeatherProfileSO>();
                Assert.That(original.Calendar.Enabled && original.Calendar.Minute > 0, Is.True,
                    "Actual Demo calendar must already have a positive time; this fixture does not advance or replace it.");
                int cycle = 2;
                while (original.Calendar.Minute % cycle == 0) cycle++;
                Write(profile, data => {
                    data.FindProperty("clearWeather").objectReferenceValue = clear;
                    data.FindProperty("cycleMinutes").intValue = cycle;
                    data.FindProperty("minimumPrecipitationMinutes").intValue = cycle;
                    data.FindProperty("maximumPrecipitationMinutes").intValue = cycle;
                    data.FindProperty("transitionMinutes").intValue = 1;
                    data.FindProperty("minimumIntensity").floatValue = 1;
                    data.FindProperty("maximumIntensity").floatValue = 1;
                    var choices = data.FindProperty("choices"); choices.arraySize = 1;
                    var entry = choices.GetArrayElementAtIndex(0);
                    entry.FindPropertyRelative("warmWeather").objectReferenceValue = fog;
                    entry.FindPropertyRelative("coldWeather").objectReferenceValue = fog;
                    entry.FindPropertyRelative("weight").doubleValue = 1;
                });
                foreach (bool showFog in new[] { false, true })
                {
                    Write(profile, data => data.FindProperty("precipitationProbability").floatValue = showFog ? 1 : 0);
                    var payload = JsonUtility.FromJson<GridWorldSaveData>(baseline);
                    payload.weather = SavedWeatherProfile.Capture(profile.Compile(73));
                    Assert.That(GridWorldPersistence.TryRestoreForSceneReload(payload, original, out var weather, out reason), Is.True, reason);
                    DefinitionVisualDoorFixture(weather, profile2, profile3, fixture);
                    host.ReplaceWorld(weather, mapping); host.SetSimulationSpeed(0); Focus();
                    for (int frame = 0; frame < 12; frame++) yield return null;
                    Assert.That(weather.Calendar.Minute, Is.EqualTo(original.Calendar.Minute));
                    Assert.That(weather.Weather.Kind, Is.EqualTo(WeatherKind.Clear));
                    Assert.That(weather.Weather.PrecipitationIntensity, Is.Zero);
                    Assert.That(weather.Weather.Id, Is.EqualTo(showFog ? "qa:visual-dry-fog" : "qa:visual-fair"));
                    Assert.That(weather.Weather.FogOpacity, Is.EqualTo(showFog ? .6f : 0));
                    SaveDemoGame(showFog ? "weather-dry-fog.png" : "weather-fair.png");
                    var mesh = host.GetComponent<GridView>().GetComponentsInChildren<MeshFilter>(true).Single(value => value.name == "Rain and snow");
                    var renderer = mesh.GetComponent<MeshRenderer>();
                    if (!showFog) Assert.That(renderer.enabled, Is.False);
                    else
                    {
                        var shapes = new List<Vector3>(); mesh.sharedMesh.GetUVs(0, shapes);
                        int count = mesh.sharedMesh.subMeshCount == 0 ? 0 : mesh.sharedMesh.GetSubMesh(0).vertexCount;
                        File.AppendAllText(EvidencePath(report), $"OBSERVED dry fog: vertices={count}, renderer={renderer.enabled}, opacity={weather.Weather.FogOpacity}, camera={camera.transform.position}, fixture={fixture.X},{fixture.Y}.\n");
                        Assert.That(renderer.enabled && count > 0, Is.True, "Dry fog must produce actual camera-visible geometry.");
                        for (int vertex = 0; vertex < count; vertex++) Assert.That(shapes[vertex].z, Is.EqualTo(1), "Dry fog must contain mist only, with no rain/snow/splash quads.");
                        DefinitionVisualCheckFogRoofs(weather, mesh, count, fixture, mapping, report);
                    }
                }
                Assert.That(original.Grid.Revision, Is.EqualTo(gridRevision));
                Assert.That(original.Environment.Revision, Is.EqualTo(environmentRevision));
                File.AppendAllText(EvidencePath(report), "PASS same-camera actual clear/dry-fog frames, zero physical precipitation, actual roof-mask geometry; original live world revisions unchanged. Fog opacity .6 is a temporary direction-review input, not a change to game content defaults. Pixel appearance remains subject to PNG review.\n");

                void Focus()
                {
                    float aspect = uiTarget.width / (float)uiTarget.height;
                    camera.orthographicSize = Mathf.Max(4 * mapping.CellHeight, 6.5f * mapping.CellWidth / aspect);
                    var center = mapping.CellToWorld.MultiplyPoint3x4(new Vector3(fixture.X + 4.5f, fixture.Y + 1.7f, 0));
                    camera.transform.position = center - camera.transform.forward * 10;
                }
                void CheckDoors(GridWorld world, bool opened)
                {
                    Assert.That(world.Grid.GetBoundary(door2).OpeningHeight, Is.EqualTo(2));
                    Assert.That(world.Grid.GetBoundary(door3).OpeningHeight, Is.EqualTo(3));
                    Assert.That(world.Grid.GetBoundary(door3).Kind, Is.EqualTo(opened ? BoundaryKind.OpenDoor : BoundaryKind.ClosedDoor));
                    Assert.That(world.Grid.GetBoundary(door3).Profile, Is.SameAs(profile3));
                    var maps = host.GetComponent<GridView>().GetComponentsInChildren<Tilemap>(true);
                    var normal = maps.Single(value => value.name == "Doors");
                    var tall = maps.Single(value => value.name == (opened ? "Open doors" : "Doors"));
                    var tile2 = normal.WorldToCell(mapping.CellToWorld.MultiplyPoint3x4(new Vector3(door2.X + .001f, door2.Y + .001f, 0)));
                    var tile3 = tall.WorldToCell(mapping.CellToWorld.MultiplyPoint3x4(new Vector3(door3.X + .001f, door3.Y + .001f, 0)));
                    Assert.That(normal.HasTile(tile2), Is.True, "The height-two control must use the actual door tilemap.");
                    Assert.That(tall.HasTile(tile3), Is.True, "The height-three control must use the actual door tilemap.");
                    float scale2 = normal.GetTransformMatrix(tile2).lossyScale.y;
                    float scale3 = tall.GetTransformMatrix(tile3).lossyScale.y;
                    Assert.That(scale3 / scale2, Is.EqualTo(1.5f).Within(.001f), "Actual door tile transforms must retain the authored 3:2 height ratio.");
                    foreach (var point in new[] { new Vector3(door2.X, door2.Y - .2f), new Vector3(door3.X, door3.Y + 3.3f) })
                    {
                        var screen = camera.WorldToViewportPoint(mapping.CellToWorld.MultiplyPoint3x4(point));
                        Assert.That(screen.z, Is.GreaterThan(0)); Assert.That(screen.x, Is.InRange(.05f, .95f)); Assert.That(screen.y, Is.InRange(.05f, .95f));
                    }
                }
                T New<T>() where T : ScriptableObject { var value = ScriptableObject.CreateInstance<T>(); temporary.Add(value); return value; }
                void Write(Object value, Action<SerializedObject> edit) { using var data = new SerializedObject(value); edit(data); data.ApplyModifiedPropertiesWithoutUndo(); }
            }
            finally
            {
                try
                {
                    if (!ReferenceEquals(host.World, original)) host.ReplaceWorld(original, mapping);
                    host.Selection.TrySelect(mapping.GetCellCenterWorld(selection ?? new CellCoord(-1, -1)));
                }
                finally
                {
                    host.SetSimulationSpeed(speed); camera.transform.SetPositionAndRotation(position, rotation);
                    camera.orthographicSize = size; camera.targetTexture = target; camera.backgroundColor = background;
                    foreach (var asset in temporary) if (asset) Object.DestroyImmediate(asset);
                }
            }
        }

        private static CellCoord DefinitionVisualDoorFixture(GridWorld world, BoundaryProfile two, BoundaryProfile three, CellCoord? requested = null)
        {
            var closed = new CellBoundary(BoundaryKind.ClosedDoor, profile: two);
            foreach (var cell in Candidates())
            {
                if (cell.Y != 0 && (!world.Grid.TryGetCell(new CellCoord(cell.X + 4, cell.Y - 1), out var support) || support.Area != CellArea.Blocked)) continue;
                bool empty = true;
                for (int dy = 0; dy < 4 && empty; dy++) for (int dx = 0; dx < 9; dx++)
                {
                    var point = new CellCoord(cell.X + dx, cell.Y + dy);
                    if (!world.Grid.TryGetCell(point, out var data) || data.Area != CellArea.Exterior || world.Grid.GetPlacements(point).Count != 0)
                    { empty = false; break; }
                }
                if (!empty) continue;
                if (!requested.HasValue && !host.Selection.TrySelect(host.Coordinates.CellToWorld.MultiplyPoint3x4(
                    new Vector3(cell.X + 7.001f, cell.Y + .3f, 0)))) continue;
                var edits = new List<BoundaryEdit>();
                for (int x = 0; x < 9; x++) edits.Add(new BoundaryEdit(new BoundaryCoord(cell.X + x, cell.Y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                for (int x = 0; x < 3; x++) edits.Add(new BoundaryEdit(new BoundaryCoord(cell.X + x, cell.Y + 3, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
                for (int y = 0; y < 3; y++) edits.Add(new BoundaryEdit(new BoundaryCoord(cell.X, cell.Y + y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
                edits.Add(new BoundaryEdit(new BoundaryCoord(cell.X + 3, cell.Y + 2, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
                edits.Add(new BoundaryEdit(new BoundaryCoord(cell.X + 3, cell.Y, BoundaryAxis.Vertical), closed));
                edits.Add(new BoundaryEdit(new BoundaryCoord(cell.X + 7, cell.Y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.ClosedDoor, profile: three)));
                if (edits.Any(edit => world.Grid.GetBoundary(edit.Edge).Kind != BoundaryKind.Open)) continue;
                if (world.TryChangeBoundaries(edits, out _, out _)) return cell;
            }
            throw new InvalidOperationException("No empty actual Demo comparison location accepted public boundary placement.");

            IEnumerable<CellCoord> Candidates()
            {
                if (requested.HasValue) { yield return requested.Value; yield break; }
                var core = world.Facilities.Snapshots.First(value => value.Definition.CoreCapacity > 0).Cell;
                var cells = new List<CellCoord>();
                for (int y = 0; y + 4 < world.Grid.Height; y++) for (int x = 1; x + 10 < world.Grid.Width; x++) cells.Add(new CellCoord(x, y));
                foreach (var cell in cells.OrderBy(cell => Math.Abs(cell.X + 4 - core.X) + 3 * Math.Abs(cell.Y - core.Y))) yield return cell;
            }
        }

        private static void DefinitionVisualCheckFogRoofs(GridWorld world, MeshFilter filter, int count, CellCoord fixture, GridCoordinates mapping, string report)
        {
            var vertices = filter.sharedMesh.vertices;
            int roofQuads = 0, outsideQuads = 0;
            for (int vertex = 0; vertex < count; vertex += 4)
            {
                Vector3 low = new(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity), high = new(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
                for (int corner = 0; corner < 4; corner++)
                {
                    var cell = mapping.CellToWorld.inverse.MultiplyPoint3x4(filter.transform.TransformPoint(vertices[vertex + corner]));
                    low = Vector3.Min(low, cell); high = Vector3.Max(high, cell);
                }
                float x = (low.x + high.x) * .5f;
                if (x > fixture.X && x < fixture.X + 3)
                { Assert.That(low.y, Is.GreaterThanOrEqualTo(fixture.Y + 3 - .01f)); roofQuads++; }
                else if (x > fixture.X + 4 && x < fixture.X + 9 && low.y <= fixture.Y + .1f) outsideQuads++;
            }
            File.AppendAllText(EvidencePath(report), $"OBSERVED actual fog mask strips: above fixture roof={roofQuads}, exposed ground={outsideQuads}.\n");
            Assert.That(roofQuads, Is.GreaterThan(0), "The actual fog frame must include mist above the authored roof.");
            Assert.That(outsideQuads, Is.GreaterThan(0), "The same frame must include exposed outdoor mist down to the ground.");
        }
    }
}
