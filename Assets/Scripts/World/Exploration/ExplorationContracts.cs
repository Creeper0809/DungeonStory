using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Exploration
{
    public enum CellKnowledge { Unknown, Remembered, Visible }

    public interface ILocalKnowledgeQuery
    {
        long Revision { get; }
        CellKnowledge Read(CellCoord cell);
        bool TryReadRemembered(CellCoord cell, out RememberedCell value);
        bool IsWorkAllowed(CellCoord cell);
        bool TryReadRememberedBoundary(BoundaryCoord edge, out RememberedBoundary value);
        long ReadChunkRevision(int chunkX, int chunkY);
        void CopyRememberedFacilities(CellCoord cell, List<RememberedFacility> destination);
    }

    public readonly struct RememberedCell
    {
        public CellCoord Cell { get; }
        public CellData Data { get; }
        public float LiquidDepth { get; }
        public string LiquidId { get; }
        public RememberedCell(CellCoord cell, CellData data, float liquidDepth = 0, string liquidId = null)
        { Cell = cell; Data = data; LiquidDepth = liquidDepth; LiquidId = liquidId; }
    }

    public interface IObservedCellDetails
    {
        ObservedLiquid ReadLiquid(CellCoord cell);
        void CollectFacilities(CellCoord cell, List<RememberedFacility> destination);
    }
    // Each revision changes when its visible representation can change, including on removal.
    // Sources without these guarantees use the full IObservedCellDetails refresh.
    public interface IRevisionedObservedCellDetails : IObservedCellDetails
    {
        long LiquidRevision { get; }
        long FacilityRevision { get; }
    }

    public readonly struct ObservedLiquid
    {
        public string LiquidId { get; }
        public float Depth { get; }
        public ObservedLiquid(string liquidId, float depth)
        {
            if (!float.IsFinite(depth) || depth < 0 || depth > 255.99609375f || depth > 0 && string.IsNullOrWhiteSpace(liquidId))
                throw new ArgumentException("Invalid observed liquid.");
            LiquidId = depth > 0 ? liquidId : null; Depth = depth;
        }
    }
    public sealed class RememberedFacility
    {
        public string Id { get; }
        public string DefinitionId { get; }
        public CellCoord Anchor { get; }
        public int Rotation { get; }
        public IReadOnlyList<CellCoord> OccupiedCells { get; }
        public RememberedFacility(string id, string definitionId, CellCoord anchor, int rotation, IReadOnlyList<CellCoord> occupiedCells)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(definitionId) || rotation < 0 || rotation > 3 || occupiedCells == null || occupiedCells.Count == 0)
                throw new ArgumentException("Invalid remembered facility.");
            var cells = new CellCoord[occupiedCells.Count]; var unique = new HashSet<CellCoord>();
            for (int i = 0; i < cells.Length; i++)
            {
                cells[i] = occupiedCells[i];
                if (!unique.Add(cells[i])) throw new ArgumentException("Duplicate facility footprint cell.");
            }
            Id = id; DefinitionId = definitionId; Anchor = anchor; Rotation = rotation; OccupiedCells = Array.AsReadOnly(cells);
        }
    }
    public enum DiscoveryKind { Cavity, Liquid }
    public readonly struct DiscoverySnapshot
    {
        public long Id { get; }
        public DiscoveryKind Kind { get; }
        public CellCoord FirstCell { get; }
        public int ObservedCellCount { get; }
        public bool IsRead { get; }
        public bool IsDismissed { get; }
        public bool NotificationSent { get; }
        // Attribution belongs only to the live occurrence, not to the player's durable discovery record.
        public string ObserverId { get; }
        public CellCoord? ObservationCell { get; }
        internal DiscoverySnapshot(long id, DiscoveryKind kind, CellCoord first, int count, bool read, bool dismissed, bool sent,
            string observerId = null, CellCoord? observationCell = null)
        { Id = id; Kind = kind; FirstCell = first; ObservedCellCount = count; IsRead = read; IsDismissed = dismissed; NotificationSent = sent;
            ObserverId = observerId; ObservationCell = observationCell; }
    }

    public readonly struct RememberedBoundary
    {
        public BoundaryCoord Edge { get; }
        public CellBoundary Boundary { get; }
        public int OpeningHeight { get; }
        public RememberedBoundary(BoundaryCoord edge, BoundaryKind kind,int openingHeight=0)
        { Edge = edge; Boundary = new CellBoundary(kind);OpeningHeight=openingHeight==0?Boundary.OpeningHeight:openingHeight; }
    }

    public readonly struct SurveyAssignment
    {
        public string OrderId { get; }
        public string ResidentId { get; }
        public CellCoord Destination { get; }
        internal SurveyAssignment(string order, string resident, CellCoord destination)
        { OrderId = order; ResidentId = resident; Destination = destination; }
    }

    public readonly struct SurveyOrderSnapshot
    {
        public string Id { get; }
        public string ResidentId { get; }
        public int CellCount { get; }
        public CellCoord? Destination { get; }
        public string Status { get; }
        internal SurveyOrderSnapshot(string id, string resident, int count, CellCoord? destination, string status)
        { Id = id; ResidentId = resident; CellCount = count; Destination = destination; Status = status; }
    }

    // Storage values contain no live Grid, placement or inventory references.
    [Serializable] public sealed class ExplorationCheckpoint
    {
        public int width, height;
        public bool initialized;
        public bool hasDefinition;
        public SavedExplorationDefinition definition;
        public long nextSurveyId;
        public SavedExploredCell[] cells = Array.Empty<SavedExploredCell>();
        public SavedExploredBoundary[] boundaries = Array.Empty<SavedExploredBoundary>();
        public SavedSurveyOrder[] surveys = Array.Empty<SavedSurveyOrder>();
        public int detailVersion;
        public int liquidDiscoveryVersion;
        public SavedRememberedFacility[] facilities = Array.Empty<SavedRememberedFacility>();
        public long nextDiscoveryId = 1;
        public SavedDiscovery[] discoveries = Array.Empty<SavedDiscovery>();
    }
    [Serializable] public sealed class SavedExplorationDefinition
    {
        public int darkRadius, lightRadius;
        public float lightThreshold;
        public float visibilityThreshold;
        public string lightChannel;
        public bool autoAllowSurface;
        public int discoveryMinimumCells;
    }
    [Serializable] public sealed class SavedExploredCell
    {
        public int x, y, terrain, area;
        public bool excavated, natural, workAllowed;
        public int liquidDepth256;
        public string liquidId;
        public int[] facilities = Array.Empty<int>();
    }
    [Serializable] public sealed class SavedRememberedFacility
    {
        public int memoryId;
        public string id, definitionId;
        public int anchorX, anchorY, rotation;
        public SavedSurveyCell[] cells = Array.Empty<SavedSurveyCell>();
    }
    [Serializable] public sealed class SavedDiscovery
    {
        public long id;
        public int kind, firstX, firstY;
        public bool read, dismissed, notificationSent;
        public bool liquidNotificationEligible;
        public long[] mergedIds = Array.Empty<long>();
        public SavedSurveyCell[] cells = Array.Empty<SavedSurveyCell>();
    }
    [Serializable] public sealed class SavedExploredBoundary
    {
        public int x, y, axis, kind;
        public int openingHeight;
    }
    [Serializable] public sealed class SavedSurveyCell { public int x, y; }
    [Serializable] public sealed class SavedSurveyOrder
    {
        public string id, resident;
        public bool hasDestination;
        public int destinationX, destinationY;
        public SavedSurveyCell[] area = Array.Empty<SavedSurveyCell>();
    }
}
