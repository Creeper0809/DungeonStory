using DungeonStory.World.Relationships;
using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    [Serializable] public sealed partial class ResidentCheckpoint
    {
        public string routineId;
        public double clock;
        public uint breakdownRandom, familyRandom, affairRandom;
        public SavedResident[] actors;
        public bool hasAptitudes;
        public SavedVisitingCharacter[] visitors;
        public SavedResidentAffinity[] relationships;
        public SavedParents[] parentage;
        public SavedHousehold[] households;
        public long lastEventId;
        public double journalTime;
        public SavedResidentFact[] facts;
    }

    [Serializable] public class SavedCharacterMemory
    {
        public SavedHygiene hygiene;
        public string id;
        public string[] traits;
        public double[] acquiredHistory;
        public int acquiredMilestonesOpened;
        public SavedAcquiredTrait[] acquiredTraits;
        public SavedActivityRecord[] history;
        public SavedRumorMemory[] memories;
        public SavedMoodImpression[] impressions;
    }
    [Serializable] public sealed class SavedVisitingCharacter : SavedCharacterMemory
    {
        public CharacterAllegiance allegiance;
        public SavedResidentNeed[] needs;
    }
    [Serializable] public sealed partial class SavedResident : SavedCharacterMemory
    {
        public string startingBackground;
        public string[] aptitudes;
        public static void ValidateStationAssignments(IEnumerable<string> claimedResidents, SavedResident[] residents,
            string workKind, Func<string, bool> assignedElsewhere)
        {
            var assigned = new HashSet<string>(StringComparer.Ordinal);
            foreach (string worker in claimedResidents)
                if (!assigned.Add(worker) || assignedElsewhere(worker))
                    throw new ArgumentException("Resident assigned to multiple stations: " + worker);
            if (residents != null)
                foreach (var row in residents)
                    if (row.stationWorkKind == workKind && (row.disabled || !assigned.Remove(row.id)))
                        throw new ArgumentException("Resident lacks saved " + workKind + " assignment: " + row.id);
            if (assigned.Count != 0)
                throw new ArgumentException("Saved " + workKind + " claim lacks resident duty: " + string.Join(", ", assigned));
        }

        public string activityId, table, food;
        public SavedWorkPriority[] workPriorities;
        public ResidentScheduleSlot[] schedule;
        public string stationWorkKind;
        public SavedResidentWorkToken[] resumedWork;
        public bool reconsiderWork;
        public bool restaurantMeal;
        public double mealSeconds;
        public bool naturalIntake;
        public int naturalBankX, naturalBankY;
        public bool disabled;
        public string service, supply;
        public bool usingFacility;
        public double usedSeconds;
        public long activitySerial;
        internal bool HasVisit => !string.IsNullOrEmpty(service) || !string.IsNullOrEmpty(supply) || usingFacility || usedSeconds != 0;
        public double hunger; // Read only when migrating version 7–9 checkpoints.
        public SavedResidentNeed[] needs;
        public int meals, playSessions, workOrders, evacuations;
        public string fixationCause;
        public SavedDistress[] distress;
        public int evacuationOrigin; // Row-major cell index plus one. Zero means no active evacuation.
        public bool sheltering;
        internal bool HasMeal => naturalIntake || restaurantMeal || mealSeconds != 0 || !string.IsNullOrEmpty(table) || !string.IsNullOrEmpty(food);
    }

    [Serializable] public sealed class SavedResidentNeed
    {
        public string id;
        public double value;
    }

    [Serializable] public sealed class SavedDistress
    {
        public string cause;
        public double elapsed;
        public double[] remaining;
    }

    [Serializable] public sealed class SavedResidentAffinity
    {
        public string first, second;
        public int affinity, reverseAffinity;
        public bool directional;
        public AffinityCause forwardCause, reverseCause;
        public PartnershipStage stage;
        public bool affair;
        public int sharedNights, hospitalityMeetings;
        public bool contactHistoryRecorded, personalContact;
    }

    [Serializable] public sealed class SavedHousehold
    {
        public string id;
        public string[] members;
    }

    public sealed partial class ResidentSystem
    {
        internal ResidentCheckpoint Capture()
        {
            var saved = new ResidentCheckpoint
            {
                hasAptitudes = aptitudePool != null,
                routineId = routine?.Id, clock = clock, breakdownRandom = breakdownRandom, familyRandom = familyRandom, affairRandom = affairRandom,
                lastEventId = lastEventId, journalTime = journalTime,
                actors = new SavedResident[order.Count + dormant.Count + expedition.Count + capturedResidents.Count], relationships = new SavedResidentAffinity[relationships.Count]
            };
            int index = 0;
            var facts = new Dictionary<long, SavedResidentFact>();
            foreach (var actor in order) saved.actors[index++] = CaptureActor(actor, false, facts);
            foreach (var actor in expedition.Values) saved.actors[index++] = CaptureActor(actor, false, facts);
            foreach (var actor in capturedResidents.Values) saved.actors[index++] = CaptureActor(actor,false,facts);
            foreach (var actor in dormant.Values) saved.actors[index++] = CaptureActor(actor, true, facts);
            var visitors = new List<SavedVisitingCharacter>();
            foreach (var pair in profiles)
            {
                if (pair.Value.Allegiance == CharacterAllegiance.Ally) continue;
                var row = new SavedVisitingCharacter { id = pair.Key, allegiance = pair.Value.Allegiance,
                    hygiene = pair.Value.Hygiene.Capture(journalTime, routine?.Hygiene),
                    traits = pair.Value.Traits.Capture(), needs = pair.Value.Needs?.Capture(), impressions = pair.Value.Impressions.Capture() };
                pair.Value.AcquiredTraits.Capture(row);
                pair.Value.Journal?.Capture(row, facts, journalTime);
                visitors.Add(row);
            }
            saved.visitors = visitors.ToArray();
            saved.facts = new SavedResidentFact[facts.Count];
            facts.Values.CopyTo(saved.facts, 0);
            index = 0;
            relationships.VisitBonds((first, second, score, reverse, stage, nights, affair) =>
            {
                var contact = relationships.ReadContactHistory(first, second);
                saved.relationships[index++] = new SavedResidentAffinity
                { first = first, second = second, affinity = score, stage = stage, sharedNights = nights, affair = affair,
                    directional = true, reverseAffinity = reverse,
                    forwardCause = relationships.LastChange(first, second), reverseCause = relationships.LastChange(second, first),
                    contactHistoryRecorded = true, hospitalityMeetings = contact.HospitalityMeetings, personalContact = contact.Personal };
            });
            saved.households = new SavedHousehold[relationships.Households.Count];
            index = 0;
            relationships.Households.Visit((id, members) =>
            {
                var copy = new string[members.Count];
                for (int i = 0; i < copy.Length; i++) copy[i] = members[i];
                saved.households[index++] = new SavedHousehold { id = id, members = copy };
            });
            saved.parentage = relationships.CaptureParentage();
            CaptureFamilyNews(saved);
            CaptureSleepingPlaces(saved);
            return saved;
        }

        private SavedResident CaptureActor(ResidentAgent actor, bool disabled, Dictionary<long, SavedResidentFact> facts)
        {
            var profile = profiles[actor.Id];
            var row = new SavedResident
            {
                startingBackground = profile.StartingBackground,
                hygiene = profile.Hygiene.Capture(journalTime, routine?.Hygiene),
                activitySerial = actor.ActivitySerial, schedule = actor.Schedule.Capture(), id = actor.Id, disabled = disabled, workPriorities = actor.WorkPolicy.Capture(), needs = actor.Needs.Capture(), meals = actor.Meals,
                traits = actor.Traits.Capture(),
                impressions = profile.Impressions.Capture(),
                playSessions = actor.PlaySessions, workOrders = actor.WorkOrders, evacuations = actor.Evacuations
            };
            var aptitudes = profile.Aptitudes;
            if (aptitudes.Count > 0)
            {
                row.aptitudes = new string[aptitudes.Count];
                for (int i = 0; i < aptitudes.Count; i++) row.aptitudes[i] = aptitudes[i].SkillId;
            }
            actor.Mood.Capture(row);
            row.resumedWork = actor.WorkResumption.Capture(StationWork, actor.Id);
            row.reconsiderWork = actor.ReconsiderWork;
            profile.AcquiredTraits.Capture(row);
            actor.Journal?.Capture(row, facts, journalTime);
            // Cancelling the final order can release its operator between resident ticks.
            if (actor.Activity?.Executor.CanCapture(this, actor) == true)
                actor.Activity?.Executor.Capture(actor, row);
            return row;
        }

        internal void Restore(ResidentCheckpoint saved, int version)
        {
            if (saved.hasAptitudes && aptitudePool == null)
                throw new ArgumentException("Missing work aptitude definitions for this save.");
            if (saved.actors == null || saved.relationships == null)
                throw new ArgumentException("Missing resident or relationship list.");
            if (version >= 45 && saved.households == null) throw new ArgumentException("Missing household list.");
            if (version >= 25)
            {
                if (saved.visitors == null) throw new ArgumentException("Missing visiting character list.");
                foreach (var visitor in saved.visitors)
                {
                    if (visitor == null || string.IsNullOrWhiteSpace(visitor.id) ||
                        visitor.allegiance != CharacterAllegiance.Neutral && visitor.allegiance != CharacterAllegiance.Hostile ||
                        Workers.TryObserveForRoutine(visitor.id, out _) || profiles.ContainsKey(visitor.id) ||
                        visitor.traits == null || routine == null && (visitor.traits.Length != 0 || visitor.history?.Length > 0 || visitor.memories?.Length > 0))
                        throw new ArgumentException("Invalid visiting character.");
                    RegisterVisitor(visitor.id, visitor.allegiance);
                    if (version >= 120) profiles[visitor.id].Hygiene.Restore(visitor.hygiene, saved.journalTime);
                    profiles[visitor.id].Traits.Restore(visitor.traits, visitor.allegiance);
                    EnsureAcquiredTraitModelLoaded();
                    profiles[visitor.id].AcquiredTraits.Restore(visitor, routine, acquiredTraitModel, profiles[visitor.id].Traits, visitor.allegiance);
                    profiles[visitor.id].Impressions.Restore(visitor.impressions);
                    if (version >= 57 && visitor.needs is { Length: > 0 })
                    {
                        if (routine == null || visitor.needs.Length != routine.Needs.Length)
                            throw new ArgumentException("Invalid visiting character needs: " + visitor.id);
                        GetCharacterNeeds(visitor.id, profiles[visitor.id]).Restore(visitor.needs, false);
                    }
                    else if (version >= 57 && routine != null && routine.Needs.Length > 0)
                        throw new ArgumentException("Missing visiting character needs: " + visitor.id);
                    awaitingRole.Add(visitor.id);
                }
            }
            if (string.IsNullOrEmpty(saved.routineId))
            {
                if (saved.actors.Length != 0 || saved.relationships.Length != 0 || saved.households?.Length > 0 || saved.parentage?.Length > 0 || saved.clock != 0 ||
                    saved.lastEventId != 0 || saved.facts?.Length > 0 || saved.journalTime != 0)
                    throw new ArgumentException("Resident state has no routine definition.");
                RestoreSleepingPlaces(saved);
                return;
            }
            if (routine == null || saved.routineId != routine.Id ||
                !(saved.clock >= 0 && saved.clock < routine.WorkSeconds + routine.FreeSeconds))
                throw new ArgumentException("Invalid resident routine definition or clock.");
            if (version >= 12)
            {
                if (saved.breakdownRandom == 0) throw new ArgumentException("Invalid breakdown random state.");
                breakdownRandom = saved.breakdownRandom;
            }
            if (version >= 46)
            {
                if (saved.familyRandom == 0) throw new ArgumentException("Invalid family planning random state.");
                familyRandom = saved.familyRandom;
            }
            if (version >= 48)
                affairRandom = saved.affairRandom != 0 ? saved.affairRandom : throw new ArgumentException("Invalid romantic incident random state.");
            clock = saved.clock;
            foreach (var row in saved.actors)
            {
                if (row == null || !Workers.TryObserveForRoutine(row.id, out var worker) || agents.ContainsKey(row.id) ||
                    dormant.ContainsKey(row.id) ||
                    row.meals < 0 || row.playSessions < 0 || row.workOrders < 0 || row.evacuations < 0)
                    throw new ArgumentException("Invalid resident, needs, or dispatch ownership.");
                if (row.naturalIntake && (version < 94 || row.disabled || !grid.Contains(new Spatial.CellCoord(row.naturalBankX, row.naturalBankY)) ||
                    !(routine.FindActivity(row.activityId, out _)?.Executor is ResidentConsumeExecutor)) ||
                    !row.naturalIntake && (row.naturalBankX != 0 || row.naturalBankY != 0))
                    throw new ArgumentException("Invalid natural intake intent: " + row.id);
                if (row.restaurantMeal && (version < 23 || row.disabled || string.IsNullOrWhiteSpace(row.table) ||
                    string.IsNullOrWhiteSpace(row.food) || !(routine.FindActivity(row.activityId, out _)?.Executor is IResidentServing)))
                    throw new ArgumentException("Restaurant order without a matching resident meal: " + row.id);
                if (row.HasVisit && (version < 16 || row.disabled || row.HasMeal ||
                    !(routine.FindActivity(row.activityId, out _)?.Executor is IResidentFacilityUse)))
                    throw new ArgumentException("Facility reservation without a matching activity: " + row.id);
                ResidentAgent actor;
                if (row.disabled)
                {
                    if (!string.IsNullOrEmpty(row.activityId) || row.HasMeal)
                        throw new ArgumentException("A disabled resident still owns an activity: " + row.id);
                    actor = CreateAgent(worker);
                    dormant.Add(row.id, actor);
                }
                else
                {
                    if (!Enroll(row.id, true)) throw new ArgumentException("Invalid resident dispatch ownership: " + row.id);
                    actor = agents[row.id];
                }
                var needs = version >= 10 ? row.needs :
                    new[] { new SavedResidentNeed { id = "need:hunger", value = row.hunger } };
                actor.Traits.Restore(version < 24 ? Array.Empty<string>() :
                    row.traits ?? throw new ArgumentException("Missing resident trait IDs for " + row.id), CharacterAllegiance.Ally);
                EnsureAcquiredTraitModelLoaded();
                profiles[row.id].AcquiredTraits.Restore(row, routine, acquiredTraitModel, actor.Traits, CharacterAllegiance.Ally);
                actor.Needs.Restore(needs, legacyDeficits: version < 35);
                if (version >= 120) profiles[row.id].Hygiene.Restore(row.hygiene, saved.journalTime);
                actor.WorkPolicy = defaultWorkPolicy.Restore(row.workPriorities);
                actor.WorkResumption.Restore(row.resumedWork, kind => TryGetStationOptions(kind, out _));
                actor.ReconsiderWork = row.reconsiderWork;
                actor.Schedule = version >= 91 ? new ResidentDaySchedule(row.schedule) : routine.DefaultSchedule;
                if (!string.IsNullOrEmpty(row.stationWorkKind) && row.activityId != ResidentStationDuty.Activity.Id)
                    throw new ArgumentException("Saved station claim has no station activity: " + row.id);
                if (row.activitySerial < 0) throw new ArgumentException("Invalid activity occurrence serial.");
                actor.ActivitySerial = row.activitySerial;
                actor.Meals = row.meals;
                actor.PlaySessions = row.playSessions;
                actor.WorkOrders = row.workOrders;
                actor.Evacuations = row.evacuations;
                var profile = profiles[row.id];
                profile.StartingBackground = string.IsNullOrEmpty(row.startingBackground) ? null : row.startingBackground;
                if (saved.hasAptitudes) profile.Aptitudes = aptitudePool.Restore(row.id, row.aptitudes);
                else if (row.aptitudes?.Length > 0 || row.aptitudeMood != 0)
                    throw new ArgumentException("Unexpected saved aptitude data for " + row.id);
                actor.Mood.Restore(row, profile.Aptitudes.Count == 0 ? null : aptitudePool.Bonuses);
                profiles[row.id].Impressions.Restore(row.impressions);
                if (!row.disabled) RestoreActivity(actor, row, version);
                if (actor.Mood.Episode is { } episode)
                {
                    if (episode.Cell.HasValue && !grid.Contains(episode.Cell.Value) ||
                        episode.Checked.HasValue && !grid.Contains(episode.Checked.Value))
                        throw new ArgumentException("Breakdown destination outside the saved world: " + row.id);
                    if (episode.HoldingSeat)
                    {
                        if (actor.Activity != null || !Services.HoldsSeat(actor.Id) || !Services.TryHoldSeat(episode.Target, actor.Id))
                            throw new ArgumentException("Missing saved breakdown seat: " + row.id);
                        actor.Target=episode.Target;actor.UsingFacility=true;
                    }
                }
                if (actor.Mood.Fixation != null && !actor.Responding &&
                    (actor.Activity != null && actor.Activity != actor.Mood.Fixation.Recovery && !actor.Activity.SurvivalCare && !IsEpisodeCare(actor,actor.Activity.Executor) ||
                    worker.HasAssignedWork && actor.Activity?.SurvivalCare != true &&
                    !(ClearingPreviousCargo(actor, actor.Mood.Episode) && worker.IsDeliveringCargo)))
                    throw new ArgumentException("Fixation still owns an unrelated job: " + row.id);
                if ((row.evacuationOrigin != 0 || row.sheltering) && actor.Escape == null)
                    throw new ArgumentException("Evacuation state without a refuge response: " + row.id);
            }
            foreach (var link in saved.relationships)
            {
                if (link == null || string.IsNullOrEmpty(link.first) || string.IsNullOrEmpty(link.second) ||
                    !(version >= 27 ? profiles.ContainsKey(link.first) : Workers.ContainsWorker(link.first)) ||
                    !(version >= 27 ? profiles.ContainsKey(link.second) : Workers.ContainsWorker(link.second)) ||
                    (version >= 44 && link.stage != PartnershipStage.None &&
                     (profiles[link.first].Allegiance != CharacterAllegiance.Ally || profiles[link.second].Allegiance != CharacterAllegiance.Ally)))
                    throw new ArgumentException("Invalid resident relationship participants.");
                // Version 44 encoded a married couple's shared household as partnership stage 3.
                bool legacyHousehold = version == 44 && (int)link.stage == 3;
                var stage = legacyHousehold ? PartnershipStage.Married : version >= 44 ? link.stage : PartnershipStage.None;
                if (!link.directional && link.reverseAffinity != 0)
                    throw new ArgumentException("Reverse affinity requires a directional relationship.");
                relationships.RestoreBond(link.first, link.second, link.affinity, stage, link.sharedNights, link.affair,
                    link.contactHistoryRecorded ? link.hospitalityMeetings : -1, link.personalContact,
                    link.directional ? link.reverseAffinity : (int?)null, link.forwardCause, link.reverseCause);
                if (legacyHousehold && !relationships.Households.TryForm(link.first, link.second))
                    throw new ArgumentException("Conflicting legacy household members.");
            }
            foreach (var link in saved.relationships)
                if (link.affair && !relationships.HasOutsideCommitment(link.first, link.second))
                    throw new ArgumentException("Saved affair requires an outside commitment.");
            if (version >= 45)
                foreach (var home in saved.households)
                {
                    if (home?.members == null) throw new ArgumentException("Missing household members.");
                    foreach (string member in home.members)
                        if (!IsAlliedResident(member)) throw new ArgumentException($"Unknown resident '{member}' in household '{home.id}'.");
                    relationships.Households.Restore(home.id, home.members);
                }
            relationships.RestoreParentage(saved.parentage, IsAlliedResident);
            // Legacy profiles have no aptitude roll. Wait for their family and personality to be available.
            if (!saved.hasAptitudes && aptitudePool != null)
                foreach (var row in saved.actors)
                    AssignAptitudes(row.id, profiles[row.id], null, relationships.TryReadParents(row.id, out _, out _)
                        ? AptitudeOrigin.Birth : AptitudeOrigin.Settlement);
            foreach (var actor in order)
            {
                var episode=actor.Mood.Episode;
                if (episode==null || !episode.ComfortHeld) continue;
                if (episode.Kind!=ResidentBreakdownKind.SeekComfort || episode.Completed || episode.Helper==actor.Id ||
                    !agents.TryGetValue(episode.Helper,out var helper) || helper.ComfortingResident!=null || helper.Activity!=null)
                    throw new ArgumentException("Invalid saved comfort helper: " + actor.Id);
                helper.ComfortingResident=actor.Id;
            }
            RestoreSleepingPlaces(saved);
            if (version >= 17) RestoreJournals(saved, version);
            RestoreFamilyNews(saved);
        }

        private List<ResidentAgent> legacyDependentActivities;

        private void RestoreActivity(ResidentAgent actor, SavedResident row, int version)
        {
            if (string.IsNullOrEmpty(row.activityId))
            {
                if (row.HasMeal) throw new ArgumentException("Meal without a resident activity: " + actor.Id);
                return;
            }
            bool emergency = false;
            var activity = row.activityId == ResidentStationDuty.Activity.Id ? ResidentStationDuty.Activity :
                routine.FindActivity(row.activityId, out emergency);
            if (activity == null) throw new ArgumentException("Unknown resident activity: " + row.activityId);
            bool allowed = actor.CanAct(activity.Executor);
            if (!allowed && version >= 50)
                throw new ArgumentException("Saved activity exceeds the resident's autonomy: " + row.id);
            if (!activity.Executor.Resume(this, actor, row)) return;
            actor.Activity = activity;
            if (!allowed) (legacyDependentActivities ??= new()).Add(actor);
            if (emergency)
            {
                actor.Responding = true;
                activeEmergencies++;
            }
        }

        // Restaurant orders and seats finish restoring after residents. Release them through their owners.
        internal void FinishLegacyAutonomyRestore()
        {
            if (legacyDependentActivities == null) return;
            foreach (var actor in legacyDependentActivities)
                if (actor.Activity != null) EndActivity(actor);
            legacyDependentActivities = null;
        }

        internal void CancelRestoredResidentMeal(string id)
        {
            if (id != null && agents.TryGetValue(id, out var actor) && actor.RestaurantMeal &&
                actor.Activity?.Executor is IResidentServing) EndActivity(actor);
        }
    }
}
