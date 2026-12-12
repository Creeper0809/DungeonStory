using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using DungeonStory.World.Trade;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using CaravanCase = DungeonStory.Tests.WorldContracts.CaravanTradeTests;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private const string CaravanFrames = "caravan-frames";
        private static bool CaravanOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CARAVAN") == "1";
        private static IEnumerator caravanCapture;

        private static void BeginCaravanCapture()
        {
            caravanCapture = CaptureCaravan();
            phase = 852;
        }

        private static void AdvanceCaravanCapture()
        {
            if (caravanCapture.MoveNext()) nextFrame = Time.frameCount + 3;
            else Finish(true, "CARAVAN=PASS physical delivery, raid withdrawal, restored payment and purchased cargo.");
        }

        private static IEnumerator CaptureCaravan()
        {
            Directory.CreateDirectory(EvidencePath(CaravanFrames));
            host.SetSimulationSpeed(0);
            var document = host.GetComponent<UIDocument>();
            var root = document.rootVisualElement;
            var view = host.GetComponent<GridFacilityView>();
            capturedPanel = document.panelSettings;
            previousUiTarget = capturedPanel.targetTexture;
            uiTarget = new RenderTexture(1920, 1080, 24);
            Assert.That(uiTarget.Create(), Is.True);
            capturedPanel.targetTexture = uiTarget;
            var camera = host.WorldCamera;
            renderTarget = new RenderTexture(1080, 360, 24);
            Assert.That(renderTarget.Create(), Is.True);
            camera.targetTexture = renderTarget;
            var request = new RenderPipeline.StandardRequest { destination = renderTarget };
            Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
            var rows = new List<string> {
                "frame\tmoment\tactive\traid\tbalance\tpending\tstockIngot\tfreeIngot\tbagIngot\tgroundIngot\tstockOre\tbagOre\tgroundOre\tworkerCell\tworkerX\tworkerY\tstoreX\tstoreY\tentranceX\tentranceY\tjournal\tstate\titem\tunits\ttotal\tprogress"
            };
            int frame = 0;
            try
            {
                foreach (var (world, moment) in CaravanCase.Frames(Order))
                {
                    if (!ReferenceEquals(host.World, world))
                    {
                        host.ReplaceWorld(world, host.Coordinates);
                        host.SetSimulationSpeed(0);
                        host.SetEnvironmentInputs(new EnvironmentStepInputs(20, 70));
                        yield return null;
                    }
                    var tradePanel = root.Q<Foldout>("trade-panel");
                    Assert.That(tradePanel, Is.Not.Null);
                    if (moment == "arrived")
                    {
                        var hud = root.Q(className: "hud-primary");
                        var toolbar = root.Q("toolbar");
                        var floor = toolbar.Q<Button>("floor");
                        var toggle = tradePanel.Q<Toggle>();
                        Assert.That(tradePanel.value, Is.False);
                        Assert.That(IsShown(floor), Is.False);
                        foreach (string name in new[] { "work-board-open", "facility-panel", "map-tools-toggle", "save", "pause" })
                        {
                            var button = hud.Q<Button>(name);
                            Assert.That(IsShown(button), Is.True, name);
                            Assert.That(button.text, Is.Not.Null.And.Not.Empty, name);
                        }
                        Assert.That(IsShown(toggle), Is.True);
                        CaptureUi(Path.Combine(CaravanFrames, "hud.png"), hud, padding: 0, clearOffscreen: true);
                        SelectTool("map-tools-toggle", false);
                        yield return null;
                        Assert.That(IsShown(floor), Is.True, "지도 도구를 열면 바닥 버튼이 보여야 합니다.");
                        SelectTool("map-tools-toggle", false);
                        yield return null;
                        Assert.That(IsShown(floor), Is.False, "지도 도구를 닫으면 바닥 버튼이 숨겨져야 합니다.");

                        using (var submit = NavigationSubmitEvent.GetPooled())
                        {
                            submit.target = toggle;
                            toggle.SendEvent(submit);
                        }
                        yield return null;
                        Assert.That(tradePanel.value && toolbar.ClassListContains("trade-active"), Is.True);
                        Assert.That(IsShown(tradePanel.Q<Button>("trade-close")), Is.True);
                        SelectTool("trade-close", false);
                        yield return null;
                        Assert.That(tradePanel.value || toolbar.ClassListContains("trade-active"), Is.False);
                        Assert.That(IsShown(tradePanel.Q("trade-card")), Is.False);
                    }
                    tradePanel.value = true;
                    yield return null;
                    bool buying = moment is "market" or "purchase" or "ore-carried" or "stored";
                    var offer = tradePanel.Q<DropdownField>("trade-offer");
                    offer.index = buying ? 1 : 0;
                    var quantity = tradePanel.Q<IntegerField>("trade-units");
                    var total = tradePanel.Q<Label>("trade-total");
                    var tradeState = tradePanel.Q<Label>("trade-state");
                    var balance = tradePanel.Q<Label>("trade-balance");
                    var progress = tradePanel.Q<Label>("trade-progress-text");
                    var stockLabel = tradePanel.Q<Label>("trade-stock");
                    string itemName = buying ? "광석" : "철괴";
                    if (moment == "arrived")
                    {
                        offer.Focus();
                        using (var submit = NavigationSubmitEvent.GetPooled())
                        {
                            submit.target = offer;
                            offer.SendEvent(submit);
                        }
                        yield return null;
                        var popup = root.panel.visualTree.Q(className: GenericDropdownMenu.ussClassName);
                        Assert.That(popup, Is.Not.Null, "거래 품목 메뉴가 열려야 합니다.");
                        var labels = popup.Query<TextElement>().ToList().Where(IsShown).ToList();
                        var sale = labels.Single(label => (label.text ?? "").Contains("철괴"));
                        var purchase = labels.Single(label => (label.text ?? "").Contains("광석"));
                        Assert.That(sale.worldBound.Overlaps(purchase.worldBound), Is.False);
                        var popupList = popup.Q<ScrollView>();
                        Assert.That(popupList, Is.Not.Null);
                        CaptureUi(Path.Combine(CaravanFrames, "offers.png"), popupList, padding: 0, clearOffscreen: true);
                        using (var cancel = NavigationCancelEvent.GetPooled())
                        {
                            cancel.target = sale;
                            sale.SendEvent(cancel);
                        }
                        yield return null;
                        Assert.That(root.panel.visualTree.Q(className: GenericDropdownMenu.ussClassName), Is.Null);
                        Assert.That(offer.index, Is.Zero);
                        quantity.value = 1;
                        SelectTool("trade-quantity-plus", false);
                        Assert.That(quantity.value, Is.EqualTo(2));
                        Assert.That(total.text, Is.EqualTo("14 G"));
                        SelectTool("trade-quantity-minus", false);
                        Assert.That(quantity.value, Is.EqualTo(1));
                        Assert.That(total.text, Is.EqualTo("7 G"));
                        quantity.value = 10;
                    }
                    if (moment == "market") quantity.value = 6;
                    Assert.That(world.Facilities.TryGetSnapshot(CaravanCase.Store, out var store), Is.True);
                    bool PanelReady()
                    {
                        bool visiting = world.Trade.ActiveId != null;
                        string details = stockLabel.text ?? "";
                        if (balance.text != $"{world.Trade.Balance:N0} G" ||
                            !(tradeState.text ?? "").Contains(visiting ? "체류 중" : "방문 상단 없음")) return false;
                        if (!buying && !details.Contains($"보유 {store.Inventory.Count(CaravanCase.Ingot)}개 / 출고 가능 {store.Inventory.Available(CaravanCase.Ingot)}개"))
                            return false;
                        if (!visiting) return true;
                        string item = buying ? CaravanCase.Ore : CaravanCase.Ingot;
                        var direction = buying ? TradeDirection.Buy : TradeDirection.Sell;
                        int available = world.Trade.Available(item, direction);
                        if (!details.Contains($"추가 계약 가능 {available}개")) return false;
                        int pending = world.Trade.Pending(item);
                        if (!buying && pending > 0)
                        {
                            int contracted = world.Trade.VisitingOffers.Single(q => q.Item == item && q.Direction == direction).Units - available;
                            if (!(progress.text ?? "").Contains($"인계 {contracted - pending} / {contracted}개")) return false;
                        }
                        return true;
                    }
                    double deadline = Time.realtimeSinceStartupAsDouble + 3;
                    while (!PanelReady() && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
                    Assert.That(PanelReady(), Is.True, $"{moment} / {tradeState.text} / {balance.text} / {stockLabel.text} / {progress.text}");
                    Assert.That(offer.Query<TextElement>().ToList().Any(t => (t.text ?? "").Contains(itemName)), Is.True,
                        $"{moment}: the offer picker should display {itemName}.");
                    if (moment == "arrived") Assert.That(total.text, Is.EqualTo("70 G"));
                    if (moment == "market") Assert.That(total.text, Is.EqualTo("18 G"));
                    if (moment is "reserved" or "purchase")
                        Assert.That(tradePanel.Q<Label>("trade-result").text, Does.Contain(itemName));
                    if (moment is "raid" or "raid-reload")
                        Assert.That(tradePanel.Q<Button>("trade-order").enabledInHierarchy, Is.False);
                    var worker = world.Construction.Workforce.WorkerSnapshots.Single();
                    var position = view.GetDisplayedWorkerPosition(worker, 0);
                    camera.rect = new Rect(0, 0, 1, 1);
                    camera.aspect = (float)renderTarget.width / renderTarget.height;
                    var focus = host.Coordinates.GetCellCenterWorld(new CellCoord((CaravanCase.StoreX + CaravanCase.EntranceX) / 2, 0));
                    camera.transform.position = focus - host.Coordinates.Normal * 10;
                    camera.orthographicSize = Mathf.Max(1.3f * host.Coordinates.CellHeight,
                        (CaravanCase.StoreX - CaravanCase.EntranceX + 3) * host.Coordinates.CellWidth / (2 * camera.aspect));
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    string file = Path.Combine(CaravanFrames, (++frame).ToString("D2"));
                    CaptureDiningRoom(file + ".png");
                    var card = tradePanel.Q("trade-card") ?? tradePanel;
                    CaptureUi(file + "-panel.png", card, padding: 0, clearOffscreen: true);
                    Vector2Int Pixel(Vector3 point)
                    {
                        var screen = camera.WorldToScreenPoint(point);
                        return new Vector2Int(Mathf.RoundToInt(screen.x), renderTarget.height - Mathf.RoundToInt(screen.y));
                    }
                    var workerPixel = Pixel(host.Coordinates.CellToWorld.MultiplyPoint3x4(position));
                    var storePixel = Pixel(host.Coordinates.GetCellCenterWorld(store.Cell));
                    var entrance = Pixel(host.Coordinates.GetCellCenterWorld(new CellCoord(CaravanCase.EntranceX, 0)));
                    int Ground(string item) => world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(item));
                    rows.Add(string.Join("\t", frame, moment, world.Trade.ActiveId, world.Defense.RaidInProgress, world.Trade.Balance,
                        world.Trade.Pending(CaravanCase.Ingot), store.Inventory.Count(CaravanCase.Ingot),
                        store.Inventory.Available(CaravanCase.Ingot), worker.Bag.Count(CaravanCase.Ingot), Ground(CaravanCase.Ingot),
                        store.Inventory.Count(CaravanCase.Ore), worker.Bag.Count(CaravanCase.Ore), Ground(CaravanCase.Ore),
                        worker.Cell, workerPixel.x, workerPixel.y, storePixel.x, storePixel.y, entrance.x, entrance.y,
                        world.Residents.GetRecentActivity(CaravanCase.Porter).Where(row => row.KindId == "journal:shipment-delivered").Sum(row => row.Count),
                        tradeState.text.Replace('\t',' ').Replace('\r',' ').Replace('\n',' '), itemName, quantity.value, total.text,
                        progress.text?.Replace('\t',' ').Replace('\r',' ').Replace('\n',' ')));
                    if (moment == "handover")
                    {
                        var toolbar = root.Q("toolbar");
                        var originalWidth = toolbar.style.width;
                        var scroll = card.Q<ScrollView>("trade-scroll");
                        var originalOffset = scroll.scrollOffset;
                        try
                        {
                            toolbar.style.width = 700;
                            yield return null;
                            Assert.That(toolbar.worldBound.width, Is.LessThan(760));
                            Assert.That(toolbar.ClassListContains("trade-narrow"), Is.True);
                            Assert.That(card.worldBound.xMin, Is.GreaterThanOrEqualTo(toolbar.worldBound.xMin - 1));
                            Assert.That(card.worldBound.xMax, Is.LessThanOrEqualTo(toolbar.worldBound.xMax + 1));
                            var price = card.Q<Label>("trade-price");
                            var order = card.Q<Button>("trade-order");
                            var rowsToCheck = new[] { price.parent, total.parent, progress.parent, order };
                            foreach (var row in rowsToCheck)
                                Assert.That(row.worldBound.height, Is.GreaterThan(0), row.name);
                            for (int index = 1; index < rowsToCheck.Length; index++)
                                Assert.That(rowsToCheck[index].worldBound.yMin,
                                    Is.GreaterThanOrEqualTo(rowsToCheck[index - 1].worldBound.yMax - .5f),
                                    "금액, 인계 진행과 주문 버튼이 세로로 겹치면 안 됩니다.");
                            foreach (var amount in new[] { price, total })
                                Assert.That(amount.worldBound.xMin, Is.GreaterThanOrEqualTo(amount.parent.Q<Label>().worldBound.xMax - .5f),
                                    "금액과 제목이 같은 행에서 겹치면 안 됩니다.");
                            scroll.ScrollTo(order);
                            yield return null;
                            Rect viewport = scroll.contentViewport.worldBound;
                            Assert.That(order.worldBound.yMin, Is.GreaterThanOrEqualTo(viewport.yMin - 1));
                            Assert.That(order.worldBound.yMax, Is.LessThanOrEqualTo(viewport.yMax + 1));
                            Assert.That(viewport.Contains(order.worldBound.center), Is.True);
                            CaptureUi(Path.Combine(CaravanFrames, "handover-narrow.png"), card, padding: 0, clearOffscreen: true);
                        }
                        finally
                        {
                            toolbar.style.width = originalWidth;
                            scroll.scrollOffset = originalOffset;
                        }
                        yield return null;
                    }
                }
                File.WriteAllLines(EvidencePath(Path.Combine(CaravanFrames, "frames.tsv")), rows);
            }
            finally { camera.targetTexture = null; }

            bool IsShown(VisualElement element)
            {
                if (element == null || !element.visible || element.worldBound.width <= 0 || element.worldBound.height <= 0)
                    return false;
                for (var ancestor = element; ancestor != null; ancestor = ancestor.parent)
                    if (ancestor.resolvedStyle.display == DisplayStyle.None) return false;
                return element.worldBound.Overlaps(root.worldBound);
            }

            void Order(TradeDirection direction, int units)
            {
                var offer = root.Q<DropdownField>("trade-offer");
                Assert.That(offer.choices.Count, Is.EqualTo(2));
                offer.index = direction == TradeDirection.Sell ? 0 : 1;
                if (direction == TradeDirection.Sell)
                {
                    var source = root.Q<DropdownField>("trade-source");
                    Assert.That(source.choices, Does.Contain(CaravanCase.Store));
                    source.value = CaravanCase.Store;
                }
                root.Q<IntegerField>("trade-units").value = units;
                SelectTool("trade-order", false);
            }
        }
    }
}
