using System;
using DungeonStory.World.Authoring;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Environment;
using UnityEngine;
using System.Collections.Generic;

namespace DungeonStory.World.Presentation
{
    public interface IGridEnvironmentModuleProvider
    {
        IEnvironmentModule CreateModule(EnvironmentModuleContext context);
    }
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    public sealed class GridWorldBehaviour : MonoBehaviour
    {
        [SerializeField] private GridDefinitionSO definition;
        [SerializeField] private GridView view;
        [SerializeField] private GridSelectionInput selectionInput;
        [SerializeField] private Camera worldCamera;
        [SerializeField] private bool deferInitialization;
        internal GridDefinitionSO Definition => definition;
        public GridWorld World { get; private set; }
        public GridCoordinates Coordinates { get; private set; }
        public GridSelectionInput Selection => selectionInput;
        public Camera WorldCamera => worldCamera;
        internal float SelectedSpeed { get; private set; } = 1;
        public float SimulationSpeed => GameplayBlocked ? 0 : SelectedSpeed;
        internal bool HomePresentationVisible { get; private set; } = true;
        internal void ShowHomePresentation(bool visible) => HomePresentationVisible = visible;
        private int previousCrewStepFrame = -2, isolatedCrewStepFrame = -1;
        private long crewRevisionAfterStep;
        private Color daytimeSky, nighttimeSky;
        private int shownDaylight = -1;
        internal bool CanDeferWorkVisuals(long revision) => SimulationSpeed > 0 &&
            isolatedCrewStepFrame == Time.frameCount && revision == crewRevisionAfterStep;
        private EnvironmentStepInputs environmentInputs = new EnvironmentStepInputs(20, 70);
        public EnvironmentStepInputs EnvironmentInputs => World == null ? environmentInputs : World.ReadEnvironmentInputs(environmentInputs);
        private Action<GridChange> removalObserver;
        private readonly Dictionary<string, long> outputRevisions = new Dictionary<string, long>(StringComparer.Ordinal);

        internal bool DemoModalOpen { get; set; }
        internal bool UpgradePromptOpen { get; set; }
        internal bool InspectionDetailsOpen { get; set; }
        internal bool GameplayBlocked => DemoModalOpen || UpgradePromptOpen || InspectionDetailsOpen || World?.DemoEnded == true;

        public void SetSimulationSpeed(float speed)
        {
            if (float.IsNaN(speed) || float.IsInfinity(speed) || speed < 0) throw new ArgumentOutOfRangeException(nameof(speed));
            if (UpgradePromptOpen || InspectionDetailsOpen) return;
            SelectedSpeed = World?.DemoEnded == true ? 0 : speed;
        }
        public void SetEnvironmentInputs(EnvironmentStepInputs inputs)
            => SetInputs(inputs, null);

        private void SetInputs(EnvironmentStepInputs inputs, string replacedProducer)
        {
            var target = World;
            ValidateInputs(target, inputs);
            if (!ReferenceEquals(World, target)) throw new InvalidOperationException("World changed during input validation.");
            target.RefreshLighting(inputs);
            environmentInputs = inputs;
            RecordOutputs(inputs, replacedProducer);
        }

        private void RecordOutputs(EnvironmentStepInputs inputs, string replacedProducer)
        {
            if (replacedProducer == null) outputRevisions.Clear();
            else outputRevisions.Remove(replacedProducer);
            for (int i = 0; i < inputs.SourceCount; i++)
            {
                string producer = inputs.GetSource(i).ProducerId;
                if (producer != null && (replacedProducer == null || producer == replacedProducer))
                    outputRevisions[producer] = World.Grid.Revision;
            }
        }
        private static void ValidateInputs(GridWorld world, EnvironmentStepInputs inputs)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            if (world == null) throw new InvalidOperationException("Environment inputs require a bound world.");
            world.Environment.ValidateStep(0, inputs);
        }

        // Replacing a facility's outputs is atomic. An empty list turns off just that facility.
        public void SetProducerOutputs(string producerId, IReadOnlyList<EnvironmentSource> outputs)
        {
            if (string.IsNullOrWhiteSpace(producerId)) throw new ArgumentException("Missing facility ID.", nameof(producerId));
            if (outputs == null) throw new ArgumentNullException(nameof(outputs));
            var next = new List<EnvironmentSource>(EnvironmentInputs.SourceCount + outputs.Count);
            for (int i = 0; i < EnvironmentInputs.SourceCount; i++)
            {
                var source = EnvironmentInputs.GetSource(i);
                if (source.ProducerId != producerId) next.Add(source);
            }
            for (int i = 0; i < outputs.Count; i++)
            {
                var source = outputs[i];
                if (source.ProducerId != null && source.ProducerId != producerId)
                    throw new ArgumentException("Output belongs to a different facility.", nameof(outputs));
                next.Add(new EnvironmentSource(source.Cell, source.Channel, source.Value, source.Radius, producerId));
            }
            SetInputs(EnvironmentInputs.WithSources(next), producerId);
        }
        //////////////////////////////
        // 내부 처리 영역
        //////////////////////////////
        private void Update()
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var cpu = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.WorldTick);
#endif
            // One frame delta feeds the world-owned simulation and calendar clocks.
            try
            {
                if (World == null || GameplayBlocked) return;
                var crew = World.Construction;
                long before = crew.Revision;
                World.AdvanceFrame(Time.unscaledDeltaTime * SimulationSpeed, environmentInputs);
                if (World.DemoEnded) SelectedSpeed = 0;
                var clock = World.Calendar;
                int daylight = clock.Enabled ? Mathf.RoundToInt(clock.Daylight * World.Weather.LightMultiplier * 100) : 100;
                if (daylight != shownDaylight)
                {
                    shownDaylight = daylight;
                    worldCamera.backgroundColor = Color.Lerp(nighttimeSky, daytimeSky, daylight * .01f);
                }
                if (crew.Revision != before)
                {
                    int frame = Time.frameCount;
                    // If work is advancing on successive render frames, draw the newest poses immediately.
                    isolatedCrewStepFrame = frame - previousCrewStepFrame > 1 ? frame : -1;
                    previousCrewStepFrame = frame;
                    crewRevisionAfterStep = crew.Revision;
                }
            }
            catch { enabled = false; throw; }
        }

        public void ReplaceWorld(GridWorld candidate, GridCoordinates mapping)
            => ReplaceWorld(candidate, mapping, EnvironmentInputs);

        internal void ReplaceWorld(GridWorld candidate, GridCoordinates mapping, EnvironmentStepInputs inputs)
        {
            if (candidate == null || mapping == null) throw new ArgumentNullException();
            if (candidate.Environment.IsFaulted) throw new InvalidOperationException("Cannot bind a failed environment.");
            var previous = World;
            ValidateInputs(candidate, inputs);
            if (!ReferenceEquals(World, previous)) throw new InvalidOperationException("World changed during replacement validation.");
            if (worldCamera == null || selectionInput == null || view == null) throw new InvalidOperationException("Grid presentation is incomplete.");
            view.ValidateBinding(candidate, mapping);
            definition.EnsureRuneWorkshop(candidate);
            bool sameWorld = ReferenceEquals(previous, candidate);
            var selection = sameWorld ? selectionInput.SelectedCell : null;
            if (!sameWorld) candidate.RefreshLighting(inputs);
            view.Bind(candidate, mapping, definition.Appearance);
            selectionInput.Bind(candidate.Grid, mapping, view, worldCamera);
            if (selection.HasValue) selectionInput.TrySelectCell(selection.Value);
            if (previous != null) previous.Changed -= removalObserver;
            Coordinates = mapping; World = candidate; environmentInputs = inputs; enabled = true;
            RecordOutputs(inputs, null);
            long boundAt = candidate.Grid.Revision;
            removalObserver = change => { if (ReferenceEquals(World, candidate) && change.Revision > boundAt) RemoveFacilityOutputs(change); };
            World.Changed += removalObserver;
            if (TryGetComponent<GridNavigationView>(out var mover))
            {
                if (sameWorld) mover.RefreshMapping(); else mover.ResetBinding();
            }
            if (TryGetComponent<GridGasOverlay>(out var overlay)) overlay.BindChannel(candidate);
            if (TryGetComponent<GridSandboxTools>(out var tools)) tools.ResetWorldTools();
        }
        private void RemoveFacilityOutputs(GridChange change)
        {
            if (change.Kind != GridChangeKind.Removal) return;
            string placementId = change.Placement.Id;
            // Earlier listeners can already have installed outputs for a replacement with the same ID.
            if (outputRevisions.TryGetValue(placementId, out var authoredAt) && authoredAt < change.Revision)
                SetProducerOutputs(placementId, Array.Empty<EnvironmentSource>());
        }
        private void Awake()
        {
            if (definition == null || view == null || selectionInput == null || worldCamera == null)
                throw new InvalidOperationException("GridWorldBehaviour has an incomplete scene configuration.");
            daytimeSky = worldCamera.backgroundColor;
            nighttimeSky = daytimeSky * Content.WorldSiteArtSO.Resolve(definition.Appearance).NightBackdropTint;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            Platform.DesktopFramePacing.Install();
#endif
            if (deferInitialization) return;
            var mapping = new GridCoordinates(definition.CellWidth, definition.CellHeight, transform.localToWorldMatrix);
            var providers = GetComponents<IGridEnvironmentModuleProvider>();
            var factories = Array.ConvertAll(providers, provider => new EnvironmentModuleFactory(provider.CreateModule));
            var candidate = definition.CreateWorld(factories, out var inputs);
            ReplaceWorld(candidate, mapping, inputs);
#if UNITY_STANDALONE_WIN && ENABLE_MONO && !UNITY_EDITOR
            WorldCodePreparation.Prepare();
#endif
            if (!TryGetComponent<GridFacilityView>(out _)) gameObject.AddComponent<GridFacilityView>();
        }

        internal void InitializePreparedWorld(GridWorld world, EnvironmentStepInputs inputs)
        {
            if (!deferInitialization || World != null) throw new InvalidOperationException("This scene already owns a world.");
            ReplaceWorld(world, new GridCoordinates(definition.CellWidth, definition.CellHeight, transform.localToWorldMatrix), inputs);
#if UNITY_STANDALONE_WIN && ENABLE_MONO && !UNITY_EDITOR
            WorldCodePreparation.Prepare();
#endif
            if (!TryGetComponent<GridFacilityView>(out _)) gameObject.AddComponent<GridFacilityView>();
        }

        private void OnDestroy()
        {
            if (World != null) World.Changed -= removalObserver;
            if (selectionInput != null) selectionInput.Unbind();
            if (view != null) view.Unbind();
            World = null;
            Coordinates = null;
        }
    }
}
