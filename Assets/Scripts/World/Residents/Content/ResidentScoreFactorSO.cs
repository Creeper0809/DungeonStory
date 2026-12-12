using System.Collections.Generic;
using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Score Factor")]
    public sealed class ResidentScoreFactorSO : ResidentConsiderationSO
    {
        [SerializeField] private ResidentNeedSO need;
        [Tooltip("Score at empty satisfaction. A full need contributes zero.")]
        [UnityEngine.Serialization.FormerlySerializedAs("hunger"), SerializeField] private float needWeight;
        [Tooltip("Score added during free time.")]
        [SerializeField] private float freeTime;
        [Tooltip("Score added when work is available.")]
        [SerializeField] private float availableWork;

        internal override bool CanShareEvaluation => true;
        internal override ResidentConsideration Compile(Dictionary<ResidentNeedSO, int> slots)
        {
            if (!float.IsFinite(needWeight) || !float.IsFinite(freeTime) || !float.IsFinite(availableWork))
                throw new ArgumentException($"Invalid resident score factor {name}.");
            int slot = -1;
            if ((need || needWeight != 0) && (!need || !slots.TryGetValue(need, out slot)))
                throw new ArgumentException($"Missing or unregistered need on {name}.");
            return new ResidentLinearConsideration(slot, needWeight, freeTime, availableWork);
        }
    }
}
