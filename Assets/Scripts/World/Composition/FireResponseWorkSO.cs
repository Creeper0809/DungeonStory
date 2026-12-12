using System;
using DungeonStory.World.Fire.Work;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Fire Response Work")]
    public sealed class FireResponseWorkSO : ScriptableObject
    {
        [SerializeField] private WorldItemSO[] allowedItems = Array.Empty<WorldItemSO>();
        [SerializeField, HideInInspector] private WorldItemSO water;
        [SerializeField, Min(1)] private int carryUnits = 6;
        [SerializeField, Min(.01f)] private float burstSeconds = .5f;
        internal FireWorkDefinition Compile(Func<WorldItemSO, string> item)
        {
            if (water) throw new ArgumentException("Legacy firefighting water requires explicit Editor migration on " + name);
            if (allowedItems == null || allowedItems.Length == 0 || item == null)
                throw new ArgumentException("Fire response requires an explicit nonempty registered item list on " + name);
            return new FireWorkDefinition(Array.ConvertAll(allowedItems, value => item(value)), carryUnits, burstSeconds);
        }
    }
}
