using System;
using System.Collections.Generic;

namespace DungeonStory.World.Relationships
{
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
        private readonly Dictionary<(string first, string second), (int score, PartnershipStage stage, int nights, bool affair)> bonds = new();
        private readonly Dictionary<(string first, string second), int> hospitalityMeetings = new();
        private readonly HashSet<(string first, string second)> personalContacts = new();
        private readonly Dictionary<string, string> partners = new(StringComparer.Ordinal);
        public HouseholdRegistry Households { get; } = new();

        private static (string, string) Pair(string a, string b) =>
            string.CompareOrdinal(a, b) <= 0 ? (a, b) : (b, a);

        public int AffinityBetween(string first, string second) =>
            bonds.TryGetValue(Pair(first, second), out var bond) ? bond.score : 0;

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
            Credit(visitor, staff, gain, null, false);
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

        // A single completed meeting can advance at most one milestone.
        public RelationshipMilestone CompleteSharedActivity(string first, string second, int gain, PartnershipRules rules, bool mutuallyInterested) =>
            Credit(first, second, gain, rules ?? throw new ArgumentNullException(nameof(rules)), mutuallyInterested);

        private RelationshipMilestone Credit(string first, string second, int gain, PartnershipRules rules, bool mutuallyInterested)
        {
            if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second) || first == second || gain < 0)
                throw new ArgumentException("Expected two distinct characters and non-negative affinity.");
            var key = Pair(first, second);
            if (rules != null) personalContacts.Add(key);
            if (gain == 0)
            {
                bonds.TryAdd(key, default);
                return RelationshipMilestone.None;
            }
            bonds.TryGetValue(key, out var bond);
            int score = (int)Math.Min(int.MaxValue, (long)bond.score + gain);
            var milestone = RelationshipMilestone.None;
            if (rules != null && (bond.stage == PartnershipStage.Married || mutuallyInterested) && (bond.stage != PartnershipStage.None ||
                (!partners.ContainsKey(first) && !partners.ContainsKey(second))))
                milestone = rules.AfterMeeting(bond.stage, score);
            if (milestone == RelationshipMilestone.Dating)
            {
                partners.Add(first, second);
                partners.Add(second, first);
                bond.stage = PartnershipStage.Dating;
            }
            else if (milestone == RelationshipMilestone.Married) bond.stage = PartnershipStage.Married;
            else if (milestone == RelationshipMilestone.HouseholdFormed && !Households.TryForm(first, second))
                milestone = RelationshipMilestone.None;
            bonds[key] = (score, bond.stage, bond.nights, bond.affair);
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
        }

        public void RecordRomanticSetback(string first, string second, int loss)
        {
            if (loss < 0) throw new ArgumentOutOfRangeException(nameof(loss));
            var pair = Pair(first, second);
            if (!bonds.TryGetValue(pair, out var bond)) return;
            bond.score = Math.Max(0, bond.score - loss);
            bonds[pair] = bond;
        }

        public int Count => bonds.Count;

        public void VisitBonds(Action<string, string, int, PartnershipStage, int, bool> visit)
        {
            foreach (var entry in bonds)
                visit(entry.Key.first, entry.Key.second, entry.Value.score, entry.Value.stage, entry.Value.nights, entry.Value.affair);
        }

        public void RestoreBond(string first, string second, int score, PartnershipStage stage, int nights = 0, bool affair = false, int hospitalityCount = -1, bool personal = false)
        {
            if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second) || string.CompareOrdinal(first, second) >= 0 ||
                score < 0 || hospitalityCount < -1 || stage < PartnershipStage.None || stage > PartnershipStage.Married ||
                (stage != PartnershipStage.None && (partners.ContainsKey(first) || partners.ContainsKey(second))) ||
                nights < 0 || (affair && (nights == 0 || stage != PartnershipStage.None)) ||
                !bonds.TryAdd((first, second), (score, stage, nights, affair)))
                throw new ArgumentException("Invalid or conflicting saved relationship.");
            var key = Pair(first, second);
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
