using System;
using System.Collections.Generic;
using System.Text;
using DungeonStory.World.Construction;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal enum GridInspectionSubject { Facility, Site, Supply, Worker, Ground, Invader, Customer, Prisoner, Door }
    internal readonly struct GridInspectionSelection
    {
        internal string Id { get; }
        internal GridInspectionSubject Kind { get; }
        internal bool Present { get; }
        internal bool IsCharacter => Id != null && Kind is GridInspectionSubject.Worker or GridInspectionSubject.Invader or GridInspectionSubject.Customer or GridInspectionSubject.Prisoner;
        internal bool IsExternal => Kind is GridInspectionSubject.Invader or GridInspectionSubject.Customer or GridInspectionSubject.Prisoner;
        internal GridInspectionSelection(string id, GridInspectionSubject kind, bool present) { Id=id; Kind=kind; Present=present; }
    }
    // Owns character-only display state; all gameplay commands remain with their domains.
    internal sealed class GridCharacterInspector
    {
        private readonly GridWorldBehaviour host;
        private readonly Label status;
        private readonly Button gainTrait, loseTrait;
        private readonly Foldout traitPanel, residentJournal;
        private readonly DropdownField traitChoice, bodyPart;
        private readonly Label traitList, traitDescription, characterName, bodyStatus, bodySex;
        private readonly GridResidentActionLabel actions;
        private readonly ScrollView traitReadout;
        private GridResidentInfo info;
        private readonly VisualElement overview = new() { name = "character-overview" };
        private readonly Label summary, action;
        private readonly VisualElement bodyInspector;
        private readonly GridMedicalPanel medical;
        private readonly VisualElement healthSummary;
        private readonly JournalColumn activityColumn = new("최근 기록", "resident-journal-text");
        private readonly JournalColumn rumorColumn = new("소문", "resident-rumor-text");
        private readonly GridBodyHealthView healthView;
        private readonly Button implantActivation;
        private readonly Label implantReason;
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
        private readonly VisualElement bodyDebugTools;
        private readonly FloatField bodyAmount;
#endif
        private IReadOnlyList<ResidentTraitDefinition> shownTraitCatalog, shownTraits;
        private IReadOnlyList<ResidentJournalEntryView> shownActivity;
        private IReadOnlyList<ResidentRumorView> shownRumors;
        private bool shownTraitsEditable, shownExternalSelection;
        private string inspectedBodyId;
        private GridWorld world;
        private GridInspectionSelection selection;
        private string selectedId => selection.Id;
        private GridInspectionSubject selectedSubject => selection.Kind;
        private bool CharacterSelected => selection.IsCharacter;
        private bool ExternalSelected => selection.IsExternal;

        internal GridCharacterInspector(GridWorldBehaviour host, VisualElement toolbar, Label status, GridWorkOrderGroups groups)
        {
            this.host=host; this.status=status;
            actions = new GridResidentActionLabel(host, groups);
            overview.style.display = DisplayStyle.None;
            toolbar.Q("single-inspector").Insert(0, overview);
            summary = new Label { name = "character-identity", enableRichText = false };
            action = new Label { name = "character-action", enableRichText = false };
            overview.Add(summary);
            overview.Add(action);
            traitPanel=toolbar.Q<Foldout>("resident-traits");
            traitChoice=traitPanel.Q<DropdownField>("resident-trait-choice");
            traitList=traitPanel.Q<Label>("resident-trait-list");
            traitReadout=traitList.GetFirstAncestorOfType<ScrollView>();
            traitDescription=traitPanel.Q<Label>("resident-trait-description");
            characterName=toolbar.Q<Label>("selection-name");
            gainTrait=traitPanel.Q<Button>("facility-trait-gain");loseTrait=traitPanel.Q<Button>("facility-trait-lose");
            traitChoice.formatListItemCallback=TraitLabel;traitChoice.formatSelectedValueCallback=TraitLabel;
            traitChoice.RegisterValueChangedCallback(OnTraitChoice);traitPanel.style.display=DisplayStyle.None;
            residentJournal=toolbar.Q<Foldout>("resident-journal");
            var columns = residentJournal.Q("journal-columns");
            activityColumn.AddToClassList("journal-activity");
            rumorColumn.AddToClassList("journal-rumors");
            columns.Add(activityColumn);
            columns.Add(rumorColumn);
            residentJournal.style.display=DisplayStyle.None;
            bodyPart=toolbar.Q<DropdownField>("body-part");bodyInspector=toolbar.Q("body-inspector");medical=new GridMedicalPanel(toolbar, host, RefreshBodyInspector);
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
            bodyDebugTools=toolbar.Q("body-debug-tools");bodyAmount=bodyDebugTools.Q<FloatField>("body-amount");
#else
            toolbar.Q("body-debug-tools").style.display=DisplayStyle.None;
#endif
            bodyStatus=toolbar.Q<Label>("body-status");bodySex=toolbar.Q<Label>("body-sex");
            healthSummary = bodyInspector.Q("health-summary");
            healthView = new GridBodyHealthView(host.Definition.CharacterAppearance, SelectBodyPart, healthSummary, RefreshBodyInspector);
            bodyInspector.Insert(1, healthView);
            implantActivation = new Button(ChangeImplantActivation) { name = "implant-activation" };
            implantReason = new Label { name = "implant-activation-reason" };
            bodyInspector.Insert(2, implantActivation); bodyInspector.Insert(3, implantReason);
            implantActivation.style.display = implantReason.style.display = DisplayStyle.None;
            bodyPart.RegisterValueChangedCallback(OnBodyPartChanged);
        }
        internal void ResetWorld()
        {
            world=host.World;inspectedBodyId=null;shownTraitCatalog=shownTraits=null;shownActivity=null;shownRumors=null;
            healthView.Reset();
        }
        internal void Refresh(GridInspectionSelection selected, string page, bool all = false)
        {
            if(world!=host.World)ResetWorld();
            if(selection.Id!=selected.Id) { inspectedBodyId=null;shownTraits=null;shownActivity=null;shownRumors=null; }
            selection=selected;RefreshName();
            // Hidden pages read fresh state when opened; selection/world cache invalidation stays common.
            if (all || page == "health" || !CharacterSelected) RefreshBodyInspector();
            if (all || page == "info" || !CharacterSelected) RefreshTraits();
            if (all || page == "journal" || !CharacterSelected) RefreshJournal();
        }
        internal string CurrentAction(in ConstructionWorkerSnapshot worker) => actions.Read(worker);

        internal void RefreshOverview(bool show)
        {
            overview.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (!show) return;
            var workforce = world.Construction.Workforce;
            bool present = workforce.TryReadWorker(selectedId, out var worker);
            action.text = present ? CurrentAction(worker) : "확인 불가";
            bool aged = world.Bodies.TryReadAge(selectedId, out var current);
            string affiliation = world.Residents.TryReadAllegiance(selectedId, out var side) ? side switch
            {
                CharacterAllegiance.Ally => "던전 소속",
                CharacterAllegiance.Hostile => "적대 세력 소속",
                CharacterAllegiance.Neutral => "중립",
                _ => "소속 미상"
            } : "소속 미상";
            string sex = SexLabel();
            summary.text = aged
                ? $"{affiliation}, {sex}, {Math.Floor(current.Years):0}세"
                : $"{affiliation}, {sex}, 나이 미상";
        }

        internal bool RefreshInfo(bool resident)
        {
            if (resident && info == null)
            {
                var session = host.GetComponent<GridSandboxTools>().DemoSession;
                if (session)
                {
                    info = new GridResidentInfo(session.Scenario);
                    traitPanel.Insert(0, info);
                }
            }
            if (info == null) return false;
            traitReadout.style.display = resident ? DisplayStyle.None : DisplayStyle.Flex;
            info.style.display = resident ? DisplayStyle.Flex : DisplayStyle.None;
            if (resident) info.Refresh(host, selectedId);
            return resident;
        }

        private void RefreshName()
        {
            characterName.text=CharacterSelected ? host.World.CharacterDisplayName(selectedId) ?? "이름 없음" : string.Empty;
            characterName.style.display=CharacterSelected ? DisplayStyle.Flex : DisplayStyle.None;
            CharacterAllegiance side=default;
            bool known=CharacterSelected && host.World.Residents.TryReadAllegiance(selectedId,out side);
            bool hostile=known && side==CharacterAllegiance.Hostile;
            bool resident=known && !hostile && host.World.Residents.TryRead(selectedId,out _);
            characterName.EnableInClassList("character-name-resident",resident);
            characterName.EnableInClassList("character-name-visitor",known && !hostile && !resident);
            characterName.EnableInClassList("character-name-hostile",hostile);
        }
        internal bool Choose(string choice, GridInspectionSelection selected)
        {
            Refresh(selected, null, all: true);
            if (choice == "facility-medical-start" || choice == "facility-medical-cancel")
            {
                status.text = medical.Submit(choice, host.World, selectedId, bodyPart.value);

            }
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
            else if (choice == "facility-body-injure" || choice == "facility-body-treat" || choice == "facility-body-sever")
            {
                if (selectedSubject != GridInspectionSubject.Worker || selectedId == null || string.IsNullOrEmpty(bodyPart.value))
                    status.text = "Select a resident and body part first.";
                else
                {
                    var bodies = host.World.Bodies;
                    bool ok = choice switch
                    {
                        "facility-body-injure" => bodies.TryInjure(selectedId, bodyPart.value, bodyAmount.value),
                        "facility-body-treat" => bodies.TryTreat(selectedId, bodyPart.value, bodyAmount.value),
                        _ => bodies.TrySever(selectedId, bodyPart.value)
                    };
                    status.text = ok ? $"Updated {bodyPart.value} on {selectedId}." : $"Cannot apply that change to {bodyPart.value} on {selectedId}.";
                }
            }
#endif
            else if (choice == "facility-trait-gain" || choice == "facility-trait-lose")
            {
                bool gain = choice == "facility-trait-gain";
                bool changed = CharacterSelected && traitChoice.value != null &&
                    (gain ? host.World.Residents.TryGainTrait(selectedId, traitChoice.value)
                          : host.World.Residents.TryLoseTrait(selectedId, traitChoice.value));
                status.text = changed ? $"{selectedId} {(gain ? "gained" : "lost")} {TraitLabel(traitChoice.value)}."
                    : "Select a character and an available trait.";
            }
            else return false;
            return true;
        }
        internal void OpenTraits() => traitPanel.value=true;
        internal void Unbind()
        {
            overview.RemoveFromHierarchy();
            info?.RemoveFromHierarchy();
            traitReadout.style.display = StyleKeyword.Null;
            medical.Unbind();
            bodyPart.UnregisterValueChangedCallback(OnBodyPartChanged);
            healthView.Reset();
            bodyInspector.Insert(1, healthSummary);
            implantActivation.RemoveFromHierarchy();
            implantReason.RemoveFromHierarchy();
            bodyPart.formatListItemCallback = bodyPart.formatSelectedValueCallback = null;
            healthView.RemoveFromHierarchy();
            activityColumn.RemoveFromHierarchy();
            rumorColumn.RemoveFromHierarchy();
            traitChoice.UnregisterValueChangedCallback(OnTraitChoice);
            traitChoice.formatListItemCallback=null;traitChoice.formatSelectedValueCallback=null;
        }
        private ResidentTraitDefinition FindTrait(string id)
        {
            if (shownTraitCatalog != null)
                for (int i = 0; i < shownTraitCatalog.Count; i++)
                    if (shownTraitCatalog[i].Id == id) return shownTraitCatalog[i];
            return null;
        }

        private void RefreshTraits()
        {
            bool selected = CharacterSelected;
            traitPanel.style.display = selected ? DisplayStyle.Flex : DisplayStyle.None;
            if (!selected) return;
            var residents = host.World.Residents;
            var catalog = residents.TraitCatalog;
            bool catalogChanged = !ReferenceEquals(catalog, shownTraitCatalog);
            if (catalogChanged)
            {
                shownTraitCatalog = catalog;
                var ids = new List<string>(catalog.Count);
                for (int i = 0; i < catalog.Count; i++) ids.Add(catalog[i].Id);
                GridSandboxTools.SetChoices(traitChoice, ids);
            }
            bool hasCharacter = residents.TryReadAllegiance(selectedId, out _) &&
                (!ExternalSelected || selection.Present);
            bool editable = hasCharacter && residents.CanChangeTraits(selectedId);
            var owned = hasCharacter ? residents.GetTraits(selectedId) : null;
            if (!catalogChanged && ReferenceEquals(owned, shownTraits) && editable == shownTraitsEditable &&
                ExternalSelected == shownExternalSelection) return;
            shownTraits = owned;
            shownTraitsEditable = editable;
            shownExternalSelection = ExternalSelected;
            traitList.tooltip = string.Empty;
            if (owned == null) traitList.text = "정보 없음";
            else if (owned.Count == 0) traitList.text = "특성 없음";
            else
            {
                var text = new StringBuilder();
                for (int i = 0; i < owned.Count; i++)
                {
                    if (i > 0) text.Append(" · ");
                    text.Append(owned[i].Label);
                }
                traitList.text = text.ToString();
                var explanation = new StringBuilder();
                for (int i = 0; i < owned.Count; i++)
                {
                    if (string.IsNullOrWhiteSpace(owned[i].Description)) continue;
                    if (explanation.Length > 0) explanation.Append('\n');
                    explanation.Append(owned[i].Label).Append(" · ").Append(owned[i].Description);
                }
                traitList.tooltip = explanation.ToString();
            }
            RefreshTraitChoice(traitChoice.value);
        }


        private void RefreshTraitChoice(string id)
        {
            var trait = FindTrait(id);
            traitDescription.text = trait?.Description ?? string.Empty;
            bool canEdit = shownTraitsEditable && trait != null;
            bool owned = false;
            if (canEdit)
                for (int i = 0; i < shownTraits.Count; i++)
                    if (shownTraits[i].Id == trait.Id) { owned = true; break; }
            traitChoice.SetEnabled(canEdit);
            gainTrait.SetEnabled(canEdit && !owned);
            loseTrait.SetEnabled(canEdit && owned);
        }

        // Some earlier saves include the completed project's display name in a full sentence.
        // Only translate that generated text. Keep the original journal and any player names intact.
        private string JournalText(string description)
        {
            if (!host.World.HasDemoGoal || string.IsNullOrEmpty(description)) return description;
            return description.Replace("연구 완료 · 철기 승급", "연구 완료 · 던전석 Lv.2 업그레이드")
                .Replace("연구 완료 · 중세 승급", "연구 완료 · 던전석 Lv.3 업그레이드");
        }

        private void RefreshJournal()
        {
            bool selected = CharacterSelected;
            residentJournal.style.display = selected ? DisplayStyle.Flex : DisplayStyle.None;
            if (!selected || !residentJournal.value) return;
            var residents = host.World.Residents;
            var activity = residents.GetRecentActivity(selectedId);
            var rumors = residents.GetRumors(selectedId);
            if (ReferenceEquals(activity, shownActivity) && ReferenceEquals(rumors, shownRumors)) return;
            bool reset = shownActivity == null;
            shownActivity = activity;
            shownRumors = rumors;
            var events = new List<string>(activity.Count);
            string displayName = GridDisplayNames.Character(host.World, selectedId);
            foreach (var entry in activity)
                events.Add(JournalText(entry.DescribeForDisplay(selectedId, displayName)) + (entry.Count > 1 ? " ×" + entry.Count : ""));
            var reports = new List<string>(rumors.Count);
            foreach (var rumor in rumors)
            {
                var text = new StringBuilder(JournalText(rumor.DescribeForDisplay(id => GridDisplayNames.Character(host.World, id))));
                if (rumor.IsDirect) text.Append(" (직접 목격)");
                else
                {
                    text.Append(" (전한 사람 · ").Append(GridDisplayNames.Character(host.World, rumor.LastSpeakerId));
                    if (rumor.OriginResidentId != rumor.LastSpeakerId)
                        text.Append(", 처음 목격 · ").Append(GridDisplayNames.Character(host.World, rumor.OriginResidentId));
                    text.Append(')');
                }
                reports.Add(text.ToString());
            }
            activityColumn.SetEntries(events, "기록 없음", reset);
            rumorColumn.SetEntries(reports, "소문 없음", reset);
        }

        private sealed class JournalColumn : VisualElement
        {
            private readonly Label text, count = new();
            private readonly Button previous, next;
            private readonly List<string> pages = new();
            private List<string> entries;
            private int page;

            internal JournalColumn(string title, string id)
            {
                AddToClassList("journal-column");
                var header = new VisualElement();
                header.AddToClassList("journal-header");
                var caption = new Label(title);
                caption.AddToClassList("journal-title");
                header.Add(caption);
                previous = new Button(() => Show(page - 1)) { text = "‹", name = id + "-previous", tooltip = "이전 페이지" };
                next = new Button(() => Show(page + 1)) { text = "›", name = id + "-next", tooltip = "다음 페이지" };
                previous.AddToClassList("hud-owned");
                next.AddToClassList("hud-owned");
                previous.style.display = next.style.display = count.style.display = DisplayStyle.None;
                header.Add(previous); header.Add(count); header.Add(next);
                Add(header);
                text = new Label { name = id, enableRichText = false };
                text.AddToClassList("journal-entries");
                Add(text);
                text.RegisterCallback<GeometryChangedEvent>(e =>
                {
                    if (e.newRect.width != e.oldRect.width) Paginate();
                });
            }

            internal void SetEntries(List<string> items, string empty, bool reset)
            {
                entries = items;
                if (entries.Count == 0) entries.Add(empty);
                if (reset) page = 0;
                Paginate();
            }

            private void Paginate()
            {
                float width = text.contentRect.width;
                if (entries == null || !(width > 0)) return;
                pages.Clear();
                var copy = new StringBuilder();
                // Reserve the heading and its page controls within the inspector viewport.
                const float available = 284f;
                foreach (var entry in entries)
                {
                    int end = copy.Length;
                    if (end > 0) copy.Append('\n');
                    copy.Append(entry);
                    if (end > 0 && text.MeasureTextSize(copy.ToString(), width, MeasureMode.AtMost, 0, MeasureMode.Undefined).y > available)
                    {
                        pages.Add(copy.ToString(0, end));
                        copy.Clear().Append(entry);
                    }
                }
                pages.Add(copy.ToString());
                Show(page);
            }

            private void Show(int index)
            {
                page = Math.Clamp(index, 0, pages.Count - 1);
                text.text = pages[page];
                previous.style.display = next.style.display = count.style.display = pages.Count > 1 ? DisplayStyle.Flex : DisplayStyle.None;
                count.text = $"{page + 1}/{pages.Count}";
                previous.SetEnabled(page > 0);
                next.SetEnabled(page + 1 < pages.Count);
            }
        }

        private string SexLabel() => world.Bodies.TryReadSex(selectedId, out var value) ? value switch
        {
            CharacterSex.Female => "여성",
            CharacterSex.Male => "남성",
            CharacterSex.Asexual => "무성",
            CharacterSex.Unknown => "미상",
            _ => throw new ArgumentOutOfRangeException(nameof(value))
        } : "자료 없음";

        private void RefreshBodyInspector()
        {
            bool show = CharacterSelected;
            bodyInspector.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (!show) return;
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
            bodyDebugTools.style.display = selectedSubject == GridInspectionSubject.Worker ? DisplayStyle.Flex : DisplayStyle.None;
#endif
            var bodies = host.World.Bodies;
            bodySex.text = "성별 · " + SexLabel();
            if (inspectedBodyId != selectedId)
            {
                var choices = new List<string>(bodies.GetPartCount(selectedId));
                for (int i = 0; i < bodies.GetPartCount(selectedId); i++)
                    if (bodies.TryReadPart(selectedId, i, out var part)) choices.Add(part.Id);
                GridSandboxTools.SetChoices(bodyPart, choices);
                bodyPart.formatListItemCallback = PartLabel;
                bodyPart.formatSelectedValueCallback = PartLabel;
                inspectedBodyId = selectedId;
            }
            bool canControl = selectedSubject == GridInspectionSubject.Worker || selectedSubject == GridInspectionSubject.Prisoner;
            medical.Refresh(host.World, selectedId, canControl);
            string speciesId = world.Appearance.TryRead(selectedId, out var look) ? look.Species : null;
            healthView.Refresh(bodies, selectedId, speciesId, bodyPart.value, medical);
            if (string.IsNullOrEmpty(bodyPart.value))
            {
                bodyStatus.text = string.Empty;
                implantActivation.style.display = implantReason.style.display = DisplayStyle.None;
                return;
            }
            bool activationKnown = bodies.TryReadImplantActivation(selectedId, bodyPart.value, out var activation);
            implantActivation.style.display = activationKnown && canControl ? DisplayStyle.Flex : DisplayStyle.None;
            implantActivation.text = activation.Active ? "억제" : "개방";
            implantActivation.SetEnabled(activation.Active || activation.CanOpen);
            string activationBlocked = activationKnown && !activation.Active && !activation.CanOpen
                ? GridBodyHealthView.SuppressionText(activation.Reason) : string.Empty;
            implantReason.text = activationBlocked;
            implantReason.style.display = activationBlocked.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (!bodies.TryReadPart(selectedId, bodyPart.value, out var selected))
            {
                bodyStatus.text = "신체 정보 없음";
                return;
            }
            var info = new StringBuilder();
            if (!medical.IsOpen) info.Append(selected.Label).Append(" · ");
            info.Append(selected.Missing ? "소실" : $"건강 {selected.Health:0.##}/{selected.MaxHealth:0.##}");
            if (!medical.IsOpen && healthView.SelectedCapacity(selected.Id) is string capacity)
                info.Append('\n').Append(capacity);
            if (selected.AcuteLoss > 0) info.Append($"\n부상 {selected.AcuteLoss:0.##}");
            if (selected.LastingLoss > 0) info.Append($"\n누적 손상 {selected.LastingLoss:0.##} · 영구 손상 {selected.PermanentLoss:0.##}");
            bodyStatus.tooltip = string.Empty;
            bodyStatus.text = info.ToString();
        }

        private void ChangeImplantActivation()
        {
            if (!CharacterSelected || (selectedSubject != GridInspectionSubject.Worker && selectedSubject != GridInspectionSubject.Prisoner)) return;
            var bodies = host.World.Bodies;
            if (!bodies.TryReadImplantActivation(selectedId, bodyPart.value, out var activation)) return;
            bool changed = bodies.TryChangeImplantActivation(selectedId, bodyPart.value, !activation.Active);
            RefreshBodyInspector();
            status.text = changed ? string.Empty : implantReason.text.Length > 0 ? implantReason.text : "이식물 상태를 변경할 수 없음";
        }

        private string PartLabel(string id) => !string.IsNullOrEmpty(id) && host.World.Bodies.TryReadPart(selectedId, id, out var part) ? part.Label : "부위 선택";
        private void SelectBodyPart(string slot)
        {
            bodyPart.SetValueWithoutNotify(slot);
            RefreshBodyInspector();
        }
        private void OnBodyPartChanged(ChangeEvent<string> change) => RefreshBodyInspector();
        private string TraitLabel(string id) => FindTrait(id)?.Label ?? "특성 선택";
        private void OnTraitChoice(ChangeEvent<string> change) => RefreshTraitChoice(change.newValue);
    }
}
