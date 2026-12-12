using System;
using System.Collections.Generic;

namespace DungeonStory.World.CharacterOrders
{
    public readonly struct OrderObject
    {
        public string Kind { get; }
        public string Id { get; }
        public OrderObject(string kind, string id) { Kind = kind; Id = id; }
    }
    public readonly struct OrderTarget : IEquatable<OrderTarget>
    {
        public string Source { get; }
        public string Id { get; }
        public string Detail { get; }
        public OrderTarget(string source, string id, string detail = null) { Source = source; Id = id; Detail = detail; }
        public bool Equals(OrderTarget other) => Source == other.Source && Id == other.Id && Detail == other.Detail;
        public override bool Equals(object obj) => obj is OrderTarget other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Source, Id, Detail);
    }
    public readonly struct CharacterOrderOffer
    {
        public OrderTarget Target { get; }
        public string Label { get; }
        public string Reason { get; }
        public bool Allowed => Reason == null;
        public CharacterOrderOffer(OrderTarget target, string label, string reason = null) { Target = target; Label = label; Reason = reason; }
    }
    public enum DirectedOrderState { Pending, Active, Suspended, Failed }
    public readonly struct DirectedOrderView
    {
        public long Id { get; }
        public string Actor { get; }
        public string Label { get; }
        public string Reason { get; }
        public DirectedOrderState State { get; }
        public bool CanCancel { get; }
        internal DirectedOrderView(long id,string actor,string label,string reason,DirectedOrderState state,bool canCancel=true)
        { Id=id; Actor=actor; Label=label; Reason=reason; State=state; CanCancel=canCancel; }
    }
    public interface ICharacterOrderCommands
    {
        bool TryIssue(string actor, OrderTarget target, out string reason);
        bool TryCancel(string actor, out string reason);
        bool TrySetDrafted(string actor,bool drafted,out string reason);
    }
    public interface ICharacterOrderQuery
    {
        long Revision { get; }
        bool IsDrafted(string actor);
        void CollectOffers(string actor, OrderObject target, List<CharacterOrderOffer> output);
        bool TryRead(string actor, out DirectedOrderView order);
    }
    public interface ICharacterOrderExecution
    {
        bool HasOrder(string actor);
        bool BlocksRoutine(string actor);
        bool IsDrafted(string actor);
        bool IsDraftIdle(string actor);
        void Advance(string actor);
    }
    // Composition connects these requests to the actual resident/activity owner.
    public interface IOrderActorControl
    {
        bool Exists(string actor);
        bool CanIssue(string actor, out string reason);
        bool CanStart(string actor, out string reason);
        bool CanResume(string actor);
        bool TryPrepare(string actor, out string reason);
        void Finish(string actor);
        void Record(string actor, string detail);
    }
    public interface IOrderWorkSource
    {
        string Key { get; }
        void CollectOffers(string actor, OrderObject target, List<CharacterOrderOffer> output);
        bool Evaluate(string actor, OrderTarget target, out string reason);
        bool TryStart(string actor, OrderTarget target, out string reason);
        bool IsRunning(string actor, OrderTarget target);
        bool TryCancel(string actor, OrderTarget target, out string reason);
        string Describe(OrderTarget target);
    }
    // Actual control capability: carried supplies may remain in the existing bag.
    public interface IOrderDraftControl
    {
        bool CanDraft(string actor,out string reason);
        bool TryPrepareDraft(string actor,out string reason);
        void EndDraft(string actor);
    }
    public interface IDraftedWorkSource : IOrderWorkSource { }
    // A yielded workpiece remains owned by its work source, not by this directive.
    public interface IResumableOrderWorkSource : IOrderWorkSource
    {
        bool TryCaptureResume(string actor, OrderTarget target, out string workIdentity);
        bool CanResumeLater(string actor, OrderTarget target, string workIdentity);
        bool TryResume(string actor, OrderTarget target, string workIdentity, out string reason);
    }
    [Serializable] public sealed class SavedDirectedOrder
    {
        public long id;
        public string actor, source, target, detail;
        public bool started;
        public bool deferred;
        public string failure, resumeWork;
    }
    [Serializable] public sealed class DirectedOrdersSave
    {
        public long sequence;
        public string[] drafted = Array.Empty<string>();
        public SavedDirectedOrder[] orders = Array.Empty<SavedDirectedOrder>();
    }

    // Composition retains this owner; UI receives only Commands and Query.
    public sealed class DirectedOrders : ICharacterOrderCommands, ICharacterOrderQuery, ICharacterOrderExecution
    {
        private sealed class CommandPort : ICharacterOrderCommands
        {
            private readonly DirectedOrders owner;
            internal CommandPort(DirectedOrders owner)=>this.owner=owner;
            public bool TryIssue(string actor,OrderTarget target,out string reason)=>owner.TryIssue(actor,target,out reason);
            public bool TryCancel(string actor,out string reason)=>owner.TryCancel(actor,out reason);
            public bool TrySetDrafted(string actor,bool drafted,out string reason)=>owner.TrySetDrafted(actor,drafted,out reason);
        }
        private sealed class QueryPort : ICharacterOrderQuery
        {
            private readonly DirectedOrders owner;
            internal QueryPort(DirectedOrders owner)=>this.owner=owner;
            public long Revision=>owner.Revision;
            public bool IsDrafted(string actor)=>owner.IsDrafted(actor);
            public void CollectOffers(string actor,OrderObject target,List<CharacterOrderOffer> output)=>owner.CollectOffers(actor,target,output);
            public bool TryRead(string actor,out DirectedOrderView order)=>owner.TryRead(actor,out order);
        }
        private sealed class ExecutionPort : ICharacterOrderExecution
        {
            private readonly DirectedOrders owner;
            internal ExecutionPort(DirectedOrders owner)=>this.owner=owner;
            public bool HasOrder(string actor)=>owner.HasOrder(actor);
            public bool BlocksRoutine(string actor)=>owner.BlocksRoutine(actor);
            public bool IsDrafted(string actor)=>owner.IsDrafted(actor);
            public bool IsDraftIdle(string actor)=>owner.IsDraftIdle(actor);
            public void Advance(string actor)=>owner.Advance(actor);
        }
        public ICharacterOrderCommands Commands { get; }
        public ICharacterOrderQuery Query { get; }
        public ICharacterOrderExecution Execution { get; }
        private sealed class Order
        {
            internal readonly long Id;
            internal readonly string Actor;
            internal readonly OrderTarget Target;
            internal readonly IOrderWorkSource Source;
            internal readonly string Label;
            internal bool Started;
            internal bool Deferred;
            internal string Reason;
            internal string ResumeWork;
            internal DirectedOrderState State;
            internal Order(long id,string actor,OrderTarget target,IOrderWorkSource source)
            { Id=id; Actor=actor; Target=target; Source=source; Label=source.Describe(target); }
            internal DirectedOrderView View => new(Id,Actor,Label,Reason,State);
        }
        private readonly IOrderActorControl control;
        private readonly Dictionary<string,IOrderWorkSource> sources = new(StringComparer.Ordinal);
        private readonly Dictionary<string,Order> active = new(StringComparer.Ordinal);
        private readonly Dictionary<string,DirectedOrderView> ended = new(StringComparer.Ordinal);
        private sealed class Draft { internal bool Prepared; internal string Reason; }
        private readonly Dictionary<string,Draft> drafts = new(StringComparer.Ordinal);
        private long sequence;
        public long Revision { get; private set; }
        public DirectedOrders(IOrderActorControl control, params IOrderWorkSource[] providers)
        {
            this.control=control ?? throw new ArgumentNullException(nameof(control));
            Commands=new CommandPort(this);Query=new QueryPort(this);Execution=new ExecutionPort(this);
            foreach(var source in providers ?? throw new ArgumentNullException(nameof(providers)))
                if(source==null || string.IsNullOrWhiteSpace(source.Key) || !sources.TryAdd(source.Key,source))
                    throw new ArgumentException("Missing or duplicate directed work provider.");
        }
        public void CollectOffers(string actor,OrderObject target,List<CharacterOrderOffer> output)
        {
            if(output==null)throw new ArgumentNullException(nameof(output));
            output.Clear();
            foreach(var source in sources.Values)source.CollectOffers(actor,target,output);
            for(int i=0;i<output.Count;i++)
                if(sources.TryGetValue(output[i].Target.Source,out var provider) && !CanIssue(actor,provider,out var reason))
                    output[i]=new CharacterOrderOffer(output[i].Target,output[i].Label,reason);
        }
        public bool TryRead(string actor,out DirectedOrderView order)
        {
            order=default;
            if(actor==null)return false;
            if(active.TryGetValue(actor,out var row)){order=row.View;return true;}
            if(drafts.TryGetValue(actor,out var draft))
            {order=new DirectedOrderView(0,actor,"징집",draft.Reason,draft.Prepared?DirectedOrderState.Active:DirectedOrderState.Suspended,false);return true;}
            return ended.TryGetValue(actor,out order);
        }
        public bool IsDrafted(string actor)=>actor!=null && drafts.ContainsKey(actor);
        private bool IsDraftIdle(string actor)=>actor!=null && drafts.ContainsKey(actor) && !active.ContainsKey(actor);
        bool ICharacterOrderExecution.IsDraftIdle(string actor) => IsDraftIdle(actor);
        public bool HasOrder(string actor)=>actor!=null && (active.ContainsKey(actor) || drafts.ContainsKey(actor));
        public bool BlocksRoutine(string actor)=>actor!=null && (drafts.ContainsKey(actor) ||
            active.TryGetValue(actor,out var order) && !order.Deferred);
        private bool CanIssue(string actor,IOrderWorkSource source,out string reason)
        {
            if(source is IDraftedWorkSource)
            {
                if(!IsDrafted(actor)){reason="먼저 주민을 징집하세요.";return false;}
                if(control is IOrderDraftControl draft)return draft.CanDraft(actor,out reason);
                reason="이 인물은 징집할 수 없습니다.";return false;
            }
            if(IsDrafted(actor)){reason="징집을 해제한 뒤 일반 작업을 지시하세요.";return false;}
            return control.CanIssue(actor,out reason);
        }
        public bool TrySetDrafted(string actor,bool drafted,out string reason)
        {
            if(control is not IOrderDraftControl owner){reason="이 인물은 징집할 수 없습니다.";return false;}
            if(actor==null || !control.Exists(actor)){reason="인물이 존재하지 않습니다.";return false;}
            if(IsDrafted(actor)==drafted){reason=null;return true;}
            if(drafted && !owner.CanDraft(actor,out reason))return false;
            if(active.ContainsKey(actor) && !TryCancel(actor,out reason))return false;
            if(drafted)drafts.Add(actor,new Draft());
            else {if(drafts[actor].Prepared)owner.EndDraft(actor);drafts.Remove(actor);}
            ended.Remove(actor);Revision++;control.Record(actor,drafted?"징집 요청":"징집 해제");reason=null;return true;
        }
        public bool TryIssue(string actor,OrderTarget target,out string reason)
        {
            if(string.IsNullOrWhiteSpace(target.Id) || target.Source==null || !sources.TryGetValue(target.Source,out var source))
            { reason="이 작업의 제공자가 없거나 대상이 올바르지 않습니다.";return false; }
            if(!CanIssue(actor,source,out reason) || !source.Evaluate(actor,target,out reason))return false;
            if(active.TryGetValue(actor,out var previous))
            {
                if(previous.Target.Equals(target)){reason=null;return true;}
                if(!TryCancel(actor,out reason))return false;
            }
            var order=new Order(++sequence,actor,target,source){State=DirectedOrderState.Pending};
            active.Add(actor,order);ended.Remove(actor);Revision++;
            control.Record(actor,"수동 지시 · "+order.Label);
            reason=null;return true;
        }
        public bool TryCancel(string actor,out string reason)
        {
            if(actor==null || !active.TryGetValue(actor,out var order)){reason="취소할 지시가 없습니다.";return false;}
            if(order.Started && !order.Source.TryCancel(actor,order.Target,out reason))return false;
            if(order.Started && !IsDrafted(actor))control.Finish(actor);active.Remove(actor);ended.Remove(actor);Revision++;
            control.Record(actor,"지시 취소 · "+order.Label);reason=null;return true;
        }
        public void Advance(string actor)
        {
            if(drafts.TryGetValue(actor,out var draft))
            {
                var owner=(IOrderDraftControl)control;
                bool ready=control.CanStart(actor,out var pending) && owner.TryPrepareDraft(actor,out pending);
                if(draft.Prepared!=ready || draft.Reason!=pending){draft.Prepared=ready;draft.Reason=pending;Revision++;}
                if(!ready)
                {
                    if(active.TryGetValue(actor,out var blocked) &&
                        (blocked.State!=DirectedOrderState.Suspended || blocked.Reason!=pending))
                    {blocked.State=DirectedOrderState.Suspended;blocked.Reason=pending;Revision++;}
                    return;
                }
            }
            if(!active.TryGetValue(actor,out var order) || order.State==DirectedOrderState.Failed)return;
            if(order.Deferred)
            {
                if(order.Source is not IResumableOrderWorkSource resumable || string.IsNullOrEmpty(order.ResumeWork) ||
                    !resumable.CanResumeLater(actor,order.Target,order.ResumeWork))
                {Fail(order,"이어 할 작업물이 없어졌습니다.");return;}
                if(!control.CanResume(actor) || !control.CanStart(actor,out _) || !control.TryPrepare(actor,out _))return;
                if(!resumable.TryResume(actor,order.Target,order.ResumeWork,out var resumeReason))
                {
                    // Preparation owns no work. Clean up any partial assignment before allowing routine work again.
                    if(order.Source.IsRunning(actor,order.Target) && !order.Source.TryCancel(actor,order.Target,out var cleanup))
                    {order.Started=true;order.Deferred=false;order.State=DirectedOrderState.Failed;order.Reason=resumeReason+" / 정리 실패: "+cleanup;Revision++;return;}
                    control.Finish(actor);
                    return;
                }
                order.Started=true;order.Deferred=false;order.State=DirectedOrderState.Active;order.Reason=null;Revision++;
                return;
            }
            if(!control.CanStart(actor,out var reason))
            {
                if(order.State!=DirectedOrderState.Suspended || order.Reason!=reason)
                { order.State=DirectedOrderState.Suspended;order.Reason=reason;Revision++; }
                return;
            }
            if(order.Started && order.Source.IsRunning(actor,order.Target))
            { CaptureResume(order);if(order.State!=DirectedOrderState.Active){order.State=DirectedOrderState.Active;order.Reason=null;Revision++;} return; }
            if(order.Started && order.Source is IResumableOrderWorkSource retained &&
                !string.IsNullOrEmpty(order.ResumeWork) && retained.CanResumeLater(actor,order.Target,order.ResumeWork))
            {
                control.Finish(actor);
                order.Started=false;order.Deferred=true;order.State=DirectedOrderState.Suspended;
                order.Reason="다른 업무 후 작업대가 비면 재개합니다.";Revision++;return;
            }
            if(order.Started && order.Source is IResumableOrderWorkSource)
            {Fail(order,"이어 할 작업물이 없어졌습니다.");return;}
            if(!order.Source.Evaluate(actor,order.Target,out reason)) { Fail(order,reason);return; }
            if(!IsDrafted(actor) && !control.TryPrepare(actor,out reason))
            { if(order.State!=DirectedOrderState.Suspended || order.Reason!=reason){order.State=DirectedOrderState.Suspended;order.Reason=reason;Revision++;}return; }
            if(!order.Source.TryStart(actor,order.Target,out reason))
            {
                if(order.Source.IsRunning(actor,order.Target))
                {order.Started=true;order.State=DirectedOrderState.Failed;order.Reason=reason;Revision++;control.Record(actor,"지시 시작/정리 실패 · "+reason);}
                else Fail(order,reason);
                return;
            }
            order.Started=true;order.Deferred=false;order.State=DirectedOrderState.Active;order.Reason=null;CaptureResume(order);Revision++;
        }
        private static void CaptureResume(Order order)
        {
            if(string.IsNullOrEmpty(order.ResumeWork) && order.Source is IResumableOrderWorkSource source &&
                source.TryCaptureResume(order.Actor,order.Target,out var identity) && !string.IsNullOrWhiteSpace(identity))
                order.ResumeWork=identity;
        }
        public void Complete(string actor,string source,string target=null)
        {
            if(!active.TryGetValue(actor,out var order) || !order.Started || order.Target.Source!=source || target!=null && order.Target.Id!=target)return;
            active.Remove(actor);ended.Remove(actor);Revision++;
            control.Record(actor,"지시 완료 · "+order.Label);
        }
        public void RejectExecution(string actor,string source,string reason)
        {if(active.TryGetValue(actor,out var order) && order.Target.Source==source)Fail(order,reason);}
        private void Fail(Order order,string reason)
        {
            if(order.Started && !order.Source.TryCancel(order.Actor,order.Target,out var cancellation))
            { order.State=DirectedOrderState.Failed;order.Reason=reason+" / 정리 실패: "+cancellation;Revision++;return; }
            if(order.Started && !IsDrafted(order.Actor))control.Finish(order.Actor);active.Remove(order.Actor);order.State=DirectedOrderState.Failed;order.Reason=reason;
            ended[order.Actor]=new DirectedOrderView(order.Id,order.Actor,order.Label,order.Reason,order.State,false);Revision++;control.Record(order.Actor,"지시 중단 · "+order.Label+" · "+reason);
        }
        public DirectedOrdersSave Capture()
        {
            var rows=new List<SavedDirectedOrder>();
            foreach(var o in active.Values) rows.Add(new SavedDirectedOrder{id=o.Id,actor=o.Actor,source=o.Target.Source,target=o.Target.Id,detail=o.Target.Detail,started=o.Started,deferred=o.Deferred,resumeWork=o.ResumeWork,failure=o.State==DirectedOrderState.Failed?o.Reason:null});
            return new DirectedOrdersSave{sequence=sequence,orders=rows.ToArray(),drafted=new List<string>(drafts.Keys).ToArray()};
        }
        public void Restore(DirectedOrdersSave saved)
        {
            if(saved==null || saved.orders==null || saved.sequence<0)throw new ArgumentException("Missing directed order save.");
            var stagedDrafts=new Dictionary<string,Draft>(StringComparer.Ordinal);
            foreach(var actor in saved.drafted ?? Array.Empty<string>())
                if(control is not IOrderDraftControl || string.IsNullOrWhiteSpace(actor) || !control.Exists(actor) || !stagedDrafts.TryAdd(actor,new Draft()))
                    throw new ArgumentException("Invalid drafted actor.");
            var staged=new Dictionary<string,Order>(StringComparer.Ordinal);var ids=new HashSet<long>();var missingResume=new List<Order>();
            foreach(var row in saved.orders)
            {
                if(row==null || row.id<=0 || row.id>saved.sequence || !ids.Add(row.id) || string.IsNullOrWhiteSpace(row.actor) ||
                    !control.Exists(row.actor) || string.IsNullOrWhiteSpace(row.target) || row.source==null || !sources.TryGetValue(row.source,out var source))
                    throw new ArgumentException("Invalid directed order owner or source.");
                if((source is IDraftedWorkSource)!=stagedDrafts.ContainsKey(row.actor))throw new ArgumentException("Conflicting directive and draft ownership.");
                if(row.deferred && (row.started || source is not IResumableOrderWorkSource || !string.IsNullOrEmpty(row.failure)))
                    throw new ArgumentException("Invalid deferred work order.");
                var order=new Order(row.id,row.actor,new OrderTarget(row.source,row.target,string.IsNullOrEmpty(row.detail)?null:row.detail),source)
                    {Started=row.started,Deferred=row.deferred,ResumeWork=string.IsNullOrWhiteSpace(row.resumeWork)?null:row.resumeWork,State=!string.IsNullOrEmpty(row.failure)?DirectedOrderState.Failed:row.deferred?DirectedOrderState.Suspended:row.started?DirectedOrderState.Active:DirectedOrderState.Pending,Reason=row.deferred?"다른 업무 후 작업대가 비면 재개합니다.":string.IsNullOrEmpty(row.failure)?null:row.failure};
                if(order.Deferred && order.ResumeWork==null)
                {
                    CaptureResume(order);
                    if(order.ResumeWork==null)missingResume.Add(order);
                }
                if(!staged.TryAdd(row.actor,order))throw new ArgumentException("Duplicate directed order actor.");
            }
            drafts.Clear();foreach(var row in stagedDrafts)drafts.Add(row.Key,row.Value);
            active.Clear();ended.Clear();foreach(var row in staged)active.Add(row.Key,row.Value);sequence=saved.sequence;Revision++;
            foreach(var order in missingResume)Fail(order,"이어 할 작업물의 식별자를 복구할 수 없습니다.");
        }
    }
}
