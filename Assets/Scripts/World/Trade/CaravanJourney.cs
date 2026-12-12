using System;
using DungeonStory.World.Spatial;
using DungeonStory.World.Travel;

namespace DungeonStory.World.Trade
{
    public enum CaravanJourneyPhase { Approaching, Visiting, Returning, Captured }
    public readonly struct CaravanJourneyView
    {
        public string Caravan { get; }
        public string Label { get; }
        public CaravanJourneyPhase Phase { get; }
        public TravelPartyView Party { get; }
        public string Problem { get; }
        internal CaravanJourneyView(string caravan, string label, CaravanJourneyPhase phase, TravelPartyView party, string problem)
        { Caravan = caravan; Label = label; Phase = phase; Party = party; Problem = problem; }
    }
    internal sealed partial class CaravanVisit
    {
        private ICaravanTravel travel;
        private string journeyCaravan, journeyParty, journeyProblem;
        private bool returning, returnRequested;
        internal bool OwnsParty(string id) => id != null && journeyParty == id;
        private System.Collections.Generic.IReadOnlyList<CaravanOffer> terms = Array.Empty<CaravanOffer>();
        internal void ConfigureTravel(ICaravanTravel port)
        { if (ActiveId != null || journeyParty != null) throw new InvalidOperationException("A caravan is already active."); travel = port ?? throw new ArgumentNullException(nameof(port)); }
        public bool TryReadJourney(out CaravanJourneyView view)
        {
            view = default;
            if (journeyParty == null || travel == null || !travel.TryRead(journeyParty, out var party)) return false;
            view = new CaravanJourneyView(journeyCaravan, catalog[journeyCaravan].Label,
                party.IsCaptive ? CaravanJourneyPhase.Captured : ActiveId != null ? CaravanJourneyPhase.Visiting : returning ? CaravanJourneyPhase.Returning : CaravanJourneyPhase.Approaching, party, journeyProblem); return true;
        }
        private void PrepareTerms(CaravanDefinition definition)
        {
            terms = definition.Offers;
            foreach (var offer in terms) quotes.Add((offer.Item, offer.Direction), new Quote(offer, offer.Units));
            PrepareCargo();
        }
        private bool TryBeginJourney(string id, CellCoord cell, out string reason)
        {
            if (journeyParty != null || ActiveId != null) { reason = "이미 이동하거나 방문 중인 상단이 있습니다."; return false; }
            if (!travel.TryDispatch(id, Sequence, out var party, out reason)) return false;
            journeyParty = party; journeyCaravan = id; entrance = cell;
            PrepareTerms(catalog[id]); returning = returnRequested = false; journeyProblem = null; return true;
        }
        internal void AdvanceJourney()
        {
            if (journeyParty == null) return;
            if (!travel.TryRead(journeyParty, out var party)) throw new InvalidOperationException("Caravan lost its travelling party.");
            if (party.CaptureSite != null)
            {
                journeyProblem = party.IsCaptive ? "상단이 포로로 붙잡혔습니다. 인원과 화물은 포획 장소·이송 부대에 남아 있습니다." : "구조된 상단이 이송 중입니다.";
                return;
            }
            // Encounter retreat changes the route at its owner. Preserve that outcome here.
            if (party.Destination == party.Origin) { returning = true; returnRequested = true; }
            if (returnRequested && !returning)
            {
                if (!travel.TryReturn(journeyParty, out journeyProblem)) return;
                returning = true; journeyProblem = null;
            }
            if (returning)
            {
                if (!travel.HasArrived(journeyParty)) return;
                if (!travel.TryEnd(journeyParty, out journeyProblem)) return;
                journeyParty = journeyCaravan = journeyProblem = null; returning = returnRequested = false;
                quotes.Clear(); terms = Array.Empty<CaravanOffer>(); RetireCargo(); return;
            }
            if (ActiveId != null || !travel.HasArrived(journeyParty)) return;
            if (underRaid()) { returnRequested = true; return; }
            if (!canArrive(entrance)) { journeyProblem = "입구가 막혀 상단이 기다리고 있습니다."; return; }
            if (!travel.TryPark(journeyParty, out journeyProblem)) return;
            ActiveId = journeyCaravan; journeyProblem = null;
        }
        internal void Evacuate()
        {
            if (ActiveId != null) EndVisit();
            if (journeyParty != null) returnRequested = true;
        }
        internal void ValidateTravel()
        {
            if (journeyParty != null)
                (travel ?? throw new ArgumentException("Missing caravan travel route.")).Validate(journeyCaravan, journeyParty, ActiveId != null, returning);
            ValidateFieldTrade();
        }
    }
}
