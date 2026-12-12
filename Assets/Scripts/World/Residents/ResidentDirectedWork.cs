using DungeonStory.World.CharacterOrders;

namespace DungeonStory.World.Residents
{
    public sealed partial class ResidentSystem
    {
        internal ICharacterOrderExecution DirectedWork;
        internal IResidentTacticalWork TacticalWork;
        internal bool CanResumeDirectedWork(string id) => agents.TryGetValue(id,out var actor) &&
            actor.Activity==null && actor.Worker.AwaitsDispatch && !actor.Worker.HasCargo;
        internal bool CanTakeDirectedWork(string id, bool starting, out string reason)
        {
            reason=null;
            if(id==null || !agents.TryGetValue(id,out var actor) || expedition.ContainsKey(id))
                reason="본거지에서 작업할 수 있는 주민을 선택하세요.";
            else if(!actor.CanAct(ResidentWorkExecutor.Instance) || actor.Worker.Paused || actor.Responding || actor.ReceivingAssistedRest)
                reason="현재 신체 상태나 다른 필수 임무 때문에 작업할 수 없습니다.";
            else if(actor.ComfortingResident!=null) reason="동료를 위로하는 대화가 끝난 뒤 지시할 수 있습니다.";
            else if(!actor.Mood.AcceptsRoutineCommands()) reason="붕괴 중에는 수동 지시를 수행할 수 없습니다.";
            else if(starting && actor.Activity?.SurvivalCare==true &&
                actor.Activity.NeedsCare(new ResidentDecisionContext(actor.Needs,FreeTimeFor(actor),false)))
                reason="긴급 생존 욕구를 해결한 뒤 지시를 수행합니다.";
            else if(!starting && actor.Worker.HasCargo)reason="들고 있는 물품의 운반을 마친 뒤 지시하세요.";
            return reason==null;
        }
        internal bool PrepareDirectedWork(string id,out string reason)
        {
            if(!CanTakeDirectedWork(id,true,out reason))return false;
            var actor=agents[id];
            if(actor.Worker.HasCargo || !actor.Worker.CanYieldForCare || !Workers.InterruptForRoutine(id))
            {reason="현재 작업을 안전하게 인계할 수 없습니다.";return false;}
            EndActivity(actor);actor.Retry=0;return true;
        }
        internal void EndDirectedWork(string id)
        {
            if(!agents.TryGetValue(id,out var actor))return;
            if(actor.Activity?.SurvivalCare==true && actor.Activity.NeedsCare(new ResidentDecisionContext(actor.Needs,FreeTimeFor(actor),false)))return;
            EndActivity(actor);Workers.InterruptForRoutine(id);actor.Retry=0;
        }
        internal bool CanDraftResident(string id,out string reason)
        {
            if(id==null || !agents.TryGetValue(id,out var actor) || expedition.ContainsKey(id) || !actor.CanAct(ResidentTacticalExecutor.Instance) || actor.Worker.Paused)
            {reason="현재 신체·위치·성장 상태로는 징집할 수 없습니다.";return false;}
            if(actor.ComfortingResident!=null){reason="동료를 위로하는 대화가 끝난 뒤 징집할 수 있습니다.";return false;}
            if(!actor.Mood.AcceptsRoutineCommands()){reason="붕괴 중에는 징집 지시를 수행할 수 없습니다.";return false;}
            reason=null;return true;
        }
        internal bool PrepareDraftResident(string id,out string reason)
        {
            if(!CanDraftResident(id,out reason))return false;
            var actor=agents[id];
            // Drafting owns the resident's time, but an idle draft can prepare its actual outfit.
            // A live explicit tactical order retains priority and uses the normal tactical executor.
            if (DirectedWork?.IsDraftIdle(id) == true)
            {
                if (actor.Activity?.Executor is ResidentEquipmentExecutor) return true;
                if (EquipmentWork?.HasOrder(id) == true)
                {
                    if (Workers is not IResidentManualControl preparation)
                    { reason = "이 월드는 징집 장비 준비의 안전한 인계를 지원하지 않습니다."; return false; }
                    if (!preparation.TryPrepareControl(id, out reason)) return false;
                    EndActivity(actor);
                    return BeginDirectedEquipment(id, out reason);
                }
            }
            if(actor.Activity?.Executor is ResidentTacticalExecutor)return true;
            if(Workers is not IResidentManualControl control || !control.TryPrepareControl(id,out reason))return false;
            EndActivity(actor);
            if(!ResidentTacticalExecutor.Instance.Start(this,actor)){reason="징집 후 이동 제어를 시작할 수 없습니다.";return false;}
            actor.Activity=ResidentTacticalExecutor.Activity;actor.Retry=0;reason=null;return true;
        }
        internal void EndDraftResident(string id)
        {
            if(!agents.TryGetValue(id,out var actor))return;
            if(actor.Activity?.Executor is ResidentTacticalExecutor or ResidentEquipmentExecutor){EndActivity(actor);Workers.InterruptForRoutine(id);actor.Retry=0;}
        }
        internal bool CanBeginDirectedStation(string id,string kind,string station,out string reason)
        {
            if(id==null || !agents.TryGetValue(id,out var actor) || actor.WorkPolicy.Priority(kind)==0 ||
                !TryGetStationOptions(kind,out var options) || StationWork is not IResidentTargetedStationWork target)
            {reason="이 주민에게 허용된 업무가 아닙니다.";return false;}
            if(!target.CanClaimSpecifiedStation(id,kind,station,
                s=>Workers.TryPlanActivityFacility(id,s,out _,requireSameRoom:options.SameRoom)))
            {reason="처리할 주문·재료·전력·접근 경로를 확인하세요. 다른 주민이 맡은 시설은 선점할 수 없습니다.";return false;}
            reason=null;return true;
        }
        internal bool BeginDirectedStation(string id,string kind,string station,out string reason)
        {
            if(!agents.TryGetValue(id,out var actor) || actor.WorkPolicy.Priority(kind)==0 ||
                !TryGetStationOptions(kind,out var options) || StationWork is not IResidentTargetedStationWork target)
            {reason="이 주민에게 허용된 업무가 아닙니다.";return false;}
            if(!target.TryClaimSpecifiedStation(id,kind,station,
                s=>Workers.TryPlanActivityFacility(id,s,out _,requireSameRoom:options.SameRoom)))
            {reason="다른 주민의 선점, 재료, 전력 또는 경로 때문에 일감을 맡을 수 없습니다.";return false;}
            if (!StartClaimedStation(actor, kind, options)) { reason="작업 위치로 이동할 수 없습니다."; return false; }
            actor.Retry=0;reason=null;return true;
        }
        internal bool TryCaptureStationWork(string id, string kind, string station, out string identity)
        {
            identity = null;
            if (StationWork is not IResidentResumableStationWork source || !source.TryCaptureWork(id, out var token) ||
                token.Kind != kind || token.Station != station) return false;
            identity = token.Work; return true;
        }
        internal bool HasResumableStationWork(string id, string kind, string station, string identity) =>
            !string.IsNullOrEmpty(identity) && agents.ContainsKey(id) && StationWork is IResidentResumableStationWork source &&
            source.HasWork(id, new ResidentStationWorkToken(kind, station, identity));
        internal bool BeginResumedStation(string id, string kind, string station, string identity, out string reason)
        {
            if (string.IsNullOrEmpty(identity) || !agents.TryGetValue(id, out var actor) || actor.WorkPolicy.Priority(kind) == 0 ||
                !TryGetStationOptions(kind, out var options))
            { reason = "이 주민에게 허용된 복귀 업무가 아닙니다."; return false; }
            if (!actor.WorkResumption.TryResumeExact(StationWork, id, new ResidentStationWorkToken(kind, station, identity),
                target => Workers.TryPlanActivityFacility(id, target, out _, requireSameRoom: options.SameRoom)))
            { reason = "이어 할 작업이 아직 준비되지 않았습니다."; return false; }
            bool started = StartClaimedStation(actor, kind, options);
            reason = started ? null : "작업 위치로 이동할 수 없습니다.";
            return started;
        }
        internal bool BeginDirectedEquipment(string id,out string reason)
        {
            if(agents.TryGetValue(id,out var actor))
                foreach(var activity in routine.Activities)
                    if(activity.Executor is ResidentEquipmentExecutor && actor.CanAct(activity.Executor) && activity.Executor.Start(this,actor))
                    {actor.Activity=activity;actor.Retry=0;reason=null;return true;}
            reason="장비 착용 행동이 없거나 수행할 수 없습니다.";return false;
        }
        internal bool IsExecutingEquipmentWork(string id)=>agents.TryGetValue(id,out var actor) && actor.Activity?.Executor is ResidentEquipmentExecutor;
    }
}
