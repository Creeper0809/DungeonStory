namespace DungeonStory.World.Travel
{
    public sealed partial class TravelParties
    {
        // Rest pauses movement without an encounter hold: opponents can still approach and intercept this party.
        public bool TryRest(string id, out string reason)
        {
            if (advancing || notifying || id == null || !parties.TryGetValue(id, out var party) ||
                party.Resting || party.Hold != null || party.CaptureSite != null)
                return Reject("조우에 붙잡히지 않은 활동 중인 부대만 야영할 수 있습니다.", out reason);
            party.Resting = true; Revision++; reason = null; return true;
        }
        public bool TryEndRest(string id, out string reason)
        {
            if (advancing || notifying || id == null || !parties.TryGetValue(id, out var party) || !party.Resting)
                return Reject("야영 중인 부대가 없습니다.", out reason);
            party.Resting = false; Revision++; reason = null; return true;
        }
    }
}
