using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public sealed class ResourceDungeonItemCatalogProvider : IDungeonItemCatalogProvider, IDungeonItemStockCategoryQuery
{
    private readonly IItemDefinitionCatalog itemDefinitionCatalog;
    private readonly IReadOnlyList<DungeonItemDefinition> all;

    public ResourceDungeonItemCatalogProvider(
        IItemDefinitionCatalog itemDefinitionCatalog)
    {
        this.itemDefinitionCatalog = itemDefinitionCatalog
            ?? throw new ArgumentNullException(nameof(itemDefinitionCatalog));
        all = itemDefinitionCatalog.All
            .Select(definition => definition.ToDungeonItemDefinition())
            .ToArray();
    }

    public IReadOnlyList<DungeonItemDefinition> All => all;

    public DungeonItemDefinition GetDefinition(string itemId)
    {
        return itemDefinitionCatalog
            .GetRequired((ItemDefinitionId)itemId)
            .ToDungeonItemDefinition();
    }

    public StockCategory GetStockCategory(string itemId) =>
        itemDefinitionCatalog.GetRequired((ItemDefinitionId)itemId).StockCategory;

    public bool TryGetStockCategory(string itemId, out StockCategory category)
    {
        if (itemDefinitionCatalog.TryGet((ItemDefinitionId)itemId, out ItemDefinitionSO authored))
        {
            category = authored.StockCategory;
            return true;
        }
        category = default;
        return false;
    }

    public bool TryGetDefinition(string itemId, out DungeonItemDefinition definition)
    {
        if (itemDefinitionCatalog.TryGet((ItemDefinitionId)itemId, out ItemDefinitionSO authored))
        {
            definition = authored.ToDungeonItemDefinition();
            return true;
        }

        definition = null;
        return false;
    }
}
