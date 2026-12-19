using System;
using System.Collections.Generic;
using DungeonStory.World.CharacterOrders;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridCharacterOrderMenu : IDisposable
    {
        private readonly VisualElement root;
        private readonly VisualElement selection = new() { name = "directed-selection" };
        private readonly Label selectedName = new();
        private readonly Label selectionOrder = new();
        private readonly VisualElement menu = new() { name = "directed-menu", focusable = true };
        private readonly Label heading = new();
        private readonly Label menuOrder = new();
        private readonly ScrollView rows = new(ScrollViewMode.Vertical);
        private readonly Button cancelButton;
        private readonly Button draftButton;
        private readonly Button commandCancel;
        private readonly VisualElement commands;
        private readonly Action<OrderTarget> issue;
        private readonly Action cancel;
        private readonly Action toggleDraft;
        private string actor;
        private string caption;
        private DirectedOrderView? shownOrder;
        private bool shownDrafted;
        private bool hasShownState;
        private Vector2 anchor;
        private bool disposed;

        internal bool IsOpen { get; private set; }

        internal GridCharacterOrderMenu(VisualElement root, Action<OrderTarget> issue, Action cancel, Action toggleDraft)
        {
            this.root = root ?? throw new ArgumentNullException(nameof(root));
            this.issue = issue ?? throw new ArgumentNullException(nameof(issue));
            this.cancel = cancel ?? throw new ArgumentNullException(nameof(cancel));
            this.toggleDraft = toggleDraft ?? throw new ArgumentNullException(nameof(toggleDraft));
            var sheet = Resources.Load<StyleSheet>("CharacterOrderMenu");
            if (sheet == null) throw new InvalidOperationException("CharacterOrderMenu 스타일시트를 찾을 수 없습니다.");
            selection.styleSheets.Add(sheet);
            menu.styleSheets.Add(sheet);
            selection.AddToClassList("directed-selection");
            selection.AddToClassList("directed-hidden");
            selectedName.AddToClassList("directed-title");
            selectedName.AddToClassList("character-name-resident");
            heading.AddToClassList("character-name-resident");
            selectionOrder.AddToClassList("directed-text");
            selection.Add(selectedName);
            selection.Add(selectionOrder);
            commands = root.Q("resident-command-buttons");
            draftButton = GridCommandTiles.Create("directed-draft", "징집", GridCommandTiles.Symbol.Draft, ToggleDraft);
            draftButton.tooltip = "징집하거나 자율 행동으로 복귀합니다. 징집 후 이동·공격 대상을 우클릭하세요.";
            commandCancel = GridCommandTiles.Create("directed-command-cancel", "지시 취소", GridCommandTiles.Symbol.Cancel, Cancel);
            commandCancel.tooltip = "현재 주민 지시를 취소합니다. 제작 주문은 유지됩니다.";
            commands.Add(draftButton); commands.Add(commandCancel);
            menu.AddToClassList("directed-menu");
            menu.AddToClassList("directed-hidden");
            heading.AddToClassList("directed-title");
            menuOrder.AddToClassList("directed-text");
            rows.AddToClassList("directed-rows");
            rows.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            cancelButton = new Button(Cancel) { name = "directed-cancel", text = "현재 지시 취소" };
            cancelButton.AddToClassList("directed-action");
            cancelButton.AddToClassList("directed-cancel");
            HudIcons.Apply(cancelButton, "cancel", true, 16);
            menu.Add(heading);
            menu.Add(rows);
            menu.Add(menuOrder);
            menu.Add(cancelButton);
            var inspector = root.Q("character-orders");
            selection.EnableInClassList("directed-embedded", inspector != null);
            (inspector ?? root).Add(selection);
            root.Add(menu);
            root.RegisterCallback<PointerDownEvent>(OnPointerDown, TrickleDown.TrickleDown);
            root.RegisterCallback<KeyDownEvent>(OnKeyDown, TrickleDown.TrickleDown);
            root.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            menu.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            UpdateOrder(null);
        }

        internal void SetSelection(string actor, string caption)
        {
            if (disposed) return;
            if (!string.Equals(this.actor, actor, StringComparison.Ordinal))
            {
                Hide();
                UpdateOrder(null);
            }
            this.actor = actor;
            this.caption = caption;
            selectedName.text = caption ?? actor ?? "";
            selection.EnableInClassList("directed-hidden", string.IsNullOrEmpty(actor));
            commands.style.display = string.IsNullOrEmpty(actor) ? DisplayStyle.None : DisplayStyle.Flex;
            if (string.IsNullOrEmpty(actor)) Hide();
        }

        internal void Show(Vector2 panelPoint, IReadOnlyList<CharacterOrderOffer> offers, DirectedOrderView? order, bool drafted = false)
        {
            if (disposed) throw new ObjectDisposedException(nameof(GridCharacterOrderMenu));
            if (string.IsNullOrEmpty(actor)) return;
            anchor = root.WorldToLocal(panelPoint);
            heading.text = (caption ?? actor) + " · 작업 지시";
            rows.Clear();
            if (offers != null)
                for (var i = 0; i < offers.Count; i++)
                {
                    var offer = offers[i];
                    var button = new Button(() => Issue(offer.Target))
                    {
                        name = "directed-order-" + i,
                        text = offer.Label,
                        tooltip = offer.Reason
                    };
                    button.AddToClassList("directed-action");
                    var target = offer.Target;
                    string icon = target.Source switch
                    {
                        "tactics" when target.Detail == "attack" => "attack",
                        "tactics" when target.Detail == "retreat" => "back",
                        "tactics" when target.Detail == "move" => "move",
                        "ground" => "haul",
                        "production" or "cooking" => "craft",
                        "equip" => "equipment",
                        _ => null
                    };
                    if (icon != null) HudIcons.Apply(button, icon, true, 16);
                    button.SetEnabled(offer.Allowed);
                    rows.Add(button);
                    if (!offer.Allowed && !string.IsNullOrEmpty(offer.Reason))
                    {
                        var reason = new Label(offer.Reason);
                        reason.AddToClassList("directed-reason");
                        rows.Add(reason);
                    }
                }
            if (offers == null || offers.Count == 0)
            {
                var empty = new Label("이 대상에 지시할 작업이 없습니다.");
                empty.AddToClassList("directed-text");
                rows.Add(empty);
            }
            UpdateOrder(order, drafted);
            IsOpen = true;
            menu.RemoveFromClassList("directed-hidden");
            menu.BringToFront();
            Clamp();
            menu.Focus();
        }

        internal void Hide()
        {
            IsOpen = false;
            menu.AddToClassList("directed-hidden");
        }

        internal bool Contains(Vector2 panelPoint)
        {
            return !disposed && ((IsOpen && menu.worldBound.Contains(panelPoint)) ||
                (!string.IsNullOrEmpty(actor) && selection.worldBound.Contains(panelPoint)));
        }

        internal void UpdateOrder(DirectedOrderView? order, bool drafted = false)
        {
            if (disposed) return;
            if (hasShownState && shownDrafted == drafted && shownOrder.HasValue == order.HasValue &&
                (!order.HasValue || SameOrder(shownOrder.Value, order.Value))) return;
            hasShownState = true;
            shownOrder = order;
            shownDrafted = drafted;
            var text = drafted ? "징집 중 · 명령 대기" : "자율 행동 중";
            if (order.HasValue)
            {
                var value = order.Value;
                text = (drafted ? "징집 중\n" : "") + value.Label + " · " + StateLabel(value.State);
                if (!string.IsNullOrEmpty(value.Reason)) text += "\n" + value.Reason;
            }
            selectionOrder.text = text;
            selectionOrder.style.display = drafted || order.HasValue ? DisplayStyle.Flex : DisplayStyle.None;
            menuOrder.text = drafted || order.HasValue ? text : "현재 지시 없음";
            GridCommandTiles.SetLabel(draftButton, drafted ? "징집 해제" : "징집");
            draftButton.EnableInClassList("command-active", drafted);
            draftButton.EnableInClassList("directed-drafted", drafted);
            cancelButton.EnableInClassList("directed-hidden", !order.HasValue);
            cancelButton.SetEnabled(order.HasValue && order.Value.CanCancel);
            commandCancel.style.display = order.HasValue ? DisplayStyle.Flex : DisplayStyle.None;
            commandCancel.SetEnabled(order.HasValue && order.Value.CanCancel);
        }

        private void ToggleDraft()
        {
            Hide();
            toggleDraft();
        }

        private void Issue(OrderTarget target)
        {
            Hide();
            issue(target);
        }

        private void Cancel()
        {
            Hide();
            cancel();
        }

        private void OnPointerDown(PointerDownEvent evt)
        {
            if (IsOpen && !menu.worldBound.Contains((Vector2)evt.position)) Hide();
        }

        private void OnKeyDown(KeyDownEvent evt)
        {
            if (evt.keyCode == KeyCode.Escape) Hide();
        }

        private void OnGeometryChanged(GeometryChangedEvent evt) => Clamp();

        private void Clamp()
        {
            if (!IsOpen) return;
            var bounds = root.contentRect;
            var width = menu.layout.width;
            var height = menu.layout.height;
            if (float.IsNaN(width) || float.IsNaN(height)) return;
            menu.style.left = Mathf.Clamp(anchor.x, bounds.xMin, Mathf.Max(bounds.xMin, bounds.xMax - width));
            menu.style.top = Mathf.Clamp(anchor.y, bounds.yMin, Mathf.Max(bounds.yMin, bounds.yMax - height));
        }

        private static bool SameOrder(DirectedOrderView a, DirectedOrderView b) =>
            a.Id == b.Id && a.Actor == b.Actor && a.Label == b.Label && a.Reason == b.Reason && a.State == b.State && a.CanCancel == b.CanCancel;

        private static string StateLabel(DirectedOrderState state)
        {
            switch (state)
            {
                case DirectedOrderState.Pending: return "대기";
                case DirectedOrderState.Active: return "진행 중";
                case DirectedOrderState.Suspended: return "일시 중단";
                case DirectedOrderState.Failed: return "실패";
                default: return state.ToString();
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            root.UnregisterCallback<PointerDownEvent>(OnPointerDown, TrickleDown.TrickleDown);
            root.UnregisterCallback<KeyDownEvent>(OnKeyDown, TrickleDown.TrickleDown);
            root.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            menu.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            selection.RemoveFromHierarchy();
            commands.Clear();
            menu.RemoveFromHierarchy();
            IsOpen = false;
        }
    }
}
