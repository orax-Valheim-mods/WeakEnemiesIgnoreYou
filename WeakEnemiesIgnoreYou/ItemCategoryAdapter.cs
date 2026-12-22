namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Shared classification of Valheim item types for the scoring method
/// adapters. Kept outside GearScore so ArmorBiomeScore does not depend on the
/// ScoreFormula adapter.
/// </summary>
internal static class ItemCategoryAdapter
{
    public static GearRules.ItemCategory GetCategory(ItemDrop.ItemData.ItemType itemType)
    {
        switch (itemType)
        {
            case ItemDrop.ItemData.ItemType.Helmet:
            case ItemDrop.ItemData.ItemType.Chest:
            case ItemDrop.ItemData.ItemType.Legs:
            case ItemDrop.ItemData.ItemType.Shoulder:
                return GearRules.ItemCategory.Armor;
            case ItemDrop.ItemData.ItemType.OneHandedWeapon:
            case ItemDrop.ItemData.ItemType.TwoHandedWeapon:
            case ItemDrop.ItemData.ItemType.TwoHandedWeaponLeft:
            case ItemDrop.ItemData.ItemType.Bow:
                return GearRules.ItemCategory.Weapon;
            default:
                return GearRules.ItemCategory.Other;
        }
    }
}
