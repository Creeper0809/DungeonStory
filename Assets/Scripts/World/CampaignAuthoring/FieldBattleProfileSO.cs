using System;
using System.Collections.Generic;
using DungeonStory.World.Battlefields;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Encounters/Field Battle")]
    public sealed class FieldBattleProfileSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField, Min(3)] private int width = 24;
        [SerializeField, Min(1)] private int height = 3;
        [SerializeField] private Vector2Int left = new(1, 0), right = new(22, 0);
        [SerializeField] private Vector2Int[] cover = Array.Empty<Vector2Int>();
        [SerializeField, Min(.01f)] private float stepSeconds = .4f, strikeInterval = 1;
        [SerializeField, Range(.001f, 1)] private float strikeDamage = .05f;
        internal FieldBattleDefinition Compile()
        {
            if (width < 3 || height < 1 || cover == null) throw new ArgumentException("Invalid field terrain: " + name);
            var cells = new CellData[checked(width * height)]; var standing = new List<CellCoord>();
            var boundaries = new BoundaryEdit[width]; var sheltered = new CellCoord[cover.Length];
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
            {
                cells[y * width + x] = new CellData(TerrainKind.Ground, CellArea.Exterior);
                if (y == 0) standing.Add(new CellCoord(x, y));
            }
            for (int x = 0; x < width; x++) boundaries[x] = new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor));
            for (int i = 0; i < cover.Length; i++) sheltered[i] = new CellCoord(cover[i].x, cover[i].y);
            var layout = new BattlefieldLayout(width, height, cells, boundaries, Array.Empty<TraversalLink>(), standing, sheltered);
            return new FieldBattleDefinition(WorldContentKey.Require(id, name), layout, new CellCoord(left.x, left.y), new CellCoord(right.x, right.y), stepSeconds, strikeInterval, strikeDamage);
        }
    }
}
