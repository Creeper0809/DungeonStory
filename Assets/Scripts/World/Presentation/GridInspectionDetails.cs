using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // A read-only snapshot while simulation is paused. The underlying inspector keeps its tab and scroll.
    internal sealed class GridInspectionDetails : IDisposable
    {
        private readonly GridWorldBehaviour host;
        private readonly Button trigger;
        private readonly List<VisualElement> suspended = new();
        private VisualElement overlay, illustration, body;
        private GridWorld world;
        private GridInspectionSelection subject;

        internal GridInspectionDetails(GridWorldBehaviour host, VisualElement toolbar, Action open)
        {
            this.host = host;
            trigger = new Button(open) { name = "inspect-profile" };
            trigger.AddToClassList("hud-owned");
            trigger.AddToClassList("hud-hint");
            trigger.Add(new Label("i") { pickingMode = PickingMode.Ignore });
            trigger.style.display = DisplayStyle.None;
            toolbar.Q(className: "inspector-heading").Add(trigger);
        }

        internal void ShowButton(bool resident, bool facility)
        {
            trigger.style.display = resident || facility ? DisplayStyle.Flex : DisplayStyle.None;
            trigger.tooltip = resident ? "주민 상세 정보" : "시설 상세 정보";
        }

        internal void OpenResident(GridInspectionSelection selection)
        {
            string id = selection.Id;
            if (!host.World.Residents.TryRead(id, out _)) return;
            Begin(selection, host.World.CharacterDisplayName(id));
            new GridResidentStats(host, id, new GridStatSheet(overlay)).Build();
            Show();
        }

        internal void OpenFacility(GridInspectionSelection selection, string name, FacilityDefinition definition,
            Sprite sprite, IReadOnlyList<(string label, string value)> fields, in FacilitySnapshot facility)
        {
            Begin(selection, name);
            bool building = selection.Kind == GridInspectionSubject.Site;
            string kind = host.Definition.Content.TryReadFacilityLabel(definition.Id, out _, out var category) ? category : null;
            string status = building ? "건설 중" : facility.Ruined ? "잔해" : facility.Immersed ? "침수" :
                facility.UnderMaintenance ? "정비 중" : definition.Demand > 0 && facility.PowerFraction <= 0 ? "전력 공급 없음" : null;
            if (sprite != null)
            {
                illustration.Add(new Image { sprite = sprite, scaleMode = ScaleMode.ScaleToFit, name = "inspection-detail-art" });
                Caption(kind, status);
            }
            else illustration.parent.style.display = DisplayStyle.None;

            if (fields.Count > 0 || sprite == null)
            {
                Section(building ? "건설 현황" : "시설 현황");
                var readings = new VisualElement { name = "inspection-detail-state" };
                body.Add(readings);
                if (sprite == null)
                {
                    readings.AddToClassList("detail-wide-readings");
                    if (!string.IsNullOrEmpty(kind)) Field("분류", kind, parent: readings);
                    if (!building && !facility.Ruined && !facility.Immersed && status != null) Field("상태", status, parent: readings);
                }
                foreach (var field in fields)
                {
                    if (field.label == null) Text(readings, field.value, "detail-prose");
                    else Field(field.label, field.value, parent: readings);
                }
            }
            var purpose = GridBuildMaterials.Purpose(host, definition, includeUtilities: building);
            if (!string.IsNullOrWhiteSpace(purpose))
            {
                Section(definition.ProductionOptions.Count > 0 ? "기능 및 제작법" : "기능");
                Text(body, purpose, "detail-prose");
            }
            if (definition.Construction is { } spec)
            {
                Section("건설 정보");
                var costs = new List<string>();
                foreach (var item in spec.Items) costs.Add($"{host.Definition.ItemDisplayName(item)} {spec.Quantity(item)}");
                if (costs.Count > 0) Field("필요 자재", string.Join(" + ", costs), "inspection-detail-cost");
                Field("작업량", GridBuildMaterials.FormatWork(spec.Seconds), "inspection-detail-work");
                Field("가연성", definition.Combustion == null ? "불연" : "가연");
            }
            new GridFacilityStats(host, definition, facility, building, new GridStatSheet(overlay)).Build();
            Show();
        }

        private void Begin(GridInspectionSelection selection, string name)
        {
            subject = selection;
            world = host.World;
            overlay = new VisualElement { name = "inspection-detail-overlay" };
            overlay.RegisterCallback<ClickEvent>(evt =>
            {
                if (evt.button == 0 && evt.target == overlay) Close();
                evt.StopPropagation();
            });
            var card = new VisualElement { name = "inspection-detail-card" };
            overlay.Add(card);
            var head = new VisualElement { name = "inspection-detail-head" };
            card.Add(head);
            Text(head, name, "detail-title").name = "inspection-detail-name";
            head.Add(new Button(Close) { name = "inspection-detail-close", text = "닫기", tooltip = "Esc" });
            if (selection.Kind == GridInspectionSubject.Worker) return;
            var columns = new VisualElement { name = "inspection-detail-columns" };
            card.Add(columns);
            var side = new VisualElement { name = "inspection-detail-side" };
            illustration = new VisualElement { name = "inspection-detail-picture" };
            side.Add(illustration);
            columns.Add(side);
            var scroll = new ScrollView(ScrollViewMode.Vertical) { name = "inspection-detail-scroll",
                horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            scroll.verticalScroller.AddToClassList("inspector-scrollbar");
            body = scroll.contentContainer;
            columns.Add(scroll);
        }

        private void Caption(string label, string status)
        {
            if (!string.IsNullOrEmpty(label)) Text(illustration.parent, label, "detail-caption");
            if (!string.IsNullOrEmpty(status)) Text(illustration.parent, status, "detail-action");
        }

        private void Section(string title) => Text(body, title, "detail-section");

        private void Field(string title, string value, string id = null, VisualElement parent = null)
        {
            var row = new VisualElement();
            row.AddToClassList("detail-row");
            (parent ?? body).Add(row);
            Text(row, title, "character-caption");
            var label = Text(row, value, "detail-value");
            if (id != null) label.name = id;
        }

        private static Label Text(VisualElement parent, string text, string style)
        {
            var label = new Label(text) { enableRichText = false, pickingMode = PickingMode.Ignore };
            label.AddToClassList(style);
            parent.Add(label);
            return label;
        }

        private void Show()
        {
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            foreach (var child in root.Children())
                if (child.enabledSelf) { child.SetEnabled(false); suspended.Add(child); }
            host.InspectionDetailsOpen = true;
            root.Add(overlay);
            overlay.Q<Button>("inspection-detail-close").Focus();
        }

        internal void Update(bool dismiss, GridInspectionSelection current)
        {
            if (dismiss || world != host.World || current.Id != subject.Id || current.Kind != subject.Kind ||
                !host.HomePresentationVisible || host.DemoModalOpen || host.World.DemoEnded) Close();
        }

        private void Close()
        {
            if (overlay == null) return;
            overlay.RemoveFromHierarchy();
            overlay = illustration = body = null;
            foreach (var child in suspended) child.SetEnabled(true);
            suspended.Clear();
            subject = default;
            world = null;
            host.InspectionDetailsOpen = false;
            if (trigger.panel != null) trigger.Focus();
        }

        public void Dispose()
        {
            Close();
            trigger.RemoveFromHierarchy();
        }
    }
}
