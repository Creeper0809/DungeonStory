using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;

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
                (resident, bed, item) =>
                {
                    if (!Facilities.TryGetSnapshot(bed, out var place))
                        throw new InvalidOperationException("Missing attachment site: " + bed);
                    string detail = furnishingItemName == null ? "개인 소품 설치" : "개인 소품 설치 · " + furnishingItemName(item);
                    residentSimulation.RecordCharacterExperience(resident, detail, place.Cell);
                });
            residentSimulation.BindSleepingPlaceRelease((resident, bed, next) =>
                FacilitySimulation.ReleasePersonalAttachments(bed, resident, next));
        }

        private readonly Dictionary<string, int> availableDecorations = new(StringComparer.Ordinal);
        private readonly List<FacilityAttachmentSlotDefinition> freePersonalSlots = new();
        private long checkedAssignments;
        private double decorationDelay;

        private void AdvancePersonalFurnishings(double elapsed)
        {
            long revision = Residents.SleepingAssignmentRevision;
            if (revision == 0 || (revision == checkedAssignments && (decorationDelay -= elapsed) > 0)) return;
            checkedAssignments = revision;
            decorationDelay = 5;
            availableDecorations.Clear();
            var residents = Residents.EnrolledResidents;
            for (int n = 0; n < residents.Count; n++)
            {
                string resident = residents[n];
                string bed = Residents.ReadAssignedSleepingPlace(resident);
                if (bed == null) continue;
                FacilitySimulation.ReadFreePersonalSlots(bed, resident, freePersonalSlots);
                if (freePersonalSlots.Count == 0) continue;
                TryReadKinOrigin(resident, out _, out var favorite);
                string choice = null, position = null;
                double best = 0;
                foreach (var slot in freePersonalSlots)
                {
                    foreach (string item in slot.AllowedItems)
                    {
                        double interest = Residents.BedsideInterest(resident, item, favorite);
                        if (interest <= best || !Facilities.AcceptsCountedItem(item)) continue;
                        if (!availableDecorations.TryGetValue(item, out int available))
                            availableDecorations[item] = available = Construction.UncommittedStock(item);
                        if (available <= 0) continue;
                        best = interest;
                        choice = item;
                        position = slot.Id;
                    }
                }
                if (choice != null && Facilities.TryRequestPersonalAttachment(bed, resident, position, choice, out _))
                    availableDecorations[choice]--;
            }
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
