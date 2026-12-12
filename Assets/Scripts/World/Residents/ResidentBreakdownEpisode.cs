using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    // One episode owns its durable intent. All physical actions are delegated to the existing owners.
    internal sealed class ResidentBreakdownEpisode
    {
        internal ResidentBreakdownDefinition Definition { get; private set; }
        internal int Phase;
        internal double Elapsed;
        internal CellCoord? Cell, Checked;
        internal string Target, Helper, Cargo;
        internal bool HadAccident, Completed, OutcomeRecorded;
        internal bool HoldingSeat;
        internal bool ComfortHeld;
        internal Predicate<CellCoord> CleanPath;
        internal ResidentBreakdownKind Kind => Definition.Kind;
        internal bool Immobile => Kind == ResidentBreakdownKind.ExhaustionCollapse && !Completed;
        internal bool PrefersNaturalWater => Kind == ResidentBreakdownKind.ImpulsiveDrink || Kind == ResidentBreakdownKind.WaterSourceAttachment || Kind == ResidentBreakdownKind.WaterSearchPanic;
        internal ResidentBreakdownEpisode(ResidentBreakdownDefinition definition) => Definition=definition;
        internal bool Wait(double seconds,double required) { Elapsed+=seconds; return Elapsed+1e-9>=required; }
        internal void Next(int phase) { Phase=phase; Elapsed=0; }
        internal void Follow(ResidentBreakdownDefinition next) { Definition=next; Phase=0; Elapsed=0; Cell=null; Target=null; OutcomeRecorded=false; }
        internal SavedResidentBreakdown Capture() => new SavedResidentBreakdown {
            definition=Definition.Id,phase=Phase,elapsed=Elapsed,target=Target,helper=Helper,cargo=Cargo,
            hasCell=Cell.HasValue,x=Cell?.X??0,y=Cell?.Y??0,hasChecked=Checked.HasValue,checkedX=Checked?.X??0,checkedY=Checked?.Y??0,
            hadAccident=HadAccident,completed=Completed,outcomeRecorded=OutcomeRecorded,holdingSeat=HoldingSeat,comfortHeld=ComfortHeld };
        internal static ResidentBreakdownEpisode Restore(DistressRule cause,SavedResidentBreakdown row)
        {
            var definition=Array.Find(cause.Episodes,entry=>entry.Id==row.definition);
            if(definition==null || row.phase<0 || row.phase>MaximumPhase(definition.Kind) || !double.IsFinite(row.elapsed) || row.elapsed<0 ||
                definition.Kind==ResidentBreakdownKind.AccidentWithdrawal && !row.hadAccident ||
                row.holdingSeat && (row.completed || row.phase!=2 || string.IsNullOrEmpty(row.target) ||
                    definition.Kind!=ResidentBreakdownKind.BedFixation && definition.Kind!=ResidentBreakdownKind.ToiletFixation) ||
                !string.IsNullOrEmpty(row.cargo) && (definition.Kind!=ResidentBreakdownKind.FoodSecurityFixation || row.phase<3 || row.phase>4) ||
                definition.Kind==ResidentBreakdownKind.FoodSecurityFixation && row.phase>=3 && row.phase<=4 && string.IsNullOrEmpty(row.cargo) ||
                row.comfortHeld && (definition.Kind!=ResidentBreakdownKind.SeekComfort || row.completed || string.IsNullOrEmpty(row.helper)))
                throw new ArgumentException("Invalid saved breakdown episode: "+row.definition);
            return new ResidentBreakdownEpisode(definition) { Phase=row.phase,Elapsed=row.elapsed,
                Cell=row.hasCell?new CellCoord(row.x,row.y):null,Checked=row.hasChecked?new CellCoord(row.checkedX,row.checkedY):null,
                Target=Empty(row.target),Helper=Empty(row.helper),Cargo=Empty(row.cargo),HadAccident=row.hadAccident,
                Completed=row.completed,OutcomeRecorded=row.outcomeRecorded,HoldingSeat=row.holdingSeat,ComfortHeld=row.comfortHeld };
        }
        private static int MaximumPhase(ResidentBreakdownKind kind) => kind switch {
            ResidentBreakdownKind.FoodSecurityFixation => 5,
            ResidentBreakdownKind.MealProtest or ResidentBreakdownKind.BedFixation or
                ResidentBreakdownKind.ToiletFixation or ResidentBreakdownKind.HypervigilantSleep => 2,
            ResidentBreakdownKind.AccidentWithdrawal or ResidentBreakdownKind.SocialWithdrawal or
                ResidentBreakdownKind.ContaminationAvoidance or ResidentBreakdownKind.CleaningFixation => 1,
            _ => 0 };
        private static string Empty(string value)=>string.IsNullOrEmpty(value)?null:value;
    }
}
