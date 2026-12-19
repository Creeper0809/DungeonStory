using System;
using System.Collections.Generic;
using System.Text;
using DungeonStory.World.PatronJourneys;
using DungeonStory.World.Travel;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Battlefields;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.WorldMap;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridCampaignPanel
    {
        private readonly GridWorldBehaviour host;
        private readonly VisualElement root, toolbar, layer, window, chart, viewport, entries, roster;
        private readonly GridBattlefieldScene scene;
        private readonly VisualElement victoryBanner;
        private readonly Label victoryTitle;
        private readonly Button acknowledgeVictory;
        private readonly Label title, phaseText, mapTitle, status, gate, objective, rosterTitle, count, result;
        private readonly Label modeText, patrolText, alarmText, targetHint;
        private Vector2? hoverPoint;
        private readonly VisualElement modeChoices, orders;
        private readonly Button direct, automatic, assault, quiet;
        private readonly Button hold;
        private readonly VisualElement containerActions = new() { name = "campaign-container-actions" };
        private readonly List<(string item, int available)> shownContainerStock = new();
        private string containerId, shownContainerId;
        private bool shownContainerOpened;
        private readonly Button open, close, enterSite, depart, deploy, withdraw;
        private readonly HashSet<string> selected = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (Button button, string detail, bool marked)> people = new(StringComparer.Ordinal);
        private readonly List<string> ids = new(), removed = new();
        private readonly GridCampaignChart drawing;
        private readonly VisualElement patronStatus = new() { name = "campaign-patron-traffic" };
        private readonly Label patronSummary = new() { enableRichText = false };
        private readonly Label patronDetails = new() { enableRichText = false };
        private readonly Label supplyDetails = new() { name = "campaign-supply-status", enableRichText = false };
        private readonly List<PatronTripView> patronTrips = new();
        private readonly List<TravelPartyView> patronParties = new();
        private readonly StringBuilder patronText = new();
        private readonly GridInformationPanel information;
        private readonly GridEncounterPanel encounters;
        private readonly GridJourneySuppliesPanel journey;
        private readonly Button reconnaissance;
        private long shownKnowledge = -1;
        private readonly DropdownField capturePrison = new("귀환 감옥") { name = "campaign-capture-prison" };
        private readonly List<string> prisons = new();
        private (long facilities, long occupancy) shownPrisons = (-1, -1);
        private GridWorld world;
        private ExpeditionPhase? shownPhase;
        private string fortId, entryId, departureTransferSite;
        private HexCoord? selectedCell;
        private ExpeditionDestination Destination => selectedCell.HasValue ? ExpeditionDestination.ForCell(selectedCell.Value) :
            fortId != null ? ExpeditionDestination.ForFort(fortId) : default;
        private ExpeditionMode DepartureMode => selectedCell.HasValue ? ExpeditionMode.Travel : chosenMode;
        private bool ContinuingTravel => world.Campaign.Mode == ExpeditionMode.Travel &&
            (world.Campaign.Phase == ExpeditionPhase.Outbound || world.Campaign.Phase == ExpeditionPhase.Waiting);
        private readonly VisualElement transferControls = new();
        private readonly DropdownField transferOrigin = new("출발 경로") { name = "campaign-transfer-origin" };
        private readonly DropdownField transferReturn = new("귀환 전송진") { name = "campaign-transfer-return" };
        private readonly Label transferHint = new() { enableRichText = false };
        private readonly Button returnViaTransfer, transferHome;
        private readonly List<string> transferSites = new();
        private ExpeditionMode chosenMode = ExpeditionMode.Direct;
        private ExpeditionOrder chosenOrder = ExpeditionOrder.Hold;
        private float refreshAt;
        private bool toolbarWasEnabled, visitingSite;
        private string battleId, battleEncounter;
        private readonly Label battlefieldRoster = new();
        private Camera suspendedWorldCamera;
        private GridWorld observedWorld;
        private ExpeditionPhase observedPhase;
        internal bool IsOpen { get; private set; }
        internal bool IsShowingFortress => IsOpen && visitingSite;
        internal bool IsShowingBattlefield => IsShowingFortress || IsOpen && battleId != null;

        internal GridCampaignPanel(GridWorldBehaviour host, VisualElement root)
        {
            this.host = host;
            this.root = root;
            scene = new GridBattlefieldScene(host);
            toolbar = root.Q("toolbar");
            victoryBanner=new VisualElement {name="campaign-victory"};
            victoryBanner.style.position=Position.Absolute;victoryBanner.style.top=80;victoryBanner.style.right=24;victoryBanner.style.width=520;
            victoryBanner.style.paddingLeft=22;victoryBanner.style.paddingRight=22;victoryBanner.style.paddingTop=20;victoryBanner.style.paddingBottom=20;
            victoryBanner.style.backgroundColor=new Color(.07f,.14f,.16f,.98f);
            victoryBanner.style.borderTopWidth=victoryBanner.style.borderBottomWidth=victoryBanner.style.borderLeftWidth=victoryBanner.style.borderRightWidth=2;
            victoryBanner.style.borderTopColor=victoryBanner.style.borderBottomColor=victoryBanner.style.borderLeftColor=victoryBanner.style.borderRightColor=new Color(.84f,.68f,.39f);
            victoryTitle=new Label("목표 달성") {name="campaign-victory-title"};victoryTitle.style.fontSize=30;victoryTitle.style.color=new Color(1,.86f,.59f);
            acknowledgeVictory=new Button(()=>{var port=host.World.CampaignNotifications;if(port!=null&&port.TryAcknowledgeCompletion(out _))victoryBanner.style.display=DisplayStyle.None;}) {text="계속 플레이",name="campaign-victory-ack"};
            acknowledgeVictory.AddToClassList("campaign-primary");victoryBanner.Add(victoryTitle);victoryBanner.Add(acknowledgeVictory);
            victoryBanner.style.display=DisplayStyle.None;toolbar.parent.Add(victoryBanner);

            open = root.Q<Button>("world-map-open");
            layer = root.Q("campaign-layer");
            window = layer.Q("campaign-window");
            chart = layer.Q("campaign-chart");
            entries = layer.Q("campaign-entries");
            roster = layer.Q("campaign-roster");
            viewport = layer.Q("campaign-fortress-viewport");
            targetHint = layer.Q<Label>("campaign-target-hint");
            title = layer.Q<Label>("campaign-title");
            phaseText = layer.Q<Label>("campaign-phase");
            mapTitle = layer.Q<Label>("campaign-map-title");
            status = layer.Q<Label>("campaign-status");
            gate = layer.Q<Label>("campaign-gate");
            objective = layer.Q<Label>("campaign-objective");
            rosterTitle = layer.Q<Label>("campaign-roster-title");
            count = layer.Q<Label>("campaign-party-count");
            result = layer.Q<Label>("campaign-result");
            modeText = layer.Q<Label>("campaign-mode");
            patrolText = layer.Q<Label>("campaign-patrol");
            alarmText = layer.Q<Label>("campaign-alarm");
            modeChoices = layer.Q("campaign-mode-choices");
            orders = layer.Q("campaign-orders");
            hold = new Button(() => { chosenOrder = ExpeditionOrder.Hold; RefreshNow(); })
                { name = "campaign-order-hold", text = "잠입 후 대기" };
            orders.Add(hold);
            containerActions.AddToClassList("campaign-choices");
            layer.Q("campaign-result").parent.Insert(layer.Q("campaign-result").parent.IndexOf(layer.Q("campaign-result")), containerActions);
            Show(containerActions, false);
            direct = layer.Q<Button>("campaign-mode-direct");
            automatic = layer.Q<Button>("campaign-mode-auto");
            assault = layer.Q<Button>("campaign-order-assault");
            quiet = layer.Q<Button>("campaign-order-quiet");
            close = layer.Q<Button>("campaign-close");
            depart = layer.Q<Button>("campaign-depart");
            deploy = layer.Q<Button>("campaign-deploy");
            withdraw = layer.Q<Button>("campaign-withdraw");
            drawing = new GridCampaignChart(chart);
            patronSummary.AddToClassList("campaign-caption");
            patronDetails.AddToClassList("information-text");
            patronStatus.Add(patronSummary);
            patronStatus.Add(patronDetails);
            supplyDetails.AddToClassList("information-text");
            patronStatus.Add(supplyDetails);
            layer.Q("campaign-sidebar").Add(patronStatus);
            information = new GridInformationPanel(host, window);
            encounters = new GridEncounterPanel(host, window, EnterEncounterBattle);
            journey = new GridJourneySuppliesPanel(host, layer.Q("campaign-sidebar"), Party, () => selected.Count, () => Destination, () => DepartureMode, () => departureTransferSite, Depart, RefreshNow);
            transferControls.AddToClassList("campaign-command-row");
            transferHint.AddToClassList("campaign-caption");
            transferControls.Add(transferOrigin);
            transferControls.Add(transferReturn);
            returnViaTransfer = new Button(ReturnViaTransfer) { name = "campaign-return-via-transfer", text = "전송진으로 귀환" };
            transferHome = new Button(TransferHome) { name = "campaign-transfer-home", text = "본거지로 전송" };
            returnViaTransfer.AddToClassList("campaign-entry");
            transferHome.AddToClassList("campaign-primary");
            transferControls.Add(returnViaTransfer);
            transferControls.Add(transferHome);
            transferControls.Add(transferHint);
            layer.Q("campaign-sidebar").Insert(1, transferControls);
            transferOrigin.RegisterValueChangedCallback(TransferOriginChanged);
            reconnaissance = new Button(Reconnaissance) { name = "campaign-mode-recon", text = "답사" };
            reconnaissance.AddToClassList("campaign-entry");
            modeChoices.Add(reconnaissance);
            enterSite = layer.Q<Button>("campaign-enter-site");
            HudIcons.Apply(close, "home", true, 16);
            HudIcons.Apply(direct, "attack", true, 14);
            HudIcons.Apply(automatic, "fort", true, 14);
            HudIcons.Apply(reconnaissance, "compass", true, 14);
            HudIcons.Apply(deploy, "move", true, 16);
            HudIcons.Apply(withdraw, "back", true, 16);
            HudIcons.Apply(returnViaTransfer, "back", true, 14);
            HudIcons.Apply(transferHome, "home", true, 14);
            enterSite.clicked += SwitchMap;
            close.clicked += Close;
            depart.clicked += Depart;
            deploy.clicked += Deploy;
            withdraw.clicked += Withdraw;
            direct.clicked += Direct;
            automatic.clicked += Automatic;
            assault.clicked += Assault;
            quiet.clicked += Quiet;
            window.RegisterCallback<GeometryChangedEvent>(ResizeWindow);
            chart.RegisterCallback<GeometryChangedEvent>(OnChartGeometry);
            chart.RegisterCallback<ClickEvent>(OnMapClick);
            viewport.RegisterCallback<GeometryChangedEvent>(OnViewportGeometry);
            viewport.RegisterCallback<ClickEvent>(OnFortressClick);
            viewport.RegisterCallback<WheelEvent>(OnFortressZoom);
            viewport.RegisterCallback<PointerMoveEvent>(OnFortressHover);
            viewport.RegisterCallback<PointerLeaveEvent>(OnFortressLeave);
            layer.RegisterCallback<KeyDownEvent>(OnKey);
        }

        internal void Open() => ShowMap(false);

        private void SwitchMap()
        {
            if (IsShowingBattlefield) Open();
            else EnterSite();
        }

        private void EnterSite()
        {
            if (host.World.Campaign.Phase == ExpeditionPhase.Siege) ShowMap(true);
        }
        private void EnterEncounterBattle(string encounter, string operation)
        {
            if (!host.World.Battlefields.TryRead(operation, out _)) return;
            ShowMap(false);
            battleId = operation; battleEncounter = encounter;
            roster.Clear(); people.Clear(); battlefieldRoster.AddToClassList("information-text"); roster.Add(battlefieldRoster);
            RefreshNow();
        }

        private void ShowMap(bool site)
        {
            if (battleId != null) { roster.Clear(); people.Clear(); }
            battleId = battleEncounter = null;
            host.ShowHomePresentation(false);
            if (!IsOpen)
            {
                IsOpen = true;
                toolbarWasEnabled = toolbar.enabledSelf;
                toolbar.SetEnabled(false);
                layer.AddToClassList("is-open");
            }
            visitingSite = site;
            shownPhase = null;
            result.text = "";
            RefreshNow();
            close.Focus();
        }

        internal void Close()
        {
            IsOpen = false;
            containerId = shownContainerId = null;
            Show(containerActions, false);
            if (battleId != null) { roster.Clear(); people.Clear(); }
            battleId = battleEncounter = null;
            host.ShowHomePresentation(true);
            visitingSite = false;
            scene.Hide();
            ResumeWorldCamera();
            root.RemoveFromClassList("fortress-active");
            toolbar.SetEnabled(toolbarWasEnabled);
            layer.RemoveFromClassList("is-open");
            open.Focus();
        }

        private void OnKey(KeyDownEvent evt)
        {
            if (evt.keyCode != KeyCode.Escape) return;
            Close();
            evt.StopPropagation();
        }

        internal void Refresh()
        {
            var current = host.World;
            string completionTitle = current.HasDemoGoal ? "주성 점령" : "목표 달성";
            string acknowledgement = current.HasDemoGoal ? "확인" : "계속 플레이";
            if (victoryTitle.text != completionTitle) victoryTitle.text = completionTitle;
            if (acknowledgeVictory.text != acknowledgement) acknowledgeVictory.text = acknowledgement;
            var progress=current.CampaignProgress?.ReadProgress();
            victoryBanner.style.display=!current.DemoEnded&&progress.HasValue&&progress.Value.Completed&&!progress.Value.CompletionAcknowledged?DisplayStyle.Flex:DisplayStyle.None;
            encounters.Refresh(current, IsOpen && !visitingSite && battleId == null);
            var phase = current.Campaign.Phase;
            bool transition = current != observedWorld || phase != observedPhase;
            observedWorld = current;
            observedPhase = phase;
            if (transition && phase == ExpeditionPhase.Siege) EnterSite();
            else if (transition && IsShowingFortress) Open();
            else if (IsOpen && (transition || Time.unscaledTime >= refreshAt)) RefreshNow();
            scene.AnimateEffects();
            if(!current.DemoEnded&&progress.HasValue&&progress.Value.Completed&&!progress.Value.CompletionAcknowledged&&
                victoryBanner.parent.IndexOf(victoryBanner)!=victoryBanner.parent.childCount-1)
                victoryBanner.BringToFront();
        }

        private static void Show(VisualElement element, bool visible) =>
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

        private FortDefinition FindFort(string id)
        {
            foreach (var fort in world.Campaign.Forts)
                if (fort.Id == id) return fort;
            return null;
        }

        private void RefreshNow()
        {
            refreshAt = Time.unscaledTime + .15f;
            if (world != host.World)
            {
                world = host.World;
                containerId = shownContainerId = null;
                fortId = null;
                selectedCell = world.Campaign.Mode == ExpeditionMode.Travel &&
                    (world.Campaign.Phase == ExpeditionPhase.Outbound || world.Campaign.Phase == ExpeditionPhase.Waiting) &&
                    world.Campaign.Destination is { IsCell: true } destination ? destination.Cell : (HexCoord?)null;
                departureTransferSite = null;
                shownPhase = null;
                shownKnowledge = -1;
                result.text = "";
            }
            var campaign = world.Campaign;
            var preparation = world.Outfitting.View;
            if (preparation != null) { selectedCell = preparation.Destination.IsCell ? preparation.Destination.Cell : (HexCoord?)null; fortId = preparation.FortId; chosenMode = preparation.Mode; departureTransferSite = preparation.TransferSite; }
            if (battleId != null)
            {
                if (world.Battlefields.TryRead(battleId, out var battle)) { Show(containerActions, false); containerId = shownContainerId = null; RefreshEncounterBattle(battle); return; }
                battleId = battleEncounter = null; roster.Clear(); people.Clear(); shownPhase = null;
            }
            withdraw.text = "철수 명령";
            var phase = campaign.Phase;
            bool home = phase == ExpeditionPhase.Home, siege = visitingSite && phase == ExpeditionPhase.Siege;
            Show(chart, !siege); Show(viewport, siege);
            Show(patronStatus, !siege);
            var mode = home ? chosenMode : campaign.Mode;
            bool command = siege && mode == ExpeditionMode.Direct && !campaign.IsWithdrawing;
            string previousFort = fortId;
            if (!home && !ContinuingTravel) { fortId = campaign.FortId; selectedCell = null; }
            else if (FindFort(fortId) == null || !world.Information.Knowledge.HasSite(fortId))
            {
                fortId = null;
            }
            var fort = FindFort(fortId);
            if (phase != shownPhase || fortId != previousFort || shownKnowledge != world.Information.Knowledge.Revision)
            {
                if (shownPhase.HasValue && phase != shownPhase) result.text = "";
                bool changedSelection = phase != shownPhase || fortId != previousFort;
                shownPhase = phase;
                shownKnowledge = world.Information.Knowledge.Revision;
                hoverPoint = null;
                entryId = null;
                chosenOrder = ExpeditionOrder.Hold;
                if (changedSelection) { selected.Clear(); containerId = null; }
                layer.EnableInClassList("siege", siege);
                root.EnableInClassList("fortress-active", siege);
                RebuildChoices(fort, siege);
            }
            if (preparation != null) { selected.Clear(); foreach (var id in preparation.Crew) selected.Add(id); }
            Show(enterSite, phase == ExpeditionPhase.Siege);
            enterSite.text = siege ? "월드맵" : "요새로 이동";
            HudIcons.Apply(enterSite, siege ? "world" : "fort", true, 16);
            title.text = siege ? fort.Label : "월드맵";
            phaseText.text = phase switch
            {
                ExpeditionPhase.Home => "본거지",
                ExpeditionPhase.Outbound => mode == ExpeditionMode.Travel ? "목적지로 이동 중" : "요새로 이동 중",
                ExpeditionPhase.Waiting => "현지 대기",
                ExpeditionPhase.Returning => "본거지로 귀환 중",
                _ => campaign.IsWithdrawing ? "출구로 철수 중" : "공성 중"
            };
            if (campaign.AwaitingTransfer) phaseText.text = "전이 지점 대기";
            modeText.text = mode == ExpeditionMode.Travel ? "일반 이동" : mode == ExpeditionMode.Direct ? "직접 지휘" : mode == ExpeditionMode.Reconnaissance ? "답사" : "자동 공략";
            if (campaign.TravelPartyId != null && world.JourneyCare.TryRead(campaign.TravelPartyId, out var careState) && careState.Camping) phaseText.text = "야영 중";
            information.Refresh(!siege);
            rosterTitle.text = home ? "원정대 편성" : command ? "진입로와 예비대" : "원정대 현황";
            mapTitle.text = siege ? "" : campaign.Region is { } region
                ? $"변경 일대 · 시드 {region.Seed} · 반경 {region.Radius}칸" : "변경 일대";
            RefreshTransferControls(home, siege);
            RefreshRoster(phase);
            journey.Refresh(!siege);
            status.text = DescribeSituation(fort, phase, command);
            Show(targetHint, siege || selectedCell.HasValue);
            if (!siege && selectedCell.HasValue) targetHint.text = status.text;
            Show(modeChoices, home && !selectedCell.HasValue || ContinuingTravel && fort != null);
            modeChoices.SetEnabled((home || ContinuingTravel) && !world.Outfitting.IsPreparing);
            direct.EnableInClassList("selected", chosenMode == ExpeditionMode.Direct);
            automatic.EnableInClassList("selected", chosenMode == ExpeditionMode.Automatic);
            reconnaissance.SetEnabled(home && !world.Outfitting.IsPreparing && campaign.Region != null);
            reconnaissance.EnableInClassList("selected", chosenMode == ExpeditionMode.Reconnaissance);
            Show(entries, command);
            Show(orders, command);
            entries.SetEnabled(command);
            orders.SetEnabled(command);
            if (siege && chosenOrder == ExpeditionOrder.OpenGateQuietly && QuietEntry(fort) == null) chosenOrder = ExpeditionOrder.Hold;
            Show(quiet, fort != null && fort.Layout.Gates.Count > 0);
            quiet.SetEnabled(command && QuietEntry(fort) != null);
            assault.EnableInClassList("selected", chosenOrder == ExpeditionOrder.Assault);
            quiet.EnableInClassList("selected", chosenOrder == ExpeditionOrder.OpenGateQuietly);
            hold.EnableInClassList("selected", chosenOrder == ExpeditionOrder.Hold);
            RefreshContainerActions(command);
            Show(gate, siege);
            Show(objective, siege);
            Show(patrolText, siege);
            Show(alarmText, siege);
            if (siege)
            {
                ResumeWorldCamera();
                scene.Show(fort, campaign);
                FrameFortress();
                ShowSiegeState(fort);
                DescribeTarget(fort);
            }
            else
            {
                scene.Hide();
                // The opaque region chart fills the screen. Its UI panel renders independently.
                var camera = host.WorldCamera;
                if (camera.enabled && !suspendedWorldCamera)
                {
                    suspendedWorldCamera = camera;
                    camera.enabled = false;
                }
                RefreshPatronTraffic();
                drawing.Set(campaign, fort, world.Information.Knowledge, patronParties, selectedCell, PreviewOrigin);
                foreach (var node in campaign.Forts)
                {
                    var button = chart.Q<Button>("campaign-fort-" + node.Id);
                    if (button == null) continue;
                    button.EnableInClassList("selected", node.Id == fortId);
                    bool primary = campaign.Region != null && campaign.Region.TryGetSite(node.Id, out var site) && site.IsPrimary;
                    button.text = node.Label + (primary ? " · 최종 목표" : "") + (campaign.IsTransferUnlocked(node.Id) ? " · 전이 지점" : campaign.IsCaptured(node.Id) ? " · 점령" : GateLabel(campaign, node.Id));
                }
            }
            Show(depart, home || ContinuingTravel);
            Show(deploy, command);
            Show(withdraw, siege || phase == ExpeditionPhase.Outbound || phase == ExpeditionPhase.Waiting);
            if (ContinuingTravel) withdraw.text = "본거지로 귀환";
            depart.text = world.Outfitting.IsPreparing ? "보급 확인 · 출발" : "원정대 출정";
            bool canPlan = campaign.CanPlanDeparture(Destination, DepartureMode, departureTransferSite, out var departureReason);
            if (ContinuingTravel)
            {
                canPlan = selectedCell.HasValue ? campaign.CanContinueTravel(selectedCell.Value, out departureReason) :
                    campaign.CanEnterFort(fortId, chosenMode, out departureReason);
                depart.text = selectedCell.HasValue ? "선택한 칸으로 이동" : "요새 진입";
            }
            else if (selectedCell.HasValue) depart.text = "원정대 이동";
            HudIcons.Apply(depart, ContinuingTravel && !selectedCell.HasValue ? "fort" :
                world.Outfitting.IsPreparing && !selectedCell.HasValue ? "supplies" : "move", true, 16);
            depart.SetEnabled(ContinuingTravel ? canPlan : home && (world.Outfitting.IsPreparing || canPlan && selected.Count > 0));
            depart.tooltip = canPlan || world.Outfitting.IsPreparing ? "" : departureReason;
            deploy.text = "선택 예비대 투입";
            deploy.SetEnabled(command && entryId != null && selected.Count > 0);
            withdraw.SetEnabled(!campaign.IsWithdrawing);
            if (home && string.IsNullOrEmpty(result.text) && !string.IsNullOrEmpty(campaign.LastFortId))
            {
                var last = FindFort(campaign.LastFortId);
                result.text = $"{last?.Label} {(campaign.LastCaptured ? "점령" : "철수")} · {campaign.LastPartySize}명 귀환 · 부상 {campaign.LastWounded}명";
            }
        }

        private void RefreshEncounterBattle(BattlefieldView battle)
        {
            layer.EnableInClassList("siege", true); root.EnableInClassList("fortress-active", true);
            Show(chart, false); Show(viewport, true);
            Show(patronStatus, false);
            information.Refresh(false); encounters.Refresh(world, false);
            journey.Refresh(false);
            Show(transferControls, false);
            title.text = "평지 전장"; mapTitle.text = "";
            phaseText.text = battle.Phase == FieldBattlePhase.Withdrawing ? "출구로 철수 중" : battle.Phase == FieldBattlePhase.Complete ? "교전 종료" : "교전 중";
            modeText.text = "부대 교전"; rosterTitle.text = "참여 인원";
            int left = 0, right = 0, leftDown = 0, rightDown = 0, wounded = 0;
            foreach (var member in battle.Members)
            {
                if (member.Side == 0) { left++; if (member.Down) leftDown++; }
                else { right++; if (member.Down) rightDown++; }
                if (member.Wounded) wounded++;
            }
            count.text = $"아군 {left}명 · 상대 {right}명";
            battlefieldRoster.text = $"아군 쓰러짐 {leftDown} / {left}명   상대 쓰러짐 {rightDown} / {right}명\n부상자 {wounded}명";
            status.text = battle.Outcome; result.text = "초록 표식은 원정대, 붉은 표식은 상대 부대입니다.";
            targetHint.text = "철수 명령을 내리면 실제 입구까지 되돌아갑니다.";
            Show(modeChoices, false); Show(entries, false); Show(orders, false); Show(gate, false); Show(objective, false);
            Show(patrolText, false); Show(alarmText, false); Show(depart, false); Show(deploy, false);
            Show(enterSite, true); enterSite.text = "월드맵";
            HudIcons.Apply(enterSite, "world", true, 16);
            Show(withdraw, true); withdraw.text = "조우에서 철수"; withdraw.SetEnabled(battle.Phase == FieldBattlePhase.Fighting);
            ResumeWorldCamera(); scene.Show(battle, world.Battlefields); FrameFortress();
        }

        private string DescribeSituation(FortDefinition fort, ExpeditionPhase phase, bool command)
        {
            if (world.Campaign.ReturnProblem != null) return world.Campaign.ReturnProblem;
            var campaign = world.Campaign;
            if (selectedCell.HasValue && (phase == ExpeditionPhase.Home || ContinuingTravel))
                return DescribeCell(selectedCell.Value);
            if (phase == ExpeditionPhase.Waiting) return $"현지 ({campaign.TravelCell.Q}, {campaign.TravelCell.R}) 대기 · 다음 목적지를 선택하거나 귀환하세요.";
            if (phase == ExpeditionPhase.Home)
            {
                if (fort == null)
                {
                    foreach (var candidate in campaign.Forts)
                        if (world.Information.Knowledge.HasSite(candidate.Id)) return "지도에서 원정 목적지를 선택하세요.";
                    return "알려진 요새가 없습니다. 정보 수집으로 주변 지도를 밝혀 보세요.";
                }
                string state = campaign.IsCaptured(fort.Id) ? "점령 완료" : $"편도 {fort.TravelSeconds:0.#}초";
                if (campaign.Region is { } region && region.TryGetSite(fort.Id, out var site))
                {
                    if (region.TryFindPath(PreviewOrigin, site.Cell, out var route))
                    {
                        foreach (var cell in route)
                            if (!world.Information.Knowledge.IsKnown(cell)) return fort.Label + " · 미답사 경로";
                        double seconds = 0;
                        for (int i = 1; i < route.Count; i++) seconds += region.StepSeconds(route[i - 1], route[i]);
                        state = (campaign.IsCaptured(fort.Id) ? "점령 완료 · " : "") +
                            $"거리 {PreviewOrigin.DistanceTo(site.Cell)}칸 · 경로 {route.Count - 1}칸 · 편도 {seconds:0.#}초";
                    }
                    else state = $"거리 {PreviewOrigin.DistanceTo(site.Cell)}칸 · 이동 경로 없음";
                }
                int captives = campaign.CaptivesAt(fort.Id);
                return fort.Label + "  ·  " + state + GateLabel(campaign, fort.Id) + (captives > 0 ? $" · 아군 {captives}명 억류" : "");
            }
            if (phase == ExpeditionPhase.Siege)
            {
                if (campaign.IsWithdrawing) return "대원들이 요새에서 나오는 중입니다. 출구에 모이면 귀환합니다.";
                foreach (var member in campaign.Members)
                {
                    if (member.Down || string.IsNullOrEmpty(member.EntryId)) continue;
                    if (member.WaitingForPatrol) return $"{GridDisplayNames.Character(world, member.Id)} · 순찰대가 지나가기를 기다리는 중";
                    if (member.Order == ExpeditionOrder.OpenGateQuietly && fort.Layout.TryGetLever(member.Cell, out var opened) && campaign.ReadGateProgress(opened) >= 1)
                        return $"{GridDisplayNames.Character(world, member.Id)} · 성문을 열고 대기 중";
                }
                if (!command) return "자동 공략 중입니다. 원정대가 진입로를 고르고 목표로 이동합니다.";
                return selected.Count == 0 ? "예비대를 선택해 투입하거나 잠입한 대원 1명을 선택해 상자를 우클릭하세요."
                    : $"{selected.Count}명 선택 · 예비대는 입구로 투입하고, 잠입한 대원은 상자를 우클릭해 지시하세요.";
            }
            foreach (var cell in campaign.TravelPath)
                if (!world.Information.Knowledge.IsKnown(cell)) return "목적지로 이동 중 · 미답사 경로";
            return $"{fort?.Label ?? "목적지"}  ·  {(phase == ExpeditionPhase.Outbound ? "도착" : "귀환")}까지 {Math.Ceiling(campaign.TravelRemaining):0}초";
        }

        private void ShowSiegeState(FortDefinition fort)
        {
            var campaign = world.Campaign;
            var prisonRevision = (world.Facilities.LayoutRevision, world.Captivity.OccupancyRevision);
            if (shownPrisons != prisonRevision)
            {
                shownPrisons = prisonRevision;
                prisons.Clear();
                foreach (var facility in world.Facilities.Snapshots)
                    if (facility.Definition.PrisonCapacity > 0) prisons.Add(facility.Id);
                GridSandboxTools.SetChoices(capturePrison, prisons);
            }
            patrolText.text = $"식량 {campaign.RationsRemaining}개";
            foreach (var guard in campaign.Guards)
            {
                var capture = entries.Q<Button>("campaign-capture-" + guard.Id);
                bool eligible = campaign.CanCaptureGuard(guard.Id, capturePrison.value);
                Show(capture, !guard.Recruited && !guard.Captured && (guard.Down || guard.Wounded));
                capture.SetEnabled(eligible);
                if (guard.IsPatrol)
                    patrolText.text += $"  ·  {GuardDuty(guard)}  ·  포만감 {guard.HungerSatisfaction:P0}" +
                        (guard.Activity == ExpeditionGuardActivity.Duty ? $"  ·  시야 {(guard.Facing < 0 ? "←" : "→")} {guard.Sight}칸" : "");
            }
            alarmText.text = campaign.AlarmRaised ? "경보 발령" : "발각되지 않음";
            alarmText.EnableInClassList("raised", campaign.AlarmRaised);
            FortEntrance selectedEntry = null;
            foreach (var entrance in fort.Entrances) if (entrance.Id == entryId) selectedEntry = entrance;
            bool hasGate = fort.Layout.TryGetGateFor(selectedEntry, out var selectedGate);
            Show(gate, hasGate);
            double progress = hasGate ? campaign.ReadGateProgress(selectedGate) : 0;
            gate.text = progress >= 1 ? "성문 개방  ·  증원 가능" : $"성문 장치  {progress:P0}";
            objective.text = $"거점 점령  {campaign.ObjectiveProgress:P0}";
            foreach (var entrance in fort.Entrances)
            {
                var button = entries.Q<Button>("campaign-entry-" + entrance.Id);
                bool locked = entrance.RequiresGate && campaign.ReadGateProgress(fort.Layout.GateFor(entrance)) < 1;
                button.SetEnabled(!locked);
                button.text = entrance.Label + (locked ? " · 잠김" : "");
                button.EnableInClassList("selected", entryId == entrance.Id);
            }
        }

        private void RefreshPatronTraffic()
        {
            var traffic = world.PatronTraffic;
            patronTrips.Clear();
            traffic.CollectTrips(patronTrips);
            patronParties.Clear();
            patronText.Clear();
            foreach (var trip in patronTrips)
            {
                PatronRouteDefinition route = null;
                foreach (var candidate in traffic.Routes)
                    if (candidate.Id == trip.RouteId) { route = candidate; break; }
                var region = world.Campaign.Region;
                if (route == null || region == null || !world.Information.Knowledge.HasSite(route.HomeSite) ||
                    !region.TryGetSite(route.HomeSite, out var origin)) continue;
                if (patronText.Length > 0) patronText.AppendLine();
                if (region.TryGetCountry(origin.CountryId, out var country)) patronText.Append(country.Label).Append(" · ");
                int members = trip.Members.Count;
                if (trip.Travel.HasValue) members = trip.Travel.Value.Members.Count;
                patronText.Append(origin.Label).Append(" → ")
                    .Append(trip.Phase == PatronTripPhase.Outbound ? "가는 중" : trip.Phase == PatronTripPhase.Visiting ? "접대 중" : "귀향 중")
                    .Append(" · ").Append(members).Append("명");
                if (trip.Travel.HasValue)
                {
                    var party = trip.Travel.Value;
                    patronParties.Add(party);
                    patronText.Append(" · ").Append(party.Definition.Label);
                }
            }
            patronSummary.text = $"주변국 방문 · 왕복 완료 {traffic.CompletedTrips}회";
            patronDetails.text = patronText.Length > 0 ? patronText.ToString() : traffic.Enabled ? "방문객을 기다리고 있습니다." : "방문 접수 중지";
            patronText.Clear();
            foreach (var route in world.Campaign.Supplies)
            {
                if (!world.Information.Knowledge.HasSite(route.Definition.Source) || !world.Information.Knowledge.HasSite(route.Definition.Destination)) continue;
                if (!world.Campaign.Region.TryGetSite(route.Definition.Source, out var source) || !world.Campaign.Region.TryGetSite(route.Definition.Destination, out var destination)) continue;
                if (patronText.Length > 0) patronText.AppendLine();
                patronText.Append(source.Label).Append(" → ").Append(destination.Label).Append(" · ").Append(route.Reason ?? "보급 준비")
                    .Append(" · 입고 ").Append(route.Delivered).Append("개");
            }
            supplyDetails.text = patronText.ToString();
            supplyDetails.style.display = patronText.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private void RebuildChoices(FortDefinition fort, bool siege)
        {
            hexPins.Clear();
            chart.Clear();
            entries.Clear();
            shownPrisons = (-1, -1);
            if (!siege)
            {
                if (world.Campaign.Region is { } region)
                {
                    PinHex(new Label("던전 본거지"), region.Home, "campaign-location");
                    foreach (var site in region.Sites)
                    {
                        if (!world.Information.Knowledge.HasSite(site.Id)) continue;
                        if (!site.IsAttackTarget)
                        {
                            string label = site.Label;
                            if (region.TryGetCountry(site.CountryId, out var country)) label = country.Label + " · " + label;
                            var settlement = new Label(label) { name = "campaign-settlement-" + site.Id, tooltip = label, enableRichText = false };
                            PinHex(settlement, site.Cell, "campaign-location");
                            continue;
                        }
                        string id = site.Id;
                        var button = new Button(() => SelectFort(id)) { name = "campaign-fort-" + id,
                            tooltip = site.Label + (site.IsPrimary ? " · 최종 목표" : "") };
                        PinHex(button, site.Cell, "campaign-node");
                    }
                    return;
                }
                Pin(new Label("던전 본거지"), CampaignMapProjection.LegacyHome, "campaign-location");
                Pin(new Label("인간 주성 · 최종 목표"), CampaignMapProjection.LegacyCapital, "campaign-location");
                foreach (var node in world.Campaign.Forts)
                {
                    string id = node.Id;
                    var button = new Button(() => SelectFort(id)) { name = "campaign-fort-" + id };
                    Pin(button, new Vector2((float)node.MapX, (float)node.MapY), "campaign-node");
                }
                return;
            }
            foreach (var entrance in fort.Entrances)
            {
                string id = entrance.Id;
                if (entryId == null && (!entrance.RequiresGate || world.Campaign.ReadGateProgress(fort.Layout.GateFor(entrance)) >= 1)) entryId = id;
                var button = new Button(() => SelectEntry(id)) { name = "campaign-entry-" + id };
                button.AddToClassList("campaign-entry");
                entries.Add(button);
            }
            foreach (var guard in world.Campaign.Guards)
            {
                string id = guard.Id;
                var capture = new Button(() => CaptureGuard(id))
                {
                    name = "campaign-capture-" + id, text = EntryLabel(guard.EntryId) + " 경비 생포",
                    tooltip = "항복한 경비 곁에 대원이 있으면 생포합니다. 귀환 후 선택한 감옥으로 호송합니다."
                };
                capture.AddToClassList("campaign-entry");
                entries.Add(capture);
            }
            entries.Add(capturePrison);
        }

        private void OnViewportGeometry(GeometryChangedEvent evt) => FrameFortress();

        private Vector2 CameraViewportPoint(Vector2 panelPoint)
        {
            var panel = root.worldBound;
            return new Vector2((panelPoint.x - panel.xMin) / panel.width,
                (panel.yMax - panelPoint.y) / panel.height);
        }

        private void FrameFortress()
        {
            if (!IsShowingBattlefield || !(root.worldBound.width > 0 && root.worldBound.height > 0)) return;
            var clear = viewport.worldBound;
            // Keep the entrance and objective pickable above the command dock, even on a narrow display.
            var dock = layer.Q("campaign-sidebar").worldBound;
            if (dock.yMin > clear.center.y && dock.yMin < clear.yMax) clear.yMax = dock.yMin;
            if (!(clear.width > 0 && clear.height > 0)) return;
            var min = CameraViewportPoint(new Vector2(clear.xMin, clear.yMax));
            var max = CameraViewportPoint(new Vector2(clear.xMax, clear.yMin));
            scene.Frame(Rect.MinMaxRect(min.x, min.y, max.x, max.y));
        }

        private void OnFortressZoom(WheelEvent evt)
        {
            if (!IsShowingBattlefield || evt.delta.y == 0) return;
            scene.ZoomAt(CameraViewportPoint(evt.mousePosition), evt.delta.y);
            evt.StopPropagation();
        }

        private void OnFortressHover(PointerMoveEvent evt)
        {
            if (!IsShowingFortress || world != host.World || world.Campaign.Phase != ExpeditionPhase.Siege) return;
            hoverPoint = evt.position;
            DescribeTarget(FindFort(fortId));
        }

        private void OnFortressLeave(PointerLeaveEvent evt)
        {
            hoverPoint = null;
            targetHint.text = TargetLegend;
        }

        private const string TargetLegend = "예비대는 진입로와 명령을 선택해 투입하세요. 잠입한 대원 1명을 고른 뒤 상자를 우클릭하면 물품을 가져올 수 있습니다.";

        private static string GuardDuty(ExpeditionGuardView guard) => guard.Activity switch
        {
            ExpeditionGuardActivity.GoingToRest => "침대로 이동 중",
            ExpeditionGuardActivity.Resting => "수면 중",
            ExpeditionGuardActivity.GoingToMeal => "식당으로 이동 중",
            ExpeditionGuardActivity.ReturningToDuty => "초소로 복귀 중",
            ExpeditionGuardActivity.Down => "쓰러짐",
            ExpeditionGuardActivity.Recruited => "본거지 합류",
            ExpeditionGuardActivity.Captured => "생포 · 귀환 대기",
            ExpeditionGuardActivity.Away => "출정 중",
            _ => guard.IsPatrol ? "순찰 중" : "초소 경계 중"
        };

        private void DescribeTarget(FortDefinition fort)
        {
            if (hoverPoint is not { } point || !viewport.worldBound.Contains(point) ||
                !scene.TryPick(CameraViewportPoint(point), out var cell))
            {
                targetHint.text = TargetLegend;
                return;
            }

            var campaign = world.Campaign;
            bool directOrder = campaign.Mode == ExpeditionMode.Direct && !campaign.IsWithdrawing;
            foreach (var container in fort.Containers)
                if (container.Cell == cell)
                {
                    targetHint.text = container.Label + " · 대원 1명을 선택하고 우클릭해 물품을 확인하세요.";
                    return;
                }
            if (fort.Layout.TryGetLever(cell, out var targetGate))
                targetHint.text = campaign.ReadGateProgress(targetGate) >= 1 ? "성문 개폐기 · 개방 완료" :
                    directOrder ? "성문 개폐기 · 대원을 선택하고 누르면 순찰을 피해 성문을 엽니다." : "성문 개폐기";
            else if (cell == fort.Layout.Objective)
                targetHint.text = directOrder ? "점령 거점 · 대원을 선택하고 누르면 현재 진입로에서 거점으로 진격합니다." : "점령 거점";
            else if (cell == fort.DiningCell)
                targetHint.text = $"경비 식탁 · 식량 {campaign.RationsRemaining}개";
            else
            {
                foreach (var guard in campaign.Guards)
                    if (!guard.Recruited && guard.Cell == cell)
                    {
                        targetHint.text = $"{EntryLabel(guard.EntryId)} 경비 · {GuardDuty(guard)} · 포만감 {guard.HungerSatisfaction:P0}";
                        return;
                    }
                var entrance = EntranceAt(fort, cell);
                targetHint.text = entrance == null ? TargetLegend :
                    entrance.RequiresGate && campaign.ReadGateProgress(fort.Layout.GateFor(entrance)) < 1 ? entrance.Label + " · 성문을 열면 진입할 수 있습니다." :
                    directOrder ? entrance.Label + " · 대원을 선택하고 누르면 이곳으로 투입합니다." : entrance.Label;
            }
        }

        private static FortEntrance EntranceAt(FortDefinition fort, CellCoord cell)
        {
            foreach (var entrance in fort.Entrances)
                if (entrance.Cell == cell) return entrance;
            return null;
        }

        private void OnFortressClick(ClickEvent evt)
        {
            if ((evt.button != 0 && evt.button != 1) || !IsShowingFortress || world != host.World ||
                world.Campaign.Phase != ExpeditionPhase.Siege || world.Campaign.Mode != ExpeditionMode.Direct ||
                world.Campaign.IsWithdrawing || !scene.TryPick(CameraViewportPoint(evt.position), out var cell)) return;
            var fort = FindFort(fortId);
            if (evt.button == 1)
            {
                containerId = null;
                foreach (var container in fort.Containers)
                    if (container.Cell == cell) { containerId = container.Id; break; }
                RefreshContainerActions(true);
                evt.StopPropagation();
                return;
            }
            if (fort.Layout.TryGetLever(cell, out var targetGate))
            {
                var entrance = QuietEntry(fort, targetGate);
                if (world.Campaign.ReadGateProgress(targetGate) >= 1) result.text = "성문이 이미 열려 있습니다.";
                else if (entrance == null) result.text = "개폐기로 진입할 수 있는 입구가 없습니다.";
                else DeployAt(entrance.Id, ExpeditionOrder.OpenGateQuietly);
            }
            else if (cell == fort.Layout.Objective)
            {
                DeployAt(entryId, ExpeditionOrder.Assault);
            }
            else
            {
                var entrance = EntranceAt(fort, cell);
                if (entrance != null)
                    DeployAt(entrance.Id, chosenOrder == ExpeditionOrder.OpenGateQuietly && !entrance.TargetsGate ? ExpeditionOrder.Hold : chosenOrder);
            }
            evt.StopPropagation();
        }

        private readonly Dictionary<VisualElement, HexCoord> hexPins = new();

        private void PinHex(VisualElement element, HexCoord cell, string styleClass)
        {
            element.AddToClassList(styleClass);
            if (element is Label) element.pickingMode = PickingMode.Ignore;
            hexPins.Add(element, cell);
            chart.Add(element);
            PositionHexPin(element, cell);
        }

        private void PositionHexPin(VisualElement element, HexCoord cell)
        {
            if (world?.Campaign.Region is not { } region) return;
            var projection = new CampaignMapProjection(region, new Rect(0, 0, chart.contentRect.width, chart.contentRect.height));
            var point = projection.Center(cell);
            element.style.left = point.x;
            element.style.top = point.y;
            element.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
        }

        private void OnChartGeometry(GeometryChangedEvent evt)
        {
            foreach (var pin in hexPins) PositionHexPin(pin.Key, pin.Value);
            chart.MarkDirtyRepaint();
        }

        private void Pin(VisualElement element, Vector2 point, string styleClass)
        {
            element.AddToClassList(styleClass);
            if (element is Label) element.pickingMode = PickingMode.Ignore;
            element.style.left = Length.Percent(Mathf.Clamp(point.x * 100, 7, 93));
            element.style.top = Length.Percent(Mathf.Clamp(point.y * 100 + 3, 3, 93));
            chart.Add(element);
        }

        private HexCoord PreviewOrigin
        {
            get
            {
                var campaign = world.Campaign;
                if (ContinuingTravel) return campaign.TravelCell;
                if (campaign.Region is not { } region) return default;
                return departureTransferSite != null && region.TryGetSite(departureTransferSite, out var site)
                    ? site.Cell : region.Home;
            }
        }

        private string DescribeCell(HexCoord cell)
        {
            string label = $"목적지 ({cell.Q}, {cell.R})";
            var region = world.Campaign.Region;
            var origin = PreviewOrigin;
            if (!world.Information.Knowledge.IsKnown(cell)) return label + " · 미탐사 지역 · 도착 후 주변 공개";
            if (!region.TryFindPath(origin, cell, out var route)) return label + " · 이동 경로 없음";
            foreach (var step in route)
                if (!world.Information.Knowledge.IsKnown(step)) return label + " · 미답사 경로";
            double seconds = 0;
            for (int i = 1; i < route.Count; i++) seconds += region.StepSeconds(route[i - 1], route[i]);
            return label + $" · 경로 {route.Count - 1}칸 · 편도 {seconds:0.#}초";
        }

        private void OnMapClick(ClickEvent evt)
        {
            for (var target = evt.target as VisualElement; target != null && target != chart; target = target.parent)
                if (target is Button) return;
            if (world == null || world.Outfitting.IsPreparing || world.Campaign.Region is not { } region ||
                (world.Campaign.Phase != ExpeditionPhase.Home && !ContinuingTravel)) return;
            var projection = new CampaignMapProjection(region, new Rect(0, 0, chart.contentRect.width, chart.contentRect.height));
            if (!projection.TryCell(chart.WorldToLocal(evt.position), out var cell) || !region.TryGetCell(cell, out _)) return;
            selectedCell = cell; fortId = null; result.text = ""; RefreshNow();
        }

        private void SelectFort(string id)
        {
            if (world.Campaign.Phase == ExpeditionPhase.Siege && world.Campaign.FortId == id) { EnterSite(); return; }
            if ((world.Campaign.Phase != ExpeditionPhase.Home && !ContinuingTravel) || world.Outfitting.IsPreparing || !world.Information.Knowledge.HasSite(id)) return;
            fortId = id; selectedCell = null;
            if (ContinuingTravel && world.Campaign.Region is { } region && region.TryGetSite(id, out var site) &&
                site.Cell != world.Campaign.TravelCell)
            { selectedCell = site.Cell; fortId = null; }
            if (chosenMode == ExpeditionMode.Travel || ContinuingTravel && chosenMode == ExpeditionMode.Reconnaissance) chosenMode = ExpeditionMode.Direct;
            if (world.Campaign.Phase == ExpeditionPhase.Home && world.Campaign.IsTransferUnlocked(id)) departureTransferSite = id;
            result.text = "";
            RefreshNow();
        }

        private void SelectEntry(string id)
        {
            entryId = id;
            foreach (var entrance in FindFort(fortId).Entrances)
                if (entrance.Id == id && !entrance.TargetsGate && chosenOrder == ExpeditionOrder.OpenGateQuietly) chosenOrder = ExpeditionOrder.Hold;
            RefreshNow();
        }

        private void Direct() { chosenMode = ExpeditionMode.Direct; RefreshNow(); }
        private void Reconnaissance() { chosenMode = ExpeditionMode.Reconnaissance; RefreshNow(); }
        private void Automatic() { chosenMode = ExpeditionMode.Automatic; RefreshNow(); }
        private void Assault() { chosenOrder = ExpeditionOrder.Assault; RefreshNow(); }
        private FortEntrance QuietEntry(FortDefinition fort, FortGate target = null)
        {
            FortEntrance first = null;
            foreach (var entrance in fort.Entrances)
            {
                if (!entrance.TargetsGate || entrance.RequiresGate || !fort.Layout.TryGetGateFor(entrance, out var gate) || target != null && gate != target ||
                    world.Campaign.ReadGateProgress(gate) >= 1) continue;
                if (entrance.Id == entryId) return entrance;
                first ??= entrance;
            }
            return first;
        }

        private static string GateLabel(ExpeditionMap campaign, string fortId) =>
            campaign.TryReadGateSummary(fortId, out var summary) && summary.AnyOpen
                ? summary.AllOpen ? " · 성문 개방" : $" · 성문 {summary.OpenCount}/{summary.TotalCount} 개방" : "";

        private void Quiet()
        {
            var entrance = QuietEntry(FindFort(fortId));
            if (entrance == null) return;
            chosenOrder = ExpeditionOrder.OpenGateQuietly;
            entryId = entrance.Id;
            RefreshNow();
        }

        private void RefreshRoster(ExpeditionPhase phase)
        {
            ids.Clear();
            int reserve = 0;
            if (phase == ExpeditionPhase.Home)
            {
                foreach (string id in world.Residents.EnrolledResidents)
                {
                    ids.Add(id);
                    bool ready = world.Campaign.CanDepart(id);
                    UpdatePerson(id, ready ? "" : "현재 출정 불가", ready);
                    if (ready) reserve++;
                }
            }
            else
            {
                foreach (var member in world.Campaign.Members)
                {
                    bool waiting = string.IsNullOrEmpty(member.EntryId);
                    ids.Add(member.Id);
                    string detail = MemberStatus(member, phase);
                    if (!string.IsNullOrEmpty(member.InteractionResult)) detail += " · " + member.InteractionResult;
                    if (member.Down) detail += " · 쓰러짐";
                    else if (member.Wounded) detail += " · 부상";
                    bool eligible = IsShowingFortress && phase == ExpeditionPhase.Siege && world.Campaign.Mode == ExpeditionMode.Direct &&
                        !world.Campaign.IsWithdrawing && !member.Down;
                    if (eligible && waiting) reserve++;
                    UpdatePerson(member.Id, detail, eligible);
                }
            }
            if (ids.Count != people.Count)
            {
                removed.Clear();
                foreach (var id in people.Keys)
                    if (!ids.Contains(id)) removed.Add(id);
                foreach (var id in removed)
                {
                    people[id].button.RemoveFromHierarchy();
                    people.Remove(id);
                    selected.Remove(id);
                }
            }
            count.text = phase == ExpeditionPhase.Home ? $"선택 {selected.Count}명 / 출정 가능 {reserve}명"
                : phase == ExpeditionPhase.Siege && world.Campaign.Mode == ExpeditionMode.Direct && !world.Campaign.IsWithdrawing
                    ? $"선택 {selected.Count}명 / 예비대 {reserve}명" : $"원정대 {ids.Count}명";
        }

        private string MemberStatus(ExpeditionMemberView member, ExpeditionPhase phase)
        {
            if (phase != ExpeditionPhase.Siege) return phase == ExpeditionPhase.Waiting ? "현지 대기" : phase == ExpeditionPhase.Outbound ? "행군 중" : "귀환 중";
            if (string.IsNullOrEmpty(member.EntryId)) return "예비대";
            if (world.Campaign.IsWithdrawing) return $"출구로 철수 {member.Cell}";
            if (member.Order == ExpeditionOrder.TakeFromContainer) return $"물품 가져오는 중 {member.Cell}";
            if (member.Order == ExpeditionOrder.Hold) return $"잠입 · 대기 명령 {member.Cell}";
            if (member.WaitingForPatrol) return FindFort(fortId).Layout.IsCover(member.Cell)
                ? $"엄폐 · 순찰 대기 {member.Cell}" : $"순찰 대기 {member.Cell}";
            if (member.Order == ExpeditionOrder.OpenGateQuietly && FindFort(fortId).Layout.TryGetLever(member.Cell, out var opened) && world.Campaign.ReadGateProgress(opened) >= 1)
                return "개폐기에서 대기";
            return $"{(member.CrossedGate ? "성문 통과" : EntryLabel(member.EntryId))} {member.Cell}";
        }

        private string EntryLabel(string id)
        {
            var fort = FindFort(fortId);
            foreach (var entry in fort.Entrances)
                if (entry.Id == id) return entry.Label;
            return id;
        }

        private void UpdatePerson(string id, string detail, bool selectable)
        {
            if (!people.TryGetValue(id, out var row))
            {
                var created = new Button(() => Toggle(id)) { name = "campaign-resident-" + id, enableRichText = false };
                created.AddToClassList("campaign-member");
                row = (created, null, false);
                people.Add(id, row);
                roster.Add(created);
            }
            if (!selectable) selected.Remove(id);
            bool marked = selected.Contains(id);
            var button = row.button;
            button.SetEnabled(selectable && !world.Outfitting.IsPreparing);
            button.EnableInClassList("selected", marked);
            if (row.detail != detail || row.marked != marked)
            {
                button.text = (marked ? "✓  " : "") + id + (detail.Length > 0 ? "   ·   " + detail : "");
                people[id] = (button, detail, marked);
            }
            button.EnableInClassList("campaign-report", !selectable && world.Campaign.Phase != ExpeditionPhase.Home);
        }

        private void Toggle(string id)
        {
            if (!selected.Remove(id)) selected.Add(id);
            RefreshNow();
        }

        private List<string> Party()
        {
            var party = new List<string>(selected.Count);
            foreach (var id in ids) if (selected.Contains(id)) party.Add(id);
            return party;
        }

        private void Depart()
        {
            if (ContinuingTravel)
            {
                string travelReason;
                bool moved = selectedCell.HasValue ? world.Campaign.TryContinueTravel(selectedCell.Value, out travelReason) :
                    world.Campaign.TryEnterFort(fortId, chosenMode, out travelReason);
                RefreshNow(); result.text = moved ? "원정대 명령을 전달했습니다." : travelReason; return;
            }
            bool handled = journey.TryHandleDepart(out bool ok, out string reason);
            if (!handled) ok = host.World.Campaign.TryDepart(Destination, Party(), DepartureMode, out reason, departureTransferSite);
            RefreshNow();
            result.text = ok ? handled ? reason : "원정대가 출발했습니다." : reason;
        }

        private void RefreshTransferControls(bool home, bool siege)
        {
            bool visible = !siege && battleId == null;
            Show(transferControls, visible);
            if (!visible) return;
            string returnSite = transferReturn.index >= 0 && transferReturn.index < transferSites.Count
                ? transferSites[transferReturn.index] : world.Campaign.ReturnTransferSite;
            transferSites.Clear();
            var labels = new List<string>();
            foreach (var fort in world.Campaign.Forts)
                if (world.Campaign.IsTransferUnlocked(fort.Id)) { transferSites.Add(fort.Id); labels.Add(fort.Label); }
            var origins = new List<string> { "도보" };
            origins.AddRange(labels);
            transferOrigin.choices = origins;
            int origin = transferSites.IndexOf(departureTransferSite);
            transferOrigin.SetValueWithoutNotify(origins[origin + 1]);
            transferReturn.choices = labels;
            int returning = transferSites.IndexOf(returnSite);
            transferReturn.SetValueWithoutNotify(labels.Count == 0 ? "" : labels[Math.Max(0, returning)]);
            Show(transferOrigin, home);
            transferOrigin.SetEnabled(!world.Outfitting.IsPreparing);
            Show(transferReturn, !home);
            Show(returnViaTransfer, !home);
            Show(transferHome, !home);
            // The campaign owns travel and encounter eligibility; commands recheck it on click.
            bool canTransfer = world.Campaign.CanTransferHome(out var reason);
            transferHome.SetEnabled(canTransfer);
            transferHome.tooltip = canTransfer ? "" : reason;
            returnViaTransfer.SetEnabled(!home && (world.Campaign.Phase == ExpeditionPhase.Outbound || world.Campaign.Phase == ExpeditionPhase.Returning) && transferSites.Count > 0);
            returnViaTransfer.tooltip = transferSites.Count == 0 ? "요새를 점령하면 귀환 전송진이 해금됩니다." : "선택한 전송진까지 이동한 뒤 본거지로 전송할 수 있습니다.";
            if (home)
            {
                bool canPlan = world.Campaign.CanPlanDeparture(Destination, DepartureMode, departureTransferSite, out var planReason);
                transferHint.text = !canPlan ? planReason : departureTransferSite == null ? "본거지에서 걸어서 출발합니다." : "선택한 전송진에서 여정을 시작합니다.";
            }
            else transferHint.text = canTransfer ? "전송진에 도착했습니다. 본거지로 전송할 수 있습니다." :
                world.Campaign.AwaitingTransfer ? reason : string.IsNullOrEmpty(world.Campaign.ReturnTransferSite) ? reason :
                FindFort(world.Campaign.ReturnTransferSite)?.Label + " 전송진으로 이동 중 · " + reason;
        }

        private void TransferOriginChanged(ChangeEvent<string> evt)
        {
            int index = transferOrigin.index - 1;
            departureTransferSite = index >= 0 && index < transferSites.Count ? transferSites[index] : null;
            RefreshNow();
        }

        private void ReturnViaTransfer()
        {
            int index = transferReturn.index;
            if (index < 0 || index >= transferSites.Count) return;
            bool ok = world.Campaign.TryReturnViaTransfer(transferSites[index], out var reason);
            RefreshNow();
            result.text = ok ? "선택한 전송진으로 귀환합니다." : reason;
        }

        private void TransferHome()
        {
            bool ok = world.Campaign.TryTransferHome(out var reason);
            RefreshNow();
            result.text = ok ? "원정대가 본거지로 전송되었습니다." : reason;
        }

        private void Deploy() => DeployAt(entryId, chosenOrder);

        private void DeployAt(string route, ExpeditionOrder order)
        {
            var party = Party();
            foreach (var member in host.World.Campaign.Members)
                if (selected.Contains(member.Id) && !string.IsNullOrEmpty(member.EntryId))
                {
                    result.text = "투입 명령은 예비대만 선택하세요. 잠입한 대원은 상자를 우클릭해 지시할 수 있습니다.";
                    return;
                }
            bool ok = host.World.Campaign.TryDeploy(route, party, order, out string reason);
            if (ok) { entryId = route; chosenOrder = order; }
            RefreshNow();
            result.text = ok ? $"{EntryLabel(route)}로 {party.Count}명 투입 · {(order == ExpeditionOrder.Hold ? "잠입 후 대기" : order == ExpeditionOrder.OpenGateQuietly ? "순찰을 피해 개문 후 대기" : "돌파 후 거점 점령")}" : reason;
        }

        private void RefreshContainerActions(bool command)
        {
            if (!command || containerId == null || !world.Campaign.TryReadContainer(containerId, out var view))
            {
                Show(containerActions, false);
                shownContainerId = null;
                return;
            }
            Show(containerActions, true);
            bool changed = shownContainerId != containerId || shownContainerOpened != view.Opened || shownContainerStock.Count != view.Items.Count;
            if (!changed)
                for (int i = 0; i < view.Items.Count; i++)
                    if (shownContainerStock[i] != (view.Items[i].Item, view.Items[i].Available)) { changed = true; break; }
            if (!changed) return;
            shownContainerId = containerId;
            shownContainerOpened = view.Opened;
            shownContainerStock.Clear();
            containerActions.Clear();
            string label = containerId;
            foreach (var definition in FindFort(fortId).Containers)
                if (definition.Id == containerId) { label = definition.Label; break; }
            var heading = new Label(label + (view.Opened ? " · 열림" : " · 닫힘 · 가져오기 지시 시 개방")) { enableRichText = false };
            heading.AddToClassList("campaign-caption");
            containerActions.Add(heading);
            foreach (var stock in view.Items)
            {
                shownContainerStock.Add((stock.Item, stock.Available));
                string item = stock.Item, target = containerId;
                var button = new Button(() => TakeFromContainer(target, item))
                {
                    name = "campaign-take-" + target + "-" + item,
                    text = host.Definition.ItemDisplayName(item) + " · " + stock.Available + "개 · 전부 가져오기",
                    enableRichText = false
                };
                button.AddToClassList("campaign-entry");
                button.SetEnabled(stock.Available > 0);
                containerActions.Add(button);
            }
            if (view.Items.Count == 0) containerActions.Add(new Label("남은 물품이 없습니다."));
        }

        private void TakeFromContainer(string target, string item)
        {
            if (world != host.World || !IsShowingFortress) return;
            var party = Party();
            if (party.Count != 1)
            {
                result.text = "물품을 가져올 대원을 1명만 선택하세요.";
                return;
            }
            foreach (var member in world.Campaign.Members)
                if (member.Id == party[0] && string.IsNullOrEmpty(member.EntryId))
                {
                    result.text = "예비대를 먼저 잠입시킨 뒤 물품을 가져오도록 지시하세요.";
                    return;
                }
            if (!world.Campaign.TryReadContainer(target, out var view))
            {
                result.text = "상자를 찾을 수 없습니다.";
                RefreshNow();
                return;
            }
            int units = 0;
            foreach (var stock in view.Items) if (stock.Item == item) { units = stock.Available; break; }
            bool ok = world.Campaign.TryTakeFromContainer(party[0], target, item, units, out var reason);
            RefreshNow();
            result.text = ok ? "상자 개방과 물품 운반을 지시했습니다." : reason;
        }

        private void Withdraw()
        {
            string reason;
            bool ok = battleId != null ? host.World.Encounters.TryCancel(battleEncounter, out reason) : host.World.Campaign.TryWithdraw(out reason);
            RefreshNow();
            result.text = ok ? "철수 명령을 전달했습니다." : reason;
        }

        private void CaptureGuard(string id)
        {
            bool ok = host.World.Campaign.TryCaptureGuard(id, capturePrison.value, out var reason);
            RefreshNow();
            result.text = ok ? "경비를 생포했습니다. 귀환하면 선택한 감옥으로 호송합니다." : reason;
        }

        private void ResizeWindow(GeometryChangedEvent evt) => layer.EnableInClassList("compact", evt.newRect.width < 730);
        private void ResumeWorldCamera()
        {
            if (!suspendedWorldCamera) return;
            suspendedWorldCamera.enabled = true;
            suspendedWorldCamera = null;
        }

        internal void Unbind()
        {
            host.ShowHomePresentation(true);
            if (IsOpen) toolbar.SetEnabled(toolbarWasEnabled);
            IsOpen = false;
            scene.Dispose();
            ResumeWorldCamera();
            root.RemoveFromClassList("fortress-active");
            enterSite.clicked -= SwitchMap;
            close.clicked -= Close;
            depart.clicked -= Depart;
            deploy.clicked -= Deploy;
            withdraw.clicked -= Withdraw;
            direct.clicked -= Direct;
            automatic.clicked -= Automatic;
            assault.clicked -= Assault;
            quiet.clicked -= Quiet;
            layer.UnregisterCallback<KeyDownEvent>(OnKey);
            window.UnregisterCallback<GeometryChangedEvent>(ResizeWindow);
            chart.UnregisterCallback<GeometryChangedEvent>(OnChartGeometry);
            chart.UnregisterCallback<ClickEvent>(OnMapClick);
            viewport.UnregisterCallback<GeometryChangedEvent>(OnViewportGeometry);
            viewport.UnregisterCallback<ClickEvent>(OnFortressClick);
            viewport.UnregisterCallback<WheelEvent>(OnFortressZoom);
            viewport.UnregisterCallback<PointerMoveEvent>(OnFortressHover);
            viewport.UnregisterCallback<PointerLeaveEvent>(OnFortressLeave);
            layer.RemoveFromClassList("is-open");
            hexPins.Clear();
            chart.Clear();
            roster.Clear();
            entries.Clear();
            drawing.Unbind();
            information.Unbind();
            encounters.Dispose();
            journey.Dispose();
            victoryBanner.RemoveFromHierarchy();
            patronStatus.RemoveFromHierarchy();
            transferOrigin.UnregisterValueChangedCallback(TransferOriginChanged);
            transferControls.RemoveFromHierarchy();
            reconnaissance.clicked -= Reconnaissance;
            reconnaissance.RemoveFromHierarchy();
        }
    }
}
