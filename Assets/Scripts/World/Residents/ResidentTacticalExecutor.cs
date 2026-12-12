using System;
namespace DungeonStory.World.Residents
{
    public interface IResidentTacticalWork
    {
        void Advance(string actor,double seconds);
        void Pause(string actor);
    }
    internal sealed class ResidentTacticalExecutor : ResidentExecutor
    {
        internal static readonly ResidentTacticalExecutor Instance=new();
        internal static readonly ResidentActivity Activity=new("directed-tactics",Instance,0,Array.Empty<ResidentConsideration>());
        internal override bool YieldsToCommittedWork=>false;
        internal override bool Start(ResidentSystem system,ResidentAgent actor)=>system.TacticalWork!=null && actor.Worker.CanResumeLocalActivity(true);
        internal override bool Step(ResidentSystem system,ResidentAgent actor,double seconds)
        {system.TacticalWork.Advance(actor.Id,seconds);actor.Phase="징집 · 지휘 대기/전술 행동";return true;}
        internal override void Stop(ResidentSystem system,ResidentAgent actor){system.TacticalWork?.Pause(actor.Id);system.Workers.StopActivityMovement(actor.Id);}
        // Only CharacterOrders saves the durable draft/goal. No duplicate activity save.
    }
}
