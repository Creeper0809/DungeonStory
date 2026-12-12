using System;
using DungeonStory.World.Content;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Customs
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Customs/Activity condition")]
    public sealed class CustomActivityConditionSO : ScriptableObject
    {
        [SerializeField] private ResidentActivityKind kind;
        [SerializeField] private ResidentActivitySO activity;
        internal ResidentActivityKind Kind
        {
            get
            {
                if (!Enum.IsDefined(typeof(ResidentActivityKind), kind) || !activity || !activity.ProducesActivityKind(kind))
                    throw new ArgumentException("Activity condition requires a supported kind and an activity definition: " + name);
                return kind;
            }
        }
        internal void Validate(Predicate<ResidentActivitySO> registered)
        {
            _ = Kind;
            if (registered == null || !registered(activity)) throw new ArgumentException("Unregistered custom activity on " + name);
        }
        internal string ActivityId { get { _ = Kind; return activity.Id; } }
    }
}
