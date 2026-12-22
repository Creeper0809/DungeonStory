using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using DungeonStory.World.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static void LocalMapGesture(VisualElement target, Vector2 start, Vector2 end, int button=0)
        {
            using(var down=PointerDownEvent.GetPooled(new Event {type=EventType.MouseDown, button=button, mousePosition=start}))
            { down.target=target; target.SendEvent(down); }
            if (start!=end)
            {
                using var move=PointerMoveEvent.GetPooled(new Event {type=EventType.MouseDrag, button=button, mousePosition=end});
                move.target=target;
                target.SendEvent(move);
            }
            using var up=PointerUpEvent.GetPooled(new Event {type=EventType.MouseUp, button=button, mousePosition=end});
            up.target=target;
            target.SendEvent(up);
        }

        private static void CheckOrderOverlayBounds(VisualElement root,VisualElement overlay,Vector2 at)
        {
            Assert.That(overlay.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex),overlay.name);
            var box=overlay.worldBound;
            Assert.That(box.width,Is.GreaterThan(0),overlay.name);
            Assert.That(box.height,Is.GreaterThan(0),overlay.name);
            Assert.That(box.xMin,Is.GreaterThanOrEqualTo(root.worldBound.xMin-1),overlay.name);
            Assert.That(box.yMin,Is.GreaterThanOrEqualTo(root.worldBound.yMin-1),overlay.name);
            Assert.That(box.xMax,Is.LessThanOrEqualTo(root.worldBound.xMax+1),overlay.name);
            Assert.That(box.yMax,Is.LessThanOrEqualTo(root.worldBound.yMax+1),overlay.name);
            Assert.That(Vector2.Distance(at,new Vector2(Mathf.Clamp(at.x,box.xMin,box.xMax),
                Mathf.Clamp(at.y,box.yMin,box.yMax))),Is.LessThan(80),"Overlay near pointer: "+overlay.name);
        }

        private static IEnumerable OpenOrderFilters(VisualElement root,string command)
        {
            var tile=root.Q<Button>("orders-"+command);
            var funnel=tile.Q<Image>(className:"order-filter-badge");
            var at=funnel.worldBound.center;
            var picked=root.panel.Pick(at);
            Assert.That(picked,Is.SameAs(funnel),"Clickable filter on "+command);
            LocalMapGesture(picked,at,at);
            foreach(var f in DemoRunFrames(5)) yield return f;
            Assert.That(tile.ClassListContains("command-active"),Is.True,"Funnel selects "+command);
            CheckOrderOverlayBounds(root,root.Q("orders-filters"),at);
        }

        private static IEnumerable CloseOrderFilters(VisualElement root,bool outside=false)
        {
            if (outside)
            {
                var point=root.worldBound.center;
                var popup=root.Q("orders-filters").worldBound;
                if (popup.Contains(point)) point.x=root.worldBound.xMin+root.worldBound.width*.25f;
                Assert.That(popup.Contains(point),Is.False);
                LocalMapGesture(root.panel.Pick(point)??root,point,point);
            }
            else
            {
                var close=root.Q<Button>("orders-filters-close");
                var point=close.worldBound.center;
                Assert.That(root.panel.Pick(point),Is.SameAs(close));
                LocalMapGesture(close,point,point);
            }
            foreach(var f in DemoRunFrames(3)) yield return f;
            Assert.That(root.Q("orders-filters").resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
        }

        // Verify the rendered image, since changing the selected UV alone can leave the old pixels on screen.
        private static void CheckFunnelPixels(VisualElement root,Image badge,Color32 expected,string state)
        {
            var rect=badge.worldBound;
            var bounds=root.worldBound;
            int width=frameScene.width, height=frameScene.height;
            int x0=Mathf.RoundToInt((rect.xMin-bounds.xMin)*width/bounds.width);
            int y0=Mathf.RoundToInt((bounds.yMax-rect.yMax)*height/bounds.height);
            int x1=x0+Mathf.RoundToInt(rect.width*width/bounds.width);
            int y1=y0+Mathf.RoundToInt(rect.height*height/bounds.height);
            var pixels=frameScene.GetPixelData<Color32>(0);
            int matches=0;
            for(int y=y0;y<y1;y++)
            for(int x=x0;x<x1;x++)
            {
                var c=pixels[y*width+x];
                if(Mathf.Abs(c.r-expected.r)<=3 && Mathf.Abs(c.g-expected.g)<=3 && Mathf.Abs(c.b-expected.b)<=3)
                    matches++;
            }
            Assert.That(matches,Is.GreaterThan((x1-x0)*(y1-y0)/20),state+" rendered funnel at "+rect);
        }

        private static IEnumerable CaptureHudIcons(VisualElement root,TextWriter log,string resident)
        {
            void CheckCaption(string name)
            {
                var button=root.Q<Button>(name);
                var width=button.MeasureTextSize(button.text,0,VisualElement.MeasureMode.Undefined,0,VisualElement.MeasureMode.Undefined).x;
                Assert.That(width,Is.GreaterThan(0),name);
                Assert.That(button.contentRect.width,Is.GreaterThanOrEqualTo(width-1),name);
            }
            float right=0;
            foreach (var (id,caption) in new[] { ("work-board-open","업무"), ("facility-panel","건설"),
                ("orders-open","명령"), ("research-open","연구"), ("world-map-open","월드맵"), ("equipment-open","장비"), ("quests-open","의뢰") })
            {
                var button=root.Q<Button>(id);
                Assert.That(button.text,Is.EqualTo(caption),id);
                CheckCaption(id);
                Assert.That(button.Q<Image>(className:"hud-symbol"),Is.Null,id);
                Assert.That(button.worldBound.xMin,Is.GreaterThanOrEqualTo(right-1),id);
                right=button.worldBound.xMax;
            }
            var trade=root.Q<Foldout>("trade-panel");
            var toggle=trade.Q<Toggle>(className:"unity-foldout__toggle");
            Assert.That(trade.text,Is.EqualTo("교역"));
            Assert.That(toggle.Q<Image>(className:"hud-symbol"),Is.Null);
            Assert.That(toggle.worldBound.xMin,Is.GreaterThanOrEqualTo(right-1));
            Assert.That(toggle.worldBound.width,Is.GreaterThan(30));
            var zone=root.Q<Button>("map-tools-toggle");
            var menu=root.Q<Foldout>("game-menu");
            var menuToggle=menu.Q<Toggle>(className:"unity-foldout__toggle");
            Assert.That(zone.text,Is.EqualTo("구획"));
            Assert.That(menu.text,Is.EqualTo("메뉴"));
            Assert.That(menuToggle.text,Is.EqualTo(menu.text));
            CheckCaption(zone.name);
            Assert.That(zone.Q<Image>(className:"hud-symbol"),Is.Null);
            Assert.That(menuToggle.Q<Image>(className:"hud-symbol"),Is.Null);
            Assert.That(zone.worldBound.xMin,Is.GreaterThanOrEqualTo(toggle.worldBound.xMax-1));
            Assert.That(menuToggle.worldBound.xMin,Is.GreaterThanOrEqualTo(zone.worldBound.xMax-1));
            Assert.That(menuToggle.worldBound.xMax,Is.LessThanOrEqualTo(root.worldBound.xMax+1));
            Assert.That(menuToggle.worldBound.width,Is.GreaterThan(30));
            var coreIcon=root.Q("core-level-row").Q<Image>(className:"hud-symbol");
            var art=coreIcon.image;
            Assert.That(art.filterMode,Is.EqualTo(FilterMode.Point));
            void CheckTile(Image icon)
            {
                Assert.That(icon.image,Is.SameAs(art));
                Assert.That(icon.uv.width*art.width,Is.EqualTo(32).Within(.001f));
                Assert.That(icon.uv.height*art.height,Is.EqualTo(32).Within(.001f));
            }
            CheckTile(coreIcon);
            CheckTile(root.Q("core-health-row").Q<Image>(className:"hud-symbol"));
            Assert.That(root.Q("population-count"),Is.Null);
            Assert.That(root.Q("colonist-cards").childCount,Is.GreaterThan(0));
            var core=root.Q<Button>("demo-core-focus");
            Assert.That(core.Query<Label>().ToList().Select(x=>x.name),Is.EquivalentTo(new[]{"core-level","core-health"}));
            Assert.That(core.worldBound.height,Is.LessThan(50));
            Assert.That(root.panel.Pick(core.worldBound.center),Is.SameAs(core));
            using (var over=PointerOverEvent.GetPooled()) { over.target=core; core.SendEvent(over); }
            foreach(var frame in DemoRunFrames(4)) yield return frame;
            var coreTip=root.Q<Label>("hud-icon-tip");
            Assert.That(coreTip.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
            Assert.That(coreTip.text,Does.Contain("던전석 Lv.3").And.Contain("거처와 비축"));
            SaveDemoGame("hud-core-tip.png");
            using (var leave=PointerOutEvent.GetPooled()) { leave.target=core; core.SendEvent(leave); }
            foreach(var frame in DemoRunFrames(3)) yield return frame;
            Assert.That(coreTip.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
            log.WriteLine("PASS resident portraits without count, compact core and on-demand objective");
            using (var over=PointerOverEvent.GetPooled()) { over.target=zone; zone.SendEvent(over); }
            foreach(var frame in DemoRunFrames(4)) yield return frame;
            Assert.That(coreTip.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
            using (var leave=PointerOutEvent.GetPooled()) { leave.target=zone; zone.SendEvent(leave); }
            DemoRunClick(root,"map-tools-toggle");
            foreach(var frame in DemoRunFrames(6)) yield return frame;
            Assert.That(root.Q("toolbar").ClassListContains("map-tools-open"),Is.True);
            SaveDemoGame("hud-zone.png");
            DemoRunClick(root,"map-tools-toggle");
            foreach(var frame in DemoRunFrames(6)) yield return frame;
            Assert.That(root.Q("toolbar").ClassListContains("map-tools-open"),Is.False);
            DemoRunClick(root,"orders-open");
            foreach(var frame in DemoRunFrames(9)) yield return frame;
            SaveDemoGame("hud-orders.png");
            var tiles=root.Q("orders-tiles");
            var actions=tiles.Query<Image>(className:"command-glyph").ToList();
            var requiredFilters=new[]{"orders-gather","orders-log","orders-clear","orders-excavate",
                "orders-hunt","orders-survey","orders-work-area","orders-cancel"};
            var names=actions.Select(a=>a.parent.name).ToArray();
            CollectionAssert.IsSubsetOf(requiredFilters,names);
            CollectionAssert.Contains(names,"orders-direct");
            CollectionAssert.Contains(names,"orders-demolish");
            CollectionAssert.AllItemsAreUnique(names);
            Assert.That(root.Q("orders-fishing"),Is.Null);
            Assert.That(root.Q("orders-stone"),Is.Null);
            void CheckInside(Rect box,Rect bounds,string name)
            {
                Assert.That(box.width,Is.Positive,name);
                Assert.That(box.height,Is.Positive,name);
                Assert.That(box.xMin,Is.GreaterThanOrEqualTo(bounds.xMin-1),name);
                Assert.That(box.yMin,Is.GreaterThanOrEqualTo(bounds.yMin-1),name);
                Assert.That(box.xMax,Is.LessThanOrEqualTo(bounds.xMax+1),name);
                Assert.That(box.yMax,Is.LessThanOrEqualTo(bounds.yMax+1),name);
            }
            var viewport=root.Q<ScrollView>("orders-scroll").contentViewport.worldBound;
            CheckInside(viewport,root.worldBound,"orders-scroll");
            var firstTile=actions[0].parent.worldBound;
            var toolbar=root.Q("toolbar").worldBound;
            float cameraBottom=root.worldBound.yMax-host.WorldCamera.rect.yMin*root.worldBound.height;
            float gapPixels=(toolbar.yMin-cameraBottom)*frameScene.height/root.worldBound.height;
            Assert.That(Mathf.Abs(gapPixels),Is.LessThan(.5f),"World camera must meet the top of the toolbar.");
            log.WriteLine($"PASS camera to toolbar gap {gapPixels:F2} px at {frameScene.width}x{frameScene.height}");
            var palette=root.Q("orders-panel");
            var strip=palette.worldBound;
            var clock=root.Q("time-controls").worldBound;
            Assert.That(strip.xMax,Is.LessThan(clock.xMin));
            Assert.That(firstTile.width / firstTile.height,Is.InRange(.9f,1.1f));
            log.WriteLine($"Command strip {strip}, first tile {firstTile}, time {clock}, calendar {root.Q("calendar-clock-row").worldBound}, HUD {root.worldBound}");
            float rowEnd=viewport.xMin;
            int visibleFilters=0;
            foreach(var action in actions)
            {
                CheckTile(action);
                var tile=action.parent;
                var box=tile.worldBound;
                CheckInside(box,viewport,tile.name);
                Assert.That(box.width,Is.EqualTo(firstTile.width).Within(1),tile.name);
                Assert.That(action.worldBound.width / box.width,Is.GreaterThan(.5f),tile.name);
                if(tile.ClassListContains("order-group-start"))
                    Assert.That(box.xMin-rowEnd,Is.GreaterThan(6),tile.name);
                Assert.That(box.yMin,Is.EqualTo(firstTile.yMin).Within(1),tile.name);
                Assert.That(box.xMin,Is.GreaterThanOrEqualTo(rowEnd),tile.name);
                rowEnd=box.xMax;
                var caption=tile.Q<Label>(className:"command-caption");
                Assert.That(caption.text,Is.Not.Empty,tile.name);
                var textSize=caption.MeasureTextSize(caption.text,0,VisualElement.MeasureMode.Undefined,0,VisualElement.MeasureMode.Undefined);
                Assert.That(caption.contentRect.width,Is.GreaterThanOrEqualTo(textSize.x-1),tile.name);
                Assert.That(caption.contentRect.height,Is.GreaterThanOrEqualTo(textSize.y-1),tile.name);
                CheckInside(caption.worldBound,box,tile.name+" caption");
                CheckInside(action.worldBound,box,tile.name+" glyph");
                Assert.That(action.worldBound.Overlaps(caption.worldBound),Is.False,tile.name);
                var icon=tile.Q<Image>(className:"order-filter-badge");
                if (tile.name=="orders-direct" || tile.name=="orders-demolish")
                {
                    Assert.That(icon==null || icon.resolvedStyle.display==DisplayStyle.None,Is.True,tile.name);
                    continue;
                }
                if (!requiredFilters.Contains(tile.name) && (icon==null || icon.resolvedStyle.display==DisplayStyle.None))
                    continue;
                Assert.That(icon,Is.Not.Null,tile.name);
                CheckTile(icon);
                Assert.That(icon.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex),tile.name);
                CheckInside(icon.worldBound,box,tile.name+" filter");
                Assert.That(icon.worldBound.Overlaps(action.worldBound),Is.False,tile.name);
                Assert.That(icon.worldBound.Overlaps(caption.worldBound),Is.False,tile.name);
                Assert.That(icon.userData,Is.EqualTo("filter-idle"),tile.name);
                Assert.That(root.panel.Pick(icon.worldBound.center),Is.SameAs(icon),tile.name);
                visibleFilters++;
            }
            Assert.That(rowEnd,Is.EqualTo(viewport.xMax).Within(1),"The panel should fit the last command.");
            var extra=new Button();
            extra.AddToClassList("command-tile");
            tiles.Add(extra);
            try
            {
                foreach(var frame in DemoRunFrames(4)) yield return frame;
                var style=extra.resolvedStyle;
                float added=style.marginLeft+extra.worldBound.width+style.marginRight;
                float available=root.Q("orders-dock").worldBound.width;
                Assert.That(extra.worldBound.width,Is.EqualTo(firstTile.width).Within(1));
                Assert.That(palette.worldBound.width,Is.EqualTo(Mathf.Min(strip.width+added,available)).Within(1));
                Assert.That(palette.worldBound.xMax,Is.LessThan(clock.xMin));
                if (strip.width+added<=available)
                    Assert.That(extra.worldBound.yMin,Is.EqualTo(firstTile.yMin).Within(1));
            }
            finally { extra.RemoveFromHierarchy(); }
            foreach(var frame in DemoRunFrames(4)) yield return frame;
            Assert.That(palette.worldBound.width,Is.EqualTo(strip.width).Within(1));
            log.WriteLine("PASS order palette grows and shrinks with its buttons");
            Assert.That(root.Q("orders-close"),Is.Null);
            var launcher=root.Q<Button>("orders-open");
            Assert.That(launcher.ClassListContains("orders-active"),Is.True);
            log.WriteLine($"PASS {frameScene.width}x{frameScene.height} single row of {actions.Count} commands, {visibleFilters} filters, no close column");
            log.WriteLine($"PASS HUD {art.width}x{art.height} sheet, 32x32 point-sampled icons");
            Assert.That(actions.Select(value=>value.uv).Distinct().Count(),Is.EqualTo(actions.Count),"Commands in this new game must have distinct images.");
            log.WriteLine($"PASS HUD left 8 and right 2 text labels, zone toggle, commands {actions.Count} distinct");
            var gatherTile=root.Q<Button>("orders-gather");
            var pointer=gatherTile.worldBound.center;
            using(var over=PointerOverEvent.GetPooled(new Event {type=EventType.MouseMove,mousePosition=pointer}))
            { over.target=gatherTile; gatherTile.SendEvent(over); }
            double hoverEnd=Time.realtimeSinceStartupAsDouble+.55;
            while (Time.realtimeSinceStartupAsDouble<hoverEnd) yield return null;
            foreach(var frame in DemoRunFrames(5)) yield return frame;
            var tip=root.Q("orders-tooltip");
            SaveDemoGame("hud-tooltip.png");
            CheckOrderOverlayBounds(root,tip,pointer);
            var mouseLeft=tip.Q<Image>("orders-mouse-left");
            var mouseRight=tip.Q<Image>("orders-mouse-right");
            CheckTile(mouseLeft); CheckTile(mouseRight);
            Assert.That(mouseLeft.uv,Is.Not.EqualTo(mouseRight.uv));
            Assert.That(mouseLeft.worldBound.width,Is.GreaterThan(0));
            Assert.That(mouseRight.worldBound.width,Is.GreaterThan(0));
            Assert.That(mouseLeft.worldBound.Overlaps(mouseRight.worldBound),Is.False);
            var filterHint=tip.Q<Image>("orders-filter-idle");
            CheckTile(filterHint);
            Assert.That(mouseLeft.parent.Q<Label>().text,Is.EqualTo("작업 지정"));
            Assert.That(filterHint.parent.Q<Label>().text,Is.EqualTo("대상 필터"));
            Assert.That(mouseRight.parent.Q<Label>().text,Is.EqualTo("닫기"));
            Assert.That(mouseLeft.parent.worldBound.xMax,Is.LessThanOrEqualTo(filterHint.parent.worldBound.xMin));
            Assert.That(filterHint.parent.worldBound.xMax,Is.LessThanOrEqualTo(mouseRight.parent.worldBound.xMin));
            CheckInside(mouseRight.parent.worldBound,tip.worldBound,"Close hint");
            using(var leave=PointerOutEvent.GetPooled()) { leave.target=gatherTile; gatherTile.SendEvent(leave); }
            foreach(var frame in DemoRunFrames(3)) yield return frame;
            Assert.That(tip.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
            var badge=gatherTile.Q<Image>(className:"order-filter-badge");
            CheckFunnelPixels(root,badge,new Color32(166,163,164,255),"Default silver");
            var idle=badge.uv;
            var at=badge.worldBound.center;
            using(var over=PointerOverEvent.GetPooled(new Event {type=EventType.MouseMove,mousePosition=at}))
            { over.target=badge; badge.SendEvent(over); }
            foreach(var frame in DemoRunFrames(3)) yield return frame;
            CheckTile(badge);
            var highlight=badge.uv;
            Assert.That(badge.userData,Is.EqualTo("filter-hover"));
            Assert.That(highlight,Is.Not.EqualTo(idle));
            SaveDemoGame("hud-funnel-hover.png");
            CheckFunnelPixels(root,badge,new Color32(253,243,237,255),"Hover white");
            using(var leave=PointerOutEvent.GetPooled()) { leave.target=badge; badge.SendEvent(leave); }
            foreach(var frame in DemoRunFrames(3)) yield return frame;
            Assert.That(badge.uv,Is.EqualTo(idle));
            LocalMapGesture(root.panel.Pick(at),at,at);
            foreach(var frame in DemoRunFrames(5)) yield return frame;
            CheckOrderOverlayBounds(root,root.Q("orders-filters"),at);
            Assert.That(root.Q<Button>("orders-filter-all").ClassListContains("order-filter-on"),Is.True);
            foreach(var frame in CloseOrderFilters(root)) yield return frame;
            log.WriteLine("PASS eight visible filters, two unfiltered commands, hover and initial funnel left click");
            foreach(var frame in CheckOrderArea(root,log)) yield return frame;
            badge=root.Q("orders-gather").Q<Image>(className:"order-filter-badge");
            CheckTile(badge);
            Assert.That(badge.userData,Is.EqualTo("filter"));
            Assert.That(badge.uv,Is.Not.EqualTo(idle));
            Assert.That(badge.uv,Is.Not.EqualTo(highlight));
            Assert.That(badge.uv,Is.Not.EqualTo(mouseLeft.uv));
            Assert.That(badge.uv,Is.Not.EqualTo(mouseRight.uv));
            log.WriteLine("PASS hover instructions, distinct left/right mouse and funnel glyphs, pointer menus and retained filter");
            var launchPoint=launcher.worldBound.center;
            var picked=root.panel.Pick(launchPoint);
            Assert.That(picked,Is.SameAs(launcher));
            LocalMapGesture(picked,launchPoint,launchPoint);
            foreach(var frame in DemoRunFrames(3)) yield return frame;
            Assert.That(root.Q("orders-panel").resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
            Assert.That(launcher.ClassListContains("orders-active"),Is.False);
            log.WriteLine("PASS second click on orders hides the command panel");
            DemoRunClick(root,"facility-panel");
            foreach(var frame in DemoRunFrames(9)) yield return frame;
            DemoRunClick(root,"build-bed");
            foreach(var frame in DemoRunFrames(4)) yield return frame;
            Assert.That(root.Q<DropdownField>("facility-definition").value,Is.EqualTo("bed"));
            SaveDemoGame("hud-build.png");
            DemoRunClick(root,"build-detail-toggle");
            foreach(var frame in DemoRunFrames(4)) yield return frame;
            var buildDetails=root.Q("build-details");
            Assert.That(buildDetails.resolvedStyle.display,Is.Not.EqualTo(DisplayStyle.None));
            CheckBuildStats(buildDetails);
            Assert.That(buildDetails.Q<ScrollView>("build-description").Q<Label>(className:"build-purpose").text,Is.Not.Empty);
            Assert.That(root.Q("build-actions"),Is.Null);
            foreach(string name in new[]{"facility-rotate","facility-preview","facility-place"})
                Assert.That(root.Q<Button>(name).resolvedStyle.display,Is.EqualTo(DisplayStyle.None),name);
            Assert.That(root.Q<Button>("build-bed").Q<Label>(className:"build-caption").text,Does.Contain("침대"));
            DemoRunClick(root,"facility-panel");
            foreach(var frame in DemoRunFrames(4)) yield return frame;
            DemoRunClick(root,"work-board-open");
            foreach(var frame in DemoRunFrames(5)) yield return frame;
            DemoRunClick(root,"work-mode-schedule");
            foreach(var frame in DemoRunFrames(8)) yield return frame;
            var workList=root.Q<ListView>("work-board-list");
            Assert.That(workList.worldBound.height, Is.EqualTo(workList.itemsSource.Count * workList.fixedItemHeight).Within(1));
            var workDock=root.Q("work-board").worldBound;
            Assert.That(workDock.yMax, Is.EqualTo(root.Q("toolbar").worldBound.yMin).Within(2));
            Assert.That(workDock.xMax, Is.LessThanOrEqualTo(root.Q("time-controls").worldBound.xMin));
            Assert.That(root.Q("work-bulk").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            SaveDemoGame("hud-schedule.png");
            var firstHour=root.Q<Button>("work-hour-0");
            using (var over=PointerOverEvent.GetPooled()) { over.target=firstHour; firstHour.SendEvent(over); }
            foreach(var frame in DemoRunFrames(3)) yield return frame;
            Assert.That(root.Q<Label>("hud-icon-tip").text,Does.Contain("0:00"));
            SaveDemoGame("hud-hour.png");
            using (var leave=PointerOutEvent.GetPooled()) { leave.target=firstHour; firstHour.SendEvent(leave); }
            DemoRunClick(root,"work-select-all");
            foreach(var frame in DemoRunFrames(3)) yield return frame;
            Assert.That(root.Q("work-bulk").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(root.Q("work-board").worldBound.yMin, Is.EqualTo(workDock.yMin).Within(1));
            CheckCaption("work-apply");
            DemoRunClick(root,"work-board-open");
            DemoRunClick(root,"equipment-open");
            foreach(var frame in DemoRunFrames(8)) yield return frame;
            root.Q<TextField>("equipment-actor").value=resident;
            DemoRunClick(root,"equipment-select-actor");
            foreach(var frame in DemoRunFrames(8)) yield return frame;
            SaveDemoGame("hud-equipment.png");
            DemoRunClick(root,"equipment-close");
            foreach(var frame in DemoRunFrames(5)) yield return frame;
            root.Q<Foldout>("trade-panel").value=true;
            foreach(var frame in DemoRunFrames(8)) yield return frame;
            SaveDemoGame("hud-trade.png");
            CheckCaption("trade-arrive");
            CheckCaption("trade-depart");
            root.Q<Foldout>("trade-panel").value=false;
            foreach(var frame in DemoRunFrames(6)) yield return frame;
            void ToggleMenu()
            {
                using var submit=NavigationSubmitEvent.GetPooled();
                submit.target=menuToggle;
                menuToggle.SendEvent(submit);
            }
            ToggleMenu();
            foreach(var frame in DemoRunFrames(6)) yield return frame;
            Assert.That(menu.value,Is.True);
            Assert.That(menu.Q<Button>("save").worldBound.height,Is.Positive);
            SaveDemoGame("hud-menu.png");
            ToggleMenu();
            foreach(var frame in DemoRunFrames(6)) yield return frame;
            Assert.That(menu.value,Is.False);
            log.WriteLine("PASS build, schedule, equipment, trade, game menu controls and capture");
        }

        private static void CheckMaterialSave(string id, TextWriter log)
        {
            var world = host.World;
            var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(data.industry.includesMaterialDurability, Is.True);
            var row = data.industry.facilities.Single(x => x.id == id);
            double maximum = row.durability;
            Assert.That(maximum, Is.GreaterThan(0));
            // Simulate the old save format, before a built facility had durability and fuel records.
            row.hasDurability = false;
            row.repairPriority = 0;
            row.durability = 0;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out _, out _), Is.False, "New saves require integrity");
            data.fires = data.fires.Where(x => x.id != id).ToArray();
            data.industry.includesMaterialDurability = false;
            data.industry.includesFrameMaterials = data.construction.includesFrameMaterials = false;
            foreach (var facility in data.industry.facilities) facility.frameMaterial = null;
            foreach (var site in data.construction.sites) site.frameMaterial = null;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out var restored, out var reason), Is.True, reason);
            Assert.That(restored.Facilities.TryGetSnapshot(id, out var fresh), Is.True);
            Assert.That(fresh.Durability, Is.EqualTo(maximum));
            Assert.That(fresh.RepairPriority, Is.EqualTo(3));
            Assert.That(row.hasDurability, Is.False, "Original save data must be untouched");
            Assert.That(restored.Facilities.TryConfigureRepair(id, true, 2, out reason), Is.True, reason);
            Assert.That(restored.TryIgnite(id, fresh.Definition.Combustion.Material.IgnitionDose), Is.True);
            for (int i = 0; i < 10; i++) restored.Tick(.1, host.EnvironmentInputs);
            Assert.That(restored.Facilities.TryGetSnapshot(id, out var burning), Is.True);
            Assert.That(burning.Durability, Is.LessThan(maximum));
            var after = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(restored)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(after, world, out var resumed, out reason), Is.True, reason);
            Assert.That(resumed.Facilities.TryGetSnapshot(id, out var saved), Is.True);
            Assert.That(saved.Durability, Is.EqualTo(burning.Durability).Within(.000001));
            Assert.That(saved.AutomaticRepair && saved.RepairPriority == 2, Is.True);
            Assert.That(resumed.Fire.TryRead(id, out var flame) && flame.Intensity > 0, Is.True);
            after.fires = after.fires.Where(x => x.id != id).ToArray();
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(after, world, out _, out _), Is.False, "New saves require fuel");
            log.WriteLine($"PASS legacy material integrity, fire damage {maximum} -> {saved.Durability}, saved fire and repair policy, missing-record rejection");
            log.Flush();
        }

        private static IEnumerable CheckMultiSelect(VisualElement root, TextWriter log, Mouse mouse)
        {
            var world = host.World;
            var ground = world.Construction.Ground;
            var camera = host.WorldCamera;
            var keyboard = InputSystem.AddDevice<Keyboard>("MultiSelectQA");
            var panel = root.Q("multi-actions");
            var list = root.Q<ScrollView>("facility-controls");
            var rowsView = list.Q("multi-inspector");
            var heading = list.Q(className: "inspector-heading");
            var bar = root.Q("selection-command-bar");
            Rect? frameBounds = null, profileBounds = null;
            float? commandLeft = null;
            void CheckFrame(bool multiple, bool resident = false, bool? infoAvailable = null)
            {
                var profile = list.Q<Button>("inspect-profile");
                log.WriteLine($"Inspector {list.worldBound}, heading {heading.worldBound}, actions {bar.worldBound.xMin}, multi={multiple}");
                log.Flush();
                frameBounds ??= list.worldBound;
                commandLeft ??= bar.worldBound.xMin;
                Assert.That(list.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                var frame = list.worldBound;
                Assert.That(frame.xMin, Is.EqualTo(frameBounds.Value.xMin));
                Assert.That(frame.width, Is.EqualTo(frameBounds.Value.width));
                Assert.That(frame.yMax, Is.EqualTo(frameBounds.Value.yMax).Within(.5f));
                if (resident) Assert.That(frame.height, Is.EqualTo(112f).Within(.5f));
                else Assert.That(frame.height, Is.InRange(1f, 232.5f));
                Assert.That(list.Q("facility-close"), Is.Null);
                Assert.That(heading.Query<Button>().ToList(), Is.EquivalentTo(new[] { profile }));
                if (multiple || resident || infoAvailable.HasValue)
                    Assert.That(profile.resolvedStyle.display, Is.EqualTo((resident || infoAvailable == true) && !multiple ? DisplayStyle.Flex : DisplayStyle.None));
                if (resident)
                {
                    profileBounds ??= profile.worldBound;
                    Assert.That(profile.worldBound, Is.EqualTo(profileBounds.Value));
                    Assert.That(heading.worldBound.Contains(profile.worldBound.center), Is.True);
                    Assert.That(root.panel.Pick(profile.worldBound.center), Is.SameAs(profile));
                }
                Assert.That(bar.worldBound.xMin, Is.EqualTo(commandLeft.Value));
                Assert.That(bar.worldBound.xMin, Is.GreaterThan(list.worldBound.xMax));
                Assert.That(list.worldBound.yMax, Is.EqualTo(root.Q("toolbar").worldBound.yMin).Within(2));
                Assert.That(rowsView.resolvedStyle.display, Is.EqualTo(multiple ? DisplayStyle.Flex : DisplayStyle.None));
                Assert.That(root.Q("single-inspector").resolvedStyle.display, Is.EqualTo(multiple ? DisplayStyle.None : DisplayStyle.Flex));
                Assert.That(bar.Q("single-actions").resolvedStyle.display, Is.EqualTo(multiple ? DisplayStyle.None : DisplayStyle.Flex));
                Assert.That(panel.resolvedStyle.display, Is.EqualTo(multiple ? DisplayStyle.Flex : DisplayStyle.None));
            }
            (string Name, int Amount)[] Rows() => rowsView.Children()
                .Where(r => r.resolvedStyle.display == DisplayStyle.Flex)
                .Select(r => (r.Q<Label>(className:"multi-name").text, int.Parse(r.Q<Label>(className:"multi-amount").text)))
                .ToArray();
            void CheckRows(int total)
            {
                CheckFrame(true);
                var rows = Rows();
                Assert.That(rows.Sum(r => r.Amount), Is.EqualTo(total));
                if (rows.Length <= 8)
                {
                    var lastRow = rowsView.Children().Last(r => r.resolvedStyle.display == DisplayStyle.Flex);
                    Assert.That(list.contentViewport.worldBound.yMax - lastRow.worldBound.yMax, Is.InRange(-1f, 2f));
                }
                Assert.That(rows.Select(r => r.Name), Is.Unique);
                Assert.That(rows.All(r => !string.IsNullOrWhiteSpace(r.Name) && r.Amount > 0), Is.True);
                Assert.That(rows, Is.EqualTo(rows.OrderByDescending(r => r.Amount)
                    .ThenBy(r => r.Name, System.StringComparer.Ordinal).ToArray()));
                Assert.That(list.worldBound.yMax, Is.LessThanOrEqualTo(root.Q("toolbar").worldBound.yMin));
                foreach (var button in panel.Query<Button>(className:"command-tile").ToList())
                    if (button.resolvedStyle.display == DisplayStyle.Flex)
                        Assert.That(button.worldBound.xMin, Is.GreaterThan(list.worldBound.xMax));
            }
            var outline = root.Q("orders-area-preview");
            Vector2 Point(int x,int y) => camera.WorldToScreenPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x+.5f,y+.5f,0)));
            void Frame(float x,float y,float size)
            {
                camera.orthographicSize=size;
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x,y,-10));
            }
            void KeyState(params Key[] keys) => InputSystem.QueueStateEvent(keyboard,new KeyboardState(keys));
            void Pointer(Vector2 p,bool left=false,bool right=false)
            {
                var state=new MouseState {position=p};
                if (left) state=state.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left);
                if (right) state=state.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Right);
                InputSystem.QueueStateEvent(mouse,state);
            }
            IEnumerable Select(Vector2 start,Vector2 finish,bool shift=false,string shot=null)
            {
                if (shift) KeyState(Key.LeftShift);
                Pointer(start,true);
                foreach (var f in DemoRunFrames(4)) yield return f;
                Pointer(finish,true);
                foreach (var f in DemoRunFrames(5)) yield return f;
                if (shot!=null)
                {
                    Assert.That(outline.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex),"box drag");
                    SaveDemoGame(shot);
                }
                Pointer(finish);
                foreach (var f in DemoRunFrames(8)) yield return f;
                if (shift) { KeyState(); foreach (var f in DemoRunFrames(3)) yield return f; }
                string summary = panel.resolvedStyle.display == DisplayStyle.None ? "" : string.Join(", ", Rows());
                log.WriteLine($"box {start} -> {finish} shift={shift} panel={panel.resolvedStyle.display} {summary}");
                log.Flush();
            }
            void Count(string key,int expected)
            {
                var tile=panel.Q<Button>("multi-"+key);
                Assert.That(tile.resolvedStyle.display,Is.EqualTo(expected==0 ? DisplayStyle.None : DisplayStyle.Flex),key);
                if (expected==0) return;
                Assert.That(tile.Q<Label>(className:"multi-count").text,Is.EqualTo(expected.ToString()),key);
                Assert.That(tile.worldBound.yMax,Is.LessThanOrEqualTo(root.Q("toolbar").worldBound.yMin),key);
                Assert.That(tile.worldBound.xMax,Is.LessThanOrEqualTo(root.Q("time-controls").worldBound.xMin),key);
                Assert.That(root.panel.Pick(tile.worldBound.center),Is.SameAs(tile),key);
            }
            IEnumerable Press(string name)
            {
                var tile=panel.Q<Button>("multi-"+name);
                var at=tile.worldBound.center;
                Assert.That(root.panel.Pick(at),Is.SameAs(tile),name);
                LocalMapGesture(tile,at,at);
                foreach(var f in DemoRunFrames(8)) yield return f;
                Assert.That(root.Q<Label>("status").text,Is.Empty,name);
            }
            IEnumerable Escape()
            {
                KeyState(Key.Escape);
                foreach(var f in DemoRunFrames(3)) yield return f;
                KeyState();
                foreach(var f in DemoRunFrames(4)) yield return f;
                Assert.That(panel.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
            }
            try
            {
                // Seed 1241 has a rabbit, deer, two trees and a boulder along this ridge.
                DemoRunClick(root,"orders-gather");
                foreach(var f in DemoRunFrames(5)) yield return f;
                DemoRunClick(root,"pause");
                Frame(46,26.5f,6.5f);
                foreach(var f in DemoRunFrames(8)) yield return f;
                Assert.That(root.Q("orders-panel").resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                var a=Point(43,27); var b=Point(48,24);
                foreach(var f in Select(a,b,false,"multi-drag.png")) yield return f;
                SaveDemoGame("multi-actions.png");
                Assert.That(panel.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                Count("log",2); Count("hunt",2); Count("gather",1); Count("cancel",0);
                CheckRows(6);
                var mixed = Rows();
                Assert.That(mixed.Length, Is.EqualTo(5));
                Assert.That(mixed[0].Amount, Is.EqualTo(2));
                Assert.That(list.verticalScroller.highValue, Is.LessThanOrEqualTo(0.5f));
                Assert.That(ground.NodeSnapshots.Any(n=>n.OrderedUnits>0),Is.False);
                foreach(var f in Press("log")) yield return f;
                SaveDemoGame("multi-ordered.png");
                Count("log",0); Count("cancel",2); Count("hunt",2);
                Assert.That(Rows(), Is.EqualTo(mixed));
                var ordered=ground.NodeSnapshots.Where(n=>n.OrderedUnits>0).ToArray();
                Assert.That(ordered.Length,Is.EqualTo(2));
                Assert.That(ordered.All(n=>n.OrderGroup=="wood"),Is.True);
                foreach(var f in Press("hunt")) yield return f;
                Assert.That(ground.NodeSnapshots.Count(n=>n.Wildlife.Id>0 && n.OrderedUnits>0),Is.EqualTo(2));
                Count("cancel",4);
                foreach(var f in Press("cancel")) yield return f;
                Assert.That(ground.NodeSnapshots.Any(n=>n.OrderedUnits>0),Is.False);
                Count("cancel",0);
                foreach(var f in Select(b,a,true)) yield return f;
                Assert.That(Rows(), Is.EqualTo(mixed));
                Count("log",2); Count("hunt",2); Count("gather",1);
                foreach(var f in Select(Point(51,25),Point(51,25),true)) yield return f;
                Count("gather",2); Count("log",2);
                CheckRows(7);
                foreach(var f in Press("gather")) yield return f;
                Count("cancel",2);
                foreach(var f in Press("cancel")) yield return f;
                Pointer(a,false,true);
                foreach(var f in DemoRunFrames(4)) yield return f;
                Pointer(a);
                foreach(var f in DemoRunFrames(4)) yield return f;
                Assert.That(panel.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                Assert.That(outline.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                log.WriteLine("PASS mixed drag, action isolation, repeated Shift drag, Shift click, cancel and right click");
                foreach(var f in Select(Point(44,24),Point(44,24))) yield return f;
                Assert.That(root.Q("selected-ground-harvest").resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                CheckFrame(false, infoAvailable: false);
                SaveDemoGame("inspector-single.png");
                foreach (var f in Escape()) yield return f;
                Assert.That(list.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(host.Selection.SelectedCell, Is.Null);
                foreach (var f in Select(Point(44,24),Point(44,24))) yield return f;
                Pointer(a, right:true);
                foreach (var f in DemoRunFrames(4)) yield return f;
                Pointer(a);
                foreach (var f in DemoRunFrames(4)) yield return f;
                Assert.That(list.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                foreach (var f in Select(Point(44,24),Point(44,24))) yield return f;
                foreach(var f in Select(Point(45,24),Point(47,24),true)) yield return f;
                Count("log",2); Count("hunt",1); Count("gather",0);
                foreach(var f in Escape()) yield return f;
                Pointer(a,true);
                foreach(var f in DemoRunFrames(3)) yield return f;
                Pointer(b,true);
                foreach(var f in DemoRunFrames(3)) yield return f;
                foreach(var f in Escape()) yield return f;
                Pointer(b);
                foreach(var f in DemoRunFrames(4)) yield return f;
                Assert.That(panel.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                foreach(var f in Select(a,new Vector2(uiTarget.width*.5f,10))) yield return f;
                Assert.That(panel.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                log.WriteLine("PASS single inspector, additive from single, Esc, interrupted drag and HUD release");
                Frame(66,25,7);
                foreach(var f in DemoRunFrames(6)) yield return f;
                foreach(var f in Select(Point(64,23),Point(65,23))) yield return f;
                Count("excavate",2);
                foreach(var f in Press("excavate")) yield return f;
                Count("cancel",2);
                foreach(var f in Press("cancel")) yield return f;
                Count("excavate",2);
                var worker = world.Construction.Workforce.WorkerSnapshots[0];
                var position = host.GetComponent<GridFacilityView>().GetDisplayedWorkerPosition(worker, 0);
                Vector2 workerPoint = camera.WorldToScreenPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(position.x,position.y,0)));
                foreach(var f in Select(workerPoint,workerPoint)) yield return f;
                CheckResidentOverview(root, worker.Id);
                Assert.That(worker.Stage, Is.EqualTo(ConstructionWorkerStage.Idle));
                Assert.That(root.Q<Label>("character-action").text, Is.EqualTo("대기 중"));
                SaveDemoGame("inspector-resident.png");
                CheckFrame(false, resident: true);
                var residentFrame = list.worldBound;
                var residentPanel = CheckResidentTabs(root, residentFrame);
                var residentTitle = list.Q("selection-title").worldBound;
                var residentAction = root.Q("directed-draft").worldBound;
                var baseOffset = list.scrollOffset;
                IEnumerable ResidentTab(string key, bool open = true, bool capture = true)
                {
                    var button = list.Q<Button>("inspect-tab-" + key);
                    var at = button.worldBound.center;
                    Assert.That(root.panel.Pick(at), Is.SameAs(button), key);
                    LocalMapGesture(button, at, at);
                    foreach (var f in DemoRunFrames(10)) yield return f;
                    CheckFrame(false, resident: true);
                    log.WriteLine($"Resident {key} open={open} inspector={list.worldBound}, strip={list.Q("inspect-tabs").worldBound}, details={residentPanel.worldBound}");
                    log.Flush();
                    CheckResidentTabs(root, residentFrame, open ? key : null);
                    Assert.That(list.Q("selection-title").worldBound, Is.EqualTo(residentTitle));
                    Assert.That(root.Q("directed-draft").worldBound, Is.EqualTo(residentAction));
                    Assert.That(list.scrollOffset, Is.EqualTo(baseOffset));
                    if (!open) yield break;
                    Assert.That(residentPanel.worldBound.yMin, Is.GreaterThan(root.Q("colony-overview").worldBound.yMax));
                    Assert.That(residentPanel.Contains(root.panel.Pick(residentPanel.worldBound.center)), Is.True);
                    CheckResidentPageFits(residentPanel);
                    if (capture) SaveDemoGame("inspector-" + key + ".png");
                }
                VisualElement CheckDetail()
                {
                    var overlay = root.Q("inspection-detail-overlay");
                    Assert.That(overlay, Is.Not.Null);
                    var card = overlay.Q("inspection-detail-card");
                    Assert.That(card, Is.Not.Null);
                    Assert.That(card.worldBound.width, Is.EqualTo(900f).Within(2f));
                    Assert.That(card.worldBound.height, Is.EqualTo(560f).Within(2f));
                    Assert.That(card.Q<Label>("inspection-detail-name").text, Is.Not.Empty);
                    Assert.That(card.Q<Button>("inspection-detail-close").text, Is.EqualTo("닫기"));
                    Assert.That(host.GameplayBlocked, Is.True);
                    return card;
                }
                foreach (var f in ResidentTab("needs", capture: false)) yield return f;
                DemoRunClick(root, "inspect-profile");
                foreach (var f in DemoRunFrames(8)) yield return f;
                var profilePage = CheckDetail();
                Assert.That(profilePage.Q("stat-overview"), Is.Null);
                Assert.That(profilePage.Q("inspection-detail-columns"), Is.Null);
                Assert.That(profilePage.Q<Button>("stat-general").text, Is.EqualTo("신체 능력"));
                Assert.That(profilePage.Q("stat-general").ClassListContains("chosen-stat"), Is.True);
                SaveDemoGame("inspector-resident-body.png");
                DemoRunClick(root, "stat-work");
                foreach (var f in DemoRunFrames(6)) yield return f;
                Assert.That(profilePage.Q("stat-result"), Is.Not.Null);
                string constructionFormula = host.Definition.Content.ConstructionSpeedId;
                Assert.That(world.TryReadPerformance(worker.Id, constructionFormula, out double rate), Is.True);
                Assert.That(world.TryExplainPerformance(worker.Id, constructionFormula, out var calculation), Is.True);
                Assert.That(calculation.Value, Is.EqualTo(rate).Within(1e-9));
                Assert.That(profilePage.Q<Label>("stat-total").text, Is.EqualTo($"{rate * 100:0.#}%"));
                Assert.That(world.TryExplainPerformance(worker.Id, "not-a-formula", out _), Is.False);
                foreach (var input in calculation.Inputs)
                {
                    Assert.That(world.Bodies.TryExplainCapacity(worker.Id, input.Id, out var origin), Is.True);
                    Assert.That(origin.Value, Is.EqualTo(input.Value).Within(1e-9));
                }
                SaveDemoGame("inspector-resident-stats.png");
                foreach (var formula in new[] { "handcraft", "craft", "guard", "hunt" })
                {
                    var row = profilePage.Q<Button>($"stat-row-performance:work:{formula}:speed");
                    var number = row.Q<Label>(className: "stat-number").text;
                    Assert.That(number, Does.EndWith("%"));
                    DemoRunClick(root, row.name);
                    foreach (var f in DemoRunFrames(5)) yield return f;
                    Assert.That(profilePage.Q<Label>("stat-total").text, Is.EqualTo(number));
                    Assert.That(profilePage.Q<DropdownField>(), Is.Null);
                }
                foreach (var f in Escape()) yield return f;
                Assert.That(root.Q("inspection-detail-overlay"), Is.Null);
                CheckResidentTabs(root, residentFrame, "needs");
                Assert.That(host.GameplayBlocked, Is.False);
                DemoRunClick(root, "inspect-profile");
                foreach (var f in DemoRunFrames(8)) yield return f;
                CheckDetail();
                DemoRunClick(root, "inspection-detail-close");
                foreach (var f in DemoRunFrames(8)) yield return f;
                Assert.That(root.Q("inspection-detail-overlay"), Is.Null);
                CheckResidentTabs(root, residentFrame, "needs");
                foreach (var f in ResidentTab("info")) yield return f;
                CheckResidentInfo(residentPanel, worker.Id);
                foreach (var f in ResidentTab("info", false)) yield return f;
                foreach (var f in ResidentTab("needs")) yield return f;
                CheckResidentNeeds(residentPanel, worker.Id);
                Assert.That(list.scrollOffset, Is.EqualTo(baseOffset));
                foreach (var f in ResidentTab("health")) yield return f;
                var medicalToggle = root.Q<Toggle>("medical-expanded");
                var anatomy = root.Q("health-figure");
                var figureBounds = anatomy.worldBound;
                Assert.That(figureBounds.width, Is.Positive);
                medicalToggle.value = true;
                for (double until = Time.realtimeSinceStartupAsDouble + .35; Time.realtimeSinceStartupAsDouble < until;) yield return null;
                CheckMedicalLayout(residentPanel, figureBounds);
                var procedureField = root.Q<DropdownField>("medical-procedure");
                var targetField = root.Q<DropdownField>("body-part");
                procedureField.value = "surgery:fit-black-sinew";
                foreach (var f in DemoRunFrames(5)) yield return f;
                CheckMedicalLayout(residentPanel, figureBounds);
                Assert.That(root.Q("health-region-arm:left").ClassListContains("medical-eligible"), Is.True);
                Assert.That(root.Q("health-region-arm:right").ClassListContains("medical-eligible"), Is.True);
                Assert.That(root.Q("health-region-hand:left").ClassListContains("medical-eligible"), Is.False);
                DemoRunClick(root, "medical-target-arm:left");
                Assert.That(targetField.value, Is.EqualTo("arm:left"));
                foreach (var f in DemoRunFrames(5)) yield return f;
                SaveDemoGame("inspector-medical.png");
                procedureField.value = "surgery:extract-left-lung";
                foreach (var f in DemoRunFrames(5)) yield return f;
                Assert.That(root.Q<Button>("facility-medical-start").enabledInHierarchy, Is.False);
                var lungRegion = root.Q("health-region-lung:left");
                Assert.That(lungRegion.ClassListContains("medical-eligible"), Is.True);
                Assert.That(root.Q("health-region-arm:left").ClassListContains("medical-eligible"), Is.False);
                LocalMapGesture(anatomy, lungRegion.worldBound.center, lungRegion.worldBound.center);
                foreach (var f in DemoRunFrames(5)) yield return f;
                Assert.That(targetField.value, Is.EqualTo("lung:left"));
                Assert.That(root.Q<Button>("facility-medical-start").enabledInHierarchy, Is.True);
                Assert.That(world.Medicine.HasRequest(worker.Id), Is.False);
                CheckMedicalLayout(residentPanel, figureBounds);
                SaveDemoGame("inspector-medical-organ.png");
                procedureField.value = string.Empty;
                medicalToggle.value = false;
                foreach (var f in DemoRunFrames(4)) yield return f;
                Assert.That(root.Q("medical-targets").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(lungRegion.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                foreach (var f in Escape()) yield return f;
                CheckResidentTabs(root, residentFrame);
                foreach (var f in Escape()) yield return f;
                Assert.That(list.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                DemoRunClick(root, "colonist-" + worker.Id);
                foreach (var f in DemoRunFrames(8)) yield return f;
                CheckResidentOverview(root, worker.Id);
                CheckResidentTabs(root, residentFrame);
                foreach (var f in ResidentTab("social")) yield return f;
                foreach (var f in ResidentTab("journal")) yield return f;
                Pointer(workerPoint, right:true);
                foreach (var f in DemoRunFrames(4)) yield return f;
                Pointer(workerPoint);
                foreach (var f in DemoRunFrames(4)) yield return f;
                CheckResidentTabs(root, residentFrame);
                foreach (var f in ResidentTab("equipment")) yield return f;
                Assert.That(residentPanel.Q("equipment-slots").worldBound.width, Is.Positive);
                Assert.That(residentPanel.Q("gear-bag").worldBound.width, Is.Positive);
                CheckResidentPageFits(residentPanel);
                Assert.That(root.Q("equipment-list-toggle"), Is.Null);
                Assert.That(root.Q("equipment-dye-toggle"), Is.Null);
                Assert.That(residentPanel.Q("equipment-panel").Q("dye-material"), Is.Null);
                CheckResidentPageFits(residentPanel);
                Assert.That(list.scrollOffset, Is.EqualTo(baseOffset));
                SaveDemoGame("inspector-equipment-end.png");
                var otherResident = world.Construction.Workforce.WorkerSnapshots[1];
                DemoRunClick(root,"colonist-" + otherResident.Id);
                foreach (var f in DemoRunFrames(8)) yield return f;
                CheckResidentOverview(root, otherResident.Id);
                CheckFrame(false, resident: true);
                CheckResidentTabs(root, residentFrame);
                DemoRunClick(root,"demo-core-focus");
                foreach(var f in DemoRunFrames(8)) yield return f;
                CheckFrame(false);
                Assert.That(list.Q("character-overview").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(list.Q("inspect-tabs").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(residentPanel.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q<Label>("selection-summary").text, Does.Contain("던전석"));
                CheckFrame(false, infoAvailable: true);
                DemoRunClick(root, "inspect-profile");
                foreach (var f in DemoRunFrames(8)) yield return f;
                Assert.That(CheckDetail().Q<Label>("inspection-detail-name").text, Does.Contain("던전석"));
                DemoRunClick(root, "inspection-detail-close");
                foreach (var f in DemoRunFrames(8)) yield return f;
                Assert.That(root.Q("inspection-detail-overlay"), Is.Null);
                Assert.That(host.GameplayBlocked, Is.False);
                log.WriteLine("PASS resident overview, profile, six tabs, independent scroll, repeat click, two-stage Esc, right click, resident change and facility heading");
                var strip = list.Q("facility-tabs");
                var expansion = list.Q<ScrollView>("facility-expansion");
                var overview = root.Q("colony-overview");
                var tools = host.GetComponent<GridSandboxTools>();
                var upgradeBounds = root.Q("facility-upgrade").worldBound;
                Button Tab(string key) => strip.Q<Button>("facility-tab-" + key);
                void CheckTabs(params string[] expected)
                {
                    var buttons = strip.Query<Button>().ToList().Where(x => x.resolvedStyle.display == DisplayStyle.Flex).ToArray();
                    var actual = buttons.Select(x => x.text).ToArray();
                    log.WriteLine($"Facility {tools.SelectedFacilityId} tabs {string.Join("/",actual)} strip={strip.worldBound}");
                    log.Flush();
                    CheckFacilityOverview(root);
                    Assert.That(actual, Is.EqualTo(expected), tools.SelectedFacilityId);
                    Assert.That(strip.resolvedStyle.display, Is.EqualTo(expected.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None));
                    if (buttons.Length > 0)
                    {
                        CheckInspectorTabBacking(strip, list.worldBound);
                        float left = strip.contentRect.xMin + strip.worldBound.xMin;
                        foreach (var button in buttons)
                        {
                            Assert.That(button.worldBound.xMin, Is.EqualTo(left).Within(.5f));
                            Assert.That(button.worldBound.width, Is.EqualTo(54f).Within(.5f));
                            Assert.That(button.worldBound.height, Is.EqualTo(27f).Within(.5f));
                            left = button.worldBound.xMax + 2f;
                        }
                    }
                    Assert.That(strip.Q("facility-tab-info"), Is.Null);
                    Assert.That(expansion.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                    Assert.That(list.Q("facility-page-stock").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                    CheckFrame(false);
                }
                IEnumerable SwitchTab(string key, bool opened = true)
                {
                    var button = Tab(key);
                    var before = strip.worldBound;
                    var buttonBounds = button.worldBound;
                    var summaryBounds = root.Q("selection-summary").worldBound;
                    var scrollPosition = list.scrollOffset;
                    Assert.That(root.panel.Pick(button.worldBound.center), Is.SameAs(button), key);
                    LocalMapGesture(button,button.worldBound.center,button.worldBound.center);
                    foreach(var f in DemoRunFrames(8)) yield return f;
                    log.WriteLine($"Expand {key}: {expansion.worldBound}, tabs {strip.worldBound}, overview {overview.worldBound}");
                    log.Flush();
                    CheckFrame(false);
                    Assert.That(strip.worldBound, Is.EqualTo(before));
                    Assert.That(button.worldBound.xMin, Is.EqualTo(buttonBounds.xMin).Within(.5f));
                    Assert.That(button.worldBound.width, Is.EqualTo(buttonBounds.width).Within(.5f));
                    Assert.That(button.worldBound.height, Is.EqualTo(opened ? 30f : 27f).Within(.5f));
                    Assert.That(root.Q("selection-summary").worldBound, Is.EqualTo(summaryBounds));
                    Assert.That(list.scrollOffset, Is.EqualTo(scrollPosition));
                    Assert.That(button.ClassListContains("tab-selected"), Is.EqualTo(opened), key);
                    Assert.That(expansion.resolvedStyle.display, Is.EqualTo(opened ? DisplayStyle.Flex : DisplayStyle.None));
                    Assert.That(expansion.Q("facility-page-" + key).resolvedStyle.display,
                        Is.EqualTo(opened ? DisplayStyle.Flex : DisplayStyle.None), key);
                    if (!opened) yield break;
                    Assert.That(expansion.worldBound.height, Is.GreaterThan(30));
                    Assert.That(expansion.worldBound.yMax, Is.EqualTo(strip.worldBound.yMin).Within(1));
                    Assert.That(expansion.worldBound.xMin, Is.EqualTo(list.worldBound.xMin).Within(1));
                    Assert.That(expansion.worldBound.width, Is.EqualTo(list.worldBound.width).Within(1));
                    Assert.That(expansion.worldBound.yMin, Is.GreaterThan(overview.worldBound.yMax));
                    Assert.That(expansion.Contains(root.panel.Pick(expansion.worldBound.center)), Is.True);
                    Assert.That(expansion.Children().Count(r => r.resolvedStyle.display == DisplayStyle.Flex), Is.EqualTo(1));
                }
                var facts = root.Q<Label>("selection-facts");
                void CheckFacts(params string[] readings)
                {
                    Assert.That(list.contentViewport.Contains(facts), Is.True);
                    Assert.That(facts.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                    Assert.That(list.contentViewport.worldBound.Contains(facts.worldBound.center), Is.True);
                    foreach (string reading in readings) Assert.That(facts.text, Does.Contain(reading));
                }
                Assert.That(facts.text, Does.Not.Contain("재고"));
                Assert.That(list.contentViewport.Contains(heading), Is.False);
                Assert.That(root.Q<Label>("selection-summary").text, Is.EqualTo("던전석"));
                Assert.That(facts.text, Does.Contain("체력").And.Not.Contain("내구도"));
                var buildings = world.Facilities.Definitions.Where(d => d.CoreCapacity == 0).ToArray();
                Assert.That(buildings.All(d => d.Durability != null), Is.True);
                foreach (var building in buildings)
                {
                    if (building.Durability.MaterialCalculation is { } materials)
                    {
                        Assert.That(materials.BaseCapacity + materials.Materials.Sum(x => x.Contribution),
                            Is.EqualTo(building.Durability.Capacity), building.Id);
                        foreach (var term in materials.Materials)
                            Assert.That(term.Contribution, Is.EqualTo(term.PointsPerUnit * term.Units), building.Id);
                    }
                    if (building.Construction is not { } plan) continue;
                    Assert.That(plan.WorkCalculation.Sum(x => x.Seconds), Is.EqualTo(plan.Seconds).Within(1e-6), building.Id);
                    foreach (var step in plan.WorkCalculation)
                        Assert.That(step.BaseSeconds * step.MaterialMultiplier, Is.EqualTo(step.Seconds).Within(1e-6), building.Id);
                }
                foreach (string previous in new[] { "wooden-fire-cabinet", "restaurant-kitchen", "buffet-counter", "water-sprinkler" })
                {
                    var durability = buildings.Single(d => d.Id == previous).Durability;
                    Assert.That(durability.Capacity, Is.EqualTo(100), previous);
                    Assert.That(durability.UsesMaterialFuel, Is.False, previous);
                }
                Assert.That(world.Facilities.Definitions.Where(d => d.CoreCapacity > 0).All(d => d.Durability == null), Is.True);
                log.WriteLine($"Integrity {buildings.Length} ordinary, {world.Facilities.Definitions.Count - buildings.Length} cores, {buildings.Count(d => d.Durability.UsesMaterialFuel)} new fuel targets");
                SaveDemoGame("inspector-core.png");
                CheckTabs("재고");
                foreach(var f in SwitchTab("stock")) yield return f;
                SaveDemoGame("inspector-core-stock.png");
                Assert.That(root.Q("facility-upgrade").worldBound, Is.EqualTo(upgradeBounds));
                Assert.That(root.Q<Label>("facility-stock-capacity").text, Is.EqualTo("보관량   92 / 160"));
                var stock = root.Q("facility-stock-rows");
                Assert.That(stock.Children().Count(r => r.resolvedStyle.display == DisplayStyle.Flex), Is.EqualTo(4));
                Assert.That(stock.Children().Select(r => r.Q<Label>("stock-item-count").text), Is.EquivalentTo(new[]{"54","36","1","1"}));
                string coreId = tools.SelectedFacilityId;
                Assert.That(world.Facilities.TryDepositItem(coreId,"stone",3), Is.True);
                for (double until = Time.realtimeSinceStartupAsDouble + .35; Time.realtimeSinceStartupAsDouble < until;) yield return null;
                Assert.That(root.Q<Label>("facility-stock-capacity").text, Is.EqualTo("보관량   95 / 160"));
                Assert.That(Tab("stock").ClassListContains("tab-selected"), Is.True);
                Assert.That(world.Facilities.TryWithdrawItem(coreId,"stone",3), Is.True);
                foreach(var f in SwitchTab("stock",false)) yield return f;
                CheckTabs("재고");
                foreach(var f in SwitchTab("stock")) yield return f;
                var deposits = new System.Collections.Generic.List<string>();
                foreach (var item in world.Facilities.ItemIds)
                {
                    if (world.Facilities.TryDepositItem(coreId,item,1)) deposits.Add(item);
                    if (deposits.Count == 15) break;
                }
                for (double until = Time.realtimeSinceStartupAsDouble + .35; Time.realtimeSinceStartupAsDouble < until;) yield return null;
                SaveDemoGame("inspector-expanded-long.png");
                Assert.That(expansion.verticalScroller.highValue, Is.GreaterThan(0));
                Assert.That(expansion.worldBound.yMin, Is.GreaterThan(overview.worldBound.yMax));
                var centerOfStock = expansion.contentViewport.worldBound.center;
                using (var wheel = WheelEvent.GetPooled(new Event
                       { type = EventType.ScrollWheel, mousePosition = centerOfStock, delta = new Vector2(0, 1) }))
                    root.panel.Pick(centerOfStock).SendEvent(wheel);
                foreach(var f in DemoRunFrames(5)) yield return f;
                Assert.That(expansion.scrollOffset.y, Is.GreaterThan(0));
                Assert.That(list.scrollOffset.y, Is.EqualTo(0));
                Assert.That(root.Q("facility-upgrade").worldBound, Is.EqualTo(upgradeBounds));
                KeyState(Key.Escape);
                foreach(var f in DemoRunFrames(4)) yield return f;
                KeyState();
                foreach(var f in DemoRunFrames(4)) yield return f;
                CheckTabs("재고");
                foreach (string item in deposits) Assert.That(world.Facilities.TryWithdrawItem(coreId,item,1), Is.True, item);
                foreach(var f in SwitchTab("stock")) yield return f;
                Assert.That(expansion.scrollOffset.y, Is.EqualTo(0));
                log.WriteLine("PASS expansion above tabs, isolated wheel scroll, same-button toggle and Esc");
                Frame(66,25,7);
                foreach(var f in DemoRunFrames(6)) yield return f;
                foreach (string kind in new[] { "stonecutter", "processor", "area-lamp", "drinking-tank", "shop-shelf", "belt" })
                {
                    string instance = "inspect-" + kind;
                    string why = null;
                    int x = 69;
                    for (; x >= 59; x--)
                        if (world.Facilities.TryPlaceForSetup(instance,kind,new CellCoord(x,24),0,out why)) break;
                    Assert.That(x, Is.GreaterThanOrEqualTo(59), kind + " " + why);
                    foreach(var f in DemoRunFrames(7)) yield return f;
                    foreach(var f in Select(Point(x,24),Point(x,24))) yield return f;
                    for (int i = 0; i < 4 && tools.SelectedFacilityId != instance; i++)
                    {
                        DemoRunClick(root,"facility-next");
                        foreach(var f in DemoRunFrames(5)) yield return f;
                    }
                    Assert.That(tools.SelectedFacilityId, Is.EqualTo(instance));
                    Assert.That(host.Definition.Content.TryReadFacilityLabel(kind, out var facilityName, out _), Is.True);
                    Assert.That(root.Q<Label>("selection-summary").text, Is.EqualTo(facilityName));
                    Assert.That(facilityName, Does.Not.Contain("FacilityBlueprintSO"));
                    Assert.That(world.Facilities.TryGetSnapshot(instance, out var installed), Is.True);
                    double maximum = installed.Definition.Durability.Capacity;
                    Assert.That(facts.text, Does.Contain($"내구도  {maximum} / {maximum}"));
                    Assert.That(root.Q("maintenance-repair"), Is.Null);
                    log.WriteLine($"Durability {kind} {maximum}, combustible={installed.Definition.Combustion != null}");
                    switch (kind)
                    {
                        case "stonecutter":
                            DemoRunClick(root, "inspect-profile");
                            foreach (var f in DemoRunFrames(8)) yield return f;
                            var stats = CheckDetail();
                            Assert.That(stats.Q<Label>("stat-total").text, Is.EqualTo("210"));
                            Assert.That(stats.Query<Label>().ToList().Any(x => x.text == "+60"), Is.True);
                            Assert.That(stats.Query<Label>().ToList().Any(x => x.text == "+80"), Is.True);
                            SaveDemoGame("inspector-facility-stats.png");
                            DemoRunClick(root, "inspection-detail-close");
                            foreach (var f in DemoRunFrames(6)) yield return f;
                            CheckMaterialSave(instance, log);
                            CheckTabs("재고","생산","수리");
                            foreach(var f in SwitchTab("stock")) yield return f;
                            Assert.That(stock.Children().Any(r => r.resolvedStyle.display == DisplayStyle.Flex), Is.False);
                            foreach(var f in SwitchTab("production")) yield return f;
                            SaveDemoGame("inspector-production.png");
                            Assert.That(list.Q("facility-page-production").Contains(root.Q("production-settings")), Is.True);
                            Assert.That(root.Q("production-settings").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                            foreach (string command in new[] { "facility-production-add", "facility-production-cancel" })
                            {
                                var action = root.Q<Button>(command);
                                Assert.That(root.panel.Pick(action.worldBound.center), Is.SameAs(action), command);
                                LocalMapGesture(action,action.worldBound.center,action.worldBound.center);
                                foreach(var f in DemoRunFrames(8)) yield return f;
                                Assert.That(world.Facilities.ReadProductionQueue(instance).Count,
                                    Is.EqualTo(command == "facility-production-add" ? 1 : 0), command);
                                Assert.That(Tab("production").ClassListContains("tab-selected"), Is.True);
                            }
                            break;
                        case "processor":
                            CheckTabs("생산","수리");
                            CheckFacts("필요 전력", "공급률", "저장량", "0 / 8");
                            SaveDemoGame("inspector-processor-fluid.png");
                            foreach(var f in SwitchTab("repair")) yield return f;
                            Assert.That(expansion.Q("facility-page-repair").Contains(root.Q("maintenance-options")), Is.True);
                            foreach(var f in SwitchTab("production")) yield return f;
                            CheckFacts("필요 전력", "공급률", "저장량");
                            SaveDemoGame("inspector-processor-production.png");
                            foreach(var f in SwitchTab("production", false)) yield return f;
                            world.Facilities.ApplyBurnedFuel(instance, 15);
                            for (double until = Time.realtimeSinceStartupAsDouble + .35; Time.realtimeSinceStartupAsDouble < until;) yield return null;
                            Assert.That(facts.text, Does.Contain($"내구도  {maximum - 15} / {maximum}"));
                            var repair = root.Q<Button>("maintenance-repair");
                            Assert.That(repair, Is.Not.Null);
                            Assert.That(root.panel.Pick(repair.worldBound.center), Is.SameAs(repair));
                            SaveDemoGame("inspector-processor-damaged.png");
                            LocalMapGesture(repair, repair.worldBound.center, repair.worldBound.center);
                            foreach(var f in DemoRunFrames(6)) yield return f;
                            Assert.That(world.Construction.SiteSnapshots.Any(site => site.Id == instance &&
                                site.Kind == DungeonStory.World.Construction.ConstructionProjectKind.Repair), Is.True);
                            var cancelRepair = root.Q<Button>("maintenance-cancel");
                            Assert.That(cancelRepair, Is.Not.Null);
                            Assert.That(root.panel.Pick(cancelRepair.worldBound.center), Is.SameAs(cancelRepair));
                            SaveDemoGame("inspector-processor-repair.png");
                            LocalMapGesture(cancelRepair, cancelRepair.worldBound.center, cancelRepair.worldBound.center);
                            foreach(var f in DemoRunFrames(6)) yield return f;
                            Assert.That(world.Construction.SiteSnapshots.Any(site => site.Id == instance), Is.False);
                            Assert.That(world.Facilities.TryGetSnapshot(instance, out var cancelledRepair), Is.True);
                            Assert.That(cancelledRepair.Durability, Is.EqualTo(maximum - 15));
                            log.WriteLine("PASS player repair request and cancellation preserve damage");
                            break;
                        case "area-lamp":
                            Assert.That(installed.Definition.Combustion, Is.Null);
                            Assert.That(maximum, Is.EqualTo(60));
                            CheckTabs("수리");
                            CheckFacts("필요 전력", "공급률");
                            Assert.That(facts.text, Does.Not.Contain("저장량"));
                            SaveDemoGame("inspector-power.png");
                            break;
                        case "drinking-tank":
                            CheckTabs("수리");
                            CheckFacts("저장량", "비어 있음");
                            Assert.That(facts.text, Does.Not.Contain("공급률"));
                            Assert.That(world.Facilities.TryFillFluid(instance,"water",12,"spring","clean"), Is.True);
                            for (double until = Time.realtimeSinceStartupAsDouble + .35; Time.realtimeSinceStartupAsDouble < until;) yield return null;
                            CheckFacts("12 / 32", "물");
                            SaveDemoGame("inspector-fluid.png");
                            Assert.That(world.Facilities.TryDrainFluid(instance,"water",12), Is.True);
                            for (double until = Time.realtimeSinceStartupAsDouble + .35; Time.realtimeSinceStartupAsDouble < until;) yield return null;
                            CheckFacts("0 / 32", "비어 있음");
                            break;
                        case "shop-shelf":
                            CheckTabs("재고","판매","수리");
                            foreach(var f in SwitchTab("sales")) yield return f;
                            SaveDemoGame("inspector-sales.png");
                            Assert.That(root.Q("shelf-settings").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                            break;
                        case "belt":
                            CheckTabs("수리");
                            break;
                    }
                    Assert.That(world.TryRemove(instance,out _,out var failure), Is.True, failure.ToString());
                }
                log.WriteLine("PASS compact facility tabs on full-width backing, inline power, fluid fill and drain, stock updates, production, sales and transit storage exclusion");
                const string bed="multi-proof-bed";
                string error=null;
                bool placed=false;
                for (int x=60;x<70 && !placed;x++)
                    placed=world.Facilities.TryPlaceForSetup(bed,"bed",new CellCoord(x,24),0,out error);
                Assert.That(placed,Is.True,error);
                foreach(var f in DemoRunFrames(9)) yield return f;
                foreach(var f in Select(Point(59,27),Point(71,24))) yield return f;
                Assert.That(strip.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                SaveDemoGame("multi-building.png");
                CheckRows(7);
                Assert.That(Rows()[0], Is.EqualTo(("주민",world.Construction.Workforce.WorkerSnapshots.Count)));
                Count("demolish",1);
                Count("draft",world.Construction.Workforce.WorkerSnapshots.Count);
                foreach(var f in Press("demolish")) yield return f;
                Assert.That(world.Facilities.TryGetSnapshot(bed,out _),Is.False);
                CheckRows(6);
                Count("demolish",0);
                int residents=world.Construction.Workforce.WorkerSnapshots.Count;
                foreach(var f in Press("draft")) yield return f;
                Count("release",residents);
                Assert.That(world.Construction.Workforce.WorkerSnapshots.All(w=>world.CharacterOrderQuery.IsDrafted(w.Id)),Is.True);
                foreach(var f in Press("release")) yield return f;
                Count("draft",residents);
                Assert.That(world.Construction.Workforce.WorkerSnapshots.All(w=>!world.CharacterOrderQuery.IsDrafted(w.Id)),Is.True);
                log.WriteLine("PASS excavation and plan cancellation, draft/release, one building, core protected");
                Frame(53,25,17);
                foreach(var f in DemoRunFrames(6)) yield return f;
                foreach(var f in Select(Point(32,28), Point(74,23))) yield return f;
                SaveDemoGame("multi-list.png");
                Assert.That(Rows().Length, Is.GreaterThan(8));
                Assert.That(list.worldBound.height, Is.EqualTo(232f).Within(.5f));
                Assert.That(list.verticalScroller.highValue, Is.GreaterThan(0));
                Assert.That(list.verticalScroller.worldBound.width, Is.GreaterThan(0));
                CheckFrame(true);
                var ninth = rowsView.Children().ElementAt(8);
                Assert.That(ninth.worldBound.yMin, Is.GreaterThanOrEqualTo(list.contentViewport.worldBound.yMax - 1));
                Assert.That(rowsView.Contains(root.panel.Pick(ninth.worldBound.center)), Is.False, "overflow below list");
                var center = list.contentViewport.worldBound.center;
                using (var wheel = WheelEvent.GetPooled(new Event
                       { type = EventType.ScrollWheel, mousePosition = center, delta = new Vector2(0, 1) }))
                    root.panel.Pick(center).SendEvent(wheel);
                foreach(var f in DemoRunFrames(6)) yield return f;
                Assert.That(list.scrollOffset.y, Is.GreaterThan(0), "mouse wheel");
                list.scrollOffset = new Vector2(0, list.verticalScroller.highValue);
                foreach(var f in DemoRunFrames(8)) yield return f;
                Assert.That(list.scrollOffset.y, Is.GreaterThan(0));
                CheckFrame(true);
                var last = rowsView.Children().Last(r => r.resolvedStyle.display == DisplayStyle.Flex);
                Assert.That(last.worldBound.yMax, Is.LessThanOrEqualTo(list.contentViewport.worldBound.yMax + 1));
                Assert.That(list.Contains(root.panel.Pick(last.worldBound.center)), Is.True);
                Assert.That(rowsView.Contains(root.panel.Pick(rowsView.Children().First().worldBound.center)), Is.False);
                SaveDemoGame("multi-scrolled.png");
                foreach (var f in Escape()) yield return f;
                foreach(var f in DemoRunFrames(6)) yield return f;
                Assert.That(list.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                Assert.That(panel.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                log.WriteLine("PASS shared inspector bounds and dismissal across resources, residents, equipment, core and multiple selection");
                foreach(var f in Select(Point(43,27), Point(48,24))) yield return f;
                Assert.That(list.scrollOffset.y, Is.EqualTo(0));
                Assert.That(Rows(), Is.EqualTo(mixed));
                log.WriteLine("PASS selection groups, quantity and name order, live changes, scrolling and reset");
                DemoRunClick(root,"orders-open");
                foreach(var f in DemoRunFrames(6)) yield return f;
                Assert.That(panel.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q("orders-panel").resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
            }
            finally { InputSystem.RemoveDevice(keyboard); }
        }

        private static IEnumerable CheckOrderArea(VisualElement root,TextWriter log)
        {
            var camera=host.WorldCamera;
            var target=camera.targetTexture;
            var position=camera.transform.position;
            float size=camera.orthographicSize;
            var ground=host.World.Construction.Ground;
            var input=InputSystem.settings.editorInputBehaviorInPlayMode;
            var background=InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode=InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var mouse=InputSystem.AddDevice<Mouse>("OrderAreaQA");
            var label=root.Q<Label>("orders-preview-summary");
            var outline=root.Q("orders-area-preview");
            string YieldText(DungeonStory.World.Construction.GroundNodeSnapshot[] items) =>
                items.Length==1 ? string.Empty : string.Join("|",items.GroupBy(n=>n.Item)
                    .Select(g=>host.Definition.ItemDisplayName(g.Key)+" ×"+g.Sum(n=>n.Units)));
            IEnumerable Hover(CellCoord cell,string shot)
            {
                var point=ScreenPoint(cell);
                if (shot=="stone")
                {
                    var map=host.Coordinates;
                    var art=DungeonStory.World.Content.WorldSiteArtSO.Resolve(host.Definition.Appearance);
                    float foot=art.FloorWalkOffset * map.CellWidth / map.CellHeight;
                    point=camera.WorldToScreenPoint(map.CellToWorld.MultiplyPoint3x4(new Vector3(cell.X+.5f,cell.Y+foot+.1f,0)));
                }
                InputSystem.QueueStateEvent(mouse,new MouseState { position=point });
                foreach(var f in DemoRunFrames(5)) yield return f;
                Assert.That(outline.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex),shot+" hover");
                Assert.That(label.resolvedStyle.display,Is.EqualTo(DisplayStyle.None),shot+" hover");
                SaveDemoGame("hud-hover-"+shot+".png");
                InputSystem.QueueStateEvent(mouse,new MouseState { position=new Vector2(uiTarget.width*.5f,12) });
                foreach(var f in DemoRunFrames(4)) yield return f;
                Assert.That(outline.resolvedStyle.display,Is.EqualTo(DisplayStyle.None),shot+" toolbar");
                Assert.That(label.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                log.WriteLine($"PASS hover {shot} {cell} with outline only, hidden over toolbar");
            }
            void Click(string id) => DemoRunClick(root,"orders-"+id);
            Vector2 ScreenPoint(CellCoord cell)=>camera.WorldToScreenPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(cell.X+.5f,cell.Y+.5f,0)));
            IEnumerable CloseAndReopen(Vector2 point,bool dragging=false)
            {
                var state=new MouseState { position=point };
                if (dragging)
                {
                    state=state.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left);
                    InputSystem.QueueStateEvent(mouse,state);
                    foreach(var f in DemoRunFrames(4)) yield return f;
                    Assert.That(outline.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                    Assert.That(label.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                }
                InputSystem.QueueStateEvent(mouse,state.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Right));
                foreach(var f in DemoRunFrames(3)) yield return f;
                InputSystem.QueueStateEvent(mouse,new MouseState { position=point });
                foreach(var f in DemoRunFrames(3)) yield return f;
                Assert.That(label.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q("orders-panel").resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q<Label>("status").text,Is.Empty);
                Assert.That(root.Q("directed-menu").ClassListContains("directed-hidden"),Is.True);
                if (dragging) SaveDemoGame("hud-orders-dismissed.png");
                Click("open");
                foreach(var f in DemoRunFrames(4)) yield return f;
            }
            IEnumerable Drag(CellCoord a,CellCoord b,string expected,string shot=null)
            {
                var start=ScreenPoint(a); var end=ScreenPoint(b);
                log.WriteLine($"drag {a} .. {b}, screen {start} .. {end}, expected {expected}");
                InputSystem.QueueStateEvent(mouse,new MouseState { position=start }.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
                foreach(var f in DemoRunFrames(5)) yield return f;
                InputSystem.QueueStateEvent(mouse,new MouseState { position=end }.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
                foreach(var f in DemoRunFrames(7)) yield return f;
                log.WriteLine(label.text); log.Flush();
                if (shot!=null) SaveDemoGame(shot);
                Assert.That(outline.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex),"Drag outline");
                if (expected.Length==0)
                    Assert.That(label.resolvedStyle.display,Is.EqualTo(DisplayStyle.None),"Single target");
                else
                {
                    Assert.That(label.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex),"Drag label");
                    if (expected.Contains(" ×"))
                        CollectionAssert.AreEquivalent(expected.Split('|'),label.text.Split(new[]{"   ·   ","\n"},System.StringSplitOptions.None));
                    else Assert.That(label.text,Does.Contain(expected));
                    Assert.That(label.worldBound.yMax,Is.LessThanOrEqualTo(root.Q("orders-panel").worldBound.yMin));
                }
                InputSystem.QueueStateEvent(mouse,new MouseState { position=end });
                foreach(var f in DemoRunFrames(5)) yield return f;
                Assert.That(label.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
            }
            try
            {
                Assert.That(host.SimulationSpeed,Is.Zero);
                camera.targetTexture=uiTarget;
                if (OrderPreviewProof)
                    foreach (var f in CheckMultiSelect(root,log,mouse)) yield return f;
                var nodes=ground.NodeSnapshots.Where(n=>!n.ExcavatesTerrain && n.OrderedUnits==0 &&
                    host.World.Exploration.Read(n.Cell)==DungeonStory.World.Exploration.CellKnowledge.Visible &&
                    ground.OrderableHarvestUnits(n.Cell)>0).ToArray();
                var types=new[]{"source:grass","surface:berry-bush","surface:herb","surface:mushroom","surface:grain","surface:hive","source:wild-cave-mushroom",
                    "stone","harvest:ancient-core-fragment","harvest:loose-iron-ore"};
                log.WriteLine("Visible resources "+string.Join(" ",nodes.Select(n=>n.DefinitionId+"@"+n.Cell)));
                var gather=nodes.Where(n=>types.Contains(n.OrderGroup)).ToArray();
                var range=gather.Where(a=>a.OrderGroup=="surface:grain")
                    .Select(a=>gather.Where(n=>System.Math.Abs(n.Cell.X-a.Cell.X)<=11 && System.Math.Abs(n.Cell.Y-a.Cell.Y)<=3).ToArray())
                    .OrderByDescending(group=>group.Select(n=>n.OrderGroup).Distinct().Count()).ThenByDescending(group=>group.Length).First();
                Assert.That(range.Select(n=>n.OrderGroup).Distinct().Count(),Is.GreaterThanOrEqualTo(2));
                var first=new CellCoord(range.Min(n=>n.Cell.X)-1,range.Max(n=>n.Cell.Y)+2);
                var last=new CellCoord(range.Max(n=>n.Cell.X)+1,range.Min(n=>n.Cell.Y)-1);
                bool Inside(CellCoord c)=>c.X>=first.X && c.X<=last.X && c.Y<=first.Y && c.Y>=last.Y;
                void Frame()
                {
                    camera.orthographicSize=Mathf.Max(7,(last.X-first.X+6)*.33f,(first.Y-last.Y+2)*1.1f);
                    camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(
                        new Vector3((first.X+last.X)*.5f+.5f,(first.Y+last.Y)*.5f+1,-10));
                }
                void CheckOrders(System.Func<string,bool> chosen)
                {
                    foreach(var n in nodes.Where(n=>Inside(n.Cell)))
                    {
                        Assert.That(ground.TryReadNode(n.Cell,out var current),Is.True);
                        Assert.That(current.OrderedUnits,Is.EqualTo(chosen(n.DefinitionId) ? n.Units : 0),n.DefinitionId+" at "+n.Cell);
                    }
                }
                Frame();
                var gatherTile=root.Q<Button>("orders-gather");
                var center=gatherTile.worldBound.center;
                LocalMapGesture(gatherTile,center,center);
                foreach(var f in DemoRunFrames(9)) yield return f;
                Assert.That(gatherTile.ClassListContains("command-active"),Is.True,"Left click activates gathering");
                Assert.That(root.Q("orders-filters").resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                Assert.That(gatherTile.Q<Image>(className:"order-filter-badge").userData,Is.EqualTo("filter-idle"));
                foreach(var f in OpenOrderFilters(root,"gather")) yield return f;
                SaveDemoGame("hud-filter-popup.png");
                var hits=gather.Where(n=>Inside(n.Cell)).ToArray();
                Assert.That(root.Q("orders-filter-surface:boulder"),Is.Null);
                Assert.That(root.Q("orders-filter-surface:river-fish"),Is.Null);
                var list=root.Q<ScrollView>("orders-filter-list").contentViewport.worldBound;
                foreach(var (key,title) in new[]{("stone","돌"),("harvest:ancient-core-fragment","암반 핵 파편")})
                {
                    var row=root.Q<Button>("orders-filter-"+key);
                    Assert.That(row,Is.Not.Null,key);
                    Assert.That(row.Q<Label>().text,Is.EqualTo(title));
                    Assert.That(row.ClassListContains("order-filter-on"),Is.True,key);
                    Assert.That(list.Contains(row.worldBound.center),Is.True,key);
                }
                foreach(var k in hits.Select(n=>n.OrderGroup).Distinct())
                    Assert.That(root.Q<Button>("orders-filter-"+k).ClassListContains("order-filter-on"),Is.True,k);
                foreach(var f in CloseOrderFilters(root)) yield return f;
                foreach(var f in Hover(hits[0].Cell,"gather")) yield return f;
                CheckOrders(_=>false);
                foreach(var f in Drag(first,last,YieldText(hits),"hud-preview.png")) yield return f;
                CheckOrders(id=>hits.Any(n=>n.DefinitionId==id));
                foreach(var f in Drag(last,first,"지정할 대상 없음")) yield return f;
                foreach(var f in Drag(hits[0].Cell,hits[0].Cell,"이미 작업 지정됨")) yield return f;
                Assert.That(root.Q("orders-panel").resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                CheckOrders(id=>hits.Any(n=>n.DefinitionId==id));
                Click("cancel");
                foreach(var f in Drag(first,last,hits.Length+"건")) yield return f;
                CheckOrders(_=>false);
                var plantRange=(first,last);
                void FrameTargets(string source,params System.Func<string,bool>[] companions)
                {
                    Assert.That(nodes.Any(n=>n.DefinitionId==source),Is.True,"Expected visible, orderable "+source);
                    var origin=nodes.First(n=>n.DefinitionId==source).Cell;
                    var cells=companions.Select(include=>nodes.Where(n=>include(n.DefinitionId))
                        .OrderBy(n=>Mathf.Abs(n.Cell.X-origin.X)+Mathf.Abs(n.Cell.Y-origin.Y))
                        .First().Cell).Append(origin).ToArray();
                    first=new CellCoord(Mathf.Max(0,cells.Min(c=>c.X)-1),Mathf.Min(host.World.Grid.Height-1,cells.Max(c=>c.Y)+2));
                    last=new CellCoord(Mathf.Min(host.World.Grid.Width-1,cells.Max(c=>c.X)+1),Mathf.Max(0,cells.Min(c=>c.Y)-1));
                    Frame();
                }
                IEnumerable VerifyHarvest(System.Func<string,bool> chosen,string shot)
                {
                    // GridCameraNavigation snaps the new framing to a supported zoom before pointer projection.
                    foreach (var f in DemoRunFrames(2)) yield return f;
                    var expected=nodes.Where(n=>Inside(n.Cell) && chosen(n.DefinitionId)).ToArray();
                    Assert.That(expected.Length,Is.Positive,shot);
                    foreach(var f in Hover(expected[0].Cell,shot)) yield return f;
                    CheckOrders(_=>false);
                    foreach(var f in Drag(first,last,YieldText(expected),"hud-preview-"+shot+".png")) yield return f;
                    CheckOrders(chosen);
                    Click("cancel");
                    foreach(var f in Drag(first,last,expected.Length+"건")) yield return f;
                    CheckOrders(_=>false);
                }
                IEnumerable VerifySingleFilter(string tool,string key,string title,string icon,System.Func<string,bool> chosen)
                {
                    foreach(var f in OpenOrderFilters(root,tool)) yield return f;
                    Assert.That(root.Q<Button>("orders-filter-all").ClassListContains("order-filter-on"),Is.True);
                    var row=root.Q<Button>("orders-filter-"+key);
                    Assert.That(row,Is.Not.Null,key);
                    Assert.That(row.Q<Label>().text,Is.EqualTo(title));
                    Assert.That(row.Q<Image>().userData,Is.EqualTo(icon));
                    Assert.That(root.Q("orders-filter-surface:fishing"),Is.Null);
                    Assert.That(root.Q("orders-filter-surface:quiet-bank"),Is.Null);
                    Click("filter-all");
                    var at=row.worldBound.center;
                    Assert.That(root.panel.Pick(at),Is.SameAs(row));
                    LocalMapGesture(row,at,at);
                    foreach(var f in DemoRunFrames(4)) yield return f;
                    Assert.That(row.ClassListContains("order-filter-on"),Is.True,key);
                    Assert.That(root.Q<Button>("orders-filter-all").ClassListContains("order-filter-on"),Is.False);
                    SaveDemoGame("hud-filter-"+icon+".png");
                    foreach(var f in CloseOrderFilters(root,true)) yield return f;
                    foreach(var f in VerifyHarvest(chosen,icon)) yield return f;
                    var matches=nodes.Where(n=>Inside(n.Cell) && chosen(n.DefinitionId)).ToArray();
                    if (matches.Length==1)
                    {
                        var cell=matches[0].Cell;
                        Click(tool);
                        foreach(var f in Drag(cell,cell,string.Empty,"hud-single-"+icon+".png")) yield return f;
                        CheckOrders(chosen);
                        Click("cancel");
                        foreach(var f in Drag(cell,cell,"1건")) yield return f;
                        CheckOrders(_=>false);
                        log.WriteLine($"PASS single {icon} press, confirmation and cancellation");
                    }
                    foreach(var f in OpenOrderFilters(root,tool)) yield return f;
                    var retained=root.Q("orders-filter-list").Query<Button>(className:"order-filter-on").ToList();
                    Assert.That(retained.Select(button=>button.name),Is.EqualTo(new[]{"orders-filter-"+key}));
                    Click("filter-all");
                    foreach(var f in CloseOrderFilters(root,true)) yield return f;
                }
                bool Plant(string id)=>gather.Any(n=>n.DefinitionId==id && n.OrderGroup!="stone" && !n.OrderGroup.StartsWith("harvest:"));
                FrameTargets("stone",id=>id=="surface:boulder",Plant);
                var rocks=gather.Where(n=>Inside(n.Cell) && n.OrderGroup=="stone").ToArray();
                Assert.That(rocks.Any(n=>n.DefinitionId=="stone"),Is.True);
                Assert.That(rocks.Any(n=>n.DefinitionId=="surface:boulder"),Is.True);
                Assert.That(rocks.Where(n=>n.DefinitionId=="surface:boulder").Min(n=>n.Units),
                    Is.GreaterThan(rocks.Where(n=>n.DefinitionId=="stone").Max(n=>n.Units)));
                Assert.That(gather.Any(n=>Inside(n.Cell) && Plant(n.DefinitionId)),Is.True);
                Click("gather");
                foreach(var f in VerifyHarvest(id=>gather.Any(n=>n.DefinitionId==id),"gather")) yield return f;
                foreach(var f in VerifySingleFilter("gather","stone","돌","stone",id=>id=="stone" || id=="surface:boulder")) yield return f;
                log.WriteLine("PASS one stone filter includes small stones and larger boulders, excludes plants, matches preview and survives cancellation");

                const string fish="surface:river-fish";
                bool Animal(string id)=>id=="surface:deer" || id=="surface:rabbit" || id=="surface:boar";
                FrameTargets(fish,Animal);
                Click("hunt");
                foreach(var f in VerifyHarvest(id=>Animal(id) || id==fish,"hunt")) yield return f;
                foreach(var f in VerifySingleFilter("hunt",fish,"물고기","fish",id=>id==fish)) yield return f;
                log.WriteLine("PASS hunting includes animals and fish, fish-only filter excludes animals, matches preview and survives cancellation");

                (first,last)=plantRange;
                Frame();
                foreach(var f in OpenOrderFilters(root,"gather")) yield return f;
                Click("filter-all");
                const string only="surface:grain";
                Click("filter-"+only);
                foreach(var f in DemoRunFrames(5)) yield return f;
                Assert.That(root.Q("orders-filters").resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                Assert.That(root.Q<Button>("orders-filter-"+only).ClassListContains("order-filter-on"),Is.True);
                SaveDemoGame("hud-filter-selected.png");
                foreach(var f in CloseOrderFilters(root,true)) yield return f;
                var funnel=gatherTile.Q<Image>(className:"order-filter-badge");
                Assert.That(funnel.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                Assert.That(funnel.worldBound.width,Is.GreaterThan(0));
                Assert.That(funnel.userData,Is.EqualTo("filter"));
                using(var over=PointerOverEvent.GetPooled(new Event {type=EventType.MouseMove,mousePosition=funnel.worldBound.center}))
                { over.target=funnel; funnel.SendEvent(over); }
                Assert.That(funnel.userData,Is.EqualTo("filter-hover"));
                using(var leave=PointerOutEvent.GetPooled()) { leave.target=funnel; funnel.SendEvent(leave); }
                Assert.That(funnel.userData,Is.EqualTo("filter"));
                Click("log");
                foreach(var f in DemoRunFrames(3)) yield return f;
                var badgeCenter=funnel.worldBound.center;
                var badgeHit=root.panel.Pick(badgeCenter);
                Assert.That(badgeHit,Is.SameAs(funnel),"The visible funnel must receive its own click");
                LocalMapGesture(badgeHit,badgeCenter,badgeCenter);
                foreach(var f in DemoRunFrames(5)) yield return f;
                Assert.That(gatherTile.ClassListContains("command-active"),Is.True);
                CheckOrderOverlayBounds(root,root.Q("orders-filters"),badgeCenter);
                Assert.That(root.Q<Button>("orders-filter-"+only).ClassListContains("order-filter-on"),Is.True);
                Assert.That(root.Q<Button>("orders-filter-all").ClassListContains("order-filter-on"),Is.False);
                SaveDemoGame("hud-filter-left-click.png");
                CheckFunnelPixels(root,funnel,new Color32(227,173,96,255),"Selected gold");
                log.WriteLine("PASS rendered funnel colors silver / white / gold");
                var option=root.Q<Button>("orders-filter-"+only).worldBound.center;
                LocalMapGesture(root.panel.Pick(option),option,option,1);
                foreach(var f in DemoRunFrames(4)) yield return f;
                Assert.That(root.Q("orders-filters").resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q("orders-panel").resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                Assert.That(gatherTile.ClassListContains("command-active"),Is.True);
                SaveDemoGame("hud-filter-dismissed.png");
                LocalMapGesture(root.panel.Pick(center),center,center);
                foreach(var f in DemoRunFrames(3)) yield return f;
                Assert.That(root.Q("orders-filters").resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                foreach(var f in OpenOrderFilters(root,"gather")) yield return f;
                Assert.That(root.Q<Button>("orders-filter-"+only).ClassListContains("order-filter-on"),Is.True);
                Assert.That(root.Q<Button>("orders-filter-all").ClassListContains("order-filter-on"),Is.False);
                // Move the UI pointer back to the map as well as the separate world-input mouse.
                foreach(var f in CloseOrderFilters(root,true)) yield return f;
                log.WriteLine("PASS funnel left click opens filter, right click dismisses only the filter and retains targets, tile left click stays direct");
                var selected=hits.Where(n=>n.OrderGroup==only).ToArray();
                Assert.That(selected.Length,Is.InRange(1,hits.Length-1));
                foreach(var f in Drag(first,last,YieldText(selected),"hud-filter.png")) yield return f;
                CheckFunnelPixels(root,funnel,new Color32(227,173,96,255),"Gold after leaving menu");
                CheckOrders(id=>selected.Any(n=>n.DefinitionId==id));
                Click("cancel");
                foreach(var f in Drag(first,last,selected.Length+"건")) yield return f;
                CheckOrders(_=>false);
                Click("gather");
                var other=hits.First(n=>n.OrderGroup!=only).Cell;
                foreach(var f in Drag(other,other,"필터에서 제외됨")) yield return f;
                Assert.That(root.Q("orders-panel").resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                var empty=hits.Select(n=>new CellCoord(n.Cell.X,n.Cell.Y+1))
                    .First(c=>host.World.Exploration.Read(c)==DungeonStory.World.Exploration.CellKnowledge.Visible &&
                        host.World.Grid.GetPlacements(c).Count==0 && !ground.TryReadNode(c,out _));
                foreach(var f in Drag(empty,empty,"지정할 대상 없음")) yield return f;
                var panel=root.Q("orders-panel");
                Assert.That(panel.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                Assert.That(gatherTile.ClassListContains("command-active"),Is.True);
                foreach(var f in CloseAndReopen(ScreenPoint(selected[0].Cell),true)) yield return f;
                CheckOrders(_=>false);
                var blank=ScreenPoint(empty);
                InputSystem.QueueStateEvent(mouse,new MouseState { position=blank }.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
                foreach(var f in DemoRunFrames(3)) yield return f;
                InputSystem.QueueStateEvent(mouse,new MouseState { position=blank });
                foreach(var f in DemoRunFrames(3)) yield return f;
                Assert.That(panel.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                foreach(var f in CloseAndReopen(blank)) yield return f;
                foreach(var at in new[]{center,badgeCenter})
                {
                    var picked=root.panel.Pick(at);
                    Assert.That(root.Q("orders-gather").Contains(picked) || root.Q("orders-gather")==picked,Is.True);
                    LocalMapGesture(picked,at,at,1);
                    foreach(var f in DemoRunFrames(4)) yield return f;
                    Assert.That(panel.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                    Assert.That(root.Q("orders-filters").resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                    var reopen=root.Q<Button>("orders-open").worldBound.center;
                    LocalMapGesture(root.panel.Pick(reopen),reopen,reopen);
                    foreach(var f in DemoRunFrames(4)) yield return f;
                    Assert.That(panel.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                }
                Assert.That(root.Q("orders-gather").Q<Image>(className:"order-filter-badge").userData,Is.EqualTo("filter"));
                foreach(var f in OpenOrderFilters(root,"gather")) yield return f;
                Assert.That(root.Q<Button>("orders-filter-"+only).ClassListContains("order-filter-on"),Is.True);
                Assert.That(root.Q<Button>("orders-filter-all").ClassListContains("order-filter-on"),Is.False);
                foreach(var f in CloseOrderFilters(root,true)) yield return f;
                log.WriteLine("PASS idle/active blank left clicks keep orders, right on world, tile and funnel closes, interrupted drag creates no jobs");
                var trees=nodes.Where(n=>n.OrderGroup=="wood").ToArray();
                var tree=trees.OrderByDescending(t=>nodes.Count(n=>System.Math.Abs(n.Cell.X-t.Cell.X)<=9 &&
                    System.Math.Abs(n.Cell.Y-t.Cell.Y)<=3 && (n.OrderGroup=="wood" || n.OrderGroup=="surface:sapling" ||
                    n.OrderGroup=="surface:stump" || n.OrderGroup=="surface:bare-bush"))).First();
                first=new CellCoord(System.Math.Max(0,tree.Cell.X-9),tree.Cell.Y+3);
                last=new CellCoord(System.Math.Min(host.World.Grid.Width-1,tree.Cell.X+9),tree.Cell.Y-3);
                Frame();
                foreach(var f in OpenOrderFilters(root,"log")) yield return f;
                foreach(var k in new[]{"surface:sapling","surface:stump","surface:bare-bush"})
                    Assert.That(root.Q<Button>("orders-filter-"+k),Is.Null,k);
                foreach(var f in CloseOrderFilters(root)) yield return f;
                var logs=trees.Where(n=>Inside(n.Cell)).ToArray();
                foreach(var f in Hover(tree.Cell,"log")) yield return f;
                foreach(var f in Drag(first,last,YieldText(logs),"hud-logging.png")) yield return f;
                CheckOrders(id=>logs.Any(n=>n.DefinitionId==id));
                Click("cancel");
                foreach(var f in Drag(first,last,logs.Length+"건")) yield return f;
                CheckOrders(_=>false);
                log.WriteLine("PASS real drag, count, multi-source, duplicate, single filter, logging, cancel");
                foreach(var f in OpenOrderFilters(root,"clear")) yield return f;
                foreach(var k in new[]{"surface:sapling","surface:stump","surface:bare-bush"})
                    Assert.That(root.Q<Button>("orders-filter-"+k),Is.Not.Null,k);
                Assert.That(root.Q<Button>("orders-filter-wood"),Is.Null);
                foreach(var f in CloseOrderFilters(root)) yield return f;
                first=last=tree.Cell;
                bool allowed=host.World.Exploration.IsWorkAllowed(first);
                foreach(var f in OpenOrderFilters(root,"work-area")) yield return f;
                Click(allowed ? "filter-hold" : "filter-allow");
                foreach(var f in CloseOrderFilters(root)) yield return f;
                foreach(var f in Drag(first,last,"1칸")) yield return f;
                Assert.That(host.World.Exploration.IsWorkAllowed(first),Is.EqualTo(!allowed));
                foreach(var f in OpenOrderFilters(root,"work-area")) yield return f;
                Click(allowed ? "filter-allow" : "filter-hold");
                foreach(var f in CloseOrderFilters(root)) yield return f;
                foreach(var f in Drag(first,last,"1칸")) yield return f;
                Assert.That(host.World.Exploration.IsWorkAllowed(first),Is.EqualTo(allowed));

                var view=host.World.Exploration;
                var dig=ground.NodeSnapshots.Where(n=>n.ExcavatesTerrain && view.Read(n.Cell)==DungeonStory.World.Exploration.CellKnowledge.Visible
                    && !ground.HasExcavationPlan(n.Cell) && ground.OrderableHarvestUnits(n.Cell)>0).ToArray();
                first=dig.Select(n=>n.Cell).OrderBy(c=>Mathf.Abs(c.X-host.World.Grid.Width/2))
                    .First(c=>dig.Any(n=>n.Cell.X==c.X+1 && n.Cell.Y==c.Y));
                last=new CellCoord(first.X+1,first.Y);
                Frame();
                Click("excavate");
                foreach(var f in DemoRunFrames(5)) yield return f;
                foreach(var f in Hover(first,"dig")) yield return f;
                var rocksToDig=dig.Where(n=>Inside(n.Cell)).ToArray();
                Assert.That(rocksToDig.Length,Is.EqualTo(2));
                foreach(var f in Drag(first,last,YieldText(rocksToDig),"hud-preview-dig.png")) yield return f;
                foreach (var rock in rocksToDig)
                {
                    Assert.That(ground.TryReadNode(rock.Cell,out var current),Is.True);
                    bool pending=ground.HasExcavationPlan(rock.Cell);
                    log.WriteLine($"Excavation {rock.Cell} plan={pending} ordered={current.OrderedUnits} units={current.Units}");
                    Assert.That(ground.CanCancelHarvest(rock.Cell,false,true),Is.True);
                    Assert.That(current.OrderedUnits,Is.EqualTo(pending ? 0 : rock.Units));
                }
                Click("cancel");
                foreach(var f in Drag(first,last,"2건")) yield return f;
                foreach (var rock in rocksToDig)
                {
                    Assert.That(ground.HasExcavationPlan(rock.Cell),Is.False);
                    Assert.That(ground.TryReadNode(rock.Cell,out var current),Is.True);
                    Assert.That(current.OrderedUnits,Is.Zero);
                    Assert.That(current.Units,Is.EqualTo(rock.Units));
                }
                log.WriteLine("PASS visible excavation yield, confirmation and cancellation");
                bool Hidden(CellCoord cell)=>view.Read(cell)==DungeonStory.World.Exploration.CellKnowledge.Unknown;
                first=Enumerable.Range(12,host.World.Grid.Width-24).Select(x=>new CellCoord(x,8))
                    .First(c=>Hidden(c) && Hidden(new CellCoord(c.X+1,c.Y)));
                last=new CellCoord(first.X+1,first.Y);
                Frame();
                Click("survey");
                foreach(var f in DemoRunFrames(6)) yield return f;
                foreach(var f in Drag(first,last,"미탐험 지역 조사  2칸")) yield return f;
                var queued=new System.Collections.Generic.List<(string OrderId,CellCoord Cell)>();
                view.CopySurveyTargets(queued);
                Assert.That(queued.Count(x=>Inside(x.Cell)),Is.EqualTo(2));
                foreach(var f in Drag(last,first,"지정할 대상 없음")) yield return f;
                Click("excavate");
                foreach(var f in Hover(first,"excavate")) yield return f;
                Assert.That(Hidden(first) && !ground.HasExcavationPlan(first),Is.True);
                foreach(var f in Drag(first,last,"시야 밖 굴착 계획  2칸")) yield return f;
                Assert.That(label.text,Does.Not.Contain("예상"));
                Assert.That(ground.HasExcavationPlan(first) && ground.HasExcavationPlan(last),Is.True);
                foreach(var f in OpenOrderFilters(root,"cancel")) yield return f;
                Click("filter-all"); Click("filter-survey");
                foreach(var f in CloseOrderFilters(root)) yield return f;
                foreach(var f in Drag(last,last,"조사 요청 1건")) yield return f;
                queued.Clear(); view.CopySurveyTargets(queued);
                Assert.That(queued.Any(x=>Inside(x.Cell)),Is.False);
                Assert.That(ground.HasExcavationPlan(first) && ground.HasExcavationPlan(last),Is.True);
                foreach(var f in OpenOrderFilters(root,"cancel")) yield return f;
                Click("filter-all");
                foreach(var f in CloseOrderFilters(root)) yield return f;
                foreach(var f in Drag(first,last,"2건")) yield return f;
                Assert.That(ground.HasExcavationPlan(first) || ground.HasExcavationPlan(last),Is.False);
                var cancelBadge=root.Q<Button>("orders-cancel").Q<Image>(className:"order-filter-badge");
                Assert.That(cancelBadge.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                Assert.That(cancelBadge.userData,Is.EqualTo("filter-idle"));
                Assert.That(Hidden(first) && Hidden(last),Is.True);
                foreach(var f in CloseAndReopen(ScreenPoint(first))) yield return f;
                Assert.That(Hidden(first),Is.True);
                log.WriteLine("PASS right click on unexplored terrain dismisses orders without revealing it");
                log.WriteLine("PASS clearing filters, work zone, survey overlap, filtered cancellation, concealed excavation");
                if (OrderPreviewProof)
                {
                    Click("open");
                    foreach (var f in DemoRunFrames(6)) yield return f;
                    // Finish with live simulation after the initial-map checks that require a paused world.
                    var fishTarget=ground.NodeSnapshots.First(n=>n.Swims && n.Cell.X==72);
                    first=new CellCoord(fishTarget.Cell.X,fishTarget.Cell.Y+1);
                    last=fishTarget.Cell;
                    Frame();
                    foreach (var f in DemoRunFrames(6)) yield return f;
                    InputSystem.QueueStateEvent(mouse,new MouseState {position=ScreenPoint(first)}.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
                    foreach(var f in DemoRunFrames(3)) yield return f;
                    InputSystem.QueueStateEvent(mouse,new MouseState {position=ScreenPoint(last)}.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
                    foreach(var f in DemoRunFrames(3)) yield return f;
                    InputSystem.QueueStateEvent(mouse,new MouseState {position=ScreenPoint(last)});
                    foreach(var f in DemoRunFrames(7)) yield return f;
                    Assert.That(root.Q("multi-hunt").resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                    var moved=fishTarget;
                    for(int i=0;i<180 && moved.Cell==fishTarget.Cell;i++)
                    {
                        host.World.Tick(.1,host.EnvironmentInputs);
                        Assert.That(ground.TryReadWildlife(fishTarget.Wildlife.Id,out moved),Is.True);
                        if(i%8==0) yield return null;
                    }
                    Assert.That(moved.Cell,Is.Not.EqualTo(fishTarget.Cell));
                    foreach(var f in DemoRunFrames(9)) yield return f;
                    var action=root.Q<Button>("multi-hunt");
                    Assert.That(root.panel.Pick(action.worldBound.center),Is.SameAs(action));
                    LocalMapGesture(action,action.worldBound.center,action.worldBound.center);
                    foreach(var f in DemoRunFrames(6)) yield return f;
                    Assert.That(ground.TryReadWildlife(fishTarget.Wildlife.Id,out moved) && moved.OrderedUnits>0,Is.True);
                    Assert.That(ground.NodeSnapshots.Where(n=>n.Swims && n.Wildlife.Id!=fishTarget.Wildlife.Id).All(n=>n.OrderedUnits==0),Is.True);
                    log.WriteLine($"PASS moving fish followed by identity {fishTarget.Cell} -> {moved.Cell}");
                    DemoRunClick(root,"multi-cancel");
                    Assert.That(ground.TryReadWildlife(fishTarget.Wildlife.Id,out moved) && moved.OrderedUnits==0,Is.True);
                    foreach (var f in CheckLoggingAction(root, log, trees)) yield return f;
                }
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
                InputSystem.settings.backgroundBehavior=background;
                InputSystem.settings.editorInputBehaviorInPlayMode=input;
                camera.targetTexture=target; camera.transform.position=position; camera.orthographicSize=size;
            }
        }

        private static IEnumerable CheckLoggingAction(VisualElement root, TextWriter log, GroundNodeSnapshot[] trees)
        {
            var world = host.World;
            var ground = world.Construction.Ground;
            var workers = world.Construction.Workforce.WorkerSnapshots;
            // Pick a nearby tree outside immediate reach so the same order exercises both labels.
            var tree = trees.Where(n => world.Exploration.IsWorkAllowed(n.Cell) && ground.OrderableHarvestUnits(n.Cell) > 0)
                .Select(n => (node: n, distance: workers.Min(w => Mathf.Abs(w.Cell.X - n.Cell.X) + Mathf.Abs(w.Cell.Y - n.Cell.Y))))
                .Where(x => x.distance > 1).OrderBy(x => x.distance).First().node;
            string name = host.Definition.Content.HarvestDisplayName(tree.DefinitionId);
            Assert.That(ground.TryOrderHarvest(tree.Cell, ground.OrderableHarvestUnits(tree.Cell)), Is.True);
            string selected = null;
            for (int tick = 0; tick < 1200; tick++)
            {
                world.Tick(.1, host.EnvironmentInputs);
                if (tick % 8 == 0) yield return null;
                var logger = workers.FirstOrDefault(w => w.Stage == ConstructionWorkerStage.Harvesting && w.GroundPickupCell == tree.Cell);
                if (logger.Id == null || logger.PreparingSupplies || logger.TakingFieldMeal) continue;
                bool moving = logger.NextCell.HasValue;
                if (moving)
                {
                    if (selected != null || logger.TravelFraction <= 0) continue;
                    selected = logger.Id;
                    DemoRunClick(root, "colonist-" + selected);
                }
                else
                {
                    // Keep the inspector open until a real yield proves the worker is chopping.
                    if (!ground.TryReadNode(tree.Cell, out var current) || current.Units >= tree.Units) continue;
                    Assert.That(logger.Id, Is.EqualTo(selected), "The selected resident should reach the tree.");
                }
                host.WorldCamera.orthographicSize = Mathf.Max(5, Mathf.Abs(logger.Cell.X - tree.Cell.X) * .75f);
                host.WorldCamera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(
                    new Vector3((logger.Cell.X + tree.Cell.X) * .5f + .5f, tree.Cell.Y + 2, -10));
                for (double until = Time.realtimeSinceStartupAsDouble + .35; Time.realtimeSinceStartupAsDouble < until;) yield return null;
                CheckResidentOverview(root, selected);
                string action = root.Q<Label>("character-action").text;
                log.WriteLine($"Resident {selected} cell={logger.Cell} next={logger.NextCell} tree={tree.Cell} action={action}");
                Assert.That(action, Does.Contain(name).And.Contain("벌목"));
                Assert.That(action, Does.Contain(moving ? "이동 중" : "벌목 중"));
                SaveDemoGame(moving ? "inspector-resident-moving.png" : "inspector-resident-logging.png");
                if (!moving) yield break;
            }
            Assert.Fail($"No resident completed the approach and first harvest at {tree.Cell}. Selected resident {selected}.");
        }

        private static IEnumerable CaptureLocalMap(VisualElement root,TextWriter log)
        {
            var world=host.World;
            var camera=host.WorldCamera.transform;
            var before=camera.position;
            var view=root.Q("local-map-viewport");
            var chart=root.Q("local-map-chart");
            var layer=root.Q("local-map-layer");
            Assert.That(view.worldBound.height,Is.GreaterThan(50));
            Assert.That(view.worldBound.yMax,Is.LessThan(root.Q("hud-alerts").worldBound.yMin));
            void CheckIcons(VisualElement bar)
            {
                var buttons=bar.Query<Button>().ToList();
                Assert.That(buttons.Count,Is.GreaterThan(0));
                float previous=bar.worldBound.xMin;
                foreach (var control in buttons)
                {
                    Assert.That(control.text,Is.Null.Or.Empty,control.name);
                    Assert.That(control.tooltip,Is.Not.Empty,control.name);
                    Assert.That(control.Q(className:"map-glyph").worldBound.width,Is.GreaterThanOrEqualTo(16),control.name);
                    Assert.That(control.worldBound.xMin,Is.GreaterThanOrEqualTo(previous-1),control.name);
                    Assert.That(control.worldBound.xMax,Is.LessThanOrEqualTo(bar.worldBound.xMax+1),control.name);
                    previous=control.worldBound.xMax;
                }
            }
            void Enter(Button button)
            {
                using var evt=PointerEnterEvent.GetPooled();
                evt.target=button;
                button.SendEvent(evt);
            }
            void Leave(Button button)
            {
                using var evt=PointerLeaveEvent.GetPooled();
                evt.target=button;
                button.SendEvent(evt);
            }
            var mini=root.Q("local-map-mini");
            var openMap=root.Q<Button>("local-map-open");
            var fold=mini.Q<Button>("mini-fold");
            var smaller=mini.Q<Button>("mini-out");
            var larger=mini.Q<Button>("mini-in");
            void CheckInset()
            {
                var bounds=view.worldBound;
                var controls=new[] { openMap,fold,smaller,larger };
                foreach(var button in controls)
                {
                    var box=button.worldBound;
                    Assert.That(button.text,Is.Null.Or.Empty,button.name);
                    Assert.That(button.tooltip,Is.Not.Empty,button.name);
                    Assert.That(button.Q(className:"map-glyph").worldBound.width,Is.GreaterThanOrEqualTo(16),button.name);
                    Assert.That(bounds.Contains(box.min) && bounds.Contains(box.max),Is.True,button.name);
                    Assert.That(controls.Any(b=>b!=button && b.worldBound.Overlaps(box)),Is.False,button.name);
                    Assert.That(root.panel.Pick(box.center),Is.SameAs(button),button.name);
                }
                Assert.That(openMap.worldBound.center.x,Is.LessThan(bounds.center.x));
                Assert.That(fold.worldBound.center.x,Is.GreaterThan(bounds.center.x));
                Assert.That(openMap.worldBound.yMax,Is.LessThan(bounds.center.y));
                Assert.That(fold.worldBound.yMax,Is.LessThan(bounds.center.y));
                Assert.That(smaller.worldBound.xMin,Is.GreaterThan(bounds.center.x));
                Assert.That(smaller.worldBound.xMax,Is.LessThanOrEqualTo(larger.worldBound.xMin));
                Assert.That(smaller.worldBound.yMin,Is.GreaterThan(bounds.center.y));
                Assert.That(larger.worldBound.yMin,Is.GreaterThan(bounds.center.y));
            }
            CheckInset();
            void CheckSymbol(Button button, string key)
            {
                Assert.That(button.Q<Image>(className:"hud-symbol").userData, Is.EqualTo(key), button.name);
                Assert.That(button.resolvedStyle.backgroundColor.a, Is.Zero, button.name);
                Assert.That(button.resolvedStyle.borderTopColor.a, Is.Zero, button.name);
            }
            IEnumerable CheckHover(Button button, string key, string help, string file)
            {
                CheckSymbol(button,key);
                var symbol = button.Q<Image>(className:"hud-symbol");
                var idleUv = symbol.uv;
                Enter(button);
                foreach (var f in DemoRunFrames(3)) yield return f;
                var tip = mini.Q<Label>("map-hint");
                Assert.That(tip.text,Does.Contain(help));
                Assert.That(tip.worldBound.width,Is.GreaterThan(15));
                CheckSymbol(button,key+"-hover");
                Assert.That(symbol.uv, Is.Not.EqualTo(idleUv));
                if (button == larger || button == smaller)
                {
                    Assert.That(tip.worldBound.xMax,Is.LessThan(smaller.worldBound.xMin));
                    Assert.That(tip.worldBound.yMax,Is.LessThanOrEqualTo(view.worldBound.yMax));
                }
                SaveDemoGame(file);
                Leave(button);
                CheckSymbol(button,key);
                Assert.That(symbol.uv, Is.EqualTo(idleUv));
            }
            SaveDemoGame("map-mini.png");
            foreach (var f in CheckHover(openMap,"map-open","[M]","map-mini-open-hover.png")) yield return f;
            var miniPoint=view.worldBound.center+Vector2.right*35;
            LocalMapGesture(view,miniPoint,miniPoint);
            float oldWidth=view.Q<Image>().worldBound.width;
            foreach (var f in CheckHover(smaller,"mini-minus","축소","map-mini-minus.png")) yield return f;
            foreach (var f in CheckHover(larger,"mini-plus","확대","map-mini-hint.png")) yield return f;
            LocalMapGesture(larger,larger.worldBound.center,larger.worldBound.center);
            foreach(var f in DemoRunFrames(6)) yield return f;
            Assert.That(view.Q<Image>().worldBound.width,Is.GreaterThan(oldWidth));
            Assert.That(camera.position,Is.EqualTo(before));
            DemoRunClick(root,"mini-out");
            foreach(var f in DemoRunFrames(4)) yield return f;
            Assert.That(view.Q<Image>().worldBound.width,Is.EqualTo(oldWidth).Within(1));
            var oldCenter=view.worldBound.center;
            foreach (var f in CheckHover(fold,"mini-fold","접기","map-mini-fold-hover.png")) yield return f;
            Enter(fold);
            DemoRunClick(root,"mini-fold");
            CheckSymbol(fold,"mini-expand-hover");
            Leave(fold);
            CheckSymbol(fold,"mini-expand");
            foreach(var f in DemoRunFrames(5)) yield return f;
            Assert.That(view.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
            Assert.That(fold.tooltip,Does.Contain("펴기"));
            Assert.That(mini.Q("mini-zoom").resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
            Assert.That(openMap.worldBound.xMax,Is.LessThanOrEqualTo(fold.worldBound.xMin));
            Assert.That(root.panel.Pick(openMap.worldBound.center),Is.SameAs(openMap));
            Assert.That(root.panel.Pick(fold.worldBound.center),Is.SameAs(fold));
            Assert.That(mini.Contains(root.panel.Pick(oldCenter) ?? root),Is.False);
            SaveDemoGame("map-mini-folded.png");
            foreach (var f in CheckHover(fold,"mini-expand","펴기","map-mini-expand-hover.png")) yield return f;
            Enter(openMap);
            DemoRunClick(root,"local-map-open");
            foreach(var f in DemoRunFrames(5)) yield return f;
            Assert.That(layer.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
            DemoRunClick(root,"chart-close");
            foreach(var f in DemoRunFrames(5)) yield return f;
            Assert.That(view.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
            DemoRunClick(root,"mini-fold");
            foreach(var f in DemoRunFrames(5)) yield return f;
            CheckInset();
            CheckSymbol(fold,"mini-fold");
            CheckSymbol(openMap,"map-open");
            Assert.That(camera.position,Is.EqualTo(before));
            var start=view.Q<Image>().worldBound.position;
            log.WriteLine("PASS mini zoom, collapse, no camera travel");
            foreach(var frame in CaptureHudIcons(root,log,world.Residents.EnrolledResidents.First())) yield return frame;
            var behavior=InputSystem.settings.editorInputBehaviorInPlayMode;
            var background=InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            var keyboard=InputSystem.AddDevice<Keyboard>("SettlementMapKeys");
            try
            {
                InputSystem.settings.editorInputBehaviorInPlayMode=InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                DemoRunClick(root,"orders-open");
                foreach(var f in DemoRunFrames(4)) yield return f;
                var panel=root.Q("orders-panel");
                Assert.That(panel.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.M));
                foreach(var f in DemoRunFrames(3)) yield return f;
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());
                foreach(var f in DemoRunFrames(3)) yield return f;
                Assert.That(layer.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex),"M opens the local map");
                IEnumerable Escape()
                {
                    InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.Escape));
                    foreach(var f in DemoRunFrames(3)) yield return f;
                    InputSystem.QueueStateEvent(keyboard,new KeyboardState());
                    foreach(var f in DemoRunFrames(3)) yield return f;
                }
                foreach(var f in Escape()) yield return f;
                Assert.That(layer.resolvedStyle.display,Is.EqualTo(DisplayStyle.None),"Escape closes the local map");
                Assert.That(camera.position,Is.EqualTo(before));
                Assert.That(panel.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                log.WriteLine("PASS M and Escape through keyboard input");
                foreach(var f in OpenOrderFilters(root,"gather")) yield return f;
                foreach(var f in Escape()) yield return f;
                Assert.That(root.Q("orders-filters").resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                Assert.That(panel.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                foreach(var f in Escape()) yield return f;
                Assert.That(panel.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                log.WriteLine("PASS Escape dismisses map or filter before orders");
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                InputSystem.settings.editorInputBehaviorInPlayMode=behavior;
                InputSystem.settings.backgroundBehavior=background;
            }
            DemoRunClick(root,"local-map-open");
            foreach(var f in DemoRunFrames(9)) yield return f;
            Assert.That(layer.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
            Assert.That(chart.worldBound.height,Is.GreaterThan(150));
            CheckIcons(layer);
            Assert.That(world.TryReadHomeResident("unregistered",out _,out _),Is.False);
            var mapImage=chart.Q<Image>();
            foreach (var id in world.Residents.EnrolledResidents)
            {
                Assert.That(world.TryReadHomeResident(id,out var cell,out _),Is.True,id);
                var spot=mapImage.LocalToWorld(new Vector2(mapImage.contentRect.width*(cell.X+.5f)/world.Grid.Width,
                    mapImage.contentRect.height*(1-(cell.Y+.5f)/world.Grid.Height)));
                using var hover=PointerMoveEvent.GetPooled(new Event {type=EventType.MouseMove,mousePosition=spot});
                hover.target=chart;
                chart.SendEvent(hover);
                Assert.That(root.Q<Label>("local-map-location").text,Does.Contain(world.CharacterDisplayName(id)));
            }
            foreach(var f in DemoRunFrames(3)) yield return f;
            SaveDemoGame("map-full.png");
            var oreFilter=root.Q<Button>("chart-Ores");
            Enter(oreFilter);
            foreach(var f in DemoRunFrames(4)) yield return f;
            var tip=layer.Q<Label>("map-hint");
            Assert.That(tip.text,Does.Contain("광석"));
            Assert.That(tip.worldBound.width,Is.GreaterThan(15));
            SaveDemoGame("map-hover.png");
            Leave(oreFilter);
            var closeButton=root.Q<Button>("chart-close");
            Enter(closeButton);
            foreach(var f in DemoRunFrames(3)) yield return f;
            Assert.That(tip.text,Does.Contain("Esc"));
            Assert.That(tip.worldBound.xMax,Is.LessThanOrEqualTo(layer.worldBound.xMax));
            Leave(closeButton);
            DemoRunClick(root,"chart-help");
            foreach(var f in DemoRunFrames(4)) yield return f;
            Assert.That(root.Q("map-help").worldBound.width,Is.GreaterThan(30));
            SaveDemoGame("map-help.png");
            DemoRunClick(root,"chart-help");
            log.WriteLine("PASS icon controls, hover, Esc hint, optional help and minimap fold");
            DemoRunClick(root,"chart-Resources");
            Assert.That(root.Q<Button>("chart-Resources").ClassListContains("map-off"),Is.True);
            DemoRunClick(root,"chart-in");
            DemoRunClick(root,"chart-in");
            foreach(var f in DemoRunFrames(6)) yield return f;
            var image=chart.Q<Image>();
            var at=image.worldBound.position;
            var delta=new Vector2(-63,59);
            LocalMapGesture(chart,chart.worldBound.center,chart.worldBound.center+delta);
            foreach(var f in DemoRunFrames(6)) yield return f;
            Assert.That((image.worldBound.position-at).magnitude,Is.GreaterThan(10));
            Assert.That(camera.position,Is.EqualTo(before));
            Assert.That(layer.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
            var resources=root.Q<Button>("chart-Resources");
            Assert.That(resources.tooltip,Does.Contain("표시"));
            Assert.That(resources.Q(className:"map-active").resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
            SaveDemoGame("map-zoom.png");
            DemoRunClick(root,"chart-Resources");
            DemoRunClick(root,"chart-fit");
            foreach(var f in DemoRunFrames(7)) yield return f;
            float y=host.Coordinates.CellToWorld.inverse.MultiplyPoint3x4(before).y;
            var point=image.LocalToWorld(new Vector2(image.contentRect.width*.72f,image.contentRect.height*(1-y/world.Grid.Height)));
            Assert.That(chart.worldBound.Contains(point),Is.True);
            LocalMapGesture(chart,point,point);
            foreach(var f in DemoRunFrames(8)) yield return f;
            Assert.That(layer.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
            var dest=host.Coordinates.CellToWorld.inverse.MultiplyPoint3x4(camera.position);
            Assert.That(dest.x,Is.EqualTo(world.Grid.Width*.72f).Within(.35));
            Assert.That(dest.y,Is.EqualTo(y).Within(.35));
            Assert.That((view.Q<Image>().worldBound.position-start).magnitude,Is.GreaterThan(5));
            SaveDemoGame("map-jump.png");
            log.WriteLine($"PASS map drag, filter, fit, travel, mini follows to {dest}");
            camera.position=before;
            foreach(var f in DemoRunFrames(6)) yield return f;
        }

        private static void CheckTimePanelLayout(VisualElement root, TextWriter log)
        {
            var panel = root.Q("time-controls");
            var box = panel.worldBound;
            var menu = root.Q("game-menu").Q(className: "unity-foldout__toggle").worldBound;
            var date = panel.Q("calendar-date").worldBound;
            var time = panel.Q("calendar-clock").worldBound;
            var weather = panel.Q("calendar-weather").parent.worldBound;
            var temperature = panel.Q("calendar-temperature").worldBound;
            var buttons = panel.Query<Button>().ToList();
            log.WriteLine($"Clock panel={box} menu={menu} date={date} time={time} weather={weather} temperature={temperature}");
            Assert.That(box.xMax, Is.EqualTo(menu.xMax).Within(.1f));
            Assert.That(date.xMin, Is.EqualTo(weather.xMin).Within(1));
            Assert.That(time.xMax, Is.EqualTo(temperature.xMax).Within(1));
            Assert.That(date.xMax, Is.LessThanOrEqualTo(time.xMin));
            Assert.That(weather.xMax, Is.LessThanOrEqualTo(panel.Q("calendar-temperature").parent.worldBound.xMin));
            var first = buttons.First().worldBound;
            Assert.That(first.xMin, Is.EqualTo(date.xMin).Within(1));
            Assert.That(buttons.Last().worldBound.xMax, Is.EqualTo(time.xMax).Within(1));
            foreach (var button in buttons)
                Assert.That(button.worldBound.width, Is.EqualTo(first.width).Within(1), button.name);
            var research = root.Q("research-settings");
            var below = research.resolvedStyle.display == DisplayStyle.Flex ? research : root.Q("toolbar");
            Assert.That(box.yMax, Is.LessThanOrEqualTo(below.worldBound.yMin), below.name);
        }

        private static IEnumerable CheckTimeControls(VisualElement root,TextWriter log)
        {
            CheckTimePanelLayout(root, log);
            var controls=root.Q("time-controls");
            var buttons=controls.Query<Button>().ToList();
            Assert.That(buttons.Count,Is.EqualTo(4));
            Assert.That(buttons.Select(b=>b.Q<Image>().uv).Distinct().Count(),Is.EqualTo(4));
            Assert.That(host.SimulationSpeed,Is.Zero);
            foreach (int speed in new[] { 1,3,4,0 })
            {
                string id=speed==0 ? "pause" : "speed"+speed;
                var button=controls.Q<Button>(id);
                Assert.That(button.text,Is.Empty,id);
                var at=button.worldBound.center;
                Assert.That(root.panel.Pick(at),Is.SameAs(button),id);
                LocalMapGesture(button,at,at);
                foreach (var f in DemoRunFrames(4)) yield return f;
                Assert.That(host.SimulationSpeed,Is.EqualTo(speed),id);
                Assert.That(buttons.Single(b=>b.ClassListContains("speed-active")),Is.SameAs(button));
                using (var over=PointerOverEvent.GetPooled()) { over.target=button; button.SendEvent(over); }
                foreach (var f in DemoRunFrames(3)) yield return f;
                var hint=root.Q<Label>("hud-icon-tip");
                Assert.That(hint.text,Is.EqualTo(speed==0 ? "일시 정지" : speed+"배속"));
                Assert.That(hint.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                Assert.That(hint.worldBound.Overlaps(root.Q("calendar-clock-row").worldBound),Is.False,id);
                Assert.That(hint.worldBound.Overlaps(controls.worldBound),Is.False,id);
                if (speed==3) SaveDemoGame("hud-time-speed3.png");
                using (var leave=PointerOutEvent.GetPooled()) { leave.target=button; button.SendEvent(leave); }
                foreach (var f in DemoRunFrames(2)) yield return f;
                Assert.That(hint.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
            }
            log.WriteLine("PASS time control pick, speed, active tile and tooltip at 1x, 3x, 4x and pause");
        }

        private static IEnumerable CaptureMapDanger(VisualElement root,DemoScenarioSO scenario,TextWriter log)
        {
            var path=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_MAP_RAID");
            if (string.IsNullOrEmpty(path))
            {
                RunAutonomousRaidTrial(scenario);
                path=EvidencePath("raid-arrival.json");
            }
            var tools=host.GetComponent<GridSandboxTools>();
            var scene=tools.CaptureCheckpoint();
            scene.world=JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(path));
            scene.speed=0;
            tools.PrepareCheckpoint(scene,scenario,out _)();
            var world=host.World;
            var actor=world.Construction.Workforce.WorkerSnapshots.First(x=>world.TryReadHomeResident(x.Id,out _,out _));
            void Show(float x,float y)
            {
                host.WorldCamera.orthographicSize=6;
                host.WorldCamera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x+.5f,y+2.5f,-10));
            }
            Assert.That(world.Defense.ActiveCount,Is.GreaterThan(0));
            var enemy=world.Defense.ReadInvader(0);
            Assert.That(enemy.IsScout,Is.False);
            Show(enemy.Cell.X,enemy.Cell.Y);
            foreach(var f in DemoRunFrames(14)) yield return f;
            Assert.That(root.Q<Label>("colony-alert").text,Does.Contain("침공"));
            var hit=root.Q<Label>("local-map-hit");
            Assert.That(world.TryApplyCombatHitForSetup("missing",421u,.001,out _),Is.False);
            foreach(var f in DemoRunFrames(3)) yield return f;
            Assert.That(hit.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
            SaveDemoGame("map-invasion.png");
            Assert.That(world.TryApplyCombatHitForSetup(actor.Id,421u,.001,out _),Is.True);
            foreach(var f in DemoRunFrames(4)) yield return f;
            Assert.That(hit.text,Does.Contain(world.CharacterDisplayName(actor.Id)));
            Assert.That(hit.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
            SaveDemoGame("map-edge.png");
            Show(actor.Cell.X,actor.Cell.Y);
            foreach(var f in DemoRunFrames(6)) yield return f;
            SaveDemoGame("map-hit.png");
            Assert.That(hit.worldBound.height,Is.GreaterThanOrEqualTo(28));
            var raid=root.Q<Label>("colony-alert");
            Assert.That(raid.worldBound.height,Is.GreaterThanOrEqualTo(28));
            Assert.That(hit.worldBound.yMax,Is.LessThanOrEqualTo(raid.worldBound.yMin));
            float fullWidth=hit.worldBound.width;
            DemoRunClick(root,"mini-fold");
            foreach(var f in DemoRunFrames(4)) yield return f;
            Assert.That(hit.worldBound.width,Is.EqualTo(fullWidth).Within(1));
            Assert.That(hit.worldBound.yMax,Is.LessThanOrEqualTo(raid.worldBound.yMin));
            Assert.That(hit.worldBound.yMin,Is.GreaterThanOrEqualTo(root.Q("mini-fold").worldBound.yMax));
            SaveDemoGame("map-mini-alert-folded.png");
            DemoRunClick(root,"mini-fold");
            foreach(var f in DemoRunFrames(4)) yield return f;
            DemoRunClick(root,"local-map-open");
            foreach(var f in DemoRunFrames(7)) yield return f;
            var map=root.Q("local-map-chart");
            var image=map.Q<Image>();
            var pos=image.LocalToWorld(new Vector2(image.contentRect.width*(actor.Cell.X+.5f)/world.Grid.Width,
                image.contentRect.height*(1-(actor.Cell.Y+.5f)/world.Grid.Height)));
            using(var hover=PointerMoveEvent.GetPooled(new Event {type=EventType.MouseMove,mousePosition=pos}))
            { hover.target=map; map.SendEvent(hover); }
            foreach(var f in DemoRunFrames(3)) yield return f;
            var group=world.Residents.EnrolledResidents.Where(id=>world.TryReadHomeResident(id,out var c,out _) && c==actor.Cell).ToList();
            var details=root.Q<Label>("local-map-location").text;
            foreach(var id in group.Take(3)) Assert.That(details,Does.Contain(world.CharacterDisplayName(id)));
            if (group.Count>3) Assert.That(details,Does.Contain("외 "+(group.Count-3)+"명"));
            log.WriteLine("PASS resident hover "+details);
            SaveDemoGame("map-danger.png");
            DemoRunClick(root,"chart-close");
            float start=Time.unscaledTime;
            while(Time.unscaledTime-start<6.5f && hit.resolvedStyle.display==DisplayStyle.Flex) yield return null;
            Assert.That(hit.resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
            log.WriteLine("PASS raid checkpoint + controlled hit, rejected hit, alert expiry");
        }
    }
}
