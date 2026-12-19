using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private readonly List<EnvironmentSource> combatLightSources = new();
        private Func<string, string, bool> combatLightEquipment;

        internal void InitializeLighting(EnvironmentStepInputs inputs)
        {
            Environment.InitializeLighting(IncludeCombatSources(FacilitySimulation.ReadEnvironmentSources(ReadEnvironmentInputs(inputs))));
            lightingExternalInputs = inputs;
        }

        public void RefreshLighting(EnvironmentStepInputs inputs)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            Environment.RefreshLighting(IncludeCombatSources(FacilitySimulation.ReadEnvironmentSources(ReadEnvironmentInputs(inputs))));
            lightingExternalInputs = inputs;
            RefreshExploration();
        }

        private EnvironmentStepInputs IncludeCombatSources(EnvironmentStepInputs inputs)
        {
            combatLightSources.Clear();
            Defense.AppendEnvironmentSources(combatLightSources, combatLightEquipment ??= HasCombatSourceEquipment);
            if (combatLightSources.Count == 0) return inputs;
            for (int i = 0; i < inputs.SourceCount; i++) combatLightSources.Add(inputs.GetSource(i));
            return inputs.WithSources(combatLightSources);
        }

        private bool HasCombatSourceEquipment(string actor, string definition)
        {
            foreach (var item in equipment.Query.ReadLoadout(actor))
                if (item.Usable && item.Definition.Item == definition) return true;
            return false;
        }
    }
}
