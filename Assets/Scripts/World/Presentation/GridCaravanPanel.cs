using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Trade;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridCaravanPanel
    {
        private readonly VisualElement toolbar, progressFill;
        private readonly Foldout panel;
        private readonly DropdownField caravan, visit, offer, source;
        private readonly IntegerField units;
        private readonly Button arrive, depart, order, minus, plus;
        private readonly Label state, stock, result, hint, balance, price, total, progress;
        private readonly Func<string, string> itemName;
        private readonly Dictionary<string, CaravanDefinition> definitions = new();
        private readonly Dictionary<string, string> sourceNames = new();
        private readonly Dictionary<string, string> offerNames = new();
        private readonly List<CaravanVisitView> visits = new();
        private readonly Dictionary<string, string> visitNames = new();
        private readonly Dictionary<string, int> labelCounts = new(StringComparer.Ordinal);
        private GridWorld world;
        private IReadOnlyList<CaravanOffer> shownOffers;
        private (long construction, long facilities)? sourceLayout;
        private float nextRefresh;
        private string selectedVisitId;
        private int maxOrder;

        internal GridCaravanPanel(VisualElement toolbar, Func<string, string> itemName)
        {
            this.toolbar = toolbar;
            this.itemName = itemName;
            panel = toolbar.Q<Foldout>("trade-panel");
            caravan = panel.Q<DropdownField>("trade-caravan");
            visit = new DropdownField { name = "trade-visit", tooltip = "거래할 방문 상단 선택" };
            visit.AddToClassList("trade-select");
            panel.Q<VisualElement>(className: "trade-visit").Insert(0, visit);
            offer = panel.Q<DropdownField>("trade-offer");
            source = panel.Q<DropdownField>("trade-source");
            units = panel.Q<IntegerField>("trade-units");
            arrive = panel.Q<Button>("trade-arrive");
            depart = panel.Q<Button>("trade-depart");
            order = panel.Q<Button>("trade-order");
            minus = panel.Q<Button>("trade-quantity-minus");
            plus = panel.Q<Button>("trade-quantity-plus");
            HudIcons.Apply(panel.Q<Button>("trade-close"), "close", false, 16);
            HudIcons.Apply(arrive, "wagon", true, 16);
            HudIcons.Apply(depart, "back", true, 16);
            HudIcons.Apply(order, "trade", true, 16);
            HudIcons.Apply(minus, "minus", false, 14);
            HudIcons.Apply(plus, "plus", false, 14);
            minus.tooltip = "수량 줄이기";
            plus.tooltip = "수량 늘리기";
            state = panel.Q<Label>("trade-state");
            stock = panel.Q<Label>("trade-stock");
            result = panel.Q<Label>("trade-result");
            hint = panel.Q<Label>("trade-hint");
            balance = panel.Q<Label>("trade-balance");
            price = panel.Q<Label>("trade-price");
            total = panel.Q<Label>("trade-total");
            progress = panel.Q<Label>("trade-progress-text");
            progressFill = panel.Q("trade-progress-fill");
            caravan.formatListItemCallback = caravan.formatSelectedValueCallback = CaravanLabel;
            visit.formatListItemCallback = visit.formatSelectedValueCallback = VisitLabel;
            source.formatListItemCallback = source.formatSelectedValueCallback = SourceLabel;
            offer.formatListItemCallback = offer.formatSelectedValueCallback = OfferLabel;
            caravan.RegisterValueChangedCallback(SelectionChanged);
            visit.RegisterValueChangedCallback(VisitChanged);
            source.RegisterValueChangedCallback(SelectionChanged);
            offer.RegisterValueChangedCallback(SelectionChanged);
            units.RegisterValueChangedCallback(QuantityChanged);
            panel.RegisterValueChangedCallback(PanelChanged);
            panel.RegisterCallback<NavigationCancelEvent>(CloseOnCancel);
            toolbar.RegisterCallback<GeometryChangedEvent>(Resize);
            SetOpen(panel.value);
        }

        internal bool IsOpen => panel.value;

        internal void Unbind()
        {
            panel.UnregisterValueChangedCallback(PanelChanged);
            panel.UnregisterCallback<NavigationCancelEvent>(CloseOnCancel);
            toolbar.UnregisterCallback<GeometryChangedEvent>(Resize);
            units.UnregisterValueChangedCallback(QuantityChanged);
            caravan.UnregisterValueChangedCallback(SelectionChanged);
            visit.UnregisterValueChangedCallback(VisitChanged);
            offer.UnregisterValueChangedCallback(SelectionChanged);
            source.UnregisterValueChangedCallback(SelectionChanged);
            caravan.formatListItemCallback = caravan.formatSelectedValueCallback = null;
            visit.formatListItemCallback = visit.formatSelectedValueCallback = null;
            visit.RemoveFromHierarchy();
            source.formatListItemCallback = source.formatSelectedValueCallback = null;
            offer.formatListItemCallback = offer.formatSelectedValueCallback = null;
            SetOpen(false);
        }

        private void Resize(GeometryChangedEvent evt) =>
            toolbar.EnableInClassList("trade-narrow", evt.newRect.width < 760);
        private void PanelChanged(ChangeEvent<bool> evt)
        {
            if (evt.target == panel) SetOpen(evt.newValue);
        }
        private void CloseOnCancel(NavigationCancelEvent evt)
        {
            if (!panel.value) return;
            ClosePanel();
            evt.StopPropagation();
        }
        private void ClosePanel()
        {
            panel.value = false;
            panel.Q<Toggle>()?.Focus();
        }
        private void SetOpen(bool open)
        {
            toolbar.EnableInClassList("trade-active", open);
            if (open) nextRefresh = 0;
        }
        private string OfferLabel(string key) =>
            key != null && offerNames.TryGetValue(key, out var name) ? name : "품목 선택";
        private string SourceLabel(string id) =>
            id != null && sourceNames.TryGetValue(id, out var name) ? name : "창고 선택";
        private string CaravanLabel(string id) =>
            id != null && definitions.TryGetValue(id, out var entry) ? entry.Label : "상단 선택";
        private string VisitLabel(string id) =>
            id != null && visitNames.TryGetValue(id, out var label) ? label : "방문 상단 선택";
        private void VisitChanged(ChangeEvent<string> change)
        {
            selectedVisitId = change.newValue;
            result.text = "";
            if (world != null) Refresh(world, true);
        }
        private void QuantityChanged(ChangeEvent<int> change)
        {
            if (world != null) Refresh(world, true);
        }
        private void SelectionChanged(ChangeEvent<string> change)
        {
            result.text = "";
            if (world != null) Refresh(world, true);
        }

        internal void Refresh(GridWorld current, bool immediate = false)
        {
            if (!panel.value) return;
            if (world != current)
            {
                world = current;
                sourceLayout = null;
                selectedVisitId = null;
                definitions.Clear();
                foreach (var entry in current.Trade.Definitions) definitions.Add(entry.Id, entry);
                GridSandboxTools.SetChoices(caravan, current.Trade.Definitions.Select(d => d.Id).ToList());
                result.text = "";
                immediate = true;
            }
            if (!immediate && Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + .25f;

            var market = world.Trade;
            visits.Clear();
            market.CollectVisits(visits);
            for (int i = visits.Count - 1; i >= 0; i--)
                if (!visits[i].IsVisiting && !visits[i].HasJourney) visits.RemoveAt(i);
            visitNames.Clear();
            labelCounts.Clear();
            foreach (var entry in visits)
                labelCounts[entry.Label] = labelCounts.TryGetValue(entry.Label, out int count) ? count + 1 : 1;
            foreach (var entry in visits)
            {
                visitNames.Add(entry.Id, labelCounts[entry.Label] > 1 ? $"{entry.Label} {entry.Number}" : entry.Label);
            }
            if (selectedVisitId == null || !visitNames.ContainsKey(selectedVisitId))
                selectedVisitId = visits.Count == 0 ? null : visits[0].Id;
            GridSandboxTools.SetChoices(visit, visits.Select(entry => entry.Id).ToList());
            visit.SetValueWithoutNotify(selectedVisitId);
            visit.style.display = visits.Count == 0 ? DisplayStyle.None : DisplayStyle.Flex;
            bool hasVisit = market.TryReadVisit(selectedVisitId, out var selectedVisit);
            bool visiting = hasVisit && selectedVisit.IsVisiting;
            bool travelling = hasVisit && selectedVisit.HasJourney;
            var journey = travelling ? selectedVisit.Journey : default;
            var selected = caravan.value != null && definitions.TryGetValue(caravan.value, out var definition) ? definition : null;
            var offers = hasVisit ? selectedVisit.Offers : selected?.Offers;
            if (!ReferenceEquals(shownOffers, offers))
            {
                shownOffers = offers;
                offerNames.Clear();
                var keys = new List<string>();
                if (offers != null)
                    foreach (var entry in offers)
                    {
                        // The same item can be offered in both directions, and display names may coincide.
                        string key = $"{entry.Direction}/{entry.Item}";
                        keys.Add(key);
                        offerNames.Add(key, (entry.Direction == TradeDirection.Sell ? "납품 · " : "매입 · ") + itemName(entry.Item));
                    }
                GridSandboxTools.SetChoices(offer, keys);
            }
            caravan.SetEnabled(true);
            arrive.SetEnabled(!world.Defense.RaidInProgress && selected != null);
            depart.SetEnabled(hasVisit);
            panel.EnableInClassList("is-visiting", visiting);
            state.text = visiting ? "체류 중" : travelling ? journey.Phase == Trade.CaravanJourneyPhase.Captured ? "포로로 억류 중" : journey.Phase == Trade.CaravanJourneyPhase.Returning ? "출발지로 귀환 중" : "본거지로 이동 중" : "방문 상단 없음";
            if (travelling && !string.IsNullOrEmpty(journey.Problem)) result.text = journey.Problem;
            balance.text = $"{market.Balance:N0} G";
            bool hasOffer = TryOffer(out var q);
            bool selling = hasOffer && q.Direction == TradeDirection.Sell;
            panel.EnableInClassList("trade-buy", !selling);
            source.style.display = selling ? DisplayStyle.Flex : DisplayStyle.None;
            var available = !hasOffer ? 0 : hasVisit ? market.Available(selectedVisitId, q.Item, q.Direction) : q.Units;
            string counts = visiting ? $"추가 계약 가능 {available}개" : $"방문당 거래량 {available}개";
            int done = 0, booked = 0;
            if (selling)
            {
                var supplies = world.Construction.SupplySnapshots;
                var layout = (world.Construction.LayoutRevision, world.Facilities.LayoutRevision);
                if (sourceLayout != layout)
                {
                    sourceNames.Clear();
                    foreach (var warehouse in supplies) sourceNames[warehouse.Id] = $"창고 {warehouse.Cell}";
                    GridSandboxTools.SetChoices(source, supplies.Select(s => s.Id).ToList());
                    sourceLayout = layout;
                }
                if (source.index >= 0 && source.index < supplies.Count)
                {
                    var inventory = supplies[source.index].Inventory;
                    int free = inventory.Available(q.Item);
                    counts += $"   ·   보유 {inventory.Count(q.Item)}개 / 출고 가능 {free}개";
                }
                else counts += "   ·   출고 창고 없음";
                if (hasVisit) { booked = q.Units - available; done = booked - market.Pending(selectedVisitId, q.Item); }
            }
            int amount = units.value;
            var currentQuote = hasVisit && hasOffer ? market.ReadOrderQuote(selectedVisitId, q.Item, q.Direction, source.value, amount) : default;
            maxOrder = currentQuote.MaximumUnits;
            price.text = hasOffer ? $"{q.UnitPrice:N0} G" : "—";
            total.text = hasOffer && amount > 0 ? $"{(long)q.UnitPrice * amount:N0} G" : "—";
            stock.text = hasOffer ? counts : "등록된 거래 품목이 없습니다.";
            progress.parent.style.display = booked > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            progress.text = booked > 0 ? $"인계 {done} / {booked}개" : "";
            progressFill.style.width = Length.Percent(booked == 0 ? 0 : 100f * done / booked);
            order.text = selling ? "납품 의뢰" : "매입";
            order.SetEnabled(visiting && currentQuote.CanOrder);
            minus.SetEnabled(visiting && amount > 1);
            plus.SetEnabled(visiting && amount < maxOrder);
            hint.text = !visiting ? travelling ? "" : world.Defense.RaidInProgress ? "습격이 끝나면 상단을 부를 수 있습니다." : "입구를 지정해 상단을 부르세요." :
                !hasOffer ? "" : !currentQuote.CanOrder ? currentQuote.Reason :
                selling ? "물품 인계 시 정산" : "상단 입구에 물품 도착";
        }

        private bool TryOffer(out CaravanOffer selected)
        {
            int index = offer.index;
            if (shownOffers != null && index >= 0 && index < shownOffers.Count)
            {
                selected = shownOffers[index];
                return true;
            }
            selected = default;
            return false;
        }

        internal void Choose(GridWorld current, string command, ref string mode)
        {
            if (!panel.value) return;
            Refresh(current, true);
            if (command == "trade-close")
            {
                ClosePanel();
                if (mode == "trade-arrive") mode = "select";
                return;
            }
            if (command == "trade-quantity-minus" || command == "trade-quantity-plus")
            {
                if (command == "trade-quantity-plus" && units.value < maxOrder) units.value = Math.Max(1, units.value + 1);
                if (command == "trade-quantity-minus" && units.value > 1) units.value--;
                return;
            }
            if (command == "trade-arrive")
            {
                mode = command;
                result.text = "상단이 머물 입구를 선택하세요.";
                return;
            }
            mode = "select";
            if (command == "trade-depart")
                result.text = current.Trade.TryDepart(selectedVisitId, out string reason) ? "" : reason;
            else if (command == "trade-order" && TryOffer(out var quote))
            {
                int count = units.value;
                if (quote.Direction == TradeDirection.Buy)
                    result.text = current.Trade.TryBuy(selectedVisitId, quote.Item, count, out string buyReason) ? "" : buyReason;
                else
                    result.text = current.Trade.TrySell(selectedVisitId, quote.Item, count, source.value, out string sellReason) ? "" : sellReason;
            }
            Refresh(current, true);
        }

        internal void Arrive(GridWorld current, CellCoord cell)
        {
            if (!panel.value) return;
            Refresh(current, true);
            bool requested = current.Trade.TryRequestVisit(caravan.value, cell, out string visitId, out string reason);
            if (requested) selectedVisitId = visitId;
            result.text = requested ? "" : reason;
            Refresh(current, true);
        }
    }
}
