using System.Collections.Generic;
using System.Text;
using DungeonStory.World.Industry;
using DungeonStory.World.Production;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridProductionPanel
    {
        private readonly VisualElement panel;
        private readonly DropdownField recipeChoice;
        private readonly Label recipe, counts;
        private readonly Label readiness = new() { name = "production-readiness", enableRichText = false };
        private readonly System.Action<string> choose;
        private readonly ScrollView waiting;
        private readonly IntegerField units;
        private readonly Button add, cancel, decrease, increase;
        private readonly VisualElement services = new() { name = "production-item-services" };
        private readonly Button pauseService;
        private readonly VisualElement heldServices = new();
        private (long operation, long items) shownServices = (-1, -1);
        private readonly VisualElement refill;
        private readonly IntegerField refillStart = new("보충 시작량") { name = "production-refill-start" };
        private readonly IntegerField refillTarget = new("목표량") { name = "production-refill-target" };
        private readonly DropdownField refillScope = new("재고 범위", new List<string> { "이 시설", "거점 시설 전체" }, 1) { name = "production-refill-scope" };
        private readonly Button refillApply, refillPause;
        private readonly Label refillStatus = new() { name = "production-refill-status", enableRichText = false };
        private readonly HashSet<string> duplicateProducts = new();
        private IReadOnlyList<ProductionRecipeOption> options;
        private IReadOnlyList<ProductionQueueEntry> shownQueue;
        private (string key, int target, int started, int remaining, int completed, int count, bool continuous, bool automatic)? shownStatus;
        private bool shownQueueAutomatic;
        private bool requiresResident;
        private GridWorld world;
        private string id;
        private string facilityDefinition;
        private int shownUnlockCount;
        private long placement;

        private readonly List<string> workerChoices = new();
        private readonly List<VisualElement> queueRows = new();
        private QueueDrag activeDrag;
        private long dropBefore;
        private bool validDrop;

        private readonly GridWorldBehaviour host;

        internal GridProductionPanel(VisualElement toolbar, GridWorldBehaviour host, System.Action<string> choose)
        {
            this.host = host; this.choose = choose;
            panel = toolbar.Q("production-settings");
            recipeChoice = panel.Q<DropdownField>("production-recipe-choice");
            recipeChoice.formatListItemCallback = FormatChoice;
            recipeChoice.formatSelectedValueCallback = FormatChoice;
            recipe = panel.Q<Label>("production-recipe");
            counts = panel.Q<Label>("production-status");
            readiness.style.whiteSpace = WhiteSpace.Normal;
            readiness.style.marginTop = 4;
            refillStatus.style.whiteSpace = WhiteSpace.Normal;
            counts.parent.Insert(counts.parent.IndexOf(counts) + 1, readiness);
            waiting = panel.Q<ScrollView>("production-waiting");
            waiting.Q<Label>("production-queue").RemoveFromHierarchy();
            units = panel.Q<IntegerField>("production-units");
            decrease = BatchButton("production-units-minus", "minus", -1);
            increase = BatchButton("production-units-plus", "plus", 1);
            units.parent.Insert(units.parent.IndexOf(units) + 1, decrease);
            units.parent.Insert(units.parent.IndexOf(decrease) + 1, increase);
            units.RegisterValueChangedCallback(QuantityChanged);
            add = panel.Q<Button>("facility-production-add");
            cancel = panel.Q<Button>("facility-production-cancel");
            cancel.text = "수동 첫 주문 취소";
            pauseService = new Button(() =>
            {
                if (world != null && world.Facilities.TryReadProduction(id, out var active) && active.IsItemService &&
                    !world.Facilities.TryPauseProductionPlan(id, active.RecipeKey)) counts.text = "현재 작업을 보류할 수 없습니다.";
            }) { text = "작업 보류", name = "production-service-pause" };
            HudIcons.Apply(add, "plus", true, 14);
            HudIcons.Apply(cancel, "cancel", true, 14);
            HudIcons.Apply(pauseService, "pause", true, 14);
            services.Add(pauseService); services.Add(heldServices); panel.Add(services);
            refill = new VisualElement { name = "production-refill" };
            var controls = new VisualElement { name = "production-refill-controls" };
            controls.Add(refillStart); controls.Add(refillTarget); controls.Add(refillScope);
            refillApply = new Button { name = "facility-production-refill-apply", text = "자동 보충 적용·재개" };
            refillPause = new Button { name = "facility-production-refill-pause", text = "자동 보충 일시중지" };
            HudIcons.Apply(refillApply, "play", true, 14);
            HudIcons.Apply(refillPause, "pause", true, 14);
            controls.Add(refillApply); controls.Add(refillPause); refill.Add(controls); refill.Add(refillStatus);
            panel.Add(refill);
            recipeChoice.RegisterValueChangedCallback(OnRecipeChanged);
            Hide();
        }

        internal void Unbind()
        {
            CancelDrag();
            units.UnregisterValueChangedCallback(QuantityChanged);
            decrease.RemoveFromHierarchy();
            increase.RemoveFromHierarchy();
            recipeChoice.UnregisterValueChangedCallback(OnRecipeChanged);
            recipeChoice.formatListItemCallback = null;
            recipeChoice.formatSelectedValueCallback = null;
            readiness.RemoveFromHierarchy();
            refill.RemoveFromHierarchy();
            services.RemoveFromHierarchy();
        }

        internal void Hide()
        {
            CancelDrag();
            world = null;
            id = null;
            options = null;
            shownQueue = null;
            shownStatus = null;
            panel.style.display = DisplayStyle.None;
        }

        internal void Refresh(GridWorld current, in FacilitySnapshot facility)
        {
            if (!current.Facilities.TryReadProduction(facility.Id, out var order))
            {
                if (id != null) Hide();
                return;
            }
            if (current != world || id != facility.Id || placement != facility.PlacementRevision)
            {
                CancelDrag();
                world = current;
                id = facility.Id;
                facilityDefinition = facility.Definition.Id;
                placement = facility.PlacementRevision;
                options = facility.Definition.ProductionOptions;
                requiresResident = order.RequiresResident;
                duplicateProducts.Clear();
                var products = new HashSet<string>();
                var keys = new List<string>(options.Count);
                foreach (var option in options)
                {
                    keys.Add(option.Key);
                    if (!products.Add(option.Product)) duplicateProducts.Add(option.Product);
                }
                recipeChoice.choices = keys;
                recipeChoice.SetValueWithoutNotify(keys[0]);
                SetBatch(options[0], true);
                RefreshRefill(true);
                shownQueue = null;
                shownStatus = null;
                shownServices = (-1, -1);
                shownUnlockCount = -1;
                panel.style.display = DisplayStyle.Flex;
            }
            if (shownUnlockCount != current.Research.CompletionLog.Count)
            {
                shownUnlockCount = current.Research.CompletionLog.Count;
                recipeChoice.formatSelectedValueCallback = FormatChoice;
                RefreshOrderPermission();
            }

            var queue = current.Facilities.ReadProductionQueue(facility.Id);
            bool workersChanged = RefreshWorkerChoices();
            if (activeDrag == null && (!ReferenceEquals(queue, shownQueue) || shownQueueAutomatic != order.IsAutomatic || workersChanged))
            {
                RefreshWaiting(queue, order.IsAutomatic);
                shownQueue = queue;
                shownQueueAutomatic = order.IsAutomatic;
            }
            RefreshRefill(false);
            RefreshItemServices(order.IsItemService);
            string detail = !order.IsItemService && (order.IsContinuous || order.IsAutomatic || order.QueuedOrders > 0 || order.InProgress > 0)
                ? ReadinessText(order.RecipeKey) : string.Empty;
            if (readiness.text != detail) readiness.text = detail;
            readiness.style.display = detail.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            var state = (order.RecipeKey, order.Target, order.InProgress, order.Remaining, order.Completed, order.QueuedOrders, order.IsContinuous, order.IsAutomatic);
            if (shownStatus == state) return;
            shownStatus = state;
            counts.text = order.IsItemService ? host.Definition.ItemDisplayName(order.Product) + (order.IsDismantling ? " 분해 중" : " 수선 중")
                : order.IsAutomatic ? $"{FormatChoice(order.RecipeKey)} · 자동 보충 배치 {order.InProgress}개 진행 중 · 수동 대기 {queue.Count}건"
                : order.QueuedOrders > 0
                ? $"{FormatChoice(order.RecipeKey)} · 현재 주문 {order.Target}개 · 작업 중 {order.InProgress}개 · 남음 {order.Remaining}개 · 완료 {order.Completed}개 · 다음 주문 {order.QueuedOrders - 1}건"
                : order.IsContinuous ? "연속 생산 · 주문을 추가하면 지정한 수량만 생산합니다." : "주문 대기";
            cancel.text = order.IsItemService ? "현재 작업 취소" : "수동 첫 주문 취소";
            cancel.SetEnabled(queue.Count > 0 || order.IsItemService);
        }

        private void RefreshItemServices(bool active)
        {
            pauseService.style.display = active ? DisplayStyle.Flex : DisplayStyle.None;
            var revision = (world.Facilities.OperationRevision, world.IndividualItems.Revision);
            if (shownServices == revision) return;
            shownServices = revision;
            heldServices.Clear();
            var held = world.Facilities.ReadHeldItemServices(id);
            services.style.display = active || held.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            foreach (var service in held)
            {
                string instance = service.Instance;
                var resume = new Button(() =>
                {
                    if (world != null && !world.Facilities.TryResumeItemService(id, instance)) counts.text = "작업물을 재개할 수 없습니다.";
                }) { text = host.Definition.ItemDisplayName(service.Item) + (service.Dismantle ? " 분해 재개" : " 수선 재개"), name = "production-service-resume-" + instance };
                HudIcons.Apply(resume, "play", true, 14);
                heldServices.Add(resume);
            }
        }

        private string FormatChoice(string key)
        {
            if (options == null) return "품목 선택";
            foreach (var option in options)
                if (option.Key == key)
                {
                    string label = host.Definition.ItemDisplayName(option.Product);
                    if (duplicateProducts.Contains(option.Product))
                    {
                        var inputs = new List<string>();
                        foreach (var input in option.Inputs) inputs.Add($"{host.Definition.ItemDisplayName(input.item)} ×{input.units}");
                        if (option.FluidUnits > 0) inputs.Add($"{host.Definition.ItemDisplayName(option.Fluid)} ×{option.FluidUnits}");
                        if (option.CapturedPollutionMass > 0) inputs.Add($"포집 오염 ×{option.CapturedPollutionMass:0.##}");
                        label += $" ({string.Join(", ", inputs)} · {option.Seconds:g}초)";
                    }
                    return world != null && !world.Facilities.IsRecipeUnlocked(facilityDefinition, key) ? label + " (연구 필요)" : label;
                }
            return "사용할 수 없는 생산법";
        }

        private void OnRecipeChanged(ChangeEvent<string> evt)
        {
            int index = recipeChoice.choices.IndexOf(evt.newValue);
            if (options != null && index >= 0) SetBatch(options[index], false);
            RefreshRefill(true);
            RefreshOrderPermission();
        }

        private void RefreshOrderPermission()
        {
            bool allowed = world != null && recipeChoice.value != null && world.Facilities.IsRecipeUnlocked(facilityDefinition, recipeChoice.value);
            add.SetEnabled(allowed); refillApply.SetEnabled(allowed);
        }

        private void RefreshRefill(bool loadFields)
        {
            int index = recipeChoice.choices.IndexOf(recipeChoice.value);
            if (world == null || options == null || index < 0) { refillPause.SetEnabled(false); return; }
            var option = options[index];
            bool found = world.Facilities.TryReadProductionPlan(id, option.Key, out var plan);
            if (loadFields)
            {
                refillStart.SetValueWithoutNotify(found && plan.Configured ? plan.Start : 0);
                refillTarget.SetValueWithoutNotify(found && plan.Configured ? plan.Target : option.UnitsPerBatch);
                refillScope.SetValueWithoutNotify(refillScope.choices[found && plan.Configured && plan.Scope == ProductionStockScope.Facility ? 0 : 1]);
            }
            refillPause.SetEnabled(found && plan.Configured && !plan.Paused);
            if (!found) { refillStatus.text = "자동 보충 미설정"; return; }
            string status = plan.Status switch
            {
                ProductionRefillStatus.NotConfigured => "자동 보충 미설정",
                ProductionRefillStatus.Paused => "일시중지",
                ProductionRefillStatus.Threshold => "보충 시작량 대기",
                ProductionRefillStatus.Refilling => "자동 보충 중",
                ProductionRefillStatus.BatchTooLarge => "배치 단위로 보충 불가",
                ProductionRefillStatus.WaitingResources => "재료·출력 공간 대기",
                ProductionRefillStatus.WaitingPower => "전력 대기",
                ProductionRefillStatus.WaitingWorker => "작업자 대기",
                _ => throw new System.ArgumentOutOfRangeException(nameof(plan.Status))
            };
            if (plan.Status == ProductionRefillStatus.WaitingResources || plan.Status == ProductionRefillStatus.WaitingPower ||
                plan.Status == ProductionRefillStatus.WaitingWorker || plan.Status == ProductionRefillStatus.Refilling)
            {
                string detail = ReadinessText(option.Key);
                if (detail.Length > 0) status = detail;
            }
            if(world.Facilities.TryReadStoredProductionPlan(id,option.Key,out var storedProgress))status=$"작업물 보관 {storedProgress:P0}";
            refillStatus.text = $"{FormatChoice(option.Key)} · {status} · 재고 {plan.Ready}개 · 예정 변동 {plan.Committed}개 · 생산 중 {plan.InProgress}개 · 보충 잔량 {plan.Remaining}개";
        }

        private string ReadinessText(string recipeKey)
        {
            if (world == null || !world.Facilities.TryReadProductionReadiness(id, recipeKey, out var state)) return string.Empty;
            switch (state.Kind)
            {
                case ProductionReadinessKind.MissingMaterials:
                case ProductionReadinessKind.MissingFluid:
                    var parts = new List<string>();
                    bool needsFluid = false;
                    foreach (var row in state.Shortages)
                    {
                        needsFluid |= row.Reservoir != null;
                        string location = row.Reservoir == null ? "" : "급수 ";
                        if (row.Reservoir != null && world.Facilities.TryGetSnapshot(id, out var facility))
                            foreach (var tank in facility.Reservoirs)
                                if (tank.Key == row.Reservoir) { location = tank.Label + " · "; break; }
                        parts.Add($"{location}{host.Definition.ItemDisplayName(row.Item)} {row.Missing}개 부족 (가용 {row.Available} / 필요 {row.Required})");
                    }
                    if (parts.Count == 0) return "급수·정수 조건 대기 · 물 공급과 정수 부산물의 배출 공간을 확인하세요.";
                    return string.Join("\n", parts) + (state.Kind == ProductionReadinessKind.MissingFluid
                        ? "\n배관 공급이나 취수 위치를 확인하세요." : needsFluid
                            ? "\n필요 재료를 이 시설로 운반하고 급수 재료를 공급하세요."
                            : "\n필요 재료를 이 시설로 운반하세요.");
                case ProductionReadinessKind.OutputFull: return "출력 공간 부족 · 완제품·부산물을 옮기거나 출력 탱크를 비우세요. 입고 예정량도 공간을 차지합니다.";
                case ProductionReadinessKind.NoPower: return "전력 대기 · 발전기 연료와 전력망 연결을 확인하세요.";
                case ProductionReadinessKind.NoWorker: return "제작자 대기 · 주민의 제작 업무와 주문 담당자를 확인하세요.";
                case ProductionReadinessKind.WorkerTravelling: return "제작자 이동 중 · 작업면까지 통로가 열려 있어야 합니다.";
                case ProductionReadinessKind.CollectingFluid: return "취수 중 · 물이 모이면 제작을 시작합니다.";
                case ProductionReadinessKind.WorkPositionBusy: return "작업 위치 사용 중 · 진행 중인 제작·조리가 끝나면 시작합니다.";
                case ProductionReadinessKind.Ruined: return "시설 파손 · 재건한 뒤 제작할 수 있습니다.";
                case ProductionReadinessKind.Submerged: return "침수 정지 · 시설의 물을 빼거나 침수 조건을 해소하세요.";
                case ProductionReadinessKind.WaterBankRequired: return "물 부족 · 물이 차면 작업을 재개합니다.";
                case ProductionReadinessKind.ResearchRequired: return "생산법 미해금 · 먼저 이 생산법을 해금하세요.";
                case ProductionReadinessKind.StoredWorkpiece: return "작업물 보관 · 주문을 우선하거나 제작 담당자가 재개할 때 이어집니다.";
                case ProductionReadinessKind.Working: return "제작 중";
                case ProductionReadinessKind.Ready: return "다음 배치 준비 완료";
                case ProductionReadinessKind.SupplyConditions: return "입출고 조건 대기 · 시설 재고와 배관의 수용 조건을 확인하세요.";
                default: throw new System.ArgumentOutOfRangeException(nameof(state.Kind), state.Kind, "Unknown production readiness.");
            }
        }

        private Button BatchButton(string name, string icon, int direction)
        {
            var button = new Button(() =>
            {
                if (!TryStep(direction, out int target)) return;
                units.value = target;
            }) { name = name, text = direction < 0 ? "주문 수량 줄이기" : "주문 수량 늘리기" };
            button.AddToClassList("hud-owned");
            HudIcons.Apply(button, icon, false, 14);
            return button;
        }

        private bool TryStep(int direction, out int target)
        {
            target = 0;
            if (options == null) return false;
            int index = recipeChoice.choices.IndexOf(recipeChoice.value);
            if (index < 0 || index >= options.Count) return false;
            var option = options[index];
            long next = units.value + (long)direction * option.UnitsPerBatch;
            if (next <= 0 || next > int.MaxValue || !option.AcceptsTarget((int)next)) return false;
            target = (int)next;
            return true;
        }

        private void QuantityChanged(ChangeEvent<int> evt) => RefreshQuantity();

        private void RefreshQuantity()
        {
            decrease.SetEnabled(TryStep(-1, out _));
            increase.SetEnabled(TryStep(1, out _));
        }

        private void SetBatch(ProductionRecipeOption option, bool reset)
        {
            if (reset || !option.AcceptsTarget(units.value))
                units.SetValueWithoutNotify(option.UnitsPerBatch);
            RefreshQuantity();
            decrease.tooltip = $"수량 {option.UnitsPerBatch}개 줄이기";
            increase.tooltip = $"수량 {option.UnitsPerBatch}개 늘리기";
            string staffing = requiresResident ? "주민 작업" : "무인 가동";
            recipe.text = $"{staffing} · 한 번에 {option.UnitsPerBatch}개";
        }

        private bool RefreshWorkerChoices()
        {
            int index = 1;
            bool changed = workerChoices.Count == 0;
            if (changed) workerChoices.Add(string.Empty);
            foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
            {
                if (!world.Residents.TryRead(worker.Id, out _)) continue;
                if (index >= workerChoices.Count) { workerChoices.Add(worker.Id); changed = true; }
                else if (workerChoices[index] != worker.Id) { workerChoices[index] = worker.Id; changed = true; }
                index++;
            }
            if (workerChoices.Count > index) { workerChoices.RemoveRange(index, workerChoices.Count - index); changed = true; }
            return changed;
        }

        private string WorkerLabel(string resident) => string.IsNullOrEmpty(resident) ? "누구나" : world.CharacterDisplayName(resident);

        private void RefreshWaiting(IReadOnlyList<ProductionQueueEntry> queue, bool automatic)
        {
            waiting.Clear(); queueRows.Clear();
            waiting.style.display = queue.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            for (int i = 0; i < queue.Count; i++)
            {
                var entry = queue[i];
                var row = new VisualElement { name = "production-order:" + entry.OrderId };
                row.AddToClassList("production-order-row");
                var handle = new Label("≡") { name = "production-drag:" + entry.OrderId, focusable = true, tooltip = "드래그하여 순서 변경" };
                handle.AddToClassList("production-drag-handle");
                handle.AddManipulator(new QueueDrag(this, entry.OrderId)); row.Add(handle);
                string state = entry.IsCurrent && !automatic ? "현재" : entry.InProgress > 0 ? $"보관 {entry.StoredProgress:P0}" : "대기";
                var label = new Label($"{FormatChoice(entry.RecipeKey)} ×{entry.Target-entry.Completed} · {state}") { enableRichText = false };
                label.AddToClassList("production-order-caption"); row.Add(label);
                if (requiresResident)
                {
                    var choices = new List<string>(workerChoices);
                    if (!string.IsNullOrEmpty(entry.AssignedWorker) && !choices.Contains(entry.AssignedWorker)) choices.Add(entry.AssignedWorker);
                    var worker = new DropdownField(choices, 0) { name = "production-worker:" + entry.OrderId };
                    worker.AddToClassList("production-order-worker");
                    worker.formatListItemCallback = worker.formatSelectedValueCallback = WorkerLabel;
                    worker.SetValueWithoutNotify(entry.AssignedWorker ?? string.Empty);
                    worker.RegisterValueChangedCallback(evt => choose("facility-production-worker:" + entry.OrderId + ":" + evt.newValue));
                    row.Add(worker);
                }
                var remove = new Button(() => choose("facility-production-remove:" + entry.OrderId))
                    { name = "facility-production-remove:" + entry.OrderId, text = FormatChoice(entry.RecipeKey) + " 주문 취소" };
                HudIcons.Apply(remove, "cancel", false, 14);
                row.Add(remove);
                queueRows.Add(row); waiting.Add(row);
            }
        }

        private void UpdateDrop(Vector2 position, long source)
        {
            validDrop = waiting.worldBound.Contains(position);
            dropBefore = 0;
            foreach (var row in queueRows)
            {
                row.RemoveFromClassList("production-drop-before"); row.RemoveFromClassList("production-drop-after");
            }
            if (!validDrop) return;
            VisualElement last = null;
            for (int i = 0; i < queueRows.Count; i++)
            {
                if (shownQueue[i].OrderId == source) continue;
                var row = queueRows[i]; last = row;
                if (position.y < row.worldBound.center.y)
                {
                    dropBefore = shownQueue[i].OrderId;
                    row.AddToClassList("production-drop-before"); return;
                }
            }
            last?.AddToClassList("production-drop-after");
        }

        private void CancelDrag() => activeDrag?.Finish(false);

        private sealed class QueueDrag : PointerManipulator
        {
            private readonly GridProductionPanel owner;
            private readonly long orderId;
            private int pointer = -1;
            internal QueueDrag(GridProductionPanel owner, long orderId) { this.owner = owner; this.orderId = orderId; }
            protected override void RegisterCallbacksOnTarget()
            {
                target.RegisterCallback<PointerDownEvent>(Down); target.RegisterCallback<PointerMoveEvent>(Move);
                target.RegisterCallback<PointerUpEvent>(Up); target.RegisterCallback<PointerCancelEvent>(Cancel);
                target.RegisterCallback<PointerCaptureOutEvent>(Lost); target.RegisterCallback<KeyDownEvent>(Key);
                target.RegisterCallback<DetachFromPanelEvent>(Detach);
            }
            protected override void UnregisterCallbacksFromTarget()
            {
                Finish(false);
                target.UnregisterCallback<PointerDownEvent>(Down); target.UnregisterCallback<PointerMoveEvent>(Move);
                target.UnregisterCallback<PointerUpEvent>(Up); target.UnregisterCallback<PointerCancelEvent>(Cancel);
                target.UnregisterCallback<PointerCaptureOutEvent>(Lost); target.UnregisterCallback<KeyDownEvent>(Key);
                target.UnregisterCallback<DetachFromPanelEvent>(Detach);
            }
            private void Down(PointerDownEvent evt)
            {
                if (evt.button != 0 || owner.activeDrag != null) return;
                owner.activeDrag = this; pointer = evt.pointerId;
                target.CapturePointer(pointer); target.Focus(); target.parent.AddToClassList("production-order-dragging");
                owner.UpdateDrop(evt.position, orderId); evt.StopPropagation();
            }
            private void Move(PointerMoveEvent evt) { if (pointer != evt.pointerId) return; owner.UpdateDrop(evt.position, orderId); evt.StopPropagation(); }
            private void Up(PointerUpEvent evt) { if (pointer != evt.pointerId || evt.button != 0) return; owner.UpdateDrop(evt.position, orderId); Finish(true); evt.StopPropagation(); }
            private void Cancel(PointerCancelEvent evt) { if (pointer == evt.pointerId) Finish(false); }
            private void Lost(PointerCaptureOutEvent evt) { if (pointer == evt.pointerId) Finish(false); }
            private void Key(KeyDownEvent evt) { if (pointer < 0 || evt.keyCode != KeyCode.Escape) return; Finish(false); evt.StopPropagation(); }
            private void Detach(DetachFromPanelEvent evt) => Finish(false);
            internal void Finish(bool commit)
            {
                if (pointer < 0) return;
                int released = pointer; pointer = -1;
                owner.activeDrag = null;
                target.parent?.RemoveFromClassList("production-order-dragging");
                foreach (var row in owner.queueRows) { row.RemoveFromClassList("production-drop-before"); row.RemoveFromClassList("production-drop-after"); }
                if (target.HasPointerCapture(released)) target.ReleasePointer(released);
                owner.shownQueue = null;
                if (commit && owner.validDrop) owner.choose("facility-production-move:" + orderId + ":" + owner.dropBefore);
            }
        }

        internal void AppendRecipeDetails(StringBuilder info, in FacilitySnapshot facility)
        {
            if (options == null || !shownStatus.HasValue) return;
            var state = shownStatus.Value;
            int index = recipeChoice.choices.IndexOf(state.count > 0 || state.automatic ? state.key : recipeChoice.value);
            if (index < 0) return;
            var active = options[index];
            info.Append(" | recipe inputs");
            foreach (var input in active.Inputs) info.Append($" {input.item} ×{input.units}");
            if (active.FluidUnits > 0) info.Append($" {active.Fluid} ×{active.FluidUnits}");
            if (active.CapturedPollutionMass > 0) info.Append($" 포집 오염 ×{active.CapturedPollutionMass:0.##}");
            info.Append(" →");
            foreach (var output in active.Outputs) info.Append($" {output.item} ×{output.units}");
            info.Append($" | {active.Seconds:g}s | progress {facility.Progress:P0}");
        }

        internal string Choose(string command, GridWorld current, string selected)
        {
            if (world != current || id == null || id != selected ||
                !current.Facilities.TryGetSnapshot(id, out var facility) || placement != facility.PlacementRevision)
                return "생산 시설을 다시 선택하세요.";
            if (command.StartsWith("facility-production-move:", System.StringComparison.Ordinal))
            {
                var values = command.Substring("facility-production-move:".Length).Split(':');
                return values.Length == 2 && long.TryParse(values[0], out var moving) && long.TryParse(values[1], out var before) &&
                    current.Facilities.TryMoveProductionBefore(id, moving, before) ? string.Empty : "이 주문의 순서를 변경할 수 없습니다.";
            }
            if (command.StartsWith("facility-production-worker:", System.StringComparison.Ordinal))
            {
                string value = command.Substring("facility-production-worker:".Length);
                int separator = value.IndexOf(':');
                bool accepted = separator > 0 && long.TryParse(value.Substring(0, separator), out var assignedOrder) &&
                    current.Facilities.TrySetProductionWorker(id, assignedOrder, separator == value.Length - 1 ? null : value.Substring(separator + 1));
                if (!accepted) shownQueue = null;
                return accepted ? string.Empty : "이 주민을 제작 담당자로 지정할 수 없습니다.";
            }
            if (command == "facility-production-cancel")
                return current.Facilities.TryCancelProduction(id) ? string.Empty : "취소할 작업이 없습니다.";
            if(command.StartsWith("facility-production-first:", System.StringComparison.Ordinal) &&
                long.TryParse(command.Substring("facility-production-first:".Length),out var first))
                return current.Facilities.TryPrioritizeProduction(id,first) ? string.Empty : "이 주문으로 전환할 수 없습니다.";
            if(command.StartsWith("facility-production-remove:", System.StringComparison.Ordinal) &&
                long.TryParse(command.Substring("facility-production-remove:".Length),out var removed))
                return current.Facilities.TryCancelProduction(id,removed) ? string.Empty : "이 주문을 취소할 수 없습니다.";
            int index = recipeChoice.choices.IndexOf(recipeChoice.value);
            if (index < 0) return "주문할 레시피를 선택하세요.";
            var option = options[index];
            if (command == "facility-production-refill-apply")
            {
                bool accepted = current.Facilities.TrySetProductionPlan(id, option.Key, refillStart.value, refillTarget.value,
                    refillScope.index == 0 ? ProductionStockScope.Facility : ProductionStockScope.Settlement);
                if (accepted) RefreshRefill(true);
                return accepted ? string.Empty : "보충 시작량·목표량·범위와 레시피 해금 상태를 확인하세요.";
            }
            if (command == "facility-production-refill-pause")
            {
                bool accepted = current.Facilities.TryPauseProductionPlan(id, option.Key);
                RefreshRefill(false);
                return accepted ? string.Empty : "일시중지할 자동 보충 계획이 없습니다.";
            }
            if (command != "facility-production-add") return "알 수 없는 생산 명령입니다.";
            if (current.Facilities.TryQueueProduction(id, option.Key, units.value))
                return string.Empty;
            return !option.AcceptsTarget(units.value)
                ? $"{option.UnitsPerBatch}개 단위로 양수를 입력하세요." : "현재 이 생산 주문을 추가할 수 없습니다.";
        }
    }
}

