using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    [AddComponentMenu("DungeonStory/Debug/Room ownership colors")]
    [RequireComponent(typeof(GridWorldBehaviour)), DisallowMultipleComponent]
    [DefaultExecutionOrder(1500)]
    public sealed class GridRoomDebugView : MonoBehaviour
    {
        private readonly Dictionary<int, int> swatches = new();
        private readonly List<Vector3> vertices = new();
        private readonly List<Color32> colors = new();
        private readonly List<int> indices = new();
        private GridWorldBehaviour host;
        private GridWorld drawn;
        private GridCoordinates coordinates;
        private long revision = -1;
        private Mesh mesh;
        private Material material;
        private GameObject drawing;

        private void Awake()
        {
            host = GetComponent<GridWorldBehaviour>();
            mesh = new Mesh { name = "Room ownership colors", indexFormat = IndexFormat.UInt32 };
            material = new Material(Resources.Load<Shader>("GridFacilitySymbols"));
            drawing = new GameObject("Room ownership colors", typeof(MeshFilter), typeof(MeshRenderer));
            drawing.transform.SetParent(transform, false);
            drawing.GetComponent<MeshFilter>().sharedMesh = mesh;
            drawing.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        private void OnEnable() => drawing.SetActive(true);
        private void OnDisable() => drawing.SetActive(false);
        private void OnDestroy()
        {
            Destroy(drawing);
            Destroy(mesh);
            Destroy(material);
        }

        private void LateUpdate()
        {
            var world = host.World;
            if (world == null || (world == drawn && coordinates == host.Coordinates && world.Grid.Revision == revision)) return;
            drawn = world;
            coordinates = host.Coordinates;
            revision = world.Grid.Revision;
            vertices.Clear(); colors.Clear(); indices.Clear(); swatches.Clear();
            for (int y = 0; y < world.Grid.Height; y++)
            for (int x = 0; x < world.Grid.Width; x++)
            {
                var cell = new CellCoord(x, y);
                if (!world.Rooms.TryGetRoom(cell, out var room) || room.IsExterior) continue;
                var tint = Tint(room.Id);
                Quad(new Vector2(x + .5f, y + .5f), Vector2.right * .492f, Vector2.up * .492f,
                    Color.Lerp(Color.black, tint, .21f), -.045f);
                if (world.Grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Vertical)).Kind == BoundaryKind.OpenDoor)
                {
                    var door = new Color32(235, 216, 157, 255);
                    Quad(new Vector2(x, y + .09f), Vector2.right * .045f, Vector2.up * .09f, door, .033f);
                    Quad(new Vector2(x, y + .91f), Vector2.right * .045f, Vector2.up * .09f, door, .033f);
                }
            }
            var facilities = GetComponentInChildren<GridFacilityView>();
            foreach (var fixture in world.Facilities.Snapshots)
            {
                if (!world.Shops.TryReadShopRoom(fixture.Id, out var shop) || !swatches.ContainsKey(shop.RoomId)) continue;
                if (!facilities || !facilities.TryReadDrawnFixture(fixture.Id, out var art)) continue;
                bool shelf = art.Kind == FacilityInteractionKind.Shelf;
                // Tint the shelf's top rail or the checkout's wooden front, keeping stock, controls and people visible.
                Quad(art.Point(0, shelf ? .29f : -.25f), art.Right * .44f, art.Up * .034f, Tint(shop.RoomId), .097f);
            }
            mesh.Clear();
            mesh.SetVertices(vertices); mesh.SetColors(colors); mesh.SetTriangles(indices, 0);
        }

        private Color32 Tint(int room)
        {
            if (!swatches.TryGetValue(room, out int index))
            {
                index = swatches.Count;
                swatches.Add(room, index);
            }
            if (index == 0) return new Color32(23, 189, 188, 255);
            if (index == 1) return new Color32(244, 145, 46, 255);
            return Color.HSVToRGB(Mathf.Repeat(.78f + (index - 2) * .618034f, 1), .72f, .88f);
        }

        private void Quad(Vector2 center, Vector2 right, Vector2 up, Color32 color, float depth)
        {
            int first = vertices.Count;
            Vertex(center - right - up); Vertex(center + right - up);
            Vertex(center + right + up); Vertex(center - right + up);
            indices.Add(first); indices.Add(first + 1); indices.Add(first + 2);
            indices.Add(first); indices.Add(first + 2); indices.Add(first + 3);
            void Vertex(Vector2 point)
            {
                Vector3 position = coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(point.x, point.y));
                vertices.Add(transform.InverseTransformPoint(position - coordinates.Normal * depth));
                colors.Add(color);
            }
        }
    }
}
