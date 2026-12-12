#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using DungeonStory.World.Industry;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // The sorting trial owns construction, commissioning, withdrawals and all acceptance checks.
    // This camera records a first pass over both networks and then follows item replenishment.
    internal sealed class GridSortingWatch
    {
        private readonly GridWorldBehaviour host;
        private readonly GridSortingTrial trial = new GridSortingTrial();
        private readonly Label caption, sharedBeltLabel, beltSorterLabel, mealStoreLabel, oreStoreLabel;
        private readonly Label sharedPipeLabel, pipeSorterLabel, waterTankLabel, oilTankLabel;
        private readonly Action<Label, float, float> place;
        private FacilitySnapshot sharedBelt, beltSorter, mealBelt, oreBelt;
        private FacilitySnapshot sharedPipe, pipeSorter, waterPipe, oilPipe;
        private int mealTarget, oreTarget;
        private GridSortingTrial.Report report;
        private double nextCaption;
        private bool operating, closeUp;
        private int constructionFrames, operatingFrames, lastFrames, firstDwellFrames, refillDwellFrames;
        private int recordedSharedItems, recordedSortedItems, recordedItemBranches;
        private int recordedSharedFluids, recordedSortedFluids, recordedFluidBranches;
        private bool recordedWithdrawal, recordedRefill;

        public GridSortingWatch(GridWorldBehaviour host, Label caption, Label marker, Func<int, Label> label,
            Action<Label, float, float> place)
        {
            this.host = host;
            this.caption = caption;
            this.place = place;
            sharedBeltLabel = marker;
            sharedBeltLabel.style.fontSize = 20;
            beltSorterLabel = label(20); mealStoreLabel = label(21); oreStoreLabel = label(21);
            sharedPipeLabel = label(20); pipeSorterLabel = label(20); waterTankLabel = label(21); oilTankLabel = label(21);
            mealStoreLabel.style.color = new Color(.77f, 1, .45f);
            oreStoreLabel.style.color = new Color(1, .73f, .40f);
            waterTankLabel.style.color = new Color(.49f, .88f, 1);
            oilTankLabel.style.color = new Color(1, .82f, .48f);
            Frame(13.1f, 19.0f, 8.05f, 3.25f);
        }

        public bool Complete => trial.Functional;
        public bool Failed => report?.failure != null;
        public bool Verified => Complete && host.World.Construction.Workforce.WorkerSnapshots.Count == GridCrowdConstructionTrial.WorkerCount
            && recordedSharedItems == 3 && recordedSortedItems == 3 && recordedItemBranches == 3
            && recordedSharedFluids == 3 && recordedSortedFluids == 3 && recordedFluidBranches == 3 && recordedWithdrawal && recordedRefill;
        public bool FinishedRecording => Failed || lastFrames >= 12 || operatingFrames >= 320;

        public void Observe()
        {
            trial.Observe(host.World);
            if (Time.unscaledTimeAsDouble < nextCaption) return;
            nextCaption = Time.unscaledTimeAsDouble + .075;
            report = trial.Snapshot();
            if (!operating && report.startedGameSeconds >= 0)
            {
                mealTarget = ReadNode(GridSortingTrial.IdPrefix + "meal-ejector").Target; oreTarget = ReadNode(GridSortingTrial.IdPrefix + "ore-ejector").Target;
                host.SetSimulationSpeed(1);
                operating = true;
            }
            if (operating) ReadCargo();
            if (!closeUp && report.firstTargetsGameSeconds >= 0 && report.oilLoaded > 0 && report.oilReceived == report.oilLoaded)
            {
                // The entire fluid run is already visible in the overview. Keep both item stores in the second shot.
                Frame(9.1f, 19.0f, 3.75f, 3.15f);
                closeUp = true;
                sharedPipeLabel.style.display = pipeSorterLabel.style.display = DisplayStyle.None;
                waterTankLabel.style.display = oilTankLabel.style.display = DisplayStyle.None;
            }
            if (!operating)
                caption.text = $"분류 시설 건설   ·   4배속\n주민 {host.World.Construction.Workforce.WorkerSnapshots.Count}명   ·   준공 {report.builtParts}/{GridSortingTrial.OrderCount}곳";
            else if (!closeUp)
                caption.text = "공유 벨트와 배관   ·   1배속\n벨트는 식사를 위로, 광석을 오른쪽으로 보냅니다. 배관은 물과 기름을 나눕니다.";
            else if (report.withdrawnMeals == 0)
                caption.text = $"목표 재고 도달   ·   1배속\n식사 {report.mealStock}개와 광석 {report.oreStock}개가 채워져 배출이 멈췄습니다.";
            else if (report.mealStock < mealTarget)
                caption.text = $"식사 {report.withdrawnMeals}개 출고 후 재보충   ·   1배속\n운반 중인 식사 {report.mealInTransit}개   ·   광석 재고 {report.oreStock}개";
            else caption.text = $"재보충 완료   ·   식사 {report.mealStock}개, 광석 {report.oreStock}개\n분류 탱크에 도착한 물 {report.waterReceived}, 기름 {report.oilReceived}단위";

            sharedBeltLabel.text = operating ? "공유 벨트  " + ItemName(sharedBelt.Inventory.FirstItem()) : "공유 벨트";
            string atSorter = operating ? beltSorter.Inventory.FirstItem() : null;
            beltSorterLabel.text = atSorter == "meal" ? "식사 분류 ↑" : atSorter == "ore" ? "광석 분류 →" : "식사 ↑   광석 →";
            mealStoreLabel.text = operating ? $"식사 창고  {report.mealStock}/{mealTarget}" : "식사 창고";
            oreStoreLabel.text = operating ? $"광석 창고  {report.oreStock}/{oreTarget}" : "광석 창고";
            place(sharedBeltLabel, 7.6f, 19.2f);
            place(beltSorterLabel, 9.5f, 17.8f);
            place(mealStoreLabel, 9.5f, 21.18f);
            place(oreStoreLabel, 11.7f, 17.8f);
            if (!closeUp)
            {
                sharedPipeLabel.text = operating ? "공유 배관  " + FluidName(sharedPipe.FluidKind) : "공유 배관";
                pipeSorterLabel.text = operating && pipeSorter.FluidUnits > 0
                    ? $"분류 중  {FluidName(pipeSorter.FluidKind)}" : "물 ↑   기름 →";
                waterTankLabel.text = operating && FluidMask(waterPipe) == 1 ? $"물 유입 ↑   탱크 {report.waterReceived}" : $"물 탱크  {report.waterReceived}";
                oilTankLabel.text = operating && FluidMask(oilPipe) == 2 ? $"기름 유입 →   탱크 {report.oilReceived}" : $"기름 탱크  {report.oilReceived}";
                place(sharedPipeLabel, 15.9f, 19.25f);
                place(pipeSorterLabel, 17.3f, 17.65f);
                place(waterTankLabel, 17.5f, 21.18f);
                place(oilTankLabel, 19.6f, 17.65f);
            }
        }

        private void ReadCargo()
        {
            sharedBelt = ReadNode(GridSortingTrial.IdPrefix + "shared-belt");
            beltSorter = ReadNode(GridSortingTrial.IdPrefix + "belt-sorter");
            mealBelt = ReadNode(GridSortingTrial.IdPrefix + "meal-belt");
            oreBelt = ReadNode(GridSortingTrial.IdPrefix + "ore-belt");
            sharedPipe = ReadNode(GridSortingTrial.IdPrefix + "shared-pipe");
            pipeSorter = ReadNode(GridSortingTrial.IdPrefix + "pipe-sorter");
            waterPipe = ReadNode(GridSortingTrial.IdPrefix + "water-pipe");
            oilPipe = ReadNode(GridSortingTrial.IdPrefix + "oil-pipe");
        }

        private FacilitySnapshot ReadNode(string id)
        {
            if (host.World.Facilities.TryGetSnapshot(id, out var node)) return node;
            throw new InvalidOperationException("Commissioned sorting node missing: " + id);
        }

        private void Frame(float x, float y, float halfWidth, float halfHeight)
        {
            var map = host.Coordinates;
            var camera = host.WorldCamera;
            camera.orthographicSize = Mathf.Max(halfHeight * map.CellHeight, halfWidth * map.CellWidth / camera.aspect);
            camera.transform.position = map.CellToWorld.MultiplyPoint3x4(new Vector3(x, y)) - map.Normal * 10;
        }

        private static string ItemName(string item) => item == "meal" ? "식사" : item == "ore" ? "광석" : item ?? "대기";
        private static string FluidName(string kind) => kind == "water" ? "물" : kind == "oil" ? "기름" : kind ?? "대기";
        private static int ItemMask(FacilitySnapshot node) =>
            (node.Inventory.Count("meal") > 0 ? 1 : 0) | (node.Inventory.Count("ore") > 0 ? 2 : 0);
        private static int FluidMask(FacilitySnapshot node) =>
            node.FluidUnits == 0 ? 0 : node.FluidKind == "water" ? 1 : node.FluidKind == "oil" ? 2 : 0;

        public bool ShouldCapture()
        {
            if (report == null) return false;
            if (!operating) return report.builtParts > 0 && constructionFrames < 15;
            if (!Complete && report.firstTargetsGameSeconds >= 0 && report.withdrawnMeals == 0) return firstDwellFrames < 14;
            if (!Complete && report.refillGameSeconds >= 0) return refillDwellFrames < 12;
            return true;
        }

        public void FrameSaved()
        {
            if (!operating) { constructionFrames++; return; }
            ReadCargo();
            operatingFrames++;
            recordedSharedItems |= ItemMask(sharedBelt);
            recordedSortedItems |= ItemMask(beltSorter);
            recordedItemBranches |= ItemMask(mealBelt) & 1;
            recordedItemBranches |= ItemMask(oreBelt) & 2;
            if (!closeUp)
            {
                recordedSharedFluids |= FluidMask(sharedPipe);
                recordedSortedFluids |= FluidMask(pipeSorter);
                recordedFluidBranches |= FluidMask(waterPipe) & 1;
                recordedFluidBranches |= FluidMask(oilPipe) & 2;
            }
            if (report.withdrawnMeals > 0 && report.mealStock < mealTarget) recordedWithdrawal = true;
            if (recordedWithdrawal && report.refillGameSeconds >= 0 && report.mealStock == mealTarget) recordedRefill = true;
            if (report.firstTargetsGameSeconds >= 0 && report.withdrawnMeals == 0) firstDwellFrames++;
            if (report.refillGameSeconds >= 0 && !Complete) refillDwellFrames++;
            if (Complete) lastFrames++;
        }

        public string Result(int frames) =>
            $"SORTING_OBSERVATION frames={frames}, workers={host.World.Construction.Workforce.WorkerSnapshots.Count}, " +
            $"itemMasks={recordedSharedItems}/{recordedSortedItems}/{recordedItemBranches}, " +
            $"fluidMasks={recordedSharedFluids}/{recordedSortedFluids}/{recordedFluidBranches}, " +
            $"meal={report?.mealStock}, ore={report?.oreStock}, water={report?.waterReceived}, oil={report?.oilReceived}, " +
            $"withdrawal={recordedWithdrawal}, refill={recordedRefill}, reason={report?.failure}, verified={Verified}";
    }
}
#endif
