using System;
using UnityEngine;
using UnityEngine.Tilemaps;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Underground Scenery")]
    public sealed class UndergroundSceneryProfileSO : ScriptableObject
    {
        [SerializeField] private Sprite[] dryMoss = Array.Empty<Sprite>(), wetMoss = Array.Empty<Sprite>(), gravel = Array.Empty<Sprite>(), ceiling = Array.Empty<Sprite>();
        [SerializeField] private Tile[] walls = Array.Empty<Tile>(), floors = Array.Empty<Tile>();
        [SerializeField, Min(1)] private int wallColumns = 4;
        [SerializeField, Min(1)] private float pixelsPerCell = 64;
        [SerializeField, Range(0, 1)] private float dryMossDensity = .12f, wetMossDensity = .38f, gravelDensity = .25f, ceilingDensity = .09f;
        [SerializeField, Range(0, 1)] private float wetDepth = .025f;
        [SerializeField] private Color dryTint = new Color(.62f,.64f,.50f), wetTint = new Color(.56f,.73f,.61f), rockTint = new Color(.72f,.68f,.59f);
        public float PixelsPerCell => pixelsPerCell;
        public float WetDepth => wetDepth;
        public Color MossTint(bool wet) => wet ? wetTint : dryTint;
        public Color RockTint => rockTint;
        public bool HasTerrain => walls != null && walls.Length > 0;
        public Tile WallAt(int x, int y)
        {
            if (walls.Length % wallColumns != 0) throw new InvalidOperationException("Cave wall pattern must contain complete rows.");
            int rows = walls.Length / wallColumns;
            return walls[((-y % rows + rows) % rows) * wallColumns + (x % wallColumns + wallColumns) % wallColumns];
        }
        public Tile FloorAt(int x)
        {
            if (floors == null || floors.Length == 0) throw new InvalidOperationException("Authored cave terrain has no walking surfaces.");
            return floors[(x % floors.Length + floors.Length) % floors.Length];
        }
        public bool PlacesMoss(bool wet, uint value) => Pick(value) < (wet ? wetMossDensity : dryMossDensity);
        public bool PlacesGravel(uint value) => Pick(value) < gravelDensity;
        public bool PlacesCeiling(uint value) => Pick(value) < ceilingDensity;
        public Sprite Moss(bool wet, uint value) => Select(wet ? wetMoss : dryMoss, value);
        public Sprite Gravel(uint value) => Select(gravel, value);
        public Sprite Ceiling(uint value) => Select(ceiling, value);
        private static float Pick(uint value) => (value & 65535u) / 65536f;
        private static Sprite Select(Sprite[] values,uint value)
        {
            if(values==null || values.Length==0) throw new InvalidOperationException("Underground scenery has no authored sprites.");
            var sprite=values[(int)(value%(uint)values.Length)];
            if(!sprite) throw new InvalidOperationException("Underground scenery references a missing sprite.");
            return sprite;
        }
    }
}
