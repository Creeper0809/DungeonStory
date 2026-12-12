using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public enum ResidentBreakdownKind
    {
        None, FoodBinge, FoodSecurityFixation, MealProtest, ImpulsiveDrink,
        WaterSourceAttachment, WaterSearchPanic, ExhaustionCollapse, BedFixation,
        HypervigilantSleep, ReliefPanic, AccidentWithdrawal, ToiletFixation,
        CompulsiveWash, ContaminationAvoidance, CleaningFixation, LeisureFixation,
        SocialWithdrawal, SeekComfort
    }

    internal sealed class ResidentBreakdownDefinition
    {
        internal readonly string Id, Label, FoodTag, Water, CleanupItem, FollowupId;
        internal readonly ResidentBreakdownKind Kind;
        internal readonly ResidentActivity Recovery, Aftercare;
        internal readonly int Need, Hygiene, CrowdRadius, CrowdCount, WasteUnits, CleanUnits, AffinityGain;
        internal readonly double Settle, Check, Action, UseMultiplier, Target, Weight;
        internal readonly MoodEffectDefinition Mood;
        internal readonly MoodEffectDefinition WitnessMood;
        internal readonly int CleanMassPerItem;
        internal ResidentBreakdownDefinition(string id, string label, ResidentBreakdownKind kind, string followupId,
            ResidentActivity recovery, ResidentActivity aftercare, int need, int hygiene, string foodTag, string water,
            double settle, double check, double action, double multiplier, double target, double weight,
            double moodGain, double moodSeconds, int radius, int crowd, int waste, int clean, int affinity,
            string cleanupItem = null, int cleanMassPerItem = 8, double witnessMoodLoss = .04)
        {
            if (string.IsNullOrWhiteSpace(id) || !Enum.IsDefined(typeof(ResidentBreakdownKind),kind) || kind == ResidentBreakdownKind.None ||
                recovery == null || need < 0 || !double.IsFinite(settle) || settle < 0 || !(check > 0) || !double.IsFinite(check) ||
                !(action > 0) || !double.IsFinite(action) || !(multiplier >= 1) || !double.IsFinite(multiplier) ||
                !(target > 0 && target <= 1) || !(weight > 0) || !double.IsFinite(weight) ||
                radius < 0 || crowd < 1 || waste < 1 || clean < 1 || affinity < 0 || cleanMassPerItem < 1 ||
                kind == ResidentBreakdownKind.CleaningFixation && (string.IsNullOrEmpty(cleanupItem) || clean < cleanMassPerItem) ||
                followupId != null && (string.IsNullOrWhiteSpace(followupId) || kind != ResidentBreakdownKind.ReliefPanic))
                throw new ArgumentException("Invalid breakdown definition: " + id);
            Id=id; Label=label; Kind=kind; FollowupId=followupId; Recovery=recovery; Aftercare=aftercare;
            Need=need; Hygiene=hygiene; FoodTag=foodTag; Water=water; Settle=settle; Check=check; Action=action;
            UseMultiplier=multiplier; Target=target; Weight=weight; CrowdRadius=radius; CrowdCount=crowd;
            WasteUnits=waste; CleanUnits=clean; AffinityGain=affinity;
            CleanupItem=cleanupItem; CleanMassPerItem=cleanMassPerItem;
            Mood=moodGain==0 ? null : new MoodEffectDefinition(id+":outcome",moodGain,moodSeconds,label);
            WitnessMood=new MoodEffectDefinition(id+":witness",-witnessMoodLoss,moodSeconds,"배변 사고를 목격함");
        }
    }

    // Narrow world ports: the episode owns intent; existing inventory/liquids own physical commits.
    public interface IResidentBreakdownWorld
    {
        double PollutionAt(CellCoord cell);
        bool IsWaterBank(CellCoord cell, bool requireWater);
        bool TryClean(string actor, CellCoord cell, string wasteItem, int massPerItem, int maximumMass, out double removed);
        bool TryReserveFood(string actor, string tag, out CellCoord cell, out string source);
        bool TryCollectFood(string actor, out string item);
        bool TryDropFood(string actor, string item, CellCoord cell);
        void CancelFood(string actor);
    }

    [Serializable] public sealed class SavedResidentBreakdown
    {
        public string definition, target, helper, cargo;
        public int phase, x, y, checkedX, checkedY;
        public bool hasCell, hasChecked, hadAccident, completed, outcomeRecorded, holdingSeat, comfortHeld;
        public double elapsed;
        // Unity's inline JSON serializer may materialize an absent nested object with default fields.
        internal bool HasState => !string.IsNullOrEmpty(definition) || !string.IsNullOrEmpty(target) ||
            !string.IsNullOrEmpty(helper) || !string.IsNullOrEmpty(cargo) || phase!=0 || elapsed!=0 ||
            x!=0 || y!=0 || checkedX!=0 || checkedY!=0 || hasCell || hasChecked || hadAccident ||
            completed || outcomeRecorded || holdingSeat || comfortHeld;
    }
    public sealed partial class SavedResident { public SavedResidentBreakdown breakdown; }
}
