using System.Collections.Generic;
using System;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Battlefields;
using DungeonStory.World.Spatial;
using UnityEngine;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    // The active expedition supplies the same read-only Grid its navigation uses.
    // The home clock and selection stay bound to home while its camera visits this map.
    internal sealed class GridBattlefieldScene
    {
        private readonly GridWorldBehaviour host;
        private GameObject root;
        private FortDefinition siteDefinition;
        private string battleId;
        private Runtime.GridWorld boundWorld;
        private GridCoordinates homeMapping;
        private GridCoordinates coordinates;
        private WorldGrid terrain;
        private DungeonTerrainView dungeon;
        private BattlefieldFigures figures;
        private readonly Dictionary<BoundaryCoord, BoundaryKind> renderedGates = new();
        private Camera camera;
        private Vector3 homePosition;
        private Quaternion homeRotation;
        private Rect homeRect;
        private float homeSize;
        private int homeLayers;
        private float zoom = 1;
        private Vector3 focusOffset;
        private Rect clearArea;

        internal GridBattlefieldScene(GridWorldBehaviour host) => this.host = host;

        internal void Show(FortDefinition site, ExpeditionMap campaign)
        {
            var active = campaign.BattlefieldGrid ?? throw new InvalidOperationException("Missing active fortress grid.");
            if (root != null && (battleId != null || siteDefinition != site || homeMapping != host.Coordinates || boundWorld != host.World)) Dispose();
            if (root == null)
            {
                var authoredSite = host.Definition.Content?.FindFortSite(site.Id)
                    ?? throw new InvalidOperationException("Fortress battle requires an authored fortress site: " + site.Id);
                authoredSite.ValidateAppearance(site.Layout, host.Coordinates.CellWidth, host.Coordinates.CellHeight);
                int layer = LayerMask.NameToLayer("Fortress");
                if (layer < 0) throw new InvalidOperationException("Missing Fortress rendering layer.");
                root = new GameObject("Fortress Grid") { layer = layer };
                root.transform.SetParent(host.transform, false);
                root.SetActive(false);
                boundWorld = host.World;
                siteDefinition = site;
                homeMapping = host.Coordinates;
                coordinates = homeMapping;
                terrain = active;
                dungeon = new DungeonTerrainView(root, terrain, coordinates, authoredSite.Appearance);
                dungeon.RefreshStairs(site.Layout.Stairs);
                renderedGates.Clear();
                foreach (var gate in site.Layout.Gates)
                    renderedGates.Add(gate.Edge, terrain.GetBoundary(gate.Edge).Kind);
                figures = new BattlefieldFigures(root, dungeon, site, coordinates, authoredSite, host.Definition.CharacterAppearance, host.Definition.WeaponEffects);
            }
            Activate();
            foreach (var gate in site.Layout.Gates)
            {
                var kind = terrain.GetBoundary(gate.Edge).Kind;
                if (kind == renderedGates[gate.Edge]) continue;
                dungeon.RefreshBoundary(gate.Edge);
                renderedGates[gate.Edge] = kind;
            }
            figures.Refresh(campaign, host.World);
        }

        internal void Show(BattlefieldView battle, IBattlefieldQuery battles)
        {
            if (!battles.TryReadGrid(battle.Id, out var active)) throw new InvalidOperationException("Missing active encounter battlefield.");
            if (root != null && (siteDefinition != null || battleId != battle.Id || homeMapping != host.Coordinates || boundWorld != host.World || terrain != active)) Dispose();
            if (root == null)
            {
                int layer = LayerMask.NameToLayer("Fortress");
                if (layer < 0) throw new InvalidOperationException("Missing battlefield rendering layer.");
                root = new GameObject("Encounter Grid") { layer = layer };
                root.transform.SetParent(host.transform, false); root.SetActive(false);
                battleId = battle.Id; boundWorld = host.World; homeMapping = host.Coordinates; coordinates = homeMapping;
                // Field encounters have no authored site; they are drawn with the home world's palette.
                terrain = active; dungeon = new DungeonTerrainView(root, terrain, coordinates, host.Definition.Appearance);
                figures = new BattlefieldFigures(root, dungeon, coordinates, host.Definition.Appearance, host.Definition.CharacterAppearance, host.Definition.WeaponEffects);
            }
            Activate(); figures.Refresh(battle, host.World);
        }

        internal void AnimateEffects()
        {
            if (root != null && root.activeSelf)
            {
                dungeon.ShowWeather(boundWorld.Weather, host.WorldCamera, host.SimulationSpeed);
                figures.RefreshEffects(boundWorld, battleId ?? siteDefinition.Id, host.SimulationSpeed, host.WorldCamera);
            }
        }

        private void Activate()
        {
            var time = host.World.Calendar;
            dungeon.ShowDaylight((time.Enabled ? time.Daylight : 1) * host.World.Weather.LightMultiplier);
            if (!root.activeSelf)
            {
                camera = host.WorldCamera;
                homePosition = camera.transform.position;
                homeRotation = camera.transform.rotation;
                homeSize = camera.orthographicSize;
                homeRect = camera.rect;
                homeLayers = camera.cullingMask;
                camera.cullingMask = 1 << root.layer;
                camera.rect = new Rect(0, 0, 1, 1);
                zoom = 1;
                focusOffset = Vector3.zero;
                root.SetActive(true);
            }
        }

        internal void Frame(Rect viewport)
        {
            if (root == null || !(viewport.width > .01f && viewport.height > .01f) || !(camera.aspect > 0)) return;
            var basis = coordinates.CellToWorld;
            var right = basis.MultiplyVector(Vector3.right);
            var up = basis.MultiplyVector(Vector3.up);
            var center = coordinates.Origin + right * (terrain.Width * .5f) + up * (terrain.Height * .5f);
            float size = .5f * Mathf.Max((terrain.Width + 1) * right.magnitude / (viewport.width * camera.aspect),
                (terrain.Height + 1) * up.magnitude / viewport.height);
            clearArea = viewport;
            size /= zoom;
            camera.orthographicSize = size;
            camera.transform.rotation = Quaternion.LookRotation(coordinates.Normal, up);
            var offset = viewport.center - new Vector2(.5f, .5f);
            float distance = Mathf.Clamp(Vector3.Distance(homePosition, coordinates.Origin), camera.nearClipPlane + 1, camera.farClipPlane - 1);
            camera.transform.position = center + focusOffset - coordinates.Normal * distance
                - camera.transform.right * (offset.x * 2 * size * camera.aspect) - camera.transform.up * (offset.y * 2 * size);
        }

        internal void ZoomAt(Vector2 pointer, float wheel)
        {
            if (!clearArea.Contains(pointer) || !TryProject(pointer, out var anchor)) return;
            float next = Mathf.Clamp(zoom * (wheel < 0 ? 1.2f : 1 / 1.2f), 1, 4);
            if (zoom == next) return;
            zoom = next;
            Frame(clearArea);
            if (TryProject(pointer, out var shifted)) focusOffset += anchor - shifted;
            if (zoom <= 1) focusOffset = Vector3.zero;
            Frame(clearArea);
        }

        private bool TryProject(Vector2 point, out Vector3 projected)
        {
            projected = default;
            if (root == null || !root.activeSelf) return false;
            var ray = camera.ViewportPointToRay(point);
            var plane = new Plane(coordinates.Normal, coordinates.Origin);
            if (!plane.Raycast(ray, out float distance)) return false;
            projected = ray.GetPoint(distance);
            return true;
        }

        internal bool TryPick(Vector2 viewportPoint, out CellCoord cell)
        {
            cell = default;
            if (!TryProject(viewportPoint, out var projected)) return false;
            cell = coordinates.WorldToCell(projected);
            return terrain.Contains(cell);
        }

        internal void Hide()
        {
            figures?.SuspendEffects();
            if (root == null || !root.activeSelf) return;
            if (camera != null)
            {
                camera.cullingMask = homeLayers;
                camera.rect = homeRect;
                camera.orthographicSize = homeSize;
                camera.transform.SetPositionAndRotation(homePosition, homeRotation);
            }
            root.SetActive(false);
        }

        internal void Dispose()
        {
            if (root == null) return;
            Hide();
            figures?.Dispose();
            dungeon?.Dispose();
            UnityEngine.Object.Destroy(root);
            root = null;
            boundWorld = null;
            dungeon = null;
            figures = null;
            siteDefinition = null;
            battleId = null;
            homeMapping = null;
            terrain = null;
            renderedGates.Clear();
            coordinates = null;
        }
    }
}
