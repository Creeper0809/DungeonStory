using System;
using System.Collections.Generic;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Inventory;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Campaign/Fort Economy Profile")]
    public sealed class FortEconomyProfileSO : ScriptableObject
    {
        [Serializable] private struct ItemAmount
        {
            [SerializeField] private WorldItemSO item;
            [SerializeField, Min(1)] private int units;

            internal (string item, int units) Compile(Predicate<WorldItemSO> knownItems, string context)
            {
                if (!item || !knownItems(item) || units < 1)
                    throw new ArgumentException("Missing or unregistered production item or invalid quantity on " + context);
                return (item.Id, units);
            }
        }

        [Serializable] private struct Recipe
        {
            [SerializeField] private string id;
            [SerializeField] private ItemAmount[] inputs, outputs;
            [SerializeField, Min(.01f)] private double seconds;
            [SerializeField, Min(1)] private int target;
            [SerializeField] private FortRecruitmentProfileSO recruitment;
            [SerializeField, Min(0)] private int manpower;

            internal FortProductionDefinition Compile(Predicate<WorldItemSO> knownItems, string profileName)
            {
                string context = profileName + "/" + id;
                return new FortProductionDefinition(id, CompileLoad(inputs, knownItems, context + "/inputs"),
                    CompileLoad(outputs, knownItems, context + "/outputs"), seconds, target,
                    recruitment ? recruitment.Id : null, manpower);
            }

            private static StockLoad CompileLoad(ItemAmount[] rows, Predicate<WorldItemSO> knownItems, string context)
            {
                if (rows == null) throw new ArgumentException("Missing production item list on " + context);
                var ids = new HashSet<string>(StringComparer.Ordinal);
                return StockLoad.FromRequirements(rows, row =>
                {
                    var value = row.Compile(knownItems, context);
                    if (!ids.Add(value.item)) throw new ArgumentException("Duplicate production item " + value.item + " on " + context);
                    return value;
                });
            }
        }

        [SerializeField, Min(1)] private int capacity = 100;
        [SerializeField] private ItemAmount[] initialStock=Array.Empty<ItemAmount>();
        [SerializeField] private Recipe[] production = Array.Empty<Recipe>();

        internal FortEconomyDefinition Compile(Predicate<WorldItemSO> knownItems)
        {
            if (knownItems == null) throw new ArgumentNullException(nameof(knownItems));
            if (production == null) throw new ArgumentException("Missing fortress production list on " + name);
            var result = new FortProductionDefinition[production.Length];
            for (int i = 0; i < result.Length; i++) result[i] = production[i].Compile(knownItems, name);
            if(initialStock==null)throw new ArgumentException("Missing fortress initial stock list on "+name);
            var stock=new DungeonStory.World.Inventory.InventoryStack[initialStock.Length];
            for(int i=0;i<stock.Length;i++){var row=initialStock[i].Compile(knownItems,name+" initial stock");stock[i]=new(row.item,row.units);}
            return new FortEconomyDefinition(capacity, result,stock);
        }
    }
}
