using System;
using System.Collections.Generic;
using DungeonStory.World.Runes;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Runes/Circuit pattern")]
    public sealed class CircuitPatternSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private RuneTier tier;
        [SerializeField] private CircuitHostKind[] allowedHosts = { CircuitHostKind.Trap };
        [Tooltip("부모 슬롯 번호입니다. 루트는 -1이며 같은 부모의 자식은 위에서 아래로 실행합니다.")]
        [SerializeField] private int[] parentIndices = { -1, 0 };
        [SerializeField] private int defaultTriggerSlotIndex;
        [SerializeField] private bool triggerMovable, indiscriminateTrigger;
        [SerializeField] private double indiscriminatePowerBonus;

        public string Id => WorldContentKey.Require(id, name);

        public CircuitPatternDefinition Compile() =>
            new(Id, displayName, tier, allowedHosts, CircuitSlots.Build(parentIndices, Id), defaultTriggerSlotIndex,
                triggerMovable, indiscriminateTrigger, indiscriminatePowerBonus);
    }

    internal static class CircuitSlots
    {
        internal static CircuitSlotNode[] Build(int[] parents, string owner)
        {
            if (parents == null || parents.Length < CircuitPatternDefinition.MinSlotCount
                || parents.Length > CircuitPatternDefinition.MaxSlotCount)
                throw new ArgumentException("Invalid slot count on " + owner);
            var nodes = new CircuitSlotNode[parents.Length];
            for (int i = 0; i < nodes.Length; i++)
            {
                int depth = 0;
                for (int p = parents[i]; p != -1; p = parents[p])
                    if (p < 0 || p >= nodes.Length || ++depth >= nodes.Length)
                        throw new ArgumentException($"Invalid ancestry on {owner} slot {i}.");
                var children = new List<int>();
                for (int j = 0; j < nodes.Length; j++)
                    if (parents[j] == i) children.Add(j);
                nodes[i] = new CircuitSlotNode(i, parents[i], depth, children);
            }
            return nodes;
        }
    }
}
