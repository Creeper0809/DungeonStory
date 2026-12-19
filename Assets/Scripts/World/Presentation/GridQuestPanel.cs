using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Quests;
using DungeonStory.World.Quests.Integration;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridQuestPanel : IDisposable
    {
        private readonly GridWorldBehaviour host;
        private readonly Func<string> selectedFacility, selectedCharacter;
        private readonly VisualElement panel = new() { name = "quest-panel", focusable = true };
        private readonly DropdownField definition = new("의뢰 내용") { name = "quest-definition" };
        private readonly DropdownField targetChoice = new("의뢰 대상") { name = "quest-target" };
        private readonly Dictionary<string, (string Key, string Label, QuestTargetKind Kind)> targetOptions = new(StringComparer.Ordinal);
        private sealed class SlotRow
        {
            internal QuestTargetSlotSO Slot;
            internal DropdownField Choice;
            internal Button Apply;
            internal string Value = "";
            internal EventCallback<ChangeEvent<string>> Changed;
            internal Action Submit;
        }
        private readonly VisualElement slotFields = new() { name = "quest-target-slots" };
        private readonly Dictionary<string, SlotRow> slotRows = new(StringComparer.Ordinal);
        private string slotContext;
        private QuestTargetKind? defaultTargetKind;
        private readonly List<(string id, OutboundShipmentSnapshot shipment)> deliveries = new(), pendingDeliveries = new();
        private DungeonStory.World.WorldMap.HexWorld targetRegion;
        private long targetLayout = -1, targetKnowledge = -1, targetResidents = -1;
        private bool targetsReady;
        private readonly Label offerRelations = Text(""), description = Text(""), state = Text(""), progress = Text(""), rewards = Text(""), result = Text("");
        private readonly ScrollView list = new(ScrollViewMode.Vertical) { name = "quest-list", horizontalScrollerVisibility = ScrollerVisibility.Hidden };
        private readonly Image picture = new() { name = "quest-reference-picture", scaleMode = ScaleMode.ScaleToFit };
        private readonly Button close, issuerSelection, targetSelection, offer, accept, abandon, claim, rebind;
        private readonly Dictionary<string, QuestDefinitionSO> definitions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, QuestView> quests = new(StringComparer.Ordinal);
        private readonly List<(Button button, Action callback)> rows = new();
        private readonly IVisualElementScheduledItem refresh;
        private GridWorld world;
        private string issuer = "", target = "", selected;
        private int revision = -1;
        private bool open, disposed;

        internal GridQuestPanel(GridWorldBehaviour host, VisualElement root, Func<string> selectedFacility, Func<string> selectedCharacter)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            this.selectedFacility = selectedFacility ?? throw new ArgumentNullException(nameof(selectedFacility));
            this.selectedCharacter = selectedCharacter ?? throw new ArgumentNullException(nameof(selectedCharacter));
            if (root == null) throw new ArgumentNullException(nameof(root));
            panel.AddToClassList("information-panel");
            var sheet = Resources.Load<StyleSheet>("GridInformationPanel");
            if (sheet != null) panel.styleSheets.Add(sheet);
            panel.style.width = Length.Percent(90); panel.style.maxWidth = 520; panel.style.maxHeight = Length.Percent(84); panel.style.top = 24;
            var heading = Row(); heading.Add(Text("퀘스트"));
            close = new Button(Hide) { name = "quest-close", text = "닫기" }; heading.Add(close); panel.Add(heading);
            HudIcons.Apply(close, "close", false, 16);
            var content = new ScrollView(ScrollViewMode.Vertical) { name = "quest-content", horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            content.style.flexShrink = 1; panel.Add(content);
            var proposal = new Foldout { name = "quest-proposal", text = "의뢰 제안 · 대상 설정", value = false };
            content.Add(proposal);
            proposal.Add(definition); definition.formatListItemCallback = DefinitionLabel; definition.formatSelectedValueCallback = DefinitionLabel;
            var relations = Row();
            issuerSelection = new Button(SelectIssuer) { name = "quest-use-selected-issuer", text = "선택한 인물을 의뢰인으로" };
            targetSelection = new Button(SelectTarget) { name = "quest-use-selected-target", text = "선택한 시설을 대상으로" };
            relations.Add(issuerSelection); relations.Add(targetSelection); proposal.Add(relations); proposal.Add(targetChoice); proposal.Add(slotFields);
            targetChoice.formatListItemCallback = targetChoice.formatSelectedValueCallback = TargetLabel;
            targetChoice.choices = new List<string> { "" }; targetChoice.SetValueWithoutNotify("");
            proposal.Add(Text("대상 선택은 새 의뢰 제안과 명시적인 대상 변경에 사용합니다.")); proposal.Add(offerRelations);
            offer = new Button(Offer) { name = "quest-offer", text = "의뢰 제안 받기" }; offer.AddToClassList("campaign-primary"); proposal.Add(offer);
            HudIcons.Apply(offer, "quest", true, 16);
            content.Add(Text("의뢰 목록")); list.style.maxHeight = 160; list.style.minHeight = 42; content.Add(list);
            content.Add(description); picture.style.height = 180; picture.style.flexShrink = 0; content.Add(picture);
            content.Add(state); content.Add(progress); content.Add(rewards);
            var commands = Row();
            accept = new Button(Accept) { name = "quest-accept", text = "수락" };
            abandon = new Button(Abandon) { name = "quest-abandon", text = "포기" };
            claim = new Button(Claim) { name = "quest-claim", text = "보상 받기" }; claim.AddToClassList("campaign-primary");
            rebind = new Button(Rebind) { name = "quest-rebind-target", text = "기본 대상 변경" };
            HudIcons.Apply(accept, "check", true, 14);
            HudIcons.Apply(abandon, "cancel", true, 14);
            HudIcons.Apply(claim, "reward", true, 16);
            HudIcons.Apply(rebind, "swap", true, 14);
            commands.Add(accept); commands.Add(abandon); commands.Add(claim); commands.Add(rebind); content.Add(commands); content.Add(result);
            root.Add(panel); definition.RegisterValueChangedCallback(DefinitionChanged); targetChoice.RegisterValueChangedCallback(TargetChanged);
            panel.RegisterCallback<KeyDownEvent>(OnKey); panel.RegisterCallback<DetachFromPanelEvent>(Detached);
            refresh = panel.schedule.Execute(Refresh).Every(250); Hide();
        }

        internal void Show()
        {
            if (disposed) throw new ObjectDisposedException(nameof(GridQuestPanel));
            open = true; panel.style.display = DisplayStyle.Flex; panel.BringToFront(); refresh.Resume(); Refresh(); panel.Focus();
        }
        internal void Hide() { open = false; panel.style.display = DisplayStyle.None; refresh?.Pause(); }
        private void ResetWorld()
        {
            world = host.World; definitions.Clear(); quests.Clear(); ClearRows(); issuer = target = ""; selected = null; revision = -1; result.text = "";
            targetOptions.Clear(); deliveries.Clear(); pendingDeliveries.Clear(); targetsReady = false; targetRegion = null; targetLayout = targetKnowledge = -1; slotContext = null; ClearSlots();
            targetChoice.SetValueWithoutNotify("");
            var choices = new List<string>();
            if (world != null)
                foreach (var asset in world.QuestDefinitions)
                    if (asset != null) { definitions.Add(asset.Id, asset); choices.Add(asset.Id); }
            definition.choices = choices; definition.SetValueWithoutNotify(choices.Count > 0 ? choices[0] : "");
            offer.SetEnabled(choices.Count > 0); UpdateRelations(); ShowDetails();
        }
        private void Refresh()
        {
            if (!open || disposed) return;
            if (!ReferenceEquals(world, host.World)) ResetWorld();
            if (world == null) { state.text = "월드를 불러오면 의뢰를 확인할 수 있습니다."; return; }
            bool targetsChanged = RefreshTargets();
            int current = world.Quests.Revision;
            if (revision == current) { if (targetsChanged) ShowDetails(); return; }
            revision = current; quests.Clear(); ClearRows();
            foreach (var quest in world.Quests.ReadAll())
            {
                quests.Add(quest.InstanceKey, quest);
                string key = quest.InstanceKey;
                Action click = () => { selected = key; ShowDetails(); };
                var button = new Button(click) { text = $"{quest.Title} · {Phase(quest.Status)}", name = "quest-instance-" + key };
                list.Add(button); rows.Add((button, click));
            }
            if (selected != null && !quests.ContainsKey(selected)) selected = null;
            if (selected == null)
                foreach (var quest in quests.Values) { selected = quest.InstanceKey; break; }
            if (quests.Count == 0) list.Add(Text("아직 받은 의뢰가 없습니다."));
            ShowDetails();
        }
        private void DefinitionChanged(ChangeEvent<string> evt) { selected = null; ShowDetails(); }
        private string DefinitionLabel(string key) => key != null && definitions.TryGetValue(key, out var asset) ? asset.Title : key ?? "선택 안 함";
        private void SelectIssuer()
        {
            if (!EnsureWorld()) return;
            string key = selectedCharacter();
            if (string.IsNullOrEmpty(key)) { result.text = "의뢰인으로 지정할 인물을 먼저 선택하세요."; return; }
            issuer = key; UpdateRelations();
        }
        private void SelectTarget()
        {
            if (!EnsureWorld()) return;
            string key = selectedFacility();
            if (string.IsNullOrEmpty(key)) { result.text = "대상 시설을 먼저 선택하세요."; return; }
            RefreshTargets();
            string option = "facility/" + key;
            if (!targetOptions.ContainsKey(option)) { result.text = "선택한 시설을 더 이상 찾을 수 없습니다."; return; }
            targetChoice.value = option;
        }
        private void UpdateRelations()
        {
            string text = $"의뢰인  {(issuer.Length == 0 ? "미지정" : GridDisplayNames.Character(world, issuer))}\n{targetChoice.label}  {TargetLabel(targetChoice.value)}";
            foreach (var row in slotRows.Values) text += "\n" + row.Slot.Label + "  " + TargetLabel(row.Choice.value);
            offerRelations.text = text;
        }
        private void TargetChanged(ChangeEvent<string> change)
        {
            target = targetOptions.TryGetValue(change.newValue ?? "", out var option) ? option.Key : ""; UpdateRelations();
        }
        private string TargetLabel(string option) => option != null && targetOptions.TryGetValue(option, out var value) ? value.Label : "(선택 안 함)";
        private string BoundTargetLabel(string key, QuestTargetKind? kind = null)
        {
            if (string.IsNullOrEmpty(key)) return "(선택 안 함)";
            foreach (var value in targetOptions.Values) if (value.Key == key && (!kind.HasValue || value.Kind == kind)) return value.Label;
            return "대상 없음";
        }
        private bool RefreshTargets()
        {
            world.CollectQuestDeliveryTargets(pendingDeliveries);
            bool deliveryChanged = deliveries.Count != pendingDeliveries.Count;
            for (int i = 0; !deliveryChanged && i < deliveries.Count; i++)
            {
                var a = deliveries[i]; var b = pendingDeliveries[i];
                deliveryChanged = a.id != b.id || a.shipment.SourceId != b.shipment.SourceId || a.shipment.Item != b.shipment.Item || a.shipment.Destination != b.shipment.Destination || a.shipment.OpenUnits != b.shipment.OpenUnits;
            }
            long layout = world.Facilities.LayoutRevision, knowledge = world.Information.Knowledge.Revision;
            var region = world.Campaign.Region;
            if (targetsReady && !deliveryChanged && layout == targetLayout && knowledge == targetKnowledge && world.Residents.WorkSettingsRevision == targetResidents && ReferenceEquals(region, targetRegion)) return false;
            string previous = targetChoice.value ?? ""; string previousLabel = TargetLabel(previous); string previousTarget = target;
            targetsReady = true; targetLayout = layout; targetKnowledge = knowledge; targetResidents = world.Residents.WorkSettingsRevision; targetRegion = region;
            deliveries.Clear(); deliveries.AddRange(pendingDeliveries); targetOptions.Clear();
            var choices = new List<string> { "" }; targetOptions.Add("", ("", "(선택 안 함)", QuestTargetKind.Facility));
            foreach (var facility in world.Facilities.Snapshots)
            {
                string option = "facility/" + facility.Id;
                targetOptions.Add(option, (facility.Id, $"[시설] {facility.Definition.Id} · {facility.Id} {facility.Cell}", QuestTargetKind.Facility)); choices.Add(option);
            }
            foreach (var delivery in deliveries)
            {
                string option = "delivery/" + delivery.id;
                string item = host.Definition ? host.Definition.ItemDisplayName(delivery.shipment.Item) : delivery.shipment.Item;
                targetOptions.Add(option, (delivery.id, $"[납품 계약] {item} · {delivery.shipment.SourceId} → {delivery.shipment.Destination} · 남은 {delivery.shipment.OpenUnits}개 · {delivery.id}", QuestTargetKind.DeliveryContract)); choices.Add(option);
            }
            foreach (string resident in world.Residents.EnrolledResidents)
            {
                string option = "resident/" + resident;
                targetOptions.Add(option, (resident, "[주민] " + resident, QuestTargetKind.Resident)); choices.Add(option);
            }
            if (region != null)
                foreach (var site in region.Sites)
                {
                    if (!world.Information.Knowledge.HasSite(site.Id)) continue;
                    string option = "site/" + site.Id;
                    targetOptions.Add(option, (site.Id, "[거점] " + site.Label, QuestTargetKind.CampaignSite)); choices.Add(option);
                }
            if (previous.Length != 0 && !targetOptions.ContainsKey(previous))
            {
                string label = previousLabel.StartsWith("[대상 없음] ", StringComparison.Ordinal) ? previousLabel : "[대상 없음] " + previousLabel;
                targetOptions.Add(previous, (previousTarget, label, defaultTargetKind ?? QuestTargetKind.Facility)); choices.Add(previous);
            }
            target = previousTarget; RefreshSlotChoices(); UpdateRelations(); return true;
        }
        private void ConfigureSlots(QuestDefinitionSO asset, QuestView quest)
        {
            string context = quest != null ? quest.InstanceKey : "offer/" + (asset ? asset.Id : "");
            if (slotContext == context) return;
            slotContext = context; ClearSlots(); defaultTargetKind = null;
            target = quest?.TargetKey ?? ""; targetChoice.label = "기본 대상";
            if (asset)
                foreach (var slot in asset.TargetSlots)
                {
                    if (slot.Key == QuestBinding.DefaultTargetSlot) { defaultTargetKind = slot.Kind; targetChoice.label = slot.Label; continue; }
                    var row = new SlotRow { Slot = slot, Choice = new DropdownField(slot.Label) { name = "quest-target-slot-" + slot.Key } };
                    if (quest != null) foreach (var value in quest.Targets) if (value.SlotKey == slot.Key) row.Value = value.InstanceKey;
                    row.Choice.formatListItemCallback = row.Choice.formatSelectedValueCallback = TargetLabel;
                    row.Changed = change => { row.Value = targetOptions.TryGetValue(change.newValue ?? "", out var option) ? option.Key : ""; UpdateRelations(); };
                    row.Choice.RegisterValueChangedCallback(row.Changed);
                    row.Submit = () => RebindSlot(row.Slot.Key, row.Value);
                    row.Apply = new Button(row.Submit) { text = "이 대상 변경", name = "quest-rebind-slot-" + slot.Key };
                    row.Apply.SetEnabled(quest != null && (quest.Status == QuestStatus.Offered || quest.Status == QuestStatus.Active || quest.Status == QuestStatus.Claimable));
                    var line = Row(); line.Add(row.Choice); line.Add(row.Apply); slotFields.Add(line); slotRows.Add(slot.Key, row);
                }
            targetSelection.SetEnabled(!defaultTargetKind.HasValue || defaultTargetKind == QuestTargetKind.Facility);
            RefreshSlotChoices(); UpdateRelations();
        }
        private string OptionFor(string instance, QuestTargetKind? kind, string slot)
        {
            if (string.IsNullOrEmpty(instance)) return "";
            foreach (var pair in targetOptions) if (pair.Value.Key == instance && (!kind.HasValue || pair.Value.Kind == kind)) return pair.Key;
            string key = "missing/" + slot;
            targetOptions[key] = (instance, "대상 없음", kind ?? QuestTargetKind.Facility); return key;
        }
        private void RefreshSlotChoices()
        {
            SetOptions(targetChoice, target, defaultTargetKind, QuestBinding.DefaultTargetSlot);
            foreach (var row in slotRows.Values) SetOptions(row.Choice, row.Value, row.Slot.Kind, row.Slot.Key);
        }
        private void SetOptions(DropdownField field, string instance, QuestTargetKind? kind, string slot)
        {
            string selection = OptionFor(instance, kind, slot);
            var values = new List<string> { "" };
            foreach (var pair in targetOptions) if (pair.Key.Length != 0 && (!kind.HasValue || pair.Value.Kind == kind)) values.Add(pair.Key);
            // Choice reassignment can notify; the authoritative pending selection is restored explicitly.
            field.choices = values; field.SetValueWithoutNotify(selection);
            if (slot == QuestBinding.DefaultTargetSlot) target = instance;
            else if (slotRows.TryGetValue(slot, out var row)) row.Value = instance;
        }
        private void RebindSlot(string slot, string instance)
        {
            if (!EnsureWorld() || selected == null) return;
            bool accepted = world.QuestCommands.TryRebindTarget(selected, slot, instance, out var reason);
            result.text = accepted ? string.Empty : reason; Refresh();
        }
        private void ClearSlots()
        {
            foreach (var row in slotRows.Values)
            {
                row.Choice.UnregisterValueChangedCallback(row.Changed); row.Choice.formatListItemCallback = row.Choice.formatSelectedValueCallback = null;
                row.Apply.clicked -= row.Submit;
            }
            slotRows.Clear(); slotFields.Clear();
        }
        private void ShowDetails()
        {
            quests.TryGetValue(selected ?? "", out var quest);
            string key = quest?.DefinitionKey ?? definition.value;
            definitions.TryGetValue(key ?? "", out var asset);
            ConfigureSlots(asset, quest);
            description.text = asset != null ? asset.Title + "\n" + asset.Description : "의뢰 내용을 선택하세요.";
            picture.sprite = asset != null ? asset.ReferencePicture : null;
            picture.style.display = picture.sprite != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (quest == null) { state.text = ""; progress.text = ""; rewards.text = ""; }
            else
            {
                state.text = $"{Phase(quest.Status)}\n의뢰인  {(string.IsNullOrEmpty(quest.IssuerKey) ? "미지정" : GridDisplayNames.Character(world, quest.IssuerKey))} · 대상  {BoundTargetLabel(quest.TargetKey, defaultTargetKind)}";
                foreach (var row in slotRows.Values)
                    foreach (var bound in quest.Targets)
                        if (bound.SlotKey == row.Slot.Key) { state.text += "\n" + row.Slot.Label + "  " + BoundTargetLabel(bound.InstanceKey, row.Slot.Kind); break; }
                if (quest.Deadline > 0) state.text += $"\n기한  게임 시간 {quest.Deadline:0.#}";
                if (!string.IsNullOrEmpty(quest.Diagnostic)) state.text += "\n" + quest.Diagnostic;
                var lines = new List<string>();
                foreach (var objective in quest.Objectives) lines.Add($"{(objective.Progress >= objective.Required ? "✓" : "○")} {objective.Label}  {objective.Progress:0.#} / {objective.Required:0.#}");
                progress.text = "목표\n" + string.Join("\n", lines); lines.Clear();
                foreach (var reward in quest.Rewards)
                    lines.Add(reward.Label + " · " + RewardPhase(reward.Status) + (string.IsNullOrEmpty(reward.Reason) ? "" : " · " + reward.Reason));
                rewards.text = lines.Count == 0 ? "보상 없음" : "보상\n" + string.Join("\n", lines);
            }
            bool offered = quest?.Status == QuestStatus.Offered;
            bool running = offered || quest?.Status == QuestStatus.Active || quest?.Status == QuestStatus.Claimable;
            foreach (var row in slotRows.Values) row.Apply.SetEnabled(running);
            accept.SetEnabled(offered); abandon.SetEnabled(running); claim.SetEnabled(quest?.Status == QuestStatus.Claimable); rebind.SetEnabled(running);
        }
        private bool EnsureWorld()
        {
            if (!ReferenceEquals(world, host.World)) { Refresh(); result.text = "월드가 바뀌었습니다. 의뢰와 대상을 다시 선택하세요."; return false; }
            if (world != null) return true;
            result.text = "월드를 먼저 불러오세요."; return false;
        }
        private void Offer()
        {
            if (!EnsureWorld()) return;
            if (!definitions.TryGetValue(definition.value ?? "", out var asset)) { result.text = "의뢰 내용을 선택하세요."; return; }
            var bindings = new List<QuestTargetBinding> { new(QuestBinding.DefaultTargetSlot, target) };
            foreach (var row in slotRows.Values) bindings.Add(new QuestTargetBinding(row.Slot.Key, row.Value));
            bool accepted = world.TryOfferQuest(asset.Id, issuer, bindings, out var reason);
            result.text = accepted ? string.Empty : reason; Refresh();
        }
        private void Accept() => Submit(0);
        private void Abandon() => Submit(1);
        private void Claim() => Submit(2);
        private void Rebind() => Submit(3);
        private void Submit(int command)
        {
            if (!EnsureWorld()) return;
            if (selected == null) { result.text = "목록에서 의뢰를 선택하세요."; return; }
            bool accepted; string reason;
            if (command == 0) accepted = world.QuestCommands.TryAccept(selected, out reason);
            else if (command == 1) accepted = world.QuestCommands.TryAbandon(selected, out reason);
            else if (command == 2) accepted = world.QuestCommands.TryClaimRewards(selected, out reason);
            else
            {
                accepted = world.QuestCommands.TryRebindTarget(selected, target, out reason);
            }
            result.text = accepted ? string.Empty : reason;
            Refresh();
        }
        private static string Phase(QuestStatus status) => status switch
        {
            QuestStatus.Offered => "수락 대기", QuestStatus.Active => "진행 중", QuestStatus.Claimable => "보상 수령 가능",
            QuestStatus.Completed => "완료", QuestStatus.Abandoned => "포기", QuestStatus.Failed => "실패", _ => "확인 필요"
        };
        private static string RewardPhase(QuestRewardStatus status) => status switch { QuestRewardStatus.Paid => "지급 완료", QuestRewardStatus.Pending => "지급 대기", _ => "지급 결과 확인 필요" };
        private void OnKey(KeyDownEvent evt) { if (evt.keyCode == KeyCode.Escape) { Hide(); evt.StopPropagation(); } }
        private void Detached(DetachFromPanelEvent evt) { if (ReferenceEquals(evt.target, panel)) Hide(); }
        private void ClearRows() { foreach (var row in rows) row.button.clicked -= row.callback; rows.Clear(); list.Clear(); }
        private static Label Text(string value) { var label = new Label(value) { enableRichText = false }; label.AddToClassList("information-text"); return label; }
        private static VisualElement Row() { var row = new VisualElement(); row.AddToClassList("campaign-command-row"); return row; }
        public void Dispose()
        {
            if (disposed) return; Hide(); disposed = true; ClearRows(); ClearSlots();
            close.clicked -= Hide; issuerSelection.clicked -= SelectIssuer; targetSelection.clicked -= SelectTarget; offer.clicked -= Offer;
            accept.clicked -= Accept; abandon.clicked -= Abandon; claim.clicked -= Claim; rebind.clicked -= Rebind;
            definition.UnregisterValueChangedCallback(DefinitionChanged); definition.formatListItemCallback = definition.formatSelectedValueCallback = null;
            targetChoice.UnregisterValueChangedCallback(TargetChanged); targetChoice.formatListItemCallback = targetChoice.formatSelectedValueCallback = null;
            panel.UnregisterCallback<KeyDownEvent>(OnKey); panel.UnregisterCallback<DetachFromPanelEvent>(Detached); panel.RemoveFromHierarchy(); world = null;
        }
    }
}
