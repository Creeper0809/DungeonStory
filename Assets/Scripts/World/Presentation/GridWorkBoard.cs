using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridWorkBoard
    {
        private IReadOnlyList<ResidentWorkDefinition> columns = Array.Empty<ResidentWorkDefinition>();
        private static readonly List<string> Priorities = BuildPriorities();

        private static List<string> BuildPriorities()
        {
            var result = new List<string> { "허용 안 함" };
            for (int priority = 1; priority <= ResidentWorkKinds.MaximumPriority; priority++) result.Add($"{priority}순위");
            return result;
        }
        private static readonly List<string> ScheduleNames = new() { "자유", "업무", "여가", "수면" };
        private static readonly string[] ScheduleIcons = { "free", "work", "leisure", "sleep" };
        private static readonly string[] ScheduleClasses = { "slot-anything", "slot-work", "slot-leisure", "slot-sleep" };
        private readonly GridWorldBehaviour host;
        private readonly VisualElement root, layer, header, bulk, scheduleLegend;
        private readonly Foldout menu, trade;
        private readonly ListView list;
        private readonly Label count, selectedCount, empty;
        private readonly DropdownField bulkKind, bulkPriority;
        private readonly TextField search;
        private readonly DropdownField scheduleSlot, scheduleStart, scheduleHours;
        private readonly Button workMode, scheduleMode;
        private bool showingSchedule;
        private readonly Button open, selectAll, apply;
        private readonly List<string> visible = new();
        private readonly List<string> roster = new();
        private readonly HashSet<string> selected = new(StringComparer.Ordinal);
        private GridWorld world;
        private long revision = -1;
        internal bool IsOpen { get; private set; }

        internal GridWorkBoard(GridWorldBehaviour host, VisualElement root)
        {
            this.host = host;
            this.root = root;
            root.RegisterCallback<GeometryChangedEvent>(OnResize);
            menu = root.Q<Foldout>("game-menu");
            trade = root.Q<Foldout>("trade-panel");
            menu.RegisterValueChangedCallback(OnFoldout);
            trade.RegisterValueChangedCallback(OnFoldout);
            layer = root.Q("work-board-layer");
            header = layer.Q("work-head");
            list = layer.Q<ListView>("work-board-list");
            count = layer.Q<Label>("work-count");
            selectedCount = layer.Q<Label>("work-selected");
            empty = layer.Q<Label>("work-empty");
            search = layer.Q<TextField>("work-search");
            bulkKind = layer.Q<DropdownField>("work-bulk-kind");
            bulkPriority = layer.Q<DropdownField>("work-bulk-priority");
            open = root.Q<Button>("work-board-open");
            search.textEdition.placeholder = "주민 검색";
            bulk = layer.Q("work-bulk");
            selectAll = layer.Q<Button>("work-select-all");
            apply = layer.Q<Button>("work-apply");
            HudIcons.Apply(apply, "check", true, 14);

            workMode = layer.Q<Button>("work-mode-priority");
            scheduleMode = layer.Q<Button>("work-mode-schedule");
            scheduleLegend = layer.Q("work-legend");
            for (int i = 0; i < ScheduleNames.Count; i++)
            {
                var icon = HudIcons.Image(ScheduleIcons[i], 14);
                icon.style.marginLeft = 10;
                icon.style.marginRight = 3;
                scheduleLegend.Add(icon);
                scheduleLegend.Add(new Label(ScheduleNames[i]) { pickingMode = PickingMode.Ignore });
            }
            scheduleSlot = layer.Q<DropdownField>("work-schedule-slot");
            scheduleStart = layer.Q<DropdownField>("work-schedule-start");
            scheduleHours = layer.Q<DropdownField>("work-schedule-hours");
            GridSandboxTools.SetChoices(scheduleSlot, ScheduleNames);
            GridSandboxTools.SetChoices(scheduleStart, Enumerable.Range(0, 24).Select(h => $"{h}시부터").ToList());
            GridSandboxTools.SetChoices(scheduleHours, Enumerable.Range(1, 24).Select(h => $"{h}시간").ToList());
            scheduleSlot.index = 0;
            scheduleStart.index = 0;
            scheduleHours.index = 0;
            workMode.clicked += ShowWork;
            scheduleMode.clicked += ShowSchedule;
            UpdateHeader();
            bulkKind.formatListItemCallback = WorkLabel;
            bulkKind.formatSelectedValueCallback = WorkLabel;
            GridSandboxTools.SetChoices(bulkKind, new List<string>());
            GridSandboxTools.SetChoices(bulkPriority, Priorities);
            bulkPriority.index = 1;
            list.makeItem = () => new Row(this);
            list.bindItem = (element, index) => ((Row)element).Bind(visible[index], index);
            list.itemsSource = visible;
            search.RegisterValueChangedCallback(Filter);
            selectAll.clicked += ToggleAll;
            apply.clicked += Apply;
        }

        private void ShowWork() => SetMode(false);
        private void ShowSchedule() => SetMode(true);

        private void SetMode(bool schedule)
        {
            if (showingSchedule == schedule) return;
            showingSchedule = schedule;
            layer.EnableInClassList("schedule-mode", schedule);
            UpdateHeader();
            list.Rebuild();
            ShowSelection();
        }

        private string WorkLabel(string id)
        {
            foreach (var definition in columns)
                if (definition.Id == id) return definition.DisplayName;
            return id;
        }

        private void UpdateColumns()
        {
            columns = world.Residents.WorkDefinitions;
            GridSandboxTools.SetChoices(bulkKind, columns.Select(definition => definition.Id).ToList());
            bulkKind.SetEnabled(columns.Count > 0);
            UpdateHeader();
        }

        private static string WorkButtonName(string id) => "work-"
            + (id.StartsWith("work:", StringComparison.Ordinal) ? id.Substring("work:".Length) : id);

        private void UpdateHeader()
        {
            foreach (var label in header.Query<Label>(className: "work-column").ToList()) label.RemoveFromHierarchy();
            int columnCount = showingSchedule ? 24 : columns.Count;
            for (int i = 0; i < columnCount; i++)
            {
                var label = new Label(showingSchedule ? i.ToString() : columns[i].DisplayName);
                label.AddToClassList("work-column");
                header.Add(label);
            }
            workMode.EnableInClassList("mode-active", !showingSchedule);
            scheduleMode.EnableInClassList("mode-active", showingSchedule);
        }

        private void OnFoldout(ChangeEvent<bool> ev)
        {
            if (ev.newValue && (ev.target == menu || ev.target == trade)) Close();
        }

        internal void Open()
        {
            IsOpen = true;
            layer.AddToClassList("is-open");
            revision = -1;
            Refresh();
            open.AddToClassList("work-active");
        }

        internal void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            layer.RemoveFromClassList("is-open");
            open.RemoveFromClassList("work-active");
            selected.Clear();
        }

        private void OnResize(GeometryChangedEvent evt)
        {
            if (IsOpen && evt.newRect.height != evt.oldRect.height) FitRows();
        }

        private void FitRows()
        {
            // Keep whole rows visible and leave the upper part of the map available.
            float rowHeight = list.fixedItemHeight;
            int capacity = Math.Max(1, (int)(root.contentRect.height * .34f / rowHeight));
            list.style.height = Math.Min(visible.Count, capacity) * rowHeight;
            list.style.display = visible.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            header.style.paddingRight = visible.Count > capacity ? 13 : 0;
        }

        internal void Refresh()
        {
            if (!IsOpen) return;
            bool changedWorld = world != host.World;
            if (changedWorld)
            {
                selected.Clear();
                search.SetValueWithoutNotify(string.Empty);
                roster.Clear();
                world = host.World;
                revision = -1;
                UpdateColumns();
            }
            if (revision == world.Residents.WorkSettingsRevision) return;
            bool newMembership = revision == -1 || !roster.SequenceEqual(world.Residents.EnrolledResidents);
            revision = world.Residents.WorkSettingsRevision;
            if (newMembership)
            {
                roster.Clear();
                roster.AddRange(world.Residents.EnrolledResidents);
                Rebind(changedWorld);
            }
            else RefreshRows();
        }

        private void Filter(ChangeEvent<string> evt)
        {
            if (IsOpen && world == host.World) Rebind();
        }

        private void Rebind(bool rebuildRows = false)
        {
            string filter = search.value?.Trim();
            visible.Clear();
            foreach (string id in roster)
                if (string.IsNullOrEmpty(filter) || id.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                    || world.CharacterDisplayName(id).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    visible.Add(id);
            visible.Sort(StringComparer.Ordinal);
            selected.IntersectWith(visible);
            count.text = visible.Count == roster.Count ? "" : $"{visible.Count} / {roster.Count}";
            FitRows();
            empty.text = roster.Count == 0 ? "일과에 등록한 주민이 없습니다." : "검색 결과가 없습니다.";
            empty.style.display = visible.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (rebuildRows) list.Rebuild();
            else list.RefreshItems();
            ShowSelection();
        }

        private void RefreshRows() => list.Query<Row>().ForEach(row => row.RefreshValues());

        private void ToggleAll()
        {
            if (!IsOpen || host.World != world) return;
            if (selected.Count == visible.Count) selected.Clear();
            else selected.UnionWith(visible);
            RefreshRows();
            ShowSelection();
        }

        private void ShowSelection()
        {
            bool hasSelection = selected.Count > 0;
            selectedCount.text = hasSelection ? $"{selected.Count}명 선택" : "";
            bulk.style.display = hasSelection ? DisplayStyle.Flex : DisplayStyle.None;
            scheduleLegend.style.display = showingSchedule && !hasSelection ? DisplayStyle.Flex : DisplayStyle.None;
            bool all = visible.Count > 0 && selected.Count == visible.Count;
            selectAll.tooltip = selectAll.text = all ? "선택 해제" : string.IsNullOrWhiteSpace(search.value) ? "전체 선택" : "검색 결과 선택";
            HudIcons.Apply(selectAll, all ? "select-all" : "select-none", false, 16);
            selectAll.SetEnabled(visible.Count > 0);
            apply.SetEnabled(selected.Count > 0 && (showingSchedule || columns.Count > 0));
        }

        private void Apply()
        {
            if (!IsOpen || world != host.World) return;
            if (showingSchedule)
            {
                if (scheduleSlot.index < 0 || scheduleStart.index < 0 || scheduleHours.index < 0) return;
                int rejected = 0;
                foreach (string id in selected)
                    if (!world.Residents.TrySetSchedule(id, scheduleStart.index, scheduleHours.index + 1,
                        (ResidentScheduleSlot)scheduleSlot.index)) rejected++;
                Refresh();
                if (rejected > 0) selectedCount.text = $"적용 제외 {rejected}명";
                return;
            }
            if (bulkKind.index < 0 || bulkKind.index >= columns.Count || bulkPriority.index < 0) return;
            string kind = columns[bulkKind.index].Id;
            int declined = 0;
            foreach (var id in selected)
                if (!world.Residents.TrySetWorkPriority(id, kind, bulkPriority.index)) declined++;
            Refresh();
            if (declined > 0) selectedCount.text = $"적용 제외 {declined}명";
        }

        private sealed class Row : VisualElement
        {
            private readonly GridWorkBoard board;
            private readonly Label person;
            private readonly Toggle check;
            private readonly Button[] cells;
            private readonly VisualElement[] scheduleIcons;
            private string resident;

            internal Row(GridWorkBoard board)
            {
                this.board = board;
                AddToClassList("work-line");
                AddToClassList("work-row");
                check = new Toggle { name = "work-select" };
                check.AddToClassList("work-check");
                check.RegisterValueChangedCallback(Select);
                Add(check);
                person = new Label { enableRichText = false };
                person.AddToClassList("work-person");
                Add(person);
                cells = new Button[board.showingSchedule ? 24 : board.columns.Count];
                if (board.showingSchedule) scheduleIcons = new VisualElement[cells.Length];
                for (int i = 0; i < cells.Length; i++)
                {
                    int hour = i;
                    string kind = board.showingSchedule ? null : board.columns[i].Id;
                    var cell = board.showingSchedule
                        ? new Button(() => PaintHour(hour)) { name = "work-hour-" + hour }
                        : new Button(() => Cycle(kind)) { name = WorkButtonName(kind) };
                    cell.AddToClassList("work-column");
                    cell.AddToClassList("work-cell");
                    if (board.showingSchedule)
                    {
                        cell.AddToClassList("hud-hint");
                        cell.style.alignItems = Align.Center;
                        cell.style.justifyContent = Justify.Center;
                        scheduleIcons[i] = HudIcons.Image(ScheduleIcons[0], 14);
                        cell.Add(scheduleIcons[i]);
                    }
                    cells[i] = cell;
                    Add(cell);
                }
            }

            internal void Bind(string id, int index)
            {
                resident = id;
                name = "work-row-" + id;
                person.text = board.world.CharacterDisplayName(id);
                person.tooltip = person.text;
                EnableInClassList("striped", (index & 1) == 1);
                RefreshValues();
            }

            internal void RefreshValues()
            {
                if (resident == null) return;
                check.SetValueWithoutNotify(board.selected.Contains(resident));
                EnableInClassList("marked", check.value);
                if (board.showingSchedule)
                {
                    for (int i = 0; i < cells.Length; i++)
                    {
                        var slot = board.world.Residents.ScheduleAt(resident, i);
                        HudIcons.SetImage(scheduleIcons[i], ScheduleIcons[(int)slot]);
                        cells[i].tooltip = $"{person.text} · {i}:00 · {ScheduleNames[(int)slot]}";
                        for (int n = 0; n < ScheduleClasses.Length; n++)
                            cells[i].EnableInClassList(ScheduleClasses[n], n == (int)slot);
                    }
                    return;
                }
                bool canWork = (board.world.Bodies.AutonomyOf(resident) & ResidentAutonomy.Work) != 0;
                for (int i = 0; i < cells.Length; i++)
                {
                    var column = board.columns[i];
                    int rank = board.world.Residents.WorkPriority(resident, column.Id);
                    cells[i].text = rank == 0 ? "—" : rank.ToString();
                    cells[i].SetEnabled(canWork);
                    cells[i].tooltip = canWork ? $"{person.text} · {column.DisplayName} · {Priorities[rank]}"
                        : $"{person.text} · 아직 일할 수 없는 나이";
                    for (int n = 0; n < RankClasses.Length; n++)
                        cells[i].EnableInClassList(RankClasses[n], n == rank);
                }
            }

            private static readonly string[] RankClasses = { "rank-off", "rank-one", "rank-two", "rank-three", "rank-four" };

            private void Select(ChangeEvent<bool> evt)
            {
                if (!board.IsOpen || board.world != board.host.World) return;
                if (evt.newValue) board.selected.Add(resident);
                else board.selected.Remove(resident);
                EnableInClassList("marked", evt.newValue);
                board.ShowSelection();
            }

            private void PaintHour(int hour)
            {
                if (!board.IsOpen || board.world != board.host.World || board.scheduleSlot.index < 0) return;
                if (!board.world.Residents.TrySetSchedule(resident, hour, 1, (ResidentScheduleSlot)board.scheduleSlot.index))
                    board.selectedCount.text = "시간표를 적용할 수 없습니다.";
                board.Refresh();
            }

            private void Cycle(string kind)
            {
                if (!board.IsOpen || board.world != board.host.World) return;
                var residents = board.world.Residents;
                int next = (residents.WorkPriority(resident, kind) + 1) % Priorities.Count;
                if (!residents.TrySetWorkPriority(resident, kind, next))
                    board.selectedCount.text = "주민 설정을 적용할 수 없습니다.";
                board.Refresh();
            }
        }

        internal void Unbind()
        {
            if (IsOpen) Close();
            search.UnregisterValueChangedCallback(Filter);
            root.UnregisterCallback<GeometryChangedEvent>(OnResize);
            menu.UnregisterValueChangedCallback(OnFoldout);
            trade.UnregisterValueChangedCallback(OnFoldout);
            selectAll.clicked -= ToggleAll;
            apply.clicked -= Apply;
            workMode.clicked -= ShowWork;
            scheduleMode.clicked -= ShowSchedule;
            list.itemsSource = null;
            list.bindItem = null;
            list.makeItem = null;
            scheduleLegend.Clear();
            bulkKind.formatListItemCallback = null;
            bulkKind.formatSelectedValueCallback = null;
            foreach (var label in header.Query<Label>(className: "work-column").ToList()) label.RemoveFromHierarchy();
        }
    }
}
