using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Plates exist only while the existing owners report an active meal.
    internal sealed class TableMealView : IDisposable
    {
        internal const float PlateDepth = .138f, UtensilDepth = .1385f;
        private const float DisplayDepth = .1375f;
        private sealed class Place
        {
            internal string Actor, Table;
            internal int Slot;
            internal bool Seen, Eating, Present;
            internal float Progress;
            internal Vector2 Dish, Seat;
            internal float Facing;
        }
        private readonly Dictionary<string, Place> places = new(StringComparer.Ordinal);
        private readonly List<string> retired = new();
        private readonly HashSet<string> servingItems = new(StringComparer.Ordinal);
        private readonly ItemSpriteBatch batch;
        private readonly WorldPropArtSO propArt;
        private GridWorld owner;
        private double lastTime = -1;
        private long shopRevision = -1, layoutRevision = -1, topologyRevision = -1, stockRevision = -1;
        private Matrix4x4 mapping;
        internal TableMealView(Transform parent)
        {
            propArt = WorldPropArtSO.Load();
            batch = new ItemSpriteBatch(parent, "Dining plates");
        }
        internal bool TrySeat(string actor, out Vector2 seat)
        {
            if (actor != null && places.TryGetValue(actor, out var p) && p.Seen && p.Present) { seat = p.Seat; return true; }
            seat = default; return false;
        }
        internal bool TryMeal(string actor, out Vector2 seat, out Vector2 dish, out int facing, out ShopPhase phase, out float progress)
        {
            if (actor != null && places.TryGetValue(actor,out var p) && p.Seen && p.Present)
            { seat=p.Seat;dish=p.Dish;facing=(int)p.Facing;phase=p.Eating?ShopPhase.Eating:ShopPhase.AwaitingMeal;progress=p.Progress;return true; }
            seat=dish=default;facing=1;phase=default;progress=0;return false;
        }
        internal void Show(bool show) => batch.SetVisible(show);
        internal void Refresh(GridWorld world, FacilitySpriteView art, Matrix4x4 transform, WorldSiteArtSO siteArt, float aspect)
        {
            double now = world.Facilities.SimulatedSeconds;
            bool reset = !ReferenceEquals(owner, world) || now < lastTime;
            if (reset) { places.Clear(); owner = world; lastTime = -1; }
            if (!reset && lastTime == now && shopRevision == world.Shops.Revision && layoutRevision == world.Facilities.LayoutRevision && stockRevision == world.Facilities.StockAndSeatingRevision && topologyRevision == world.Grid.Revision && mapping == transform) return;
            lastTime = now; shopRevision = world.Shops.Revision; layoutRevision = world.Facilities.LayoutRevision; mapping = transform;
            topologyRevision = world.Grid.Revision;
            stockRevision = world.Facilities.StockAndSeatingRevision;
            foreach (var p in places.Values) p.Seen = false;
            foreach (var customer in world.Shops.Customers)
                Observe(customer.CharacterId, customer.DiningSeatOwner, customer.TableId, customer.Phase, customer.Progress, customer.Cell, customer.Cell == customer.NextCell);
            foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
            {
                if (!world.Residents.TryRead(worker.Id,out var resident)) continue;
                if (world.Shops.TryReadResidentMeal(worker.Id, out var table, out var phase, out float progress))
                    Observe(worker.Id, worker.Id, table, phase, progress, worker.Cell, !worker.NextCell.HasValue || worker.Cell == worker.NextCell.Value);
                else if (resident.EatingStockedMeal)
                    Observe(worker.Id,worker.Id,resident.TargetId,ShopPhase.Eating,(float)resident.StockedMealProgress, worker.Cell, !worker.NextCell.HasValue || worker.Cell == worker.NextCell.Value);
            }
            retired.Clear();
            foreach (var pair in places)
                if (!pair.Value.Seen) retired.Add(pair.Key);
            foreach (var key in retired) places.Remove(key);
            batch.Begin();
            foreach (var node in world.Facilities.Snapshots)
            {
                if (node.Ruined) continue;
                if (node.Definition.BuffetTarget > 0 && art.Contains(node.Definition.Id))
                {
                    int ready = 0;
                    servingItems.Clear();
                    foreach (var menu in world.Shops.Menus(node.Id))
                        if (servingItems.Add(menu.Item) && world.Shops.TryReadBuffetPlan(node.Id, menu.Id, out var plan)) ready += plan.Ready;
                    var serving = propArt.Read(WorldPropKind.DishFull);
                    float width = art.AttachmentWidth(node);
                    int capacity = Math.Max(1, (int)(width / (serving.rect.width * propArt.PixelSize)));
                    int drawn = 0;
                    for (int i = capacity - 1; i >= 0 && drawn < ready; i--)
                    {
                        float x = capacity == 1 ? 0 : (i / (float)(capacity - 1) - .5f) * (width - serving.rect.width * propArt.PixelSize);
                        var contact = art.AttachmentCenter(node) + new Vector2(x, 0);
                        bool occupied = false;
                        foreach (var place in places.Values)
                            if (place.Table == node.Id && place.Eating && place.Present &&
                                Mathf.Abs(place.Dish.x - contact.x) < serving.rect.width * propArt.PixelSize)
                            { occupied = true; break; }
                        if (occupied) continue;
                        batch.Add(serving, propArt.SurfaceAnchor(serving, contact), propArt.PixelSize, DisplayDepth, Color.white, mapping);
                        drawn++;
                    }
                }
                if (!node.Definition.HasDiningService || !art.TryReadSeating(node, out var seatArt, out float pixel)) continue;
                for (int slot = 0; slot < node.Definition.Seats; slot++)
                {
                    if (!node.TryReadSeatPosition(slot, out var cell, out float offset)) continue;
                    float x = cell.X + .5f + offset;
                    var foot = new Vector2(x, cell.Y + DungeonTerrainView.WalkingOffset(world.Grid, siteArt, x, cell.Y) * aspect);
                    batch.Add(seatArt, foot, pixel, .129f, new Color32(255,255,255,255), mapping);
                }
            }
            foreach (var p in places.Values)
            {
                if (!p.Eating || !p.Present) continue;
                float progress = Mathf.Clamp01(p.Progress);
                var kind = progress < .34f ? WorldPropKind.DishFull :
                    progress < .67f ? WorldPropKind.DishHalf : WorldPropKind.DishLow;
                var sprite = propArt.Read(kind);
                batch.Add(sprite, propArt.SurfaceAnchor(sprite, p.Dish), propArt.PixelSize, PlateDepth, Color.white, mapping);
            }
            batch.End();

            void Observe(string actor, string seatOwner, string table, ShopPhase phase, float progress, CellCoord actorCell, bool stationary)
            {
                if (phase != ShopPhase.Eating && phase != ShopPhase.AwaitingMeal) return;
                if (!world.Facilities.TryGetServiceSnapshot(table, out var node) || node.Ruined) return;
                int slot=0;
                for (;slot<node.Definition.Seats;slot++) if(node.SeatHolder(slot)==seatOwner) break;
                if(slot>=node.Definition.Seats) return;
                if (!places.TryGetValue(actor, out var p) || p.Table != table)
                    places[actor] = p = new Place { Actor=actor, Table=table, Slot=slot };
                p.Slot=slot;p.Seen=true; p.Eating=phase==ShopPhase.Eating; p.Progress=progress;
                Vector2 center = art.Contains(node.Definition.Id) ? art.AttachmentCenter(node) : new Vector2(node.Cell.X+.5f,node.Cell.Y+.75f);
                var shape=node.Definition.ShapeAt(node.Rotation);int minX=0,maxX=0;
                for(int s=0;s<shape.Count;s++){int x=shape.GetOffset(s).X;minX=Math.Min(minX,x);maxX=Math.Max(maxX,x);}
                float width=art.Contains(node.Definition.Id)?art.AttachmentWidth(node):maxX-minX+1;
                int seats=Math.Max(1,node.Definition.Seats);
                float offset=(p.Slot+.5f)/seats-.5f;
                p.Dish = center + new Vector2(offset*width, 0);
                if(!node.TryReadSeatPosition(slot,out var seatCell,out float seatOffset))
                    throw new InvalidOperationException("Missing seat position for "+table+":"+slot);
                p.Present = stationary && actorCell == seatCell;
                float seatX=seatCell.X+.5f+seatOffset;
                p.Facing=offset>0?-1:1;
                p.Seat = new Vector2(seatX,seatCell.Y+GridActorSymbols.StandingHeight+
                    DungeonTerrainView.WalkingOffset(world.Grid,siteArt,seatX,seatCell.Y)*aspect);
            }
        }
        public void Dispose() => batch.Dispose();
    }
}
