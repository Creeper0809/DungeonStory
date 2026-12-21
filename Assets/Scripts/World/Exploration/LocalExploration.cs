using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Exploration
{
    public sealed class ExplorationDefinition
    {
        public int DarkRadius { get; }
        public int LightRadius { get; }
        public float LightThreshold { get; }
        public float VisibilityThreshold { get; }
        public string LightChannel { get; }
        public bool AutoAllowSurface { get; }
        public int DiscoveryMinimumCells { get; }
        public ExplorationDefinition(int darkRadius, int lightRadius, float lightThreshold, string lightChannel, bool autoAllowSurface = false, int discoveryMinimumCells = 3, float visibilityThreshold = 1)
        {
            if (!float.IsFinite(visibilityThreshold) || visibilityThreshold <= 0 || visibilityThreshold > 100 || darkRadius < 1 || darkRadius > 32 || lightRadius < darkRadius || lightRadius > 32 ||
                !float.IsFinite(lightThreshold) || lightThreshold < 0 || lightThreshold > 100 || string.IsNullOrWhiteSpace(lightChannel) || discoveryMinimumCells < 1)
                throw new ArgumentException("Invalid local exploration definition.");
            DarkRadius = darkRadius; LightRadius = lightRadius; LightThreshold = lightThreshold; LightChannel = lightChannel;
            AutoAllowSurface = autoAllowSurface; DiscoveryMinimumCells = discoveryMinimumCells; VisibilityThreshold = visibilityThreshold;
        }
    }

    public sealed class LocalExploration : ILocalKnowledgeQuery
    {
        private readonly Grid grid;
        private readonly ExplorationKnowledge knowledge;
        private readonly SurveyOrders surveys;
        public long Revision => knowledge.Revision;
        public long KnowledgeRevision => knowledge.KnowledgeRevision;
        public long AllowedRevision => knowledge.AllowedRevision;
        public long AccessRevision => knowledge.KnowledgeRevision + knowledge.AllowedRevision;
        public long SurveyRevision => surveys.Revision;
        public bool HasSurveyWork => surveys.HasWork;
        public ExplorationDefinition Definition { get; }
        public const int ChunkSize = 16;
        public bool Initialized { get; private set; }
        public int Width => grid.Width;
        public int Height => grid.Height;
        public long DiscoveryRevision => knowledge.DiscoveryRevision;
        public event Action<DiscoverySnapshot> DiscoveryRecorded
        { add => knowledge.DiscoveryRecorded += value; remove => knowledge.DiscoveryRecorded -= value; }
        public event Action<RuneDropAward> RuneDropAwarded
        { add => knowledge.RuneDropAwarded += value; remove => knowledge.RuneDropAwarded -= value; }

        public void BindRuin(CellCoord anchor, RuneDropTableDefinition drops, int seed) =>
            knowledge.BindRuin(anchor, drops, seed);

        public LocalExploration(Grid grid, ExplorationDefinition definition = null)
        {
            this.grid = grid ?? throw new ArgumentNullException(nameof(grid));
            Definition = definition;
            knowledge = new ExplorationKnowledge(grid, definition?.AutoAllowSurface ?? false, definition?.DiscoveryMinimumCells ?? 3);
            surveys = new SurveyOrders(knowledge, grid.Width, grid.Height);
        }
        public CellKnowledge Read(CellCoord cell) => knowledge.Read(cell);
        public bool TryReadRemembered(CellCoord cell, out RememberedCell value) => knowledge.TryRead(cell, out value);
        public bool TryReadRememberedBoundary(BoundaryCoord edge, out RememberedBoundary value) => knowledge.TryReadBoundary(edge, out value);
        public bool IsWorkAllowed(CellCoord cell) => knowledge.IsWorkAllowed(cell);
        public long ReadChunkRevision(int chunkX, int chunkY) => knowledge.ReadChunkRevision(chunkX, chunkY);
        public long ReadVisibilityChunkRevision(int chunkX, int chunkY) => knowledge.ReadVisibilityChunkRevision(chunkX, chunkY);
        public void CopyRememberedFacilities(CellCoord cell, List<RememberedFacility> destination) => knowledge.CopyFacilities(cell, destination);
        public void CopyVisibleCells(List<CellCoord> destination) => knowledge.CopyVisibleCells(destination);
        public void BindObservedCellDetails(IObservedCellDetails source) => knowledge.BindDetails(source);
        public void UseLightingVisibility() => knowledge.UseLightingVisibility();
        public void UpdateIllumination(ReadOnlySpan<float> levels, float threshold, bool initialSurvey = false)
        {
            if (initialSurvey && Initialized) throw new InvalidOperationException("Initial settlement memory is already finalized.");
            knowledge.UpdateIllumination(levels, threshold, initialSurvey);
        }
        public void RefreshVisibleDetails() => knowledge.RefreshVisibleDetails();
        public void CopyDiscoveries(List<DiscoverySnapshot> destination) => knowledge.CopyDiscoveries(destination);
        public bool TryMarkDiscoveryRead(long id) => knowledge.ChangeDiscoveryState(id, false);
        public bool TryDismissDiscovery(long id) => knowledge.ChangeDiscoveryState(id, true);
        public void UpdateObserver(string id, CellCoord logicalFoot, int radius, int eyeHeight = 0) => knowledge.UpdateObserver(id, logicalFoot, radius, eyeHeight);
        public void RemoveObserver(string id) => knowledge.RemoveObserver(id);
        public void ApplyTopologyChange(GridChange change) { knowledge.ApplyTopologyChange(change); surveys.TopologyChanged(change); }
        public void RememberInitialBuiltArea(IEnumerable<CellCoord> cells)
        {
            if (Initialized) throw new InvalidOperationException("Initial settlement memory is already finalized.");
            knowledge.RememberInitialBuiltArea(cells);
        }
        public void AllowInitialArea(IEnumerable<CellCoord> cells)
        {
            if (!knowledge.TrySetWorkAccess(cells, true, out var failure)) throw new ArgumentException(failure, nameof(cells));
            Initialized = true;
        }
        public void RevealLegacyWorld() { knowledge.RevealLegacyWorld(); Initialized = true; }
        public bool TrySetWorkAccess(IEnumerable<CellCoord> cells, bool allowed, out string failure) => knowledge.TrySetWorkAccess(cells, allowed, out failure);
        public bool TryRequestSurvey(IEnumerable<CellCoord> area, out string orderId, out string failure) => surveys.TryRequest(area, out orderId, out failure);
        public bool TryCancelSurvey(string orderId, out string failure) => surveys.TryCancel(orderId, out failure);
        public bool TryClaimSurvey(string resident, CellCoord origin, Predicate<CellCoord> canReach, out SurveyAssignment assignment, long navigationRevision = 0, int observationRadius = 0, Predicate<BoundaryCoord> canOpenDoor = null) => surveys.TryClaim(resident, origin, canReach, out assignment, navigationRevision, observationRadius, canOpenDoor);
        public bool TryGetSurveyAssignment(string resident, out SurveyAssignment assignment) => surveys.TryRead(resident, out assignment);
        public bool CanInspectSurveyDoor(string resident, CellCoord origin, BoundaryCoord edge) => surveys.CanInspectDoor(resident, origin, edge);
        public bool TryAdvanceSurvey(string resident, CellCoord origin, Predicate<CellCoord> canReach, out SurveyAssignment assignment, int observationRadius = 0, Predicate<BoundaryCoord> canOpenDoor = null) => surveys.TryAdvance(resident, origin, canReach, out assignment, observationRadius, canOpenDoor);
        public void ReleaseSurvey(string resident) => surveys.Release(resident);
        public void CopySurveyOrders(List<SurveyOrderSnapshot> destination) => surveys.CopyOrders(destination);
        public void CopySurveyTargets(List<(string OrderId, CellCoord Cell)> destination) => surveys.CopyTargets(destination);
        public bool IsSurveyCellAllowed(string resident, CellCoord cell) => surveys.IsAllowed(resident, cell);
        public ExplorationCheckpoint Capture()
        {
            var result = knowledge.Capture();
            result.initialized = Initialized;
            result.hasDefinition = Definition != null;
            if (Definition != null) result.definition = new SavedExplorationDefinition { darkRadius = Definition.DarkRadius,
                lightRadius = Definition.LightRadius, lightThreshold = Definition.LightThreshold, visibilityThreshold = Definition.VisibilityThreshold, lightChannel = Definition.LightChannel,
                autoAllowSurface = Definition.AutoAllowSurface, discoveryMinimumCells = Definition.DiscoveryMinimumCells };
            surveys.Capture(result);
            return result;
        }
        public bool TryRestore(ExplorationCheckpoint data, out string failure) => TryRestore(data, null, out failure);
        public static ExplorationDefinition ReadDefinition(ExplorationCheckpoint data)
        {
            if (data == null) throw new ArgumentException("Missing exploration checkpoint.");
            if (!data.hasDefinition)
            {
                if (data.definition != null && (data.definition.darkRadius != 0 || data.definition.lightRadius != 0 || data.definition.lightThreshold != 0 || !string.IsNullOrEmpty(data.definition.lightChannel) || data.definition.autoAllowSurface || data.definition.discoveryMinimumCells != 0 || data.definition.visibilityThreshold != 0))
                    throw new ArgumentException("Exploration definition exists without a presence marker.");
                return null;
            }
            var value = data.definition ?? throw new ArgumentException("Missing exploration definition.");
            return new ExplorationDefinition(value.darkRadius, value.lightRadius, value.lightThreshold, value.lightChannel, value.autoAllowSurface, value.discoveryMinimumCells, value.visibilityThreshold == 0 ? 1 : value.visibilityThreshold);
        }
        public bool TryRestore(ExplorationCheckpoint data, Predicate<string> residentExists, out string failure, Predicate<string> facilityDefinitionExists = null, Predicate<string> liquidKindExists = null)
        {
            failure = null;
            try
            {
                var definition = ReadDefinition(data);
                if ((definition == null) != (Definition == null) || definition != null &&
                    (definition.VisibilityThreshold != Definition.VisibilityThreshold || definition.DarkRadius != Definition.DarkRadius || definition.LightRadius != Definition.LightRadius || definition.LightThreshold != Definition.LightThreshold || definition.LightChannel != Definition.LightChannel || definition.AutoAllowSurface != Definition.AutoAllowSurface || definition.DiscoveryMinimumCells != Definition.DiscoveryMinimumCells))
                    throw new ArgumentException("Exploration definition differs from this map.");
                var replacement = new ExplorationKnowledge(grid, Definition?.AutoAllowSurface ?? false, Definition?.DiscoveryMinimumCells ?? 3);
                replacement.Restore(data, facilityDefinitionExists, liquidKindExists);
                var replacementSurveys = new SurveyOrders(replacement, grid.Width, grid.Height);
                replacementSurveys.Restore(data, residentExists);
                knowledge.ReplaceWith(replacement);
                surveys.ReplaceWith(replacementSurveys);
                Initialized = data.initialized;
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is OverflowException)
            { failure = ex.Message; return false; }
        }
    }
}
