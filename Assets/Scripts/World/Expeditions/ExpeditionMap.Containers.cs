using System;

namespace DungeonStory.World.Expeditions
{
    public sealed partial class ExpeditionMap
    {
        public bool IsContainerOpened(string id) => Phase == ExpeditionPhase.Siege && garrison != null && garrison.ContainerOpened(id);
        public bool TryReadContainer(string id, out FortContainerView view)
        {
            view = default;
            var container = Phase == ExpeditionPhase.Siege ? garrison?.FindContainer(id) : null;
            if (container == null) return false;
            var stock = new FortContainerStock[container.Items.Count];
            for (int i = 0; i < stock.Length; i++) stock[i] = new FortContainerStock(container.Items[i], garrison.AvailableInContainer(container, container.Items[i]));
            view = new FortContainerView(garrison.ContainerOpened(id), stock); return true;
        }

        public bool TryTakeFromContainer(string actor, string containerId, string item, int units, out string reason)
        {
            if (!acceptsCommands() || Phase != ExpeditionPhase.Siege || Mode != ExpeditionMode.Direct || IsWithdrawing)
                return Reject("현재 상자에 지시할 수 없습니다.", out reason);
            var member = troops.Find(candidate => candidate.Id == actor);
            var container = garrison.FindContainer(containerId);
            if (member == null || member.Entry == null || member.Down || container == null || units <= 0 || !container.Offers(item))
                return Reject("투입한 대원과 상자의 물품을 선택하세요.", out reason);
            var pack = (roster as IExpeditionPacks)?.Pack(actor);
            if (pack == null || pack.FreeUnits(item) <= 0) return Reject("가방에 이 물품을 넣을 여유가 없습니다.", out reason);
            if (garrison.AvailableInContainer(container, item) <= 0) return Reject("가져갈 수 있는 미예약 물품이 없습니다.", out reason);
            if (field.Route(member.Cell, container.Cell) == null) return Reject("현재 상자로 가는 길이 막혀 있습니다.", out reason);
            member.Container = containerId; member.Item = item; member.RequestedUnits = units;
            member.OpeningElapsed = 0; member.InteractionResult = null; member.Order = ExpeditionOrder.TakeFromContainer;
            RefreshViews(); reason = null; return true;
        }

        private void WorkContainer(SiegeMember member, double seconds)
        {
            var container = garrison.FindContainer(member.Container);
            if (container == null) throw new InvalidOperationException("The expedition lost its container target.");
            if (!garrison.ContainerOpened(container.Id))
            {
                member.OpeningElapsed += seconds;
                if (member.OpeningElapsed < container.OpenSeconds) return;
                garrison.OpenContainer(container.Id);
            }
            var pack = (roster as IExpeditionPacks)?.Pack(member.Id);
            int units = pack == null ? 0 : Math.Min(member.RequestedUnits,
                Math.Min(pack.FreeUnits(member.Item), garrison.AvailableInContainer(container, member.Item)));
            if (units <= 0 || !garrison.TakeFromContainer(container, member.Item, units, pack))
            { member.StopInteraction("수거 중단: 재고 또는 가방 여유가 없습니다."); return; }
            string result = container.Label + "에서 " + member.Item + " " + units + "개를 가져왔다.";
            member.StopInteraction(result);
            roster.Record(member.Id, result, (FortId, member.Cell));
        }
    }
}
