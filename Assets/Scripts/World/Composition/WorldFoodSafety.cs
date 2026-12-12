using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private (string Pathogen, double Dose)? ReadCookingExposure(string actor) =>
            residentSimulation.TryReadCookingExposure(actor, out var pathogen, out double dose) ? (pathogen, dose) : null;
        private void ApplyFoodExposures(string actor, IReadOnlyList<FoodExposureDose> exposures)
        {
            foreach (var exposure in exposures)
                if (!actors.TryExposeToPathogen(actor, exposure.Pathogen, exposure.Dose))
                    throw new InvalidOperationException("Food exposure has no configured character pathogen: " + actor + "/" + exposure.Pathogen);
        }
        private void ReportHandledProcessingInput(string actor, string item, int units)
        {
            if (actors.TryFind(actor, out var person))
                residentSimulation.ReportHygieneItemContact(actor, item, DungeonStory.World.Residents.HygieneItemUse.ProcessingInput, units, person.Cell);
        }
    }
}
