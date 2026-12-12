using System.Collections.Generic;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Tactics;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        // CharacterOrders owns the user's intention; Construction owns the site,
        // work and output. Existing tactical movement owns the resident's position.
        internal bool AdvanceResidentSiegeRecovery(string actor,double seconds)
        {
            if(!TryReadSiegeRecovery(actor,out var plan))return false;
            bool alreadyThere=workforce.ResidentWork.TryObserveForRoutine(actor,out var worker)&&
                worker.Cell==plan.WorkFace&&worker.TravelFraction==0;
            var movement=tacticalSpace.Move(actor,plan.WorkFace,seconds);
            if(movement==TacticalMoveResult.Moving)return true;
            if(movement!=TacticalMoveResult.Arrived)
            {
                ReleaseSiegeRecovery(actor);tacticalSpace.Stop(actor);
                directedOrders.RejectExecution(actor,SiegeRecoveryOrderSource.Source,"회수 작업 위치에 접근할 수 없습니다.");
                return true;
            }
            if(!alreadyThere)return true;
            if(!AdvanceSiegeRecovery(actor,seconds,out bool complete,out var reason))
            {
                ReleaseSiegeRecovery(actor);tacticalSpace.Stop(actor);
                directedOrders.RejectExecution(actor,SiegeRecoveryOrderSource.Source,reason);
            }
            else if(complete)
            {
                tacticalSpace.Stop(actor);
                directedOrders.Complete(actor,SiegeRecoveryOrderSource.Source);
            }
            return true;
        }
    }

    internal sealed class SiegeRecoveryOrderSource : IDraftedWorkSource
    {
        internal const string Source="siege-recovery";
        private readonly GridWorld world;
        internal SiegeRecoveryOrderSource(GridWorld world)=>this.world=world;
        public string Key=>Source;
        public void CollectOffers(string actor,OrderObject target,List<CharacterOrderOffer> output)
        {
            if(target.Kind!="siege-structure")return;
            var order=new OrderTarget(Source,target.Id);
            Evaluate(actor,order,out var reason);
            output.Add(new CharacterOrderOffer(order,Describe(order),reason));
        }
        public bool Evaluate(string actor,OrderTarget target,out string reason)
        {
            if(target.Source!=Source||string.IsNullOrWhiteSpace(target.Id))
            {reason="회수할 공성 구조물을 선택하세요.";return false;}
            return world.TryPlanSiegeRecovery(actor,target.Id,out _,out reason);
        }
        public bool TryStart(string actor,OrderTarget target,out string reason)=>
            Evaluate(actor,target,out reason)&&world.TryClaimSiegeRecovery(actor,target.Id,out reason);
        public bool IsRunning(string actor,OrderTarget target)=>world.TryReadSiegeRecovery(actor,out _);
        public bool TryCancel(string actor,OrderTarget target,out string reason)
        {world.ReleaseSiegeRecovery(actor);reason=null;return true;}
        public string Describe(OrderTarget target)=>"공성 구조물 회수";
    }
}
