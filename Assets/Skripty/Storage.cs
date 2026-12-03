using UnityEngine;

/// <summary>
/// Sklad coria. Cargo do něj vykládá corium stejně jako do Core.
/// Corium hráče = součet coria ve všech skladech (Core + Storage).
/// </summary>
public class Storage : Building
{
    public override BuildingType Type => BuildingType.Storage;

    [Header("Storage – kapacita")]
    [Tooltip("Kolik coria se vejde do skladu. O tolik se hráči zvýší maximální corium, když je sklad dostavěný.")]
    [SerializeField] private int coriumCapacityBonus = 100;

    public override int GetCoriumCapacity()
    {
        return coriumCapacityBonus;
    }

    /// <summary>
    /// Serverová logika – sklad nemá aktivní tick.
    /// </summary>
    public override void UpdateBuilding()
    {
        // Sklad nemá žádnou aktivní logiku – corium do něj vozí Cargo.
    }
}
