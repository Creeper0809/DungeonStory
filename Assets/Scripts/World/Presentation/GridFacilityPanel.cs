using DungeonStory.World.Inventory;
using System;
using System.Collections.Generic;
using System.Text;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridFacilityPanel
    {
        private readonly GridCharacterInspector characters;
        private readonly GridDoorPanel doorPanel;
        private BoundaryCoord? selectedDoor;
        private readonly Dictionary<string, BoundaryCoord> doorCandidates = new();
        private GridInspectionSelection CurrentSelection => new(selectedId,selectedSubject,!ExternalSelected || externalSubjects.ContainsKey(selectedId ?? string.Empty));
        private string StaffStationId(string id)
        {
            foreach (var facility in host.World.Facilities.Snapshots)
                if (facility.Id == id)
                    return facility.Definition.InteractionStationId(id, FacilityInteractionKind.Checkout) ?? id;
            return id;
        }

        private static readonly string[] Facing = { "right", "up", "left", "down" };
        private readonly GridWorldBehaviour host;
        private readonly VisualElement toolbar;
        private GridFacilityView facilityView;
        private readonly Label shopStatus;
        private readonly GridDiningPanel dining;
        private readonly GridProductionPanel production;
        private readonly GridFacilityUpgrade upgrade;
        private readonly GridCultivationPanel cultivation;
        private readonly GridCoolingPanel cooling;
        private readonly GridDrainagePanel drainage;
        private readonly GridFurnishingPanel furnishings;
        private readonly GridTrapTuningPanel trapTuning;
        private readonly GridMaintenancePanel maintenance;
        private readonly Button ignite;
        private (string id, long revision, int second, float temperature)? shownFood;
        private string foodDetails;
        private readonly GridResidentSleepPanel sleeping;
        private readonly GridBedAssignmentPanel bedAssignments;
        private readonly VisualElement staffSettings;
        private readonly Label staffMode;
        private readonly Button clearFixedStaff;
        private readonly VisualElement shelfSettings;
        private readonly DropdownField shelfStation;
        private readonly DropdownField shelfItem;
        private readonly IntegerField shelfTarget;
        private long? inspectedShelfPlacement;
        private string cashierCandidate;
        private (int customers, int exited, int sales, long revenue, bool closed, CellCoord? entrance,bool admissionBlocked)? shownShop;
        private readonly Label status, details, crew;
        private readonly GridMembershipPanel membership;
        private readonly VisualElement externalPicker;
        private readonly DropdownField externalChoice;
        private (int admitted, int customers, int entered, int invaders, int prisoners)? externalRoster;
        private readonly Dictionary<string, GridInspectionSubject> externalSubjects = new(StringComparer.Ordinal);
        private readonly List<(string id,GridInspectionSubject subject)> externalCandidates=new();
        private long externalKnowledgeRevision=-1,externalShopRevision=-1,externalDefenseRevision=-1;
        internal string SelectedFacilityId => selectedWorld == host.World && selectedSubject == GridInspectionSubject.Facility &&
            host.World.Facilities.TryGetSnapshot(selectedId, out _) ? selectedId : null;
        internal string SelectedCharacterId => selectedWorld == host.World && CharacterSelected ? selectedId : null;
        private readonly Button pauseResident;
        private readonly Button routine;
        private bool ExternalSelected => selectedSubject is GridInspectionSubject.Invader or GridInspectionSubject.Customer or GridInspectionSubject.Prisoner;
        private bool CharacterSelected => selectedId != null && (selectedSubject == GridInspectionSubject.Worker || ExternalSelected);
        private CellCoord? groundCell;
        private long selectedWildlifeId;
        private CellCoord? invasionEntry;
        private static readonly string[] GroundTools = { "facility-resource", "facility-harvest" };
        private readonly List<(GridInspectionSubject subject, string id)> candidates = new List<(GridInspectionSubject, string)>();
        private GridInspectionSubject selectedSubject;
        private readonly DropdownField definition, harvestSource;
        private int shownDefinitionCount;
        private readonly GridRaidTools raid;
        private readonly DropdownField bodyPlan;
        private readonly DropdownField fluidOrigin, fluidQuality;
        private readonly TextField item, fluid, actor;
        private readonly IntegerField units, target;
        private readonly FloatField rate;
        private readonly Button rotate, panel, place, inspect;
        private readonly Button groundHarvest, groundHarvestCancel;
        private readonly GridWorkOrderGroups orderGroups;
        private readonly Foldout logistics;
        private GridWorld selectedWorld;
        private string selectedId, ejectorId;
        private int rotation;
        private string plannedSiteId;
        private bool open;
        private float nextRead;
        private readonly Label summary, selectionFacts;
        private readonly Foldout constructionOptions;
        private readonly GridInspectionTabs inspectionTabs;
        private readonly GridInspectionDetails inspectionDetails;
        private GridFacilityInspectionTabs facilityTabs;
        private readonly GridBuildPalette buildPalette;
        private long sampledEjectorRevision = -1;
        private long previousDispatch;
        private int displayedUnlockCount = -1;
        private double previousSeconds, measuredRate;

        public GridFacilityPanel(GridWorldBehaviour host, VisualElement toolbar, Label status, Action<string> chooseTool, GridEquipmentPanel equipment, GridWorkOrderGroups orderGroups, Action<string> selectResident)
        {
            this.host = host;
            GridCommandTiles.Decorate(toolbar.Q<Button>("facility-remove"), "철거", GridCommandTiles.Symbol.Demolish);
            GridCommandTiles.Decorate(toolbar.Q<Button>("facility-cancel"), "건설 취소", GridCommandTiles.Symbol.Cancel);
            shopStatus = toolbar.Q<Label>("shop-status");
            dining = new GridDiningPanel(toolbar, host);
            production = new GridProductionPanel(toolbar, host, chooseTool);
            upgrade = new GridFacilityUpgrade(toolbar, host);
            cultivation = new GridCultivationPanel(toolbar);
            cooling = new GridCoolingPanel(toolbar);
            drainage = new GridDrainagePanel(toolbar);
            furnishings = new GridFurnishingPanel(host, toolbar);
            trapTuning = new GridTrapTuningPanel(toolbar, host.Definition.ItemDisplayName);
            maintenance = new GridMaintenancePanel(host, toolbar);
            ignite = new Button(() =>
            {
                if (host.World.Facilities.TryGetSnapshot(selectedId, out var node) && node.Definition.Combustion is { } feature)
                    status.text = host.World.TryIgnite(selectedId, feature.Material.IgnitionDose) ? "점화 · 소방 업무에서 주민을 배치하세요." : "현재 점화할 수 없습니다.";
            }) { name = "facility-ignite", text = "점화 (디버그)" };
            ignite.style.display = DisplayStyle.None;
            var ignitionTools = new VisualElement();
            ignitionTools.AddToClassList("sandbox-only");
            ignitionTools.Add(ignite);
            toolbar.Q<Button>("facility-inspect").parent.Add(ignitionTools);
            sleeping = new GridResidentSleepPanel(toolbar, id =>
            {
                selectResident(id);
                if (selectedId == id && CharacterSelected) inspectionTabs.SelectPage("social");
            });
            bedAssignments = new GridBedAssignmentPanel(toolbar, host, () => SelectedFacilityId);
            staffSettings = toolbar.Q("facility-staff-settings");
            staffMode = staffSettings.Q<Label>("facility-staff-mode");
            clearFixedStaff = staffSettings.Q<Button>("facility-staff-auto");
            staffSettings.style.display = DisplayStyle.None;
            shelfSettings = toolbar.Q("shelf-settings");
            shelfStation = new DropdownField("진열") { name = "shelf-station" };
            shelfSettings.Insert(0, shelfStation);
            shelfStation.formatListItemCallback = shelfStation.formatSelectedValueCallback = ShelfStationName;
            shelfStation.RegisterValueChangedCallback(OnShelfStationChanged);
            shelfItem = shelfSettings.Q<DropdownField>("shelf-item");
            shelfItem.formatListItemCallback = shelfItem.formatSelectedValueCallback = host.Definition.ItemDisplayName;
            shelfTarget = shelfSettings.Q<IntegerField>("shelf-target");
            shelfSettings.style.display = DisplayStyle.None;
            this.toolbar = toolbar;
            this.status = status;
            this.orderGroups = orderGroups;
            logistics = toolbar.Q<Foldout>("logistics-settings");
            var actions = toolbar.Q("facility-command-buttons");
            var initial = GridWorkOrderGroups.Command("gather");
            groundHarvest = GridCommandTiles.Create("selected-ground-harvest", initial.Label, initial.Icon, () => OrderSelectedGround(false));
            groundHarvestCancel = GridCommandTiles.Create("selected-ground-harvest-cancel", "지시 취소", GridCommandTiles.Symbol.Cancel, () => OrderSelectedGround(true));
            actions.Add(groundHarvest);
            actions.Add(groundHarvestCancel);
            groundHarvest.style.display = groundHarvestCancel.style.display = DisplayStyle.None;
            summary = toolbar.Q<Label>("selection-summary");
            selectionFacts = toolbar.Q<Label>("selection-facts");
            constructionOptions = toolbar.Q<Foldout>("construction-options");
            characters = new GridCharacterInspector(host,toolbar,status,orderGroups);
            doorPanel = new GridDoorPanel(host, toolbar);
            details = toolbar.Q<Label>("facility-details");
            membership = new GridMembershipPanel(toolbar, host);
            externalPicker = toolbar.Q("external-character-picker");
            externalChoice = externalPicker.Q<DropdownField>("external-character-choice");
            externalChoice.formatListItemCallback = ExternalLabel;
            externalChoice.formatSelectedValueCallback = ExternalLabel;
            crew = toolbar.Q<Label>("facility-crew-status");
            pauseResident = toolbar.Q<Button>("facility-worker-pause");
            routine = toolbar.Q<Button>("facility-routine");
            definition = toolbar.Q<DropdownField>("facility-definition");
            definition.formatListItemCallback = ConstructionLabel;
            definition.formatSelectedValueCallback = ConstructionLabel;
            harvestSource = toolbar.Q<DropdownField>("harvest-source");
            harvestSource.formatListItemCallback = HarvestLabel;
            harvestSource.formatSelectedValueCallback = HarvestLabel;
            raid = new GridRaidTools(host, toolbar);
            inspectionTabs = new GridInspectionTabs(host, toolbar, equipment, RefreshCharacterPage);
            buildPalette = new GridBuildPalette(host, toolbar, id => { definition.value = id; chooseTool("facility-place"); });
            inspectionDetails = new GridInspectionDetails(host, toolbar, OpenDetails);
            bodyPlan = toolbar.Q<DropdownField>("body-plan");
            fluidOrigin = toolbar.Q<DropdownField>("fluid-origin");
            fluidQuality = toolbar.Q<DropdownField>("fluid-quality");
            BindFluidMetadata(fluidOrigin, host.Definition.FluidOrigins);
            BindFluidMetadata(fluidQuality, host.Definition.FluidQualities);
            RefreshDefinitions();
            item = toolbar.Q<TextField>("facility-item"); fluid = toolbar.Q<TextField>("facility-fluid");
            actor = toolbar.Q<TextField>("facility-actor"); units = toolbar.Q<IntegerField>("facility-units");
            target = toolbar.Q<IntegerField>("facility-target"); rate = toolbar.Q<FloatField>("facility-rate");
            rotate = toolbar.Q<Button>("facility-rotate"); panel = toolbar.Q<Button>("facility-panel");
            place = toolbar.Q<Button>("facility-place"); inspect = toolbar.Q<Button>("facility-inspect");
            HudIcons.Apply(rotate, "rotate-right");
            HudIcons.Apply(toolbar.Q<Button>("facility-preview"), "preview");
            HudIcons.Apply(place, "build", true);
            HudIcons.Apply(toolbar.Q<Button>("facility-shop-cashier"), "villager", true, 16);
            HudIcons.Apply(toolbar.Q<Button>("facility-shop-close"), "exit", true, 16);
            HudIcons.Apply(toolbar.Q<Button>("facility-shop-open"), "coin", true, 16);
            definition.RegisterValueChangedCallback(OnConstructionChoice);
            RefreshConstructionChoice();
            selectedWorld = host.World;
            sampledEjectorRevision = -1;
        }

        internal void Unbind()
        {
            facilityTabs?.Dispose();
            characters.Unbind();
            doorPanel.Unbind();
            membership.Unbind();
            raid.Dispose();
            production.Unbind();
            upgrade.Hide();
            cultivation.Unbind();
            cooling.Unbind();
            drainage.Unbind();
            furnishings.Unbind();
            trapTuning.Unbind();
            maintenance.Unbind();
            definition.UnregisterValueChangedCallback(OnConstructionChoice);
            definition.formatListItemCallback = null;
            definition.formatSelectedValueCallback = null;
            inspectionDetails.Dispose();
            inspectionTabs.Dispose();
            sleeping.Unbind();
            bedAssignments.Unbind();
            externalChoice.formatListItemCallback = null;
            externalChoice.formatSelectedValueCallback = null;
            dining.Unbind();
            shelfItem.formatListItemCallback = shelfItem.formatSelectedValueCallback = null;
            shelfStation.UnregisterValueChangedCallback(OnShelfStationChanged);
            shelfStation.formatListItemCallback = shelfStation.formatSelectedValueCallback = null;
        }

        private static void BindFluidMetadata(DropdownField field, IEnumerable<string> ids)
        {
            var choices = new List<string> { "Unspecified" };
            choices.AddRange(ids);
            field.choices = choices;
            field.index = 0;
        }

        private void RefreshDefinitions()
        {
            var choices = new List<string>();
            foreach (var type in host.World.Facilities.Definitions)
                if (!host.Definition.Content.TryReadFacilityLabel(type.Id, out _, out _) ||
                    host.Definition.Content.TryReadConstructionLabel(type.Id, out _, out _)) choices.Add(type.Id);
            shownDefinitionCount = host.World.Facilities.Definitions.Count;
            string previous = definition.value;
            definition.choices = choices;
            definition.SetValueWithoutNotify(choices[Math.Max(0, choices.IndexOf(previous))]);
            if (toolbar.parent.ClassListContains("play-hud") && (!host.Definition.Content.TryReadConstructionLabel(definition.value, out _, out _) ||
                !host.World.Facilities.IsConstructionUnlocked(definition.value)))
                foreach (string id in choices)
                    if (host.Definition.Content.TryReadConstructionLabel(id, out _, out _) &&
                        host.World.Facilities.IsConstructionUnlocked(id)) { definition.SetValueWithoutNotify(id); break; }
            var sources = new List<string>();
            foreach (var source in host.World.Construction.Ground.HarvestDefinitions) sources.Add(source.Id);
            GridSandboxTools.SetChoices(harvestSource, sources);
            GridSandboxTools.SetChoices(bodyPlan, new List<string>(host.World.Bodies.PlanIds));
            raid.RefreshDefinitions();
        }

        private string FacilityLabel(string id) => host.Definition.Content.TryReadFacilityLabel(id, out var label, out _) ? label : id;
        private string HarvestLabel(string id) => string.IsNullOrEmpty(id) ? string.Empty : host.Definition.Content.HarvestDisplayName(id);
        private string ConstructionLabel(string id) => string.IsNullOrEmpty(id) || host.World.Facilities.IsConstructionUnlocked(id)
            ? FacilityLabel(id) : FacilityLabel(id) + " (연구 필요)";

        private void OnConstructionChoice(ChangeEvent<string> change)
        {
            RefreshConstructionChoice();
            buildPalette.Refresh(definition.value);
        }
        private void RefreshConstructionChoice()
        {
            bool selected=!string.IsNullOrEmpty(definition.value);
            bool unlocked=selected && host.World.Facilities.IsConstructionUnlocked(definition.value);
            place.SetEnabled(unlocked);
            definition.tooltip=selected ? GridBuildPalette.ConstructionUnlockReason(host.World,definition.value) : string.Empty;
            place.tooltip=definition.tooltip;
        }

        internal bool Building => open && constructionOptions.value && toolbar.parent.ClassListContains("play-hud");
        internal bool HasPlacement => Building && plannedSiteId != null && buildPalette.Placement?.Id == definition.value;
        internal void RotatePlacement()
        {
            rotation = (rotation + 1) % Facing.Length;
            status.text = string.Empty;
        }

        internal void PreviewPlacement(GridPlacementPreview preview, CellCoord cell)
        {
            var choice = buildPalette.Placement;
            bool valid = host.World.Construction.CanStart(plannedSiteId, choice.Id, cell, rotation, choice.FrameMaterialId, out _);
            preview.Show(choice, cell, rotation, valid);
        }
        internal bool DismissBuildPanel() => buildPalette.Dismiss();
        internal bool CloseMaterialMenu() => Building && buildPalette.CloseMenus();
        internal bool CycleMaterial(float delta, Vector2 panelPoint) => Building && buildPalette.Cycle(delta, panelPoint);

        public void Choose(string choice, ref string mode)
        {
            SyncWorld();
            if (choice == "facility-panel" || choice == "facility-close")
            {
                open = choice != "facility-close" && (!open || !constructionOptions.value);
                plannedSiteId = null;
                buildPalette.ResetPanels();
                if (open && toolbar.parent.ClassListContains("play-hud")) RefreshDefinitions();
                if (!open) { HideShelfSettings(); cultivation.Hide(); cooling.Hide(); drainage.Hide(); furnishings.Hide(); trapTuning.Hide(); maintenance.Hide(); }
                if (!open) { dining.Hide(); inspectionTabs.Hide(); inspectionDetails.ShowButton(false, false); facilityTabs?.Hide(); }
                toolbar.EnableInClassList("industry-active", open);
                mode = open ? "facility-inspect" : "select";
                ejectorId = null;
                panel.EnableInClassList("chosen", open);
                status.text = string.Empty;
                constructionOptions.value = true;
                if (open)
                {
                    selectedId = null; selectedSubject = GridInspectionSubject.Facility;
                    groundCell = null; candidates.Clear(); nextRead = 0;
                }
            }
            else if (choice == "facility-place" || choice == "facility-preview" || choice == "facility-inspect" || choice == "facility-worker" || choice == "facility-supply" || choice == "facility-invade"
                || Array.IndexOf(GroundTools, choice) >= 0)
            {
                mode = choice;
                if (choice == "facility-place") plannedSiteId = definition.value + "-" + Guid.NewGuid().ToString("N");
                ejectorId = null;
                invasionEntry = null;
                if (choice == "facility-inspect") SelectAt(host.Selection.SelectedCell, false);
                status.text = mode switch
                {
                    "facility-preview" => "배치할 위치를 선택하세요.",
                    "facility-place" => Building ? string.Empty : "착공할 위치를 선택하세요.",
                    "facility-worker" => "Click a walkable cell to place a resident.",
                    "facility-invade" => "Click the invader's entry cell, then a reachable destination. Try opposite ends of a walkable row.",
                    "facility-supply" => "Click a walkable cell for an empty stockpile. Residents can unload harvested materials here.",
                    "facility-resource" => "자원을 배치할 위치를 선택하세요.",
                    "facility-harvest" => "채취할 자원을 선택하세요.",
                    _ => string.Empty
                };
            }
            else if (choice.StartsWith("facility-dining-", StringComparison.Ordinal) || choice.StartsWith("facility-buffet-", StringComparison.Ordinal))
            {
                status.text = dining.Choose(choice, host.World, selectedId, ref mode);
            }
            else if (choice.StartsWith("facility-production-", StringComparison.Ordinal))
                status.text = production.Choose(choice, host.World, selectedSubject == GridInspectionSubject.Facility ? selectedId : null);
            else if (choice == "facility-upgrade")
                status.text = upgrade.Open(selectedSubject == GridInspectionSubject.Facility ? selectedId : null);
            else if (choice == "facility-staff-auto")
            {
                status.text = selectedSubject == GridInspectionSubject.Facility && selectedId != null &&
                    host.World.Shops.TryClearFixedStaff(StaffStationId(selectedId))
                    ? string.Empty
                    : "고정 담당이 있는 주방이나 계산대를 선택하세요.";
            }
            else if (choice == "facility-shop-admit")
            {
                mode = choice;
                status.text = "Click the customer entrance. Units sets the customer's budget.";
            }
            else if (choice == "facility-patron-open")
            {
                if (host.Selection.SelectedCell is CellCoord entrance)
                    OpenPatronEntrance(entrance, ref mode);
                else
                {
                    mode = choice;
                    status.text = "손님이 들어올 입구 칸을 선택하세요.";
                }
            }
            else if (choice == "facility-patron-close")
            {
                host.World.ClosePatronEntrance();
                mode = "facility-inspect";
                status.text = string.Empty;
            }
            else if (choice == "facility-shop-cashier")
            {
                cashierCandidate = selectedSubject == GridInspectionSubject.Worker ? selectedId : actor.value;
                mode = choice;
                status.text = $"Click a checkout for resident {cashierCandidate}. Select a resident first or enter an enrolled worker ID.";
            }
            else if (choice == "facility-shop-close")
            {
                host.World.Shops.BeginEvacuation();
                status.text = string.Empty;
            }
            else if (choice == "facility-shop-open")
                status.text = host.World.Shops.TryReopen() ? string.Empty : "대피와 습격이 끝난 뒤 영업을 재개하세요.";
            else if (choice == "shelf-apply")
            {
                var facilities = host.World.Facilities;
                if (selectedSubject != GridInspectionSubject.Facility || selectedId == null ||
                    !facilities.TryGetSnapshot(selectedId, out var shelf) || inspectedShelfPlacement != shelf.PlacementRevision)
                    status.text = "진열대를 다시 선택하세요.";
                else if (!facilities.TryConfigureShelf(shelfStation.value, shelfItem.value, shelfTarget.value, out var error))
                    status.text = error;
                else
                    status.text = string.Empty;
            }
            else if (choice == "facility-raid-target")
            {
                raid.BeginTarget();
                mode = "facility-raid-target";
                var cell = host.Selection.SelectedCell;
                if (groundCell != cell || selectedSubject != GridInspectionSubject.Facility) SelectAt(cell, false);
                ChooseRaidTarget(ref mode);
            }
            else if (choice == "facility-raid-announce") status.text = raid.Announce(ref mode);
            else if (choice == "facility-rotate")
            {
                RotatePlacement();
                rotate.text = "방향: " + new[] { "오른쪽", "위", "왼쪽", "아래" }[rotation];
                rotate.tooltip = rotate.text;
                HudIcons.Apply(rotate, new[] { "rotate-right", "rotate-up", "rotate-left", "rotate-down" }[rotation]);
            }
            else if (choice == "facility-next") SelectAt(host.Selection.SelectedCell, true);
            else if (choice == "facility-inspect-external")
            {
                string id = externalChoice.value;
                RefreshExternalChoices();
                if (id != null && externalSubjects.TryGetValue(id, out var subject))
                {
                    selectedSubject = subject;
                    selectedId = id;
                    mode = "facility-inspect";
                    characters.OpenTraits();
                }
                else status.text = "방문을 마친 인물입니다.";
            }
            else if (choice is "facility-capture" or "facility-redirect-prisoner" or
                "facility-assign-escort" or "facility-release-escort" or "facility-auto-escort" or
                "facility-persuade" or "facility-intimidate" or "facility-convert")
            {
                if (membership.Execute(choice, selectedId, host.World, out var result))
                {
                    if (choice == "facility-capture") selectedSubject = GridInspectionSubject.Prisoner;
                    else if (choice is "facility-convert") selectedSubject = GridInspectionSubject.Worker;
                }
                status.text = result;
            }
            else if (characters.Choose(choice, CurrentSelection)) { }
            else if (choice == "facility-routine")
            {
                var residents = host.World.Residents;
                if (selectedSubject != GridInspectionSubject.Worker || selectedId == null) status.text = "Select a resident first.";
                else if (residents.TryRead(selectedId, out _))
                    status.text = residents.TryUnenroll(selectedId) ? $"Stopped the routine for {selectedId}." : "The routine could not be stopped.";
                else
                    status.text = residents.TryEnroll(selectedId) ? $"Started the routine for {selectedId}." : "This resident cannot start a routine in the current world or work state.";
                mode = "facility-inspect";
            }
            else if (choice == "facility-assign-site" || choice == "facility-return-cargo" || choice == "facility-dispatch")
            {
                var workers = host.World.Construction.Workforce;
                if (selectedSubject != GridInspectionSubject.Worker || !workers.TryReadWorker(selectedId, out var worker))
                    status.text = "Select a resident first.";
                else if (host.World.Residents.TryRead(selectedId, out _))
                    status.text = "Stop this resident's routine before issuing manual work orders.";
                else if (choice == "facility-dispatch")
                {
                    bool changed = workers.SetExternalDispatch(worker.Id, !worker.ExternalDispatch);
                    mode = "facility-inspect";
                    status.text = changed ? (worker.ExternalDispatch ? "Automatic work enabled." : "Manual orders enabled.")
                        : "This resident cannot change dispatch mode.";
                }
                else if (!worker.ExternalDispatch || worker.Paused) status.text = "Enable manual orders and resume the resident first.";
                else if (choice == "facility-return-cargo")
                    status.text = workers.TryReturnCargo(worker.Id) ? "Returning cargo." : "This resident cannot take a return order.";
                else { mode = "facility-assign-site"; status.text = "Click the construction site for " + worker.Id + "."; }
            }
            else if (selectedId != null && (selectedSubject == GridInspectionSubject.Site || selectedSubject == GridInspectionSubject.Facility)
                && host.World.Facilities.TryGetSnapshot(selectedId, out var node))
            {
                selectedSubject = GridInspectionSubject.Facility;
                Operate(choice, node, ref mode);
            }
            else OperateConstruction(choice);
            place.EnableInClassList("chosen", mode == "facility-place");
            raid.SetMode(mode);
            toolbar.Q<Button>("facility-preview").EnableInClassList("chosen", mode == "facility-preview");
            inspect.EnableInClassList("chosen", mode == "facility-inspect");
            toolbar.Q<Button>("facility-worker").EnableInClassList("chosen", mode == "facility-worker");
            toolbar.Q<Button>("facility-supply").EnableInClassList("chosen", mode == "facility-supply");
            foreach (string tool in GroundTools) toolbar.Q<Button>(tool).EnableInClassList("chosen", mode == tool);
            nextRead = 0;
            Refresh();
        }

        internal void IncludeSelection(GridMultiSelection group)
        {
            if (open && selectedWorld == host.World)
                group.IncludeInspector(CurrentSelection, groundCell, selectedWildlifeId, selectedDoor);
        }

        internal bool CollapseInspectionTab() => open && (inspectionTabs.Collapse() || facilityTabs?.Collapse() == true);
        internal bool Inspecting => open && !constructionOptions.value;

        internal void LeaveInspection(ref string mode)
        {
            if (open) Choose("facility-close", ref mode);
            SelectAt(null, false);
        }

        internal static bool IsUpgradeableCore(in FacilitySnapshot node) =>
            node.Definition.CoreCapacity > 0 && node.Definition.SupportsStageUpgrade;

        internal static bool TryDemolish(GridWorld world, string id, bool facility, out string reason)
        {
            if (facility)
            {
                if (!world.Facilities.TryGetSnapshot(id, out var node)) { reason = "시설이 없습니다."; return false; }
                if (IsUpgradeableCore(node)) { reason = "던전석은 철거할 수 없습니다."; return false; }
                if (node.Ruined) return world.Construction.TryRequestDemolition(id, out reason);
            }
            if (!world.Facilities.CanRemove(id, out reason)) return false;
            bool ok = world.TryRemove(id, out _, out var failure);
            reason = ok ? string.Empty : GridDisplayNames.Failure(failure);
            return ok;
        }

        private void OperateConstruction(string choice)
        {
            var construction = host.World.Construction;
            if (choice == "facility-remove" && selectedSubject == GridInspectionSubject.Supply && selectedId != null)
            {
                bool ok = TryDemolish(host.World, selectedId, false, out var reason);
                status.text = ok ? string.Empty : reason;
                if (ok) SelectAt(host.Selection.SelectedCell, false);
                return;
            }
            if (choice == "facility-cancel")
            {
                if (selectedSubject != GridInspectionSubject.Site || selectedId == null) { status.text = "취소할 건설 현장을 선택하세요."; return; }
                bool ok = construction.TryCancel(selectedId, out var reason);
                status.text = ok ? string.Empty : reason;
                return;
            }
            if (choice == "facility-worker-pause")
            {
                if (selectedSubject == GridInspectionSubject.Worker && construction.Workforce.TryReadWorker(selectedId, out var worker))
                {
                    bool pause = !worker.Paused;
                    status.text = construction.Workforce.SetPaused(worker.Id, pause)
                        ? worker.Id + (pause ? " is paused." : " resumed.") : "Resident is unavailable.";
                }
                else status.text = "Select a resident first.";
                return;
            }
            if (choice == "facility-add" || choice == "facility-take")
            {
                if (selectedSubject == GridInspectionSubject.Supply && selectedId != null)
                {
                    bool add = choice == "facility-add";
                    bool ok = add ? construction.TryDepositSupply(selectedId, item.value, units.value)
                        : construction.TryWithdrawSupply(selectedId, item.value, units.value);
                    status.text = ok ? $"{(add ? "Added" : "Took")} {units.value} {item.value} at the stockpile." : "Check the material, quantity, available stock and free space.";
                    return;
                }
            }
            status.text = "조작할 대상을 선택하세요.";
        }

        private void Operate(string choice, in FacilitySnapshot node, ref string mode)
        {
            var facilities = host.World.Facilities;
            bool ok;
            string detail;
            switch (choice)
            {
                case "facility-remove":
                    ok = TryDemolish(host.World, node.Id, true, out detail);
                    if (ok && !node.Ruined) SelectAt(host.Selection.SelectedCell, false);
                    break;
                case "facility-add":
                case "facility-take":
                    bool add = choice == "facility-add";
                    ok = add ? facilities.TryDepositItem(node.Id, item.value, units.value)
                        : facilities.TryWithdrawItem(node.Id, item.value, units.value);
                    detail = ok ? $"{(add ? "Added" : "Took")} {units.value} {item.value}." : "Check the item, quantity, free space and available stock.";
                    break;
                case "facility-fill":
                case "facility-drain":
                    bool fill = choice == "facility-fill";
                    ok = !string.IsNullOrWhiteSpace(fluid.value) && units.value > 0 &&
                        (fill ? facilities.TryFillFluid(node.Id, fluid.value, units.value, fluidOrigin.index > 0 ? fluidOrigin.value : null,
                            fluidQuality.index > 0 ? fluidQuality.value : null) : facilities.TryDrainFluid(node.Id, fluid.value, units.value));
                    detail = ok ? $"{(fill ? "Filled" : "Drained")} {units.value} {fluid.value}." : "Check the fluid type, capacity and available units.";
                    break;
                case "facility-filter":
                    string kind = node.Definition.FilterMedium == PortMedium.Pipe ? fluid.value : item.value;
                    ok = facilities.ConfigureFilter(node.Id, kind);
                    detail = ok ? string.Empty : "분류할 품목을 확인하세요.";
                    break;
                case "facility-fixed":
                    ok = facilities.ConfigureEjector(node.Id, null, item.value, target.value, rate.value);
                    detail = ok ? string.Empty : "배출 품목과 초당 수량을 확인하세요.";
                    break;
                case "facility-demand":
                    if (!node.Definition.CanConfigureDispatch) { status.text = "자동 배출기를 선택하세요."; return; }
                    ejectorId = node.Id;
                    mode = "facility-destination";
                    status.text = "물품을 받을 시설을 선택하세요.";
                    return;
                case "facility-reserve":
                    ok = facilities.TryReserveSeat(node.Id, actor.value, out int slot);
                    detail = ok ? $"{actor.value} reserved seat {slot + 1}." : "No seat available for this diner.";
                    break;
                case "facility-eat":
                    ok = facilities.TryEat(node.Id, actor.value, item.value);
                    detail = ok ? $"{actor.value} ate one {item.value}." : "Reserve a seat and choose a stocked food item.";
                    break;
                case "facility-release":
                    ok = facilities.TryReleaseSeat(node.Id, actor.value);
                    detail = ok ? $"{actor.value} left the table." : "This diner has no seat at this table.";
                    break;
                case "facility-cancel": status.text = "취소할 건설 현장을 선택하세요."; return;
                case "facility-worker-pause": status.text = "Select a resident to pause or resume work."; return;
                default: return;
            }
            status.text = detail;
        }

        private void OpenPatronEntrance(CellCoord cell, ref string mode)
        {
            bool opened = host.World.TryOpenPatronEntrance(cell, units.value, out string reason);
            mode = opened ? "facility-inspect" : "facility-patron-open";
            status.text = opened ? string.Empty : reason;
        }

        public bool Apply(CellCoord cell, ref string mode)
        {
            if (!open || !mode.StartsWith("facility-", StringComparison.Ordinal)) return false;
            SyncWorld();
            if (Array.IndexOf(GroundTools, mode) >= 0)
            {
                var ground = host.World.Construction.Ground;
                selectedSubject = GridInspectionSubject.Ground;
                selectedId = null;
                groundCell = cell;
                selectedWildlifeId = ground.TryReadNode(cell, out var chosenGround) ? chosenGround.Wildlife.Id : 0;
                if (units.value <= 0) status.text = "Enter a positive number of units.";
                else if (mode == "facility-harvest")
                {
                    if (!ground.TryReadNode(cell, out var node)) status.text = "Select a resource with material remaining.";
                    else
                    {
                        int requested = node.Wildlife.Id > 0 ? node.Units - node.OrderedUnits : units.value;
                        status.text = (node.Wildlife.Id>0 ? ground.TryOrderHunt(node.Wildlife.Id) : ground.TryOrderHarvest(cell, requested)) ? string.Empty : "현재 이 작업을 지시할 수 없습니다.";
                    }
                }
                else
                {
                    string source = harvestSource.value;
                    status.text = ground.TryAddNode(cell, source, units.value)
                        ? $"Placed {source} with {units.value} units. Use Order harvest to assign a resident."
                        : $"Cannot place a resource at {cell}.";
                }
            }
            else if (mode == "facility-dining-admit")
            {
                status.text = dining.Admit(host.World, cell);
                mode = "facility-inspect";
            }
            else if (mode == "facility-shop-admit")
                status.text = host.World.Shops.TryAdmit(cell, units.value) ? "Customer admitted." : "Check the entrance, shop stock, budget and evacuation status.";
            else if (mode == "facility-patron-open")
                OpenPatronEntrance(cell, ref mode);
            else if (mode == "facility-shop-cashier")
            {
                bool assigned = false;
                foreach (var placement in host.World.Grid.GetPlacements(cell))
                    if (host.World.Shops.TryAssignCashier(StaffStationId(placement.Id), cashierCandidate)) { assigned = true; break; }
                status.text = assigned ? $"Assigned {cashierCandidate} to the checkout." : "Select an unstaffed checkout and an enrolled, unassigned resident.";
            }
            else if (mode == "facility-raid-target")
            {
                SelectAt(cell, false);
                ChooseRaidTarget(ref mode);
            }
            else if (mode == "facility-raid-entry")
            {
                status.text = $"Entry {cell}. Confirm the raid when the count and interval are ready.";
            }
            else if (mode == "facility-invade")
            {
                if (!invasionEntry.HasValue)
                {
                    invasionEntry = cell;
                    status.text = $"Entry {cell}. Click a different cell reachable on foot or by stairs.";
                }
                else if (host.World.Defense.TryEnter(raid.SelectedInvaderKind, invasionEntry.Value, cell))
                {
                    status.text = $"Sent {raid.SelectedInvaderKind} from {invasionEntry.Value} toward {cell}. Click an entry to send another.";
                    invasionEntry = null;
                }
                else status.text = $"Cannot send {raid.SelectedInvaderKind} from {invasionEntry.Value} to {cell}. Choose a reachable destination or press Send invader to change the entry.";
            }
            else if (mode == "facility-preview")
            {
                string id = definition.value + "-" + Guid.NewGuid().ToString("N");
                bool ok = host.World.Construction.CanStart(id, definition.value, cell, rotation, buildPalette.MaterialId, out var reason);
                status.text = ok ? $"{FacilityLabel(definition.value)} 배치 가능" : reason;
            }
            else if (mode == "facility-place")
            {
                string id = plannedSiteId ?? definition.value + "-" + Guid.NewGuid().ToString("N");
                bool ok = host.World.Construction.TryStart(id, definition.value, cell, rotation, buildPalette.MaterialId, out var reason);
                if (ok)
                {
                    plannedSiteId = null;
                    selectedId = id;
                    selectedSubject = GridInspectionSubject.Site;
                    if (toolbar.parent.ClassListContains("play-hud"))
                    {
                        buildPalette.ResetPanels();
                        constructionOptions.value = false;
                        mode = "facility-inspect";
                        place.RemoveFromClassList("chosen");
                    }
                }
                status.text = ok ? string.Empty : reason;
            }
            else if (mode == "facility-assign-site")
            {
                bool assigned = false;
                foreach (var placement in host.World.Grid.GetPlacements(cell))
                    if (host.World.Construction.Workforce.TryAssignSite(selectedId, placement.Id)) { assigned = true; break; }
                status.text = assigned ? $"Assigned {selectedId} to the selected worksite." : "Resident cannot take an order at this site.";
                if (assigned) mode = "facility-inspect";
            }
            else if (mode == "facility-supply")
            {
                string id = $"stockpile-{cell.X}-{cell.Y}";
                bool ok = host.World.Construction.TryAddSupply(id, cell, 64, out var reason);
                if (ok)
                {
                    selectedId = id; selectedSubject = GridInspectionSubject.Supply;
                    item.value = "wood";
                }
                status.text = ok ? "Empty stockpile placed. Residents haul loose materials here. You can also seed it with Add item." : "Stockpile rejected: " + reason;
            }
            else if (mode == "facility-worker")
            {
                var workforce = host.World.Construction.Workforce;
                int number = workforce.WorkerSnapshots.Count + 1;
                string id;
                do { id = "resident-" + number++; } while (workforce.TryReadWorker(id, out _));
                int profile = toolbar.Q<DropdownField>("worker-profile").index - 1;
                var policy = profile < 0 ? null : host.Definition.TraversalProfiles[profile].CreatePolicy(host.World.Environment);
                int trade = toolbar.Q<DropdownField>("builder-profile").index - 1;
                var qualifications = trade < 0 ? null : host.Definition.BuilderProfiles[trade].CreateQualifications();
                bool ok = workforce.TryAdd(id, cell, 4, policy, qualifications, bodyPlanId: bodyPlan.value);
                if (ok) { selectedId = id; selectedSubject = GridInspectionSubject.Worker; }
                status.text = ok ? $"Placed {id} at {cell}." : "Resident could not start at this cell.";
            }
            else
            {
                SelectAt(cell, false, mode == "facility-destination");
                if (mode == "facility-destination")
                {
                    bool ok = ejectorId != null && selectedId != null &&
                        host.World.Facilities.ConfigureEjector(ejectorId, selectedId, item.value, target.value, rate.value);
                    status.text = ok ? string.Empty : "물품을 받을 시설과 목표 수량·배출 속도를 확인하세요.";
                    if (ok) { ejectorId = null; mode = "facility-inspect"; inspect.EnableInClassList("chosen", true); }
                }
                else status.text = string.Empty;
            }
            nextRead = 0;
            Refresh();
            return true;
        }

        private void ChooseRaidTarget(ref string mode)
        {
            FacilitySnapshot? target = selectedSubject == GridInspectionSubject.Facility && selectedId != null &&
                host.World.Facilities.TryGetSnapshot(selectedId, out var found) ? found : null;
            raid.ChooseTarget(target, ref mode, out var detail); status.text = detail;
        }

        // Selection is presentation state. Existing domain queries and commands remain authoritative.
        internal void InspectCharacter(string id, ref string mode)
        {
            SyncWorld();
            selectedId = id; selectedSubject = GridInspectionSubject.Worker;
            OpenInspection(ref mode);
        }

        internal void InspectHealth(string id, ref string mode)
        {
            SyncWorld();
            GridInspectionSubject subject;
            if (host.World.Construction.Workforce.TryReadWorker(id, out _)) subject = GridInspectionSubject.Worker;
            else
            {
                RefreshExternalChoices();
                if (!externalSubjects.TryGetValue(id, out subject)) return;
            }
            selectedId = id; selectedSubject = subject;
            OpenInspection(ref mode);
            toolbar.Q<Foldout>("body-inspector").value = true;
            toolbar.Q<Toggle>("medical-expanded").value = true;
            inspectionTabs.SelectPage("health");
            for (int i = 0; i < host.World.Bodies.GetPartCount(id); i++)
                if (host.World.Bodies.TryReadPart(id, i, out var part) && part.ParentId == null)
                { toolbar.Q<DropdownField>("body-part").value = part.Id; break; }
            toolbar.Q<Button>("facility-medical-start").Focus();
        }

        internal void RunMapCommand(CellCoord cell, string command)
        {
            if (!LocalExplorationVisibility.CanInspect(host.World,cell)) { status.text="현재 보이는 곳을 선택하세요."; return; }
            if (command != "facility-remove" && command != "facility-cancel") throw new ArgumentException("Unsupported map command.", nameof(command));
            SyncWorld(); SelectAt(cell, false);
            var kind = command == "facility-cancel" ? GridInspectionSubject.Site : GridInspectionSubject.Facility;
            foreach (var candidate in candidates)
                if (candidate.subject == kind)
                {
                    selectedSubject = kind; selectedId = candidate.id;
                    string operationMode = "select";
                    Choose(command, ref operationMode); return;
                }
            status.text = command == "facility-cancel" ? "취소할 건설·정비 현장이 없습니다." : "철거할 시설이 없습니다.";
        }

        internal bool InspectDoor(CellCoord cell, ref string mode)
        {
            if (host.Selection.LastClickWorld is not Vector3 point || !host.GetComponent<GridView>().TryPickDoor(point, out _)) return false;
            SyncWorld(); SelectAt(cell, false);
            if (selectedSubject != GridInspectionSubject.Door) return false;
            OpenInspection(ref mode); return true;
        }

        internal bool InspectingGround => selectedSubject == GridInspectionSubject.Ground;

        private bool TryReadSelectedGround(out GroundNodeSnapshot node)
        {
            node = default;
            if (!InspectingGround || !groundCell.HasValue) return false;
            var ground = host.World.Construction.Ground;
            if (selectedWildlifeId > 0)
            {
                if (!ground.TryReadWildlife(selectedWildlifeId, out node) ||
                    !LocalExplorationVisibility.CanInspect(host.World, node.Cell)) return false;
                groundCell = node.Cell;
                return true;
            }
            if (!LocalExplorationVisibility.CanInspect(host.World, groundCell.Value) || !ground.TryReadNode(groundCell.Value, out node)) return false;
            return node.Wildlife.Id == 0;
        }

        private static string WildlifeActivity(in GroundNodeSnapshot node) => node.Wildlife.Phase switch
        {
            _ when node.Wildlife.Mood == WildlifeMood.Dead && string.IsNullOrEmpty(node.Wildlife.Hunter) => node.OrderedUnits > 0 ? "도축 대기" : "도축 미지정",
            HuntPhase.Approach when node.Wildlife.Mood == WildlifeMood.Dead => "도축하러 이동 중",
            HuntPhase.Approach => "접근 중",
            HuntPhase.Aim => "조준 중",
            HuntPhase.Flight => "공격 진행 중",
            HuntPhase.Reel => "작살 회수 중",
            HuntPhase.Dress => "도축 중",
            _ when node.Wildlife.Mood == WildlifeMood.Dead => node.OrderedUnits > 0 ? "도축 대기" : "도축 미지정",
            _ => node.OrderedUnits > 0 ? "사냥 지정" : "미지정"
        };

        private static string WildlifeMoodLabel(WildlifeMood mood) => mood switch
        {
            WildlifeMood.Alert => "경계",
            WildlifeMood.Flee => "도주",
            WildlifeMood.Threat => "위협",
            WildlifeMood.Charge => "돌진",
            WildlifeMood.Recover => "숨 고르기",
            WildlifeMood.Dead => "사체 · 도축 대상",
            WildlifeMood.Hooked => "작살에 걸림",
            _ => "평온"
        };

        private static bool CanSplit(in GroundNodeSnapshot node) =>
            !node.ExcavatesTerrain && node.Wildlife.Id == 0 && node.Units - node.OrderedUnits > 1;

        private void OrderSelectedGround(bool cancel)
        {
            if (!InspectingGround || !groundCell.HasValue) return;
            var ground = host.World.Construction.Ground;
            nextRead = 0;
            if (cancel && selectedWildlifeId > 0)
            {
                status.text = ground.TryCancelHunt(selectedWildlifeId) ? string.Empty : "현재 이 작업 지시를 취소할 수 없습니다.";
                return;
            }
            if (!TryReadSelectedGround(out var node)) { status.text = "대상을 찾을 수 없습니다."; return; }
            if (cancel)
            {
                status.text = ground.TryCancelHarvest(node.Cell, !node.ExcavatesTerrain, node.ExcavatesTerrain)
                    ? string.Empty : "현재 이 지시를 취소할 수 없습니다.";
                return;
            }
            bool wildlife = node.Wildlife.Id > 0;
            bool ok;
            if (wildlife) ok = ground.TryOrderHunt(node.Wildlife.Id);
            else
            {
                int remaining = ground.OrderableHarvestUnits(node.Cell);
                int requested = CanSplit(node) && logistics.value ? units.value : remaining;
                if (remaining > 0 && (requested <= 0 || requested > remaining))
                {
                    status.text = $"1~{remaining}개까지 지정할 수 있습니다.";
                    return;
                }
                ok = remaining > 0 && (node.ExcavatesTerrain && host.World.Exploration != null
                    ? ground.TryRequestExcavationPlan(node.Cell)
                    : ground.TryOrderHarvest(node.Cell, requested));
            }
            if (ok) { status.text = string.Empty; return; }
            string reason = wildlife ? ground.HuntOrderBlockReason(node.Cell) : ground.HarvestWaitReason(node.Cell);
            status.text = string.IsNullOrEmpty(reason) ? "현재 이 작업을 지시할 수 없습니다." : reason;
        }

        private void RefreshGroundActions()
        {
            var ground = host.World.Construction.Ground;
            bool found = TryReadSelectedGround(out var node);
            bool wildlife = selectedWildlifeId > 0 && InspectingGround;
            bool planned = found && node.ExcavatesTerrain && ground.HasExcavationPlan(node.Cell);
            bool canOrder = found && !planned && node.Units > node.OrderedUnits;
            bool canCancel;
            if (wildlife)
                canCancel = found ? node.OrderedUnits > 0 : ground.TryReadWildlife(selectedWildlifeId, out var last) && last.OrderedUnits > 0;
            else canCancel = found && ground.CanCancelHarvest(node.Cell, !node.ExcavatesTerrain, node.ExcavatesTerrain);
            logistics.text = InspectingGround ? "수량 지정" : "물류 · 채취";
            logistics.style.display = facilityTabs != null && !InspectingGround || CharacterSelected || selectedSubject == GridInspectionSubject.Door ||
                InspectingGround && !(found && CanSplit(node)) ? DisplayStyle.None : DisplayStyle.Flex;
            groundHarvest.style.display = canOrder ? DisplayStyle.Flex : DisplayStyle.None;
            groundHarvestCancel.style.display = canCancel ? DisplayStyle.Flex : DisplayStyle.None;
            if (canCancel) GridCommandTiles.SetLabel(groundHarvestCancel, wildlife ? found && node.Wildlife.Mood == WildlifeMood.Dead ? "도축 취소" : "사냥 취소" : "지시 취소");
            if (!canOrder) return;

            string tool = node.ExcavatesTerrain ? "excavate" : orderGroups.Resolve(node.DefinitionId, node.OrderGroup, wildlife).Tool;
            var (label, icon) = wildlife && node.Wildlife.Mood == WildlifeMood.Dead
                ? ("도축", "meat") : GridWorkOrderGroups.Command(tool);
            GridCommandTiles.Decorate(groundHarvest, label, icon);
            groundHarvest.tooltip = wildlife ? node.Wildlife.Mood == WildlifeMood.Dead
                ? "요리와 의학 숙련도에 따라 사체를 손질합니다." : "사냥 · 활 또는 작살을 사용하는 원거리 작업" : string.Empty;
            groundHarvest.SetEnabled(wildlife ? ground.HuntOrderBlockReason(node.Cell).Length == 0 :
                ground.OrderableHarvestUnits(node.Cell) > 0);
        }

        internal bool InspectCell(CellCoord cell, ref string mode)
        {
            SyncWorld(); SelectAt(cell, false);
            if (candidates.Count == 0)
            {
                if (open) Choose("facility-close", ref mode);
                return false;
            }
            OpenInspection(ref mode);
            return true;
        }

        internal bool InspectFacility(string id,CellCoord cell,ref string mode)
        {
            if(string.IsNullOrEmpty(id) || !host.World.Facilities.TryGetSnapshot(id,out _) ||
                !LocalExplorationVisibility.CanInspect(host.World,cell))return false;
            SyncWorld();SelectAt(cell,false);
            foreach(var candidate in candidates)
                if(candidate.subject==GridInspectionSubject.Facility && candidate.id==id)
                {
                    selectedSubject=candidate.subject;selectedId=candidate.id;
                    OpenInspection(ref mode);return true;
                }
            return false;
        }

        private void OpenInspection(ref string mode)
        {
            open = true; mode = "facility-inspect";
            toolbar.EnableInClassList("industry-active", true);
            toolbar.EnableInClassList("map-tools-open", false);
            host.GetComponent<GridView>().ShowMapTools(false);
            panel.EnableInClassList("chosen", true);
            constructionOptions.value = false;
            toolbar.Q<Foldout>("selection-details").value = false;
            status.text = string.Empty; nextRead = 0; Refresh();
        }

        private string GroundSummary(CellCoord cell, out string facts)
        {
            facts = null;
            var ground = host.World.Construction.Ground;
            var info = new StringBuilder();
            if (TryReadSelectedGround(out var node))
            {
                string name = host.Definition.Content.HarvestDisplayName(node.DefinitionId);
                string itemName = host.Definition.ItemDisplayName(node.Item);
                info.Append(name);
                if (node.Wildlife.Id > 0)
                {
                    var animal = node.Wildlife;
                    info.Append("  ·  ").Append(WildlifeMoodLabel(animal.Mood));
                    if (animal.Mood != WildlifeMood.Dead) info.Append("  ·  체력 ").Append(animal.Health.ToString("0.#"));
                    info.Append('\n').Append(itemName).Append("  최대 ").Append(node.Units).Append("개");
                    if (node.OrderedUnits > 0 || animal.Phase != HuntPhase.None)
                    {
                        info.Append('\n').Append(WildlifeActivity(node));
                        if (!string.IsNullOrEmpty(animal.Hunter)) info.Append("  ·  ").Append(host.World.CharacterDisplayName(animal.Hunter));
                    }
                    string reason = node.OrderedUnits > 0 || animal.Phase != HuntPhase.None
                        ? animal.Reason : ground.HuntOrderBlockReason(node.Cell);
                    if (!string.IsNullOrEmpty(reason)) info.Append('\n').Append(reason);
                    return info.ToString();
                }
                if (node.ExcavatesTerrain)
                {
                    if (itemName == name) info.Clear();
                    else info.Append("  ·  ");
                    info.Append("굴착 시 ").Append(itemName);
                }
                else if (itemName != name) info.Append("  ·  ").Append(itemName);
                info.Append(" ×").Append(node.Units);
                if (node.OrderedUnits > 0)
                    info.Append(node.OrderedUnits == node.Units ? "  ·  지정됨" : $"  ·  {node.OrderedUnits}개 지정");
                else if (node.ExcavatesTerrain && ground.HasExcavationPlan(cell)) info.Append("  ·  계획됨");
                if (node.GrowthRemaining > 0)
                {
                    if (node.OrderedUnits > 0) info.Append("\n채취 지시 중 재생 정지");
                    else info.Append("\n재생까지 ").Append(Math.Ceiling(node.GrowthRemaining)).Append("초");
                }
                string wait = ground.HarvestWaitReason(cell);
                if (!string.IsNullOrEmpty(wait)) info.Append('\n').Append(wait);
            }
            else if (selectedWildlifeId > 0) return $"마지막 목격 {cell} · 현재 보이지 않음";

            var piles = ground.ReadPilesAt(cell);
            int headingLength = info.Length;
            for (int i = 0; i < piles.Count; i++)
            {
                var pile = piles[i];
                if (info.Length > 0) info.Append('\n');
                info.Append("바닥  ·  ").Append(host.Definition.ItemDisplayName(pile.Item)).Append(" ×").Append(pile.Inventory.Count(pile.Item));
                int reserved = pile.Inventory.UsableCount(pile.Item) - pile.Inventory.Available(pile.Item);
                if (reserved > 0) info.Append("  ·  예약 ").Append(reserved);
                if (headingLength == 0) headingLength = info.Length;
            }
            return info.Length == 0 ? "비어 있음" : SplitSummary(info, headingLength, out facts);
        }

        // Lists grow with the world. Only the heading stays outside the scroll viewport.
        private static string SplitSummary(StringBuilder text, int headingLength, out string facts)
        {
            int start = headingLength;
            if (start < text.Length && text[start] == '\n') start++;
            facts = start < text.Length ? text.ToString(start, text.Length - start) : null;
            return text.ToString(0, headingLength);
        }

        private void AppendFacilityReadings(Action<string, string> add, in FacilitySnapshot facility)
        {
            var definition = facility.Definition;
            if (definition.HasPowerPort)
            {
                if (definition.Generation > 0) add("발전 용량", definition.Generation.ToString());
                if (definition.Demand > 0)
                {
                    add("필요 전력", definition.Demand.ToString());
                    add("공급률", $"{Mathf.RoundToInt(facility.PowerFraction * 100)}%");
                }
                else if (definition.Generation == 0)
                    add(null, facility.Operational ? "송전 가능" : "송전 중지");
            }
            if (definition.FluidCapacity > 0 && definition.Transport is not (TransportRole.Pipe or TransportRole.PipeSorter))
                AppendTank("저장량", facility.FluidKind, facility.FluidUnits, definition.FluidCapacity);
            foreach (var tank in facility.Reservoirs)
                AppendTank(tank.Label, tank.Kind, tank.Units, tank.Capacity);

            void AppendTank(string label, string kind, int units, int capacity) =>
                add(label, $"{units} / {capacity} ({(units == 0 ? "비어 있음" : host.Definition.ItemDisplayName(kind))})");
        }

        internal void UpdateDetails(bool dismiss) => inspectionDetails.Update(dismiss, CurrentSelection);

        private void OpenDetails()
        {
            if (host.GameplayBlocked || selectedWorld != host.World || !Inspecting || selectedId == null) return;
            if (inspectionTabs.ShowingResident && host.World.Construction.Workforce.TryReadWorker(selectedId, out _))
                inspectionDetails.OpenResident(CurrentSelection);
            else if (selectedSubject == GridInspectionSubject.Facility && host.World.Facilities.TryGetSnapshot(selectedId, out var facility))
            {
                bedAssignments.Refresh(facility);
                ShowBuildingDetails(facility);
            }
            else if (selectedSubject == GridInspectionSubject.Site) ShowBuildingDetails(default);
        }

        private void ShowBuildingDetails(in FacilitySnapshot facility)
        {
            var fields = new List<(string label, string value)>();
            var name = BuildingSummary(facility, out _, out var definition, fields);
            if (definition != null)
                inspectionDetails.OpenFacility(CurrentSelection, name, definition, buildPalette.Illustration(definition.Id), fields, facility);
        }

        private string SelectionSummary(in FacilitySnapshot facility, out string facts, out FacilityDefinition inspectedBuilding)
        {
            inspectedBuilding = facility.Definition;
            facts = null;
            var world = host.World;
            if (selectedSubject == GridInspectionSubject.Door && selectedDoor.HasValue)
            {
                var state = world.Construction.TryReadBoundaryIntegrity(selectedDoor.Value, out var integrity) && integrity.Broken
                    ? "파괴됨" : world.Grid.GetBoundary(selectedDoor.Value).Kind == BoundaryKind.OpenDoor ? "열림" : "닫힘";
                facts = "상태  " + state;
                return "문";
            }
            if (selectedSubject == GridInspectionSubject.Worker && toolbar.parent.ClassListContains("play-hud"))
                return string.Empty;
            if (selectedSubject == GridInspectionSubject.Worker && world.Construction.Workforce.TryReadWorker(selectedId, out var worker))
            {
                var text = new StringBuilder("· ").Append(characters.CurrentAction(worker));
                if (world.Construction.Workforce.TryReadCarryLoad(selectedId, out long carried, out long limit))
                    text.Append($"  ·  무게 {carried / 1000d:0.##} / {limit / 1000d:0.##} kg");
                if (worker.Bag.Total > 0) facts = "소지품  " + DescribeInventory(worker.Bag);
                return text.ToString();
            }
            if (facility.Definition != null || selectedSubject == GridInspectionSubject.Site)
                return BuildingSummary(facility, out facts, out inspectedBuilding);
            if (CharacterSelected) return "· " + (selectedSubject == GridInspectionSubject.Customer ? "손님" : selectedSubject == GridInspectionSubject.Prisoner ? "수감자" : "침입자");
            if (InspectingGround && groundCell.HasValue) return GroundSummary(groundCell.Value, out facts);
            if (selectedSubject == GridInspectionSubject.Supply) return "적재 구역";
            return "건설";
        }

        private string BuildingSummary(in FacilitySnapshot facility, out string facts, out FacilityDefinition building,
            List<(string label, string value)> details = null)
        {
            var world = host.World;
            var text = details == null ? new StringBuilder() : null;
            building = facility.Definition;
            facts = null;
            // Share the readings without parsing or reformatting the compact inspector's text.
            void Add(string label, string value)
            {
                if (details != null) { details.Add((label, value)); return; }
                if (text.Length > 0) text.Append('\n');
                if (label != null) text.Append(label).Append("  ");
                text.Append(value);
            }

            if (building != null)
            {
                string name = FacilityLabel(building.Id);
                if (facility.Ruined) Add("상태", "잔해");
                else if ((building.SupportsStageUpgrade || building.CoreCapacity > 0) && world.Research.CurrentStage != null)
                {
                    string level = world.Research.CurrentStage.Label;
                    Add(details == null ? null : "단계", level.StartsWith(name + " ", StringComparison.Ordinal) ? level.Substring(name.Length + 1) : level);
                }
                else if (facilityTabs == null && building.HasPowerPort)
                    Add("전력", facility.PowerFraction.ToString("P0"));
                if (building.FrameMaterialId is string frameMaterial)
                    Add("재질", host.Definition.ItemDisplayName(frameMaterial));
                if (building.CoreCapacity > 0)
                    Add("체력", $"{facility.CoreHealth}/{building.CoreCapacity}");
                else if (building.Durability is { } durability)
                    Add("내구도", $"{facility.Durability:0.#} / {durability.Capacity:0.#}");
                if (bedAssignments.IsSleepingPlace)
                {
                    if (details != null) Add("사용자", bedAssignments.UserSummary);
                }
                else
                {
                    if (building.Seats > 0) Add("사용", $"{facility.OccupiedSeats}/{building.Seats}");
                    if (facility.Inventory.Capacity > 0)
                    {
                        if (details != null) Add("재고", $"{facility.Inventory.Total} / {facility.Inventory.Capacity}");
                        else if (facilityTabs == null || !GridFacilityInspectionTabs.HasStock(facility))
                            Add("재고", DescribeInventory(facility.Inventory));
                    }
                }
                if (facilityTabs != null) AppendFacilityReadings(Add, facility);
                if (facility.Immersed) Add(null, "침수로 가동 중단");
                var changes = world.Facilities.RecentStateChanges;
                for (int i = changes.Count - 1, shown = 0; i >= 0 && shown < 3; i--)
                {
                    var change = changes[i];
                    if (change.FacilityId != facility.Id) continue;
                    var message = change.Kind == FacilityStateChangeKind.ImmersionStopped ? "침수로 가동 중단" : "배수 후 가동 복구";
                    Add(null, $"{change.Time:0.#}초 · {message}");
                    shown++;
                }
                if (text?.Length > 0) facts = text.ToString();
                return name;
            }
            foreach (var site in world.Construction.SiteSnapshots)
            {
                if (site.Id != selectedId) continue;
                building = site.Definition as FacilityDefinition;
                if (building?.FrameMaterialId is string materialId)
                    Add("재질", host.Definition.ItemDisplayName(materialId));
                Add("시공", $"{GridBuildMaterials.FormatWork(site.WorkDone)} / {GridBuildMaterials.FormatWork(site.WorkRequired)}");
                foreach (string material in site.MaterialItems)
                {
                    int missing = site.RemainingNeed(material);
                    if (missing <= 0) continue;
                    int assigned = world.Construction.Workforce.AssignedUnits(site.Id, material);
                    var assignment = assigned > 0 ? $"운반 배정 {assigned}개" : "운반 미배정";
                    Add("미도착 자재", $"{host.Definition.ItemDisplayName(material)} {missing}개 · {assignment}");
                }
                facts = text?.ToString();
                return site.Definition is BoundaryConstructionDefinition boundary ? boundary.DisplayName : FacilityLabel(site.Definition.Id);
            }
            return "건설";
        }

        private void SelectAt(CellCoord? cell, bool cycle, bool demandDestinationOnly = false)
        {
            if (cell.HasValue && !LocalExplorationVisibility.CanInspect(host.World,cell.Value)) cell=null;
            candidates.Clear(); doorCandidates.Clear(); selectedDoor = null;
            groundCell = cell;
            selectedWildlifeId = 0;
            if (!demandDestinationOnly && host.Selection.LastClickWorld is Vector3 point &&
                cell.HasValue && host.Coordinates.WorldToCell(point).Equals(cell.Value) && host.GetComponent<GridView>().TryPickDoor(point, out var door))
            {
                const string key = "door"; doorCandidates.Add(key, door); candidates.Add((GridInspectionSubject.Door, key));
            }
            if (cell.HasValue && host.World.Grid.Contains(cell.Value))
            {
                var placements = host.World.Grid.GetPlacements(cell.Value);
                for (int i = placements.Count - 1; i >= 0; i--)
                {
                    string id = placements[i].Id;
                    bool selectable = demandDestinationOnly
                        ? host.World.Facilities.CanRequestStock(id, item.value, target.value)
                        : host.World.Facilities.TryGetSnapshot(id, out _);
                    if (selectable) candidates.Add((GridInspectionSubject.Facility, id));
                }
                if (!demandDestinationOnly)
                {
                    var construction = host.World.Construction;
                    foreach (var site in construction.SiteSnapshots) if (site.Cell == cell.Value) candidates.Add((GridInspectionSubject.Site, site.Id));
                    foreach (var supply in construction.SupplySnapshots)
                        if (supply.IsStockpile && supply.Cell == cell.Value) candidates.Add((GridInspectionSubject.Supply, supply.Id));
                    var ground = construction.Ground;
                    if (ground.TryReadNode(cell.Value, out var staticGround) && staticGround.Wildlife.Id == 0 || ground.ReadPilesAt(cell.Value).Count > 0)
                        candidates.Add((GridInspectionSubject.Ground, null));
                    facilityView ??= host.GetComponent<GridFacilityView>();
                    long clickedWildlife=0;
                    if (host.Selection.LastClickWorld is Vector3 wildlifePoint && host.Coordinates.WorldToCell(wildlifePoint).Equals(cell.Value) &&
                        facilityView.TryPickWildlife(wildlifePoint,out var pickedWildlife))
                        clickedWildlife=pickedWildlife;
                    else if (ground.TryReadWildlifeAt(cell.Value,out var atWildlife)) clickedWildlife=atWildlife.Wildlife.Id;
                    if (clickedWildlife>0 && ground.TryReadWildlife(clickedWildlife,out var visibleWildlife) &&
                        LocalExplorationVisibility.CanInspect(host.World,visibleWildlife.Cell))
                        candidates.Insert(0,(GridInspectionSubject.Ground,"wild:"+clickedWildlife));
                    var workers = construction.Workforce.WorkerSnapshots;
                    for (int i = 0; i < workers.Count; i++)
                    {
                        var worker = workers[i];
                        var marker = facilityView.GetDisplayedWorkerPosition(worker, i);
                        if (Mathf.FloorToInt(marker.x) == cell.Value.X && Mathf.FloorToInt(marker.y) == cell.Value.Y)
                            candidates.Add((GridInspectionSubject.Worker, worker.Id));
                    }
                    var customers = host.World.Shops.Customers;
                    for (int i = 0; i < customers.Count; i++)
                    {
                        var customer = customers[i];
                        var marker = facilityView.GetDisplayedCustomerPosition(customer);
                        if (Mathf.FloorToInt(marker.x) == cell.Value.X && Mathf.FloorToInt(marker.y) == cell.Value.Y)
                            candidates.Add((GridInspectionSubject.Customer, customer.CharacterId));
                    }
                    var defense = host.World.Defense;
                    var prisoners = host.World.Captivity.Prisoners;
                    for (int i = 0; i < prisoners.Count; i++)
                    {
                        var prisoner = prisoners[i];
                        var marker = facilityView.GetDisplayedPrisonerPosition(prisoner, i);
                        if (Mathf.FloorToInt(marker.x) == cell.Value.X && Mathf.FloorToInt(marker.y) == cell.Value.Y)
                            candidates.Add((GridInspectionSubject.Prisoner, prisoner.CharacterId));
                    }
                    for (int i = 0; i < defense.ActiveCount; i++)
                    {
                        var raider = defense.ReadInvader(i);
                        if (Mathf.FloorToInt(raider.X + .5f) == cell.Value.X && Mathf.FloorToInt(raider.Y + .5f) == cell.Value.Y)
                            candidates.Add((GridInspectionSubject.Invader, raider.CharacterId));
                    }
                }
            }
            int index = cycle ? candidates.IndexOf((selectedSubject, selectedId)) + 1 : 0;
            if (candidates.Count == 0) { selectedId = null; selectedSubject = GridInspectionSubject.Facility; return; }
            (selectedSubject, selectedId) = candidates[index % candidates.Count];
            if (InspectingGround) logistics.SetValueWithoutNotify(false);
            if (InspectingGround && selectedId != null && selectedId.StartsWith("wild:",StringComparison.Ordinal) &&
                long.TryParse(selectedId.Substring(5),out var pickedId))
            {
                selectedWildlifeId = pickedId;
                TryReadSelectedGround(out _);
            }
            if (selectedSubject == GridInspectionSubject.Door) selectedDoor = doorCandidates[selectedId];
        }

        private string DescribeConstruction()
        {
            var construction = host.World.Construction;
            pauseResident.text = "Pause resident";
            if (selectedSubject == GridInspectionSubject.Prisoner && host.World.Captivity.TryRead(selectedId, out var prisoner))
                return prisoner.IsEating
                    ? $"수감자 {prisoner.CharacterId} · 식사 중 {prisoner.MealElapsed:0.0}/{prisoner.MealDuration:0.0}초 · {prisoner.PrisonId} · 현재 칸 {prisoner.Cell}"
                    : $"{(prisoner.InTransit ? "호송 중" : "수감자")} {prisoner.CharacterId} · {prisoner.PrisonId} · 현재 칸 {prisoner.Cell}";
            if (selectedSubject == GridInspectionSubject.Invader)
            {
                var defense = host.World.Defense;
                for (int i = 0; i < defense.ActiveCount; i++)
                {
                    var raider = defense.ReadInvader(i);
                    if (raider.CharacterId != selectedId) continue;
                    string objective = raider.ObjectiveId != null ? $" | {raider.ObjectiveId}" : string.Empty;
                    string load = raider.CargoUnits > 0 ? $" | carrying {raider.CargoUnits} {raider.CargoItem}" : string.Empty;
                    return $"Invader {raider.Id} · {selectedId}{objective} | {raider.Activity} | Readiness {raider.Readiness:P0}{(raider.IsDowned ? " · Downed" : "")}{load}";
                }
                return $"Invader {selectedId} is no longer active.";
            }
            if (selectedSubject == GridInspectionSubject.Customer)
            {
                foreach (var customer in host.World.Shops.Customers)
                    if (customer.CharacterId == selectedId)
                    {
                        string activity = customer.ActivityLabel ?? customer.Phase switch
                        {
                            ShopPhase.ToMealPickup => "음식 받으러 이동",
                            ShopPhase.ToDiningTable => "식탁으로 이동",
                            ShopPhase.ToCheckout => "계산대로 이동",
                            ShopPhase.Waiting => "계산 대기",
                            ShopPhase.Paying => "계산 중",
                            ShopPhase.Eating => "식사 중",
                            ShopPhase.AwaitingMeal => "음식 대기",
                            ShopPhase.Leaving => "퇴장",
                            ShopPhase.ToShelf => "진열대로 이동",
                            ShopPhase.Browsing => "상품 구경",
                            ShopPhase.Picking => "상품 수령",
                            _ => throw new InvalidOperationException("Unknown customer phase.")
                        };
                        if (customer.ExperienceId != null && host.World.Customs.TryReadObservation(selectedId, out var watching))
                            activity = $"{watching.Label} · {watching.Elapsed:0.0}/{watching.Duration:0.0}초";
                        return $"Visitor {customer.Id} · {selectedId} | {activity} | wallet {customer.Wallet} | basket {customer.BasketUnits}";
                    }
                return $"Visitor {selectedId} has departed.";
            }
            if (InspectingGround && groundCell.HasValue) return $"바닥 {groundCell.Value}";
            if (selectedSubject == GridInspectionSubject.Site)
                foreach (var site in construction.SiteSnapshots)
                    if (site.Id == selectedId)
                    {
                        var info = new StringBuilder(site.IsCancelled ? "Cancelled " : "Worksite: ").Append(site.Definition.Id)
                            .Append(' ').Append(site.Cell).Append($" | work {site.WorkDone:0.0}/{site.WorkRequired:0.0}");
                        var stage = site.CurrentStage;
                        info.Append(" | stage ").Append(stage.Id);
                        if (stage.RequiredSkills.Count > 0) info.Append(" | skills ").Append(string.Join(", ", stage.RequiredSkills));
                        foreach (string material in site.MaterialItems)
                        {
                            int assigned = construction.Workforce.AssignedUnits(site.Id, material);
                            info.Append("\n").Append(host.Definition.ItemDisplayName(material)).Append(": 현장 ").Append(site.Delivered.Count(material))
                                .Append("개 · 소비 ").Append(site.Consumed(material)).Append("개 · 미도착 ").Append(site.RemainingNeed(material)).Append("개");
                            info.Append(assigned>0 ? " · 운반 배정 "+assigned+"개" : " · 운반 미배정");
                        }
                        if(!site.IsCancelled)
                        {
                            int builders=0,approaching=0;
                            foreach(var builder in construction.Workforce.WorkerSnapshots)
                                if(builder.SiteId==site.Id && !builder.Paused)
                                { if(builder.Stage==ConstructionWorkerStage.Building)builders++;else approaching++; }
                            if(builders+approaching>0)info.Append("\n작업자 배정: 시공 ").Append(builders).Append("명 · 이동/준비 ").Append(approaching).Append("명");
                            else info.Append("\n시공자 배정 대기");
                        }
                        return info.ToString();
                    }
            if (selectedSubject == GridInspectionSubject.Supply)
                foreach (var supply in construction.SupplySnapshots)
                    if (supply.Id == selectedId) return $"Stockpile {supply.Cell} | " + DescribeInventory(supply.Inventory);
            if (selectedSubject == GridInspectionSubject.Worker && construction.Workforce.TryReadWorker(selectedId, out var worker))
            {
                pauseResident.text = worker.Paused ? "Resume resident" : "Pause resident";
                toolbar.Q<Button>("facility-dispatch").text = worker.ExternalDispatch ? "Automatic work" : "Manual orders";
                bool enrolled = host.World.Residents.TryRead(worker.Id, out var resident);
                routine.text = enrolled ? "Stop routine" : "Start routine";
                string work = worker.Escorting ? "포로 호송" : worker.Paused ? "paused" : worker.Stage switch
                {
                    ConstructionWorkerStage.ToSupply => "collecting " + worker.Item,
                    ConstructionWorkerStage.ToSite => "delivering " + worker.Item,
                    ConstructionWorkerStage.ToRestockSupply => "collecting " + worker.Item + " for replenishment",
                    ConstructionWorkerStage.ToRestockDestination => "restocking " + worker.Item,
                    ConstructionWorkerStage.Building => "assigned to build",
                    ConstructionWorkerStage.ToRecovery => "recovering materials",
                    ConstructionWorkerStage.Returning => "returning materials",
                    ConstructionWorkerStage.Harvesting => $"harvesting {worker.Item} at {worker.GroundPickupCell}",
                    ConstructionWorkerStage.GroundPickup => $"collecting loose {worker.Item} at {worker.GroundPickupCell}",
                    ConstructionWorkerStage.GroundDeposit => $"hauling {worker.Item} to storage",
                    _ => "idle"
                };
                var description = new StringBuilder().Append(worker.Id).Append(' ').Append(worker.Cell)
                    .Append(" | ").Append(work).Append(" | carrying ").Append(DescribeInventory(worker.Bag));
                if (host.World.Customs.TryReadPractice(worker.Id, out var practice))
                    description.Append($" | {practice.Label} · {practice.Elapsed:0.0}/{practice.Duration:0.0}초");
                if (host.World.Shops.TryReadAssignedCheckout(worker.Id, out var checkout) &&
                    host.World.Shops.TryReadShopRoom(checkout, out var shopRoom))
                    description.Append($" | cashier at {checkout} in Room {shopRoom.RoomId}");
                if (enrolled)
                {
                    description.Append(host.World.Residents.IsFreeTime ? " | free time" : " | work time")
                        .Append(" | intent ").Append(resident.ActivityId ?? "choosing activity")
                        .Append(" | action ").Append(worker.Escorting ? "포로 호송" : resident.Action);
                    description.Append($" | mood {resident.Mood:P0}");
                    if (resident.MoodCause != null) description.Append(" | mood cause ").Append(resident.MoodCause)
                        .Append(" | effects ").Append(resident.MoodEffectCount);
                    if (resident.FixationCause != null) description.Append(" | fixation: ").Append(resident.FixationCause);
                    if (resident.SelfCareStatus != null) description.Append(" | ").Append(resident.SelfCareStatus);
                    if (resident.EvacuationDestination.HasValue)
                        description.Append(" | refuge ").Append(resident.EvacuationDestination.Value);
                    if (!string.IsNullOrEmpty(resident.TargetId)) description.Append(" | target ").Append(resident.TargetId);
                    if (!string.IsNullOrEmpty(resident.PartnerId))
                        description.Append(" | with ").Append(resident.PartnerId).Append(" (affinity ")
                            .Append(host.World.Residents.AffinityBetween(worker.Id, resident.PartnerId)).Append(')');
                    var residents = host.World.Residents;
                    if (residents.TryReadPartnership(worker.Id, out var partner, out var stage))
                    {
                        string status = stage switch
                        {
                            Relationships.PartnershipStage.Dating => "연애 상대",
                            Relationships.PartnershipStage.Married => "배우자",
                            _ => throw new System.ArgumentOutOfRangeException(nameof(stage))
                        };
                        description.Append(" | ").Append(status).Append(' ').Append(partner);
                    }
                    if (residents.TryReadHousehold(worker.Id, out var household))
                        description.Append(" | 가구원 ").Append(string.Join(", ", residents.GetHouseholdMembers(household)));
                    for (int i = 0; i < residents.NeedCount; i++)
                    {
                        string needId = residents.GetNeedId(i);
                        if (residents.TryReadSatisfaction(worker.Id, needId, out double satisfaction))
                            description.Append(" | ").Append(needId).Append(" fulfilled ").Append(satisfaction.ToString("P0"));
                    }
                    description.Append($" | meals {resident.Meals} | games {resident.PlaySessions} | jobs ordered {resident.WorkOrders}");
                }
                return description.ToString();
            }
            return "Select a worksite, stockpile, resident or completed facility.";
        }



        private string ExternalLabel(string id) => id != null && externalSubjects.TryGetValue(id, out var subject)
            ? (subject == GridInspectionSubject.Invader ? "침입자 · " : subject == GridInspectionSubject.Prisoner ? "포로 · " : "고객 · ") + host.World.CharacterDisplayName(id) : host.World.CharacterDisplayName(id);

        private void RefreshExternalChoices()
        {
            var shop = host.World.Shops;
            var defense = host.World.Defense;
            var prisoners = host.World.Captivity.Prisoners;
            var roster = (shop.TotalAdmitted, shop.Customers.Count, defense.Entered, defense.ActiveCount, prisoners.Count);
            long knowledgeRevision=host.World.Exploration?.Revision ?? -1;
            if (externalRoster == roster && externalKnowledgeRevision==knowledgeRevision &&
                externalShopRevision==shop.Revision && externalDefenseRevision==defense.Revision) return;
            externalRoster = roster;externalKnowledgeRevision=knowledgeRevision;
            externalShopRevision=shop.Revision;externalDefenseRevision=defense.Revision;
            externalCandidates.Clear();
            foreach (var guest in shop.Customers)
                if(LocalExplorationVisibility.CanInspect(host.World,guest.Cell))
                    externalCandidates.Add((guest.CharacterId,GridInspectionSubject.Customer));
            for (int i = 0; i < defense.ActiveCount; i++)
            {
                var invader=defense.ReadInvader(i);
                if(host.World.Exploration==null || host.World.TryReadActorCell(invader.CharacterId,out var cell) &&
                    LocalExplorationVisibility.CanInspect(host.World,cell))
                    externalCandidates.Add((invader.CharacterId,GridInspectionSubject.Invader));
            }
            foreach (var prisoner in prisoners) externalCandidates.Add((prisoner.CharacterId,GridInspectionSubject.Prisoner));
            bool unchanged=externalChoice.choices.Count==externalCandidates.Count && externalSubjects.Count==externalCandidates.Count;
            for(int i=0;unchanged && i<externalCandidates.Count;i++)
            {
                var candidate=externalCandidates[i];
                unchanged=externalChoice.choices[i]==candidate.id && externalSubjects.TryGetValue(candidate.id,out var subject) && subject==candidate.subject;
            }
            externalPicker.style.display = externalCandidates.Count == 0 ? DisplayStyle.None : DisplayStyle.Flex;
            if(unchanged)return;
            var choices = new List<string>(externalCandidates.Count);
            externalSubjects.Clear();
            foreach(var candidate in externalCandidates)
            {
                externalSubjects.Add(candidate.id,candidate.subject);choices.Add(candidate.id);
            }
            GridSandboxTools.SetChoices(externalChoice, choices);
        }




        private string DescribeInventory(InventorySnapshot inventory)
        {
            var info = new StringBuilder().Append(inventory.Total).Append('/').Append(inventory.Capacity);
            for (int i = 0; i < inventory.StackCount; i++)
            {
                var stack = inventory.GetStack(i);
                info.Append("  ").Append(host.Definition.ItemDisplayName(stack.Item)).Append(' ').Append(stack.Count);
                if (stack.Count > stack.Usable) info.Append(" (부패 ").Append(stack.Count - stack.Usable).Append(')');
                int reserved = stack.Usable - stack.Available;
                if (reserved > 0) info.Append(" (예약 ").Append(reserved).Append(')');
            }
            return info.ToString();
        }

        private void AppendFoodDetails(StringBuilder info, in FacilitySnapshot facility)
        {
            if (facility.FoodLotCount == 0) return;
            bool known = host.World.Environment.Query.TryGetValue(DungeonStory.World.Environment.EnvironmentChannels.Temperature, facility.Cell, out float temperature);
            var key = (facility.Id, facility.Inventory.Revision, (int)Time.unscaledTime, known ? temperature : float.NaN);
            if (shownFood != key)
            {
                shownFood = key;
                var text = new StringBuilder();
                text.Append(" | 보관 온도 ").Append(known ? temperature.ToString("0.#") + "℃" : "조회 불가");
                for (int i = 0; i < facility.FoodLotCount; i++)
                {
                    if (!host.World.Facilities.TryReadFoodLot(facility.Id, i, out var lot)) continue;
                    text.Append(" | ").Append(lot.Item).Append(' ').Append(lot.Units).Append("개 · ");
                    if (lot.Spoiled) text.Append("부패");
                    else if (double.IsPositiveInfinity(lot.RemainingSeconds)) text.Append("현재 온도에서 보존");
                    else text.Append("예상 ").Append(lot.RemainingSeconds.ToString("0")).Append("게임초 남음");
                    if (lot.ReservedUnits > 0) text.Append(" · 예약 ").Append(lot.ReservedUnits);
                }
                foodDetails = text.ToString();
            }
            info.Append(foodDetails);
        }

        private void SyncWorld()
        {
            if (ReferenceEquals(host.World, selectedWorld)) return;
            selectedWorld = host.World;
            plannedSiteId = null;
            rotation = 0;
            selectedWildlifeId = 0;
            externalRoster = null;
            characters.ResetWorld();
            inspectionTabs.Hide();
            inspectionDetails.ShowButton(false, false);
            facilityTabs?.Hide();
            HideShelfSettings();
            dining.Hide();
            production.Hide();
            upgrade.Hide();
            cultivation.Hide();
            cooling.Hide();
            drainage.Hide();
            furnishings.Hide();
            trapTuning.Hide();
            maintenance.Hide();
            displayedUnlockCount = -1;
            invasionEntry = null;
            raid.ResetWorld();
            RefreshDefinitions();
            sampledEjectorRevision = -1;
            ejectorId = null;
            selectedId = null;
            SelectAt(host.Selection.SelectedCell, false);
            nextRead = 0;
        }

        private void ValidateObservedCharacterSelection()
        {
            if(selectedSubject==GridInspectionSubject.Customer && host.World.Residents.TryRead(selectedId,out _))
                selectedSubject=GridInspectionSubject.Worker;
            if(host.World.Exploration==null)return;
            if(selectedSubject==GridInspectionSubject.Customer)
            {
                foreach(var guest in host.World.Shops.Customers)
                    if(guest.CharacterId==selectedId && LocalExplorationVisibility.CanInspect(host.World,guest.Cell))return;
                SelectAt(null,false);nextRead=0;
            }
            else if(selectedSubject==GridInspectionSubject.Invader &&
                (!host.World.TryReadActorCell(selectedId,out var cell) || !LocalExplorationVisibility.CanInspect(host.World,cell)))
            { SelectAt(null,false);nextRead=0; }
        }

        private void RefreshCharacterPage(string page)
        {
            ValidateObservedCharacterSelection();
            characters.Refresh(CurrentSelection, page);
            characters.RefreshOverview(inspectionTabs.ShowingResident);
            if (page == "social") sleeping.Refresh(host.World, selectedSubject == GridInspectionSubject.Worker ? selectedId : null);
            if (page == "info")
            {
                bool residentInfo = characters.RefreshInfo(inspectionTabs.ShowingResident);
                membership.Refresh(host.World, CharacterSelected && !residentInfo ? selectedId : null, selectedSubject == GridInspectionSubject.Invader);
            }
        }

        public void Refresh()
        {
            if (!open) return;
            SyncWorld();
            ValidateObservedCharacterSelection();
            if (InspectingGround && selectedWildlifeId > 0) TryReadSelectedGround(out _);
            if (!CharacterSelected && (!InspectingGround || selectedWildlifeId == 0) && groundCell.HasValue && !LocalExplorationVisibility.CanInspect(host.World,groundCell.Value))
            { SelectAt(null,false);nextRead=0; }
            if (shownDefinitionCount != host.World.Facilities.Definitions.Count ||
                harvestSource.choices.Count != host.World.Construction.Ground.HarvestDefinitions.Count) RefreshDefinitions();
            if (Time.unscaledTime < nextRead) return;
            nextRead = Time.unscaledTime + .2f;
            if (selectedSubject == GridInspectionSubject.Customer && host.World.Residents.TryRead(selectedId, out _))
                selectedSubject = GridInspectionSubject.Worker;
            if (selectedSubject == GridInspectionSubject.Door && selectedDoor.HasValue)
            {
                var kind = host.World.Grid.GetBoundary(selectedDoor.Value).Kind;
                if (kind != BoundaryKind.OpenDoor && kind != BoundaryKind.ClosedDoor &&
                    !(host.World.Construction.TryReadBoundaryIntegrity(selectedDoor.Value,out var integrity) && integrity.Broken))
                { selectedDoor = null; selectedId = null; selectedSubject = GridInspectionSubject.Facility; }
            }
            if (facilityTabs == null && toolbar.parent.ClassListContains("play-hud"))
                facilityTabs = new GridFacilityInspectionTabs(host, toolbar, maintenance.Options);
            FacilitySnapshot n = default;
            bool hasFacility = selectedId != null && (selectedSubject is GridInspectionSubject.Facility or GridInspectionSubject.Site)
                && host.World.Facilities.TryGetSnapshot(selectedId, out n);
            if (hasFacility)
            {
                selectedSubject = GridInspectionSubject.Facility;
                bedAssignments.Refresh(n);
            }
            else bedAssignments.Hide();
            summary.text = SelectionSummary(n, out var facts, out var inspectedBuilding);
            summary.EnableInClassList("facility-heading", selectedId != null &&
                selectedSubject is GridInspectionSubject.Facility or GridInspectionSubject.Site or GridInspectionSubject.Door);
            selectionFacts.text = facts ?? string.Empty;
            selectionFacts.style.display = facts == null ? DisplayStyle.None : DisplayStyle.Flex;
            bool isDoor = selectedSubject == GridInspectionSubject.Door && selectedDoor.HasValue;
            doorPanel.Refresh(isDoor ? selectedDoor : null);
            toolbar.EnableInClassList("building-inspection", selectedId == null && constructionOptions.value);
            toolbar.EnableInClassList("character-inspection", CharacterSelected);
            toolbar.Q("character-orders").style.display = CharacterSelected ? DisplayStyle.Flex : DisplayStyle.None;
            toolbar.Q("facility-command-buttons").style.display = CharacterSelected || isDoor ? DisplayStyle.None : DisplayStyle.Flex;
            toolbar.EnableInClassList("ground-inspection", InspectingGround);
            bool canCycle = candidates.Count > 1 && candidates.Contains((selectedSubject, selectedId));
            toolbar.Q<Button>("facility-next").style.display = canCycle ? DisplayStyle.Flex : DisplayStyle.None;
            if (facilityTabs == null)
                toolbar.Q("shop-operations").style.display = CharacterSelected || isDoor || InspectingGround || selectedSubject == GridInspectionSubject.Site ? DisplayStyle.None : DisplayStyle.Flex;
            toolbar.Q("selection-actions").style.display = facilityTabs == null && (InspectingGround ? candidates.Count > 1 : selectedId != null || groundCell.HasValue)
                ? DisplayStyle.Flex : DisplayStyle.None;
            RefreshGroundActions();
            toolbar.Q<Button>("facility-remove").style.display = selectedSubject == GridInspectionSubject.Facility && selectedId != null ? DisplayStyle.Flex : DisplayStyle.None;
            toolbar.Q<Button>("facility-cancel").style.display = selectedSubject == GridInspectionSubject.Site && selectedId != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (displayedUnlockCount != host.World.Research.CompletionLog.Count)
            {
                displayedUnlockCount = host.World.Research.CompletionLog.Count;
                definition.formatSelectedValueCallback = ConstructionLabel;
                RefreshConstructionChoice();
            }
            var shop = host.World.Shops;
            var activity = (shop.Customers.Count, shop.TotalExited, shop.CompletedSales, shop.Revenue, shop.IsEvacuating, host.World.PatronEntrance,admissionBlocked:!shop.CanAdmitNewCustomers);
            if (shownShop != activity)
            {
                shownShop = activity;
                string admission = activity.PatronEntrance is CellCoord entry ? $"자동 영업 · 입구 {entry}" : "자동 영업 닫힘";
                string service = shop.IsEvacuating ? activity.Count>0?"대피 중":"영업 중단":
                    !activity.PatronEntrance.HasValue ? "입구 미지정 · 신규 입장 닫힘":
                    activity.admissionBlocked?"외부 통로 단절":activity.Count>0?"접객 중":"손님 대기";
                shopStatus.text = $"{service} · 손님 {activity.Count}명 · 매출 {shop.Revenue}";
                shopStatus.tooltip = activity.admissionBlocked ? admission+"\n신규 손님 대기" : admission;
            }
            var construction = host.World.Construction;
            var defense = host.World.Defense;
            raid.Refresh();
            RefreshExternalChoices();
            if (CharacterSelected) facilityTabs?.Hide();
            inspectionTabs.Refresh(CurrentSelection);
            inspectionDetails.ShowButton(inspectionTabs.ShowingResident, inspectedBuilding != null && facilityTabs != null);
            RefreshCharacterPage(inspectionTabs.ActivePage);
            buildPalette.Refresh(definition.value);
            bool combustible = host.World.Fire.TryRead(selectedId, out var fireState);
            ignite.style.display = combustible ? DisplayStyle.Flex : DisplayStyle.None;
            if (combustible) ignite.SetEnabled(!fireState.Burning && fireState.Fuel > 0);
            routine.SetEnabled(selectedSubject == GridInspectionSubject.Worker && selectedId != null);
            if (selectedSubject != GridInspectionSubject.Worker) routine.text = "Start routine";
            crew.text = $"Sites {construction.SiteSnapshots.Count}   Residents {construction.Workforce.WorkerSnapshots.Count}   Supply points {construction.SupplySnapshots.Count}   Invaders {host.World.Defense.ActiveCount}";
            if (!hasFacility)
            {
                if (isDoor) facilityTabs?.RefreshDoor(selectedDoor.Value, doorPanel.HasIntegrity);
                else facilityTabs?.Hide();
                HideShelfSettings();
                dining.Hide();
                production.Hide();
                upgrade.Hide();
                cultivation.Hide();
                cooling.Hide();
                drainage.Hide();
                furnishings.Hide();
                trapTuning.Hide();
                maintenance.Hide();
                staffSettings.style.display = DisplayStyle.None;
                details.text = isDoor ? string.Empty : DescribeConstruction();
                return;
            }
            bool core = IsUpgradeableCore(n);
            toolbar.Q<Button>("facility-remove").style.display = n.Ruined || core ? DisplayStyle.None : DisplayStyle.Flex;
            if (core && facilityTabs == null)
            {
                toolbar.Q("shop-operations").style.display = DisplayStyle.None;
                toolbar.Q("logistics-settings").style.display = DisplayStyle.None;
                if (candidates.Count <= 1) toolbar.Q("selection-actions").style.display = DisplayStyle.None;
            }
            RefreshShelfSettings(n);
            dining.Refresh(host.World, n);
            production.Refresh(host.World, n);
            upgrade.Refresh(n);
            cultivation.Refresh(host.World, n);
            cooling.Refresh(host.World, n);
            drainage.Refresh(host.World, n);
            furnishings.Refresh(host.World, n);
            trapTuning.Refresh(host.World, n);
            maintenance.Refresh(host.World, n);
            facilityTabs?.Refresh(n, bedAssignments.IsSleepingPlace);
            bool staffing = n.Definition.IsRestaurantKitchen && n.Definition.RequiresProductionResident ||
                n.Definition.FindInteraction(FacilityInteractionKind.Checkout) != null;
            staffSettings.style.display = staffing ? DisplayStyle.Flex : DisplayStyle.None;
            if (staffing)
            {
                bool pinned = shop.TryReadFixedStaff(StaffStationId(n.Id), out var fixedResident);
                staffMode.text = pinned ? $"담당 · {host.World.CharacterDisplayName(fixedResident)}" : "자동 배정";
                clearFixedStaff.SetEnabled(pinned);
            }
            pauseResident.text = "Pause resident";
            var info = new StringBuilder().Append(n.Definition.Id).Append(' ').Append(n.Cell).Append(" | facing ").Append(Facing[n.Rotation]);
            if (n.Definition.PrisonCapacity > 0)
            {
                info.Append($" | 수감 {host.World.Captivity.Occupied(n.Id)}/{n.Definition.PrisonCapacity} · 노역 재료");
                foreach (var input in n.Definition.PrisonWorkInputs) info.Append($" {input.item} ×{input.units}");
                info.Append(" →");
                foreach (var output in n.Definition.PrisonWorkOutputs) info.Append($" {output.item} ×{output.units}");
                info.Append($" · {n.Definition.PrisonWorkSeconds:g}초");
            }
            foreach (var interaction in n.Definition.Interactions)
                if (interaction.Kind == FacilityInteractionKind.Shelf || interaction.Kind == FacilityInteractionKind.Checkout)
                    info.Append(" | ").Append(interaction.Kind == FacilityInteractionKind.Shelf ? "진열 판매 " : "계산 ")
                        .Append(n.Definition.InteractionStationId(n.Id, interaction.Kind));
            if (n.Definition.HasDiningService) info.Append(" | 식사 좌석 ").Append(n.Definition.DiningStationId(n.Id));
            if (shop.TryReadShopRoom(n.Id, out var room))
                info.Append($" | Room {room.RoomId} · {room.ShelfCount} shelves · {room.CheckoutCount} checkouts · {room.CashierCount} assigned cashiers · {room.CompletedSales} sales ({room.Revenue} gold)");
            if (n.Definition.CoreCapacity > 0)
                info.Append($" | 체력 {n.CoreHealth}/{n.Definition.CoreCapacity}");
            if (n.Definition.HasPowerPort)
                info.Append(" | power ").Append(n.PowerFraction.ToString("P0"));
            if (n.Inventory.Capacity > 0)
            {
                info.Append(" | stock ").Append(DescribeInventory(n.Inventory));
                AppendFoodDetails(info, n);
            }
            if (n.Definition.FluidCapacity > 0) info.Append($" | {n.FluidKind ?? "fluid"} {n.FluidUnits}/{n.Definition.FluidCapacity}");
            foreach (var reservoir in n.Reservoirs)
                info.Append(" | ").Append(reservoir.Label).Append(" · ")
                    .Append(reservoir.Kind == null ? "비어 있음" : host.Definition.ItemDisplayName(reservoir.Kind))
                    .Append(' ').Append(reservoir.Units).Append('/').Append(reservoir.Capacity);
            if (n.CapturedPollutionMass > 0) info.Append($" | 포집 오염 {n.CapturedPollutionMass:0.##}");
            if (n.Ruined) info.Append(" | 파괴된 잔해 · 재고/유체/예약 정리와 진화 후 철거");
            for (int i = 0; i < n.FluidLots.Count; i++)
            {
                var lot = n.FluidLots[i];
                if (lot.Origin != null || lot.Quality != null)
                    info.Append($" | {lot.Units} {n.FluidKind} ({lot.Origin ?? "unknown origin"}, {lot.Quality ?? "ungraded"})");
            }
            if (n.Definition.Seats > 0)
            {
                if (!string.IsNullOrEmpty(n.Definition.ServiceTag)) info.Append(" | service ").Append(n.Definition.ServiceTag);
                info.Append($" | seats {n.OccupiedSeats}/{n.Definition.Seats}");
            }
            if (!string.IsNullOrEmpty(n.Filter)) info.Append(" | filter ").Append(n.Filter);
            production.AppendRecipeDetails(info, n);
            if (n.FuelRemaining > 0) info.Append($" | fuel {n.FuelRemaining:0.0}s");
            if (n.Inventory.Total > 0 && n.BeltOutputSide is int port)
            {
                info.Append(" | exit ").Append(Facing[(n.Rotation + port) & 3]);
                if (!host.World.Facilities.IsOutputConnected(n.Id, PortMedium.Belt, port)) info.Append(" disconnected");
                else if (n.Credit >= 1) info.Append(" waiting to transfer");
            }
            if (n.Definition.CanConfigureDispatch)
            {
                double now = host.World.Facilities.SimulatedSeconds;
                if (sampledEjectorRevision != n.PlacementRevision)
                {
                    sampledEjectorRevision = n.PlacementRevision; previousSeconds = now; previousDispatch = n.UnitsDispatched; measuredRate = 0;
                }
                if (now - previousSeconds >= 1)
                {
                    measuredRate = (n.UnitsDispatched - previousDispatch) / (now - previousSeconds);
                    previousSeconds = now; previousDispatch = n.UnitsDispatched;
                }
                info.Append($" | {n.Item} {measuredRate:F1}/s of {n.Rate:G3}/s | ");
                if (n.DestinationId == null) info.Append("fixed output");
                else if (host.World.Facilities.TryGetSnapshot(n.DestinationId, out var destination))
                    info.Append($"target {n.Target} at {destination.Cell} | stocked {destination.Inventory.Count(n.Item)}, inbound {host.World.Facilities.IncomingUnits(destination.Id, n.Item)}");
                else info.Append("destination removed");
            }
            details.text = info.ToString();
        }

        private void HideShelfSettings()
        {
            if (!inspectedShelfPlacement.HasValue) return;
            shelfSettings.style.display = DisplayStyle.None;
            inspectedShelfPlacement = null;
        }

        private void RefreshShelfSettings(in FacilitySnapshot shelf)
        {
            var facilities = host.World.Facilities;
            var offers = shelf.ShelfOffers;
            if (offers.Count == 0)
            {
                HideShelfSettings();
                return;
            }
            bool selected = false;
            foreach (var offer in offers) if (offer.StationId == shelfStation.value) selected = true;
            if (!selected || inspectedShelfPlacement != shelf.PlacementRevision)
            {
                var stations = new List<string>(offers.Count);
                foreach (var offer in offers) stations.Add(offer.StationId);
                shelfStation.choices = stations;
                if (!selected) shelfStation.SetValueWithoutNotify(offers[0].StationId);
            }
            shelfStation.style.display = offers.Count > 1 ? DisplayStyle.Flex : DisplayStyle.None;
            if (!facilities.TryReadShelfOffer(shelfStation.value, out var merchandise, out int desired))
            { HideShelfSettings(); return; }
            if (inspectedShelfPlacement == shelf.PlacementRevision) return;
            var choices = new List<string>();
            foreach (var id in facilities.ItemIds)
                if (facilities.CanOfferOnShelf(shelfStation.value, id)) choices.Add(id);
            shelfItem.choices = choices;
            shelfItem.SetValueWithoutNotify(merchandise);
            shelfTarget.SetValueWithoutNotify(desired);
            inspectedShelfPlacement = shelf.PlacementRevision;
            shelfSettings.style.display = DisplayStyle.Flex;
        }

        private string ShelfStationName(string station)
        {
            var offers = host.World.Facilities.ReadShelfOffers(selectedId);
            for (int i = 0; i < offers.Count; i++)
                if (offers[i].StationId == station) return $"{i + 1} · {host.Definition.ItemDisplayName(offers[i].Item)}";
            return string.Empty;
        }
        private void OnShelfStationChanged(ChangeEvent<string> change)
        {
            if (host.World.Facilities.TryGetSnapshot(selectedId, out var shelf))
            { inspectedShelfPlacement = null; RefreshShelfSettings(shelf); }
        }


    }
}
