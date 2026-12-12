using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Medicine;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public sealed class MedicalSimulation
    {
        public MedicalOperations Operations { get; }
        public void BindFoodSafety(Action<string, IReadOnlyList<FoodExposureDose>> consume) => Operations.BindFoodSafety(consume);
        public void BindHygiene(Func<string, bool> prepare, Action<string, string> complete) => Operations.BindHygiene(prepare, complete);

        public MedicalSimulation(MedicalWorkforce workforce, FacilityCareAccess facilities, IResidentCare intake,
            ActorPopulation actors, Func<string, string, double> rate, Action<string, string, CellCoord> record,
            Action<string, string, double> credit, Func<string, bool> captiveAvailable, Func<string, bool> available,
            Func<bool> commandsAllowed, Inventory.ItemInstances items = null, Func<string, double> carryingFactor = null)
        {
            Operations = new MedicalOperations(workforce, facilities, intake, actors, rate, record, credit,
                captiveAvailable, available, commandsAllowed, items, carryingFactor);
        }

        public bool Occupies(string actor) => Operations.Occupies(actor);
        public void Configure(MedicalProcedure[] definitions) => Operations.Configure(definitions);
        public void CopyDefinitionsTo(MedicalSimulation target) => Operations.CopyDefinitionsTo(target.Operations);
        public void AdvanceRescue(double seconds) => Operations.AdvanceRescue(seconds);
        public void Advance(double seconds) => Operations.Advance(seconds);
        public MedicalCheckpoint Capture() => Operations.Capture();
        public void Restore(MedicalCheckpoint checkpoint, int version) => Operations.Restore(checkpoint, version);
    }
}
