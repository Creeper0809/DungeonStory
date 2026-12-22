using DungeonStory.World.Industry;
using DungeonStory.World.Production;
using static DungeonStory.World.Presentation.GridStatSheet;
using static DungeonStory.World.Presentation.GridBuildMaterials;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridFacilityStats
    {
        private readonly GridWorldBehaviour host;
        private readonly FacilityDefinition definition;
        private readonly FacilitySnapshot facility;
        private readonly bool site;
        private readonly GridStatSheet sheet;

        internal GridFacilityStats(GridWorldBehaviour host, FacilityDefinition definition, in FacilitySnapshot facility,
            bool site, GridStatSheet sheet)
        {
            this.host = host;
            this.definition = definition;
            this.facility = facility;
            this.site = site;
            this.sheet = sheet;
        }

        private string Item(string id) => host.Definition.ItemDisplayName(id);
        private string Frame => definition.FrameMaterialId is string id ? Item(id) : null;

        internal void Build()
        {
            sheet.Group("building", "시설 성능", Populate);
            sheet.Finish();
        }

        private void Populate()
        {
            if (definition.Durability is { } durability)
                sheet.Stat("durability", "최대 내구도", $"{durability.Capacity:0.#}", Durability);
            if (definition.CoreCapacity > 0)
                sheet.Stat("health", "최대 체력", definition.CoreCapacity.ToString(), () =>
                {
                    sheet.Result("최대 체력", definition.CoreCapacity.ToString());
                    sheet.Row("시설 기본값", null, definition.CoreCapacity.ToString());
                    if (!site) sheet.Row("현재 체력", null, facility.CoreHealth.ToString());
                    sheet.Note("던전석의 체력이 0이 되면 패배합니다.");
                });
            if (definition.Construction is { } spec)
                sheet.Stat("work", "건설 작업량", FormatWork(spec.Seconds), Construction);
            if (definition.ResearchWorkRate > 0)
                sheet.Stat("research", "연구 속도", Times(definition.ResearchWorkRate), () =>
                {
                    sheet.Result("연구 속도", Times(definition.ResearchWorkRate));
                    sheet.Row("시설 기본 배율", null, Times(definition.ResearchWorkRate));
                    sheet.Note("연구하는 주민의 능력에 적용되는 시설 배율입니다.");
                });
            if (definition.Demand > 0 || definition.Generation > 0)
                sheet.Stat("power", "전력", !site && definition.Demand > 0 ? Percent(facility.PowerFraction) : null, Power);
            foreach (var recipe in definition.ProductionOptions)
            {
                if (!host.World.Facilities.IsRecipeUnlocked(definition.Id, recipe.Key)) continue;
                sheet.Stat("recipe-" + recipe.Key, Item(recipe.Product) + " 생산", "작업량 " + FormatWork(recipe.Seconds), () => Recipe(recipe));
            }
            if (!site && GridFacilityInspectionTabs.HasStock(facility))
                sheet.Stat("stock", "보관 용량", facility.Inventory.Capacity.ToString(), Storage);
            if (definition.FluidCapacity > 0)
                sheet.Stat("fluid", "유체 용량", definition.FluidCapacity.ToString(), () =>
                {
                    sheet.Result("유체 용량", definition.FluidCapacity.ToString());
                    sheet.Row("시설 기본값", null, definition.FluidCapacity.ToString());
                    if (site) return;
                    sheet.Row("저장량", null, facility.FluidUnits.ToString());
                    sheet.Row("남은 용량", null, (definition.FluidCapacity - facility.FluidUnits).ToString());
                });
            sheet.Stat("fire", "가연성", definition.Combustion == null ? "불연" : "가연", Fire);
        }

        private void Durability()
        {
            var durability = definition.Durability;
            sheet.Result("최대 내구도", $"{durability.Capacity:0.#}");
            if (durability.MaterialCalculation is { } calculation)
            {
                sheet.Section("재료별 내구도");
                sheet.Row("시설 기본값", null, calculation.BaseCapacity.ToString());
                foreach (var material in calculation.Materials)
                    sheet.Row(Item(material.ItemId), $"{material.Units}개 × {material.PointsPerUnit}", $"+{material.Contribution}");
                sheet.Row("합계", null, calculation.Capacity.ToString()).AddToClassList("stat-sum");
            }
            else sheet.Row("시설 고정값", null, $"{durability.Capacity:0.#}");
            if (site) return;
            sheet.Section("현재 상태");
            sheet.Row("남은 내구도", null, $"{facility.Durability:0.#} / {durability.Capacity:0.#}");
            sheet.Row("손상", null, $"{durability.Capacity - facility.Durability:0.#}");
        }

        private void Construction()
        {
            var spec = definition.Construction;
            sheet.Result("건설 작업량", FormatWork(spec.Seconds));
            sheet.Section("단계별 작업량");
            int index = 0;
            foreach (var step in spec.WorkCalculation)
            {
                string title = spec.WorkCalculation.Count == 1 ? "기본 작업량" : $"{++index}단계";
                sheet.Row(title, $"{FormatWork(step.BaseSeconds)} × {step.MaterialMultiplier:0.###}", FormatWork(step.Seconds));
            }
            sheet.Row("총 작업량", null, FormatWork(spec.Seconds)).AddToClassList("stat-sum");
            sheet.Section("필요 자재");
            foreach (var item in spec.Items)
                sheet.Row(Item(item), item == definition.FrameMaterialId ? "구조재" : null, $"{spec.Quantity(item)}개");
            if (Frame != null) sheet.Note("구조재를 바꾼 단계에만 재질 배율이 적용됩니다.");
        }

        private void Storage()
        {
            var stock = facility.Inventory;
            sheet.Result("보관 용량", stock.Capacity.ToString());
            sheet.Row("시설 기본값", null, stock.Capacity.ToString());
            sheet.Row("보관 중", null, stock.Total.ToString());
            sheet.Row("빈자리", $"{stock.Capacity} − {stock.Total}", (stock.Capacity - stock.Total).ToString());
            if (stock.StackCount == 0) return;
            sheet.Section("물품별 사용량");
            for (int i = 0; i < stock.StackCount; i++)
            {
                var stack = stock.GetStack(i);
                sheet.Row(Item(stack.Item), $"사용 가능 {stack.Available}", stack.Count.ToString());
            }
        }

        private void Power()
        {
            sheet.Result("전력", definition.Demand > 0 && !site ? Percent(facility.PowerFraction) : null);
            if (definition.Generation > 0) sheet.Row("발전 용량", null, definition.Generation.ToString());
            if (definition.Demand <= 0) return;
            sheet.Row("정격 전력", null, definition.Demand.ToString());
            if (site) return;
            sheet.Row("현재 요청량", null, facility.RequestedPowerDemand.ToString());
            if (facility.PowerAllocation is { } allocation)
            {
                sheet.Section("최근 전력 배분");
                sheet.Row("배분 전 가용 전력", null, $"{allocation.AvailableSupply:0.##}");
                sheet.Row("같은 배분 그룹의 수요", null, allocation.GroupRequestedDemand.ToString());
                string basis = allocation.AvailableSupply <= 0 ? "공급 없음" :
                    allocation.GroupRequestedDemand <= allocation.AvailableSupply ? "전량 공급" :
                    $"{allocation.AvailableSupply:0.##} ÷ {allocation.GroupRequestedDemand}";
                sheet.Row("배분 비율", basis, Percent(allocation.Fraction));
            }
            else sheet.Row("공급률", null, Percent(facility.PowerFraction));
            sheet.Row("공급량", $"{facility.RequestedPowerDemand} × {Percent(facility.PowerFraction)}",
                $"{facility.RequestedPowerDemand * facility.PowerFraction:0.##}");
            if (facility.WorkPowerDemand > 0) sheet.Row("작업 전력 배율", null, Times(facility.WorkPowerFraction));
        }

        private void Recipe(ProductionRecipeOption recipe)
        {
            sheet.Result(Item(recipe.Product) + " 생산", $"작업량 {FormatWork(recipe.Seconds)}");
            sheet.Section("한 번 생산할 때");
            foreach (var input in recipe.Inputs) sheet.Row(Item(input.item), "소모", input.units.ToString());
            foreach (var input in recipe.FluidInputs) sheet.Row(Item(input.Kind), "소모", input.Units.ToString());
            foreach (var output in recipe.Outputs) sheet.Row(Item(output.item), "생산", output.units.ToString());
            foreach (var output in recipe.FluidOutputs) sheet.Row(Item(output.Kind), "생산", output.Units.ToString());
            sheet.Section("생산 조건");
            sheet.Row("기본 작업량", null, FormatWork(recipe.Seconds));
            sheet.Row("작업 방식", null, definition.RequiresProductionResident ? "주민 작업" : "자동");
            if (!site)
            {
                string condition = !facility.Operational ? "가동 중단" : facility.WorkPowerDemand == 0 ? "전력 불필요" : "공급률 적용";
                sheet.Row("전력 배율", condition, Times(facility.WorkPowerFraction));
            }
        }

        private void Fire()
        {
            sheet.Result("가연성", definition.Combustion == null ? "불연" : "가연");
            if (Frame != null) sheet.Row("구조재", null, Frame);
            if (definition.Combustion == null) { sheet.Note("이 시설은 불이 붙지 않습니다."); return; }
            var material = definition.Combustion.Material;
            sheet.Row("발화에 필요한 열량", null, $"{material.IgnitionDose:0.##}");
            sheet.Row("연료량", null, $"{material.Fuel:0.##}");
            sheet.Row("초당 연소량", null, $"{material.BurnPerSecond:0.##}");
            sheet.Row("연료당 발열량", null, $"{material.HeatPerFuel:0.##}");
            sheet.Row("연료당 연기 발생량", null, $"{material.SmokePerFuel:0.##}");
            if (!site) sheet.Row("남은 연료", null, $"{facility.FuelRemaining:0.##}");
        }
    }
}
