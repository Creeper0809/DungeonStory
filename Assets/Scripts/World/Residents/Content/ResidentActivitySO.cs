using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Activity")]
    public sealed class ResidentActivitySO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private ResidentExecutorSO action;
        [SerializeField] private float baseScore;
        [SerializeField] private ResidentConsiderationSO[] factors = Array.Empty<ResidentConsiderationSO>();
        [Tooltip("Optional signal for interruptible self-care. Activities without a signal use ordinary utility selection.")]
        [SerializeField] private ResidentConsiderationSO urgentSignal;
        [SerializeField] private float urgentAt = .8f;
        [Tooltip("At a free decision, an applicable survival activity takes precedence over ordinary work and leisure. The urgent signal controls interruptions.")]
        [SerializeField] private bool survivalCare;
        [Tooltip("At this deficit signal the activity takes precedence at the next free decision.")]
        [SerializeField, Range(0, 1)] private float survivalPriorityAt = .5f;
        public string Id => WorldContentKey.Require(id, name);
        public bool ProducesActivityKind(ResidentActivityKind kind) => action && action.ObservedKind == kind;
        public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? name : displayName;

        internal ResidentActivity Compile(ResidentActionContent content)
        {
            if (action == null || factors == null || !float.IsFinite(baseScore))
                throw new ArgumentException($"Invalid activity {name}.");
            var considerations = new ResidentConsideration[factors.Length];
            var seen = new HashSet<ResidentConsiderationSO>();
            for (int i = 0; i < factors.Length; i++)
            {
                var factor = factors[i];
                if (factor == null || !seen.Add(factor)) throw new ArgumentException($"Missing or repeated score factor on {name}.");
                considerations[i] = factor.Compile(content.NeedSlots) ?? throw new ArgumentException($"Missing compiled score factor on {name}.");
            }
            return new ResidentActivity(Id, action.Compile(content), baseScore, considerations, urgentSignal?.Compile(content.NeedSlots), urgentAt, survivalCare, survivalPriorityAt, DisplayName);
        }
    }
}
