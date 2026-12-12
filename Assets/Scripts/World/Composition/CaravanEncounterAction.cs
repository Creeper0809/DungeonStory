using DungeonStory.World.Encounters;
using DungeonStory.World.Trade;

namespace DungeonStory.World.Runtime
{
    internal sealed class CaravanEncounterAction : IEncounterAction
    {
        public string Id { get; }
        private readonly CaravanTrading trading;
        internal CaravanEncounterAction(string id, CaravanTrading trading) { Id = id; this.trading = trading; }
        public bool TryStart(EncounterContext context, out EncounterActionResult result, out string reason)
        {
            result = default;
            bool first = trading.OwnsParty(context.Facts.Decider.Id);
            string merchant = first ? context.Facts.Decider.Id : context.Facts.Other.Id;
            string partner = first ? context.Facts.Other.Id : context.Facts.Decider.Id;
            if (!trading.TryBeginFieldTrade(context.Id, merchant, partner, out reason)) return false;
            return TryRead(context, context.Id, out result, out reason);
        }
        public bool TryRead(EncounterContext context, string operationId, out EncounterActionResult result, out string reason)
        {
            result = default;
            if (operationId != context.Id || !trading.Market.TryReadFieldTrade(out var trade) || trade.Operation != operationId)
            { reason = "이 조우와 연결된 거래가 없습니다."; return false; }
            result = new EncounterActionResult(trade.Ended, operationId, trade.Ended ? "현장 거래를 마치고 각자의 여행을 재개한다." : "이동 상단과 현장에서 거래 중이다.");
            reason = null; return true;
        }
        public bool TryCancel(EncounterContext context, string operationId, out EncounterActionResult result, out string reason)
        {
            result = default;
            if (operationId != context.Id || !trading.Market.TryEndFieldTrade(operationId, out reason)) { reason = "종료할 현장 거래가 없습니다."; return false; }
            return TryRead(context, operationId, out result, out reason);
        }
    }
}
