using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public readonly struct FacilityAttachmentView
    {
        public string SlotId { get; }
        public string DesiredItem { get; }
        public string AppliedItem { get; }
        public string Requester { get; }
        public bool Pending => DesiredItem != null && DesiredItem != AppliedItem;
        internal FacilityAttachmentView(string slot, string desired, string applied, string requester = null)
        { SlotId = slot; DesiredItem = desired; AppliedItem = applied; Requester = requester; }
    }
    public sealed partial class FacilitySimulation
    {
        public void ReleasePersonalAttachments(string facilityId, string requester, string nextBed = null) =>
            Facilities.ReleasePersonalAttachments(facilityId, requester, nextBed);
        public void ReadFreePersonalSlots(string bed, string resident, List<FacilityAttachmentSlotDefinition> free)
        {
            free.Clear();
            if (!Facilities.TryGet(bed, out var node) || !node.Operational ||
                node.Definition.Furnishing == null || node.HasPersonalAttachment(resident)) return;
            var slots = node.Definition.Furnishing.Slots;
            for (int i = 0; i < slots.Count; i++)
                if (slots[i].Ownership == AttachmentOwnershipScope.AssignedResident && node.IsAttachmentFree(slots[i].Id))
                    free.Add(slots[i]);
        }

        public void ValidatePersonalAttachments()
        {
            foreach (var node in Facilities.Snapshots)
                foreach (var attachment in Facilities.ReadAttachments(node.Id))
                    if (attachment.Requester != null && Facilities.PersonalAttachmentOwner?.Invoke(attachment.Requester, node.Id) != true)
                        throw new ArgumentException("Personal attachment requester is not assigned to this bed: " + node.Id + "/" + attachment.SlotId);
        }
        public void BindPersonalAttachments(Func<string, string, bool> ownsPlace, Action<string, string, string> installed)
        {
            Facilities.PersonalAttachmentOwner = ownsPlace ?? throw new ArgumentNullException(nameof(ownsPlace));
            Facilities.PersonalAttachmentInstalled = installed ?? throw new ArgumentNullException(nameof(installed));
        }
        public IRoomArrangementQuery CreateRoomArrangementQuery(RoomMap rooms, NavigationService navigation)
        {
            if (navigation == null) throw new ArgumentNullException(nameof(navigation));
            if (rooms == null) throw new ArgumentNullException(nameof(rooms));
            var policy = new TraversalPolicy();
            long layout = -1, furnishings = -1, traversal = -1;
            IReadOnlyList<RoomArrangementObject> cached = null;
            return new RoomArrangementQuery(rooms, () =>
            {
                long currentTraversal = navigation.GetTraversalRevision(policy);
                if (cached == null || layout != Facilities.LayoutRevision || furnishings != Facilities.FurnishingRevision || traversal != currentTraversal)
                {
                    cached = Facilities.ReadArrangementObjects(navigation, policy);
                    layout = Facilities.LayoutRevision; furnishings = Facilities.FurnishingRevision; traversal = currentTraversal;
                }
                return cached;
            });
        }
    }
    public sealed partial class FacilitySystem
    {
        private readonly HashSet<FacilityNode> furnishingWork = new();
        internal Func<string, string, bool> PersonalAttachmentOwner;
        internal Action<string, string, string> PersonalAttachmentInstalled;
        public long FurnishingRevision { get; private set; }
        internal void FurnishingChanged(FacilityNode node)
        { FurnishingRevision++; furnishingWork.Add(node); StockOrSeatingChanged(); }
        internal void ScheduleFurnishings(FacilityNode node) => furnishingWork.Add(node);
        public bool TryRequestAttachment(string facilityId, string slotId, string item) => TryRequestAttachment(facilityId, slotId, item, out _);
        public bool TryRequestAttachment(string facilityId, string slotId, string item, out string reason)
        {
            if (!TryGet(facilityId, out var node) || !node.Operational)
            { reason = "사용 가능한 시설이 필요합니다."; return false; }
            if (!IsRegisteredCountedItem(item))
            { reason = "부착은 등록된 수량형 품목만 지원합니다. 개별 실물은 아직 지원하지 않습니다."; return false; }
            return node.TryRequestAttachment(slotId, item, out reason);
        }
        public IReadOnlyList<FacilityAttachmentView> ReadAttachments(string facilityId) =>
            TryGet(facilityId, out var node) ? node.ReadAttachments() : Array.Empty<FacilityAttachmentView>();
        public bool TryRemoveAttachment(string facilityId, string slotId) => TryGet(facilityId, out var node) && node.ClearAttachment(slotId, false);
        public bool TryCancelAttachment(string facilityId, string slotId) => TryGet(facilityId, out var node) && node.ClearAttachment(slotId, true);
        public bool TryRequestPersonalAttachment(string facilityId, string requester, string slotId, string item, out string reason)
        {
            if (string.IsNullOrEmpty(requester) || PersonalAttachmentOwner?.Invoke(requester, facilityId) != true)
            { reason = "자신에게 배정된 잠자리가 필요합니다."; return false; }
            if (!TryGet(facilityId, out var node) || !node.Operational || !IsRegisteredCountedItem(item))
            { reason = "사용 가능한 잠자리와 등록된 수량형 소품이 필요합니다."; return false; }
            return node.TryRequestAttachment(slotId, item, out reason, requester);
        }
        public bool TryClearPersonalAttachment(string facilityId, string requester, string slotId, bool pendingOnly)
        {
            return !string.IsNullOrEmpty(requester) && PersonalAttachmentOwner?.Invoke(requester, facilityId) == true &&
                TryGet(facilityId, out var node) && node.ClearAttachment(slotId, pendingOnly, requester);
        }
        internal void ReleasePersonalAttachments(string facilityId, string requester, string nextBed)
        {
            if (!TryGet(facilityId, out var previous)) return;
            var moves = previous.ReleasePersonalAttachments(requester, nextBed != null);
            if (moves == null || PersonalAttachmentOwner?.Invoke(requester, nextBed) != true ||
                !TryGet(nextBed, out var next) || !next.Operational || next.Definition.Furnishing == null) return;
            foreach (var move in moves)
            {
                foreach (var slot in next.Definition.Furnishing.Slots)
                {
                    if (slot.Ownership != AttachmentOwnershipScope.AssignedResident || !next.IsAttachmentFree(slot.Id)) continue;
                    if (next.TryRequestAttachment(slot.Id, move.item, out _, requester, move.source)) break;
                }
            }
        }
        private void AdvanceFurnishings()
        {
            if (furnishingWork.Count == 0) return;
            var batch = new List<FacilityNode>(furnishingWork); furnishingWork.Clear();
            foreach (var node in batch)
                if (TryGet(node.Id, out var current) && ReferenceEquals(current, node)) node.AdvanceFurnishings();
        }
        internal IReadOnlyList<RoomArrangementObject> ReadArrangementObjects(NavigationService navigation, TraversalPolicy policy)
        {
            var result = new List<RoomArrangementObject>();
            foreach (var node in nodes)
            {
                var furnishing = node.Definition.Furnishing;
                var shape = node.Definition.ShapeAt(node.Rotation); var cells = new List<CellCoord>();
                bool accessible = false;
                for (int i = 0; i < shape.Count; i++)
                {
                    var offset = shape.GetOffset(i); var cell = new CellCoord(node.Cell.X + offset.X, node.Cell.Y + offset.Y);
                    cells.Add(cell);
                    if (node.ContainsWorkCell(cell) && navigation.CanOccupy(cell, policy)) accessible = true;
                }
                var interior = furnishing == null ? node.Cell : node.Definition.WorldCell(node.Cell, node.Rotation, furnishing.InteriorLocalCell);
                result.Add(new RoomArrangementObject("facility:" + node.Id, node.Id, node.Definition.Id, interior, cells,
                    furnishing?.Tags ?? Array.Empty<string>(), node.Operational, accessible && node.Operational ? node.Definition.Seats : 0));
                node.AppendAppliedAttachments(result, interior, cells);
            }
            return result.AsReadOnly();
        }
    }
    internal sealed partial class FacilityNode
    {
        private sealed class Attachment
        {
            internal readonly FacilityAttachmentSlotDefinition Definition;
            internal string Desired, Applied, Requester, PickupFrom;
            internal StockReservation Claim;
            internal Attachment(FacilityAttachmentSlotDefinition definition) => Definition = definition;
        }
        private Dictionary<string, Attachment> attachments;
        private void EnsureAttachments()
        {
            if (attachments != null) return;
            attachments = new Dictionary<string, Attachment>(StringComparer.Ordinal);
            foreach (var slot in Definition.Furnishing?.Slots ?? Array.Empty<FacilityAttachmentSlotDefinition>()) attachments.Add(slot.Id, new Attachment(slot));
            stock.Changed += ScheduleFurnishingUpdate;
        }
        private void ScheduleFurnishingUpdate()
        {
            if (attachments == null) return;
            foreach (var entry in attachments.Values)
                if (entry.Desired != null || entry.Applied != null) { owner.FurnishingChanged(this); return; }
        }
        internal IReadOnlyList<FacilityAttachmentView> ReadAttachments()
        {
            var result = new List<FacilityAttachmentView>();
            if (attachments == null)
                foreach (var slot in Definition.Furnishing?.Slots ?? Array.Empty<FacilityAttachmentSlotDefinition>()) result.Add(new FacilityAttachmentView(slot.Id, null, null));
            else foreach (var entry in attachments.Values) result.Add(new FacilityAttachmentView(entry.Definition.Id, entry.Desired,
                entry.Claim.State == StockReservationState.Held ? entry.Applied : null, entry.Requester));
            return result.AsReadOnly();
        }
        internal bool HasPersonalAttachment(string resident)
        {
            if (attachments != null)
                foreach (var entry in attachments.Values)
                    if (entry.Requester == resident) return true;
            return false;
        }

        internal bool IsAttachmentFree(string slot) => attachments == null || attachments[slot].Desired == null;

        internal int InstalledUnits(string item)
        {
            int held = 0;
            if (attachments != null)
                foreach (var entry in attachments.Values)
                    if (entry.Applied == item && entry.Claim.State == StockReservationState.Held) held++;
            return held;
        }

        internal string PreferredPickup(string item)
        {
            if (attachments != null)
                foreach (var entry in attachments.Values)
                    if (entry.Desired == item && entry.PickupFrom != null) return entry.PickupFrom;
            return null;
        }

        internal bool TryRequestAttachment(string slot, string item, out string reason, string requester = null, string pickupFrom = null)
        {
            EnsureAttachments();
            if (slot == null || !attachments.TryGetValue(slot, out var entry) || !AllowsAttachment(entry.Definition, item) ||
                !Definition.AcceptsStockTarget(item, 1) || !AcceptsStockPolicy(item))
            { reason = "슬롯에 맞고 시설에 운반할 수 있는 품목이 필요합니다."; return false; }
            bool personalSlot = entry.Definition.Ownership == AttachmentOwnershipScope.AssignedResident;
            if (entry.Requester != null && entry.Requester != requester || personalSlot != (requester != null))
            { reason = "배정된 주민의 개인 소품 슬롯을 선택하세요."; return false; }
            if (entry.Desired == item) { reason = null; return true; }
            ReleaseAttachment(entry); entry.Desired = item; entry.Requester = requester; entry.PickupFrom = pickupFrom == Id ? null : pickupFrom;
            RefreshFurnishingTargets(); owner.FurnishingChanged(this); AdvanceFurnishings();
            reason = null; return true;
        }
        private static bool AllowsAttachment(FacilityAttachmentSlotDefinition slot, string item)
        { foreach (var allowed in slot.AllowedItems) if (allowed == item) return true; return false; }
        private static void ReleaseAttachment(Attachment entry)
        {
            if (entry.Applied != null && entry.Claim.State == StockReservationState.Held && !entry.Claim.Release())
                throw new InvalidOperationException("Cannot release installed attachment.");
            entry.Applied = null; entry.Claim = default;
        }
        internal bool ClearAttachment(string slot, bool pendingOnly, string requester = null)
        {
            if (attachments == null || slot == null || !attachments.TryGetValue(slot, out var entry) || entry.Requester != requester ||
                pendingOnly && (entry.Desired == null || entry.Desired == entry.Applied) || entry.Desired == null && entry.Applied == null) return false;
            entry.PickupFrom = null;
            if (pendingOnly) { entry.Desired = entry.Applied; if (entry.Desired == null) entry.Requester = null; }
            else { ReleaseAttachment(entry); entry.Desired = null; entry.Requester = null; }
            RefreshFurnishingTargets(); owner.FurnishingChanged(this); return true;
        }
        internal void AdvanceFurnishings()
        {
            if (attachments == null) return;
            bool changed = false;
            foreach (var entry in attachments.Values)
            {
                if (entry.Applied != null && entry.Claim.State != StockReservationState.Held)
                { entry.Applied = null; entry.Claim = default; changed = true; }
                if (entry.Desired == null || entry.Applied == entry.Desired) continue;
                if (Operational && stock.TryReserve("attachment:" + Id + ":" + entry.Definition.Id, entry.Desired, 1, out var claim))
                {
                    entry.Claim = claim; entry.Applied = entry.Desired; entry.PickupFrom = null; changed = true;
                    if (entry.Requester != null) owner.PersonalAttachmentInstalled?.Invoke(entry.Requester, Id, entry.Applied);
                }

            }
            RefreshFurnishingTargets();
            if (changed) owner.FurnishingChanged(this);

        }
        internal List<(string item, string source)> ReleasePersonalAttachments(string requester, bool moving)
        {
            if (attachments == null || string.IsNullOrEmpty(requester)) return null;
            List<(string, string)> moves = null;
            bool changed = false;
            foreach (var entry in attachments.Values)
            {
                if (entry.Requester != requester) continue;
                if (moving && entry.Desired != null)
                    (moves ??= new()).Add((entry.Desired, entry.Applied != null ? Id : entry.PickupFrom));
                ReleaseAttachment(entry);
                entry.Desired = entry.Requester = entry.PickupFrom = null;
                changed = true;
            }
            if (changed) { RefreshFurnishingTargets(); owner.FurnishingChanged(this); }
            return moves;
        }
        private void RefreshFurnishingTargets()
        {
            var needed = new List<(string item, int units)>();
            foreach (var entry in attachments.Values)
                if (entry.Desired != null) needed.Add((entry.Desired, 1));
            replenishment.RequireStock("furnishing", StockLoad.FromRequirements(needed, row => row));
        }
        private void AssignTargetWithFurnishings(string item, int target) => replenishment.AssignTarget(item, target);
        private void CopyTargetsWithFurnishings(List<KeyValuePair<string, int>> target) => replenishment.CopyStockTargets(target);
        internal SavedFacilityAttachment[] CaptureAttachments()
        {
            if (attachments == null) return null;
            var result = new List<SavedFacilityAttachment>();
            foreach (var entry in attachments.Values)
                if (entry.Desired != null || entry.Applied != null) result.Add(new SavedFacilityAttachment { slot = entry.Definition.Id,
                    desired = entry.Desired, applied = entry.Claim.State == StockReservationState.Held ? entry.Applied : null, requester = entry.Requester, pickupFrom = entry.PickupFrom });
            return result.ToArray();
        }
        internal void RestoreAttachments(SavedFacilityAttachment[] saved)
        {
            if (saved == null || saved.Length == 0) return;
            EnsureAttachments(); var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in saved)
            {
                // Unity JSON represents absent optional strings as empty strings.
                string desired = string.IsNullOrEmpty(row?.desired) ? null : row.desired;
                string applied = string.IsNullOrEmpty(row?.applied) ? null : row.applied;
                if (row == null || row.slot == null || !seen.Add(row.slot) || !attachments.TryGetValue(row.slot, out var entry) ||
                    desired == null && applied == null || desired != null && (!owner.IsRegisteredCountedItem(desired) || !AllowsAttachment(entry.Definition, desired) || !Definition.AcceptsStockTarget(desired, 1) || !AcceptsStockPolicy(desired)) ||
                    applied != null && (applied != desired || !owner.IsRegisteredCountedItem(applied) || !AllowsAttachment(entry.Definition, applied)))
                    throw new ArgumentException("Invalid saved attachment on " + Id);
                bool personalSlot = entry.Definition.Ownership == AttachmentOwnershipScope.AssignedResident;
                if (personalSlot != !string.IsNullOrEmpty(row.requester)) throw new ArgumentException("Invalid personal attachment requester on " + Id);
                if (!string.IsNullOrEmpty(row.pickupFrom))
                {
                    if (!personalSlot || applied != null || row.pickupFrom == Id)
                        throw new ArgumentException("Invalid personal attachment pickup on " + Id);
                    entry.PickupFrom = row.pickupFrom;
                }
                entry.Desired = desired; entry.Requester = string.IsNullOrEmpty(row.requester) ? null : row.requester;
                if (applied != null)
                {
                    if (!stock.TryReserve("attachment:" + Id + ":" + row.slot, applied, 1, out var claim)) throw new ArgumentException("Saved attachment has no physical stock: " + Id);
                    entry.Applied = applied; entry.Claim = claim;
                }
            }
            owner.FurnishingChanged(this);
        }
        internal void FinishRestoreAttachments() { if (attachments != null) RefreshFurnishingTargets(); }
        internal void AppendAppliedAttachments(List<RoomArrangementObject> output, CellCoord interior, IReadOnlyList<CellCoord> cells)
        {
            if (attachments == null) return;
            foreach (var entry in attachments.Values)
                if (entry.Applied != null && entry.Claim.State == StockReservationState.Held)
                    output.Add(new RoomArrangementObject("attachment:" + Id.Length + ":" + Id + ":" + entry.Definition.Id, null,
                        entry.Applied, interior, cells, entry.Definition.Tags, Operational, attachedToFacilityId: Id, slotId: entry.Definition.Id));
        }
    }
}
namespace DungeonStory.World.Persistence
{
    [Serializable] public sealed class SavedFacilityAttachment { public string slot, desired, applied, requester, pickupFrom; }
}
