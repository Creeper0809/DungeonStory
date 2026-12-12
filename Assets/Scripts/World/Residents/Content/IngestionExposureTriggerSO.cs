using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Illness Triggers/Ingestion Exposure")]
    public sealed class IngestionExposureTriggerSO : IllnessTriggerSO
    {
        [SerializeField] private WorldItemSO item;
        [SerializeField, Range(0, 1)] private float probabilityPerUnit = .1f;
        [SerializeField, Min(0)] private double incubationSeconds = 60;
        [SerializeField, Min(.01f)] private double recoveryWork = 600;
        internal override void ValidateItems(Predicate<WorldItemSO> registeredItem)
        {
            if (!item || registeredItem == null || !registeredItem(item))
                throw new ArgumentException("Ingestion trigger '" + name + "' requires a registered item.");
        }
        internal override WoundIllnessRule Bind(string id, string label, string capacity, double factor,
            string recoveryFormula, Predicate<EnvironmentChannelSO> registeredGas)
        {
            if (!item) throw new ArgumentException("Ingestion illness '" + id + "' has no item.");
            return WoundIllnessRule.FromIngestion(id, label, capacity, item.Id, probabilityPerUnit,
                incubationSeconds, recoveryWork, factor, recoveryFormula);
        }
    }
}
