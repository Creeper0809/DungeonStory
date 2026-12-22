using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    // Sandbox interaction only. Placement rules and writes remain in GridWorld.
    public sealed class GridSandboxTools : MonoBehaviour
    {
        [SerializeField] private GridWorldBehaviour host;
        [SerializeField] private UIDocument document;
        private VisualElement toolbar;
        private Label status;
        private Label environment;
        private GridPreservationNotice preservationNotice;
        private GridGasOverlay gasOverlay;
        private GridFacilityPanel facilities;
        internal string SelectedFacilityId => isActiveAndEnabled ? facilities?.SelectedFacilityId : null;
        internal string SelectedCharacterId => isActiveAndEnabled ? facilities?.SelectedCharacterId : null;
        private GridWorkBoard workBoard;
        private GridEquipmentPanel equipment;
        private GridResearchPanel studies;
        private GridRuneWorkshopPanel runeWorkshop;
        private GridCharacterOrders characterOrders;
        private GridWorkOrders workOrders;
        private InputAction escape;
        private GridOrderAreaOverlay orderAreaPreview;
        private GridPlacementPreview placementPreview;
        private GridMultiSelection multi;
        private GridColonyHud colonyHud;
        private LocalMapHud localMap;
        private HudIconBar iconBar;
        private Button equipmentOpen, questsOpen;
        private GridQuestPanel quests;
        private GridCampaignPanel campaign;
        private GridCaravanPanel caravan;
        private float shownSpeed = -1;
        private GridFacilityView facilityView;
        private VisualElement conversationBubbles;
        private int visibleBubbles;
#if DUNGEONSTORY_GRID_RENDERED_QA
        internal int VisibleConversationBubbles => visibleBubbles;
#endif
        private DropdownField sourceChannel, gasChannel;
        private DropdownField doorBlueprintField;
        private static readonly Unity.Profiling.ProfilerMarker DefinitionsMarker = new("Sandbox.Definitions");
        private static readonly Unity.Profiling.ProfilerMarker OrdersMarker = new("Sandbox.Orders");
        private static readonly Unity.Profiling.ProfilerMarker ColonyMarker = new("Sandbox.ColonyHud");
        private static readonly Unity.Profiling.ProfilerMarker WorkBoardMarker = new("Sandbox.WorkBoard");
        private static readonly Unity.Profiling.ProfilerMarker CampaignMarker = new("Sandbox.Campaign");
        private static readonly Unity.Profiling.ProfilerMarker FacilitiesMarker = new("Sandbox.Facilities");
        private static readonly Unity.Profiling.ProfilerMarker PreservationMarker = new("Sandbox.Preservation");
        private static readonly Unity.Profiling.ProfilerMarker CaravanMarker = new("Sandbox.Caravan");
        private static readonly Unity.Profiling.ProfilerMarker EnvironmentMarker = new("Sandbox.Environment");
        private readonly List<BoundaryConstructionDefinition> doorBlueprints = new();
        private DungeonStory.World.Runtime.GridWorld doorBlueprintWorld;
        private int boundaryBlueprintCount = -1;
        private DropdownField stairwayBlueprint;
        private readonly List<StairwaySO> stairwayBlueprints = new();
        private DungeonStory.World.Authoring.GridDefinitionSO stairwayDefinition;
        private int stairwayCount = -1;

        private void RefreshStairways()
        {
            if (stairwayBlueprint == null || host?.Definition == null) return;
            var definition = host.Definition;
            if (ReferenceEquals(stairwayDefinition, definition) && stairwayCount == definition.StairwayCount) return;
            string selected = stairwayBlueprint.index >= 0 && stairwayBlueprint.index < stairwayBlueprints.Count
                ? stairwayBlueprints[stairwayBlueprint.index].Id : null;
            var entries = new List<StairwaySO>();
            var labels = new List<string>();
            var identities = new HashSet<string>(StringComparer.Ordinal);
            int selectedIndex = -1;
            for (int i = 0; i < definition.StairwayCount; i++)
            {
                var stairway = definition.ReadStairway(i);
                stairway.CreateLink("stairway-preview", new CellCoord(0, 0), new CellCoord(0, 1));
                if (!identities.Add(stairway.Id)) throw new InvalidOperationException("Duplicate stairway identity: " + stairway.Id);
                if (stairway.Id == selected) selectedIndex = entries.Count;
                entries.Add(stairway); labels.Add(stairway.Id);
            }
            stairwayBlueprints.Clear(); stairwayBlueprints.AddRange(entries);
            stairwayBlueprint.choices = labels;
            stairwayBlueprint.SetValueWithoutNotify(labels.Count > 0 ? labels[selectedIndex >= 0 ? selectedIndex : 0] : string.Empty);
            stairwayBlueprint.SetEnabled(labels.Count > 0);
            stairwayBlueprint.tooltip = labels.Count > 0 ? string.Empty : "등록된 계단 정의가 없습니다.";
            var button = toolbar.Q<Button>("stairs");
            button.SetEnabled(labels.Count > 0); button.tooltip = stairwayBlueprint.tooltip;
            stairwayDefinition = definition; stairwayCount = definition.StairwayCount;
        }

        private string StairwayLabel(string id)
        {
            foreach (var stairway in stairwayBlueprints)
                if (stairway.Id == id) return stairway.DisplayName;
            return string.Empty;
        }

        private void RefreshDoorBlueprints()
        {
            var field = doorBlueprintField;
            if (field == null || host?.World == null) return;
            var definitions = host.World.Construction.BoundaryDefinitions;
            if (ReferenceEquals(doorBlueprintWorld, host.World) && boundaryBlueprintCount == definitions.Count) return;
            string selected = field.index >= 0 && field.index < doorBlueprints.Count ? doorBlueprints[field.index].Id : null;
            doorBlueprints.Clear(); var labels = new List<string>(); int selectedIndex = -1;
            foreach (var definition in definitions)
                if (definition.Kind == BoundaryKind.ClosedDoor)
                {
                    if (definition.Id == selected) selectedIndex = doorBlueprints.Count;
                    doorBlueprints.Add(definition); labels.Add(definition.DisplayName);
                }
            field.choices = labels;
            field.SetValueWithoutNotify(labels.Count > 0 ? labels[selectedIndex >= 0 ? selectedIndex : 0] : string.Empty);
            field.SetEnabled(labels.Count > 0);
            doorBlueprintWorld = host.World; boundaryBlueprintCount = definitions.Count;
        }
#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
        public string SavePath { get; set; }
#else
        private string SavePath { get; set; }
#endif
        public string LastPersistenceError { get; private set; }
        internal DemoGameEntry DemoSession { get; set; }
        internal void UseSaveSlot(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Missing save slot.", nameof(path));
            SavePath = path;
        }
        private long displayedEnvironment = -1, displayedRooms = -1;
        private CellCoord? displayedCell;
        private RoomInfo displayedRoom;
        private bool environmentSampleShown;
        private readonly List<(EnvironmentChannelDefinition definition, string value)> environmentValues = new();
        private char[] environmentNumber = new char[64];
        private CellCoord? linkStart;
        private GridNavigationView navigationView;
        private Label movement;
        private Rect originalCameraRect;
        private VisualElement batchRow;
        private readonly List<(Button button, Action handler)> toolbarActions = new List<(Button, Action)>();
        private readonly List<(Button button, Action handler)> debugActions = new List<(Button, Action)>();
        private bool started;
        private string mode = "select";
        private readonly Dictionary<BoundaryCoord, CellBoundary> pendingBoundaries = new Dictionary<BoundaryCoord, CellBoundary>();
        private bool collectingBoundaries;
        public int PendingBoundaryCount => pendingBoundaries.Count;
        private DungeonStory.World.Runtime.GridWorld toolsWorld;
        private int channelCount = -1;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        //////////////////////////////
        // 디버그 설정 영역
        //////////////////////////////
        private string debugChannel = EnvironmentChannels.Temperature;
        private float debugAmount = 1;
        public float LastDebugApplied { get; private set; }
        public string LastDebugFailure { get; private set; }
#endif
        public GridFailure LastFailure { get; private set; }
        private static readonly CellCoord[] Single = { new CellCoord(0, 0) };
        private static readonly Footprint Block = new Footprint(Single, OccupancyLayer.Structure, providesSupport: true, blocksMovement: true);
        private static readonly Footprint Wide = new Footprint(new[] { new CellCoord(0, 0), new CellCoord(1, 0) }, OccupancyLayer.Structure, providesSupport: true, blocksMovement: true);
        private static readonly Footprint Corner = new Footprint(new[] { new CellCoord(0, 0), new CellCoord(1, 0), new CellCoord(0, 1) }, OccupancyLayer.Structure, providesSupport: true, blocksMovement: true);
        private static readonly Footprint Utility = new Footprint(Single, OccupancyLayer.Utility);


        //////////////////////////////
        // Unity 수명 영역
        //////////////////////////////
        private void Start()
        {
            started = true;
            if (document == null || host == null) throw new InvalidOperationException("Sandbox tools need a world and UI document.");
            facilityView = host.GetComponent<GridFacilityView>();
            if (document.isActiveAndEnabled && document.rootVisualElement != null) BindToolbar();
        }

        private void OnEnable()
        {
            if (started && toolbar == null && document != null && document.isActiveAndEnabled && document.rootVisualElement?.panel != null)
                BindToolbar();
        }

        private static void BindProfiles<T>(DropdownField field, ReadOnlySpan<T> profiles, string defaultChoice) where T : ScriptableObject
        {
            var choices = new List<string> { defaultChoice };
            foreach (var profile in profiles)
            {
                if (profile == null || choices.Contains(profile.name))
                    throw new InvalidOperationException("Missing or duplicate world profile in " + field.name);
                choices.Add(profile.name);
            }
            SetChoices(field, choices);
        }

        private void BindToolbar()
        {
            if (host == null || document == null || host.World == null)
                throw new InvalidOperationException("Grid sandbox tools need a live world and UI document.");
            var settings = host.Definition.SandboxSettings;
            SavePath ??= settings.SavePath;
            toolbar = document.rootVisualElement.Q("toolbar");
            settings.Validate(tool => toolbar.Q<Button>(tool) != null,
                channel => host.World.Environment.TryGetChannel(channel, out _));
            conversationBubbles = document.rootVisualElement.Q("conversation-bubbles");
            status = toolbar.Q<Label>("status");
            environment = toolbar.Q<Label>("environment");
            preservationNotice = new GridPreservationNotice(toolbar.Q<Label>("preservation-notice"));
            movement = toolbar.Q<Label>("movement");
            navigationView = host.GetComponent<GridNavigationView>();
            gasOverlay = host.GetComponent<GridGasOverlay>();
            doorBlueprintField = toolbar.Q<DropdownField>("door-blueprint");
            BindProfiles(toolbar.Q<DropdownField>("door-profile"), host.Definition.DoorProfiles, "기본");
            RefreshDoorBlueprints();
            var doorBlueprint = doorBlueprintField;
            stairwayBlueprint = new DropdownField("계단 종류") { name = "stairway-blueprint" };
            stairwayBlueprint.formatListItemCallback = StairwayLabel;
            stairwayBlueprint.formatSelectedValueCallback = StairwayLabel;
            stairwayBlueprint.AddToClassList("facility-type");
            doorBlueprint.parent.Insert(doorBlueprint.parent.IndexOf(doorBlueprint) + 1, stairwayBlueprint);
            RefreshStairways();
            BindProfiles(toolbar.Q<DropdownField>("mover-profile"), host.Definition.TraversalProfiles, "Current mover");
            BindProfiles(toolbar.Q<DropdownField>("builder-profile"), host.Definition.BuilderProfiles, "General labour");
            BindProfiles(toolbar.Q<DropdownField>("worker-profile"), host.Definition.TraversalProfiles, "Default resident");
            studies = new GridResearchPanel(document.rootVisualElement, host);
            runeWorkshop = new GridRuneWorkshopPanel(document.rootVisualElement, host);
            var runeOpen = toolbar.Q<Button>("rune-workshop-open");
            runeOpen.clicked += ToggleRuneWorkshop;
            toolbarActions.Add((runeOpen, ToggleRuneWorkshop));
            equipment = new GridEquipmentPanel(host, document.rootVisualElement);
            var orderGroups = new GridWorkOrderGroups();
            facilities = new GridFacilityPanel(host, toolbar, status, Choose, equipment, orderGroups, SelectResident);
            characterOrders = new GridCharacterOrders(host,document.rootVisualElement,status);
            workOrders = new GridWorkOrders(host, document.rootVisualElement, status, Choose, facilities.RunMapCommand,
                cell => characterOrders.OpenAt(cell, host.WorldCamera.WorldToScreenPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(cell.X+.5f, cell.Y+.5f, 0)))),
                () => characterOrders.SelectedActor != null, orderGroups);
            equipmentOpen = new Button { name = "equipment-open", text = "장비" };
            toolbar.Q<Button>("work-board-open").parent.Add(equipmentOpen);
            quests = new GridQuestPanel(host, document.rootVisualElement, () => facilities.SelectedFacilityId,
                () => characterOrders?.SelectedActor ?? facilities.SelectedCharacterId);
            questsOpen = new Button { name = "quests-open", text = "의뢰" };
            toolbar.Q<Button>("work-board-open").parent.Add(questsOpen);
            workBoard = new GridWorkBoard(host, document.rootVisualElement);
            campaign = new GridCampaignPanel(host, document.rootVisualElement);
            caravan = new GridCaravanPanel(toolbar, host.Definition.ItemDisplayName);
            sourceChannel = toolbar.Q<DropdownField>("source-channel");
            gasChannel = toolbar.Q<DropdownField>("gas-channel");
            originalCameraRect = host.WorldCamera.rect;
            toolbar.RegisterCallback<GeometryChangedEvent>(OnToolbarGeometry);
            FitCameraAboveToolbar();
            toolbar.Q("debug-tools").Clear();
            batchRow = new VisualElement(); batchRow.AddToClassList("tools"); batchRow.AddToClassList("world-tools");
            foreach (var item in new[] { ("batch-start", "구획 일괄 편집"), ("batch-apply", "적용"), ("batch-cancel", "취소") })
                batchRow.Add(new Button { name = item.Item1, text = item.Item2 });
            toolbar.Add(batchRow);
            var tradePanel = toolbar.Q<Foldout>("trade-panel");
            var characterOrderControls = toolbar.Q("character-orders");
            foreach (Button button in toolbar.Query<Button>().ToList())
            {
                if (string.IsNullOrEmpty(button.name) || button.ClassListContains("hud-owned")) continue;
                if (button == runeOpen || characterOrderControls.Contains(button)) continue;
                if (button.name.StartsWith("trap-tuning-", StringComparison.Ordinal) || button.name.StartsWith("furnishing-", StringComparison.Ordinal)) continue;
                if (tradePanel.Contains(button) && !button.name.StartsWith("trade-", StringComparison.Ordinal)) continue;
                BindButton(button, toolbarActions);
            }
            colonyHud = new GridColonyHud(host, document.rootVisualElement, SelectResident, FollowResident, PrepareEventPopup, InspectHealth, InspectDemoCore,
                () => !host.GameplayBlocked && !colonyHud.IsEventOpen && !studies.IsOpen && !workBoard.IsOpen && !campaign.IsOpen &&
                    !equipment.IsModalOpen && !caravan.IsOpen && !localMap.IsOpen && !runeWorkshop.IsOpen);
            localMap = new LocalMapHud(host, document.rootVisualElement,
                () => colonyHud.IsEventOpen || colonyHud.Stock.IsOpen || studies.IsOpen || runeWorkshop.IsOpen ||
                    workBoard.IsOpen || campaign.IsOpen || equipment.IsModalOpen || caravan.IsOpen,
                characterOrders.StopFollowing);
            escape = new InputAction("Close HUD", InputActionType.Button, "<Keyboard>/escape");
            escape.Enable();
            iconBar = new HudIconBar(document.rootVisualElement,toolbar);
            shownSpeed = -1;
            orderAreaPreview=new GridOrderAreaOverlay(document.rootVisualElement,host);
            placementPreview = new GridPlacementPreview(document.rootVisualElement, host, facilityView);
            multi = new GridMultiSelection(host,toolbar,status,orderGroups);
            host.Selection.UsesSelectionBox = CanSelectMany;
            host.Selection.BoxSelected += SelectMany;
            host.Selection.UsesArea=() => mode=="orders-target" && workOrders.UsesArea;
            host.Selection.UsesSurface=() => mode is "select" or "facility-inspect" || mode=="orders-target" && workOrders.TargetsResources;
            host.Selection.AreaSelected+=ApplyOrderArea;
            host.Selection.CellClicked += Apply;
            host.Selection.TryDismissOnRightClick = () => TryDismissOrders(fromEscape: false);
            host.Selection.TryDismissBeforeWorldClick = () =>
            {
                workBoard.Close();
                return facilities.CloseMaterialMenu();
            };
            host.Selection.TryConsumeWheel = TryCycleMaterial;
            host.Selection.CellRightClicked += OnObjectRightClicked;
            host.Selection.BlocksPointer = BlocksPointer;
#if !(UNITY_EDITOR || DEVELOPMENT_BUILD)
            toolbar.Q("debug-tools").style.display = DisplayStyle.None;
#endif
            host.GetComponent<GridView>().ShowMapTools(toolbar.ClassListContains("map-tools-open"));
            RefreshChannelTools(); Choose("select");
        }

        private void HideWorkOrders()
        {
            workOrders?.Hide();
            if (mode == "orders-target") mode = "select";
        }

        private void PrepareEventPopup()
        {
            ClearMulti();
            runeWorkshop.Hide();
            colonyHud.Stock.Close();
            studies.Hide();
            workBoard.Close();
            HideWorkOrders(); characterOrders.CloseMenu();
        }

        private void InspectHealth(string id)
        {
            ClearMulti();
            runeWorkshop.Hide();
            studies.Hide();
            workBoard.Close();
            HideWorkOrders(); characterOrders.Clear();
            if (host.World.Construction.Workforce.TryReadWorker(id, out _)) characterOrders.SelectResident(id);
            facilities.InspectHealth(id, ref mode);
        }

        private void FollowResident(string id)
        { SelectResident(id); characterOrders.FollowSelected(); }

        private void InspectDemoCore()
        {
            if (!DemoSession || host.GameplayBlocked || !host.HomePresentationVisible || colonyHud.IsEventOpen ||
                runeWorkshop.IsOpen || workBoard.IsOpen || campaign.IsOpen || equipment.IsModalOpen || caravan.IsOpen) return;
            if (!host.World.Facilities.TryGetSnapshot(DemoSession.Scenario.DemoCoreId, out var core)) return;
            ClearMulti();
            studies.Hide();
            workBoard.Close();
            HideWorkOrders();
            characterOrders.Clear();
            mode = "select";
            var shape = core.Definition.ShapeAt(core.Rotation);
            var point = host.Coordinates.CellToWorld.MultiplyPoint3x4(
                new Vector3(core.Cell.X + (shape.MaxX + 1) * .5f, core.Cell.Y + (shape.MaxY + 1) * .5f, 0));
            var camera = host.WorldCamera;
            point.z = camera.transform.position.z;
            camera.transform.position = point;
            if (!host.Selection.TrySelectCell(core.Cell) || !facilities.InspectFacility(core.Id, core.Cell, ref mode))
                status.text = "던전석이 보이도록 주변을 밝혀 주세요.";
            else status.text = string.Empty;
        }

        private void SelectResident(string id)
        {
            ClearMulti();
            runeWorkshop.Hide();
            studies.Hide();
            workBoard.Close();
            HideWorkOrders();
            if (characterOrders.SelectResident(id)) facilities.InspectCharacter(id, ref mode);
        }

        private void BindButton(Button button, List<(Button button, Action handler)> actions)
        {
            Action handler = () => { if (!host.GameplayBlocked) Choose(button.name); };
            button.clicked += handler; actions.Add((button, handler));
        }

        private static void DetachButtons(List<(Button button, Action handler)> actions)
        {
            foreach (var action in actions) action.button.clicked -= action.handler;
            actions.Clear();
        }

        private void OnToolbarGeometry(GeometryChangedEvent change) => FitCameraAboveToolbar();

        internal void ShowHomeForEnding()
        {
            if (campaign?.IsOpen == true) campaign.Close();
        }

        internal void ResetWorldTools()
        {
            ClearMulti();
            runeWorkshop?.Hide();
            studies?.Hide();
            workOrders?.Reset();
            pendingBoundaries.Clear(); collectingBoundaries = false; linkStart = null;
            equipment?.Hide();
            quests?.Hide();
            characterOrders?.Clear();
            displayedCell = null; displayedEnvironment = displayedRooms = -1;
            if (toolbar != null)
            {
                RefreshChannelTools();
                Choose("select");
            }
        }

        private void ToggleRuneWorkshop()
        {
            if (runeWorkshop.IsOpen) { runeWorkshop.Hide(); return; }
            if (host.GameplayBlocked || colonyHud.IsEventOpen || workBoard.IsOpen || localMap.IsOpen) return;
            if (campaign.IsOpen) campaign.Close();
            ClearMulti();
            studies.Hide();
            equipment.Hide();
            colonyHud.Stock.Close();
            CloseDockTools();
            runeWorkshop.Open();
        }

        private void CloseDockTools()
        {
            HideWorkOrders();
            characterOrders.CloseMenu();
            quests.Hide();
            facilities.Choose("facility-close", ref mode);
            toolbar.Q<Foldout>("game-menu").value = false;
            toolbar.Q<Foldout>("trade-panel").value = false;
            if (toolbar.ClassListContains("map-tools-open"))
            {
                toolbar.RemoveFromClassList("map-tools-open");
                host.GetComponent<GridView>().ShowMapTools(false);
            }
            linkStart = null;
            status.text = string.Empty;
        }

        private void Choose(string choice)
        {
            if (choice is "pause" or "speed1" or "speed3" or "speed4")
            {
                host.SetSimulationSpeed(choice == "pause" ? 0 : choice == "speed1" ? 1 : choice == "speed3" ? 3 : 4);
                status.text = string.Empty;
                return;
            }
            ClearMulti();
            runeWorkshop?.Hide();
            if (choice == "work-board-open" && workBoard.IsOpen) { workBoard.Close(); return; }
            if (choice != "select") workBoard.Close();
            if (choice is "research-open" or "work-board-open")
            {
                if (choice == "research-open" && studies.IsOpen) { studies.Hide(); return; }
                CloseDockTools();
                if (choice == "research-open") studies.Open();
                else workBoard.Open();
                return;
            }
            if (choice.StartsWith("research-", StringComparison.Ordinal)) { studies.Submit(choice); return; }
            if (studies.IsOpen) studies.Hide();
            if (choice == "orders-target") { mode = choice; linkStart = null; return; }
            if (choice == "orders-close" || choice == "orders-open" && workOrders.IsOpen)
            {
                characterOrders.CloseMenu(); HideWorkOrders(); mode = "select"; status.text = string.Empty; return;
            }
            if (choice == "orders-open")
            {
                characterOrders.CloseMenu(); facilities.Choose("facility-close", ref mode);
                mode="select"; linkStart=null; workOrders.Open(); status.text = string.Empty; return;
            }
            HideWorkOrders();
            if (choice == "map-tools-toggle")
            {
                bool industry = toolbar.ClassListContains("industry-active");
                bool open = industry || !toolbar.ClassListContains("map-tools-open");
                if (industry) facilities.Choose("facility-panel", ref mode);
                toolbar.EnableInClassList("map-tools-open", open);
                host.GetComponent<GridView>().ShowMapTools(open);
                if (!open && !toolbar.ClassListContains("industry-active")) Choose("select");
                return;
            }

            if (choice == "equipment-open")
            {
                string selected = characterOrders?.SelectedActor ?? facilities.SelectedCharacterId;
                if (selected == null) equipment.Show(); else equipment.Show(selected);
                return;
            }
            if (choice == "quests-open")
            {
                if (toolbar.ClassListContains("industry-active")) facilities.Choose("facility-panel", ref mode);
                quests.Show(); return;
            }
            if (choice == "world-map-open") { campaign.Open(); return; }
            if (choice.StartsWith("trade-", StringComparison.Ordinal))
            {
                caravan.Choose(host.World, choice, ref mode);
                return;
            }
            if (choice == "select" && toolbar.ClassListContains("industry-active")) choice = "facility-inspect";
            if (choice.StartsWith("facility-", StringComparison.Ordinal) || choice == "shelf-apply")
            {
                facilities.Choose(choice, ref mode);
                if (choice is "facility-inspect" or "facility-next" or "facility-inspect-external")
                    SyncInspectedResident();
                linkStart = null;
                return;
            }
            if (choice == "batch-start" || choice == "batch-apply" || choice == "batch-cancel")
            {
                if (choice == "batch-start") { collectingBoundaries = true; status.text = "Boundary batch: choose an edge tool, click cells, then Apply batch."; }
                else if (choice == "batch-cancel") { pendingBoundaries.Clear(); collectingBoundaries = false; status.text = "Boundary batch cancelled."; }
                else
                {
                    var edits = new List<BoundaryEdit>();
                    foreach (var pair in pendingBoundaries) edits.Add(new BoundaryEdit(pair.Key, pair.Value));
                    bool ok = host.World.Construction.TryPlanBoundaries(edits, out var reason); LastFailure = ok ? GridFailure.None : GridFailure.InvalidRequest;
                    status.text = ok ? string.Empty : reason;
                    if (ok) { pendingBoundaries.Clear(); collectingBoundaries = false; }
                }
                return;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (ChooseDebugTool(choice)) return;
#endif
            if (choice == "save" || choice == "load")
            {
                toolbar.Q<Foldout>("game-menu").value = false;
                if (DemoSession != null) { DemoSession.OpenFileMenu(choice == "save"); return; }
                bool ok = choice == "save" ? SaveCheckpoint() : LoadCheckpoint();
                status.text = ok ? (choice == "save" ? "던전을 저장했습니다." : "저장한 던전을 불러왔습니다.") : "저장 또는 불러오기 실패 · " + LastPersistenceError;
                return;
            }
            if (choice == "cold" || choice == "mild")
            {
                float outdoor = choice == "cold" ? -10 : 20;
                host.SetEnvironmentInputs(new EnvironmentStepInputs(outdoor, host.EnvironmentInputs.OutdoorLight, CopySources(), host.EnvironmentInputs.OutdoorGases));
                status.text = $"Outdoor: {outdoor} C"; return;
            }
            if (choice == "show-gas-channel")
            {
                gasOverlay.ShowChannel(gasChannel.value);
                status.text = $"Showing {gasChannel.value}.";
                return;
            }
            if (choice == "set-outside-gas")
            {
                var inputs = host.EnvironmentInputs;
                var gases = new List<OutdoorGas>(inputs.OutdoorGases);
                float value = toolbar.Q<FloatField>("outside-gas-value").value;
                try
                {
                    gases.RemoveAll(g => g.Channel == gasChannel.value);
                    if (value != 0) gases.Add(new OutdoorGas(gasChannel.value, value));
                    host.SetEnvironmentInputs(new EnvironmentStepInputs(inputs.OutdoorTemperature, inputs.OutdoorLight, CopySources(), gases));
                    status.text = $"Outside {gasChannel.value}: {value}.";
                }
                catch (ArgumentException ex) { status.text = ex.Message; }
                return;
            }
            mode = choice;
            linkStart = null;
            foreach (Button button in toolbar.Query<Button>().ToList()) button.EnableInClassList("chosen", button.name == choice);
            status.text = choice == "select" ? "" : toolbar.Q<Button>(choice)?.text + " · 지도에서 칸을 선택하세요.";
        }

        private bool BlocksPointer(Vector2 screen)
        {
            if (host.GameplayBlocked) return true;
            if (localMap?.BlocksPointer == true || colonyHud?.IsEventOpen == true || colonyHud?.Stock.IsOpen == true) return true;
            if (workOrders?.BlocksPointer == true || characterOrders?.BlocksPointer(screen) == true) return true;
            if (runeWorkshop?.IsOpen == true || workBoard?.IsOpen == true || campaign?.IsOpen == true || equipment?.IsModalOpen == true) return true;
            if (toolbar?.panel == null) return false;
            Vector2 point = RuntimePanelUtils.ScreenToPanel(toolbar.panel, new Vector2(screen.x, host.Selection.PointerScreenHeight - screen.y));
            if (toolbar.worldBound.Contains(point)) return true;
            for (var hit = toolbar.panel.Pick(point); hit != null; hit = hit.parent)
                if (hit.name == "work-board" || hit.name == "build-dock" || hit.name == "research-settings" || hit.name == "local-map-mini" || hit.name == "local-map-layer" || hit.name == "colonist-strip" || hit.name == "demo-core-focus" || hit.name == "colony-overview" || hit.name == "resource-list" || hit.name == "hud-alerts" || hit.name == "time-controls" || hit.name == "quest-panel" || hit.name == "game-menu" || hit.name == "facility-controls" || hit.name == "selection-command-bar" || hit.name == "orders-panel" || hit.ClassListContains(GenericDropdownMenu.ussClassName)) return true;
            return false;
        }

        private bool PlacingFacility => mode == "facility-place" && facilities.HasPlacement &&
            host.HomePresentationVisible && !host.GameplayBlocked && !localMap.BlocksPointer &&
            !colonyHud.Stock.IsOpen && !colonyHud.IsEventOpen && !workBoard.IsOpen && !campaign.IsOpen &&
            !equipment.IsModalOpen && !caravan.IsOpen && !studies.IsOpen && !runeWorkshop.IsOpen;

        private bool TryCycleMaterial(float delta, Vector2 screen)
        {
            if (runeWorkshop?.IsOpen == true) return false;
            if (mode is not ("facility-place" or "facility-preview") || Keyboard.current?.shiftKey.isPressed != true) return false;
            var point = RuntimePanelUtils.ScreenToPanel(toolbar.panel, new Vector2(screen.x, host.Selection.PointerScreenHeight - screen.y));
            return facilities.CycleMaterial(delta, point);
        }

        private bool TryDismissOrders(bool fromEscape)
        {
            if (host.InspectionDetailsOpen) { facilities.UpdateDetails(true); return true; }
            if (runeWorkshop?.IsOpen == true) { runeWorkshop.Hide(); return true; }
            if (colonyHud.Stock.IsOpen) { colonyHud.Stock.Close(); return true; }
            if (studies.IsOpen) { studies.Hide(); return true; }
            if (workBoard.IsOpen) { workBoard.Close(); return true; }
            if (facilities.Building && !host.GameplayBlocked && host.HomePresentationVisible &&
                !localMap.BlocksPointer && !colonyHud.IsEventOpen && !campaign.IsOpen &&
                !equipment.IsModalOpen && !caravan.IsOpen)
            {
                if (!facilities.DismissBuildPanel()) DismissFacilityPanel();
                return true;
            }
            if (mode == "facility-inspect" && facilities.Inspecting && CanSelectMany())
            {
                if (facilities.CollapseInspectionTab()) return true;
                // A right click on the map issues orders to the selected resident.
                if (!fromEscape && characterOrders.SelectedActor != null) return false;
                DismissFacilityPanel();
                return true;
            }
            if (multi.Active || host.Selection.CancelBox())
            {
                ClearMulti();
                status.text = string.Empty;
                return true;
            }
            if (!workOrders.IsOpen || host.GameplayBlocked || localMap.BlocksPointer || !host.HomePresentationVisible ||
                colonyHud.IsEventOpen || campaign.IsOpen || equipment.IsModalOpen || caravan.IsOpen) return false;
            if (workOrders.BlocksPointer) workOrders.ClosePopup();
            else if (characterOrders.IsMenuOpen) characterOrders.CloseMenu();
            else Choose("orders-close");
            return true;
        }

        private bool CanSelectMany() => (mode is "select" or "facility-inspect") && !workOrders.IsOpen &&
            !host.GameplayBlocked && host.HomePresentationVisible && !studies.IsOpen && !localMap.BlocksPointer &&
            !colonyHud.IsEventOpen && !colonyHud.Stock.IsOpen && !workBoard.IsOpen && !campaign.IsOpen &&
            !equipment.IsModalOpen && !caravan.IsOpen && !runeWorkshop.IsOpen && !characterOrders.IsMenuOpen;

        private void ClearMulti()
        {
            if (multi == null) return;
            host.Selection.CancelBox();
            multi.Clear();
        }

        internal void DismissFacilityPanel()
        {
            characterOrders.Clear();
            facilities.LeaveInspection(ref mode);
            linkStart = null;
            host.GetComponent<GridView>().ShowSelection(null);
            status.text = string.Empty;
        }

        private void FinishMulti()
        {
            DismissFacilityPanel();
            multi.Commit();
        }

        private void SelectMany(CellCoord start, CellCoord end, bool additive)
        {
            multi.Begin(additive);
            if (additive) facilities.IncludeSelection(multi);
            multi.IncludeBox(start,end);
            FinishMulti();
        }

        private void SyncInspectedResident()
        {
            var actor = facilities.SelectedCharacterId;
            if (actor == characterOrders.SelectedActor) return;
            if (actor == null || !characterOrders.SelectResident(actor)) characterOrders.Clear();
        }

        private void InspectOne(CellCoord cell)
        {
            if (!caravan.IsOpen && facilities.InspectDoor(cell, ref mode))
            {
                characterOrders.Clear();
                return;
            }
            if (characterOrders.SelectAt(cell))
            { facilities.InspectCharacter(characterOrders.SelectedActor, ref mode); return; }
            bool inspected = !caravan.IsOpen && facilities.InspectCell(cell, ref mode);
            if (inspected) SyncInspectedResident();
            if (!inspected || facilities.InspectingGround) status.text = ResourceSiteLabel(cell, inspected);
        }

        private void OnObjectRightClicked(CellCoord cell,Vector2 screen)
        {
            if (runeWorkshop?.IsOpen == true) return;
            if(mode!="select" && mode!="facility-inspect" || campaign?.IsOpen==true || equipment?.IsModalOpen==true || workBoard?.IsOpen==true)return;
            characterOrders.OpenAt(cell,screen);
        }

        private void ApplyOrderArea(CellCoord start, CellCoord end)
        {
            if (mode=="orders-target") workOrders.ApplyArea(start,end);
        }

        private string ResourceSiteLabel(CellCoord cell, bool inspectingGround)
        {
            var world = host.World;
            string mining = string.Empty;
            if (!inspectingGround && LocalExplorationVisibility.CanInspect(world, cell) &&
                world.Construction.Ground.TryReadNode(cell, out var node) && node.ExcavatesTerrain &&
                DungeonResourceSiteView.IsMineral(world, node.Item))
                mining = $"굴착 시 {host.Definition.ItemDisplayName(node.Item)} {node.Units}개";
            foreach (var site in world.NaturalResourceSites)
            {
                if (site.Cell.X != cell.X || !DungeonResourceSiteView.TryReadSurface(world.Grid, site, out var surface) ||
                    cell != surface && cell != site.Cell ||
                    !LocalExplorationVisibility.CanInspect(world, surface)) continue;
                bool water = site.PumpOnlyLiquid || site.EmitsLiquid;
                string type = water ? "수원" : "광맥";
                if (mining.Length > 0) type = mining + "  ·  " + type;
                foreach (var facility in world.Facilities.Definitions)
                {
                    if (facility.Extraction?.SiteDefinition != site.DefinitionId &&
                        facility.LiquidTransfer?.SiteDefinition != site.DefinitionId) continue;
                    if (!host.Definition.Content.TryReadFacilityLabel(facility.Id, out var name, out _)) continue;
                    string unlock = GridBuildPalette.ConstructionUnlockReason(world, facility.Id);
                    if (string.IsNullOrEmpty(unlock)) return type + "  ·  채취 시설  " + name;
                    string instruction = water ? "수원과 이어진 물가 확인  ·  " : mining.Length > 0 ? "명령에서 굴착  ·  " : "";
                    return $"{type}  ·  {instruction}{name} 잠김  ({unlock})";
                }
                return type;
            }
            return mining;
        }

        private void Apply(CellCoord cell)
        {
            if (studies.IsOpen || runeWorkshop?.IsOpen == true) return;
            if (campaign?.IsOpen == true || equipment?.IsModalOpen == true) return;
            bool success = true;
            GridFailure failure = GridFailure.None;
            var world = host.World;
            if (mode == "orders-target") { workOrders.Apply(cell); return; }
            if (workOrders.IsOpen) return;
            if (mode == "trade-arrive")
            {
                mode = "select";
                if (caravan.IsOpen) { caravan.Arrive(world, cell); return; }
            }
            if (mode == "select" || mode == "facility-inspect")
            {
                if (host.Selection.AddingSingle)
                {
                    multi.Begin(true);
                    facilities.IncludeSelection(multi);
                    InspectOne(cell);
                    facilities.IncludeSelection(multi);
                    FinishMulti();
                }
                else
                {
                    ClearMulti();
                    InspectOne(cell);
                }
                return;
            }
            if (caravan.IsOpen || facilities.Apply(cell, ref mode)) return;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (mode == "debug-value") { ApplyDebugValue(cell); return; }
#endif
            if (mode == "single" || mode == "wide" || mode == "corner" || mode == "utility")
            {
                Footprint shape = mode == "single" ? Block : mode == "wide" ? Wide : mode == "corner" ? Corner : Utility;
                success = world.TryPlace(new PlacementRequest(Guid.NewGuid().ToString("N"), cell, shape), out _, out failure);
            }
            else if (mode == "remove")
            {
                var records = world.Grid.GetPlacements(cell);
                if (records.Count == 0) { success = false; failure = GridFailure.NotFound; }
                else if (!world.Facilities.CanRemove(records[records.Count - 1].Id, out var reason))
                { status.text = reason; return; }
                else success = world.TryRemove(records[records.Count - 1].Id, out _, out failure);
            }
            else if (mode == "place-mover" || mode == "move-to")
            {
                if (mode == "place-mover")
                {
                    int profile = toolbar.Q<DropdownField>("mover-profile").index - 1;
                    success = profile < 0 ? navigationView.PlaceMover(cell)
                        : navigationView.PlaceMover(cell, host.Definition.TraversalProfiles[profile].CreatePolicy(world.Environment));
                    failure = success ? GridFailure.None : GridFailure.NotBuildable;
                }
                else if (!navigationView.CurrentCell.HasValue) { success = false; failure = GridFailure.NotFound; }
                else { var path = navigationView.MoveTo(cell); status.text = $"Path: {path.Status}, cost {path.Cost}"; return; }
            }
            else if (mode == "slope-right" || mode == "slope-left")
            {
                var upper = new CellCoord(cell.X + (mode == "slope-right" ? 1 : -1), cell.Y + 1);
                success = world.TryAddTraversalLink(new TraversalLink(Guid.NewGuid().ToString("N"), cell, upper, TraversalKind.Walk, 142), out failure);
            }
            else if (mode == "stairs" || mode == "elevator" || mode == "portal")
            {
                if (mode == "stairs") RefreshStairways();
                int stairwayIndex = mode == "stairs" ? stairwayBlueprint.index : -1;
                if (mode == "stairs" && (stairwayIndex < 0 || stairwayIndex >= stairwayBlueprints.Count))
                {
                    linkStart = null; LastFailure = GridFailure.InvalidRequest;
                    status.text = "배치할 계단 정의를 선택할 수 없습니다."; return;
                }
                if (!linkStart.HasValue) { linkStart = cell; status.text = "연결할 반대쪽 칸을 선택하세요."; return; }
                if (linkStart.Value == cell) { success = false; failure = GridFailure.InvalidRequest; }
                else
                {
                    var kind = mode == "stairs" ? TraversalKind.Stairs : mode == "elevator" ? TraversalKind.Elevator : TraversalKind.Portal;
                    string id = Guid.NewGuid().ToString("N");
                    var link = mode == "stairs" ? stairwayBlueprints[stairwayIndex].CreateLink(id, linkStart.Value, cell)
                        : new TraversalLink(id, linkStart.Value, cell, kind, kind == TraversalKind.Elevator ? 500 : 100);
                    success = world.TryAddTraversalLink(link, out failure);
                }
                linkStart = null;
            }
            else if (mode == "remove-link")
            {
                string id = null;
                foreach (var link in world.Navigation.Links) if (link.From == cell || link.To == cell) { id = link.Id; break; }
                success = world.TryRemoveTraversalLink(id, out failure);
            }
            else if (host.Definition.SandboxSettings.TryGetPreset(mode, out var preset) || mode == "clear-source" || mode == "place-channel-source")
            {
                var sources = CopySources();
                string channel = preset.channel;
                if (mode == "clear-source")
                    sources.RemoveAll(source => source.Cell == cell && source.ProducerId == null);
                else
                {
                    float value = preset.rate;
                    int radius = 0;
                    if (mode == "place-channel-source")
                    {
                        channel = sourceChannel.value;
                        value = toolbar.Q<FloatField>("source-rate").value;
                        radius = toolbar.Q<IntegerField>("source-radius").value;
                    }
                    sources.RemoveAll(source => source.ProducerId == null && source.Cell == cell && source.Channel == channel);
                    try { sources.Add(new EnvironmentSource(cell, channel, value, radius)); }
                    catch (ArgumentException ex) { LastFailure = GridFailure.InvalidRequest; status.text = ex.Message; return; }
                }
                try { host.SetEnvironmentInputs(host.EnvironmentInputs.WithSources(sources)); }
                catch (ArgumentException ex) { LastFailure = GridFailure.InvalidRequest; status.text = ex.Message; return; }
                if (channel != null && world.Environment.TryGetChannel(channel, out var descriptor) && descriptor.OverlayColor.HasValue)
                    gasOverlay.ShowChannel(channel);
            }
            else if (mode == "floor" || mode == "wall" || mode == "roof" || mode == "door" || mode == "open-door")
            {
                bool vertical = mode == "wall" || mode == "door" || mode == "open-door";
                var edge = new BoundaryCoord(cell.X, cell.Y + (mode == "roof" ? 1 : 0), vertical ? BoundaryAxis.Vertical : BoundaryAxis.Horizontal);
                BoundaryKind kind = mode == "wall" ? BoundaryKind.Wall : mode == "door" ? BoundaryKind.ClosedDoor : mode == "open-door" ? BoundaryKind.OpenDoor : mode == "roof" ? BoundaryKind.Roof : BoundaryKind.Floor;
                var current = collectingBoundaries && pendingBoundaries.TryGetValue(edge, out var staged) ? staged : world.Grid.GetBoundary(edge);
                int profile = toolbar.Q<DropdownField>("door-profile").index - 1;
                long access = profile < 0 ? toolbar.Q<LongField>("door-access").value
                    : host.Definition.DoorProfiles[profile].RequiredAccess;
                bool door = kind == BoundaryKind.ClosedDoor || kind == BoundaryKind.OpenDoor;
                RefreshDoorBlueprints();
                int blueprintIndex = doorBlueprintField.index;
                var blueprint = door && blueprintIndex >= 0 && blueprintIndex < doorBlueprints.Count ? doorBlueprints[blueprintIndex] : null;
                if (door && (access < 0 || access > uint.MaxValue))
                { LastFailure = GridFailure.InvalidRequest; status.text = "Door access mask must fit an unsigned 32-bit integer."; return; }
                bool operatesExistingDoor = mode == "open-door" && (current.Kind == BoundaryKind.OpenDoor || current.Kind == BoundaryKind.ClosedDoor);
                var boundary = operatesExistingDoor ? current.WithDoorOpen(current.Kind != BoundaryKind.OpenDoor)
                    : new CellBoundary(kind, door ? (uint)access : 0, connectsServices: blueprint?.ConnectsServices ?? false);
                if (!operatesExistingDoor && current.Equals(boundary)) boundary = new CellBoundary(BoundaryKind.Open);
                if (collectingBoundaries)
                {
                    pendingBoundaries[edge] = boundary; LastFailure = GridFailure.None;
                    status.text = $"Staged {pendingBoundaries.Count} boundaries. Apply batch commits together; Cancel leaves the world unchanged.";
                    return;
                }
                if (world.Construction.TryGetBoundarySite(edge, out var pendingId))
                {
                    success = world.Construction.TryCancel(pendingId, out var reason);
                    LastFailure = success ? GridFailure.None : GridFailure.InvalidRequest;
                    status.text = success ? string.Empty : reason; return;
                }
                if (operatesExistingDoor || boundary.Kind == BoundaryKind.Open)
                    success = world.TryChangeBoundary(edge, boundary, out _, out failure);
                else
                {
                    if (boundary.Kind == BoundaryKind.OpenDoor) boundary = boundary.WithDoorOpen(false);
                    success = blueprint != null
                        ? world.Construction.TryPlanBoundaries(blueprint.Id, new[] { new BoundaryEdit(edge, boundary) }, out var reason)
                        : world.Construction.TryPlanBoundaries(new[] { new BoundaryEdit(edge, boundary) }, out reason);
                    LastFailure = success ? GridFailure.None : GridFailure.InvalidRequest;
                    status.text = success ? string.Empty : reason; return;
                }
            }
            if (!success && failure == GridFailure.None) failure = GridFailure.InvalidRequest;
            LastFailure = failure;
            status.text = success ? string.Empty : GridDisplayNames.Failure(failure);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        //////////////////////////////
        // 디버그 영역 — 클릭당 한 번, 지속 방출 아님
        //////////////////////////////
        private bool ChooseDebugTool(string choice)
        {
            bool amount = choice == "debug-plus1" || choice == "debug-plus10" || choice == "debug-plus100";
            string channelId = choice.StartsWith("debug-", StringComparison.Ordinal) ? choice.Substring(6) : null;
            bool channel = host.World.Environment.TryGetChannel(channelId, out var definition) && definition.DebugAdd;
            if (!channel && !amount) return false;
            if (channel) debugChannel = definition.Id;
            if (amount) debugAmount = choice == "debug-plus1" ? 1 : choice == "debug-plus10" ? 10 : 100;
            mode = "debug-value"; linkStart = null;
            foreach (Button button in toolbar.Query<Button>().ToList())
                button.EnableInClassList("chosen", button.name == "debug-" + debugChannel || button.name == "debug-plus" + debugAmount);
            host.World.Environment.TryGetChannel(debugChannel, out definition);
            if (definition.OverlayColor.HasValue) gasOverlay.ShowChannel(debugChannel);
            status.text = $"DEBUG {definition.Name} +{debugAmount} {definition.Unit}: click a cell ({definition.Scope}).";
            return true;
        }
        private void ApplyDebugValue(CellCoord cell)
        {
            bool success = host.World.Environment.TryAddDebugValue(debugChannel, cell, debugAmount, out float applied, out string failure);
            LastDebugApplied = applied; LastDebugFailure = failure;
            status.text = success ? $"DEBUG {debugChannel} at {cell}: requested +{debugAmount}, applied +{applied:G4} (range limit retained)."
                : "DEBUG rejected: " + failure;
        }
#endif
        //////////////////////////////
        // 저장·복원 API 영역
        //////////////////////////////
        internal GridSandboxSaveData CaptureCheckpoint()
        {
            if (toolbar == null) throw new InvalidOperationException("Sandbox tools are not bound.");
            var inputs = host.EnvironmentInputs;
            var world = GridWorldPersistence.CaptureForSceneReload(host.World);
            var savedSources = new SavedEnvironmentSource[inputs.SourceCount];
            for (int i = 0; i < savedSources.Length; i++)
            {
                var source = inputs.GetSource(i);
                savedSources[i] = new SavedEnvironmentSource { cell = new SavedCell(source.Cell), channel = source.Channel, value = source.Value, radius = source.Radius, producerId = source.ProducerId };
            }
            var saved = new GridSandboxSaveData { version = GridSandboxSaveFile.CurrentVersion, world = world,
                cellWidth = host.Coordinates.CellWidth, cellHeight = host.Coordinates.CellHeight, speed = host.SelectedSpeed,
                outdoorTemperature = inputs.OutdoorTemperature, outdoorLight = inputs.OutdoorLight, sources = savedSources, outdoorGases = SavedOutdoorGas.Capture(inputs),
                mover = navigationView.CaptureCheckpoint(), hasSelection = host.Selection.SelectedCell.HasValue,
                selection = new SavedCell(host.Selection.SelectedCell ?? default), gasChannel = gasOverlay.Channel };
            colonyHud.Stock.Capture(saved);
            return saved;
        }

        // No UI state or live world changes until the caller commits this candidate.
        internal Action PrepareCheckpoint(GridSandboxSaveData data, DemoScenarioSO scenario, out DungeonStory.World.Runtime.GridWorld restored)
        {
            if (toolbar == null) throw new InvalidOperationException("Sandbox tools are not bound.");
            if (!GridWorldPersistence.TryRestoreForSceneReload(data.world, host.World, out var candidate, out var failure))
            {
                if (scenario && failure != null && (failure.Contains("Invalid research completion order") || failure.Contains("Invalid research progress")))
                    throw new InvalidDataException("저장된 연구 진척이나 선행 연구가 현재 던전석 레벨 조건과 맞지 않습니다.\n" + failure);
                throw new InvalidDataException(failure);
            }
            var mapping = new GridCoordinates(data.cellWidth, data.cellHeight, host.transform.localToWorldMatrix);
            if (!float.IsFinite(data.speed) || data.speed < 0) throw new InvalidDataException("Invalid simulation speed.");
            if (data.sources == null || data.mover == null) throw new InvalidDataException("Missing sandbox state.");
            var restoredSources = new List<EnvironmentSource>(data.sources.Length);
            foreach (var item in data.sources)
            {
                if (item == null) throw new InvalidDataException("Missing source.");
                restoredSources.Add(new EnvironmentSource(item.cell.Coordinate, item.channel, item.value, item.radius,
                    string.IsNullOrEmpty(item.producerId) ? null : item.producerId));
            }
            var inputs = new EnvironmentStepInputs(data.outdoorTemperature, data.outdoorLight, restoredSources, SavedOutdoorGas.Restore(data.outdoorGases));
            if (scenario && !candidate.HasDemoGoal) scenario.ApplyDemoGoal(candidate);
            candidate.Tick(0, inputs);
            if (data.hasSelection && !candidate.Grid.Contains(data.selection.Coordinate))
                throw new InvalidDataException("Selection outside world.");
            GridNavigationView.PrepareRestore(data.mover, data.version, candidate, out var moverPolicy, out var moverRoute);
            if (!candidate.Environment.TryGetChannel(data.gasChannel, out var gasDefinition) || !gasDefinition.OverlayColor.HasValue)
                throw new InvalidDataException("Unknown sandbox gas view.");
            colonyHud.Stock.Validate(data, candidate);
            restored = candidate;
            return () =>
            {
                host.ReplaceWorld(candidate, mapping, inputs);
                colonyHud.Stock.Bind(candidate, data);
                host.SetSimulationSpeed(data.speed);
                navigationView.RestoreCheckpoint(data.mover, moverPolicy, moverRoute);
                gasOverlay.ShowChannel(data.gasChannel);
                if (data.hasSelection) host.Selection.TrySelectCell(data.selection.Coordinate);
                displayedCell = null; displayedEnvironment = displayedRooms = -1;
                Choose("select");
            };
        }

        public bool SaveCheckpoint()
        {
            LastPersistenceError = null;
            if (DemoSession != null) { LastPersistenceError = "데모 메뉴에서 저장을 선택하세요."; return false; }
            try { GridSandboxSaveFile.Write(SavePath, CaptureCheckpoint()); return true; }
            catch (Exception ex) when (ExpectedSaveFailure(ex)) { LastPersistenceError = ex.Message; return false; }
        }

        public bool LoadCheckpoint()
        {
            LastPersistenceError = null;
            if (DemoSession != null) { LastPersistenceError = "데모 메뉴에서 불러오기를 선택하세요."; return false; }
            try { PrepareCheckpoint(GridSandboxSaveFile.Read(SavePath), null, out _)(); return true; }
            catch (Exception ex) when (ExpectedSaveFailure(ex)) { LastPersistenceError = ex.Message; return false; }
        }
        private static bool ExpectedSaveFailure(Exception ex) => ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException
            || ex is ArgumentException || ex is InvalidOperationException || ex is OverflowException;

        //////////////////////////////
        // 표시 조립 영역 — 등록된 채널 정의 사용
        //////////////////////////////
        private void RefreshChannelTools()
        {
            if (!ReferenceEquals(toolsWorld, host.World)) { pendingBoundaries.Clear(); collectingBoundaries = false; displayedCell = null; }
            toolsWorld = host.World; channelCount = toolsWorld.Environment.ChannelDefinitions.Count;
            environmentSampleShown = false;
            displayedEnvironment = displayedRooms = -1;
            environmentValues.Clear();
            var sourceChoices = new List<string>();
            foreach (var channel in toolsWorld.Environment.ChannelDefinitions)
                if (channel.Scope != EnvironmentChannelScope.Derived) sourceChoices.Add(channel.Id);
            var gasChoices = new List<string>();
            foreach (var gas in toolsWorld.Environment.GasDefinitions) gasChoices.Add(gas.Channel);
            SetChoices(sourceChannel, sourceChoices);
            SetChoices(gasChannel, gasChoices);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            DetachButtons(debugActions);
            var row = toolbar.Q("debug-tools"); row.Clear(); row.Add(new Label("DEBUG"));
            foreach (var definition in toolsWorld.Environment.ChannelDefinitions)
            {
                if (!definition.DebugAdd) continue;
                var button = new Button { name = "debug-" + definition.Id, text = definition.Name };
                BindButton(button, debugActions); row.Add(button);
            }
            foreach (int amount in new[] { 1, 10, 100 })
            {
                var button = new Button { name = "debug-plus" + amount, text = "+" + amount };
                BindButton(button, debugActions); row.Add(button);
            }
            if (!toolsWorld.Environment.TryGetChannel(debugChannel, out var selected) || !selected.DebugAdd)
                debugChannel = EnvironmentChannels.Temperature;
#endif
        }

        internal static void SetChoices(DropdownField field, List<string> choices)
        {
            string previous = field.value;
            field.choices = choices;
            field.SetValueWithoutNotify(choices.Contains(previous) ? previous : choices.Count > 0 ? choices[0] : null);
        }

        private List<EnvironmentSource> CopySources()
        {
            var inputs = host.EnvironmentInputs;
            var sources = new List<EnvironmentSource>(inputs.SourceCount);
            for (int i = 0; i < inputs.SourceCount; i++) sources.Add(inputs.GetSource(i));
            return sources;
        }

        private void FitCameraAboveToolbar()
        {
            if (toolbar.panel == null || campaign?.IsShowingBattlefield == true) return;
            if (toolbar.resolvedStyle.display == DisplayStyle.None)
            {
                host.WorldCamera.rect = originalCameraRect;
                return;
            }
            float height = toolbar.panel.visualTree.worldBound.height;
            float top = toolbar.worldBound.yMin;
            if (!(height > 0) || !float.IsFinite(height) || !float.IsFinite(top)) return;
            float bottom = Mathf.Clamp((height - top) / height, originalCameraRect.yMin, originalCameraRect.yMax);
            if (bottom >= originalCameraRect.yMax) return;
            host.WorldCamera.rect = new Rect(originalCameraRect.x, bottom, originalCameraRect.width, originalCameraRect.yMax - bottom);
        }

        //////////////////////////////
        // 내부 처리 영역
        //////////////////////////////
        private void Update()
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var hudTiming = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.Hud);
#endif
            if (started && document != null && (toolbar == null || toolbar.panel == null))
            {
                if (toolbar != null) UnbindToolbar();
                if (document.isActiveAndEnabled && document.rootVisualElement?.panel != null) BindToolbar();
            }
            bool escapePressed = escape?.WasPressedThisFrame() == true;
            if (host.InspectionDetailsOpen)
            {
                facilities.UpdateDetails(escapePressed);
                return;
            }
            if (host.GameplayBlocked) { colonyHud?.Stock.Close(); studies?.Hide(); runeWorkshop?.Hide(); }
            runeWorkshop?.Refresh();
            localMap?.ReadInput(escapePressed);
            if (host.GameplayBlocked || localMap?.IsOpen == true) workBoard?.Close();
            if (environment == null || host.World == null || host.GameplayBlocked) return;
            if (escapePressed) TryDismissOrders(fromEscape: true);
            else if (Keyboard.current is { } keyboard && keyboard.rKey.wasPressedThisFrame &&
                !keyboard.ctrlKey.isPressed && !keyboard.altKey.isPressed && !keyboard.leftMetaKey.isPressed && !keyboard.rightMetaKey.isPressed &&
                PlacingFacility && toolbar.panel.focusController.focusedElement is not TextField &&
                (toolbar.panel.focusController.focusedElement as VisualElement)?.GetFirstAncestorOfType<TextField>() == null)
                facilities.RotatePlacement();
            using (DefinitionsMarker.Auto())
            {
                RefreshDoorBlueprints();
                RefreshStairways();
                if (!ReferenceEquals(toolsWorld, host.World) || channelCount != host.World.Environment.ChannelDefinitions.Count) RefreshChannelTools();
            }
            if (shownSpeed != host.SimulationSpeed)
            {
                shownSpeed = host.SimulationSpeed;
                toolbar.Q<Button>("pause").EnableInClassList("speed-active", shownSpeed == 0);
                toolbar.Q<Button>("speed1").EnableInClassList("speed-active", shownSpeed == 1);
                toolbar.Q<Button>("speed3").EnableInClassList("speed-active", shownSpeed == 3);
                toolbar.Q<Button>("speed4").EnableInClassList("speed-active", shownSpeed == 4);
            }
            using (OrdersMarker.Auto())
            {
                characterOrders.Refresh();
            }
            using (ColonyMarker.Auto()) colonyHud?.Refresh(characterOrders.SelectedActor, DemoSession?.Scenario);
            using (WorkBoardMarker.Auto()) workBoard.Refresh();
            using (CampaignMarker.Auto()) campaign.Refresh();
            using (FacilitiesMarker.Auto())
            {
                facilities.Refresh();
                if (studies.IsOpen) studies.Refresh();
            }
            using (PreservationMarker.Auto()) preservationNotice.Refresh(host.World.Facilities);
            using (CaravanMarker.Auto()) caravan.Refresh(host.World);
            if (navigationView != null) movement.text = navigationView.Status;
            using (EnvironmentMarker.Auto())
                if (toolbar.ClassListContains("map-tools-open")) RefreshEnvironmentDescription(host.Selection.SelectedCell);
        }

        private void RefreshEnvironmentDescription(CellCoord? cell)
        {
            if (cell == displayedCell && displayedEnvironment == host.World.Environment.Revision && displayedRooms == host.World.Rooms.Revision) return;
            bool changed = !environmentSampleShown || cell != displayedCell;
            displayedCell = cell; displayedEnvironment = host.World.Environment.Revision; displayedRooms = host.World.Rooms.Revision;
            if (!cell.HasValue || !host.World.Environment.TrySample(cell.Value, out _))
            {
                environmentSampleShown = false;
                environment.text = "지도에서 칸을 선택하면 방과 환경을 확인할 수 있습니다.";
                return;
            }
            host.World.Rooms.TryGetRoom(cell.Value, out var room);
            changed |= displayedRoom.Id != room.Id || displayedRoom.CellCount != room.CellCount || displayedRoom.IsExterior != room.IsExterior;
            displayedRoom = room;
            environmentSampleShown = true;
            int count = 0;
            foreach (var definition in host.World.Environment.ChannelDefinitions)
            {
                if (definition.Scope == EnvironmentChannelScope.Input) continue;
                if (count == environmentValues.Count) environmentValues.Add((null, null));
                var previous = environmentValues[count];
                string formatted = null;
                if (host.World.Environment.Query.TryGetValue(definition.Id, cell.Value, out float value))
                {
                    int written;
                    while (!value.TryFormat(environmentNumber.AsSpan(), out written, "F1"))
                        Array.Resize(ref environmentNumber, checked(environmentNumber.Length * 2));
                    formatted = previous.value;
                    if (formatted == null || !environmentNumber.AsSpan(0, written).SequenceEqual(formatted.AsSpan()))
                        formatted = new string(environmentNumber, 0, written);
                }
                changed |= previous.definition != definition || previous.value != formatted;
                environmentValues[count++] = (definition, formatted);
            }
            if (environmentValues.Count != count)
            {
                environmentValues.RemoveRange(count, environmentValues.Count - count);
                changed = true;
            }
            if (!changed) return;
            var text = new System.Text.StringBuilder().Append(cell.Value).Append(": room ").Append(room.Id)
                .Append(" (").Append(room.CellCount).Append(" cells, ").Append(room.IsExterior ? "exposed" : "enclosed").Append(')');
            foreach (var entry in environmentValues)
                if (entry.value != null) text.Append(" | ").Append(entry.definition.Name).Append(' ').Append(entry.value).Append(entry.definition.Unit);
            environment.text = text.ToString();
        }

        private void LateUpdate()
        {
            if (!host.GameplayBlocked && localMap?.IsOpen != true && colonyHud?.Stock.IsOpen != true && runeWorkshop?.IsOpen != true)
                characterOrders?.UpdateCamera();
            if (placementPreview != null)
            {
                if (PlacingFacility && host.Selection.TryGetPlacementCell(out var cell)) facilities.PreviewPlacement(placementPreview, cell);
                else placementPreview.Hide();
            }
            if (orderAreaPreview != null)
            {
                using (OrdersMarker.Auto())
                {
                    bool showOrders=!host.GameplayBlocked && host.HomePresentationVisible && localMap?.IsOpen != true && colonyHud?.Stock.IsOpen != true;
                    if (!showOrders) workOrders.ClosePopup();
                    if (showOrders && mode=="orders-target" && workOrders.UsesArea)
                        workOrders.ShowPreview(orderAreaPreview);
                    else if (showOrders && CanSelectMany()) multi.Show(orderAreaPreview);
                    else
                    {
                        if (multi.Active) ClearMulti();
                        orderAreaPreview.Hide();
                    }
                }
            }
            localMap?.Refresh(DemoSession ? DemoSession.Scenario?.DemoCoreId : null);
            if (host.GameplayBlocked) return;
            if (conversationBubbles?.panel == null || host.World == null) return;
            if (!host.HomePresentationVisible)
            {
                for (int i = 0; i < visibleBubbles; i++) conversationBubbles[i].style.display = DisplayStyle.None;
                visibleBubbles = 0;
                return;
            }
            var world = host.World;
            var speakers = world.Residents.ConversationSpeakerIds;
            int shown = 0;
            var camera = host.WorldCamera;
            for (int i = 0; i < speakers.Count; i++)
            {
                string speaker = speakers[i];
                if (!world.Residents.TryGetConversation(speaker, out string partner, out _, out uint emoticon) ||
                    !facilityView.TryGetConversationHead(speaker, out var head) ||
                    !facilityView.TryGetConversationHead(partner, out var listenerHead)) continue;
                var speakerCell=host.Coordinates.WorldToCell(head);
                var listenerCell=host.Coordinates.WorldToCell(listenerHead);
                if (!LocalExplorationVisibility.CanInspect(host.World,speakerCell) || !LocalExplorationVisibility.CanInspect(host.World,listenerCell)) continue;
                var point = camera.WorldToScreenPoint(head);
                var listener = camera.WorldToScreenPoint(listenerHead);
                if (point.z <= 0 || listener.z <= 0 || !camera.pixelRect.Contains(point) || !camera.pixelRect.Contains(listener)) continue;
                var anchor = RuntimePanelUtils.ScreenToPanel(conversationBubbles.panel,
                    new Vector2(point.x, Screen.height - Mathf.Max(point.y, listener.y)));
                if (shown == conversationBubbles.childCount)
                    conversationBubbles.Add(new GridConversationBubble());
                var bubble = (GridConversationBubble)conversationBubbles[shown];
                if (shown >= visibleBubbles) bubble.style.display = DisplayStyle.Flex;
                bubble.ShowEmoticon(emoticon);
                bubble.style.left = anchor.x;
                bubble.style.top = anchor.y - 13;
                shown++;
            }
            for (int i = shown; i < visibleBubbles; i++) conversationBubbles[i].style.display = DisplayStyle.None;
            visibleBubbles = shown;
        }

        private void OnDisable() => UnbindToolbar();

        private void UnbindToolbar()
        {
            if (toolbar == null) return;
            if (host != null && host.Selection != null)
            {
                host.Selection.CancelBox();
                host.Selection.BoxSelected -= SelectMany;
                host.Selection.UsesSelectionBox = null;
                host.Selection.UsesArea=null;
                host.Selection.UsesSurface=null;
                host.Selection.AreaSelected-=ApplyOrderArea;
                host.Selection.CellClicked -= Apply;
                host.Selection.TryDismissOnRightClick = null;
                host.Selection.TryDismissBeforeWorldClick = null;
                host.Selection.TryConsumeWheel = null;
                host.Selection.CellRightClicked -= OnObjectRightClicked;
                host.Selection.BlocksPointer = null;
            }
            toolbar.UnregisterCallback<GeometryChangedEvent>(OnToolbarGeometry);
            workBoard.Unbind();
            workBoard = null;
            campaign.Unbind();
            if (host != null && host.WorldCamera != null) host.WorldCamera.rect = originalCameraRect;
            campaign = null;
            caravan.Unbind();
            caravan = null;
            quests?.Dispose(); quests = null;
            runeWorkshop?.Dispose(); runeWorkshop = null;
            studies.Unbind();
            facilities.Unbind();
            iconBar?.Dispose(); iconBar=null;
            escape?.Dispose(); escape = null;
            localMap?.Dispose(); localMap = null;
            colonyHud?.Dispose(); colonyHud = null;
            characterOrders?.Dispose(); characterOrders=null;
            workOrders?.Dispose(); workOrders=null;
            multi?.Dispose(); multi=null;
            orderAreaPreview?.Dispose(); orderAreaPreview=null;
            placementPreview?.Dispose(); placementPreview=null;
            equipment?.Dispose(); equipment = null;
            DetachButtons(toolbarActions); DetachButtons(debugActions);
            equipmentOpen?.RemoveFromHierarchy(); equipmentOpen = null;
            questsOpen?.RemoveFromHierarchy(); questsOpen = null;
            batchRow?.RemoveFromHierarchy(); batchRow = null;
            if (stairwayBlueprint != null)
            {
                stairwayBlueprint.formatListItemCallback = null;
                stairwayBlueprint.formatSelectedValueCallback = null;
                stairwayBlueprint.RemoveFromHierarchy(); stairwayBlueprint = null;
            }
            stairwayBlueprints.Clear(); stairwayDefinition = null; stairwayCount = -1;
            doorBlueprintField = null;
            doorBlueprintWorld = null; boundaryBlueprintCount = -1;
            conversationBubbles.Clear(); conversationBubbles = null; visibleBubbles = 0;
            toolbar.RemoveFromClassList("industry-active");
            toolbar = null; environment = null; facilities = null;
            ResetWorldTools();
        }
    }
}
