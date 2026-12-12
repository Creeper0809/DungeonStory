using System;
using DungeonStory.World.Encounters;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridEncounterPanel : IDisposable
    {
        private readonly GridWorldBehaviour host;
        private readonly Action<string, string> enterBattle;
        private readonly Foldout panel = new() { name = "encounter-panel", text = "조우", value = true };
        private readonly VisualElement rows = new() { name = "encounter-list" };
        private readonly VisualElement captives = new() { name = "encounter-captives" };
        private readonly VisualElement trading = new() { name = "field-trade-panel" };
        private readonly System.Collections.Generic.List<DungeonStory.World.Trade.CapturedCaravanCargoView> capturedGoods = new();
        private string tradeOperation;
        private GridWorld tradeWorld;
        private Label tradeState;
        private readonly System.Collections.Generic.List<(DungeonStory.World.Trade.CaravanOffer offer, Label label)> tradeRows = new();
        private readonly System.Collections.Generic.List<DungeonStory.World.Travel.TravelPartyView> captured = new();
        private long captiveRevision = -1, captiveFacilities = -1, captiveOccupancy = -1;
        private readonly Label outcome = Text("");
        private readonly Label problem = Text("");
        private readonly Label sightings = Text("");
        private long sightingRevision = -1;
        private double sightingSecond = -1;
        private readonly System.Text.StringBuilder sightingText = new();
        private GridWorld world;
        private EncounterDirector director;
        private long shownRevision = -1;
        private bool visible, commanding, disposed;

        internal GridEncounterPanel(GridWorldBehaviour host, VisualElement parent, Action<string, string> enterBattle)
        {
            this.host = host ? host : throw new ArgumentNullException(nameof(host));
            this.enterBattle = enterBattle ?? throw new ArgumentNullException(nameof(enterBattle));
            if (parent == null) throw new ArgumentNullException(nameof(parent));
            panel.AddToClassList("information-panel");
            panel.AddToClassList("information-hidden");
            panel.style.left = 12; panel.style.right = StyleKeyword.Auto;
            panel.style.width = 330; panel.style.maxWidth = Length.Percent(34);
            var sheet = Resources.Load<StyleSheet>("GridInformationPanel");
            if (sheet != null) panel.styleSheets.Add(sheet);
            outcome.name = "encounter-result";
            outcome.AddToClassList("campaign-result");
            problem.name = "encounter-problem";
            var body = new ScrollView(ScrollViewMode.Vertical) { name = "encounter-scroll" };
            body.Add(outcome); body.Add(problem); body.Add(sightings); body.Add(trading); body.Add(captives); body.Add(rows); panel.Add(body);
            panel.RegisterValueChangedCallback(FoldChanged);
            parent.Add(panel);
        }

        internal void Refresh(GridWorld current, bool isVisible)
        {
            if (disposed) return;
            visible = isVisible;
            var next = current?.Encounters;
            if (!ReferenceEquals(world, current) || !ReferenceEquals(director, next))
            {
                world = current; director = next; shownRevision = -1;
                outcome.text = ""; problem.text = ""; rows.Clear(); sightingRevision = -1; sightingSecond = -1;
                captiveRevision = captiveFacilities = captiveOccupancy = -1; captives.Clear();
            }
            panel.EnableInClassList("information-hidden", !visible || director == null);
            panel.style.display = visible && director != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible || !panel.value || director == null) return;
            RefreshSightings();
            RefreshTrading();
            RefreshCaptives();
            if (shownRevision == director.Revision) return;
            shownRevision = director.Revision;
            problem.text = director.Problem ?? "";
            Rebuild();
        }
        private void RefreshTrading()
        {
            var market = world.Trade;
            if (!market.TryReadFieldTrade(out var view))
            { if (tradeOperation != null) { trading.Clear(); tradeRows.Clear(); tradeOperation = null; tradeWorld = null; } return; }
            if (tradeOperation != view.Operation || !ReferenceEquals(tradeWorld, world))
            {
                tradeOperation = view.Operation; tradeWorld = world; trading.Clear(); tradeRows.Clear();
                trading.Add(Text(view.Label + " · 현장 거래")); tradeState = Text(""); trading.Add(tradeState);
                var members = new DropdownField("짐을 맡을 대원", new System.Collections.Generic.List<string>(view.Members), 0) { name = "field-trade-member" };
                var quantity = new IntegerField("수량") { value = 1, name = "field-trade-units" };
                trading.Add(members); trading.Add(quantity);
                foreach (var offer in market.VisitingOffers)
                {
                    var row = Text(""); trading.Add(row); tradeRows.Add((offer, row));
                    var selected = offer; var expected = world; string operation = view.Operation;
                    trading.Add(new Button(() =>
                    {
                        if (!ReferenceEquals(expected, host.World)) { Refresh(host.World, visible); return; }
                        string reason;
                        bool done = selected.Direction == DungeonStory.World.Trade.TradeDirection.Buy
                            ? market.TryBuyField(operation, members.value, selected.Item, quantity.value, out reason)
                            : market.TrySellField(operation, members.value, selected.Item, quantity.value, out reason);
                        outcome.text = done ? "현장에서 물품과 대금을 인계했습니다." : reason; RefreshTrading();
                    }) { name = "field-" + (offer.Direction == DungeonStory.World.Trade.TradeDirection.Buy ? "buy-" : "sell-") + offer.Item,
                        text = offer.Direction == DungeonStory.World.Trade.TradeDirection.Buy ? "가방으로 매입" : "가방에서 납품" });
                }
                trading.Add(new Button(() =>
                {
                    if (!ReferenceEquals(tradeWorld, host.World)) { Refresh(host.World, visible); return; }
                    outcome.text = market.TryEndFieldTrade(tradeOperation, out var reason) ? "현장 거래를 마쳤습니다." : reason;
                }) { name = "field-trade-end", text = "거래를 마치고 이동 재개" });
            }
            tradeState.text = view.Ended ? "거래 종료 · 이동 재개 대기" : $"잔액 {market.Balance:N0} G · 구매 물품은 선택한 대원의 실제 가방에 들어갑니다.";
            foreach (var row in tradeRows) row.label.text = $"{row.offer.Item} · {row.offer.UnitPrice:N0} G · 남은 수량 {market.Available(row.offer.Item, row.offer.Direction)}";
        }
        private void RefreshCaptives()
        {
            if (captiveRevision == world.CaptiveTravelRevision && captiveFacilities == world.Facilities.LayoutRevision && captiveOccupancy == world.Captivity.OccupancyRevision) return;
            captiveRevision = world.CaptiveTravelRevision; captiveFacilities = world.Facilities.LayoutRevision;
            captiveOccupancy = world.Captivity.OccupancyRevision;
            captured.Clear(); world.CollectCapturedParties(captured); captives.Clear();
            foreach (var party in captured)
            {
                var row = new VisualElement(); row.AddToClassList("information-options");
                row.Add(Text($"{party.Definition.Label} · {party.Members.Count}명 · " +
                    (party.IsCaptive ? party.Following != null ? "포로 이송 중" : "억류 중" : "구조 후 귀환 중")));
                row.Add(Text($"소속 {party.Definition.Faction} / 억류 측 {party.CaptorFaction} / 칸 ({party.Cell.Q}, {party.Cell.R})"));
                if (party.IsCaptive && !party.Definition.PlayerControlled && party.Following == null && party.Arrived && party.Cell == world.Campaign.Region.Home)
                {
                    foreach (var prison in world.Facilities.Snapshots)
                    {
                        if (!world.Captivity.HasVacancy(prison.Id)) continue;
                        var expected = world; string group = party.Id, member = party.Members[0], prisonId = prison.Id;
                        row.Add(new Button(() =>
                        {
                            if (!ReferenceEquals(host.World, expected)) { Refresh(host.World, visible); return; }
                            if (!expected.PatronEntrance.HasValue) { outcome.text = "먼저 본거지 입구를 지정하세요."; return; }
                            bool accepted = expected.TryAdmitTravelCaptive(group, member, prisonId, expected.PatronEntrance.Value, out var reason);
                            outcome.text = accepted ? member + " 포로를 감옥에 인계했습니다." : reason;
                            captiveRevision = -1; RefreshCaptives();
                        }) { name = "encounter-admit-" + group + "-" + prisonId, text = prisonId + "에 1명 인계" });
                    }
                }
                captives.Add(row);
            }
            capturedGoods.Clear(); world.Trade.CollectCapturedCargo(capturedGoods);
            foreach (var goods in capturedGoods)
                for (int i = 0; i < goods.Stock.StackCount; i++)
                {
                    var stack = goods.Stock.GetStack(i); string id = goods.Id, item = stack.Item; int count = stack.Count; var expected = world;
                    captives.Add(new Button(() =>
                    {
                        if (!ReferenceEquals(host.World, expected)) { Refresh(host.World, visible); return; }
                        outcome.text = expected.Trade.TryUnloadCapturedCargo(id, item, count, out var reason) ? "포획 화물을 입구에 내렸습니다." : reason;
                        captiveRevision = -1; RefreshCaptives();
                    }) { text = $"포획한 {item} {count}개 내리기" });
                }
        }
        private void RefreshSightings()
        {
            var knowledge = world.Information.Knowledge;
            double second = Math.Floor(knowledge.Now);
            if (sightingRevision == knowledge.PartyRevision && sightingSecond == second) return;
            sightingRevision = knowledge.PartyRevision; sightingSecond = second; sightingText.Clear();
            var known = knowledge.KnownParties;
            if (known.Count == 0) { sightings.text = "아직 관측한 이동 부대가 없습니다."; return; }
            int shown = Math.Min(known.Count, 5);
            for (int i = known.Count - shown; i < known.Count; i++)
            {
                var party = known[i];
                if (sightingText.Length > 0) sightingText.Append('\n');
                sightingText.Append(party.Label).Append(" · (").Append(party.Cell.Q).Append(", ").Append(party.Cell.R).Append(") · ")
                    .Append(Math.Max(0, Math.Floor(knowledge.Now - party.ObservedAt))).Append("초 전");
                if (party.ExpiresAt <= knowledge.Now) sightingText.Append(" · 지난 위치");
            }
            if (known.Count > shown) sightingText.Append("\n외 ").Append(known.Count - shown).Append("개 부대의 지난 관측");
            sightings.text = sightingText.ToString();
        }

        private void Rebuild()
        {
            rows.Clear();
            var sessions = director.Sessions;
            if (sessions.Count == 0) rows.Add(Text("현재 보이는 조우가 없습니다."));
            foreach (var encounter in sessions)
            {
                var row = new VisualElement(); row.AddToClassList("information-options");
                row.Add(Text($"{encounter.Decider} · {encounter.Other} / 칸 ({encounter.Cell.Q}, {encounter.Cell.R}) / {Phase(encounter.Phase)}"));
                if (!string.IsNullOrEmpty(encounter.Summary)) row.Add(Text(encounter.Summary));
                if (!string.IsNullOrEmpty(encounter.Problem)) row.Add(Text(encounter.Problem));
                var commands = new VisualElement(); commands.AddToClassList("campaign-choices");
                var expectedWorld = world; var expectedDirector = director; string id = encounter.Id;
                if (encounter.CanChoose)
                    foreach (var choice in encounter.Choices)
                    {
                        string choiceId = choice.Id;
                        var button = new Button(() => Execute(expectedWorld, expectedDirector, id, choiceId)) { name = "encounter-choice-" + id + "-" + choiceId, text = choice.Label };
                        button.AddToClassList("campaign-primary"); commands.Add(button);
                    }
                if (encounter.Phase == EncounterPhase.Running)
                {
                    if (!string.IsNullOrEmpty(encounter.OperationId) && world.Battlefields.TryRead(encounter.OperationId, out _))
                    {
                        string operation = encounter.OperationId;
                        var visit = new Button(() =>
                        {
                            if (ReferenceEquals(host.World, expectedWorld)) enterBattle(id, operation);
                        }) { name = "encounter-enter-" + id, text = "전장 보기" };
                        visit.AddToClassList("campaign-primary"); commands.Add(visit);
                    }
                    var cancel = new Button(() => Execute(expectedWorld, expectedDirector, id, null)) { text = "중단 요청" };
                    cancel.AddToClassList("campaign-retreat"); commands.Add(cancel);
                }
                row.Add(commands); rows.Add(row);
            }
        }

        private void Execute(GridWorld expectedWorld, EncounterDirector expectedDirector, string id, string choice)
        {
            if (disposed || commanding) return;
            if (!ReferenceEquals(host.World, expectedWorld) || !ReferenceEquals(world, expectedWorld) ||
                !ReferenceEquals(director, expectedDirector))
            {
                Refresh(host.World, visible);
                outcome.text = "월드가 변경되었습니다. 현재 조우를 다시 선택하세요.";
                return;
            }
            commanding = true; panel.SetEnabled(false);
            try
            {
                string reason;
                bool success = choice == null ? director.TryCancel(id, out reason) : director.TryChoose(id, choice, out reason);
                outcome.text = success ? choice == null ? "중단 요청을 전달했습니다." : "선택 결과를 반영했습니다." : reason;
            }
            finally
            {
                commanding = false; panel.SetEnabled(true);
                Refresh(host.World, visible);
            }
        }

        private void FoldChanged(ChangeEvent<bool> evt) => Refresh(host.World, visible);
        private static Label Text(string text)
        {
            var label = new Label(text) { enableRichText = false };
            label.AddToClassList("information-text"); return label;
        }
        private static string Phase(EncounterPhase phase) => phase switch
        {
            EncounterPhase.Choosing => "선택 대기",
            EncounterPhase.Running => "진행 중",
            EncounterPhase.Completing => "결과 반영 중",
            EncounterPhase.Complete => "완료",
            _ => phase.ToString()
        };

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            panel.UnregisterValueChangedCallback(FoldChanged);
            panel.RemoveFromHierarchy(); rows.Clear();
            world = null; director = null;
        }
    }
}
