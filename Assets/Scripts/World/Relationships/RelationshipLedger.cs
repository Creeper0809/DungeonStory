using System;
using System.Collections.Generic;

namespace DungeonStory.World.Relationships
{
    public enum AffinityCause { None, SharedPlay, Hospitality, Comfort, Rejection, Witness }
    public enum PartnershipStage { None, Dating, Married }
    public enum RelationshipMilestone { None, Dating, Married, HouseholdFormed }

    public sealed class PartnershipRules
    {
        private readonly int datingAt, marriageAt, householdAt;

        public PartnershipRules(int datingAt, int marriageAt, int householdAt)
        {
            if (datingAt < 1 || marriageAt <= datingAt || householdAt <= marriageAt)
                throw new ArgumentException("Partnership thresholds must be positive and strictly increasing.");
            this.datingAt = datingAt;
            this.marriageAt = marriageAt;
            this.householdAt = householdAt;
        }

        internal RelationshipMilestone AfterMeeting(PartnershipStage stage, int affinity) => stage switch
        {
            PartnershipStage.None when affinity >= datingAt => RelationshipMilestone.Dating,
            PartnershipStage.Dating when affinity >= marriageAt => RelationshipMilestone.Married,
            PartnershipStage.Married when affinity >= householdAt => RelationshipMilestone.HouseholdFormed,
            _ => RelationshipMilestone.None
        };
    }

    public sealed partial class RelationshipLedger
    {
        private struct Bond
        {
            internal int forward, reverse, nights;
            internal AffinityCause forwardCause, reverseCause;
            internal PartnershipStage stage;
            internal bool affair;

            internal void Adjust(bool fromFirst, int delta, AffinityCause cause)
            {
                ref int score = ref (fromFirst ? ref forward : ref reverse);
                int next = (int)Math.Clamp((long)score + delta, int.MinValue, int.MaxValue);
                if (score == next) return;
                score = next;
                if (fromFirst) forwardCause = cause;
                else reverseCause = cause;
            }
        }
        private readonly Dictionary<(string first, string second), Bond> bonds = new();
        public long Revision { get; private set; }
        private readonly Dictionary<(string first, string second), int> hospitalityMeetings = new();
        private readonly HashSet<(string first, string second)> personalContacts = new();
        private readonly Dictionary<string, string> partners = new(StringComparer.Ordinal);
        public HouseholdRegistry Households { get; } = new();

        private static (string first, string second) Pair(string a, string b) =>
            string.CompareOrdinal(a, b) <= 0 ? (a, b) : (b, a);

        // The dictionary key is canonical. The observer is always the first argument of a query.
        public int AffinityBetween(string first, string second)
        {
            var pair = Pair(first, second);
            if (!bonds.TryGetValue(pair, out var bond)) return 0;
            return first == pair.first ? bond.forward : bond.reverse;
        }

        public AffinityCause LastChange(string observer, string other)
        {
            var pair = Pair(observer, other);
            if (!bonds.TryGetValue(pair, out var bond)) return AffinityCause.None;
            return observer == pair.first ? bond.forwardCause : bond.reverseCause;
        }

        public bool TryReadPartnership(string resident, out string partner, out PartnershipStage stage)
        {
            stage = PartnershipStage.None;
            partner = null;
            if (resident == null || !partners.TryGetValue(resident, out partner)) return false;
            stage = bonds[Pair(resident, partner)].stage;
            return true;
        }

        public void CreditHospitality(string visitor, string staff, int gain = 1)
        {
            Credit(visitor, staff, gain, null, false, AffinityCause.Hospitality);
            var key = Pair(visitor, staff);
            hospitalityMeetings.TryGetValue(key, out int count);
            hospitalityMeetings[key] = count < int.MaxValue ? count + 1 : count;
        }

        public (int HospitalityMeetings, bool Personal) ReadContactHistory(string first, string second)
        {
            var key = Pair(first, second);
            hospitalityMeetings.TryGetValue(key, out int count);
            return (count, personalContacts.Contains(key));
        }

        public void CreditComfort(string recipient, string helper, int gain) =>
            Credit(recipient, helper, gain, null, false, AffinityCause.Comfort);

        // A single completed meeting can advance at most one milestone.
        public RelationshipMilestone CompleteSharedActivity(string first, string second, int gain, PartnershipRules rules, bool mutuallyInterested) =>
            Credit(first, second, gain, rules ?? throw new ArgumentNullException(nameof(rules)), mutuallyInterested, AffinityCause.SharedPlay);

        private RelationshipMilestone Credit(string first, string second, int gain, PartnershipRules rules, bool mutuallyInterested, AffinityCause cause)
        {
            if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second) || first == second || gain < 0)
                throw new ArgumentException("Expected two distinct characters and non-negative affinity.");
            var key = Pair(first, second);
            if (cause != AffinityCause.Hospitality) personalContacts.Add(key);
            bonds.TryGetValue(key, out var bond);
            bond.Adjust(first == key.first, gain, cause);
            if (cause == AffinityCause.SharedPlay) bond.Adjust(second == key.first, gain, cause);
            var milestone = RelationshipMilestone.None;
            if (gain > 0 && rules != null && (bond.stage == PartnershipStage.Married || mutuallyInterested) && (bond.stage != PartnershipStage.None ||
                (!partners.ContainsKey(first) && !partners.ContainsKey(second))))
                milestone = rules.AfterMeeting(bond.stage, Math.Min(bond.forward, bond.reverse));
            if (milestone == RelationshipMilestone.Dating)
            {
                partners.Add(first, second);
                partners.Add(second, first);
                bond.stage = PartnershipStage.Dating;
            }
            else if (milestone == RelationshipMilestone.Married) bond.stage = PartnershipStage.Married;
            else if (milestone == RelationshipMilestone.HouseholdFormed && !Households.TryForm(first, second))
                milestone = RelationshipMilestone.None;
            bonds[key] = bond;
            Revision++;
            return milestone;
        }

        public bool HasLastingContact(string visitor) => !FindCasualContact(visitor, out _);

        public void ForgetCasualContact(string visitor)
        {
            if (!FindCasualContact(visitor, out var contact))
                throw new InvalidOperationException("Cannot erase a lasting relationship.");
            if (contact != null)
            {
                var key = Pair(visitor, contact);
                bonds.Remove(key);
                Revision++;
                hospitalityMeetings.Remove(key);
                personalContacts.Remove(key);
            }
        }

        private bool FindCasualContact(string visitor, out string contact)
        {
            contact = null;
            foreach (var entry in bonds)
            {
                var (a, b) = entry.Key;
                if (visitor != a && visitor != b) continue;
                if (entry.Value.nights > 0 || personalContacts.Contains(entry.Key) ||
                    !hospitalityMeetings.TryGetValue(entry.Key, out int meetings) || meetings > 1 || entry.Value.stage != PartnershipStage.None || contact != null) return false;
                contact = visitor == a ? b : a;
            }
            return true;
        }

        public (int Nights, bool HasAffair) ReadIntimacy(string first, string second)
        {
            bonds.TryGetValue(Pair(first, second), out var bond);
            return (bond.nights, bond.affair);
        }

        public bool HasOutsideCommitment(string first, string second) =>
            (partners.TryGetValue(first, out var a) && a != second) ||
            (partners.TryGetValue(second, out var b) && b != first);

        public void CompleteUnpartneredRest(string first, string second, bool beginAffair)
        {
            var pair = Pair(first, second);
            bonds.TryGetValue(pair, out var bond);
            if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second) || first == second ||
                bond.stage != PartnershipStage.None || (beginAffair && !HasOutsideCommitment(first, second)))
                throw new InvalidOperationException("Invalid nonpartner rest.");
            if (bond.nights < int.MaxValue) bond.nights++;
            bond.affair |= beginAffair;
            bonds[pair] = bond;
            Revision++;
        }

        public void RecordRomanticSetback(string first, string second, int loss, AffinityCause cause = AffinityCause.Rejection)
        {
            if (loss < 0) throw new ArgumentOutOfRangeException(nameof(loss));
            var pair = Pair(first, second);
            if (!bonds.TryGetValue(pair, out var bond)) return;
            if (cause is not (AffinityCause.Rejection or AffinityCause.Witness))
                throw new ArgumentOutOfRangeException(nameof(cause));
            bond.Adjust(first == pair.first, -loss, cause);
            bonds[pair] = bond;
            Revision++;
        }

        public int Count => bonds.Count;

        public void VisitBonds(Action<string, string, int, int, PartnershipStage, int, bool> visit)
        {
            foreach (var entry in bonds)
                visit(entry.Key.first, entry.Key.second, entry.Value.forward, entry.Value.reverse, entry.Value.stage, entry.Value.nights, entry.Value.affair);
        }

        public void RestoreBond(string first, string second, int score, PartnershipStage stage, int nights = 0, bool affair = false, int hospitalityCount = -1, bool personal = false,
            int? reverseAffinity = null, AffinityCause forwardCause = AffinityCause.None, AffinityCause reverseCause = AffinityCause.None)
        {
            if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second) || string.CompareOrdinal(first, second) >= 0 ||
                (!reverseAffinity.HasValue && (score < 0 || forwardCause != AffinityCause.None || reverseCause != AffinityCause.None)) ||
                forwardCause < AffinityCause.None || forwardCause > AffinityCause.Witness ||
                reverseCause < AffinityCause.None || reverseCause > AffinityCause.Witness ||
                hospitalityCount < -1 || stage < PartnershipStage.None || stage > PartnershipStage.Married ||
                (stage != PartnershipStage.None && (partners.ContainsKey(first) || partners.ContainsKey(second))) ||
                nights < 0 || (affair && (nights == 0 || stage != PartnershipStage.None)) ||
                !bonds.TryAdd((first, second), new Bond { forward = score, reverse = reverseAffinity ?? score,
                    forwardCause = forwardCause, reverseCause = reverseCause, stage = stage, nights = nights, affair = affair }))
                throw new ArgumentException("Invalid or conflicting saved relationship.");
            var key = Pair(first, second);
            Revision++;
            if (hospitalityCount >= 0) hospitalityMeetings.Add(key, hospitalityCount);
            // Older saves do not distinguish hospitality from personal history.
            if (personal || hospitalityCount < 0) personalContacts.Add(key);
            if (stage != PartnershipStage.None)
            {
                partners.Add(first, second);
                partners.Add(second, first);
            }
        }
    }
}
