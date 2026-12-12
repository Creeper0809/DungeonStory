using System;
using System.Collections.Generic;

namespace DungeonStory.World.Expeditions
{
    public sealed class FortRecruitmentDefinition
    {
        public string Id { get; }
        public string PostEntryId { get; }
        public string WeaponItem { get; }
        public int InitialWeapons { get; }
        public int EquipmentCapacity { get; }
        public string Species { get; }
        public IReadOnlyList<string> AdditionalEquipment { get; }
        public int Manpower { get; }
        public int FoodPerRecruit { get; }
        public double TrainingSeconds { get; }
        public int TargetGarrison { get; }
        public FortRecruitmentDefinition(string postEntryId, string weaponItem, int initialWeapons, int manpower,
            int foodPerRecruit, double trainingSeconds, int targetGarrison, string id, int equipmentCapacity = 8, string species = null, string[] additionalEquipment = null)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(postEntryId) || string.IsNullOrWhiteSpace(weaponItem) || initialWeapons < 0 ||
                manpower < 0 || foodPerRecruit < 1 || !double.IsFinite(trainingSeconds) || trainingSeconds <= 0 || targetGarrison < 1 || equipmentCapacity < 1)
                throw new ArgumentException("Invalid fortress recruitment definition.");
            var extra = additionalEquipment ?? Array.Empty<string>();
            var equipmentKeys = new HashSet<string>(StringComparer.Ordinal) { weaponItem };
            foreach (var item in extra) if (string.IsNullOrWhiteSpace(item) || !equipmentKeys.Add(item)) throw new ArgumentException("Missing or repeated recruitment equipment.");
            AdditionalEquipment = Array.AsReadOnly((string[])extra.Clone());
            Id = id; PostEntryId = postEntryId; WeaponItem = weaponItem; InitialWeapons = initialWeapons; Manpower = manpower;
            FoodPerRecruit = foodPerRecruit; TrainingSeconds = trainingSeconds; TargetGarrison = targetGarrison; EquipmentCapacity = equipmentCapacity; Species = species;
        }
    }

    // Composition connects physical weapons and the existing character/equipment owners.
    public interface IFortRecruitmentEquipment
    {
        Inventory.StockExchange CreateDepot(string site, FortDefinition definition, bool restoring, Inventory.InventoryStack[] stock = null, Inventory.SavedStockLot[] food = null);
        int Available(string site, string weapon);
        bool TryReserve(string site, string weapon, string actor, string owner, string savedInstance, out IFortRecruitmentKit kit, int equipmentCapacity = 8, string species = null);
    }
    public interface IFortRecruitmentLoadoutEquipment
    {
        bool TryReserveLoadout(string site, string weapon, string actor, string owner, string savedInstance,
            IReadOnlyList<string> additionalEquipment, IReadOnlyList<string> savedEquipment,
            out IFortRecruitmentKit kit, int equipmentCapacity = 8, string species = null);
    }
    public interface IFortRecruitmentKit
    {
        string Instance { get; }
        IReadOnlyList<string> AdditionalInstances => Array.Empty<string>();
        bool Commission(out string reason);
        bool Release();
    }
    public readonly struct FortRecruitmentView
    {
        public string Program { get; }
        public int Personnel { get; }
        public int Target { get; }
        public int Food { get; }
        public int Weapons { get; }
        public int Manpower { get; }
        public int InProgress { get; }
        public double Elapsed { get; }
        public double Duration { get; }
        public bool Paused { get; }
        public string Reason { get; }
        public string Trainee { get; }
        internal FortRecruitmentView(int personnel, FortRecruitmentDefinition definition, int food, int weapons, int manpower,
            int inProgress, double elapsed, bool paused, string reason, string trainee)
        {
            Program = definition.Id; Personnel = personnel; Target = definition.TargetGarrison; Food = food; Weapons = weapons; Manpower = manpower;
            InProgress = inProgress; Elapsed = elapsed; Duration = definition.TrainingSeconds; Paused = paused; Reason = reason; Trainee = trainee;
        }
    }
    public interface IFortRecruitment
    {
        bool TryRead(string site, out FortRecruitmentView view, string program = null);
        bool TrySetPaused(string site, bool paused, out string reason, string program = null);
    }
    [Serializable] public sealed class SavedFortRecruitment
    {
        public string program;
        public int manpower;
        public long sequence;
        public double elapsed;
        public bool paused, active;
        public string actor, weapon;
        public string[] equipment;
    }
}
