using System;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private Func<string, string> furnishingItemName;
        internal void ConfigurePersonalFurnishingNames(Func<string, string> resolve) =>
            furnishingItemName = resolve ?? throw new ArgumentNullException(nameof(resolve));
        private void BindPersonalFurnishings()
        {
            FacilitySimulation.BindPersonalAttachments(
                (resident, bed) => Residents.ReadAssignedSleepingPlace(resident) == bed,
                (resident, bed, item) => residentSimulation.RecordStationCompletion(resident,
                    furnishingItemName == null ? "개인 소품 설치" : "개인 소품 설치 · " + furnishingItemName(item)));
            residentSimulation.BindSleepingPlaceRelease((resident, bed) => FacilitySimulation.ReleasePersonalAttachments(bed, resident));
        }

        public bool TryRequestPersonalBedsideItem(string resident, string slot, string item, out string reason)
        {
            if (ticking || placements.IsNotifying) { reason = "월드가 처리 중입니다."; return false; }
            string bed = Residents.ReadAssignedSleepingPlace(resident);
            if (bed == null) { reason = "먼저 잠자리를 배정하세요."; return false; }
            return Facilities.TryRequestPersonalAttachment(bed, resident, slot, item, out reason);
        }

        public bool TryClearPersonalBedsideItem(string resident, string slot, bool pendingOnly, out string reason)
        {
            if (ticking || placements.IsNotifying) { reason = "월드가 처리 중입니다."; return false; }
            string bed = Residents.ReadAssignedSleepingPlace(resident);
            if (bed == null || !Facilities.TryClearPersonalAttachment(bed, resident, slot, pendingOnly))
            { reason = pendingOnly ? "취소할 개인 소품 요청이 없습니다." : "제거할 개인 소품이 없습니다."; return false; }
            reason = null; return true;
        }
    }
}
