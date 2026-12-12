using System;
using System.Collections;
using System.Linq;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Tilemaps;
namespace DungeonStory.World.Editor
{
    internal static class RoofJunctionVerification
    {
        internal static IEnumerator Capture(GridWorldBehaviour host, int left, int y, Camera camera,
            Action<string> capture, Action<string> report)
        {

            var wallMap = host.GetComponentsInChildren<Tilemap>().Single(map => map.name == "Wall");
            var floorMap = host.GetComponentsInChildren<Tilemap>().Single(map => map.name == "Ground");
            var corners = new[] { left, left+4, left+13 };
            var topKey = new Vector3Int(left, (y+2)*3, 0);
            float capHeight = wallMap.GetSprite(topKey).rect.height;
            foreach (int x in corners)
            {
                var key = new Vector3Int(x, topKey.y, 0);
                Assert.That(wallMap.GetSprite(key).rect.height, Is.EqualTo(capHeight));
                Assert.That(wallMap.GetTile(key + new Vector3Int(0,0,2)), Is.Null);
            }
            report("PASS left/right/T junctions share a full-width top face, no protruding half-wall tile.");
            foreach(int x in new[]{left,left+13})
            {
                bool isLeft=x==left;
                var roofKey=new Vector3Int(isLeft?x:x-1,(y+3)*3,isLeft?0:2);
                var wallKey=new Vector3Int(x,topKey.y,0);
                var roofSprite=floorMap.GetSprite(roofKey);var wallSprite=wallMap.GetSprite(wallKey);
                var roofPoint=floorMap.GetTransformMatrix(roofKey).MultiplyPoint3x4(isLeft?roofSprite.bounds.min:roofSprite.bounds.max)+floorMap.CellToLocal(roofKey);
                var wallPoint=wallMap.GetTransformMatrix(wallKey).MultiplyPoint3x4(isLeft?wallSprite.bounds.min:wallSprite.bounds.max)+wallMap.CellToLocal(wallKey);
                Assert.That(roofPoint.x,Is.EqualTo(wallPoint.x).Within(.0001f));
            }
            report("PASS roof end faces align with outer wall faces at both exposed ends, preserving source-pixel scale.");
            camera.orthographicSize = 2.8125f;
            foreach (int x in new[] { left, left+13 })
            {
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x,y+2,-10));
                for(int frame=0;frame<8;frame++)yield return null;
                capture(x==left?"roof-joint-left":"roof-joint-right");
            }
            var edge = new BoundaryCoord(left,y+3,BoundaryAxis.Horizontal);
            var previous = host.World.Grid.GetBoundary(edge);
            Assert.That(host.World.TryChangeBoundary(edge,new CellBoundary(BoundaryKind.Open),out _,out var removal),Is.True,removal.ToString());
            for(int frame=0;frame<8;frame++)yield return null;
            Assert.That(wallMap.GetSprite(topKey).rect.height,Is.GreaterThan(capHeight));
            Assert.That(host.World.TryChangeBoundary(edge,previous,out _,out var replacement),Is.True,replacement.ToString());
            for(int frame=0;frame<8;frame++)yield return null;
            Assert.That(wallMap.GetSprite(topKey).rect.height,Is.EqualTo(capHeight));
            report("PASS roof removal restores full wall; roof replacement recaps it without stale split tiles.");
            camera.orthographicSize = 5.625f;

        }
    }
}
