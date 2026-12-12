using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    internal sealed partial class ResidentBody
    {
        private HashSet<int> splintedParts;
        private bool SupportsSplint(int slot) => slot >= 0 && Plan.SplintSupport(slot) > 0 &&
            !MechanicalReplacement(slot) && Health(slot) > 0 && Health(slot) < TissueMaximum(slot);
        internal bool CanSplint(int slot) => SupportsSplint(slot) && splintedParts?.Contains(slot) != true;
        internal bool CanRemoveSplint(int slot) => slot >= 0 && splintedParts?.Contains(slot) == true;
        internal bool TrySplint(int slot)
        {
            if (!CanSplint(slot)) return false;
            BeginChange();
            (splintedParts ??= new()).Add(slot);
            RefreshSlot(slot);
            return true;
        }
        internal bool TryRemoveSplint(int slot)
        {
            if (!CanRemoveSplint(slot)) return false;
            ClearSplint(slot);
            RefreshSlot(slot);
            return true;
        }
        private void ClearSplint(int slot)
        {
            if (splintedParts == null || !splintedParts.Remove(slot)) return;
            if (splintedParts.Count == 0) splintedParts = null;
        }
        private string[] CaptureSplints()
        {
            if (splintedParts == null) return null;
            var result = new string[splintedParts.Count]; int i = 0;
            foreach (int slot in splintedParts) result[i++] = Plan.SlotId(slot);
            Array.Sort(result, StringComparer.Ordinal);
            return result;
        }
        private void RestoreSplints(string[] slots)
        {
            if (slots == null || slots.Length == 0) return;
            var restored = new HashSet<int>();
            foreach (string id in slots)
            {
                int slot = Plan.FindSlot(id);
                if (!SupportsSplint(slot) || !restored.Add(slot)) throw new ArgumentException("Invalid saved splint: " + id);
            }
            BeginChange();
            splintedParts = restored;
            for (int c = 0; c < capacities.Length; c++) capacities[c] = ComputePartCapacity(c);
        }
    }

    public sealed partial class ActorPopulation
    {
        public bool CanSplint(string actor, string slot) => TryFindParticipant(actor, out var person) && person.Body != null &&
            person.Body.CanSplint(person.Body.Plan.FindSlot(slot));
        public bool TrySplint(string actor, string slot) => TryFindParticipant(actor, out var person) && person.Body != null &&
            person.Body.TrySplint(person.Body.Plan.FindSlot(slot));
        public bool CanRemoveSplint(string actor, string slot) => TryFindParticipant(actor, out var person) && person.Body != null &&
            person.Body.CanRemoveSplint(person.Body.Plan.FindSlot(slot));
        public bool TryRemoveSplint(string actor, string slot) => TryFindParticipant(actor, out var person) && person.Body != null &&
            person.Body.TryRemoveSplint(person.Body.Plan.FindSlot(slot));
    }
}
