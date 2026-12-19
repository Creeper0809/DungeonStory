using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class LocalMapHud : IDisposable
    {
        private readonly GridWorldBehaviour host;
        private readonly Func<bool> otherModal;
        private readonly Action stopFollowing;
        private readonly VisualElement colony, alerts, strip;
        private readonly LocalMapTerrain terrain = new();
        private readonly LocalMapMarkers markers = new();
        private readonly InputAction toggle = new("Local map", InputActionType.Button, "<Keyboard>/m");
        private readonly VisualElement mini = new() { name="local-map-mini", pickingMode=PickingMode.Ignore };
        private readonly VisualElement frame = new() { name="mini-frame", pickingMode=PickingMode.Ignore };
        private readonly VisualElement zoom = new() { name="mini-zoom", pickingMode=PickingMode.Ignore };
        private readonly VisualElement layer = new() { name="local-map-layer", focusable=true };
        private readonly Label raid;
        private readonly Label hit = new() { name="local-map-hit" };
        private readonly Label status = new() { name="local-map-status" };
        private readonly Label locator = new() { name="local-map-location", pickingMode=PickingMode.Ignore };
        private readonly Label hint = new() { name="map-hint" };
        private VisualElement hintFor;
        private readonly Label help = new("휠로 확대·축소하고 드래그로 지도를 움직입니다.\n원하는 지점을 클릭하면 그곳으로 이동합니다.\n흰 테두리는 현재 화면, 검은 영역은 미탐험 지역입니다.")
            { name="map-help" };
        private readonly LocalMapCanvas viewport, chart;
        private readonly Button fold;
        private LocalMapGlyph hoveredMini;
        private bool folded, visible, refresh;
        private int consumedUntil = -1, lastEnemies = int.MinValue;
        private string lastHit;
        private float nextRefresh;

        internal bool IsOpen { get; private set; }
        internal bool BlocksPointer => IsOpen || Time.frameCount <= consumedUntil;
        private bool Available => host.World != null && host.HomePresentationVisible && !host.GameplayBlocked
            && colony.parent.ClassListContains("play-hud") && !otherModal();

        internal LocalMapHud(GridWorldBehaviour host, VisualElement root, Func<bool> otherModal, Action stopFollowing)
        {
            this.host = host;
            this.otherModal = otherModal;
            this.stopFollowing = stopFollowing;
            colony = root.Q("colony-hud");
            alerts = colony.Q("hud-alerts");
            alerts.style.width = 226;
            raid = alerts.Q<Label>("colony-alert");
            strip = colony.Q("colonist-strip");
            strip.style.right = 248;
            viewport = new LocalMapCanvas(markers);
            chart = new LocalMapCanvas(markers,Travel,SetLocator);
            mini.Add(frame);
            frame.Add(viewport);
            AddMiniButton(frame,"local-map-open","map-open","거점 지도  [M]",Open);
            fold = AddMiniButton(frame,"mini-fold","mini-fold","미니맵 접기",Fold);
            frame.Add(zoom);
            AddMiniButton(zoom,"mini-out","mini-minus","미니맵 축소",() => viewport.Zoom(1/1.35f));
            AddMiniButton(zoom,"mini-in","mini-plus","미니맵 확대",() => viewport.Zoom(1.35f));
            mini.Add(hit);
            HudIcons.Decorate(hit,"hit",16);
            HudIcons.Decorate(raid,"raid",16);
            hit.style.display = DisplayStyle.None;
            mini.RegisterCallback<GeometryChangedEvent>(e =>
            {
                if (e.newRect.height > 0) alerts.style.top = e.newRect.yMax + 5;
            });
            mini.style.display = DisplayStyle.None;
            colony.Add(mini);

            var top = Row(layer);
            var core = new LocalMapGlyph("core")
                { name="chart-core", pickingMode=PickingMode.Position, tooltip="던전석 · 항상 표시" };
            top.Add(core);
            BindHint(core);
            top.Add(new Label("거점 지도") { name="local-map-title" });
            Filter(top,"population","주민",LocalPinKind.Resident,LocalMapLayer.People);
            Filter(top,"home","시설",LocalPinKind.Building,LocalMapLayer.Buildings);
            Filter(top,"leaf","자원",LocalPinKind.Resource,LocalMapLayer.Resources);
            Filter(top,"ore","광석",LocalPinKind.Ore,LocalMapLayer.Ores);
            Filter(top,"craft","작업",LocalPinKind.Work,LocalMapLayer.Work);
            Filter(top,"raid","위험",LocalPinKind.Invader,LocalMapLayer.Danger);
            top.Add(status);
            locator.enableRichText = hit.enableRichText = status.enableRichText = false;
            AddButton(top,"chart-help","help","지도 조작법",ToggleHelp);
            AddButton(top,"chart-out","minus","축소",() => chart.Zoom(1/1.4f));
            AddButton(top,"chart-in","plus","확대",() => chart.Zoom(1.4f));
            AddButton(top,"chart-fit","fit","전체 보기",chart.Fit);
            AddButton(top,"chart-close","close","닫기  [Esc]",Close);
            layer.Add(chart);
            layer.Add(locator);
            layer.Add(help);
            help.pickingMode = PickingMode.Ignore;
            help.style.display = DisplayStyle.None;
            hint.pickingMode = PickingMode.Ignore;
            hint.style.display = DisplayStyle.None;
            SetLocator(null);
            layer.style.display = DisplayStyle.None;
            colony.parent.Add(layer);
            toggle.Enable();
        }

        private static VisualElement Row(VisualElement parent)
        {
            var row = new VisualElement();
            row.AddToClassList("local-map-row");
            parent.Add(row);
            return row;
        }

        private Button AddButton(VisualElement parent, string id, string icon, string title, Action action)
        {
            var button = new Button(action) { name=id, tooltip=title };
            button.Add(new LocalMapGlyph(icon));
            parent.Add(button);
            BindHint(button);
            return button;
        }

        private Button AddMiniButton(VisualElement parent, string id, string icon, string title, Action action)
        {
            var button = AddButton(parent,id,icon,title,action);
            var glyph = button.Q<LocalMapGlyph>();
            button.RegisterCallback<PointerEnterEvent>(_ => HoverMini(glyph));
            button.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                if (hoveredMini == glyph) HoverMini(null);
            });
            return button;
        }

        private void HoverMini(LocalMapGlyph glyph)
        {
            if (hoveredMini == glyph) return;
            hoveredMini?.SetHighlighted(false);
            hoveredMini = glyph;
            hoveredMini?.SetHighlighted(true);
        }

        private void BindHint(VisualElement target)
        {
            target.RegisterCallback<PointerEnterEvent>(_ => ShowHint(target));
            target.RegisterCallback<PointerLeaveEvent>(_ => HideHint(target));
            target.RegisterCallback<FocusInEvent>(_ => ShowHint(target));
            target.RegisterCallback<FocusOutEvent>(_ => HideHint(target));
        }

        private void ShowHint(VisualElement target)
        {
            if (target.panel == null || !visible) return;
            var owner = IsOpen ? layer : mini;
            if (hint.parent != owner) owner.Add(hint);
            hintFor = target;
            // Keep the tooltip beside the controls, clear of both zoom icons and the alerts below.
            var anchor = owner == mini && folded ? frame : target.parent == zoom ? zoom : target;
            var rect = owner.WorldToLocal(anchor.worldBound);
            hint.text = target.tooltip;
            hint.style.top = owner == mini ? rect.yMin + (folded ? 4 : 1) : rect.yMax + 5;
            if (rect.center.x > owner.layout.width*.5f)
            {
                hint.style.left = StyleKeyword.Auto;
                hint.style.right = owner == mini ? owner.layout.width - rect.xMin + 4 : Mathf.Max(3,owner.layout.width-rect.xMax);
            }
            else
            {
                hint.style.right = StyleKeyword.Auto;
                hint.style.left = owner == mini ? rect.xMax + 4 : rect.xMin;
            }
            hint.style.display = DisplayStyle.Flex;
        }

        private void HideHint(VisualElement target = null)
        {
            if (target != null && target != hintFor) return;
            hintFor = null;
            hint.style.display = DisplayStyle.None;
        }

        private void Filter(VisualElement parent, string icon, string title, LocalPinKind kind, LocalMapLayer category)
        {
            Color color = LocalMapPin.Tint(kind);
            bool enabled = true;
            Button button = null;
            button = AddButton(parent,"chart-"+category,icon,title+" 숨기기",() =>
            {
                enabled = !enabled;
                button.EnableInClassList("map-off",!enabled);
                button.tooltip = title + (enabled ? " 숨기기" : " 표시");
                if (hintFor == button) ShowHint(button);
                chart.SetLayer(category,enabled);
                SetLocator(null);
            });
            var stripe = new VisualElement { pickingMode=PickingMode.Ignore, style={backgroundColor=color} };
            stripe.AddToClassList("map-active");
            button.Add(stripe);
        }

        private void ToggleHelp()
        {
            HideHint();
            help.style.display = help.style.display.value==DisplayStyle.None ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void SetLocator(string text)
        {
            locator.text = text ?? string.Empty;
            locator.style.display = text == null ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private void Fold()
        {
            folded = !folded;
            frame.EnableInClassList("mini-folded",folded);
            var arrow = fold.Q<LocalMapGlyph>();
            arrow.SetIcon(folded ? "mini-expand" : "mini-fold", hoveredMini == arrow);
            fold.tooltip = folded ? "미니맵 펴기" : "미니맵 접기";
            HideHint();
            refresh = true;
        }

        private void Open()
        {
            if (IsOpen || !Available) return;
            HideHint();
            IsOpen = true;
            refresh = true;
            layer.BringToFront();
            layer.style.display = DisplayStyle.Flex;
            layer.Focus();
            chart.Fit();
            SetLocator(null);
        }

        private void Close()
        {
            HideHint();
            help.style.display = DisplayStyle.None;
            IsOpen = false;
            consumedUntil = Time.frameCount+1;
            layer.style.display = DisplayStyle.None;
            refresh = true;
        }

        private void Travel(Vector2 point)
        {
            if (!IsOpen || !Available) return;
            var camera = host.WorldCamera.transform;
            Vector3 dest = host.Coordinates.CellToWorld.MultiplyPoint3x4(point);
            dest.z = camera.position.z;
            stopFollowing();
            camera.position = dest;
            Close();
        }

        internal void ReadInput(bool escapePressed)
        {
            if (!Available)
            {
                if (IsOpen) Close();
                return;
            }
            if (IsOpen)
            {
                if (toggle.WasPressedThisFrame() || escapePressed) Close();
            }
            else if (toggle.WasPressedThisFrame())
            {
                var focus = colony.focusController?.focusedElement as VisualElement;
                if (focus is TextElement && !(focus is Button) || colony.parent.Q("upgrade-overlay") != null) return;
                Open();
            }
        }

        internal void Refresh(string coreId)
        {
            markers.Bind(host.World);
            bool show = Available;
            if (IsOpen && !show) Close();
            if (visible != show || refresh)
            {
                visible = show;
                if (!show || IsOpen) HoverMini(null);
                mini.style.display = show && !IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
                refresh = true;
            }
            if (!visible) { if (hintFor != null) HideHint(); refresh = false; return; }
            var world = host.World;
            bool update = refresh || markers.Dirty || Time.unscaledTime >= nextRefresh;
            if (update)
            {
                nextRefresh = Time.unscaledTime+.16f;
                refresh = false;
                markers.Refresh(host,coreId,IsOpen);
                if (IsOpen || !folded) terrain.Refresh(world);
                // Only confirmed enemy positions reveal a count. A raid can be known before a target is visible.
                int enemies = markers.VisibleInvaders;
                if (enemies == 0 && markers.RaidActive) enemies = -1;
                if (lastEnemies != enemies || lastHit != markers.HitText)
                {
                    lastEnemies = enemies;
                    lastHit = markers.HitText;
                    hit.style.display = lastHit == null ? DisplayStyle.None : DisplayStyle.Flex;
                    hit.text = lastHit == null ? string.Empty : "주민 피격   "+lastHit;
                    raid.style.display = enemies == 0 ? DisplayStyle.None : DisplayStyle.Flex;
                    raid.text = enemies == 0 ? string.Empty : enemies < 0 ? "침공 발생" : $"침공   침입자 {enemies}명 포착";
                    status.text = raid.text + (enemies != 0 && lastHit != null ? "      " : "") + hit.text;
                }
            }
            if (!IsOpen && folded) return;
            var cam = host.WorldCamera;
            var map = host.Coordinates;
            Vector2 center = map.CellToWorld.inverse.MultiplyPoint3x4(cam.transform.position);
            var extent = new Vector2(cam.orthographicSize * cam.aspect / map.CellWidth,cam.orthographicSize / map.CellHeight);
            var target = IsOpen ? chart : viewport;
            target.Refresh(terrain.Texture,world.Grid.Width,world.Grid.Height,new Rect(center-extent,2*extent),
                update || lastHit != null || markers.VisibleInvaders > 0);
        }

        public void Dispose()
        {
            toggle.Dispose();
            markers.Dispose();
            terrain.Dispose();
            mini.RemoveFromHierarchy();
            layer.RemoveFromHierarchy();
            alerts.style.width = StyleKeyword.Null;
            alerts.style.top = StyleKeyword.Null;
            strip.style.right = StyleKeyword.Null;
        }
    }
}
