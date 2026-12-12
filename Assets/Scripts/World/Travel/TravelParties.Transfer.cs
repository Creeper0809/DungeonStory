using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Travel
{
    public sealed partial class TravelParties
    {
        // API: transfer is a transport command, never a character or inventory replacement.
        public bool CanTransfer(string id, HexCoord destination, out string reason)
        {
            if (advancing || notifying || world == null || id == null || !parties.TryGetValue(id, out var party))
                return Reject("전이할 여행 부대가 없습니다.", out reason);
            if (party.Hold != null || party.CaptureSite != null || party.Captured || party.Following != null)
                return Reject("전투·조우 중이거나 다른 부대에 붙잡힌 동안에는 전이할 수 없습니다.", out reason);
            if (party.Resting) return Reject("야영을 마친 뒤 전이하세요.", out reason);
            var from = party.Journey.Cell;
            if (party.Journey.Fraction != 0)
                return Reject("전이 지점의 칸에 도착해야 합니다.", out reason);
            if (from == destination || from != world.Home && destination != world.Home ||
                transferPoint == null || !transferPoint(from) || !transferPoint(destination))
                return Reject("본거지와 해금한 전이 지점 사이에서만 전이할 수 있습니다.", out reason);
            if (!HexJourney.TryCreate(world, destination, party.Journey.Destination, out _))
                return Reject("전이 후 기존 목적지로 이동할 수 없습니다.", out reason);
            reason = null; return true;
        }

        public bool TryTransfer(string id, HexCoord destination, out string reason)
        {
            if (!CanTransfer(id, destination, out reason)) return false;
            var party = parties[id];
            if (!HexJourney.TryCreate(world, destination, party.Journey.Destination, out var journey))
                throw new System.InvalidOperationException("Prepared transfer route changed.");
            var before = party.Journey.Cell;
            party.Journey = journey;
            // A teleport is not a swept movement across intervening cells.
            motions.RemoveAll(motion => motion.PartyId == id);
            arrivals.Clear(); OnCellReached(party, before, destination);
            notifying = true;
            try { foreach (var arrival in arrivals) CellReached?.Invoke(arrival); }
            finally { notifying = false; arrivals.Clear(); }
            reason = null; return true;
        }
    }
}
