using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
using DungeonStory.World.Simulation;

namespace DungeonStory.World.Residents
{
    public sealed partial class ResidentSystem
    {
        public event Action<string> BreakdownStarted;
        private readonly List<ResidentBreakdownDefinition> eligibleBreakdowns = new();
#if DUNGEONSTORY_GRID_RENDERED_QA
        private static readonly Unity.Profiling.ProfilerMarker BreakdownSelectionProfile = new("ResidentSystem.BreakdownSelection");
#endif
        internal double BreakdownUseMultiplier(ResidentAgent actor) => actor.Mood.Episode is { } episode && actor.Activity==episode.Definition.Recovery ? episode.Definition.UseMultiplier:1;
        internal bool IsBreakdownImmobile(ResidentAgent actor)=>actor.Mood.Episode?.Immobile==true;
        internal bool EpisodeAllowsService(ResidentAgent actor,ServiceLocation location)
        {
            var episode=actor.Mood.Episode;
            if(episode==null)return true;
            if(episode.Kind==ResidentBreakdownKind.HypervigilantSleep && episode.Phase>0 && Stimulated(actor,location.Cell,episode.Definition))return false;
            if(episode.Kind==ResidentBreakdownKind.ContaminationAvoidance && BreakdownWorld?.PollutionAt(location.Cell)>0)return false;
            return episode.Target==null || episode.Kind!=ResidentBreakdownKind.BedFixation && episode.Kind!=ResidentBreakdownKind.ToiletFixation || episode.Target==location.Id;
        }
        private bool Stimulated(ResidentAgent actor,CellCoord cell,ResidentBreakdownDefinition definition)
        {
            // Stimulation currently means actual nearby residents. There is no acoustic field producer.
            int count=0;
            foreach(var other in order)
                if(other!=actor && Math.Abs(other.Worker.Cell.X-cell.X)+Math.Abs(other.Worker.Cell.Y-cell.Y)<=definition.CrowdRadius && ++count>=definition.CrowdCount)return true;
            return false;
        }
        private bool Quiet(ResidentAgent actor,CellCoord cell,ResidentBreakdownDefinition definition)=>!IsDangerous(cell) &&
            (BreakdownWorld?.PollutionAt(cell)??0)<=0 && !Stimulated(actor,cell,definition);
        private bool HasVenue(ResidentBreakdownDefinition definition,out ServiceLocation location,bool requireUsable=false)
        {
            location=default;
            if(definition.Recovery.Executor is not ResidentFacilityUseExecutor facility)return false;
            foreach(var candidate in GetServiceLocations(facility.Request.FacilityTag).ordered)
                if(!requireUsable || Services.TryOffer(candidate.Id,facility.Request,out _)){location=candidate;return true;}
            return false;
        }
        private bool CanOfferBreakdown(ResidentAgent actor,ResidentBreakdownDefinition definition)
        {
            switch(definition.Kind)
            {
                case ResidentBreakdownKind.AccidentWithdrawal:return false; // Only the committing accident can select this follow-up.
                case ResidentBreakdownKind.MealProtest:return GetServiceLocations(null).ordered.Exists(location=>Services.IsDiningLocation(location.Id));
                case ResidentBreakdownKind.BedFixation:case ResidentBreakdownKind.ToiletFixation:return HasVenue(definition,out _);
                case ResidentBreakdownKind.HypervigilantSleep:return Stimulated(actor,actor.Worker.Cell,definition) && HasVenue(definition,out _);
                case ResidentBreakdownKind.CleaningFixation:
                    return BreakdownWorld!=null && Workers.TryFindActivityPosition(actor.Id,c=>BreakdownWorld.PollutionAt(c)>=definition.CleanMassPerItem,out _);
                case ResidentBreakdownKind.ContaminationAvoidance:
                    return BreakdownWorld!=null && Workers.TryFindActivityPosition(actor.Id,c=>BreakdownWorld.PollutionAt(c)>0,out _);
                case ResidentBreakdownKind.WaterSourceAttachment:
                    return BreakdownWorld!=null && Workers.TryFindActivityPosition(actor.Id,c=>BreakdownWorld.IsWaterBank(c,true),out _);
                case ResidentBreakdownKind.WaterSearchPanic:
                    return BreakdownWorld!=null && Workers.TryFindActivityPosition(actor.Id,c=>BreakdownWorld.IsWaterBank(c,false) && !BreakdownWorld.IsWaterBank(c,true),out _);
                case ResidentBreakdownKind.SeekComfort:return FindComforter(actor)!=null;
                default:return true;
            }
        }
        private void AdvanceBreakdown(ResidentAgent actor,double seconds)
        {
            var cause=actor.Mood.Fixation;
            if(cause==null || cause.Episodes.Length==0)return;
            var episode=actor.Mood.Episode;
            if(episode==null)
            {
                if(actor.Activity?.SurvivalCare==true)
                {
                    if(!actor.CanAct(actor.Activity.Executor) || !actor.Activity.Executor.Step(this,actor,seconds))EndActivity(actor);
                    return;
                }
                if(actor.Retry>0)return;
                // Interrupt ordinary work promptly. Choosing a new episode is AI
                // planning and shares the existing rotating decision/search budget.
                if(actor.Activity!=null || actor.Worker.HasAssignedWork)
                {
                    // A delivery is not yet in an activity-ready stage. Cancel its
                    // assignment first; the workforce preserves its physical cargo.
                    if(!Workers.InterruptForRoutine(actor.Id))return;
                    EndActivity(actor);
                }
                actor.Phase="붕괴 대응 결정 대기";
                return;
            }
            if(episode.Completed)return;
            var d=episode.Definition;
            if(actor.Activity!=null)
            {
                // A real urgent survival action may temporarily take over an episode.
                bool interrupted=actor.Activity!=d.Recovery && actor.Activity!=d.Aftercare;
                if(!actor.CanAct(actor.Activity.Executor) || !actor.Activity.Executor.Step(this,actor,seconds))EndActivity(actor);
                if(interrupted)return;
                if(episode.Kind==ResidentBreakdownKind.HypervigilantSleep &&
                    (actor.UsingFacility || actor.PrimitiveCare?.Arrived==true) &&
                    (actor.PrimitiveCare?.Elapsed??actor.Elapsed)>=d.Check && Stimulated(actor,actor.Worker.Cell,d))
                { EndActivity(actor); episode.Target=null; episode.Cell=null; episode.Next(1); }
                return; // The elapsed time was spent on that activity, including its final step.
            }
            // Failed selection uses the routine's existing retry clock. Active actions above still
            // move, consume and advance every world step; the durable episode intent is unchanged.
            if(actor.Retry>0)return;
            AdvanceBreakdownEpisode(actor,episode,seconds);
        }
        private void TryStartBreakdownEpisode(ResidentAgent actor)
        {
            var cause=actor.Mood.Fixation;
            if(cause==null || cause.Episodes.Length==0 || actor.Mood.Episode!=null || actor.Retry>0 ||
                actor.Activity?.SurvivalCare==true ||
                !Workers.InterruptForRoutine(actor.Id))return;
            EndActivity(actor);
            if(!actor.Worker.CanApproachActivity(true))return;
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var selectionProfile = BreakdownSelectionProfile.Auto();
#endif
            eligibleBreakdowns.Clear();
            double total=0;
            foreach(var definition in cause.Episodes)
                if(CanOfferBreakdown(actor,definition)){eligibleBreakdowns.Add(definition);total+=definition.Weight;}
            if(total<=0){actor.Phase="붕괴 대응에 필요한 물자·장소·도움 대기";actor.Retry=1;return;}
            double ticket=SimulationRandom.NextUnit(ref breakdownRandom)*total;
            ResidentBreakdownEpisode episode=null;
            foreach(var definition in eligibleBreakdowns)
                if((ticket-=definition.Weight)<=0)
                { episode=actor.Mood.Episode=new ResidentBreakdownEpisode(definition);break; }
            if(episode==null)return;
            RecordCharacterExperience(actor.Id,episode.Definition.Label+" 시작",actor.Worker.Cell);
            BreakdownStarted?.Invoke(actor.Id);
        }
        private void AdvanceBreakdownEpisode(ResidentAgent actor,ResidentBreakdownEpisode episode,double seconds)
        {
            var d=episode.Definition;
            switch(episode.Kind)
            {
                case ResidentBreakdownKind.FoodBinge:case ResidentBreakdownKind.CompulsiveWash:
                    RecoverOrComplete(actor,episode);break;
                case ResidentBreakdownKind.FoodSecurityFixation:AdvanceFoodSecurity(actor,episode,seconds);break;
                case ResidentBreakdownKind.MealProtest:AdvanceProtest(actor,episode,seconds);break;
                case ResidentBreakdownKind.ImpulsiveDrink:RecoverOrComplete(actor,episode);break;
                case ResidentBreakdownKind.WaterSourceAttachment:AdvanceWaterAttachment(actor,episode,seconds);break;
                case ResidentBreakdownKind.WaterSearchPanic:AdvanceWaterSearch(actor,episode,seconds);break;
                case ResidentBreakdownKind.ExhaustionCollapse:
                    actor.Phase="탈진해 쓰러짐"; Workers.StopActivityMovement(actor.Id);
                    actor.Needs.Relieve(d.Need,.2*seconds/d.Action);
                    if(Recovered(actor,d))CompleteBreakdown(actor,episode);break;
                case ResidentBreakdownKind.BedFixation:case ResidentBreakdownKind.ToiletFixation:
                    AdvanceVenueFixation(actor,episode,seconds);break;
                case ResidentBreakdownKind.HypervigilantSleep:
                    if(!Recovered(actor,d))
                    {
                        if(episode.Phase==1)
                        {
                            if(!FindEpisodeQuiet(actor,episode) || MoveEpisode(actor,episode,seconds)!=MovementResult.Arrived)break;
                            episode.Next(2);break;
                        }
                        StartEpisodeRecovery(actor,episode);break;
                    }
                    if(Stimulated(actor,actor.Worker.Cell,d)){episode.Elapsed=0;actor.Phase="주변 군중 때문에 잠들지 못함";FindEpisodeQuiet(actor,episode);MoveEpisode(actor,episode,seconds);break;}
                    actor.Phase="주변 사람이 적은 곳에서 수면 안정";if(episode.Wait(seconds,d.Settle))CompleteBreakdown(actor,episode);break;
                case ResidentBreakdownKind.ReliefPanic:AdvanceAccident(actor,episode,seconds);break;
                case ResidentBreakdownKind.AccidentWithdrawal:case ResidentBreakdownKind.SocialWithdrawal:
                    AdvanceWithdrawal(actor,episode,seconds);break;
                case ResidentBreakdownKind.ContaminationAvoidance:AdvanceAvoidance(actor,episode,seconds);break;
                case ResidentBreakdownKind.CleaningFixation:AdvanceCleaning(actor,episode,seconds);break;
                case ResidentBreakdownKind.LeisureFixation:
                    if(!Recovered(actor,d)){StartEpisodeRecovery(actor,episode);break;}
                    actor.Phase="놀이 뒤 진정 중";if(episode.Wait(seconds,d.Settle))CompleteBreakdown(actor,episode);break;
                case ResidentBreakdownKind.SeekComfort:AdvanceComfort(actor,episode,seconds);break;
            }
        }
        private static bool Recovered(ResidentAgent actor,ResidentBreakdownDefinition definition) =>
            definition.Recovery.Executor is ResidentFacilityUseExecutor use && use.Hygiene != HygieneUse.None && actor.Needs.Hygiene.Enabled
                ? HygieneRecovered(actor, use.Hygiene)
                : actor.Needs.SatisfactionFraction(definition.Need)+1e-6>=definition.Target;
        private static bool HygieneRecovered(ResidentAgent actor, HygieneUse use)
        {
            var state = actor.Needs.Hygiene;
            return !state.DirtyHands && (use != HygieneUse.Body || (int)state.Body < (int)BodyCleanliness.Dusty);
        }
        private bool StartEpisodeRecovery(ResidentAgent actor,ResidentBreakdownEpisode episode,bool aftercare=false)
        {
            var activity=aftercare?episode.Definition.Aftercare:episode.Definition.Recovery;
            if(activity==null)return false;
            if(!actor.CanAct(activity.Executor) || !activity.Executor.Start(this,actor))
            { actor.Phase=episode.Definition.Label+": 이용 가능 물자·시설 대기";actor.Retry=1;return false; }
            actor.Retry=0;
            actor.Activity=activity;
            if(episode.Kind==ResidentBreakdownKind.BedFixation || episode.Kind==ResidentBreakdownKind.ToiletFixation)
                episode.Target??=actor.Target;
            return true;
        }
        private void RecoverOrComplete(ResidentAgent actor,ResidentBreakdownEpisode episode)
        {if(Recovered(actor,episode.Definition))CompleteBreakdown(actor,episode);else StartEpisodeRecovery(actor,episode);}
        private MovementResult MoveEpisode(ResidentAgent actor,ResidentBreakdownEpisode episode,double seconds,bool clean=false)
        {
            if(!episode.Cell.HasValue)return MovementResult.Unreachable;
            if(!grid.TryGetCell(episode.Cell.Value,out _))throw new ArgumentException("Breakdown destination outside world.");
            bool moving=actor.Worker.Cell!=episode.Cell.Value;
            MovementResult result;
            if(!clean)result=Workers.TryMoveForActivity(actor.Id,episode.Cell.Value,seconds,true);
            else
            {
                episode.CleanPath??=cell=>(BreakdownWorld?.PollutionAt(cell)??0)<=0;
                result=Workers.TryMoveForActivityAvoiding(actor.Id,episode.Cell.Value,seconds,episode.CleanPath,true);
            }
            // Movement owns this whole simulation step. Timed activity begins on the next call.
            return moving && result==MovementResult.Arrived ? MovementResult.Moving : result;
        }
        private MovementResult ApproachEpisodeFacility(ResidentAgent actor,string target,double seconds,bool seat=false)
        {
            var probe=seat?ApproachService(actor,0):Workers.TryApproachFacilityForActivity(actor.Id,target,0,true);
            if(probe!=MovementResult.Moving)return probe;
            var result=seat?ApproachService(actor,seconds):Workers.TryApproachFacilityForActivity(actor.Id,target,seconds,true);
            return result==MovementResult.Arrived?MovementResult.Moving:result;
        }
        // This buffer belongs only to one synchronous quiet-place search.
        private readonly List<CellCoord> quietSearchResidents = new();
        private static readonly Comparison<CellCoord> CompareResidentX = (a,b)=>a.X.CompareTo(b.X);
        private bool SearchStimulated(CellCoord cell,ResidentBreakdownDefinition definition)
        {
            long left=(long)cell.X-definition.CrowdRadius,right=(long)cell.X+definition.CrowdRadius;
            int low=0,high=quietSearchResidents.Count;
            while(low<high)
            {
                int middle=low+(high-low)/2;
                if(quietSearchResidents[middle].X<left)low=middle+1;else high=middle;
            }
            int count=0;
            for(int i=low;i<quietSearchResidents.Count && quietSearchResidents[i].X<=right;i++)
            {
                var other=quietSearchResidents[i];
                if(Math.Abs((long)other.X-cell.X)+Math.Abs((long)other.Y-cell.Y)<=definition.CrowdRadius && ++count>=definition.CrowdCount)return true;
            }
            return false;
        }
        private bool FindEpisodeQuiet(ResidentAgent actor,ResidentBreakdownEpisode episode,bool clean=false)
        {
            if(episode.Cell is {} old && Quiet(actor,old,episode.Definition))return true;
            quietSearchResidents.Clear();
            foreach(var other in order)if(other!=actor)quietSearchResidents.Add(other.Worker.Cell);
            quietSearchResidents.Sort(CompareResidentX);
            bool Match(CellCoord at)=>!IsDangerous(at) && (BreakdownWorld?.PollutionAt(at)??0)<=0 && !SearchStimulated(at,episode.Definition);
            CellCoord found;
            bool result;
            try
            {
                if(clean){episode.CleanPath??=cell=>(BreakdownWorld?.PollutionAt(cell)??0)<=0; result=Workers.TryFindActivityPositionAvoiding(actor.Id,Match,episode.CleanPath,out found);}
                else result=Workers.TryFindActivityPosition(actor.Id,Match,out found);
            }
            finally {quietSearchResidents.Clear();}
            if(result){episode.Cell=found;episode.Elapsed=0;}else {actor.Phase="주변 사람이 적고 깨끗한 안정 장소·경로 대기";actor.Retry=1;}
            return result;
        }
        private static bool ClearingPreviousCargo(ResidentAgent actor, ResidentBreakdownEpisode episode) =>
            episode is { Kind: ResidentBreakdownKind.FoodSecurityFixation, Completed: false, Phase: <= 2 } &&
            actor.Activity == null && actor.Worker.HasCargo;

        private void AdvanceFoodSecurity(ResidentAgent actor,ResidentBreakdownEpisode e,double seconds)
        {
            var d=e.Definition;
            // The episode has not collected its own food yet. Cargo left by the
            // interrupted job must finish its normal delivery/return first.
            if(ClearingPreviousCargo(actor,e))
            {
                BreakdownWorld?.CancelFood(actor.Id);
                if(actor.Worker.AwaitsDispatch) Workers.TryAssignAvailableWork(actor.Id,FieldWork.Hauling);
                actor.Phase="식량을 확보하기 전 짐 정리";
                actor.Retry=1;return;
            }
            if(e.Phase==0){if(actor.Needs.SatisfactionFraction(d.Need)<.3){StartEpisodeRecovery(actor,e);return;}e.Next(1);}
            if(e.Phase<=2 && actor.Needs.SatisfactionFraction(d.Need)<.3)
            {
                BreakdownWorld?.CancelFood(actor.Id);
                e.Next(1);
                StartEpisodeRecovery(actor,e);
                return;
            }
            if(e.Phase==1)
            {
                if(BreakdownWorld?.TryReserveFood(actor.Id,d.FoodTag,out var cell,out var source)!=true)
                {
                    actor.Phase="곁에 둘 식량 대기";
                    actor.Retry=1;return;
                }
                e.Cell=cell;e.Target=source;e.Next(2);
            }
            if(e.Phase==2)
            {
                // Pickup promises are rebuilt after loading; collected cargo is never recreated.
                if(BreakdownWorld?.TryReserveFood(actor.Id,d.FoodTag,out var sourceCell,out var sourceId)!=true)
                {actor.Phase="확보할 식량 예약 대기";actor.Retry=1;return;}
                e.Cell=sourceCell;e.Target=sourceId;
                actor.Phase="식량 확보하러 이동";
                var move=e.Target!=null?Workers.TryApproachFacilityForActivity(actor.Id,e.Target,seconds,true):MoveEpisode(actor,e,seconds);
                if(move==MovementResult.Moving)return;
                if(move!=MovementResult.Arrived || BreakdownWorld?.TryCollectFood(actor.Id,out var item)!=true)
                {BreakdownWorld?.CancelFood(actor.Id);e.Next(1);actor.Retry=1;return;}
                e.Cargo=item;e.Next(3);return;
            }
            if(e.Phase==3){actor.Phase="확보한 식량을 곁에 둠";if(!e.Wait(seconds,d.Settle))return;e.Next(4);}
            if(e.Phase==4)
            {
                if(BreakdownWorld?.TryDropFood(actor.Id,e.Cargo,actor.Worker.Cell)!=true){actor.Phase="확보 식량 내려놓을 공간 대기";return;}
                e.Cargo=null;e.Next(5);
            }
            RecoverOrComplete(actor,e);
        }
        private void AdvanceProtest(ResidentAgent actor,ResidentBreakdownEpisode e,double seconds)
        {
            if(Recovered(actor,e.Definition)){CompleteBreakdown(actor,e);return;}
            if(e.Phase<2)
            {
                if(e.Target!=null && !GetServiceLocations(null).ordered.Exists(location=>location.Id==e.Target && Services.IsDiningLocation(location.Id)))
                {e.Target=null;e.Cell=null;e.Elapsed=0;}
                if(e.Target==null)
                { foreach(var table in GetServiceLocations(null).ordered)if(Services.IsDiningLocation(table.Id)){e.Target=table.Id;e.Cell=table.Cell;break;} }
                if(e.Target==null){actor.Phase="배식 장소가 사라져 실제 식량을 구함";StartEpisodeRecovery(actor,e);return;}
                actor.Phase="배식 장소에서 음식 요구";
                var move=ApproachEpisodeFacility(actor,e.Target,seconds);
                if(move!=MovementResult.Arrived)return;
                if(!e.Wait(seconds,e.Definition.Settle))return;e.Next(2);
            }
            RecoverOrComplete(actor,e);
        }
        private void AdvanceWaterAttachment(ResidentAgent actor,ResidentBreakdownEpisode e,double seconds)
        {
            // Flow and construction can invalidate a previously usable bank. Keep the
            // water-seeking episode, but do not retain an unusable interaction point.
            if(e.Cell is {} previous && BreakdownWorld?.IsWaterBank(previous,true)!=true)
            {e.Cell=null;e.Elapsed=0;}
            if(e.Cell==null && BreakdownWorld!=null && FindCarePosition(actor,c=>BreakdownWorld.IsWaterBank(c,true),out var bank))e.Cell=bank;
            if(e.Cell==null){actor.Phase="의지할 수원 대기";actor.Retry=1;return;}
            if(!Recovered(actor,e.Definition)){StartEpisodeRecovery(actor,e);return;}
            actor.Phase="수원 곁에서 공급 확인";
            if(MoveEpisode(actor,e,seconds)!=MovementResult.Arrived)return;
            if(BreakdownWorld?.IsWaterBank(e.Cell.Value,true)!=true){e.Elapsed=0;actor.Phase="고갈된 수원 곁에서 물 대기";return;}
            if(e.Wait(seconds,e.Definition.Settle))CompleteBreakdown(actor,e);
        }
        private void AdvanceWaterSearch(ResidentAgent actor,ResidentBreakdownEpisode e,double seconds)
        {
            if(Recovered(actor,e.Definition)){CompleteBreakdown(actor,e);return;}
            if(e.Cell==null)
            {
                CellCoord bank=default;
                bool found=BreakdownWorld!=null && !e.Checked.HasValue && Workers.TryFindActivityPosition(actor.Id,
                    c=>BreakdownWorld.IsWaterBank(c,false) && !BreakdownWorld.IsWaterBank(c,true),out bank);
                if(!found)found=BreakdownWorld!=null && Workers.TryFindActivityPosition(actor.Id,c=>BreakdownWorld.IsWaterBank(c,true),out bank);
                if(!found)
                {actor.Phase="다른 수원·공급 경로 대기";actor.Retry=1;return;}
                e.Cell=bank;e.Elapsed=0;
            }
            actor.Phase="물을 찾아 수원 확인";
            if(MoveEpisode(actor,e,seconds)!=MovementResult.Arrived)return;
            if(BreakdownWorld?.IsWaterBank(e.Cell.Value,true)==true){StartEpisodeRecovery(actor,e);return;}
            if(e.Wait(seconds,e.Definition.Check)){e.Checked=e.Cell;e.Cell=null;e.Elapsed=0;}
        }
        private void AdvanceVenueFixation(ResidentAgent actor,ResidentBreakdownEpisode e,double seconds)
        {
            if(e.Phase==0)
            {
                if(e.Target==null && HasVenue(e.Definition,out var place)){e.Target=place.Id;e.Cell=place.Cell;}
                if(e.Target==null){actor.Phase="집착하는 시설 대기";return;}
                actor.Phase=e.Definition.Label+": 자리 확인";
                if(ApproachEpisodeFacility(actor,e.Target,seconds)!=MovementResult.Arrived || !e.Wait(seconds,e.Definition.Check))return;
                e.Next(1);return;
            }
            if(e.Phase==1)
            {
                if(!Recovered(actor,e.Definition)){StartEpisodeRecovery(actor,e);return;}
                e.Next(2);return;
            }
            if(!e.HoldingSeat || !Services.HoldsSeat(actor.Id))
            {
                if(!Services.TryHoldSeat(e.Target,actor.Id))
                {actor.Phase="집착하는 자리의 빈자리 대기";return;}
                e.HoldingSeat=true;
            }
            actor.Target=e.Target;
            if(ApproachEpisodeFacility(actor,e.Target,seconds,true)!=MovementResult.Arrived)
            {actor.UsingFacility=false;actor.Phase=e.Definition.Label+": 자리로 돌아감";return;}
            actor.UsingFacility=true;actor.Phase=e.Definition.Label+": 자리에 머무름";
            if(e.Wait(seconds,e.Definition.Settle))CompleteBreakdown(actor,e);
        }
        private void AdvanceAccident(ResidentAgent actor,ResidentBreakdownEpisode e,double seconds)
        {
            actor.Phase="배변을 참지 못함";Workers.StopActivityMovement(actor.Id);
            if(!e.HadAccident)
            {
                if(!e.Wait(seconds,e.Definition.Action))return;
                var d=e.Definition;
                if(PrimitiveCare?.TryCompleteAt(actor.Worker.Cell,ResidentPrimitiveCareKind.OutdoorDefecation,null,d.WasteUnits,()=>{
                    actor.Needs.Relieve(d.Need,d.Target);
                    ReportHygieneContact(actor.Id,HygieneContact.Toilet,actor.Worker.Cell);
                    ExpendPrimitiveHygiene(actor,d.Hygiene,.25);
                    e.HadAccident=true;e.Elapsed=0;RecordCharacterExperience(actor.Id,"배변 사고",actor.Worker.Cell);return true;})!=true)
                {actor.Phase="배변 사고 배출 불가";return;}
                if(d.Mood!=null)TryApplyMoodEffect(actor.Id,d.Id,d.Mood,out _);
                foreach(var witness in order)
                    if(witness!=actor && !witness.Worker.Paused && CanWitnessPosition(witness.Worker.Cell,actor.Worker.Cell,d.CrowdRadius,out _))
                    {
                        TryApplyMoodEffect(witness.Id,d.Id+":"+actor.Id,d.WitnessMood,out _);
                        RecordCharacterExperience(witness.Id,"배변 사고를 목격함",witness.Worker.Cell);
                    }
                return;
            }
            if(!e.Wait(seconds,e.Definition.Check))return;
            if(e.Definition.FollowupId==null){CompleteBreakdown(actor,e);return;}
            var follow=Array.Find(actor.Mood.Fixation.Episodes,d=>d.Id==e.Definition.FollowupId)
                ?? throw new InvalidOperationException("Unknown breakdown followup: "+e.Definition.Id+" -> "+e.Definition.FollowupId);
            e.Follow(follow);RecordCharacterExperience(actor.Id,follow.Label+" 시작",actor.Worker.Cell);
        }
        private void AdvanceWithdrawal(ResidentAgent actor,ResidentBreakdownEpisode e,double seconds)
        {
            if(e.Phase==0)
            {
                if(!FindEpisodeQuiet(actor,e) || MoveEpisode(actor,e,seconds)!=MovementResult.Arrived)return;
                actor.Phase="주변 사람이 적은 곳에서 마음을 추스름";
                actor.Needs.Relieve(e.Definition.Need,e.Definition.Target*seconds/Math.Max(1,e.Definition.Settle));
                if(!e.Wait(seconds,e.Definition.Settle))return;e.Next(1);
            }
            bool needsWash = actor.Needs.Hygiene.Enabled && e.Definition.Aftercare?.Executor is ResidentFacilityUseExecutor aftercare && aftercare.Hygiene != HygieneUse.None
                ? !HygieneRecovered(actor, aftercare.Hygiene)
                : e.Definition.Hygiene>=0 && actor.Needs.SatisfactionFraction(e.Definition.Hygiene)<.3;
            if(needsWash && e.Definition.Aftercare!=null)
            {StartEpisodeRecovery(actor,e,true);return;}
            if(!e.OutcomeRecorded)
            {
                if(e.Definition.Mood!=null)TryApplyMoodEffect(actor.Id,e.Definition.Id,e.Definition.Mood,out _);
                RecordCharacterExperience(actor.Id,"혼자 진정할 시간을 가짐",actor.Worker.Cell);
                e.OutcomeRecorded=true;
            }
            if(actor.Mood.Value<.3){actor.Phase="기분이 안정될 때까지 쉬는 중";return;}
            CompleteBreakdown(actor,e);
        }
        private void AdvanceAvoidance(ResidentAgent actor,ResidentBreakdownEpisode e,double seconds)
        {
            if(e.Phase==0)
            {
                if(!FindEpisodeQuiet(actor,e,true) || MoveEpisode(actor,e,seconds,true)!=MovementResult.Arrived)return;
                actor.Phase="오염을 피해 안정 중";if(!e.Wait(seconds,e.Definition.Settle))return;e.Next(1);
            }
            RecoverOrComplete(actor,e);
        }
        private void AdvanceCleaning(ResidentAgent actor,ResidentBreakdownEpisode e,double seconds)
        {
            if(e.Phase==0)
            {
                if(BreakdownWorld==null){actor.Phase="청소 기능 연결 필요";return;}
                if(e.Cell==null && Workers.TryFindActivityPosition(actor.Id,c=>BreakdownWorld.PollutionAt(c)>=e.Definition.CleanMassPerItem,out var dirty))e.Cell=dirty;
                if(e.Cell==null){e.Next(1);return;}
                actor.Phase="오염을 청소하러 이동";
                if(MoveEpisode(actor,e,seconds)!=MovementResult.Arrived)return;
                actor.Phase="바닥 오염 청소";if(!e.Wait(seconds,e.Definition.Action))return;
                if(!BreakdownWorld.TryClean(actor.Id,e.Cell.Value,e.Definition.CleanupItem,e.Definition.CleanMassPerItem,e.Definition.CleanUnits,out var removed) || removed<=0)
                {e.Cell=null;e.Elapsed=0;return;}
                RecordCharacterExperience(actor.Id,"바닥 오염 청소 완료",actor.Worker.Cell);
                e.Cell=null;e.Elapsed=0;e.Next(1);
            }
            RecoverOrComplete(actor,e);
        }
        private ResidentAgent FindComforter(ResidentAgent actor)
        {
            ResidentAgent best=null;int bestAffinity=0;
            foreach(var other in order)
            {
                int affinity=AffinityBetween(actor.Id,other.Id);
                if(other==actor || affinity<=bestAffinity || other.Mood.Fixation!=null || other.Worker.Paused || other.Responding || other.ReceivingAssistedRest ||
                    other.ComfortingResident!=null && other.ComfortingResident!=actor.Id || !other.Worker.CanYieldForCare || other.Worker.HasCargo)continue;
                best=other;bestAffinity=affinity;
            }
            return best;
        }
        private void AdvanceComfort(ResidentAgent actor,ResidentBreakdownEpisode e,double seconds)
        {
            if(e.Helper==null){e.Cell=null;e.Helper=FindComforter(actor)?.Id;}
            if(e.Helper==null || !agents.TryGetValue(e.Helper,out var helper) || !helper.Worker.CanYieldForCare || helper.Mood.Fixation!=null || helper.Worker.Paused || helper.Responding ||
                helper.ComfortingResident!=null && helper.ComfortingResident!=actor.Id)
            {ReleaseComfort(actor,e);actor.Phase="믿는 동료의 도움 대기";return;}
            var context=new ResidentDecisionContext(helper.Needs,FreeTimeFor(helper),Workers.HasWork);
            foreach(var care in routine.CareActivities)if(care.SurvivalCare && care.NeedsCare(in context))
            {ReleaseComfort(actor,e);actor.Phase="동료의 긴급 자가관리 대기";return;}
            if(helper.ComfortingResident!=actor.Id)
            {
                if(!helper.Worker.CanYieldForCare || !Workers.InterruptForRoutine(helper.Id)){ReleaseComfort(actor,e);return;}
                EndActivity(helper);helper.ComfortingResident=actor.Id;e.ComfortHeld=true;Workers.StopActivityMovement(helper.Id);
            }
            if(e.Cell is {} previous && Math.Abs(previous.X-helper.Worker.Cell.X)+Math.Abs(previous.Y-helper.Worker.Cell.Y)>1)
            {e.Cell=null;e.Elapsed=0;}
            if(!e.Cell.HasValue)
            {
                var helperCell=helper.Worker.Cell;
                if(!Workers.TryFindActivityPosition(actor.Id,c=>Math.Abs(c.X-helperCell.X)+Math.Abs(c.Y-helperCell.Y)<=1,out var meeting))return;
                e.Cell=meeting;
            }
            actor.Phase="동료에게 위로 요청";helper.Phase="동료를 기다리는 중";
            var movement=MoveEpisode(actor,e,seconds);
            if(movement!=MovementResult.Arrived)
            {
                e.Elapsed=0;
                if(movement==MovementResult.Unreachable || movement==MovementResult.Interrupted)e.Cell=null;
                return;
            }
            actor.Phase=helper.Phase="위로의 대화";
            if(!e.Wait(seconds,e.Definition.Settle))return;
            relationships.CompleteSharedActivity(actor.Id,helper.Id,e.Definition.AffinityGain,routine.PartnershipRules,false);
            actor.Needs.Relieve(e.Definition.Need,e.Definition.Target);
            RecordCharacterExperience(helper.Id,"동료를 위로함",helper.Worker.Cell);
            CompleteBreakdown(actor,e);
        }
        private void ReleaseComfort(ResidentAgent actor,ResidentBreakdownEpisode e)
        {
            if(e.Helper!=null && agents.TryGetValue(e.Helper,out var helper) && helper.ComfortingResident==actor.Id)
            {helper.ComfortingResident=null;helper.Retry=0;helper.Phase="Idle";}
            e.Helper=null;e.ComfortHeld=false;e.Cell=null;e.Elapsed=0;
        }
        private void CompleteBreakdown(ResidentAgent actor,ResidentBreakdownEpisode e)
        {
            if(e.Completed)return;
            if(e.Cargo!=null && BreakdownWorld?.TryDropFood(actor.Id,e.Cargo,actor.Worker.Cell)!=true)return;
            e.Cargo=null;BreakdownWorld?.CancelFood(actor.Id);
            if(e.HoldingSeat){Services.EndVisit(e.Target,actor.Id,false);e.HoldingSeat=false;actor.UsingFacility=false;actor.Target=null;}
            ReleaseComfort(actor,e);Workers.StopActivityMovement(actor.Id);
            if(!e.OutcomeRecorded)
            {
                if(e.Definition.Mood!=null)TryApplyMoodEffect(actor.Id,e.Definition.Id,e.Definition.Mood,out _);
                RecordCharacterExperience(actor.Id,e.Definition.Label+" 회복",actor.Worker.Cell);e.OutcomeRecorded=true;
            }
            e.Completed=true;actor.Phase="마음을 추스름";
        }
    }
}
