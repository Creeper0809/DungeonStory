using System;
using UnityEngine;
namespace DungeonStory.World.Quests.Integration
{
    public enum QuestTargetKind { Facility, DeliveryContract, CampaignSite, Resident }
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Target slot")]
    public sealed class QuestTargetSlotSO : ScriptableObject
    {
        [SerializeField] private string key;
        [SerializeField] private string label;
        [SerializeField] private QuestTargetKind ownerKind;
        public string Key => !string.IsNullOrWhiteSpace(key) ? key : throw new ArgumentException("Missing quest target slot key: " + name);
        public string Label => string.IsNullOrWhiteSpace(label) ? name : label;
        public QuestTargetKind Kind => Enum.IsDefined(typeof(QuestTargetKind), ownerKind) ? ownerKind : throw new ArgumentException("Invalid quest target owner kind: " + name);
    }
}
