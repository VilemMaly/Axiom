using System.Collections.Generic;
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

    [Header("Storage – krystaly uvnitř")]
    [Tooltip("Objekt s vrstvami krystalů (Vrstva1 = spodní ... Vrstva5 = horní). Podle naplnění skladu se krystaly odhalují.")]
    [SerializeField] private Transform crystalsRoot;

    // Všechny krystaly seřazené odspodu nahoru (nejdřív celá Vrstva1, pak Vrstva2...)
    private List<GameObject> crystals = new List<GameObject>();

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

    /// <summary>
    /// Šrot zničeného skladu obsahuje i corium, které ve skladu leželo.
    /// </summary>
    public override int GetExtraScrapAmount()
    {
        return CoriumInStorage.Value;
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        CollectCrystals();

        // Corium se mění na serveru, klienti se to dozví přes OnValueChanged
        CoriumInStorage.OnValueChanged += OnCoriumInStorageChanged;
        UpdateCrystals();
    }

    public override void OnNetworkDespawn()
    {
        CoriumInStorage.OnValueChanged -= OnCoriumInStorageChanged;
        base.OnNetworkDespawn();
    }

    private void OnCoriumInStorageChanged(int previousValue, int newValue)
    {
        UpdateCrystals();
    }

    // Pozor: Update tu být nesmí – Building má vlastní Update a ten by se pak přestal volat.
    private void LateUpdate()
    {
        if (crystalsRoot == null) return;

        // Krystaly nejsou součástí modelu budovy (jinak by je BuildingMaterial přebarvil),
        // proto je v mlze války musíme schovat zvlášť – stejně jako model.
        bool modelVisible = IsModelVisibleLocally();
        if (crystalsRoot.gameObject.activeSelf != modelVisible)
            crystalsRoot.gameObject.SetActive(modelVisible);
    }

    /// <summary>
    /// Najde všechny krystaly ve vrstvách. Pořadí je odspodu nahoru,
    /// takže první krystaly v seznamu se odhalí jako první.
    /// </summary>
    private void CollectCrystals()
    {
        crystals.Clear();
        if (crystalsRoot == null) return;

        foreach (Transform layer in crystalsRoot)
        {
            foreach (Transform crystal in layer)
                crystals.Add(crystal.gameObject);
        }
    }

    /// <summary>
    /// Spočítá, na kolik procent je sklad plný, a podle toho ukáže krystaly.
    /// 100 % = všech 5 vrstev, 90 % = 4 a půl vrstvy, 0 % = nic.
    /// </summary>
    private void UpdateCrystals()
    {
        if (crystals.Count == 0) return;

        int capacity = GetCoriumCapacity();
        float fullPercent = 0f;
        if (capacity > 0)
            fullPercent = (float)CoriumInStorage.Value / capacity;
        fullPercent = Mathf.Clamp01(fullPercent);

        // Kolik krystalů má být vidět
        int visibleCount = Mathf.RoundToInt(fullPercent * crystals.Count);

        for (int i = 0; i < crystals.Count; i++)
        {
            bool show = i < visibleCount;
            crystals[i].SetActive(show);
        }
    }
}
