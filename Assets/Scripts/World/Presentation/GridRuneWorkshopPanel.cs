using System;
using System.Collections.Generic;
using DungeonStory.World.Runes;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridRuneWorkshopPanel : IDisposable
    {
        private readonly GridWorldBehaviour host;
        private readonly RuneWorkshopView view;
        private readonly VisualElement tree;
        private readonly Label levelLock;
        private readonly DropdownField patternField = new() { name = "rune-pattern-select" };
        private GridWorld shownWorld;
        private RuneHostCategory selectedCategory;
        private string selectedTargetId;
        private CharacterTriggerSlot selectedTriggerSlot;
        private RuneWorkshopTab selectedSubTab;
        private int? selectedSlotIndex;
        private RuneInventoryFilter selectedInventoryFilter;
        private (long Workshop, int Level, long Layout, long Stock, long Defense, long Items, long Equipment, long Residents)? lastAppliedRevision;
        private long viewRevision;

        internal bool IsOpen => view.IsOpen;

        internal GridRuneWorkshopPanel(VisualElement document, GridWorldBehaviour host)
        {
            this.host = host;
            tree = document.Q("rune-tree-scroll");
            levelLock = document.Q<Label>("rune-level-lock");
            document.Q("rune-assembly").Insert(0, patternField);
            patternField.RegisterValueChangedCallback(ChangePattern);
            view = new RuneWorkshopView(document, new RuneWorkshopCallbacks(
                SelectCategory, SelectTarget, SelectTab, SelectSlot, OnEquipRune, OnUnequipSlot,
                OnShiftTrigger, OnBindSlotItem, OnSelectRelayTarget, OnTestFire, FilterInventory,
                OnTransmuteCatalyst, OnReengravePattern, OnCorruptPattern, Hide));
        }

        public void Dispose()
        {
            patternField.UnregisterValueChangedCallback(ChangePattern);
            patternField.RemoveFromHierarchy();
            view.Dispose();
        }

        internal void Open()
        {
            if (IsOpen) return;
            view.SetOpen(true);
            Refresh();
        }

        internal void Hide()
        {
            view.SetOpen(false);
            lastAppliedRevision = null;
        }

        private void SelectCategory(RuneHostCategory category)
        {
            if (selectedCategory == category) return;
            selectedCategory = category;
            selectedTargetId = null;
            selectedSlotIndex = null;
            ApplySelection();
        }

        private void SelectTarget(string id)
        {
            ApplySelection(selectedRow: id);
        }

        private void SelectTab(RuneWorkshopTab tab)
        {
            if (selectedSubTab == tab) return;
            selectedSubTab = tab;
            ApplySelection();
        }

        private void SelectSlot(int index)
        {
            if (selectedSlotIndex == index) return;
            selectedSlotIndex = index;
            ApplySelection();
        }

        private void FilterInventory(RuneInventoryFilter filter)
        {
            if (selectedInventoryFilter == filter) return;
            selectedInventoryFilter = filter;
            ApplySelection();
        }

        internal void Refresh() => Refresh(null);

        private void Refresh((RuneEngravingOperation Operation, string Text)? result)
        {
            if (!ReferenceEquals(shownWorld, host.World))
            {
                shownWorld = host.World;
                selectedCategory = RuneHostCategory.Trap;
                selectedTargetId = null;
                selectedTriggerSlot = CharacterTriggerSlot.None;
                selectedSlotIndex = null;
                selectedSubTab = RuneWorkshopTab.Assembly;
                selectedInventoryFilter = RuneInventoryFilter.All;
                lastAppliedRevision = null;
                view.ClearError();
                if (IsOpen)
                {
                    view.SetOpen(false);
                    view.SetOpen(true);
                }
            }
            if (!IsOpen) return;
            if (shownWorld == null || !shownWorld.HasRuneWorkshop)
            {
                if (lastAppliedRevision.HasValue) return;
                ShowPatterns(null, null);
                lastAppliedRevision = (-1, 0, 0, 0, 0, 0, 0, 0);
                view.ApplySnapshot(new RuneWorkshopSnapshotViewModel(++viewRevision, selectedCategory,
                    null, null, null, null, null, new RunePreviewViewModel(null, null, null, null,
                        null, 0, false, false, "이 월드에는 기질 공방이 없습니다.")));
                return;
            }

            var revision = (shownWorld.RuneWorkshopQueries.Revision, shownWorld.RuneWorkshopCoreLevel,
                shownWorld.Facilities.LayoutRevision, shownWorld.Facilities.StockContentsRevision,
                shownWorld.Defense.Revision, shownWorld.IndividualItems.Revision,
                shownWorld.EquipmentQuery.Revision, shownWorld.Residents.WorkSettingsRevision);
            if (lastAppliedRevision == revision) return;
            lastAppliedRevision = revision;
            viewRevision++;
            ApplySelection(result);
        }

        private CircuitHostKind Kind => selectedCategory switch
        {
            RuneHostCategory.Trap => CircuitHostKind.Trap,
            RuneHostCategory.Weapon => CircuitHostKind.Weapon,
            RuneHostCategory.Resident => CircuitHostKind.Character,
            _ => throw new ArgumentOutOfRangeException()
        };

        private static string RowId(RuneWorkshopHostSummary target) =>
            target.TriggerSlot == CharacterTriggerSlot.None ? target.HostId : $"{(int)target.TriggerSlot}:{target.HostId}";

        private static string Name(RuneWorkshopHostSummary target) => target.TriggerSlot switch
        {
            CharacterTriggerSlot.OnHit => target.DisplayName + " · 피격",
            CharacterTriggerSlot.MoveWork => target.DisplayName + " · 이동·작업",
            CharacterTriggerSlot.NearDeath => target.DisplayName + " · 빈사",
            _ => target.DisplayName
        };

        private static string Tier(RuneTier tier) => tier switch
        {
            RuneTier.Common => "일반",
            RuneTier.Rare => "희귀",
            RuneTier.Legendary => "전설",
            _ => throw new ArgumentOutOfRangeException(nameof(tier))
        };

        private static float Percent(double fraction) => (float)(100 * fraction);

        private static string Buffer(int available, int capacity) =>
            capacity > 0 ? $"버퍼 {available}/{capacity}" : null;

        private void ApplySelection((RuneEngravingOperation Operation, string Text)? result = null, string selectedRow = null)
        {
            if (!IsOpen || shownWorld == null || !shownWorld.HasRuneWorkshop) return;
            var queries = shownWorld.RuneWorkshopQueries;
            var policy = queries.Catalog.EngravingPolicy;
            bool unlocked = shownWorld.RuneWorkshopCoreLevel >= policy.MinimumDungeonCoreLevel;
            if (!unlocked) selectedSubTab = RuneWorkshopTab.Assembly;
            levelLock.text = $"Lv.{policy.MinimumDungeonCoreLevel} 해금";

            var targets = new List<RuneWorkshopHostSummary>();
            shownWorld.CollectRuneWorkshopTargets(Kind, targets);
            var rows = new RuneTargetRowViewModel[targets.Count];
            int selected = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                var key = new CircuitHostKey(Kind, target.HostId, target.TriggerSlot);
                string id = RowId(target);
                if (selectedRow != null ? id == selectedRow :
                    target.HostId == selectedTargetId && target.TriggerSlot == selectedTriggerSlot) selected = i;
                string tier = "문양 없음";
                float risk = 0;
                if (queries.TryGetBinding(key, out var bound))
                {
                    tier = Tier(queries.PatternInstances[bound.PatternInstanceId].Definition.Tier);
                    risk = Percent(bound.CompiledCircuit.TotalInstabilityChance);
                }
                rows[i] = new RuneTargetRowViewModel(id, Name(target), tier, risk, risk > 0,
                    Buffer(target.AvailableBuffer, target.BufferCapacity));
            }

            string currentId = targets.Count == 0 ? null : rows[selected].Id;
            var current = currentId == null ? default : targets[selected];
            if (current.HostId != selectedTargetId || current.TriggerSlot != selectedTriggerSlot) selectedSlotIndex = null;
            selectedTargetId = current.HostId;
            selectedTriggerSlot = current.TriggerSlot;
            HostCircuitBinding binding = null;
            if (currentId != null)
                queries.TryGetBinding(SelectedHost, out binding);
            var pattern = binding == null ? null : queries.PatternInstances[binding.PatternInstanceId];
            if (pattern == null || selectedSlotIndex == pattern.TriggerSlotIndex || selectedSlotIndex >= pattern.Slots.Count)
                selectedSlotIndex = null;

            ShowPatterns(queries, pattern);
            string buffer = currentId == null ? null : rows[selected].Buffer;
            var slots = pattern == null ? null : Slots(queries.Catalog, pattern, binding, buffer);
            var preview = binding == null
                ? new RunePreviewViewModel(currentId == null ? null : "장착한 문양 없음", null, null, buffer, null, 0, false, false)
                : Preview(queries.Catalog, binding.CompiledCircuit, buffer);
            bool relay = binding?.CompiledCircuit.HasRelay == true;
            view.ApplySnapshot(new RuneWorkshopSnapshotViewModel(viewRevision, selectedCategory, rows,
                currentId, slots, selectedSlotIndex, Inventory(queries, pattern != null && !pattern.IsLocked), preview,
                selectedSubTab, selectedInventoryFilter,
                unlocked ? Engraving(queries, pattern, result) : default,
                relay ? RelayOptions(queries, binding.Host) : null,
                binding?.RelayTargetHost is CircuitHostKey linked ? RelayId(linked) : null,
                relay ? $"최대 {policy.MaxRelayHops}회" : null));
        }

        private List<RuneInventoryItemViewModel> Inventory(IRuneWorkshopQueries queries, bool editable)
        {
            var inventory = new List<RuneInventoryItemViewModel>();
            foreach (var pair in queries.OwnedRunes)
            {
                if (pair.Value <= 0) continue;
                var rune = queries.Catalog.Runes[pair.Key];
                if (selectedInventoryFilter switch
                {
                    RuneInventoryFilter.Action => rune.Category != RuneCategory.Action,
                    RuneInventoryFilter.Buff => rune.Category != RuneCategory.Buff,
                    RuneInventoryFilter.Structure => rune.Category != RuneCategory.Structural,
                    _ => false
                }) continue;
                inventory.Add(new RuneInventoryItemViewModel(rune.Id, rune.DisplayName, pair.Value,
                    editable, $"{Tier(rune.Tier)} · 출력 {rune.OutputCost:0.##} · 재무장 ×{rune.CooldownMultiplier:0.##}"));
            }
            return inventory;
        }

        private RuneSlotNodeViewModel[] Slots(RuneCatalog catalog, CircuitPatternInstance pattern,
            HostCircuitBinding binding, string buffer)
        {
            var nodes = new RuneSlotNodeViewModel[pattern.Slots.Count];
            var steps = binding.CompiledCircuit.Steps;
            var orders = new int[nodes.Length];
            for (int i = 0; i < steps.Count; i++) orders[steps[i].SlotIndex] = i + 1;
            var nextRow = new int[nodes.Length];
            foreach (var root in pattern.Slots)
                if (root.ParentIndex < 0) Visit(root, false);
            return nodes;

            void Visit(CircuitSlotNode node, bool mix)
            {
                int index = node.Index;
                bool trigger = index == pattern.TriggerSlotIndex;
                var rune = binding.SlotRunes.TryGetValue(index, out string id) ? catalog.Runes[id] : null;
                bool action = rune?.Category == RuneCategory.Action;
                RuneBindingViewModel[] materials = null;
                if (orders[index] > 0 && rune?.AcceptsMaterialItem == true)
                {
                    binding.SlotPrimaryItemIds.TryGetValue(index, out string primary);
                    binding.SlotSecondaryItemIds.TryGetValue(index, out string secondary);
                    bool dual = mix && action;
                    materials = new RuneBindingViewModel[dual ? 2 : 1];
                    materials[0] = Material(rune, primary, rune.MaterialOptional && secondary == null, buffer);
                    if (dual) materials[1] = Material(rune, secondary, true, buffer);
                }
                bool hot = binding.CompiledCircuit.TotalInstabilityChance > 0 &&
                    (node.IsCrackedSlot || rune?.InstabilityContribution > 0 || binding.SlotSecondaryItemIds.ContainsKey(index));
                nodes[index] = new RuneSlotNodeViewModel(index, node.Depth, nextRow[node.Depth]++, orders[index],
                    trigger ? pattern.Definition.DisplayName : rune?.DisplayName,
                    node.ParentIndex < 0 ? null : node.ParentIndex, trigger, trigger && pattern.Definition.TriggerMovable,
                    rune != null, pattern.IsLocked, node.IsCrackedSlot, pattern.CorruptionState != CorruptionState.None,
                    hot, materials);
                bool consumesModifiers = action || (rune?.Category == RuneCategory.Buff && rune.PostTriggerEffect != RunePostTriggerEffect.FriendFoe);
                if (trigger || consumesModifiers) mix = false;
                if (rune?.PostTriggerEffect == RunePostTriggerEffect.DoubleMix) mix = true;
                foreach (int child in node.ChildIndices) Visit(pattern.Slots[child], mix);
            }
        }

        private RuneItemOptionViewModel ItemOption(MaterialItemDescriptor item, string prefix = null)
        {
            string label = $"{item.DisplayName} ×{shownWorld.ReadAvailableWarehouseItemStock(item.ItemId)}";
            return new(item.ItemId, prefix == null ? label : prefix + " " + label);
        }

        private RuneBindingViewModel Material(RuneDefinition rune, string selected, bool optional, string buffer)
        {
            var options = new List<RuneItemOptionViewModel>();
            if (optional) options.Add(new RuneItemOptionViewModel("", "결합 해제"));
            bool hasPreference = rune.RequiredMaterialTags.Count > 0;
            var improvised = new List<MaterialItemDescriptor>();
            foreach (var item in shownWorld.RuneWorkshopQueries.Catalog.Materials.Values)
            {
                if (rune.MatchesPreferredMaterial(item))
                    options.Add(ItemOption(item, hasPreference ? "[추천]" : null));
                else
                    improvised.Add(item);
            }
            for (int i = 0; i < improvised.Count; i++)
                options.Add(ItemOption(improvised[i], "[변칙]"));
            string stock = selected == null ? null : $"창고 {shownWorld.ReadAvailableWarehouseItemStock(selected)}";
            if (stock != null && buffer != null) stock += " · " + buffer;
            return new RuneBindingViewModel(options, selected, stock);
        }

        private static string RelayId(CircuitHostKey key) => $"{(int)key.Kind}:{(int)key.TriggerSlot}:{key.HostId}";

        private List<RuneItemOptionViewModel> RelayOptions(IRuneWorkshopQueries queries, CircuitHostKey source)
        {
            var options = new List<RuneItemOptionViewModel> { new("", "연결 해제") };
            var targets = new List<RuneWorkshopHostSummary>();
            Add(CircuitHostKind.Trap, "함정");
            Add(CircuitHostKind.Weapon, "무기");
            Add(CircuitHostKind.Character, "주민");
            return options;

            void Add(CircuitHostKind kind, string label)
            {
                targets.Clear();
                shownWorld.CollectRuneWorkshopTargets(kind, targets);
                foreach (var target in targets)
                {
                    var key = new CircuitHostKey(kind, target.HostId, target.TriggerSlot);
                    if (key != source && queries.TryGetBinding(key, out _))
                        options.Add(new RuneItemOptionViewModel(RelayId(key), label + " · " + Name(target)));
                }
            }
        }

        private static RunePreviewViewModel Preview(RuneCatalog catalog, CompiledCircuit circuit, string buffer)
        {
            var order = new List<string>();
            foreach (var step in circuit.Steps) order.Add(step.Rune.DisplayName);
            var reactions = new List<string>(circuit.PredictedKeywords);
            reactions.AddRange(circuit.PredictedSynergies);
            foreach (var label in circuit.PredictedAntiSynergies) reactions.Add("역시너지 · " + label);
            var cost = new List<string>();
            foreach (var item in circuit.MaterialRequirements)
                cost.Add($"{catalog.Materials[item.ItemId].DisplayName} ×{item.Units}");
            return new RunePreviewViewModel(string.Join(" → ", order), reactions,
                cost.Count == 0 ? "소모 없음" : "1회 " + string.Join(", ", cost), buffer,
                $"출력 {circuit.TotalOutputCost:0.##} · 재무장 ×{circuit.CooldownMultiplier:0.##}",
                Percent(circuit.TotalInstabilityChance), circuit.TotalInstabilityChance > 0,
                circuit.ValidationError == null && order.Count > 0, circuit.ValidationError);
        }

        private RuneEngravingStateViewModel Engraving(IRuneWorkshopQueries queries, CircuitPatternInstance pattern,
            (RuneEngravingOperation Operation, string Text)? result)
        {
            if (selectedSubTab != RuneWorkshopTab.Engraving) return new RuneEngravingStateViewModel(true);
            var policy = queries.Catalog.EngravingPolicy;
            var recipe = policy.Catalyst;
            var inputs = new List<RuneItemOptionViewModel>();
            foreach (var pair in queries.OwnedRunes)
            {
                var rune = queries.Catalog.Runes[pair.Key];
                if (pair.Value > 0 && rune.Tier != RuneTier.Legendary)
                    inputs.Add(new RuneItemOptionViewModel(pair.Key, $"{rune.DisplayName} ×{pair.Value}"));
            }
            var catalysts = new List<RuneItemOptionViewModel>();
            foreach (var item in queries.Catalog.Materials.Values)
                catalysts.Add(ItemOption(item));

            string price = $"기질 {recipe.InputCount}개 · 촉매 1개";
            if (recipe.MineralUnits > 0) price += " · " + Cost(recipe.MineralUnits);
            if (recipe.InputCount != 3) price += " (이 화면은 3개만 지원)";
            string name = pattern == null ? "장착한 문양 없음" :
                $"{pattern.Definition.DisplayName} · {pattern.Slots.Count}칸 · 균열 {pattern.CrackedSlotIndices.Count}";
            if (pattern != null && queries.FreeReengraveCharges == 0 && policy.ReengraveCost > 0)
                name += " · " + Cost(policy.ReengraveCost);
            string status = pattern?.CorruptionState switch
            {
                CorruptionState.CursedLocked => "저주 · 수정 불가",
                CorruptionState.CorruptedBonus => pattern.CorruptionBonusKind == CorruptionBonusKind.FixedMultiSplitCost
                    ? "타락 · 분열 소모 고정" : "타락 · 방 공명 아군 제외",
                _ => queries.FreeCorruptCharges > 0 ? $"무료 {queries.FreeCorruptCharges}회" : Cost(policy.CorruptCost)
            };
            if (result.HasValue)
            {
                var (operation, text) = result.Value;
                if (operation == RuneEngravingOperation.Transmute) price = text + "\n" + price;
                if (operation == RuneEngravingOperation.Reengrave) name = text + "\n" + name;
                if (operation == RuneEngravingOperation.Corrupt) status = text + "\n" + status;
            }
            double total = policy.JackpotWeight + policy.CrackWeight + policy.RerollWeight;
            return new RuneEngravingStateViewModel(true, inputs, catalysts, price, recipe.InputCount == 3,
                name + " · 기본 확률", queries.FreeReengraveCharges, Percent(policy.JackpotWeight / total),
                Percent(policy.CrackWeight / total), pattern != null && !pattern.IsLocked, status,
                pattern?.CorruptionState == CorruptionState.None);

            string Cost(int units)
            {
                if (units == 0) return "소모 없음";
                string mineral = queries.Catalog.Materials.TryGetValue(recipe.MineralItemId, out var item)
                    ? item.DisplayName : host.Definition.ItemDisplayName(recipe.MineralItemId);
                return $"{mineral} ×{units}";
            }
        }

        private CircuitHostKey SelectedHost => new(Kind, selectedTargetId, selectedTriggerSlot);

        private void ShowPatterns(IRuneWorkshopQueries queries, CircuitPatternInstance pattern)
        {
            var ids = new List<string>();
            var names = new Dictionary<string, string>();
            if (pattern != null)
            {
                ids.Add(pattern.InstanceId);
                names.Add(pattern.InstanceId, pattern.Definition.DisplayName);
                ids.Add("");
                names.Add("", "문양·기질 해제");
            }
            else if (selectedTargetId != null && queries != null)
            {
                var used = new HashSet<string>();
                foreach (var binding in queries.HostBindings.Values) used.Add(binding.PatternInstanceId);
                foreach (var candidate in queries.PatternInstances.Values)
                {
                    if (used.Contains(candidate.InstanceId)) continue;
                    foreach (var kind in candidate.Definition.AllowedHosts)
                    {
                        if (kind != Kind) continue;
                        ids.Add(candidate.InstanceId);
                        names.Add(candidate.InstanceId, $"{ids.Count}. {candidate.Definition.DisplayName} · {candidate.Slots.Count}칸 · 균열 {candidate.CrackedSlotIndices.Count}");
                        break;
                    }
                }
            }
            string prompt = ids.Count == 0 ? "장착 가능한 문양 없음" : "문양 선택";
            string Caption(string id) => id != null && names.TryGetValue(id, out var label) ? label : prompt;
            patternField.formatListItemCallback = patternField.formatSelectedValueCallback = Caption;
            patternField.choices = ids;
            patternField.SetValueWithoutNotify(pattern?.InstanceId);
            patternField.SetEnabled(ids.Count > 0 && pattern?.IsLocked != true);
        }

        private bool Current()
        {
            if (!IsOpen || host.GameplayBlocked) return false;
            if (!ReferenceEquals(shownWorld, host.World))
            {
                Refresh();
                return false;
            }
            return shownWorld != null && shownWorld.HasRuneWorkshop;
        }

        private bool TryBinding(out HostCircuitBinding binding)
        {
            binding = null;
            if (!Current()) return false;
            if (selectedTargetId != null && shownWorld.RuneWorkshopQueries.TryGetBinding(SelectedHost, out binding)) return true;
            view.ShowError("장착한 문양이 없습니다.");
            return false;
        }

        private void Complete(bool success, string reason, (RuneEngravingOperation Operation, string Text)? result = null)
        {
            if (!success)
            {
                view.ShowError(reason);
                return;
            }
            view.ClearError();
            lastAppliedRevision = null;
            Refresh(result);
        }

        private void ChangePattern(ChangeEvent<string> evt)
        {
            patternField.SetValueWithoutNotify(evt.previousValue);
            if (evt.newValue == null || !Current() || selectedTargetId == null) return;
            var commands = shownWorld.RuneWorkshopCommands;
            bool ok = string.IsNullOrEmpty(evt.newValue)
                ? commands.TryUnbindPattern(SelectedHost, out string reason)
                : commands.TryBindPattern(SelectedHost, evt.newValue, out reason);
            Complete(ok, reason);
        }

        private void OnEquipRune(int index, string runeId)
        {
            if (!TryBinding(out var binding)) return;
            var queries = shownWorld.RuneWorkshopQueries;
            var rune = queries.Catalog.Runes[runeId];
            var pattern = queries.PatternInstances[binding.PatternInstanceId];
            bool sensor = false;
            for (int i = pattern.Slots[pattern.TriggerSlotIndex].ParentIndex; i >= 0; i = pattern.Slots[i].ParentIndex)
                if (i == index) sensor = true;
            if (sensor || !rune.AcceptsMaterialItem || rune.MaterialOptional)
            {
                Equip(null);
                return;
            }

            var menu = new GenericDropdownMenu();
            int count = 0;
            bool hasPreference = rune.RequiredMaterialTags.Count > 0;
            var improvised = new List<MaterialItemDescriptor>();
            foreach (var item in queries.Catalog.Materials.Values)
            {
                if (rune.MatchesPreferredMaterial(item))
                {
                    count++;
                    string itemId = item.ItemId;
                    menu.AddItem(ItemOption(item, hasPreference ? "[추천]" : null).Label, false, () => Equip(itemId));
                }
                else improvised.Add(item);
            }
            for (int i = 0; i < improvised.Count; i++)
            {
                count++;
                string itemId = improvised[i].ItemId;
                menu.AddItem(ItemOption(improvised[i], "[변칙]").Label, false, () => Equip(itemId));
            }
            if (count == 0) view.ShowError("결합할 수 있는 재료가 없습니다.");
            else menu.DropDown(tree.worldBound, tree, DropdownMenuSizeMode.Auto);

            void Equip(string primary)
            {
                if (!TryBinding(out var current) || current != binding) return;
                selectedSlotIndex = index;
                Complete(shownWorld.RuneWorkshopCommands.TryEquipRune(binding.Host, index, runeId,
                    out string reason, primary), reason);
            }
        }

        private void OnUnequipSlot(int index)
        {
            if (!TryBinding(out var binding)) return;
            Complete(shownWorld.RuneWorkshopCommands.TryUnequipRune(binding.Host, index, out string reason), reason);
        }

        private void OnShiftTrigger(int direction)
        {
            if (!TryBinding(out var binding)) return;
            var pattern = shownWorld.RuneWorkshopQueries.PatternInstances[binding.PatternInstanceId];
            int destination = pattern.TriggerSlotIndex + direction;
            if (destination < 0 || destination >= pattern.Slots.Count)
            {
                view.ShowError("이동할 슬롯이 없습니다.");
                return;
            }
            Complete(shownWorld.RuneWorkshopCommands.TryMoveTrigger(pattern.InstanceId, destination, out string reason), reason);
        }

        private void OnBindSlotItem(int index, int zeroBasedBindingIndex, string itemId)
        {
            if (!TryBinding(out var binding)) return;
            binding.SlotPrimaryItemIds.TryGetValue(index, out string primary);
            binding.SlotSecondaryItemIds.TryGetValue(index, out string secondary);
            if (string.IsNullOrEmpty(itemId)) itemId = null;
            if (zeroBasedBindingIndex == 0) primary = itemId;
            else if (zeroBasedBindingIndex == 1) secondary = itemId;
            else { view.ShowError("잘못된 결합 칸입니다."); return; }
            Complete(shownWorld.RuneWorkshopCommands.TrySetMaterials(binding.Host, index, primary, secondary,
                out string reason), reason);
        }

        private void OnSelectRelayTarget(string id)
        {
            if (!TryBinding(out var binding)) return;
            CircuitHostKey? target = null;
            if (!string.IsNullOrEmpty(id))
            {
                foreach (var key in shownWorld.RuneWorkshopQueries.HostBindings.Keys)
                    if (RelayId(key) == id) { target = key; break; }
                if (!target.HasValue) { view.ShowError("릴레이 대상이 없습니다."); return; }
            }
            Complete(shownWorld.RuneWorkshopCommands.TrySetRelayTarget(binding.Host, target, out string reason), reason);
        }

        private void OnTestFire()
        {
            if (!TryBinding(out var binding)) return;
            var queries = shownWorld.RuneWorkshopQueries;
            if (binding.CompiledCircuit.ValidationError != null)
            {
                view.ShowError(binding.CompiledCircuit.ValidationError);
                return;
            }
            var simulation = RunePreviewSimulator.Simulate(binding.CompiledCircuit, queries.Catalog);
            var steps = new List<RuneTestFireStepViewModel>(simulation.Steps.Count);
            double damage = 0, stun = 0;
            foreach (var step in simulation.Steps)
            {
                damage += step.EstimatedDamage;
                stun += step.EstimatedStun;
                var badges = new List<string>(step.AppliedKeywords);
                badges.AddRange(step.TriggeredReactions);
                steps.Add(new RuneTestFireStepViewModel(step.Notes, badges, step.SlotIndex));
            }
            view.ClearError();
            view.ApplyTestFireResult(new RuneTestFireResultViewModel(steps,
                $"허수아비 · 피해 {damage:0.##} · 기절 {stun:0.##}",
                $"과부하 {simulation.InstabilityPercent:0.##}% · {simulation.EstimatedOverloadBacklashSummary}"));
        }

        private void OnTransmuteCatalyst(string first, string second, string third, string catalystId)
        {
            if (!Current()) return;
            var catalog = shownWorld.RuneWorkshopQueries.Catalog;
            if (string.IsNullOrEmpty(catalystId) || !catalog.Materials.TryGetValue(catalystId, out var catalyst))
            {
                view.ShowError("촉매를 선택하세요.");
                return;
            }
            bool ok = shownWorld.RuneWorkshopCommands.TryTransmuteCatalyst(new[] { first, second, third },
                catalystId, catalyst.Tags, shownWorld.RuneWorkshopCoreLevel, out string created, out string reason);
            Complete(ok, reason, ok ? (RuneEngravingOperation.Transmute, "연성 · " + catalog.Runes[created].DisplayName) : null);
        }

        private void OnReengravePattern()
        {
            if (!TryBinding(out var binding)) return;
            bool ok = shownWorld.RuneWorkshopCommands.TryReengravePattern(binding.PatternInstanceId,
                shownWorld.RuneWorkshopCoreLevel, shownWorld.RuneWorkshopQueries.FreeReengraveCharges > 0,
                out var outcome, out string reason);
            Complete(ok, reason, (RuneEngravingOperation.Reengrave, outcome switch
            {
                RuneReengraveOutcome.ExtraSlot => "슬롯 +1",
                RuneReengraveOutcome.CrackedSlot => "균열 +1",
                RuneReengraveOutcome.Rerolled => "문양 변경",
                _ => null
            }));
        }

        private void OnCorruptPattern()
        {
            if (!TryBinding(out var binding)) return;
            bool ok = shownWorld.RuneWorkshopCommands.TryCorruptEngraving(binding.PatternInstanceId,
                shownWorld.RuneWorkshopCoreLevel, shownWorld.RuneWorkshopQueries.FreeCorruptCharges > 0,
                out var outcome, out string reason);
            Complete(ok, reason, (RuneEngravingOperation.Corrupt, outcome switch
            {
                RuneCorruptionOutcome.CorruptedBonus => "타락 성공",
                RuneCorruptionOutcome.CursedLocked => "저주 · 문양 잠금",
                RuneCorruptionOutcome.Shattered => "문양 파괴",
                _ => null
            }));
        }
    }
}
