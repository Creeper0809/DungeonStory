using DungeonStory.World.Environment;
using System.Collections.Generic;

namespace DungeonStory.World.Industry
{
    // The checkpoint stores the grid's external inputs. Powered facility outputs are derived on the next tick.
    internal sealed class FacilityEnvironmentInputs
    {
        private EnvironmentStepInputs external, combined;
        private readonly List<EnvironmentSource> sources = new();

        internal void Invalidate() => combined = null;

        internal EnvironmentStepInputs Combine(List<FacilityNode> facilities, EnvironmentStepInputs inputs)
        {
            if (combined != null && ReferenceEquals(inputs, external)) return combined;
            sources.Clear();
            bool hasFacilitySource = false;
            foreach (var node in facilities)
            {
                var definition = node.Definition;
                for (int i = 0; i < definition.Emissions.Count; i++)
                {
                    var emission = definition.Emissions[i];
                    float fraction = emission.Trigger == FacilityEmissionTrigger.Operating ? node.OperatingFraction :
                        emission.Trigger == FacilityEmissionTrigger.Powered ? node.PowerFraction : 1;
                    if (fraction <= 0) continue;
                    if (!hasFacilitySource)
                    {
                        hasFacilitySource = true;
                        for (int j = 0; j < inputs.SourceCount; j++) sources.Add(inputs.GetSource(j));
                    }
                    sources.Add(new EnvironmentSource(definition.WorldCell(node.Cell, node.Rotation, emission.LocalCell), emission.Channel, emission.Strength * fraction,
                        emission.Radius, node.Id));
                }
            }
            external = inputs;
            combined = hasFacilitySource ? inputs.WithSources(sources) : inputs;
            return combined;
        }
    }
}

