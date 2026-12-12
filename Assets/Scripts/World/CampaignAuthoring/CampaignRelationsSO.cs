using System;
using System.Collections.Generic;
using DungeonStory.World.Encounters;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Campaign Relations")]
    public sealed class CampaignRelationsSO : ScriptableObject
    {
        [Serializable]
        private struct Relation
        {
            [SerializeField] private CampaignFactionSO observer;
            [SerializeField] private CampaignFactionSO target;
            [SerializeField] private FactionDisposition disposition;

            internal FactionRelation Compile(string owner, int index)
            {
                if (!observer || !target)
                    throw new ArgumentException($"Missing observer or target faction at relation {index} on {owner}.");
                observer.Validate();
                target.Validate();
                if (!Enum.IsDefined(typeof(FactionDisposition), disposition))
                    throw new ArgumentException($"Invalid faction disposition at relation {index} on {owner}.");
                return new FactionRelation(observer.Id, target.Id, disposition);
            }
        }

        [SerializeField] private Relation[] relations = Array.Empty<Relation>();
        [SerializeField] private FactionDisposition unspecified;

        internal FactionRelations Compile()
        {
            if (relations == null) throw new ArgumentException("Missing campaign relations on " + name);
            if (!Enum.IsDefined(typeof(FactionDisposition), unspecified))
                throw new ArgumentException("Invalid unspecified faction disposition on " + name);
            var compiled = new FactionRelation[relations.Length];
            var pairs = new HashSet<(string Observer, string Target)>();
            for (int i = 0; i < relations.Length; i++)
            {
                var relation = relations[i].Compile(name, i);
                if (!pairs.Add((relation.Observer, relation.Target)))
                    throw new ArgumentException($"Duplicate directional faction relation {relation.Observer} -> {relation.Target} on {name}.");
                compiled[i] = relation;
            }
            return new FactionRelations(compiled, unspecified);
        }
    }
}
