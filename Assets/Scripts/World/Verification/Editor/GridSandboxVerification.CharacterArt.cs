using DungeonStory.World.Runtime;
using System;
using System.Collections;
using System.IO;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Content;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        public static void VerifyCharacterAppearance()
        {
            RequireBatch();
            CharacterAppearanceContractTests.Verify();
            File.WriteAllText(EvidencePath("appearance-contracts.txt"), "PASS 6 public appearance contract cases.\n");
        }
        private static IEnumerator CaptureCharacterArt(VisualElement root)
        {
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CURRENT_BODIES") == "1")
            {
                var proof = CaptureCurrentBodies(root);
                while (proof.MoveNext()) yield return proof.Current;
                yield break;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SLIME") == "1")
            {
                var proof = CaptureSlimeSpecies(root);
                while (proof.MoveNext()) yield return proof.Current;
                yield break;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CLOTHING_FILM") == "room")
            {
                host.SetSimulationSpeed(0);
                var resident = host.World.Construction.Workforce.WorkerSnapshots[0];
                Click("colonist-" + resident.Id); Click("inspect-tab-equipment");
                host.WorldCamera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(resident.Cell.X - 1.2f, resident.Cell.Y + .7f, -10));
                host.WorldCamera.orthographicSize = 1.7f;
                for (int i=0;i<12;i++) yield return null;
                SaveDemoGame("room-scale.png");
                yield break;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CLOTHING_FILM") == "1")
            {
                var film = CaptureClothingFilm(root);
                while (film.MoveNext()) yield return film.Current;
                yield break;
            }
            CharacterAppearanceContractTests.Verify();
            File.WriteAllText(EvidencePath("appearance-contracts.txt"), "PASS 6 public appearance contract cases.\n");
            string demoActor = host.World.Construction.Workforce.WorkerSnapshots[0].Id;
            foreach (var resident in host.World.Construction.Workforce.WorkerSnapshots)
            {
                var worn = host.World.EquipmentQuery.ReadLoadout(resident.Id);
                Assert.That(host.World.Appearance.TryRead(resident.Id, out var startLook), Is.True);
                if (startLook.Species == "slime") { Assert.That(worn.Count, Is.Zero); continue; }
                Assert.That(worn.Count, Is.EqualTo(4), "Starting humanoids receive four real garments.");
                Assert.That(System.Linq.Enumerable.Any(worn, x => x.Definition.Id == "gear:underwear"), Is.True);
                Assert.That(System.Linq.Enumerable.Any(worn, x => x.Definition.Id == "gear:shirt"), Is.True);
                Assert.That(System.Linq.Enumerable.Any(worn, x => x.Definition.Id == "gear:trousers"), Is.True);
                Assert.That(System.Linq.Enumerable.Any(worn, x => x.Definition.Id == "gear:shoes"), Is.True);
            }
            var initialSave = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(host.World)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(initialSave, host.World, out var initialRestored, out var initialError), Is.True, initialError);
            foreach (var resident in host.World.Construction.Workforce.WorkerSnapshots)
            {
                var before = host.World.EquipmentQuery.ReadLoadout(resident.Id);
                var after = initialRestored.EquipmentQuery.ReadLoadout(resident.Id);
                Assert.That(after.Count, Is.EqualTo(before.Count));
                for (int i=0;i<before.Count;i++) Assert.That(after[i].Instance, Is.EqualTo(before[i].Instance), "Restore keeps physical garments without issuing more.");
            }
            CharacterAppearanceVisualVerification.VerifyUndressing(initialRestored, demoActor, Path.GetDirectoryName(EvidencePath("appearance-play.txt")));
            Assert.That(host.World.Appearance.TryRead(demoActor, out var demoLook) && demoLook.Species == "beastfolk", Is.True, "New residents use the configured beastfolk species.");
            Click("colonist-" + demoActor); Click("inspect-tab-equipment");
            for (int i=0;i<8;i++) yield return null;
            var dyeUi = OpenDyeWorkbenchForUi(demoActor); while (dyeUi.MoveNext()) yield return dyeUi.Current;
            for (int i = 0; i < 4; i++) yield return null;
            Assert.That(root.Q("dye-color-10").worldBound.width, Is.Positive);
            Click("dye-color-10");
            for (int i=0;i<8;i++) yield return null;
            SaveDemoGame("demo-character-dye-ui.png");
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var world = catalog.CreateWorld(14, 3, new CellData(TerrainKind.Ground, CellArea.Interior));
            string[] actors = { "수인 여성", "수인 남성", "인간 여성", "인간 남성" };
            for (int i = 0; i < actors.Length; i++)
            {
                int seed = 0; bool female = i % 2 == 0;
                while ((new System.Random(seed).NextDouble() < .5) != female) seed++;
                Assert.That(world.Construction.Workforce.TryAdd(actors[i], new CellCoord(3 + i * 2, 0), 12, bodyPlanId: "body:human",
                    origin: new CharacterOriginProfile(seed, Array.Empty<InitialProficiency>(), actors[i], i < 2 ? "beastfolk" : "human")), Is.True);
                Assert.That(world.Residents.TryEnroll(actors[i]), Is.True);
                Assert.That(world.TryGrantStartingEquipmentForSetup(actors[i], new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt" }), Is.True);
            }
            host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
            for (int i = 0; i < 20; i++) yield return null;
            string folder = Path.GetDirectoryName(EvidencePath("appearance-play.txt"));
            CharacterAppearanceVisualVerification.CaptureRow(world, actors, Path.Combine(folder,"characters-original.png"));
            Click("colonist-" + actors[0]); Click("inspect-tab-equipment");
            for (int i = 0; i < 8; i++) yield return null;
            var customDyeUi = OpenDyeWorkbenchForUi(actors[0]); while (customDyeUi.MoveNext()) yield return customDyeUi.Current;
            for (int i = 0; i < 4; i++) yield return null;
            Assert.That(root.Q("dye-color-10").worldBound.width, Is.Positive);
            Click("dye-color-10");
            Assert.That(world.Appearance.TryRead(actors[0], out var dyed) && dyed.Dyes.Hair == 10, Is.True, "Actual dye UI command");
            for (int i = 0; i < 8; i++) yield return null;
            SaveDemoGame("character-dye-ui.png");
            for (int i=0;i<actors.Length;i++) Assert.That(world.Appearance.TryDye(actors[i], new CharacterDyes(3,7,2,10), out _), Is.True);
            CharacterAppearanceVisualVerification.CaptureRow(world,actors,Path.Combine(folder,"characters-dyed.png"));
            for (int i=0;i<actors.Length;i++) Assert.That(world.Appearance.TryDye(actors[i],CharacterDyes.Original,out _),Is.True);
            CharacterAppearanceVisualVerification.Verify(world, actors, folder);
            CharacterAppearanceVisualVerification.CaptureRow(world,actors,Path.Combine(folder,"characters-missing-leg.png"));
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var error),Is.True,error);
            for (int i=0;i<actors.Length;i++)
            {
                Assert.That(world.Appearance.TryRead(actors[i],out var before),Is.True);
                Assert.That(loaded.Appearance.TryRead(actors[i],out var after),Is.True);
                Assert.That(after.Species,Is.EqualTo(before.Species)); Assert.That(after.Form,Is.EqualTo(before.Form)); Assert.That(after.Dyes,Is.EqualTo(before.Dyes));
            }
            Assert.That(loaded.Bodies.TryReadPart(actors[0],"leg:left",out var leg) && leg.Missing,Is.True);
            host.ReplaceWorld(loaded,host.Coordinates);
            for(int i=0;i<10;i++)yield return null;
            SaveDemoGame("characters-restored-game.png");
            File.WriteAllText(EvidencePath("appearance-play.txt"),"PASS actual dye button, four species/sex forms, shared batch rendering, injury vs missing limb, world JSON restore retains form/dye/missing limb.\n");
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CLOTHING_FILM") == "scale")
            {
                var film = CaptureClothingFilm(root);
                while (film.MoveNext()) yield return film.Current;
            }
            void Click(string name)
            {
                var button=root.Q<Button>(name); Assert.That(button,Is.Not.Null,name);
                using var submit=NavigationSubmitEvent.GetPooled(); submit.target=button;button.SendEvent(submit);
            }
        }
        private static IEnumerator CaptureClothingFilm(VisualElement root)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var world = catalog.CreateWorld(20, 4, new CellData(TerrainKind.Ground, CellArea.Interior));
            const string actor = "도윤";
            int seed = 0; while (new System.Random(seed).NextDouble() < .5) seed++;
            Assert.That(world.Construction.Workforce.TryAdd(actor, new CellCoord(10, 0), 12, origin: new CharacterOriginProfile(seed, Array.Empty<InitialProficiency>(), actor, "beastfolk")), Is.True);
            Assert.That(world.Residents.TryEnroll(actor), Is.True);
            Assert.That(world.TryGrantStartingEquipmentForSetup(actor, new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt" }), Is.True);
            string shirt = null, underwear = null;
            foreach (var item in world.EquipmentQuery.ReadLoadout(actor))
                if (item.Definition.Id == "gear:shirt") shirt = item.Instance; else if (item.Definition.Id == "gear:underwear") underwear = item.Instance;
            Assert.That(shirt != null && underwear != null, Is.True);
            host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
            var camera = host.WorldCamera;
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(8, 1, -10)); camera.orthographicSize = 2;
            for (int i=0;i<12;i++) yield return null;
            Click("colonist-" + actor); Click("inspect-tab-equipment");
            for (int i=0;i<12;i++) yield return null;
            Assert.That(root.Q("equipment-list-toggle"), Is.Null);
            for (int i = 0; i < 6; i++) yield return null;
            Assert.That(root.Q("equipment-slots").worldBound.width, Is.Positive);
            string folder = Path.Combine(Path.GetDirectoryName(EvidencePath("clothing-film.txt")), "clothing-frames"); Directory.CreateDirectory(folder);
            using var trace = new StreamWriter(Path.Combine(folder,"frames.tsv"));
            trace.WriteLine("frame\tgameSeconds\trealtime\tphase\tworn\tshirt\tunderwear");
            var target = new RenderTexture(uiTarget.width, uiTarget.height, 24); target.Create();
            var pixels = new Texture2D(2420,888,TextureFormat.RGBA32,false);
            var overlay = new Texture2D(2420,888,TextureFormat.RGBA32,false);
            int phase = 0, hold = 0; bool finished = false;
            try {
            for (int frame=0;frame<600;frame++)
            {
                double started = Time.realtimeSinceStartupAsDouble;
                if (phase == 0 && hold++ == 30) { Remove(shirt); phase=1; hold=0; }
                else if (phase == 1 && hold++ == 30) { Remove(underwear); phase=2; hold=0; }
                else if (phase == 2 && hold++ == 30) { Wear(underwear); phase=3; hold=0; }
                else if (phase == 3 && Worn(underwear) && hold++ == 30) { Wear(shirt); phase=4; hold=0; }
                else if (phase == 4 && Worn(shirt) && hold++ == 40) { finished=true; }
                world.Tick(.05, new DungeonStory.World.Environment.EnvironmentStepInputs(20,70));
                yield return null;
                CaptureFrame(Path.Combine(folder,frame.ToString("D4")+".png"));
                trace.WriteLine($"{frame}\t{(frame+1)*.05:R}\t{Time.realtimeSinceStartupAsDouble:R}\t{phase}\t{world.EquipmentQuery.ReadLoadout(actor).Count}\t{Worn(shirt)}\t{Worn(underwear)}");
                trace.Flush();
                if (finished) break;
                while (Time.realtimeSinceStartupAsDouble-started<.05) { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
            }
            Assert.That(finished && Worn(shirt) && Worn(underwear), Is.True, "Actual resident must finish both wear orders.");
            SaveDemoGame("clothing-film-final.png");
            File.WriteAllText(EvidencePath("clothing-film.txt"),"PASS real UI unequip shirt, unequip underwear, request same underwear, request same shirt; resident execution restores original two instance IDs. Fixed .05 game seconds per captured frame; encode20fps. Controlled empty world, real HUD/camera.\n");
            } finally { target.Release(); UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(pixels); UnityEngine.Object.DestroyImmediate(overlay); }
            void CaptureFrame(string path)
            {
                var oldTarget=camera.targetTexture;var oldActive=RenderTexture.active;
                try {
                    camera.targetTexture=target;camera.Render();ClearDemoUiTarget();RenderOffscreenPanels();
                    var region=new Rect(0,72,2420,888);
                    RenderTexture.active=target;pixels.ReadPixels(region,0,0,false);
                    RenderTexture.active=uiTarget;overlay.ReadPixels(region,0,0,false);
                    var scene=pixels.GetRawTextureData<Color32>();var hud=overlay.GetRawTextureData<Color32>();
                    for(int i=0;i<scene.Length;i++){var a=hud[i];var b=scene[i];int inv=255-a.a;scene[i]=new Color32((byte)((a.r*a.a+b.r*inv)/255),(byte)((a.g*a.a+b.g*inv)/255),(byte)((a.b*a.a+b.b*inv)/255),255);}
                    File.WriteAllBytes(path,pixels.EncodeToPNG());
                } finally {camera.targetTexture=oldTarget;RenderTexture.active=oldActive;}
            }
            bool Worn(string id) => System.Linq.Enumerable.Any(world.EquipmentQuery.ReadLoadout(actor), x=>x.Instance==id);
            void Click(string name) { var b=root.Q<Button>(name);Assert.That(b,Is.Not.Null,name);Assert.That(b.enabledInHierarchy,Is.True,name);using var e=NavigationSubmitEvent.GetPooled();e.target=b;b.SendEvent(e); }
            void Remove(string id) { Click("gear-slot-"+id);Click("gear-remove");Assert.That(Worn(id),Is.False); }
            void Wear(string id)
            {
                Click("gear-bag-item-"+id);
                Assert.That(root.Q<DropdownField>("equipment-candidate").value,Is.EqualTo(id));
                Click("equipment-equip");
                // The real order proceeds in resident ticks; do not directly equip or replace the item.
            }
        }
        private static System.Collections.IEnumerator OpenDyeWorkbenchForUi(string resident)
        {
            var world = host.World;
            string id = "qa-dye-workbench";
            CellCoord cell = default;
            bool found = false;
            foreach (var facility in world.Facilities.Snapshots)
                if (facility.Definition.Id == "facility:dye-workbench") { id = facility.Id; cell = facility.Cell; found = true; break; }
            for (int y = 0; !found && y < world.Grid.Height; y++)
                for (int x = 0; !found && x < world.Grid.Width; x++)
                {
                    cell = new CellCoord(x, y);
                    if (world.Exploration != null && world.Exploration.Read(cell) != DungeonStory.World.Exploration.CellKnowledge.Visible) continue;
                    found = world.Facilities.TryPlaceForSetup(id, "facility:dye-workbench", cell, 0, out _);
                }
            Assert.That(found, Is.True, "A valid dye-workbench location is required.");
            Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(cell)), Is.True);
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            DemoRunClick(root, "facility-inspect");
            for (int i = 0; i < 8; i++) yield return null;
            DemoRunClick(root, "facility-tab-dyeing");
            for (int i = 0; i < 4; i++) yield return null;
            root.Q<DropdownField>("facility-dye-resident").value = resident;
            for (int i = 0; i < 4; i++) yield return null;
        }
    }
}
