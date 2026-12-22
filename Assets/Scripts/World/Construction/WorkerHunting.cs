using System;
using DungeonStory.World.Hauling;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    internal sealed partial class ConstructionWorker
    {
        private IHarvestNode hunted;
        private ConstructionSupply huntingSupply;
        private string wantedTool;
        private CellCoord stand;
        private bool hasStand;
        private double reconsiderStand;
        private GroundResourceField Field => system.Ground;
        private WildlifeState Quarry => hunted.Wild;
        private WildlifeProfile Kit => hunted.Definition.Life.Wildlife;
        private bool BorrowedBow => cargo.HauledProduct == Kit.Tool;

        internal bool HoldsBorrowedBow => hunted != null && BorrowedBow;
        internal string HuntingTool => hunted != null && Quarry.Hunter == Id && Quarry.Mood != WildlifeMood.Dead ? Kit.Tool : null;
        internal bool BagAvailableForRecovery(string tool)
        {
            ReadExpeditionCondition(out bool down, out _);
            return !down && cargo.Count(tool) > 0;
        }
        internal bool RestoreHuntingKit(bool borrowed)
        {
            if (!borrowed) return true;
            if (hunted == null || Kit.Ammunition == null || !cargo.IsIndividualProduct(Kit.Tool)) return false;
            deferredCargo = true;
            return true;
        }

        private bool ChooseHunt(IHarvestNode node)
        {
            var wild = node.Wild;
            if (wild.Busy || wild.AwaitingChange || wild.Retry > 0 || !Navigation.CanWalk || Field.Combat == null ||
                !Field.HuntArea(wild.LastSeen)) return false;
            bool dress = wild.Mood == WildlifeMood.Dead;
            PathResult route = null;
            double rate = 0;
            if (dress)
            {
                rate = Field.Combat.ButcheryRate(Id);
                if (rate <= 0) { capacityBlockedSearch = true; return false; }
                if (!Navigation.TryPlan(system.Travel, Cell, node.Area, out route, returnTo: Cell)) return false;
            }
            hunted = node;
            if ((!dress && (!FindGear() || !CanSupplyAmmunition())) || !Field.TryClaimHarvest(node, Id))
            {
                hunted = null; huntingSupply = null; wantedTool = null;
                return false;
            }
            Stage = ConstructionWorkerStage.Harvesting;
            targetArea = node.Area; Item = node.Item; Units = 0; SourceId = null;
            wild.Hunter = Id; wild.Reason = null;
            wild.Begin(HuntPhase.Approach, Field.HuntClock);
            if (dress)
            {
                int noFreight = 0;
                double remaining = WildlifeState.ButcheryWork(node.Definition) - wild.DressWork;
                PrepareFieldStop(node.Area, ref route, Math.Max(0, remaining) / rate, null, null, ref noFreight);
            }
            Navigation.SetPath(route);
            Field.ChangedHunt();
            return true;
        }

        internal void FinishHunt(IHarvestNode node)
        {
            if (hunted == node) ResetJob();
        }

        private void ReleaseHunt()
        {
            if (hunted == null) return;
            if (!Quarry.Busy && Quarry.Hunter == Id) Quarry.End();
            huntingSupply = null; wantedTool = null; hasStand = false; reconsiderStand = 0;
            packedForWork = false;
            hunted = null;
        }

        private void AbandonHunt(string reason, double retry = 8)
        {
            Quarry.Reason = reason; Quarry.Retry = retry;
            Quarry.AwaitingChange = Quarry.Mood is not (WildlifeMood.Dead or WildlifeMood.Hooked) &&
                (Quarry.Wait >= 6 || Quarry.Attempts >= 3 || Quarry.Outing >= 50 || Quarry.Search >= 6);
            Quarry.StalledAt = Quarry.LastSeen; Quarry.StalledGrid = system.Travel.GridRevision;
            ResetJob();
        }

        private bool FindGear()
        {
            wantedTool = null; huntingSupply = null;
            bool fish = hunted.Definition.Life.Swims;
            if (fish ? cargo.Available(Kit.Tool) == 0 : !BorrowedBow && !Field.Combat.Wearing(Id, Kit.Tool))
                wantedTool = Kit.Tool;
            else if (!fish && cargo.Available(Kit.Ammunition) == 0)
                wantedTool = Kit.Ammunition;
            if (wantedTool == null) return true;
            long cost = long.MaxValue;
            bool physical = cargo.IsIndividualProduct(wantedTool);
            if (FreeCarryUnits(wantedTool) > 0)
                foreach (var stock in system.Supplies)
                {
                    int available = physical ? stock.AvailableProducts(system, Id, wantedTool, UsableBow) : stock.Available(wantedTool);
                    if (available <= 0) continue;
                    foreach (var worker in workforce.Workers)
                        if (worker != this && worker.huntingSupply == stock && worker.wantedTool == wantedTool) available--;
                    if (available <= 0 || !Navigation.TryPlan(system.Travel, Cell, stock.Area, out var route) || route.Cost >= cost) continue;
                    cost = route.Cost; huntingSupply = stock;
                }
            if (huntingSupply != null) return true;
            Quarry.Reason = fish ? "줄작살 필요 · 장식품 작업대" :
                wantedTool == Kit.Tool ? "단궁 필요 · 대장장이 작업대" : "화살 필요 · 대장장이 작업대";
            return false;
        }

        private bool CanSupplyAmmunition()
        {
            if (Kit.Ammunition == null ||
                wantedTool != Kit.Tool || cargo.Available(Kit.Ammunition) > 0) return true;
            foreach (var supply in system.Supplies)
                if (supply.Available(Kit.Ammunition) > 0 &&
                    (supply == huntingSupply || Navigation.TryPlan(system.Travel, Cell, supply.Area, out _))) return true;
            Quarry.Reason = "화살 필요 · 대장장이 작업대";
            return false;
        }

        private static bool UsableBow(ItemInstanceView item) => item.Condition > 0;
        private bool TakeGear(ConstructionSupply supply, string item)
        {
            PickupReservation claim;
            int units = 1;
            if (cargo.IsIndividualProduct(item))
            {
                if (!supply.TryBorrowTool(Id, item, out claim)) return false;
            }
            else
            {
                if (item == Kit.Ammunition) units = Math.Min(6, Math.Min(FreeCarryUnits(item), supply.Available(item)));
                if (units < 1 || !supply.TryReserve(Id, item, units, out claim)) return false;
            }
            if (!claim.Collect(cargo, CarryFactor)) { claim.Release(); return false; }
            system.RecordMaterialCollected(Id, item, units, StockUse.Usable, Cell);
            PauseForItemHandling();
            return true;
        }

        private bool CollectHuntingGear(double seconds)
        {
            if (huntingSupply == null) return false;
            var stock = huntingSupply;
            if (!system.TryGetSupply(stock.Id, out var present) || present != stock)
            { AbandonHunt("보급처 없음"); return true; }
            var result = Navigation.Approach(system.Travel, stock.Area, ref seconds);
            if (result == MovementResult.Unreachable) { AbandonHunt("보급처에 갈 수 없음"); return true; }
            if (result != MovementResult.Arrived) return true;
            Navigation.SetPath(null);
            if (!TakeGear(stock, wantedTool) || !FindGear())
            { AbandonHunt(Quarry.Reason ?? "장비 보충 대기"); return true; }
            if (huntingSupply == null && workforce.FieldPolicy != null &&
                Navigation.TryPlan(system.Travel, Cell, (WorkArea)Quarry.LastSeen, out var trip))
                PackAt(stock, trip);
            return true;
        }

        private static double Separation(CellCoord from, CellCoord to)
        { double dx = to.X - from.X, dy = to.Y - from.Y; return Math.Sqrt(dx*dx + dy*dy); }

        private bool ShootingStand(CellCoord point, CellCoord target, bool fish, bool dangerous)
        {
            if (point == target || !Field.DryStand(point) || !Field.ClearShot(point, target, Id)) return false;
            if (fish && point.Y < target.Y) return false;
            if (dangerous)
            {
                int away = Math.Sign(point.X - target.X);
                var back = new CellCoord(point.X + away, point.Y);
                if (away == 0 || !Field.DryStand(back) || !system.Travel.Navigation.CanOccupy(back, Navigation.Policy) ||
                    !Field.ClearShot(point, back, Id)) return false;
            }
            return true;
        }

        private bool PlanStand(CellCoord goal, bool evade, double range)
        {
            bool swimming = hunted.Definition.Life.Swims;
            int radius = (int)Math.Ceiling(range);
            double best = double.PositiveInfinity;
            PathResult route = null;
            using (Navigation.BeginRouteSelection(system.Travel))
            {
                for (int x = -radius; x <= radius; x++)
                for (int y = swimming ? 0 : -2; y <= (swimming ? radius : 3); y++)
                {
                    var candidate = new CellCoord(goal.X + x, goal.Y + y);
                    if (!Field.DryStand(candidate) || !system.Travel.Navigation.CanOccupy(candidate, Navigation.Policy)) continue;
                    double distance = Separation(candidate, goal);
                    if (distance > range || distance < (Kit.Retaliates ? 4 : 1) || evade && distance <= Separation(Cell, goal)) continue;
                    if (!ShootingStand(candidate, goal, swimming, Kit.Retaliates)) continue;
                    if (!Navigation.TryPlan(system.Travel, Cell, WorkArea.ForStandingCell(candidate), out var path, returnTo: Cell)) continue;
                    double value = path.Cost + Math.Abs(distance - (swimming ? 2.5 : .7 * range)) * 85;
                    if (!swimming && distance < Kit.AlertRange) value += (Kit.AlertRange - distance) * 150;
                    if (value >= best) continue;
                    best = value; stand = candidate; route = path;
                }
            }
            if (route == null) return false;
            targetArea = WorkArea.ForStandingCell(stand);
            Navigation.SetPath(route);
            hasStand = true;
            return true;
        }

        private void AdvanceButchery(double seconds)
        {
            var wild = Quarry;
            if (!Field.HuntArea(hunted.Cell)) { AbandonHunt("작업 금지 구역"); return; }
            var move = Navigation.Approach(system.Travel, hunted.Area, ref seconds);
            if (move == MovementResult.Unreachable) { AbandonHunt("사체에 접근할 수 없음"); return; }
            if (move != MovementResult.Arrived || seconds <= 0) return;

            CheckHomeRoute();
            double rate = Field.Combat.ButcheryRate(Id);
            if (rate <= 0) { AbandonHunt("도축할 수 없는 상태"); return; }
            double total = WildlifeState.ButcheryWork(hunted.Definition);
            if (wild.Phase != HuntPhase.Dress)
            {
                wild.Origin = Cell;
                wild.Aim = hunted.Cell;
                wild.Begin(HuntPhase.Dress, Field.HuntClock - wild.DressWork / rate, total);
                Field.ChangedHunt();
            }
            // Work belongs to the carcass, even if its next worker has a different rate.
            wild.DressWork = Math.Min(total, wild.DressWork + seconds * rate);
            wild.Elapsed = wild.DressWork;
            if (wild.DressWork < total) return;
            if (!Field.TryLand(hunted, hunted.Cell, Id)) { AbandonHunt("손질 공간 부족"); return; }
            Field.Combat.CreditButchery(Id, total);
            ResetJob();
        }

        private void AdvanceHunt(double seconds)
        {
            var wild = Quarry;
            if (wild.Busy) return;
            if (wild.Mood == WildlifeMood.Dead) { AdvanceButchery(seconds); return; }
            if (CollectHuntingGear(seconds)) return;
            var profile = Kit;
            bool fish = hunted.Definition.Life.Swims;
            bool visible = Field.CanSeeWild(hunted.Cell);
            if (visible) { wild.LastSeen = hunted.Cell; wild.Search = 0; }
            var goal = wild.LastSeen;
            if (!Field.HuntArea(goal)) { AbandonHunt("작업 금지 구역"); return; }
            if (!visible && (wild.Search += seconds) > 6) { AbandonHunt("흔적 놓침"); return; }
            if (wild.Mood != WildlifeMood.Hooked && (wild.Outing += seconds) > 50) { AbandonHunt("추적 중단 · 귀환", 15); return; }
            if (wild.Attempts >= 3 && wild.Mood != WildlifeMood.Hooked)
            { AbandonHunt("다음 기회 대기", 15); return; }
            if (fish ? cargo.Available(profile.Tool) == 0 :
                !BorrowedBow && !Field.Combat.Wearing(Id, profile.Tool) || cargo.Available(profile.Ammunition) == 0)
            { if (!FindGear()) AbandonHunt(wild.Reason); return; }

            bool evade = visible && wild.Mood is WildlifeMood.Charge or WildlifeMood.Threat;
            double distance = Separation(Cell, goal);
            HuntingShot shot = default;
            if (!Field.Combat.TryPrepare(Id, profile, goal, 1, BorrowedBow, out shot))
            { AbandonHunt("장비 또는 건강 확인"); return; }
            reconsiderStand -= seconds;
            bool stale = !hasStand || reconsiderStand <= 0 && (!Field.DryStand(stand) || evade && stand == Cell ||
                    (!fish || wild.Mood == WildlifeMood.Hooked) &&
                    (Separation(stand, goal) > shot.Range || !Field.ClearShot(stand, goal, Id)));
            if (stale)
            {
                if (wild.Phase == HuntPhase.Aim) wild.Begin(HuntPhase.Approach, Field.HuntClock);
                if (reconsiderStand > 0 && !hasStand) return;
                reconsiderStand = .65;
                if (!PlanStand(goal, evade, shot.Range))
                {
                    wild.Reason = evade ? "퇴로 없음" : fish ? "물가 접근 대기" : "사선 확보 대기";
                    hasStand = false;
                    if ((wild.Wait += .65) >= (fish ? 12 : 6)) AbandonHunt(wild.Reason);
                    return;
                }
            }
            var move = Navigation.Approach(system.Travel, targetArea, ref seconds);
            if (move == MovementResult.Unreachable) { AbandonHunt("접근할 수 없음"); return; }
            if (move != MovementResult.Arrived || seconds <= 0 || !visible || evade) return;
            distance = Separation(Cell, goal);
            CheckHomeRoute();
            if (!ShootingStand(Cell, goal, fish, profile.Retaliates) || fish && !Field.IsShallow(goal) ||
                !Field.Combat.TryPrepare(Id, profile, goal, distance, BorrowedBow, out shot))
            {
                wild.Reason = fish && !Field.IsShallow(goal) ? "깊은 물" : "사격 기회 대기";
                if (wild.Phase != HuntPhase.Approach) wild.Begin(HuntPhase.Approach, Field.HuntClock);
                if ((wild.Wait += seconds) > (fish ? 12 : 6)) AbandonHunt(wild.Reason);
                return;
            }
            wild.Origin = Cell; wild.Aim = goal; wild.Reason = null;
            if (wild.Mood == WildlifeMood.Hooked)
            {
                wild.Hit = true;
                wild.Begin(HuntPhase.Reel, Field.HuntClock, .85); Field.ChangedHunt(); return;
            }
            if (wild.Phase != HuntPhase.Aim)
            { wild.Begin(HuntPhase.Aim, Field.HuntClock, shot.AimTime); Field.ChangedHunt(); }
            // Preserve the drawn fraction if a status effect changes during aim.
            if (wild.Duration != shot.AimTime)
            {
                wild.Elapsed = wild.Duration > 0 ? wild.Elapsed / wild.Duration * shot.AimTime : 0;
                wild.Duration = shot.AimTime;
                wild.Start = Field.HuntClock - wild.Elapsed;
            }
            wild.Elapsed += seconds;
            if (wild.Elapsed + 1e-8 < wild.Duration) return;
            // Track a moving animal while drawing. Release only on a clear crossing.
            double flight = Math.Max(.25, distance / shot.Speed);
            double stride = wild.Mood == WildlifeMood.Flee ? profile.FleeSeconds : hunted.Definition.Life.RoamSeconds;
            stride /= .5 + .5 * Math.Clamp(wild.Health / profile.Health, 0, 1);
            if (wild.Mood is WildlifeMood.Flee or WildlifeMood.Calm && hunted.MovedAt >= 0 &&
                wild.MoveSeconds < stride && wild.MoveSeconds + flight > stride &&
                wild.Wait < 3)
            {
                wild.Elapsed = wild.Duration;
                wild.Wait += seconds;
                wild.Reason = "표적 이동 중";
                return;
            }
            bool Release() => Field.Combat.Release(Id, profile, BorrowedBow, shot.Accuracy, ref wild.Random, out wild.RolledHit);
            if (fish)
            {
                if (!Release()) { AbandonHunt("작살 사용 불가"); return; }
            }
            else if (!cargo.TryReserve(Id, profile.Ammunition, 1, out var arrow) || !arrow.TryConsumeIf(Release))
            { arrow.Release(); AbandonHunt("화살 사용 불가"); return; }
            Field.Combat.CreditShot(Id);
            wild.Attempts++; wild.Wait = 0; wild.Trace = Cell; wild.Damage = shot.Damage;
            wild.Blocked = wild.Hit = false;
            wild.Begin(HuntPhase.Flight, Field.HuntClock, flight);
            Field.ChangedHunt();
        }
    }
}
