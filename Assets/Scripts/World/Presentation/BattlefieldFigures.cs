using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Runtime;
using DungeonStory.World.Battlefields;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    internal sealed class BattlefieldFigures : IDisposable
    {
        private const int TilesPerFloor = DungeonTerrainView.TilesPerFloor;
        private readonly DungeonTerrainView terrain;
        private readonly WorldSiteArtSO art;
        private readonly float tileWidth, tileHeight, personHeight;
        private readonly CharacterSpriteBatch characters;
        private readonly WeaponShotEffects shots;
        private readonly Matrix4x4 shotMapping;
        private readonly Vector2 shotOffset;
        private readonly Dictionary<CellCoord, int> occupants = new();
        private readonly Dictionary<CellCoord, int> shown = new();
        private readonly List<ContainerFigure> containers = new();
        private Font containerFont;
        private sealed class ContainerFigure
        {
            internal string Id;
            internal SpriteRenderer Sprite;
            internal GameObject OpenLabel;
            internal bool Opened;
        }

        internal BattlefieldFigures(GameObject root, DungeonTerrainView terrain, GridCoordinates mapping, WorldSiteArtSO appearance, CharacterAppearanceCatalogSO characters, WeaponEffectsSO effects)
            : this(root, terrain, mapping, WorldSiteArtSO.Resolve(appearance), characters, effects, true) { }

        private BattlefieldFigures(GameObject root, DungeonTerrainView terrain, GridCoordinates mapping, WorldSiteArtSO appearance, CharacterAppearanceCatalogSO characters, WeaponEffectsSO effects, bool resolved)
        {
            this.terrain = terrain;
            art = appearance;
            tileWidth = mapping.CellWidth;
            tileHeight = mapping.CellHeight / TilesPerFloor;
            personHeight = Mathf.Min(tileWidth, mapping.CellHeight * .84f);
            this.characters = new CharacterSpriteBatch(root.transform, "Layered battlefield characters", characters);
            if (effects != null) shots = new WeaponShotEffects(root.transform, effects);
            shotMapping = Matrix4x4.Scale(new Vector3(mapping.CellWidth, mapping.CellHeight, -1));
            shotOffset = new Vector2(.5f, (GridActorSymbols.PivotHeight * personHeight) / mapping.CellHeight);
        }

        internal BattlefieldFigures(GameObject root, DungeonTerrainView terrain, FortDefinition site, GridCoordinates mapping,
            FortressSiteSO authoredSite, CharacterAppearanceCatalogSO characters, WeaponEffectsSO effects)
            : this(root, terrain, mapping, (authoredSite ? authoredSite : throw new ArgumentNullException(nameof(authoredSite))).Appearance, characters, effects, true)
        {
            var layout = site.Layout;
            foreach (var gate in layout.Gates)
                PlaceProp(root.transform, "Gate winch " + gate.Id, art.Winch, Foot(gate.Lever), mapping.CellHeight * .62f, 5, tileWidth);
            PlaceProp(root.transform, "Command chair", art.CommandChair, Foot(layout.Objective), mapping.CellHeight * .77f, 5, tileWidth * 1.2f);
            foreach (var cell in layout.Cover)
                PlaceProp(root.transform, "Barricade", art.Barricade, Foot(cell), mapping.CellHeight * .42f, 7, tileWidth);
            if (authoredSite != null)
            {
                for (int i = 0; i < authoredSite.Decorations.Length; i++)
                {
                    var prop = authoredSite.Decorations[i];
                    var sprite = PlaceDecoration(root.transform, prop, mapping);
                    foreach (var container in site.Containers)
                    {
                        if (!authoredSite.TryGetContainerDecoration(container.Id, out int index) || index != i) continue;
                        if (!containerFont) containerFont = Font.CreateDynamicFontFromOSFont("Malgun Gothic", 32);
                        var label = new GameObject("Opened container " + container.Id);
                        label.transform.SetParent(root.transform, false);
                        label.transform.localPosition = new Vector3(prop.Foot.x * mapping.CellWidth,
                            prop.Foot.y * mapping.CellHeight + prop.Height * Mathf.Min(mapping.CellWidth, mapping.CellHeight) + personHeight * .12f, -.02f);
                        var text = label.AddComponent<TextMesh>();
                        text.font = containerFont;
                        text.text = "열림";
                        text.fontSize = 32;
                        text.characterSize = personHeight * .055f;
                        text.anchor = TextAnchor.LowerCenter;
                        text.color = new Color(.75f, 1f, .7f);
                        var renderer = label.GetComponent<MeshRenderer>();
                        renderer.sharedMaterial = containerFont.material;
                        renderer.sortingOrder = 9;
                        label.SetActive(false);
                        containers.Add(new ContainerFigure { Id = container.Id, Sprite = sprite, OpenLabel = label });
                    }
                }
            }

        }

        private SpriteRenderer PlaceDecoration(Transform parent, FortressSiteSO.Decoration prop, GridCoordinates mapping)
        {
            var sprite = prop.Sprite;
            var pixels = prop.VisiblePixels;
            float worldPerPixel = prop.Height * Mathf.Min(mapping.CellWidth, mapping.CellHeight) / pixels.height;
            var footPixel = new Vector2(pixels.center.x, pixels.yMin);
            var centerPixel = sprite.pivot + (Vector2)sprite.bounds.center * sprite.pixelsPerUnit;
            var center = Vector2.Scale(prop.Foot, new Vector2(mapping.CellWidth, mapping.CellHeight)) +
                (centerPixel - footPixel) * worldPerPixel;
            var worldSize = sprite.bounds.size * (sprite.pixelsPerUnit * worldPerPixel);
            return terrain.MakeSprite(parent, sprite.name, sprite, new Vector2(center.x / tileWidth, center.y / tileHeight),
                worldSize.x / tileWidth, worldSize.y / tileHeight, 2);
        }

        // bottom is measured in render tiles, dimensions in unscaled world units.
        private SpriteRenderer PlaceProp(Transform parent, string name, Sprite sprite, Vector2 bottom,
            float height, int order, float maxWidth = float.PositiveInfinity)
        {
            var size = sprite.bounds.size;
            float scale = Mathf.Min(height / size.y, maxWidth / size.x);
            float widthTiles = size.x * scale / tileWidth, heightTiles = size.y * scale / tileHeight;
            return terrain.MakeSprite(parent, name, sprite, bottom + Vector2.up * (heightTiles * .5f),
                widthTiles, heightTiles, order);
        }

        private static Vector2 Foot(CellCoord cell) => new(cell.X + .5f, cell.Y * TilesPerFloor);
        private Vector2 ToLocal(Vector2 tiles) => new(tiles.x * tileWidth, tiles.y * tileHeight);
        private void Draw(string id, CellCoord cell, bool down, bool facingLeft, Color color)
        {
            int count = occupants[cell], slot = shown.GetValueOrDefault(cell);
            shown[cell] = slot + 1;
            float spacing = Mathf.Min(.63f, .92f / Mathf.Max(1, count - 1));
            var bottom = ToLocal(Foot(cell) + Vector2.right * ((slot - .5f * (count - 1)) * spacing));
            bottom.y += terrain.WalkingOffset(cell) * tileWidth;
            Vector2 up = down ? Vector2.right : Vector2.up;
            Vector2 right = down ? Vector2.down : Vector2.right;
            if (facingLeft) right = -right;
            characters.Draw(id, bottom + up * (GridActorSymbols.PivotHeight * personHeight), right * personHeight, up * personHeight, color,
                nativeAxisMultiplier: tileWidth / personHeight);
        }
        internal void Refresh(ExpeditionMap campaign, GridWorld world)
        {
            foreach (var container in containers)
            {
                bool opened = campaign.IsContainerOpened(container.Id);
                if (opened == container.Opened) continue;
                container.Opened = opened;
                container.Sprite.color = opened ? new Color(1f, 1f, .83f) : Color.white;
                container.OpenLabel.SetActive(opened);
            }
            occupants.Clear(); shown.Clear(); characters.Begin(world, Matrix4x4.Scale(new Vector3(1, 1, -1)), tileWidth);
            foreach (var guard in campaign.Guards)
                if (!guard.Recruited && !guard.Away) occupants[guard.Cell] = occupants.GetValueOrDefault(guard.Cell) + 1;
            foreach (var troop in campaign.Members)
                if (troop.EntryId != null) occupants[troop.Cell] = occupants.GetValueOrDefault(troop.Cell) + 1;
            foreach (var guard in campaign.Guards)
                if (!guard.Recruited && !guard.Away) Draw(guard.Id, guard.Cell, guard.Down, guard.Facing < 0,
                    guard.Wounded ? new Color(1f, .48f, .39f) : new Color(1f, .75f, .67f));
            foreach (var troop in campaign.Members)
                if (troop.EntryId != null) Draw(troop.Id, troop.Cell, troop.Down, campaign.IsWithdrawing,
                    troop.Wounded ? new Color(1, .71f, .7f) : Color.white);
            characters.End();
        }
        internal void Refresh(BattlefieldView battlefield, GridWorld world)
        {
            occupants.Clear(); shown.Clear(); characters.Begin(world, Matrix4x4.Scale(new Vector3(1, 1, -1)), tileWidth);
            foreach (var member in battlefield.Members)
                if (!member.Withdrawn) occupants[member.Cell] = occupants.GetValueOrDefault(member.Cell) + 1;
            foreach (var member in battlefield.Members)
            {
                if (member.Withdrawn) continue;
                bool withdrawing = battlefield.Phase == FieldBattlePhase.Withdrawing && battlefield.WithdrawSide == member.Side;
                Draw(member.Id, member.Cell, member.Down, withdrawing ? member.Side == 0 : member.Side == 1,
                    member.Side == 0 ? new Color(.73f, 1f, .79f) : new Color(1f, .75f, .67f));
            }
            characters.End();
        }
        internal void RefreshEffects(GridWorld world, string site, float speed, Camera camera)
        {
            characters.Animate();
            shots?.Refresh(world, site, shotMapping, shotOffset, personHeight, speed, camera);
        }
        internal void SuspendEffects() => shots?.Suspend();
        public void Dispose()
        {
            shots?.Dispose(); characters.Dispose();
            foreach (var container in containers) if (container.OpenLabel) UnityEngine.Object.Destroy(container.OpenLabel);
            containers.Clear();
            if (containerFont) UnityEngine.Object.Destroy(containerFont);
        }
    }
}
