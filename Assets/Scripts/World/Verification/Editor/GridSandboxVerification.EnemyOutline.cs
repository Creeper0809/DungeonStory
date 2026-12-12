using System;
using System.Collections;
using System.IO;
using DungeonStory.World.Content;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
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
        private static IEnumerator CaptureCustomerOutline()
        {
            string folder = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DEMO_CHECKPOINT");
            var manifest = JsonUtility.FromJson<DungeonStory.World.Presentation.DemoOperatingVerification.Manifest>(File.ReadAllText(Path.Combine(folder, "manifest.json")));
            var saved = JsonUtility.FromJson<DungeonStory.World.Persistence.GridWorldSaveData>(File.ReadAllText(Path.Combine(folder, "prepared.json")));
            Assert.That(DungeonStory.World.Persistence.GridWorldPersistence.TryRestoreForSceneReload(saved, host.World, out var world, out string failure), Is.True, failure);
            host.SetSimulationSpeed(0);
            host.ReplaceWorld(world, host.Coordinates);
            var clothes = new System.Collections.Generic.List<string>();
            foreach (var worn in world.EquipmentQuery.ReadLoadout(manifest.residents[0])) clothes.Add(worn.Definition.Item);
            string customer = null;
            for (int n = 0; n < 4; n++)
            {
                Assert.That(world.Shops.TryAdmitDiner(new CellCoord(manifest.entryX, manifest.entryY), 20, manifest.kitchens[n % manifest.kitchens.Length], "ration-plate"), Is.True);
                var guest = world.Shops.Customers[world.Shops.Customers.Count - 1];
                customer ??= guest.CharacterId;
                if (world.EquipmentQuery.ReadLoadout(guest.CharacterId).Count == 0)
                    Assert.That(world.TryGrantStartingEquipmentForSetup(guest.CharacterId, clothes), Is.True);
                host.SetSimulationSpeed(3);
                double until = world.Facilities.SimulatedSeconds + 3;
                while (world.Facilities.SimulatedSeconds < until) yield return null;
            }
            double arrive = world.Facilities.SimulatedSeconds + 10;
            while (world.Facilities.SimulatedSeconds < arrive) yield return null;
            host.SetSimulationSpeed(0);
            Assert.That(world.Shops.Customers.Count, Is.GreaterThan(0));
            var focus = world.Shops.Customers[0];
            customer = focus.CharacterId;
            var camera = host.WorldCamera;
            var position = camera.transform.position;
            float size = camera.orthographicSize;
            try
            {
                camera.orthographicSize = 3;
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(focus.Cell.X + 1, focus.Cell.Y + 1, -10));
                for (int i = 0; i < 24; i++) yield return null;
                SaveDemoGame("customer-outline.png");
                var root = host.GetComponent<UIDocument>().rootVisualElement;
                void Click(string name)
                {
                    var button = root.Q<Button>(name); Assert.That(button, Is.Not.Null, name);
                    using var submit = NavigationSubmitEvent.GetPooled(); submit.target = button; button.SendEvent(submit);
                }
                Click("facility-panel");
                for (int i = 0; i < 8; i++) yield return null;
                root.Q<DropdownField>("external-character-choice").value = customer;
                Click("facility-inspect-external");
                for (int i = 0; i < 12; i++) yield return null;
                SaveDemoGame("customer-selected.png");
                File.WriteAllText(EvidencePath("customer-outline.txt"), "PASS actual restored Demo, four diners admitted through Shops; ordinary simulation for 22 game seconds. Customer blue one-source-pixel outline and selection captures. QA grants starting clothes only to new unclothed visitors. No frame performance claim.\n");
            }
            finally { camera.transform.position = position; camera.orthographicSize = size; }
        }

        private static IEnumerator CaptureEnemyOutline()
        {
            const int width=16,height=14,floor=9;
            var cells=new CellData[width*height];
            for(int y=0;y<height;y++)for(int x=0;x<width;x++)
                cells[y*width+x]=new CellData(TerrainKind.Ground,y<floor?CellArea.Blocked:CellArea.Exterior,isNaturalTerrain:y<floor);
            var catalog=AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var world=catalog.CreateWorld(width,height,new CellData(TerrainKind.Ground,CellArea.Exterior),null,Array.Empty<BuilderProfileSO>(),cells,
                new NaturalEnvironmentSetup(new LiquidDefinition("water"),Array.Empty<LiquidCellVolume>(),Array.Empty<ResourceSiteDefinition>(),Array.Empty<ResourceSitePlacement>()));
            const string ally="아군 관찰 주민";
            Assert.That(world.Construction.Workforce.TryAdd(ally,new CellCoord(5,floor),16,bodyPlanId:"body:human",
                origin:new CharacterOriginProfile(42,Array.Empty<InitialProficiency>(),ally,"beastfolk")),Is.True);
            Assert.That(world.Residents.TryEnroll(ally),Is.True);
            Assert.That(world.Defense.TryEnter("invader:scout",new CellCoord(7,floor),new CellCoord(12,floor)),Is.True);
            Assert.That(world.Defense.TryEnter("invader:brute",new CellCoord(9,floor),new CellCoord(12,floor)),Is.True);
            string enemy=world.Defense.ReadInvader(0).CharacterId;
            foreach(string id in new[]{ally,enemy,world.Defense.ReadInvader(1).CharacterId})
            {
                var worn=world.EquipmentQuery.ReadLoadout(id);
                if(worn.Count==0)Assert.That(world.TryGrantStartingEquipmentForSetup(id,new[]{"equipment-item:clothing:underwear","equipment-item:clothing:shirt"}),Is.True);
            }
            Assert.That(world.Residents.TryReadAllegiance(ally,out var friendly)&&friendly==CharacterAllegiance.Ally,Is.True);
            Assert.That(world.Residents.TryReadAllegiance(enemy,out var hostile)&&hostile==CharacterAllegiance.Hostile,Is.True);
            host.SetSimulationSpeed(0);host.ReplaceWorld(world,host.Coordinates);
            var camera=host.WorldCamera;var oldPosition=camera.transform.position;float oldSize=camera.orthographicSize;
            try
            {
                camera.orthographicSize=3;
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(7.5f,10,-10));
                for(int i=0;i<24;i++)yield return null;
                SaveDemoGame("enemy-outline.png");
                var root=host.GetComponent<UIDocument>().rootVisualElement;
                void Click(string name)
                {
                    var button=root.Q<Button>(name);Assert.That(button,Is.Not.Null,name);
                    using var submit=NavigationSubmitEvent.GetPooled();submit.target=button;button.SendEvent(submit);
                }
                Click("facility-panel");
                for(int i=0;i<8;i++)yield return null;
                root.Q<DropdownField>("external-character-choice").value=enemy;
                Click("facility-inspect-external");
                for(int i=0;i<12;i++)yield return null;
                SaveDemoGame("enemy-selected.png");
                File.WriteAllText(EvidencePath("enemy-outline.txt"),"PASS actual Demo renderer: ally and two Defense.TryEnter hostiles; existing allegiance queried; normal and selected screenshots. Paused controlled terrain; no manual mesh or appearance substitution.\n");
            }
            finally{camera.transform.position=oldPosition;camera.orthographicSize=oldSize;}
        }
    }
}
