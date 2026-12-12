using System.Collections.Generic;

public interface IDungeonItemCatalogProvider
{
    IReadOnlyList<DungeonItemDefinition> All { get; }
    DungeonItemDefinition GetDefinition(string itemId);
    bool TryGetDefinition(string itemId, out DungeonItemDefinition definition);
}

internal interface IDungeonItemStockCategoryQuery
{
    StockCategory GetStockCategory(string itemId);
    bool TryGetStockCategory(string itemId, out StockCategory category);
}

internal static class DungeonItemStockCategoryQuery
{
    internal static StockCategory GetStockCategory(this IDungeonItemCatalogProvider catalog, string itemId) =>
        catalog is IDungeonItemStockCategoryQuery query
            ? query.GetStockCategory(itemId)
            : catalog.GetDefinition(itemId).StockCategory;

    internal static bool TryGetStockCategory(this IDungeonItemCatalogProvider catalog,
        string itemId, out StockCategory category)
    {
        if (catalog is IDungeonItemStockCategoryQuery query)
            return query.TryGetStockCategory(itemId, out category);
        if (catalog.TryGetDefinition(itemId, out DungeonItemDefinition definition))
        {
            category = definition.StockCategory;
            return true;
        }
        category = default;
        return false;
    }
}
