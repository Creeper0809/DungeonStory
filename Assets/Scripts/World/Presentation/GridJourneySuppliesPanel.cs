using System;
using System.Collections.Generic;
using System.Text;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridJourneySuppliesPanel
    {
        private readonly GridWorldBehaviour host;
        private readonly Func<List<string>> crew;
        private readonly Func<int> crewCount;
        private readonly Func<ExpeditionDestination> destination;
        private readonly Func<string> transferSite;
        private readonly Func<ExpeditionMode> mode;
        private readonly Action refresh;
        private readonly Foldout panel = new() { name = "journey-supplies-toggle", text = "보급 · 집결 · 야영", value = false };
        private readonly VisualElement editor = new(), loads = new() { name = "journey-load-list" };
        private readonly DropdownField source = new("출고 창고") { name = "journey-source" };
        private readonly DropdownField item = new("보급 품목") { name = "journey-item" };
        private readonly IntegerField units = new("수량") { name = "journey-units", value = 1 };
        private readonly IntegerField rallyX = new("집결 X") { name = "journey-rally-x" };
        private readonly IntegerField rallyY = new("집결 Y") { name = "journey-rally-y" };
        private readonly Label stock = Text(""), progress = Text(""), care = Text(""), outcome = Text("");
        private readonly Button add, prepare, start, cancel, camp, resume;
        private readonly List<string> sources = new(), items = new();
        private readonly List<ProvisionRequest> draft = new();
        private readonly StringBuilder text = new();
        private readonly HashSet<string> countedItems = new(StringComparer.Ordinal);
        private GridWorld world;
        private long layout = -1;
        private bool rallyInitialized;
        private string shownLoads;

        internal GridJourneySuppliesPanel(GridWorldBehaviour host, VisualElement parent, Func<List<string>> crew, Func<int> crewCount,
            Func<ExpeditionDestination> destination, Func<ExpeditionMode> mode, Func<string> transferSite, Action depart, Action refresh)
        {
            this.host = host; this.crew = crew; this.crewCount = crewCount; this.destination = destination; this.mode = mode;
            this.refresh = refresh; this.transferSite = transferSite;
            stock.name = "journey-source-stock"; progress.name = "journey-progress";
            care.name = "journey-care"; outcome.name = "journey-result";
            var sheet = Resources.Load<StyleSheet>("GridInformationPanel");
            if (sheet != null) panel.styleSheets.Add(sheet);
            panel.style.flexShrink = 1;
            var body = new ScrollView(ScrollViewMode.Vertical) { name = "journey-supplies-scroll", horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            body.style.maxHeight = 180; body.style.flexShrink = 1; body.style.minHeight = 40;
            panel.Add(progress); panel.Add(body);
            editor.AddToClassList("information-options");
            editor.Add(source); editor.Add(item); editor.Add(units); editor.Add(stock);
            add = Button("journey-add", "보급 목록에 추가", Add);
            editor.Add(add);
            var rally = Row(); rally.Add(rallyX); rally.Add(rallyY); editor.Add(rally);
            editor.Add(Text("집결지까지 주민이 보급품을 운반합니다. 모두 도착하면 출발할 수 있습니다."));
            body.Add(editor); body.Add(loads);
            var commands = Row();
            prepare = Button("journey-prepare", "보급 운반 시작", depart);
            start = Button("journey-start", "준비 완료 · 출발", depart);
            start.AddToClassList("campaign-primary");
            cancel = Button("journey-cancel", "준비 취소", Cancel);
            commands.Add(prepare); commands.Add(start); commands.Add(cancel); panel.Add(commands);
            body.Add(care);
            var travel = Row();
            camp = Button("journey-camp", "야영", Camp); resume = Button("journey-resume", "행군 재개", Resume);
            travel.Add(camp); travel.Add(resume); panel.Add(travel); panel.Add(outcome);
            parent.Add(panel);
            panel.RegisterValueChangedCallback(FoldChanged);
            source.RegisterValueChangedCallback(ChoiceChanged); item.RegisterValueChangedCallback(ChoiceChanged);
            rallyX.RegisterValueChangedCallback(RallyChanged); rallyY.RegisterValueChangedCallback(RallyChanged);
        }

        private static Label Text(string value)
        {
            var result = new Label(value) { enableRichText = false }; result.AddToClassList("information-text"); return result;
        }
        private static VisualElement Row()
        {
            var result = new VisualElement(); result.AddToClassList("campaign-command-row"); return result;
        }
        private static Button Button(string name, string label, Action action) => new(action) { name = name, text = label };
        private static void Show(VisualElement element, bool visible) => element.EnableInClassList("information-hidden", !visible);
        private string Source => source.index >= 0 && source.index < sources.Count ? sources[source.index] : null;
        private string Item => item.index >= 0 && item.index < items.Count ? items[item.index] : null;
        private string ItemLabel(string id) => host.Definition.ItemDisplayName(id);
        private void FoldChanged(ChangeEvent<bool> evt) { if (evt.target == panel) refresh(); }
        private void ChoiceChanged(ChangeEvent<string> evt) => RefreshStock();
        private void RallyChanged(ChangeEvent<int> evt) => rallyInitialized = true;

        internal void Refresh(bool visible)
        {
            Show(panel, visible);
            if (world != host.World)
            {
                world = host.World; layout = -1; rallyInitialized = false; draft.Clear(); shownLoads = null; outcome.text = "";
                items.Clear(); var labels = new List<string>();
                foreach (var id in world.Facilities.ItemIds)
                    if (world.Facilities.AcceptsCountedItem(id)) { items.Add(id); labels.Add(ItemLabel(id)); }
                item.choices = labels; item.SetValueWithoutNotify(labels.Count == 0 ? "" : labels[0]);
            }
            if (!visible || !panel.value) return;
            if (layout != world.Facilities.LayoutRevision) RefreshSources();
            var view = world.Outfitting.View;
            if (!rallyInitialized && view == null)
            {
                foreach (var id in crew())
                    if (world.TryReadActorCell(id, out var cell)) { rallyX.SetValueWithoutNotify(cell.X); rallyY.SetValueWithoutNotify(cell.Y); rallyInitialized = true; break; }
                if (!rallyInitialized && world.PatronEntrance is { } entrance)
                { rallyX.SetValueWithoutNotify(entrance.X); rallyY.SetValueWithoutNotify(entrance.Y); rallyInitialized = true; }
            }
            bool home = world.Campaign.Phase == ExpeditionPhase.Home, preparing = view != null;
            Show(loads, home || preparing);
            Show(editor, home && !preparing); editor.SetEnabled(home && !preparing);
            Show(prepare, home && !preparing); prepare.SetEnabled(draft.Count > 0 && crewCount() > 0 && world.Campaign.CanPlanDeparture(destination(), mode(), transferSite(), out _));
            Show(start, preparing); start.SetEnabled(view?.Ready == true); Show(cancel, preparing);
            RefreshStock(); RefreshLoads(view);
            progress.text = preparing ? $"집결지 ({view.Rally.X}, {view.Rally.Y}) · 대원 {view.Crew.Count}명 · " +
                (view.Ready ? "보급 완료 · 출발 가능" : "운반 대기 · 보급품 도착 중") : home ? "목록을 비워 두면 기존 출정으로 출발합니다." : "";
            bool hasCare = !string.IsNullOrEmpty(world.Campaign.TravelPartyId) && world.JourneyCare.TryRead(world.Campaign.TravelPartyId, out _);
            Show(care, hasCare); Show(camp, hasCare); Show(resume, hasCare);
            if (hasCare && world.JourneyCare.TryRead(world.Campaign.TravelPartyId, out var journey))
            {
                text.Clear(); text.Append(journey.Camping ? "야영 중" : "행군 중").Append(" · 휴식 ").Append(journey.Resting).Append("명");
                if (journey.Treating) text.Append(" · 치료 중");
                foreach (var row in journey.Supplies) text.Append("\n").Append(ItemLabel(row.Item)).Append(" ").Append(row.Count).Append("개");
                care.text = text.ToString(); camp.SetEnabled(!journey.Camping); resume.SetEnabled(journey.Camping);
            }
        }

        private void RefreshSources()
        {
            string previous = Source; layout = world.Facilities.LayoutRevision;
            sources.Clear(); var labels = new List<string>(); int selected = -1;
            foreach (var facility in world.Facilities.Snapshots)
            {
                if (!facility.Definition.IsDispatchStorage) continue;
                if (facility.Id == previous) selected = sources.Count;
                sources.Add(facility.Id); labels.Add($"창고 ({facility.Cell.X}, {facility.Cell.Y}) · {facility.Id}");
            }
            source.choices = labels; if (selected < 0 && labels.Count > 0) selected = 0;
            source.SetValueWithoutNotify(selected < 0 ? "" : labels[selected]);
        }
        private void RefreshStock()
        {
            if (world == null) return;
            bool available = Source != null && Item != null && world.Facilities.TryGetSnapshot(Source, out _);
            int count = available && world.Facilities.TryGetSnapshot(Source, out var facility) ? facility.Inventory.Available(Item) : 0;
            stock.text = available ? $"출고 가능 {count}개 · 다른 작업의 예약 제외" : "사용할 수 있는 창고와 품목을 선택하세요.";
            add.SetEnabled(available);
        }
        private void Add()
        {
            if (world.Outfitting.IsPreparing || Source == null || Item == null || units.value <= 0)
            { outcome.text = "창고, 품목과 1개 이상의 수량을 확인하세요."; return; }
            draft.Add(new ProvisionRequest(Source, Item, units.value)); shownLoads = null; outcome.text = ""; refresh();
        }
        private void Remove(int index)
        {
            if (world.Outfitting.IsPreparing) return;
            draft.RemoveAt(index); shownLoads = null; refresh();
        }
        private void RefreshLoads(OutfittingView view)
        {
            text.Clear(); var rows = view?.Requests ?? draft;
            foreach (var row in rows) text.Append(row.Source).Append('\t').Append(row.Item).Append('\t').Append(row.Units).Append('\n');
            text.Append(view != null);
            string signature = text.ToString();
            if (signature != shownLoads)
            {
                shownLoads = signature; loads.Clear();
                if (rows.Count == 0) loads.Add(Text("보급 목록이 비어 있습니다."));
                for (int i = 0; i < rows.Count; i++)
                {
                    int index = i; var row = rows[i]; var line = Row();
                    line.Add(Text($"{ItemLabel(row.Item)} × {row.Units} · {row.Source}"));
                    if (view == null) line.Add(Button("journey-remove-" + i, "빼기", () => Remove(index)));
                    loads.Add(line);
                }
            }
            var delivered = loads.Q<Label>("journey-delivered");
            if (delivered == null) { delivered = Text(""); delivered.name = "journey-delivered"; loads.Add(delivered); }
            text.Clear();
            if (view != null)
            {
                countedItems.Clear();
                foreach (var row in view.Requests)
                {
                    if (!countedItems.Add(row.Item)) continue;
                    int target = 0; foreach (var request in view.Requests) if (request.Item == row.Item) target += request.Units;
                    text.Append(ItemLabel(row.Item)).Append(" 도착 ").Append(view.Stock.Count(row.Item)).Append(" / ").Append(target).Append("개\n");
                }
            }
            delivered.text = text.ToString();
        }

        internal bool TryHandleDepart(out bool ok, out string reason)
        {
            if (world.Outfitting.IsPreparing)
            { ok = world.Outfitting.TryDepart(out reason); if (ok) { draft.Clear(); shownLoads = null; reason = "보급을 싣고 원정대가 출발했습니다."; } return true; }
            if (draft.Count == 0) { ok = false; reason = null; return false; }
            if (!rallyInitialized) { ok = false; reason = "집결 좌표를 지정하세요."; return true; }
            ok = world.Outfitting.TryPrepare(destination(), crew(), mode(), draft, new CellCoord(rallyX.value, rallyY.value), out reason, transferSite());
            if (ok) { panel.value = true; reason = "출정 준비를 시작했습니다. 집결지로 보급품을 운반합니다."; }
            return true;
        }
        private void Cancel()
        {
            bool ok = world.Outfitting.TryCancel(out var reason);
            outcome.text = ok ? "준비를 취소했습니다. 도착한 보급품은 집결지에 남습니다." : reason; refresh();
        }
        private void Camp()
        {
            bool ok = world.JourneyCare.TryCamp(world.Campaign.TravelPartyId, out var reason);
            outcome.text = ok ? "행군을 멈추고 야영합니다." : reason; refresh();
        }
        private void Resume()
        {
            bool ok = world.JourneyCare.TryResume(world.Campaign.TravelPartyId, out var reason);
            outcome.text = ok ? "행군을 재개했습니다." : reason; refresh();
        }
        internal void Dispose()
        {
            panel.UnregisterValueChangedCallback(FoldChanged); source.UnregisterValueChangedCallback(ChoiceChanged); item.UnregisterValueChangedCallback(ChoiceChanged);
            rallyX.UnregisterValueChangedCallback(RallyChanged); rallyY.UnregisterValueChangedCallback(RallyChanged);
            panel.RemoveFromHierarchy();
        }
    }
}
