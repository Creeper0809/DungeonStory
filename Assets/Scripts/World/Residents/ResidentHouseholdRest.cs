using System;
using System.Collections.Generic;
using DungeonStory.World.Relationships;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public sealed partial class SavedResident
    {
        public double sharedRestRemaining, uncomfortableRestRemaining;
    }

    public sealed partial class ResidentCheckpoint
    {
        public SavedSleepingPlace[] sleepingPlaces;
        public SavedJointRest[] jointRests;
    }

    [Serializable] public sealed class SavedSleepingPlace
    {
        public string resident, bed;
    }

    [Serializable] public sealed class SavedJointRest
    {
        public string first, second;
        public string firstBed, secondBed;
        public bool firstFinished, secondFinished;
        public double overlap;
    }

    public sealed partial class ResidentSystem
    {
        private readonly Dictionary<string, string> assignedBeds = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> assignedPlaces = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ServiceLocation> sleepLocations = new(StringComparer.Ordinal);
        private long sleepLayout = -1;
        private uint familyRandom;
        internal AttemptConception Conceive { private get; set; }

        private bool ShareHousehold(string first, string second) =>
            TryReadHousehold(first, out var home) && TryReadHousehold(second, out var other) && home == other;
        internal Func<CellCoord, CellCoord, bool> ShareBedroom { private get; set; }
        internal Action<string, string, string> SleepingPlaceReleased { private get; set; }

        // The same resident keeps their taste across moves and reloads. No world RNG or per-tick rerolls.
        public double BedsideInterest(string resident, string item, string favoriteItem)
        {
            if (resident == null || item == null || !agents.ContainsKey(resident) ||
                !profiles.TryGetValue(resident, out var profile) || profile.Allegiance != CharacterAllegiance.Ally ||
                routine?.BedsidePreferences == null || !routine.BedsidePreferences.TryGetValue(item, out var rule)) return 0;
            uint taste = 2166136261u;
            void Mix(string value)
            {
                foreach (char ch in value) taste = unchecked((taste ^ ch) * 16777619u);
                taste = unchecked(taste * 16777619u);
            }
            Mix(resident);
            Mix(profile.StartingBackground ?? string.Empty);
            Mix(item);
            double interest = taste / 4294967296d + rule.influence * ReadPersonalityAxis(resident, rule.axis);
            if (item == favoriteItem) interest += 1;
            return Math.Max(0, interest - rule.minimum);
        }

        public void ReadSleepingPlaces(List<string> destination)
        {
            RefreshSleepingPlaces();
            destination.Clear();
            destination.AddRange(sleepLocations.Keys);
            destination.Sort(StringComparer.Ordinal);
        }

        public long SleepingAssignmentRevision { get; private set; }

        // A bed can stay assigned to a resident who is currently away or asleep elsewhere.
        public bool TryReadSleepingPlace(string facilityId, List<string> residents, out int capacity)
        {
            if (residents == null) throw new ArgumentNullException(nameof(residents));
            residents.Clear();
            capacity = 0;
            if (string.IsNullOrEmpty(facilityId)) return false;
            RefreshSleepingPlaces();
            if (!sleepLocations.TryGetValue(facilityId, out var place)) return false;
            capacity = place.Capacity;
            if (assignedPlaces.ContainsKey(facilityId))
                foreach (var pair in assignedBeds)
                    if (pair.Value == facilityId) residents.Add(pair.Key);
            residents.Sort(StringComparer.Ordinal);
            return true;
        }

        public string ReadAssignedSleepingPlace(string residentId)
        {
            if (assignedBeds.Count == 0 || residentId == null) return null;
            RefreshSleepingPlaces();
            return assignedBeds.TryGetValue(residentId, out var bed) ? bed : null;
        }

        public bool TryAssignSleepingPlace(string residentId, string facilityId, out string reason)
        {
            if (!AssignPlace(residentId, facilityId, out reason)) return false;
            // A partner without an assigned bed can take the other place. Keep existing sleeping arrangements.
            if (facilityId != null && sleepLocations[facilityId].Capacity > assignedPlaces[facilityId] &&
                TryReadPartnership(residentId, out var partner, out _) && !assignedBeds.ContainsKey(partner))
                AssignPlace(partner, facilityId, out _);
            return true;
        }

        private bool AssignPlace(string residentId, string facilityId, out string reason)
        {
            reason = null;
            if (residentId == null || (!agents.ContainsKey(residentId) && !dormant.ContainsKey(residentId)))
            { reason = "등록된 주민을 선택하세요."; return false; }
            RefreshSleepingPlaces();
            assignedBeds.TryGetValue(residentId, out var previous);
            if (previous == facilityId) return true;
            if (facilityId != null)
            {
                if (!sleepLocations.TryGetValue(facilityId, out var location))
                { reason = "현재 설치된 잠자리를 선택하세요."; return false; }
                if (assignedPlaces.TryGetValue(facilityId, out int used) && used >= location.Capacity)
                { reason = "이 잠자리의 정원이 찼습니다."; return false; }
            }
            if (previous != null) ReleasePlace(residentId, previous, moving: facilityId != null);
            if (facilityId != null)
            {
                assignedPlaces.TryGetValue(facilityId, out int count);
                assignedPlaces[facilityId] = count + 1;
                assignedBeds.Add(residentId, facilityId);
                SleepingAssignmentRevision++;
                // A transfer must see the new owner, and a rejected assignment must leave the old claim intact.
                if (previous != null) SleepingPlaceReleased?.Invoke(residentId, previous, facilityId);
            }
            return true;
        }

        private void ReleasePlace(string resident, string bed, bool moving = false)
        {
            if (!moving) SleepingPlaceReleased?.Invoke(resident, bed, null);
            EndRest(resident, false);
            assignedBeds.Remove(resident);
            SleepingAssignmentRevision++;
            if (--assignedPlaces[bed] == 0) assignedPlaces.Remove(bed);
        }

        private bool CanUseSleepingPlace(string residentId, string facilityId) =>
            !assignedPlaces.ContainsKey(facilityId) ||
            (assignedBeds.TryGetValue(residentId, out var home) && home == facilityId);

        private void RefreshSleepingPlaces()
        {
            if (routine == null || sleepLayout == Services.LayoutRevision) return;
            sleepLocations.Clear();
            var tags = new HashSet<string>(StringComparer.Ordinal);
            var locations = new List<ServiceLocation>();
            foreach (var activity in routine.Activities)
                if (activity.Executor is IResidentFacilityUse use && use.SleepingPlaceTag is string tag && tags.Add(tag))
                {
                    Services.ReadLocations(tag, locations);
                    foreach (var location in locations) sleepLocations.Add(location.Id, location);
                }
            List<string> removed = null;
            foreach (var entry in assignedBeds)
                if (!sleepLocations.ContainsKey(entry.Value)) (removed ??= new()).Add(entry.Key);
            if (removed != null)
                foreach (var resident in removed) ReleasePlace(resident, assignedBeds[resident]);
            sleepLayout = Services.LayoutRevision;
        }

        // Two entries point to the same encounter. Only slices actually spent asleep by both count.
        private sealed class JointRest
        {
            internal readonly ResidentAgent First, Second;
            internal double FirstAt = -1, SecondAt = -1, FirstSlice, SecondSlice, Overlap;
            internal bool FirstFinished, SecondFinished;
            internal readonly string FirstBed, SecondBed;
            internal JointRest(ResidentAgent first, ResidentAgent second, string firstBed, string secondBed)
            { First = first; Second = second; FirstBed = firstBed; SecondBed = secondBed; }

            internal void Record(ResidentAgent actor, double now, double used, bool completed)
            {
                if (actor == First)
                {
                    FirstAt = now; FirstSlice = used; FirstFinished = completed;
                    if (SecondAt == now) Overlap += Math.Min(SecondSlice, used);
                }
                else
                {
                    SecondAt = now; SecondSlice = used; SecondFinished = completed;
                    if (FirstAt == now) Overlap += Math.Min(FirstSlice, used);
                }
            }
        }
        private readonly Dictionary<string, List<JointRest>> resting = new(StringComparer.Ordinal);

        private bool InOwnBed(ResidentAgent actor, string bed) =>
            actor.UsingFacility && !actor.Worker.Paused && actor.Target == bed &&
            actor.Activity?.Executor is IResidentFacilityUse use && use.SleepingPlaceTag != null;

        private JointRest FindRest(ResidentAgent a, ResidentAgent b)
        {
            if (resting.TryGetValue(a.Id, out var current))
                foreach (var night in current)
                    if (night.First == b || night.Second == b) return night;
            return null;
        }

        private void AddRest(JointRest night)
        {
            Add(night.First.Id); Add(night.Second.Id);
            void Add(string id)
            {
                if (!resting.TryGetValue(id, out var list)) resting.Add(id, list = new());
                list.Add(night);
            }
        }

        private void RemoveRest(JointRest night)
        {
            Remove(night.First.Id); Remove(night.Second.Id);
            void Remove(string id)
            {
                var list = resting[id];
                list.Remove(night);
                if (list.Count == 0) resting.Remove(id);
            }
        }

        private bool SharesAssignedRoom(ResidentAgent a, ResidentAgent b, string bedA, string bedB) =>
            assignedBeds.TryGetValue(a.Id, out var first) && first == bedA &&
            assignedBeds.TryGetValue(b.Id, out var second) && second == bedB &&
            ShareHousehold(a.Id, b.Id) && ShareBedroom?.Invoke(sleepLocations[bedA].Cell, sleepLocations[bedB].Cell) == true;

        internal void ObserveRest(ResidentAgent actor, double used, bool completed)
        {
            string bed = actor.Target;
            if (bed == null) return;
            RefreshSleepingPlaces();
            if (!sleepLocations.TryGetValue(bed, out var here)) return;

            if (resting.TryGetValue(actor.Id, out var existing))
                for (int i = existing.Count - 1; i >= 0; i--)
                {
                    var n = existing[i];
                    if (actor == n.First ? n.FirstFinished : n.SecondFinished) RemoveRest(n);
                }

            bool partnered = TryReadPartnership(actor.Id, out var partner, out _);
            if (partnered && agents.TryGetValue(partner, out var spouse) && spouse.Target != bed && spouse.Target != null &&
                InOwnBed(spouse, spouse.Target) && sleepLocations.ContainsKey(spouse.Target) &&
                SharesAssignedRoom(actor, spouse, bed, spouse.Target)) Begin(spouse);
            if (here.Capacity >= 2)
                for (int slot = 0; slot < here.Capacity; slot++)
                {
                    string occupant = Services.SeatHolder(bed, slot);
                    if (occupant != null && occupant != actor.Id && agents.TryGetValue(occupant, out var mate) && InOwnBed(mate, bed))
                        Begin(mate);
                }

            if (!resting.TryGetValue(actor.Id, out var current)) return;
            for (int i = current.Count - 1; i >= 0; i--)
            {
                var night = current[i];
                bool first = actor == night.First;
                var mate = first ? night.Second : night.First;
                string otherBed = first ? night.SecondBed : night.FirstBed;
                bool sameBed = bed == otherBed;
                bool sameRoom = sleepLocations.ContainsKey(otherBed) && SharesAssignedRoom(actor, mate, bed, otherBed);
                if ((!sameBed && !sameRoom) || (!InOwnBed(mate, otherBed) && !(first ? night.SecondFinished : night.FirstFinished)))
                { RemoveRest(night); continue; }
                night.Record(actor, journalTime, used, completed);
                if (!night.FirstFinished || !night.SecondFinished) continue;
                if (night.Overlap + 1e-9 >= routine.MinimumSharedRest)
                {
                    if (partner == mate.Id)
                    {
                        if (sameRoom)
                        {
                            actor.Mood.CreditSharedRest();
                            mate.Mood.CreditSharedRest();
                            Publish(routine.SharedRestEvent, actor.Id, mate.Id, here.Cell, actor, mate);
                        }
                    }
                    if (sameBed && here.Capacity >= 2)
                    {
                        // Becoming lovers on this night first qualifies the pair on a later night.
                        bool lovers = partner == mate.Id || relationships.ReadIntimacy(actor.Id, mate.Id).HasAffair;
                        if (partner != mate.Id) CompleteNonpartnerRest(actor, mate, here.Cell);
                        if (lovers && Conceive?.Invoke(actor.Id, mate.Id, ref familyRandom) == true)
                            StartFamilyNews(actor.Id, mate.Id);
                    }
                }
                RemoveRest(night);
            }

            void Begin(ResidentAgent mate)
            {
                if (FindRest(actor, mate) == null) AddRest(new JointRest(actor, mate, bed, mate.Target));
            }
        }

        internal void EndRest(string resident, bool completed)
        {
            if (completed || !resting.TryGetValue(resident, out var current)) return;
            for (int i = current.Count - 1; i >= 0; i--) RemoveRest(current[i]);
        }

        private void CaptureSleepingPlaces(ResidentCheckpoint saved)
        {
            if (assignedBeds.Count == 0 && resting.Count == 0) return;
            RefreshSleepingPlaces();
            var beds = new List<SavedSleepingPlace>(assignedBeds.Count);
            foreach (var entry in assignedBeds) beds.Add(new SavedSleepingPlace { resident = entry.Key, bed = entry.Value });
            saved.sleepingPlaces = beds.ToArray();
            if (resting.Count == 0) return;
            var nights = new List<SavedJointRest>();
            foreach (var entry in resting)
            {
                foreach (var n in entry.Value)
                if (entry.Key == n.First.Id && n.Overlap > 0)
                    nights.Add(new SavedJointRest { first = n.First.Id, second = n.Second.Id, firstBed = n.FirstBed, secondBed = n.SecondBed, overlap = n.Overlap,
                        firstFinished = n.FirstFinished, secondFinished = n.SecondFinished });
            }
            saved.jointRests = nights.ToArray();
        }

        private void RestoreSleepingPlaces(ResidentCheckpoint saved)
        {
            foreach (var place in saved.sleepingPlaces ?? Array.Empty<SavedSleepingPlace>())
                if (place == null || string.IsNullOrEmpty(place.resident) || string.IsNullOrEmpty(place.bed) ||
                    assignedBeds.ContainsKey(place.resident) || !AssignPlace(place.resident, place.bed, out _))
                    throw new ArgumentException("Invalid or duplicate saved sleeping place.");
            if (saved.jointRests?.Length > 0) RefreshSleepingPlaces();
            foreach (var row in saved.jointRests ?? Array.Empty<SavedJointRest>())
            {
                string bedA = row?.firstBed ?? ReadAssignedSleepingPlace(row?.first);
                string bedB = row?.secondBed ?? ReadAssignedSleepingPlace(row?.second);
                if (row == null || !double.IsFinite(row.overlap) || row.overlap <= 0 || row.firstFinished && row.secondFinished ||
                    string.IsNullOrEmpty(row.first) || string.IsNullOrEmpty(row.second) || row.first == row.second ||
                    !agents.TryGetValue(row.first, out var a) || !agents.TryGetValue(row.second, out var b) ||
                    bedA == null || bedB == null || !sleepLocations.ContainsKey(bedA) || !sleepLocations.ContainsKey(bedB) ||
                    (bedA == bedB ? sleepLocations[bedA].Capacity < 2 :
                        !TryReadPartnership(a.Id, out var mate, out _) || mate != b.Id || !ShareHousehold(a.Id, b.Id)) ||
                    (!row.firstFinished && !InOwnBed(a, bedA)) || (!row.secondFinished && !InOwnBed(b, bedB)) ||
                    FindRest(a, b) != null)
                    throw new ArgumentException("Invalid sleeping partners in checkpoint.");
                var n = new JointRest(a, b, bedA, bedB) { Overlap = row.overlap, FirstFinished = row.firstFinished, SecondFinished = row.secondFinished };
                AddRest(n);
            }
        }
    }
}
