using System;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private int personalPossessionsCapacity = 8;
        private bool inventoryDefaultsConfigured;

        internal void ConfigureInventoryDefaults(int personalCapacity, int recruitedWorkerCapacity)
        {
            if (personalCapacity < 1) throw new ArgumentOutOfRangeException(nameof(personalCapacity));
            if (recruitedWorkerCapacity < 1) throw new ArgumentOutOfRangeException(nameof(recruitedWorkerCapacity));
            if (inventoryDefaultsConfigured || ticking || SimulatedWorkSeconds != 0)
                throw new InvalidOperationException("Configure inventory defaults once before world advancement.");
            admissions.ConfigureRecruitmentCapacity(recruitedWorkerCapacity);
            personalPossessionsCapacity = personalCapacity;
            inventoryDefaultsConfigured = true;
        }

        private void CopyInventoryDefaultsTo(GridWorld candidate) =>
            candidate.ConfigureInventoryDefaults(personalPossessionsCapacity, admissions.RecruitedWorkerCapacity);
    }
}
