using System;
using DungeonStory.World.Combat;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Residents
{
    public readonly struct CombatControlView
    {
        public CombatControl Kind { get; }
        public CellCoord Threat { get; }
        public double Remaining { get; }
        internal CombatControlView(CombatControl kind, CellCoord threat, double remaining) { Kind = kind; Threat = threat; Remaining = remaining; }
    }
    internal sealed partial class ResidentBody
    {
        private CombatControl combatControl;
        private CellCoord combatThreat;
        private double combatControlRemaining;
        internal bool HasCombatControl => combatControlRemaining > 0;
        internal CombatControlView ControlView => new(combatControl, combatThreat, combatControlRemaining);
        internal bool ApplyCombatControl(CombatControl kind, CellCoord threat, double seconds)
        {
            if (!Enum.IsDefined(typeof(CombatControl), kind) || !double.IsFinite(seconds) || seconds < 0) return false;
            if (seconds >= combatControlRemaining) { combatControl = kind; combatThreat = threat; combatControlRemaining = seconds; }
            return true;
        }
        private void RestoreCombatControl(SavedCombatVitals saved)
        {
            if (!double.IsFinite(saved.controlRemaining) || saved.controlRemaining < 0 ||
                saved.controlRemaining > 0 && !Enum.IsDefined(typeof(CombatControl), saved.control))
                throw new ArgumentException("Invalid saved combat control.");
            combatControlRemaining = saved.controlRemaining; combatControl = (CombatControl)saved.control;
            combatThreat = new(saved.threatX, saved.threatY);
        }
    }
    public sealed partial class ResidentBodySystem
    {
        public bool TryReadCombatControl(string actor, out CombatControlView view)
        {
            var body = AttachmentBody(actor); view = default;
            if (body?.HasCombatControl != true) return false;
            view = body.ControlView; return true;
        }
        public bool TryApplyCombatControl(string actor, CombatControl kind, CellCoord threat, double seconds)
        {
            var body = AttachmentBody(actor);
            if (body == null || !body.ApplyCombatControl(kind, threat, seconds)) return false;
            TrackRecovery(body); return true;
        }
    }
}
