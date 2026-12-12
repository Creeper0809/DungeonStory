using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Disposal")]
    public sealed class FacilityDisposalSO : FacilityFeatureSO
    {
        [Tooltip("품목별 동시 운반 예약 한도, 실제 공간은 Inventory capacity 공유")]
        [SerializeField] private ItemAmount[] accepted = Array.Empty<ItemAmount>();

        internal override void Apply(FacilityFeatures f, ContentRelations relations)
        {
            f.RequireSingle(this);
            var targets = ItemAmount.CompileAll(accepted, relations.Item);
            if (targets.Length == 0) throw new ArgumentException($"Missing disposal targets on {name}.");
            var items = new HashSet<string>(StringComparer.Ordinal);
            foreach (var target in targets)
            {
                if (target.units <= 0) throw new ArgumentException($"Disposal transport limits must be positive on {name}.");
                if (!items.Add(target.item)) throw new ArgumentException($"Duplicate disposal item on {name}: {target.item}.");
            }
            f.DisposalTargets = targets;
        }
    }
}
