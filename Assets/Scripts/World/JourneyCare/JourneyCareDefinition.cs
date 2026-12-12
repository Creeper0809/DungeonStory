using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.JourneyCare
{
    public interface IJourneyCare
    {
        IReadOnlyList<JourneyCareDefinition> Definitions { get; }
        bool TryCamp(string party, out string reason);
        bool TryResume(string party, out string reason);
        bool TryRead(string party, out JourneyCareView view);
    }
    public readonly struct JourneySupply
    {
        public string Item { get; }
        public int UnitsPerPerson { get; }
        public string Procedure { get; }
        public JourneySupply(string item, int unitsPerPerson, string procedure = null)
        {
            if (string.IsNullOrWhiteSpace(item) || unitsPerPerson < 0) throw new ArgumentException("Invalid journey supply.");
            Item = item; UnitsPerPerson = unitsPerPerson; Procedure = procedure;
        }
    }
    public sealed class JourneyCareDefinition
    {
        public string PartyDefinition { get; }
        public IReadOnlyList<JourneySupply> Supplies { get; }
        public bool AutomaticCamp { get; }
        public double CheckSeconds { get; }
        public int PersonalCapacity { get; }
        public double RestEfficiency { get; }
        public JourneyCareDefinition(string partyDefinition, IReadOnlyList<JourneySupply> supplies,
            bool automaticCamp = true, double checkSeconds = 1, int personalCapacity = 25, double restEfficiency = 1)
        {
            if (string.IsNullOrWhiteSpace(partyDefinition) || supplies == null || !double.IsFinite(checkSeconds) || checkSeconds <= 0 ||
                personalCapacity <= 0 || !double.IsFinite(restEfficiency) || restEfficiency <= 0 || restEfficiency > 1) throw new ArgumentException("Invalid journey care profile.");
            var copy = new JourneySupply[supplies.Count]; var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < copy.Length; i++) { copy[i] = supplies[i]; if (copy[i].Item == null || !ids.Add(copy[i].Item)) throw new ArgumentException("Duplicate journey supply."); }
            PartyDefinition = partyDefinition; Supplies = Array.AsReadOnly(copy); AutomaticCamp = automaticCamp;
            CheckSeconds = checkSeconds; PersonalCapacity = personalCapacity; RestEfficiency = restEfficiency;
        }
    }
    public interface IJourneyTreatment
    {
        // True while running; End always releases an unspent material claim.
        bool Advance(double seconds, ref uint random);
        void End();
    }
    public interface IJourneyCareCharacters
    {
        bool IsDeployed(string actor);
        bool Exists(string actor);
        bool IsResident(string actor);
        bool CanAct(string actor);
        double CarryingFactor(string actor);
        bool TryReadResidentPack(string actor, out ITravelPack pack);
        bool NeedsServing(string actor, string item);
        bool TryServe(string actor, ITravelPack donor, string item);
        string SelectRest(string actor, bool force);
        bool AdvanceRest(string actor, string activity, double seconds, ref double elapsed, out bool completed);
        bool CanResumeRest(string activity, double elapsed, bool completed);
        bool NeedsTreatment(string patient, string procedure);
        bool CanTreat(string clinician, string procedure);
        IJourneyTreatment TryBeginTreatment(string clinician, string patient, ITravelPack donor, string procedure);
        void Record(string actor, string detail);
    }
    public readonly struct JourneyCareView
    {
        public string Party { get; }
        public bool Camping { get; }
        public int Resting { get; }
        public bool Treating { get; }
        public IReadOnlyList<InventoryStack> Supplies { get; }
        internal JourneyCareView(string party, bool camping, int resting, bool treating, InventoryStack[] supplies)
        { Party = party; Camping = camping; Resting = resting; Treating = treating; Supplies = Array.AsReadOnly(supplies); }
    }
}
