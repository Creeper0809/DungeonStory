using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Industry
{
    public sealed partial class ShopSystem
    {
        // Both kinds of staffing use the station's single owner. Automatic ownership ends with the job.
        private readonly HashSet<string> automaticStaff = new(StringComparer.Ordinal);
        private readonly List<DiningKitchen> cookingOffers = new();
        private readonly List<string> checkoutOffers = new();
        private readonly HashSet<string> checkoutDemand = new(StringComparer.Ordinal);
        private DiningKitchen lastAutomaticKitchen;
        private readonly Func<string, IReadOnlyList<string>, int?> selectStaffTarget;
        private readonly List<DiningKitchen> staffKitchenCandidates = new();
        private readonly List<string> staffTargetCandidates = new();

        internal bool HasStationWork => cookingOffers.Count != 0 || !IsEvacuating && checkoutOffers.Count != 0;

        public bool CanYieldStaffForOrder(string resident,out string reason)
        {
            if(cooks.TryGetValue(resident,out var kitchen))
            {
                if(!automaticStaff.Contains(resident)){reason="시설의 고정 담당 배정을 먼저 해제하세요.";return false;}
                if(kitchen.Next?.Prepared==true){reason="들고 있는 음식을 먼저 전달해야 합니다.";return false;}
            }
            if(assignments.TryGetValue(resident,out var till))
            {
                if(!automaticStaff.Contains(resident)){reason="계산대의 고정 담당 배정을 먼저 해제하세요.";return false;}
                if(present.ContainsKey(till) && HasWaitingCustomer(till)){reason="진행 중인 계산 업무를 먼저 마쳐야 합니다.";return false;}
            }
            reason=null;return true;
        }

        public bool TryReadFixedStaff(string facilityId, out string residentId)
        {
            residentId = null;
            if (facilityId == null) return false;
            if (!TryReadCook(facilityId, out var holder) &&
                !(Station(facilityId, ShopStationKind.Checkout, out var checkout) &&
                  cashiers.TryGetValue(checkout.Id, out holder) && enrolled(holder))) return false;
            if (automaticStaff.Contains(holder)) return false;
            residentId = holder;
            return true;
        }

        public bool TryClearFixedStaff(string facilityId)
        {
            if (!TryReadFixedStaff(facilityId, out var resident)) return false;
            // Someone already carrying a dish finishes the delivery before giving up the station.
            if (cooks.TryGetValue(resident, out var kitchen) && (kitchen.Next?.Prepared == true || kitchen.Preparing) ||
                assignments.TryGetValue(resident, out var till) && present.ContainsKey(till) && HasWaitingCustomer(till))
                automaticStaff.Add(resident);
            else UnbindStaff(resident);
            RefreshWorkOffers();
            Revision++;
            return true;
        }

        private bool TryPinAutomaticStaff(string resident)
        {
            if (!automaticStaff.Remove(resident)) return false;
            Revision++;
            return true;
        }

        internal bool TryGetCommittedWorkKind(string resident, out string workId)
        {
            workId = null;
            if (!TryGetAssignedStation(resident, out _)) return false;
            workId = cooks.ContainsKey(resident) ? ResidentWorkKinds.Cooking : ResidentWorkKinds.Checkout;
            return true;
        }

        // Directed-work previews assume the caller releases this resident's old assignment before claiming.
        private bool CanClaimStaff(string resident, Func<string, bool> canReach, bool afterRelease = false) =>
            CanStaff(resident) && canReach != null && enrolled(resident) &&
            !residentMeals.ContainsKey(resident) && (afterRelease || holdsOtherStation?.Invoke(resident) != true);

        private bool CanClaimKitchen(string resident, DiningKitchen kitchen, Func<string, bool> canReach, bool afterRelease = false) =>
            CanClaimStaff(resident, canReach, afterRelease) && kitchen != null &&
            (kitchen.Cook == null || kitchen.Cook == resident) &&
            (afterRelease || !assignments.ContainsKey(resident) &&
                (!cooks.TryGetValue(resident, out var assigned) || assigned == kitchen)) && CanServe(kitchen, canReach);

        private bool TryClaimKitchen(string resident, DiningKitchen kitchen, Func<string, bool> canReach)
        {
            if (!CanClaimKitchen(resident, kitchen, canReach)) return false;
            if (kitchen.Cook == resident) return true;
            cookingOffers.Remove(kitchen);
            lastAutomaticKitchen = kitchen;
            BindCook(kitchen, resident);
            automaticStaff.Add(resident);
            return true;
        }

        private bool CanClaimCheckout(string resident, string station, Func<string, bool> canReach, bool afterRelease = false) =>
            !IsEvacuating && CanClaimStaff(resident, canReach, afterRelease) && station != null &&
            (afterRelease || !cooks.ContainsKey(resident) &&
                (!assignments.TryGetValue(resident, out var assigned) || assigned == station)) &&
            (!cashiers.TryGetValue(station, out var holder) || holder == resident) &&
            HasCheckoutDemand(station) && Station(station, ShopStationKind.Checkout, out _) && canReach(station);

        private bool TryClaimCheckout(string resident, string station, Func<string, bool> canReach)
        {
            if (!CanClaimCheckout(resident, station, canReach)) return false;
            if (assignments.ContainsKey(resident)) return true;
            checkoutOffers.Remove(station);
            BindCheckout(station, resident);
            automaticStaff.Add(resident);
            return true;
        }

        internal bool CanClaimSpecifiedStation(string resident, string kind, string station, Func<string, bool> canReach)
        {
            if (kind == ResidentWorkKinds.Cooking)
                return Station(station, ShopStationKind.Kitchen, out var kitchenStation) &&
                    kitchens.TryGetValue(kitchenStation, out var kitchen) && CanClaimKitchen(resident, kitchen, canReach, afterRelease: true);
            return kind == ResidentWorkKinds.Checkout && Station(station, ShopStationKind.Checkout, out var checkout) &&
                CanClaimCheckout(resident, checkout.Id, canReach, afterRelease: true);
        }

        internal bool TryClaimSpecifiedStation(string resident, string kind, string station, Func<string, bool> canReach)
        {
            if (kind == ResidentWorkKinds.Cooking)
                return Station(station, ShopStationKind.Kitchen, out var kitchenStation) &&
                    kitchens.TryGetValue(kitchenStation, out var kitchen) && TryClaimKitchen(resident, kitchen, canReach);
            return kind == ResidentWorkKinds.Checkout && Station(station, ShopStationKind.Checkout, out var checkout) &&
                TryClaimCheckout(resident, checkout.Id, canReach);
        }

        internal bool TryClaimStation(string resident, string workId, Func<string, bool> canReach)
        {
            if (!CanClaimStaff(resident, canReach)) return false;
            if (cooks.TryGetValue(resident, out var boundKitchen))
                return workId == ResidentWorkKinds.Cooking && TryClaimKitchen(resident, boundKitchen, canReach);
            if (assignments.TryGetValue(resident, out var till))
                return workId == ResidentWorkKinds.Checkout && TryClaimCheckout(resident, till, canReach);
            if (workId == ResidentWorkKinds.Cooking)
            {
                // Rotation breaks equal-cost ties. The actual worker's route chooses among
                // valid jobs before the kitchen takes ownership of the assignment.
                int start = lastAutomaticKitchen == null ? 0 : cookingOffers.IndexOf(lastAutomaticKitchen) + 1;
                staffKitchenCandidates.Clear(); staffTargetCandidates.Clear();
                for (int offset = 0; offset < cookingOffers.Count; offset++)
                {
                    int i = (start + offset) % cookingOffers.Count;
                    var kitchen = cookingOffers[i];
                    if (selectStaffTarget == null)
                    { if (TryClaimKitchen(resident, kitchen, canReach)) return true; }
                    else if (CanClaimKitchen(resident, kitchen, canReach) && TryGetKitchenTarget(kitchen, out var target))
                    { staffKitchenCandidates.Add(kitchen); staffTargetCandidates.Add(target); }
                }
                if (selectStaffTarget != null && staffTargetCandidates.Count > 0)
                {
                    int? selected = selectStaffTarget(resident, staffTargetCandidates);
                    if (selected.HasValue)
                    {
                        if ((uint)selected.Value >= (uint)staffKitchenCandidates.Count) throw new InvalidOperationException("Invalid staff target selection.");
                        return TryClaimKitchen(resident, staffKitchenCandidates[selected.Value], canReach);
                    }
                }
            }
            else if (workId == ResidentWorkKinds.Checkout)
            {
                for (int i = 0; i < checkoutOffers.Count; i++)
                    if (TryClaimCheckout(resident, checkoutOffers[i], canReach)) return true;
            }
            return false;
        }

        private bool CanServe(DiningKitchen kitchen, Func<string, bool> canReach)
        {
            if (!TryGetKitchenTarget(kitchen, out var target) || !canReach(target)) return false;
            var order = kitchen.Next;
            return order == null || order.Prepared || canReach(order.Table.Id);
        }

        private bool TryGetKitchenTarget(DiningKitchen kitchen, out string target)
        {
            target = null;
            if (!kitchen.Station.RequiresResident || !Live(kitchen.Station) || WaitingForKitchenPower(kitchen)) return false;
            if (kitchen.Station.BuffetTarget > 0)
            {
                if (kitchen.BatchMenu == null || !kitchen.Preparing && !facilities.CanStockServing(kitchen.Station.Id, kitchen.BatchMenu.Id)) return false;
                target = kitchen.Station.Id;
                return true;
            }
            var order = kitchen.Next;
            if (order == null || order.Unreachable || !Live(order.Table) ||
                IsEvacuating && !residentMeals.ContainsKey(order.Guest) ||
                !rooms.AreServiceConnected(order.Kitchen.Cell, order.Table.Cell)) return false;
            target = order.Prepared ? order.Table.Id : order.Kitchen.Id;
            return true;
        }

        // A prepared restaurant dish can still be delivered after a power cut.
        private bool WaitingForKitchenPower(DiningKitchen kitchen) =>
            (kitchen.BatchMenu != null || kitchen.Next is { Prepared: false }) &&
            facilities.CookingPowerFraction(kitchen.Station.Id) <= 0;

        private bool HasCheckoutDemand(string till) => checkoutDemand.Contains(till);

        private bool HasWaitingCustomer(string till) =>
            first.TryGetValue(till, out var guest) && guest.Checkout == till &&
            (guest.Phase == ShopPhase.Waiting || guest.Phase == ShopPhase.Paying);

        private void RefreshWorkOffers()
        {
            cookingOffers.Clear();
            foreach (var kitchen in kitchens.Values)
            {
                if (kitchen.Cook != null && !enrolled(kitchen.Cook)) UnbindStaff(kitchen.Cook);
                if (kitchen.Cook != null && automaticStaff.Contains(kitchen.Cook) && Live(kitchen.Station) && WaitingForKitchenPower(kitchen))
                    UnbindStaff(kitchen.Cook, keepPreparation: true);
                if (kitchen.Station.BuffetTarget > 0) SelectPrepBatch(kitchen);
                if (kitchen.Cook == null && TryGetKitchenTarget(kitchen, out _)) cookingOffers.Add(kitchen);
            }
            RefreshCheckoutOffers();
        }

        private void RefreshCheckoutOffers()
        {
            checkoutOffers.Clear();
            // A guest with a chosen till can summon staff while walking. Only an
            // arrival earns a ticket and a place in the payment queue (first).
            checkoutDemand.Clear();
            if (!IsEvacuating)
                foreach (var guest in customers)
                    if (guest.Checkout != null && (guest.Phase is ShopPhase.ToCheckout or ShopPhase.Waiting or ShopPhase.Paying) &&
                        !characters.IsDowned(guest.CharacterId))
                        checkoutDemand.Add(guest.Checkout);

            // Resolve the whole queue after all customers have stepped. A single
            // sale must not send the cashier away from the next waiting customer.
            foreach (var till in checkouts)
            {
                if (cashiers.TryGetValue(till.Id, out var cashier))
                {
                    if (!HasCheckoutDemand(till.Id)) ReleaseAutomaticClaim(cashier);
                }
                else if (HasCheckoutDemand(till.Id)) checkoutOffers.Add(till.Id);
            }
        }

        private void BindCheckout(string station, string resident)
        {
            assignments.Add(resident, station);
            cashiers.Add(station, resident);
            Revision++;
        }

        internal void ReleaseStationClaim(string resident)
        {
            if (resident == null) return;
            bool suspended = cooks.TryGetValue(resident, out var assignedKitchen) && assignedKitchen.Preparing &&
                Live(assignedKitchen.Station);
            if (automaticStaff.Contains(resident)) UnbindStaff(resident, keepPreparation: suspended);
            else if (cooks.TryGetValue(resident, out var kitchen))
            {
                if (!suspended) kitchen.CancelPreparation();
                if (kitchen.Next?.Prepared == true) InterruptDelivery(kitchen.Next);
                kitchen.Stand = null;
                kitchen.StationId = null;
            }
            else if (assignments.TryGetValue(resident, out var till)) present.Remove(till);
        }

        private void ReleaseAutomaticClaim(string resident)
        {
            if (resident != null && automaticStaff.Contains(resident)) UnbindStaff(resident);
        }

        internal bool TryCaptureCookingWork(string resident, out ResidentStationWorkToken token)
        {
            token = default;
            if (!cooks.TryGetValue(resident, out var kitchen) || !CanYieldStaffForOrder(resident, out _)) return false;
            string identity = kitchen.Preparing ? kitchen.WorkIdentity : kitchen.Next is { Prepared: false } order ? order.WorkIdentity : null;
            if (identity == null) return false;
            token = new ResidentStationWorkToken(ResidentWorkKinds.Cooking, kitchen.Station.Id, identity);
            return true;
        }
        internal bool HasCookingWork(string resident, in ResidentStationWorkToken token)
        {
            if (token.Kind != ResidentWorkKinds.Cooking || token.Station == null ||
                !Station(token.Station, ShopStationKind.Kitchen, out var station) || !kitchens.TryGetValue(station, out var kitchen) || !Live(station)) return false;
            if (kitchen.Preparing && kitchen.WorkIdentity == token.Work) return true;
            foreach (var order in kitchen.Queue) if (!order.Prepared && order.WorkIdentity == token.Work) return true;
            return false;
        }
        internal bool TryResumeCookingWork(string resident, in ResidentStationWorkToken token, Func<string, bool> canReach)
        {
            if (!HasCookingWork(resident, token) || !Station(token.Station, ShopStationKind.Kitchen, out var station)) return false;
            var kitchen = kitchens[station];
            string current = kitchen.Preparing ? kitchen.WorkIdentity : kitchen.Next?.WorkIdentity;
            return current == token.Work && TryClaimKitchen(resident, kitchen, canReach);
        }

        private void UnbindStaff(string resident, bool keepPreparation = false)
        {
            if (cooks.TryGetValue(resident, out var kitchen))
            {
                if (!keepPreparation) kitchen.CancelPreparation();
                cooks.Remove(resident);
                if (kitchen.Next?.Prepared == true) InterruptDelivery(kitchen.Next);
                kitchen.Cook = null;
                kitchen.Stand = null;
                kitchen.StationId = null;
            }
            else if (assignments.Remove(resident, out var station))
            {
                cashiers.Remove(station);
                present.Remove(station);
            }
            automaticStaff.Remove(resident);
            Revision++;
        }
    }
}
