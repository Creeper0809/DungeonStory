using System;
using System.Collections.Generic;
using System.Text;
using DungeonStory.World.Equipment;
using DungeonStory.World.Combat;
using DungeonStory.World.Inventory;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.UIElements;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridEquipmentPanel : IDisposable
    {
        private readonly GridWorldBehaviour host;
        private readonly VisualElement root;
        private readonly VisualElement panel = new() { name = "equipment-panel", focusable = true };
        private readonly TextField actorInput = new("주민 ID") { name = "equipment-actor" };
        private readonly Label current = Text(""), task = Text(""), availability = Text(""), outcome = Text(""), effects = Text("");
        private readonly DropdownField ammunition = new("탄약") { name = "equipment-ammunition" };
        private readonly DropdownField fireMode = new("공격 방식") { name = "equipment-fire-mode", choices = new List<string> { "정밀", "속사", "제압" }, index = 0 };
        private readonly GridEquipmentLoadoutView loadoutView;
        private readonly GridCharacterDyePanel dyes;
        private readonly DropdownField candidate = new("새 장비") { name = "equipment-candidate" };
        private readonly Button select, close, equip, replace, cancel;
        private readonly Button policyOpen, fittingToggle, dyeToggle, weaponToggle;
        private readonly VisualElement fitting = new() { name = "equipment-fitting" };
        private readonly VisualElement wardrobe = new() { name = "equipment-wardrobe" };
        private readonly VisualElement dyeOptions = new() { name = "equipment-dye-options" };
        private readonly VisualElement weaponOptions = new() { name = "equipment-weapon-options" };
        private Button activeTool;
        private readonly VisualElement weaponControls = new() { name = "equipment-weapon-controls" };
        private readonly GridEquipmentPolicyPanel policies;
        private readonly Dictionary<string, EquipmentDefinition> definitions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> candidateLabels = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> locations = new(StringComparer.Ordinal);
        private readonly List<ItemInstanceView> instances = new();
        private readonly StringBuilder text = new();
        private readonly IVisualElementScheduledItem refresh;
        private GridWorld world;
        private IReadOnlyList<EquippedItemView> shownLoadout;
        private string actor;
        private long shownItems = -1, shownEquipment = -1, shownLayout = -1;
        private bool disposed;
        private bool embedded;
        internal bool IsOpen { get; private set; }
        internal bool IsModalOpen => IsOpen && !embedded || policies.IsOpen;

        internal GridEquipmentPanel(GridWorldBehaviour host, VisualElement root)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            if (root == null) throw new ArgumentNullException(nameof(root));
            this.root = root;
            policies = new GridEquipmentPolicyPanel(host, root);
            loadoutView = new GridEquipmentLoadoutView(host.Definition.CharacterAppearance, RefreshAvailability, Unequip);
            dyes = new GridCharacterDyePanel(host.Definition.CharacterAppearance.Compile().Palette, Refresh);
            panel.AddToClassList("information-panel");
            var sheet = Resources.Load<StyleSheet>("GridInformationPanel");
            if (sheet != null) panel.styleSheets.Add(sheet);
            var heading = Row(); heading.name = "equipment-header";
            var title = Text("장비와 소지품"); title.name = "equipment-title"; heading.Add(title);
            policyOpen = Button("equipment-policy-open", "장비 정책", OpenPolicies);
            close = Button("equipment-close", "닫기", Hide); heading.Add(close); panel.Add(heading);
            HudIcons.Apply(close, "close", false, 16);
            var scroll = new ScrollView(ScrollViewMode.Vertical) { name = "equipment-scroll",
                horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            var controls = new VisualElement { name = "equipment-controls" }; controls.AddToClassList("information-options");
            actorInput.isDelayed = true;
            controls.Add(actorInput);
            select = Button("equipment-select-actor", "주민 선택", SelectActor); controls.Add(select);
            ammunition.formatSelectedValueCallback = id => string.IsNullOrEmpty(id) ? "선택 안 함" : host.Definition.ItemDisplayName(id);
            ammunition.formatListItemCallback = id => host.Definition.ItemDisplayName(id);
            current.name = "equipment-current"; task.name = "equipment-task"; effects.name = "equipment-effects";
            outcome.name = "equipment-outcome"; availability.name = "equipment-availability";
            controls.Add(current);
            dyeOptions.Add(dyes);
            wardrobe.Add(loadoutView); wardrobe.Add(dyeOptions);
            controls.Add(wardrobe);
            weaponOptions.Add(effects);
            var mode = Row(); mode.Add(fireMode); mode.Add(Button("weapon-mode", "공격 방식 적용", () => WeaponCommand(0)));
            var ammo = Row(); ammo.Add(ammunition); ammo.Add(Button("weapon-ammo", "탄약 선택", () => WeaponCommand(1)));
            weaponControls.Add(mode); weaponControls.Add(ammo);
            var weaponActions = Row();
            weaponActions.Add(Button("weapon-reload", "재장전", () => WeaponCommand(2), "reload"));
            weaponActions.Add(Button("weapon-cancel-reload", "장전 중단", () => WeaponCommand(3), "cancel"));
            weaponActions.Add(Button("weapon-unload", "탄약 꺼내기", () => WeaponCommand(4), "unload")); weaponControls.Add(weaponActions);
            weaponOptions.Add(weaponControls); controls.Add(weaponOptions);
            fitting.style.display = DisplayStyle.None;
            var fittingActions = Row(); fittingActions.name = "equipment-fitting-actions";
            fittingToggle = Button("equipment-fitting-toggle", "새 장비", () => ToggleTool(fittingToggle));
            dyeToggle = Button("equipment-dye-toggle", "염색", () => ToggleTool(dyeToggle));
            weaponToggle = Button("equipment-weapon-toggle", "무기", () => ToggleTool(weaponToggle));
            dyeToggle.style.display = weaponToggle.style.display = DisplayStyle.None;
            fittingActions.Add(fittingToggle); fittingActions.Add(dyeToggle); fittingActions.Add(weaponToggle);
            fittingActions.Add(policyOpen); controls.Add(fittingActions);
            fitting.Add(candidate); fitting.Add(availability);
            var actions = Row();
            equip = Button("equipment-equip", "착용", Equip, "equipment");
            replace = Button("equipment-replace", "교체", Replace, "swap");
            equip.AddToClassList("campaign-primary"); actions.Add(equip); actions.Add(replace); fitting.Add(actions); controls.Add(fitting);
            var progress = new VisualElement { name = "equipment-progress" };
            progress.Add(task);
            cancel = Button("equipment-cancel", "착용 취소", Cancel, "cancel"); progress.Add(cancel);
            controls.Add(progress);
            controls.Add(outcome); scroll.Add(controls); panel.Add(scroll); root.Add(panel);
            candidate.formatListItemCallback = CandidateLabel; candidate.formatSelectedValueCallback = CandidateLabel;
            candidate.RegisterValueChangedCallback(SelectionChanged);
            panel.RegisterCallback<KeyDownEvent>(OnKey);
            refresh = panel.schedule.Execute(Refresh).Every(200);
            Hide();
        }

        internal void Show()
        {
            if (disposed) throw new ObjectDisposedException(nameof(GridEquipmentPanel));
            Mount(root, false);
            policies.Hide();
            actor = null; actorInput.SetValueWithoutNotify("");
            Invalidate(); outcome.text = ""; task.text = ""; availability.text = ""; effects.text = "";
            candidateLabels.Clear();
            Choices(candidate, new List<string>());
            IsOpen = true; panel.style.display = DisplayStyle.Flex; panel.BringToFront();
            refresh.Resume(); Refresh(); actorInput.Focus();
        }

        internal void Show(string residentId)
        {
            if (disposed) throw new ObjectDisposedException(nameof(GridEquipmentPanel));
            Mount(root, false);
            policies.Hide();
            if (string.IsNullOrWhiteSpace(residentId)) throw new ArgumentException("장비를 표시할 주민 ID가 필요합니다.", nameof(residentId));
            actor = residentId; actorInput.SetValueWithoutNotify(actor);
            Invalidate(); outcome.text = "";
            IsOpen = true; panel.style.display = DisplayStyle.Flex; panel.BringToFront();
            refresh.Resume(); Refresh();
        }

        internal void ShowInInspector(string residentId, VisualElement container)
        {
            if (disposed || IsModalOpen) return;
            if (IsOpen && embedded && actor == residentId && panel.parent == container) return;
            Mount(container, true);
            actor = residentId; actorInput.SetValueWithoutNotify(actor);
            Invalidate(); outcome.text = "";
            IsOpen = true; panel.style.display = DisplayStyle.Flex;
            refresh.Resume(); Refresh();
        }
        internal void HideInInspector() { if (embedded) Hide(); }
        private void ToggleTool(Button tool)
        {
            if (!embedded)
            {
                fitting.style.display = fitting.style.display.value == DisplayStyle.None ? DisplayStyle.Flex : DisplayStyle.None;
                return;
            }
            SetTool(activeTool == tool ? null : tool);
        }

        private void SetTool(Button tool)
        {
            activeTool?.RemoveFromClassList("tab-selected");
            activeTool = tool;
            activeTool?.AddToClassList("tab-selected");
            fitting.style.display = tool == fittingToggle ? DisplayStyle.Flex : DisplayStyle.None;
            wardrobe.style.display = tool == null || tool == dyeToggle ? DisplayStyle.Flex : DisplayStyle.None;
            wardrobe.EnableInClassList("choosing-dye", tool == dyeToggle);
            dyeOptions.style.display = !embedded || tool == dyeToggle ? DisplayStyle.Flex : DisplayStyle.None;
            RefreshWeaponVisibility();
        }

        private void RefreshWeaponVisibility()
        {
            bool armed = weaponToggle.style.display.value == DisplayStyle.Flex;
            weaponOptions.style.display = !embedded || (armed ? activeTool == weaponToggle : activeTool == null)
                ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void Mount(VisualElement container, bool inInspector)
        {
            // Keep fitting controls reachable at the top of the fixed inspector.
            if (embedded != inInspector)
            {
                var actions = panel.Q("equipment-fitting-actions");
                if (inInspector) actions.PlaceBehind(wardrobe);
                else actions.PlaceInFront(weaponOptions);
                panel.Q("equipment-fitting").PlaceInFront(actions);
            }
            embedded = inInspector;
            loadoutView.SetCompact(embedded);
            SetTool(null);
            dyeToggle.style.display = weaponToggle.style.display = DisplayStyle.None;
            panel.EnableInClassList("embedded-equipment", embedded);
            if (panel.parent != container) container.Add(panel);
            actorInput.style.display = select.style.display = close.style.display = embedded ? DisplayStyle.None : DisplayStyle.Flex;
            panel.Q("equipment-title").style.display = embedded ? DisplayStyle.None : DisplayStyle.Flex;
        }

        internal void Hide()
        {
            policies.Hide();
            IsOpen = false; panel.style.display = DisplayStyle.None; refresh?.Pause();
        }
        private void OpenPolicies() { Hide(); policies.Show(); }

        internal void Refresh()
        {
            if (disposed || !IsOpen) return;
            if (world != host.World)
            {
                loadoutView.Reset();
                world = host.World; Invalidate(); definitions.Clear(); locations.Clear();
                if (world != null)
                    foreach (var definition in world.EquipmentQuery.Definitions) definitions.Add(definition.Item, definition);
            }
            if (world == null)
            {
                dyes.Refresh(null, null);
                current.style.display = DisplayStyle.Flex; loadoutView.style.display = DisplayStyle.None;
                weaponControls.style.display = DisplayStyle.None;
                current.text = "월드를 준비하고 있습니다."; effects.text = "";
                equip.SetEnabled(false); replace.SetEnabled(false); cancel.SetEnabled(false);
                return;
            }
            if (actor == null || world.Bodies.ReadBodyPlan(actor) == null)
            {
                dyes.Refresh(null, world.Appearance);
                current.style.display = DisplayStyle.Flex; loadoutView.style.display = DisplayStyle.None;
                weaponControls.style.display = DisplayStyle.None;
                current.text = actor == null ? "주민 ID를 입력하고 주민 선택을 누르세요." : "주민을 찾을 수 없습니다."; effects.text = "";
                equip.SetEnabled(false); replace.SetEnabled(false); cancel.SetEnabled(false);
                candidate.SetEnabled(false); return;
            }
            var loadout = world.EquipmentQuery.ReadLoadout(actor);
            bool loadoutChanged = !ReferenceEquals(shownLoadout, loadout);
            current.style.display = DisplayStyle.None; loadoutView.style.display = DisplayStyle.Flex;
            shownLoadout = loadout;
            loadoutView.Refresh(actor, world.Bodies, loadout, world.Appearance);
            dyes.Refresh(actor, world.Appearance);
            bool canDye = dyes.style.display.value == DisplayStyle.Flex;
            dyeToggle.style.display = embedded && canDye ? DisplayStyle.Flex : DisplayStyle.None;
            if (!canDye && activeTool == dyeToggle) SetTool(null);
            if (loadoutChanged || shownItems != world.IndividualItems.Revision || shownEquipment != world.EquipmentQuery.Revision ||
                shownLayout != world.Facilities.LayoutRevision)
                RefreshCandidates();
            bool busy = world.EquipmentQuery.TryReadTask(actor, out var active);
            task.text = busy ? $"{(active.Kind == EquipmentTaskKind.Unequip ? "벗는 중" : active.Kind == EquipmentTaskKind.Return ? "창고로 반환" : active.Kind == EquipmentTaskKind.WeaponSwitch ? "무기 교체" : "착용 준비")} · {LabelForInstance(active.Instance)} · {active.Progress:P0}" : "";
            cancel.SetEnabled(busy);
            task.style.display = cancel.style.display = busy ? DisplayStyle.Flex : DisplayStyle.None;
            RefreshAvailability();
            bool armed = world.EquipmentQuery.TryReadWeapon(actor, out var weapon);
            weaponToggle.style.display = embedded && armed ? DisplayStyle.Flex : DisplayStyle.None;
            if (!armed && activeTool == weaponToggle) SetTool(null);
            RefreshWeaponVisibility();
            if (armed)
            {
                weaponControls.style.display = DisplayStyle.Flex;
                var spec = weapon.Definition; var verb = spec.Verbs[weapon.Verb];
                effects.text = $"무기 · {LabelForInstance(weapon.Instance)} · {QualityLabel(weapon.Quality)} / {weapon.Material.Label}\n기본 피해 {verb.Damage:0.##} ({DamageLabel(verb.DamageKind)}) · 관통 {verb.Penetration:0.##} · 간격 {verb.Seconds:0.##}초 · 사거리 {spec.MaximumRange:0.##}칸\n탄창 {weapon.Loaded}/{spec.MagazineCapacity} · 장전 예약 {weapon.Reserved} · 남은 {weapon.ReloadRemaining:0.##}초 · {fireMode.choices[(int)weapon.Mode]}\n마나 {spec.ManaCost:0.##} · 내구 {weapon.Condition:P0}";
                var choices = new List<string>(); foreach (var a in spec.Ammunition) choices.Add(a.Item);
                if (string.Join("|", ammunition.choices) != string.Join("|", choices)) {
                    Choices(ammunition, choices);
                    if (choices.Count > 0) ammunition.SetValueWithoutNotify(weapon.Ammunition ?? choices[0]);
                }
                if (loadoutChanged) fireMode.SetValueWithoutNotify(fireMode.choices[(int)weapon.Mode]);
                return;
            }
            weaponControls.style.display = DisplayStyle.None;
            effects.text = world.EquipmentQuery.TryReadAttack(actor, out var attack)
                ? $"무기 공격 · 부위 피해 {attack.InjuryFraction:P0} · 간격 {attack.Interval:0.##}초 · 사거리 {attack.Range:0.##}칸\n보온 점수 · {world.EquipmentQuery.ReadWarmth(actor):0.##}"
                : $"보온 · {world.EquipmentQuery.ReadWarmth(actor):0.##}";
        }

        private static string DamageLabel(WeaponDamageKind value) => value switch { WeaponDamageKind.Slash => "베기", WeaponDamageKind.Pierce => "찌르기", _ => "타격" };
        private static string QualityLabel(WeaponQuality value) => value switch { WeaponQuality.Awful => "최하급", WeaponQuality.Poor => "하급", WeaponQuality.Normal => "일반", WeaponQuality.Good => "양질", WeaponQuality.Excellent => "우수", WeaponQuality.Masterwork => "명품", WeaponQuality.Legendary => "전설", _ => "신화" };
        private void WeaponCommand(int operation)
        {
            if (world == null || actor == null) return;
            string reason; bool success;
            switch (operation) {
                case 0: success = world.Equipment.TrySelectWeaponMode(actor, (WeaponFireMode)fireMode.index, 0, out reason); break;
                case 1: success = world.Equipment.TrySelectAmmunition(actor, ammunition.value, out reason); break;
                case 2: success = world.Equipment.TryReloadWeapon(actor, out reason); break;
                case 3: success = world.Equipment.TryCancelWeaponReload(actor, out reason); break;
                default: success = world.Equipment.TryUnloadWeapon(actor, out reason); break;
            }
            outcome.text = success ? "무기 지시 반영" : reason; Invalidate(); Refresh();
        }
        private void RefreshCandidates()
        {
            shownItems = world.IndividualItems.Revision; shownEquipment = world.EquipmentQuery.Revision;
            shownLayout = world.Facilities.LayoutRevision;
            locations.Clear(); locations.Add(IndividualContainerKey.Character(actor), "자기 소지품");
            foreach (var facility in world.Facilities.Snapshots)
                locations.Add(IndividualContainerKey.Facility(facility.Id), $"시설 ({facility.Cell.X}, {facility.Cell.Y})");
            world.IndividualItems.Collect(null, instances);
            var choices = new List<string>(); candidateLabels.Clear();
            foreach (var instance in instances)
            {
                if (!locations.TryGetValue(instance.Container, out var location) && ItemInstances.TryReadLooseLocation(instance.Container, out var site, out int x, out int y) && site == WorldSites.Local) location = $"바닥 ({x}, {y})";
                if (location == null || !definitions.TryGetValue(instance.Item, out var definition)) continue;
                choices.Add(instance.Id);
                candidateLabels.Add(instance.Id, $"{definition.Label} · {location} · 상태 {instance.Condition:P0}" +
                    (instance.Reserved ? " · 예약 중" : "") + " · #" + ShortId(instance.Id));
            }
            choices.Sort((a, b) => StringComparer.Ordinal.Compare(candidateLabels[a], candidateLabels[b]));
            Choices(candidate, choices);
            candidate.SetEnabled(choices.Count > 0);
        }

        private void RefreshAvailability()
        {
            string selected = candidate.value;
            if (string.IsNullOrEmpty(selected) || !candidateLabels.ContainsKey(selected))
            {
                availability.text = candidateLabels.Count == 0 ? "자기 소지품이나 시설에 개별 장비가 없습니다." : "착용할 실물을 선택하세요.";
                equip.SetEnabled(false); replace.SetEnabled(false); return;
            }
            var decision = world.EquipmentQuery.EvaluateEquip(actor, selected);
            equip.SetEnabled(decision.Allowed);
            text.Clear();
            if (!embedded) text.Append(candidateLabels[selected]).Append('\n');
            text.Append("착용 · ").Append(decision.Allowed ? "가능" : decision.Reason);
            if (loadoutView.SelectedInstance != null)
            {
                var swap = world.EquipmentQuery.EvaluateEquip(actor, selected, loadoutView.SelectedInstance);
                replace.SetEnabled(swap.Allowed);
                text.Append("\n교체 · ").Append(swap.Allowed ? "가능" : swap.Reason);
            }
            else replace.SetEnabled(false);
            availability.text = text.ToString();
        }

        private void SelectActor()
        {
            string selected = actorInput.value?.Trim();
            if (string.IsNullOrWhiteSpace(selected)) { outcome.text = "주민 ID를 입력하세요."; return; }
            Show(selected);
        }
        private void Equip() => Request(null);
        private void Replace() => Request(loadoutView.SelectedInstance);
        private void Request(string replacing)
        {
            if (!CurrentWorld()) return;
            bool accepted = world.Equipment.TryRequestEquip(actor, candidate.value, out string reason, replacing);
            outcome.text = accepted ? "" : reason;
            Invalidate(); Refresh();
        }
        private void Cancel()
        {
            if (!CurrentWorld()) return;
            outcome.text = world.Equipment.TryCancelEquipOrder(actor, out string reason) ? "" : reason;
            Invalidate(); Refresh();
        }
        private void Unequip(string instance)
        {
            if (!CurrentWorld()) return;
            outcome.text = world.Equipment.TryUnequip(actor, instance, out string reason) ? "" : reason;
            Invalidate(); Refresh();
        }
        private bool CurrentWorld()
        {
            if (world == host.World && world != null) return true;
            Refresh(); outcome.text = "월드가 바뀌었습니다. 장비를 다시 선택하세요."; return false;
        }
        private void Invalidate() { shownItems = shownEquipment = shownLayout = -1; shownLoadout = null; }
        private void SelectionChanged(ChangeEvent<string> evt) { if (world != null && IsOpen) RefreshAvailability(); }
        private string CandidateLabel(string id) => id != null && candidateLabels.TryGetValue(id, out var label) ? label : "선택 안 함";
        private string LabelForInstance(string id) => world.IndividualItems.TryRead(id, out var item) && definitions.TryGetValue(item.Item, out var definition)
            ? definition.Label : "장비";
        private static string ShortId(string id) => id.Length <= 8 ? id : id.Substring(0, 8);
        private static void Choices(DropdownField field, List<string> choices)
        {
            string previous = field.value; field.choices = choices;
            field.SetValueWithoutNotify(previous != null && choices.Contains(previous) ? previous : "");
        }
        private static Label Text(string value)
        {
            var label = new Label(value) { enableRichText = false }; label.AddToClassList("information-text"); return label;
        }
        private static VisualElement Row()
        {
            var row = new VisualElement(); row.AddToClassList("campaign-command-row"); return row;
        }
        private static Button Button(string name, string label, Action action, string icon = null)
        {
            var button = new Button(action) { name = name, text = label };
            if (icon != null) HudIcons.Apply(button, icon, true, 14);
            return button;
        }
        private void OnKey(KeyDownEvent evt)
        {
            if (evt.keyCode != KeyCode.Escape) return;
            Hide(); evt.StopPropagation();
        }
        public void Dispose()
        {
            if (disposed) return;
            Hide(); disposed = true;
            policyOpen.clicked -= OpenPolicies; policies.Dispose(); loadoutView.Dispose();
            select.clicked -= SelectActor; close.clicked -= Hide; equip.clicked -= Equip; replace.clicked -= Replace;
            cancel.clicked -= Cancel;
            candidate.UnregisterValueChangedCallback(SelectionChanged);
            panel.UnregisterCallback<KeyDownEvent>(OnKey); panel.RemoveFromHierarchy();
        }
    }
}
