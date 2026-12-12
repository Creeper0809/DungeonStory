using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Industry
{
    public enum FacilityStateChangeKind { ImmersionStopped, ImmersionRecovered }
    public readonly struct FacilityStateChange
    {
        public long Sequence { get; }
        public double Time { get; }
        public string FacilityId { get; }
        public CellCoord Cell { get; }
        public FacilityStateChangeKind Kind { get; }
        internal FacilityStateChange(long sequence,double time,string facilityId,CellCoord cell,FacilityStateChangeKind kind)
        {Sequence=sequence;Time=time;FacilityId=facilityId;Cell=cell;Kind=kind;}
    }
    [Serializable]
    public sealed class SavedFacilityStateChange
    {
        public long sequence;
        public double time;
        public string facilityId;
        public int x,y;
        public FacilityStateChangeKind kind;
    }
    public sealed partial class FacilitySystem
    {
        private const int StateHistoryLimit=20;
        private readonly List<FacilityStateChange> stateChanges=new();
        private long stateChangeSequence;
        private double stateHistoryTimeOffset;
        private IReadOnlyList<FacilityStateChange> publishedStateChanges;
        public IReadOnlyList<FacilityStateChange> RecentStateChanges=>publishedStateChanges??=new List<FacilityStateChange>(stateChanges).AsReadOnly();
        internal long StateChangeSequence=>stateChangeSequence;
        internal double StateHistoryTime=>SimulatedSeconds+stateHistoryTimeOffset;
        private void RecordImmersionStateChange(FacilityNode node,bool suspended)
        {
            if(stateChanges.Count==StateHistoryLimit)stateChanges.RemoveAt(0);
            stateChanges.Add(new FacilityStateChange(checked(++stateChangeSequence),StateHistoryTime,node.Id,node.Cell,
                suspended?FacilityStateChangeKind.ImmersionStopped:FacilityStateChangeKind.ImmersionRecovered));
            publishedStateChanges=null;
        }
        internal SavedFacilityStateChange[] CaptureStateChanges()
        {
            var rows=new SavedFacilityStateChange[stateChanges.Count];
            for(int i=0;i<rows.Length;i++)
            {var e=stateChanges[i];rows[i]=new SavedFacilityStateChange{sequence=e.Sequence,time=e.Time,facilityId=e.FacilityId,x=e.Cell.X,y=e.Cell.Y,kind=e.Kind};}
            return rows;
        }
        internal void RestoreStateChanges(SavedFacilityStateChange[] rows,long sequence,double historyTime,Grid grid)
        {
            rows??=Array.Empty<SavedFacilityStateChange>();
            if(!double.IsFinite(historyTime)||historyTime<0||sequence<0||sequence==long.MaxValue||rows.Length>StateHistoryLimit||(rows.Length==0)!=(sequence==0))throw new ArgumentException("Invalid facility state history sequence.");
            var candidate=new List<FacilityStateChange>(rows.Length);long previous=0;double time=0;
            foreach(var e in rows)
            {
                if(e==null||e.sequence<=previous||e.sequence>sequence||(previous>0&&e.sequence!=previous+1)||!double.IsFinite(e.time)||e.time<time||e.time>historyTime||string.IsNullOrWhiteSpace(e.facilityId)||
                    !grid.Contains(new CellCoord(e.x,e.y))||!Enum.IsDefined(typeof(FacilityStateChangeKind),e.kind))throw new ArgumentException("Invalid facility state history record.");
                candidate.Add(new FacilityStateChange(e.sequence,e.time,e.facilityId,new CellCoord(e.x,e.y),e.kind));previous=e.sequence;time=e.time;
            }
            if(rows.Length>0&&(previous!=sequence||rows[0].sequence!=sequence-rows.Length+1))throw new ArgumentException("Missing latest facility state history record.");
            // Work-step scheduling restores only its remainder. Preserve the history's own
            // elapsed-time origin without changing the world's simulation clock.
            stateChanges.Clear();stateChanges.AddRange(candidate);stateChangeSequence=sequence;
            stateHistoryTimeOffset=historyTime-SimulatedSeconds;publishedStateChanges=null;
        }
    }
}
