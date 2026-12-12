using System;
using DungeonStory.World.Combat;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private sealed class WorldTrapControls : ICombatTrapEffects, IBoundaryTrapEffects
        {
            private readonly GridWorld world;
            internal WorldTrapControls(GridWorld world) => this.world = world;
            public bool CanPublishCombat(string tag, string actor, double amount, double directionX, double directionY, out string reason)
            {
                bool known = false;
                if (world.combatReactionDefinitions != null) foreach (var reaction in world.combatReactionDefinitions)
                    if (reaction.Event == CombatEventKind.Impact && reaction.EventTag == tag) { known = true; break; }
                bool valid = known && world.combatReactionWorld.IsAvailable(actor) && double.IsFinite(amount) && amount >= 0 && double.IsFinite(directionX) && double.IsFinite(directionY);
                reason = valid ? null : "함정 전투 반응 또는 대상이 연결되지 않았습니다."; return valid;
            }
            public bool TryPublishCombat(string tag, string actor, double amount, double directionX, double directionY)
            {
                if (!CanPublishCombat(tag, actor, amount, directionX, directionY, out _)) return false;
                world.combatReactions.Publish(new CombatEvent(CombatEventKind.Impact, tag, null, actor, amount, directionX, directionY)); return true;
            }
            public bool CanOpenBoundary(BoundaryCoord edge, bool open, out string reason)
            {
                reason = "개폐할 경계가 없거나 개구가 막혔습니다.";
                if (!world.Grid.ContainsBoundary(edge)) return false;
                var boundary = world.Grid.GetBoundary(edge);
                if(boundary.CanOpen && (boundary.Kind==BoundaryKind.OpenDoor)==open){reason=null;return true;}
                if (!boundary.CanOpen || !open && world.BoundaryIntersectsBody(edge)) return false;
                if (!world.Grid.CanChangeBoundaries(new[] { new BoundaryEdit(edge, boundary.WithDoorOpen(open)) }, out _)) return false;
                reason = null; return true;
            }
            public bool TryOpenBoundary(BoundaryCoord edge, bool open)
            {
                if(!CanOpenBoundary(edge,open,out _))return false;
                var boundary=world.Grid.GetBoundary(edge);
                return (boundary.Kind==BoundaryKind.OpenDoor)==open || world.TryChangeBoundary(edge,boundary.WithDoorOpen(open),out _,out _);
            }
        }
    }
}
