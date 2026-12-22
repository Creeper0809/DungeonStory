using DungeonStory.World.Spatial;
using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public enum CharacterAllegiance { Ally, Neutral, Hostile }

    public interface IVisitingCharacters
    {
        string Arrive(int serial, Func<CellCoord> currentCell);
        void Depart(string id);
        double Walking(string id);
        bool IsDowned(string id);
        void AdvanceNeeds(string id, double elapsed, bool working);
        string SelectAction(IReadOnlyList<string> available);
        bool ExecuteRoleAction(IReadOnlyList<CharacterActionOffer> offers);
        bool SupportsServing(string item, string activityId = null);
        bool TrySelectServing(string id, string item, bool urgent, out string activityId);
        bool ConsumeSelectedServing(string id, string item, string activityId);

    }

    public interface IVisitingPatrons : IVisitingCharacters
    {
        bool ReceiveTraveller(string id, Func<CellCoord> currentCell);
        string Resume(int serial, Func<CellCoord> currentCell, string savedId, string restoredRestService = null);
        bool TryOfferRest(string id, Func<ServiceLocation, long?> routeCost, out string activity, out ServiceLocation place);
        bool TryBookRest(string id, string activity, ServiceLocation place, out string supply);
        bool ConsumeRestSupply(string id, string service);
        bool TryReadRestLocation(string service, out ServiceLocation place);
        bool HoldsRest(string id, string service);
        bool IsRestPlaceSafe(string service);
        bool RestoreRest(string id, string activity, string service, string supply, bool arrived);
        bool EndRest(string id, string service);
        bool AdvanceRest(string id, string activity, double seconds, ref double elapsed, out bool completed);
        MovementResult EvacuateInjured(string id, CellCoord exit, double seconds, out CellCoord position);
        void EndEvacuationCarry(string id);
        void Served(string id, string staffId, IReadOnlyList<string> items);
    }

    public interface IVisitingRaiders : IVisitingCharacters
    {
        string ArriveArmed(int serial, Func<CellCoord> location, IReadOnlyList<string> equippedItems, string species = null);
        double WorkRate(string id, string taskId);
        double Readiness(string id);
        bool ReceiveHit(string id, uint seed, double damageFraction);
        string Resume(int serial, Func<CellCoord> currentCell, string savedId, double healthRatio);
        void RecordPlunder(string id, string warehouse, CellCoord cell, int units);
    }

    internal sealed class CharacterProfile
    {
        internal readonly CharacterHygiene Hygiene = new();
        internal readonly ResidentTraits Traits;
        internal string StartingBackground { get; set; }
        internal IReadOnlyList<ResidentAptitude> Aptitudes = Array.Empty<ResidentAptitude>();

        internal double AptitudeWeight(Runtime.WorkSkillMix skills)
        {
            double weight = 0;
            for (int i = 0; i < Aptitudes.Count; i++)
            {
                var id = Aptitudes[i].SkillId;
                if (id == skills.Primary) weight += 1 - skills.SecondaryWeight;
                if (id == skills.Secondary) weight += skills.SecondaryWeight;
            }
            return weight;
        }

        internal readonly ResidentAcquiredTraits AcquiredTraits = new();
        internal readonly ResidentJournal Journal;
        internal readonly MoodImpressions Impressions = new();
        internal ResidentNeeds Needs;
        internal CharacterAllegiance Allegiance { get; private set; }

        internal CharacterProfile(ResidentRoutine routine, CharacterAllegiance side)
        {
            Allegiance = side;
            Traits = new ResidentTraits(routine);
            if (routine?.Journal != null) Journal = new ResidentJournal(routine.Journal);
        }

        internal void JoinSettlement(Action applyTraits)
        {
            Allegiance = CharacterAllegiance.Ally;
            applyTraits?.Invoke();
        }
    }

    public sealed partial class ResidentSystem
    {
        private readonly HashSet<string> awaitingRole = new(StringComparer.Ordinal);

        public string ReadStartingBackground(string id) =>
            id != null && profiles.TryGetValue(id, out var profile) ? profile.StartingBackground : null;

        internal void RegisterVisitor(string id, CharacterAllegiance side)
        {
            var profile = new CharacterProfile(routine, side);
            profile.Hygiene.Advance(journalTime, routine?.Hygiene);
            profiles.Add(id, profile);
            if (routine != null) GetCharacterNeeds(id, profile);
        }
        internal bool ResumeVisit(string id, CharacterAllegiance side) =>
            profiles.TryGetValue(id, out var profile) && profile.Allegiance == side && awaitingRole.Remove(id);
        internal bool AllVisitsBound => awaitingRole.Count == 0;
        internal bool CanForgetOrdinaryGuest(string id)
        {
            if (!profiles.TryGetValue(id, out var guest) || guest.Allegiance != CharacterAllegiance.Neutral ||
                guest.Traits.Owned.Count != 0 || guest.Impressions.Count != 0 || guest.Journal?.KeepsPersonalHistory(journalTime) == true) return false;
            if (relationships.HasLastingContact(id)) return false;
            foreach (var profile in profiles.Values)
                if (profile.Journal?.RemembersGuest(id, journalTime) == true) return false;
            return true;
        }

        internal bool TryForgetOrdinaryGuest(string id)
        {
            if (!CanForgetOrdinaryGuest(id)) return false;
            relationships.ForgetCasualContact(id);
            return profiles.Remove(id);
        }
        internal bool EndVisit(string id) => profiles.TryGetValue(id, out var profile) &&
            profile.Allegiance != CharacterAllegiance.Ally && profiles.Remove(id);
        internal double WorkRate(string id, string taskId)
        {
            if (id == null || !profiles.TryGetValue(id, out var profile) || profile.Traits.Owned.Count == 0) return 1;
            int slot = routine.FindTaskSlot(taskId);
            if (!profile.Traits.HasLiveWork) return profile.Traits.WorkRate(slot);
            var live = BuildLiveContext(id);
            return profile.Traits.WorkRate(slot, in live);
        }

        internal bool TryPrepareRecruitment(string id, CellCoord cell, out Action enroll, out string reason)
        {
            enroll = null;
            if (advancing || routine == null) { reason = "The settlement routine is unavailable."; return false; }
            if (!profiles.TryGetValue(id, out var profile) || profile.Allegiance == CharacterAllegiance.Ally ||
                agents.ContainsKey(id) || dormant.ContainsKey(id)) { reason = "This character is not visiting."; return false; }
            if (Services.HoldsSeat(id)) { reason = "Release this character's reserved seat first."; return false; }
            if (!profile.Traits.TryPrepareSettlement(generation, out var applyTraits))
            { reason = "This character's allied trait effects cannot be applied."; return false; }
            var previous = profile.Allegiance;
            enroll = () =>
            {
                if (!Enroll(id, false)) throw new InvalidOperationException("New worker cannot start its prepared routine: " + id);
                profile.JoinSettlement(applyTraits);
                AssignAptitudes(id, profile, null, previous == CharacterAllegiance.Hostile
                    ? AptitudeOrigin.Captivity : AptitudeOrigin.Recruitment);
                Publish(routine.Journal?.Recruited, id, previous == CharacterAllegiance.Hostile ? "던전 권속으로 합류" : "단골 손님에서 권속으로 합류", cell, agents[id]);
            };
            reason = null;
            return true;
        }

        internal void RecordVisitingPlunder(string id, string warehouse, CellCoord cell, int units)
        {
            if (routine?.Journal == null || !profiles.TryGetValue(id, out var profile)) return;
            Publish(routine.Journal.Plunder, id, warehouse, cell, amount: units, personal: profile.Journal);
        }

        internal void RecordAdmissionOutcome(string id, string detail, CellCoord cell)
        {
            RecordPersonalOutcome(id, detail, cell, routine?.Journal?.AdmissionHistory);
        }

        internal void RecordHealthOutcome(string id, string detail, CellCoord cell)
        {
            RecordPersonalOutcome(id, detail, cell, routine?.Journal?.HealthHistory);
            ObserveVisiblePregnancy(id);
        }

        internal void RecordEquipmentOutcome(string id, string detail, CellCoord cell) =>
            RecordPersonalOutcome(id, detail, cell, routine?.Journal?.EquipmentChanged);

        internal void RecordCharacterExperience(string id, string detail, CellCoord cell)
        {
            if (routine?.Journal?.AdmissionHistory == null || !profiles.TryGetValue(id, out var profile)) return;
            Publish(routine.Journal.AdmissionHistory, id, detail, cell, personal: profile.Journal, localWitnesses: false);
        }

        private void RecordPersonalOutcome(string id, string detail, CellCoord cell, JournalKind kind)
        {
            if (kind == null || !profiles.TryGetValue(id, out var profile)) return;
            Publish(kind, id, detail, cell, personal: profile.Journal);
        }
    }
}
