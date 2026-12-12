using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Journal/Text")]
    public sealed class ResidentJournalTextSO : ScriptableObject
    {
        [Tooltip("{0} is the actor. {1} is the partner, place or detail supplied by the event. Only journal entries can use {2} for the committed amount.")]
        [SerializeField, TextArea] private string format;
        internal string Format => format;
    }
}
