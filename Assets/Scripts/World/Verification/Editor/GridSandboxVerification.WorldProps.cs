using System;
using System.Collections;
using System.IO;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureWorldProps()
        {
            string folder=EvidencePath("world-props");Directory.CreateDirectory(folder);
            var catalog=AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            const int width=24,height=8,floor=2;
            var cells=new CellData[width*height];
            for(int y=0;y<height;y++)for(int x=0;x<width;x++)
                cells[y*width+x]=new CellData(TerrainKind.Ground,y<floor?CellArea.Blocked:CellArea.Exterior,isNaturalTerrain:y<floor);
            var world=catalog.CreateWorld(width,height,new CellData(TerrainKind.Ground,CellArea.Exterior),null,Array.Empty<BuilderProfileSO>(),cells,
                naturalEnvironment:new NaturalEnvironmentSetup(new LiquidDefinition("water",100,20,.1),Array.Empty<LiquidCellVolume>(),
                    new[]{new ResourceSiteDefinition("art-spring","water",.01,true),new ResourceSiteDefinition("art-deposit","ore",1)},
                    new[]{new ResourceSitePlacement("spring","art-spring",new CellCoord(17,floor)),new ResourceSitePlacement("deposit","art-deposit",new CellCoord(20,floor))}));
            Assert.That(world.Facilities.TryPlaceForSetup("shop","shop-shelf",new CellCoord(12,floor),0,out var reason),Is.True,reason);
            Assert.That(world.Facilities.TryDepositItem("shop","drinking-water",8),Is.True);
            string[] items={"wood","ore","ration-plate","water"};
            for(int i=0;i<items.Length;i++)Assert.That(world.Construction.Ground.TryDrop(new CellCoord(4+i*2,floor),items[i],6),Is.True);
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            Assert.That(world.Shops.TryAdmit(new CellCoord(1,floor),100,1),Is.True);
            string actor=world.Shops.Customers[0].CharacterId;
            Assert.That(world.TryGrantStartingEquipmentForSetup(actor,new[]{"equipment-item:clothing:underwear","equipment-item:clothing:shirt"}),Is.True);
            var camera=host.WorldCamera;var oldTarget=camera.targetTexture;
            var target=new RenderTexture(1280,720,24,RenderTextureFormat.ARGB32);Assert.That(target.Create(),Is.True);
            var pixels=new Texture2D(1280,720,TextureFormat.RGB24,false);
            var request=new RenderPipeline.StandardRequest{destination=target};
            try
            {
                camera.targetTexture=target;camera.rect=new Rect(0,0,1,1);camera.aspect=1280f/720;camera.orthographicSize=3.3f;
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(7,3.7f,-10));
                for(int i=0;i<8;i++)yield return null;
                bool captured=false;
                for(int frame=0;frame<900;frame++)
                {
                    world.Tick(.05,new EnvironmentStepInputs(20,70));yield return null;
                    if(world.Shops.Customers.Count==0)break;
                    var c=world.Shops.Customers[0];float x=c.Cell.X+c.ArrivalOffsetX+(c.NextCell.X-c.Cell.X)*c.TravelFraction;
                    if(!captured && x>=6)
                    {
                        for(int wait=0;wait<8;wait++)yield return null;
                        Capture("customer-and-goods.png");captured=true;
                    }
                    if(captured && x>=11)break;
                }
                Assert.That(captured,Is.True,"Customer should walk to the actual store with the basket.");
                camera.orthographicSize=2.7f;
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(18.5f,3.6f,-10));
                for(int i=0;i<8;i++)yield return null;
                Capture("natural-sites.png");
                File.WriteAllText(Path.Combine(folder,"results.txt"),"PASS current Unity Play: actual admitted customer walked to x>=6; authored basket and ground goods captured. Natural spring/ore sites captured through real resource site view. Controlled flat DemoCatalog world; no performance benchmark.\n");
            }
            finally{camera.targetTexture=oldTarget;target.Release();UnityEngine.Object.DestroyImmediate(target);UnityEngine.Object.DestroyImmediate(pixels);}
            void Capture(string name)
            {
                RenderPipeline.SubmitRenderRequest(camera,request);var previous=RenderTexture.active;
                try{RenderTexture.active=target;pixels.ReadPixels(new Rect(0,0,1280,720),0,0,false);File.WriteAllBytes(Path.Combine(folder,name),pixels.EncodeToPNG());}
                finally{RenderTexture.active=previous;}
            }
        }
    }
}
