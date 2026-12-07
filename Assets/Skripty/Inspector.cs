using System.Collections.Generic;
using TMPro;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UI;

public class Inspector : MonoBehaviour
{
    [Header("UI")]
    [SerializeField] private TMP_Text nameText;
    [SerializeField] private TMP_Text descriptionText;
    [SerializeField] private Image iconImage;

    [Header("Dynamické statistiky")]
    [SerializeField] private TMP_Text healthText;
    [SerializeField] private TMP_Text coriumText;
    [SerializeField] private TMP_Text energyText;
    [SerializeField] private TMP_Text costText;
    [SerializeField] private GameObject InspectorPanel;

    [Header("Ikony u statistik")]
    [Tooltip("Srdíčko vedle životů. Schová se, když objekt nemá životy (např. surovina).")]
    [SerializeField] private Image healthIcon;
    [Tooltip("Krystal vedle ceny. Schová se, když objekt nemá cenu.")]
    [SerializeField] private Image costIcon;
    [Tooltip("Řádek s množstvím coria v surovině (ikona krystalu + text, oboje uprostřed).")]
    [SerializeField] private GameObject resourceRow;
    [Tooltip("Text v řádku suroviny, např. 120 / 500.")]
    [SerializeField] private TMP_Text resourceAmountText;

    [Header("Další informace (nepovinné)")]
    [Tooltip("Panel s dalšími informacemi. Schová se, když v něm není vidět žádný text (např. u suroviny).")]
    [SerializeField] private GameObject extraInfoPanel;
    [Tooltip("Komu objekt patří (vaše / nepřítel). Pole, která nepřiřadíš, se prostě nepoužijí. Když text nemá co ukázat, jeho objekt se schová.")]
    [SerializeField] private TMP_Text ownerText;
    [Tooltip("Co objekt dělá (těží, staví, ve výstavbě, bez energie...).")]
    [SerializeField] private TMP_Text stateText;
    [Tooltip("Na koho jednotka nebo věž útočí.")]
    [SerializeField] private TMP_Text targetText;
    [Tooltip("Poškození jednoho útoku.")]
    [SerializeField] private TMP_Text damageText;
    [Tooltip("Dosah útoku.")]
    [SerializeField] private TMP_Text rangeText;
    [Tooltip("Kolik útoků za sekundu.")]
    [SerializeField] private TMP_Text attackSpeedText;
    [Tooltip("Dohled (jak daleko objekt odhaluje mlhu).")]
    [SerializeField] private TMP_Text sightText;
    [Tooltip("Rychlost pohybu jednotky.")]
    [SerializeField] private TMP_Text speedText;
    [Tooltip("Rychlost těžby a oprav (Cargo).")]
    [SerializeField] private TMP_Text workText;
    [Tooltip("Kolik krystalů veze Cargo.")]
    [SerializeField] private TMP_Text cargoText;
    [Tooltip("Kolik krystalů je ve skladu (Core, Storage).")]
    [SerializeField] private TMP_Text storageText;

    [Header("Výroba jednotek (budovy s BuildingSpawner)")]
    [Tooltip("Co budova vyrábí, kolik procent a fronta.")]
    [SerializeField] private TMP_Text productionText;
    [Tooltip("Ikona jednotky, která se vyrábí (bere se z InspectorData).")]
    [SerializeField] private Image productionIcon;
    [Tooltip("Ukazatel postupu výroby – Image s Image Type = Filled.")]
    [SerializeField] private Image productionProgress;

    [Header("Barvy statistik")]
    [SerializeField] private Color red = Color.red;
    [SerializeField] private Color neutral = Color.white;
    [SerializeField] private Color green = Color.green;
    [Tooltip("Barva pro probíhající činnost (výstavba, výroba, jde k cíli).")]
    [SerializeField] private Color highlight = Color.yellow;

    [Header("Zbourání budovy")]
    [Tooltip("Červené tlačítko Zničit (Q). Ukáže se jen u vlastní budovy (ne u Core).")]
    [SerializeField] private Button destroyButton;

    [Header("Dostupná data")]
    [SerializeField] private List<InspectorData> inspectorData = new List<InspectorData>();

    [Header("Označení výběru (Unit Selection)")]
    [Tooltip("Kroužek, který se ukáže pod vybranou budovou, jednotkou nebo surovinou (Unit_Selection_v1 pod hráčem).")]
    [SerializeField] private GameObject unitSelection;
    [Tooltip("Vrstva terénu – kroužek se položí na zem pod objektem.")]
    [SerializeField] private LayerMask groundLayer;
    [Tooltip("Jak vysoko nad terénem kroužek leží.")]
    [SerializeField] private float selectionHeight = 0.05f;
    [Tooltip("Násobí velikost, kterou má objekt nastavenou v Troop / Building / Resource (SelectionScale).")]
    [SerializeField] private float selectionScaleMultiplier = 1f;

    private Troop selectedTroop;
    private Building selectedBuilding;
    private Resource selectedResource;

    // Selector na stejném objektu – přes něj se budova zbourá
    private Selector selector;

    // true = inspektor ukazuje budovu, která je ve hře (ne prefab z menu).
    // Když budova zmizí (zbouraná, zničená), inspektor se sám zavře.
    private bool showingLiveBuilding;

    // true = inspektor právě ukazuje to, nad čím je myš v UI (tlačítko, slot).
    // Selector mezitím inspektor nepřepisuje.
    private bool uiHover;

    // Objekt ve hře, pod kterým je kroužek vidět. Prefaby z menu sem nepatří.
    private Transform markedObject;
    private float markedObjectScale;

    // Místo, kam kroužek položí TroopUIController (střed skupiny).
    // Použije se jen tehdy, když inspektor zrovna neukazuje žádný objekt.
    private bool groupMarkActive;
    private Vector3 groupMarkPosition;
    private float groupMarkScale;

    private void Awake()
    {
        selector = GetComponent<Selector>();

        if (destroyButton != null)
            destroyButton.onClick.AddListener(OnDestroyButtonClicked);
    }

    private void Update()
    {
        // Ukazovaná budova zmizela ze hry – zavřít inspektor, ať neukazuje staré údaje
        if (showingLiveBuilding && selectedBuilding == null)
            ClearInspector();

        if (selectedTroop != null || selectedBuilding != null)
            UpdateStats();

        // Korium v surovině se mění při těžbě, proto ho obnovujeme každý snímek
        if (selectedResource != null)
            UpdateResourceStats();
    }

    // LateUpdate, protože kamera (a s ní celý hráč) se posouvá v Update –
    // kroužek je dítě hráče, takže jeho pozici nastavíme až po kameře
    private void LateUpdate()
    {
        UpdateUnitSelection();
        UpdateExtraInfoPanel();
        UpdateStatIcons();
        UpdateDestroyButton();
    }

    /// <summary>
    /// Tlačítko Zničit je vidět jen u vlastní budovy, kterou jde zbourat.
    /// </summary>
    private void UpdateDestroyButton()
    {
        if (destroyButton == null) return;

        bool show = selectedBuilding != null && selectedBuilding.CanBeDemolished();
        if (destroyButton.gameObject.activeSelf != show)
            destroyButton.gameObject.SetActive(show);
    }

    // Klik na červené tlačítko Zničit
    private void OnDestroyButtonClicked()
    {
        if (selectedBuilding == null || selector == null) return;

        selector.DemolishBuilding(selectedBuilding);
    }

    /// <summary>
    /// Ukáže panel s dalšími informacemi, jen když v něm je aspoň jeden viditelný text.
    /// </summary>
    private void UpdateExtraInfoPanel()
    {
        if (extraInfoPanel == null) return;

        bool anyVisible = IsTextVisible(ownerText) || IsTextVisible(stateText) || IsTextVisible(targetText)
            || IsTextVisible(damageText) || IsTextVisible(rangeText) || IsTextVisible(attackSpeedText)
            || IsTextVisible(sightText) || IsTextVisible(speedText) || IsTextVisible(workText)
            || IsTextVisible(cargoText) || IsTextVisible(storageText) || IsTextVisible(productionText)
            || IsTextVisible(coriumText) || IsTextVisible(energyText);

        if (extraInfoPanel.activeSelf != anyVisible)
            extraInfoPanel.SetActive(anyVisible);
    }

    // Je text přiřazený a zapnutý?
    private bool IsTextVisible(TMP_Text text)
    {
        return text != null && text.gameObject.activeSelf;
    }

    /// <summary>
    /// Položí kroužek pod označený objekt, jinak na střed skupiny, jinak ho schová.
    /// </summary>
    private void UpdateUnitSelection()
    {
        if (unitSelection == null) return;

        if (markedObject != null)
            PlaceUnitSelection(markedObject.position, markedObjectScale);
        else if (groupMarkActive)
            PlaceUnitSelection(groupMarkPosition, groupMarkScale);
        else if (unitSelection.activeSelf)
            unitSelection.SetActive(false);
    }

    /// <summary>
    /// Dá kroužek těsně nad terén pod zadaný bod a nastaví mu velikost.
    /// </summary>
    private void PlaceUnitSelection(Vector3 position, float scale)
    {
        Vector3 groundPoint = position;

        // Paprsek shora dolů najde terén pod objektem
        RaycastHit hit;
        Vector3 rayStart = position + Vector3.up * 50f;
        if (Physics.Raycast(rayStart, Vector3.down, out hit, 200f, groundLayer))
            groundPoint = hit.point;

        groundPoint.y += selectionHeight;
        unitSelection.transform.position = groundPoint;

        float finalScale = scale * selectionScaleMultiplier;
        unitSelection.transform.localScale = new Vector3(finalScale, finalScale, finalScale);

        if (!unitSelection.activeSelf)
            unitSelection.SetActive(true);
    }

    // Zapamatuje si objekt, pod kterým má být kroužek
    private void MarkObject(Transform target, float scale)
    {
        markedObject = target;
        markedObjectScale = scale;
    }

    /// <summary>
    /// Ukáže kroužek na zadaném místě (např. ve středu skupiny jednotek).
    /// Přednost má ale objekt, který inspektor právě ukazuje.
    /// </summary>
    public void ShowGroupSelection(Vector3 position, float scale)
    {
        groupMarkActive = true;
        groupMarkPosition = position;
        groupMarkScale = scale;
    }

    /// <summary>
    /// Schová kroužek skupiny (panel jednotek se zavřel nebo skupina nemá jednotky).
    /// </summary>
    public void HideGroupSelection()
    {
        groupMarkActive = false;
    }

    public bool ShowInspector(Troop troop)
    {
        if (troop == null)
        {
            ClearInspector();
            return false;
        }

        selectedTroop = troop;
        selectedBuilding = null;
        selectedResource = null;
        SetOptionalText(coriumText, string.Empty, neutral);
        SetOptionalText(energyText, string.Empty, neutral);
        SetResourceRowVisible(false);
        InspectorPanel.SetActive(true);
        ClearExtraTexts();
        ShowTroopStats(troop);
        InspectorData data = FindTroopData(troop.Type);
        bool found = ShowInspectorData(data);

        // Kroužek ukážeme, i když k jednotce chybí popisek
        MarkObject(troop.transform, troop.SelectionScale);
        return found;
    }

    public bool ShowInspector(Building building)
    {
        if (building == null)
        {
            ClearInspector();
            return false;
        }
        InspectorPanel.SetActive(true);
        selectedBuilding = building;
        selectedTroop = null;
        selectedResource = null;
        showingLiveBuilding = building.IsSpawned;

        ClearExtraTexts();
        ShowBuildingStats(building);
        InspectorData data = FindBuildingData(building.Type);
        int coriumNet = building.CoriumProduction - building.CoriumConsumption;
        int energyNet = building.EnergyProduction - building.EnergyConsumption;
        SetResourceRowVisible(false);
        SetOptionalText(coriumText, $"Corium: {coriumNet:+#;-#;0} /s", GetNetColor(coriumNet));
        SetOptionalText(energyText, $"Energie: {energyNet:+#;-#;0} /s", GetNetColor(energyNet));
        bool found = ShowInspectorData(data);

        MarkObject(building.transform, building.SelectionScale);
        return found;
    }

    /// <summary>
    /// Ukáže surovinu na mapě (krystal, scrap) – hlavně kolik v ní zbývá coria a kolik měla na začátku.
    /// </summary>
    public bool ShowInspector(Resource resource)
    {
        if (resource == null)
        {
            ClearInspector();
            return false;
        }
        InspectorPanel.SetActive(true);
        selectedResource = resource;
        selectedTroop = null;
        selectedBuilding = null;

        // Surovina nemá životy, energii ani cenu – místo nich ukážeme řádek s coriem
        SetText(healthText, string.Empty, neutral);
        SetOptionalText(coriumText, string.Empty, neutral);
        SetOptionalText(energyText, string.Empty, neutral);
        SetText(costText, string.Empty, neutral);
        ClearExtraTexts();
        SetResourceRowVisible(true);

        InspectorData data = FindResourceData(resource.Type);
        bool found = ShowInspectorData(data);
        MarkObject(resource.transform, resource.SelectionScale);
        if (!found)
            return false;

        UpdateResourceStats();
        return true;
    }

    /// <summary>
    /// Najde v seznamu popisek pro daný typ suroviny.
    /// </summary>
    private InspectorData FindResourceData(ResourceType type)
    {
        for (int i = 0; i < inspectorData.Count; i++)
        {
            InspectorData item = inspectorData[i];
            if (item != null && item.Surovina && item.ResourceType == type)
                return item;
        }

        Debug.LogWarning($"[Inspector] Chybí InspectorData pro surovinu {type}");
        return null;
    }

    /// <summary>
    /// Vypíše, kolik coria v surovině zbývá a kolik je maximum.
    /// </summary>
    private void UpdateResourceStats()
    {
        int amount = selectedResource.CoriumAmount.Value;
        int max = selectedResource.MaxCoriumAmount.Value;

        Color color = neutral;
        if (amount <= 0)
            color = red;
        else if (amount >= max)
            color = green;

        SetText(resourceAmountText, $"{amount} / {max}", color);
    }

    /// <summary>
    /// Zapne nebo vypne řádek s coriem suroviny (ikona krystalu + množství).
    /// </summary>
    private void SetResourceRowVisible(bool visible)
    {
        if (resourceRow == null) return;
        if (resourceRow.activeSelf != visible) resourceRow.SetActive(visible);
    }

    /// <summary>
    /// Ikony srdíčka a ceny ukážeme jen tehdy, když vedle nich je nějaký text.
    /// </summary>
    private void UpdateStatIcons()
    {
        SetIconVisible(healthIcon, HasText(healthText));
        SetIconVisible(costIcon, HasText(costText));
    }

    private void SetIconVisible(Image icon, bool visible)
    {
        if (icon == null) return;
        if (icon.gameObject.activeSelf != visible) icon.gameObject.SetActive(visible);
    }

    private bool HasText(TMP_Text text)
    {
        return text != null && !string.IsNullOrEmpty(text.text);
    }

    /// <summary>Zelená pro zisk, červená pro ztrátu, jinak neutrální barva.</summary>
    private Color GetNetColor(int value)
    {
        if (value > 0) return green;
        if (value < 0) return red;
        return neutral;
    }

    /// <summary>
    /// Je myš právě nad tlačítkem nebo slotem v UI, které inspektor používá?
    /// </summary>
    public bool IsUiHover()
    {
        return uiHover;
    }

    /// <summary>
    /// Hover nad tlačítkem pro výrobu jednotky – ukáže jednotku z prefabu a její cenu.
    /// </summary>
    public void ShowTroopPrefab(Troop troopPrefab)
    {
        if (troopPrefab == null) return;

        uiHover = true;
        ShowInspector(troopPrefab);

        // Prefab není ve hře – kroužek pod ním nemá smysl
        markedObject = null;

        // Prefab není ve hře, takže nemá živé životy – ukážeme jen maximum.
        // selectedTroop vynulujeme, aby Update nečetl síťovou proměnnou prefabu.
        selectedTroop = null;
        SetText(healthText, troopPrefab.MaxHealth.ToString(), neutral);
        SetText(costText, troopPrefab.Cost.ToString(), neutral);
    }

    /// <summary>
    /// Hover nad tlačítkem pro stavbu budovy – ukáže budovu z prefabu a její cenu.
    /// </summary>
    public void ShowBuildingPrefab(Building buildingPrefab)
    {
        if (buildingPrefab == null) return;

        uiHover = true;
        ShowInspector(buildingPrefab);

        // Prefab není ve hře – kroužek pod ním nemá smysl
        markedObject = null;
        selectedBuilding = null;
        showingLiveBuilding = false;
        SetText(healthText, buildingPrefab.MaxHealth.ToString(), neutral);
        SetText(costText, buildingPrefab.RequiredCorium.ToString(), neutral);
    }

    /// <summary>
    /// Hover nad slotem s existující jednotkou – ukáže její živé statistiky (životy atd.).
    /// </summary>
    public void ShowTroopFromUi(Troop troop)
    {
        if (troop == null) return;

        uiHover = true;
        ShowInspector(troop);
    }

    /// <summary>
    /// Myš odjela z tlačítka nebo slotu – inspektor se zavře a vrátí se Selectoru.
    /// </summary>
    public void EndUiHover()
    {
        if (!uiHover) return;

        uiHover = false;
        ClearInspector();
    }

    public bool ShowInspectorData(InspectorData data)
    {
        if (data == null)
        {
            ClearInspector();
            return false;
        }

        if (nameText != null)
            nameText.text = data.DisplayName;

        if (descriptionText != null)
            descriptionText.text = data.Description;

        if (iconImage != null)
        {
            iconImage.sprite = data.Icon;
            iconImage.enabled = data.Icon != null;
        }

        UpdateStats();

        return true;
    }

    public void ClearInspector()
    {
        selectedTroop = null;
        selectedBuilding = null;
        selectedResource = null;
        markedObject = null;
        showingLiveBuilding = false;
        if (nameText != null)
            nameText.text = string.Empty;

        if (descriptionText != null)
            descriptionText.text = string.Empty;

        if (iconImage != null)
        {
            iconImage.sprite = null;
            iconImage.enabled = false;
        }

        SetText(healthText, string.Empty, neutral);
        SetOptionalText(coriumText, string.Empty, neutral);
        SetOptionalText(energyText, string.Empty, neutral);
        SetText(costText, string.Empty, neutral);
        ClearExtraTexts();
        SetResourceRowVisible(false);
        InspectorPanel.SetActive(false);
    }

    private void UpdateStats()
    {
        int health = 0;
        int maxHealth = 0;
        int cost = 0;
        if (selectedTroop != null)
        {
            health = selectedTroop.Health.Value;
            maxHealth = selectedTroop.MaxHealth;
            cost = selectedTroop.Cost;
        }
        else if (selectedBuilding != null)
        {
            health = selectedBuilding.Health.Value;
            maxHealth = selectedBuilding.MaxHealth;
            cost = selectedBuilding.RequiredCorium;
        }
        else
        {
            return;
        }

        SetText(healthText, $"{health} / {maxHealth}", health >= maxHealth && maxHealth > 0 ? green : red);
        SetText(costText, cost.ToString(), neutral);

        // Živé informace (stav, cíl, náklad, výroba) se mění každý snímek
        if (selectedTroop != null)
            UpdateTroopLive(selectedTroop);
        else
            UpdateBuildingLive(selectedBuilding);
    }

    // ------------------------------------------------------------------
    // HLEDÁNÍ POPISKŮ
    // ------------------------------------------------------------------

    /// <summary>
    /// Najde v seznamu popisek pro daný typ jednotky (nebo null).
    /// </summary>
    private InspectorData FindTroopData(TroopType type)
    {
        for (int i = 0; i < inspectorData.Count; i++)
        {
            InspectorData item = inspectorData[i];
            if (item != null && item.Troop && item.TroopType == type)
                return item;
        }
        return null;
    }

    /// <summary>
    /// Najde v seznamu popisek pro daný typ budovy (nebo null).
    /// </summary>
    private InspectorData FindBuildingData(Building.BuildingType type)
    {
        for (int i = 0; i < inspectorData.Count; i++)
        {
            InspectorData item = inspectorData[i];
            if (item != null && item.Budova && item.BuildingType == type)
                return item;
        }
        return null;
    }

    /// <summary>
    /// Hezké jméno jednotky nebo budovy (z InspectorData), jinak název typu.
    /// </summary>
    private string GetObjectName(Component target)
    {
        Troop troop = target as Troop;
        if (troop != null)
        {
            InspectorData data = FindTroopData(troop.Type);
            if (data != null && !string.IsNullOrEmpty(data.DisplayName))
                return data.DisplayName;
            return troop.Type.ToString();
        }

        Building building = target as Building;
        if (building != null)
        {
            InspectorData data = FindBuildingData(building.Type);
            if (data != null && !string.IsNullOrEmpty(data.DisplayName))
                return data.DisplayName;
            return building.Type.ToString();
        }

        return target.name;
    }

    // ------------------------------------------------------------------
    // PEVNÉ STATISTIKY (fungují i pro prefab v menu, který ještě není postavený)
    // ------------------------------------------------------------------

    /// <summary>
    /// Vypíše bojové a pohybové statistiky jednotky. Čte jen hodnoty z prefabu, ne ze sítě.
    /// </summary>
    private void ShowTroopStats(Troop troop)
    {
        if (troop.Damage > 0)
        {
            string damage = $"Poškození: {troop.Damage}";
            if (troop.CanAttackAir)
                damage = damage + " (i na letce)";

            SetOptionalText(damageText, damage, neutral);
            SetOptionalText(rangeText, $"Dosah: {troop.AttackRange:0.#}", neutral);
            SetOptionalText(attackSpeedText, $"Útoky: {troop.AttackSpeed:0.##} /s", neutral);
        }

        if (troop.SightRange > 0f)
            SetOptionalText(sightText, $"Dohled: {troop.SightRange:0.#}", neutral);

        NavMeshAgent agent = troop.GetComponent<NavMeshAgent>();
        if (agent != null)
        {
            string speed = $"Rychlost: {agent.speed:0.#}";
            if (troop.IsAirUnit)
                speed = speed + " (letec)";
            SetOptionalText(speedText, speed, neutral);
        }

        string work = string.Empty;
        if (troop.HarvestCoriumPerSecond > 0)
            work = $"Těžba: {troop.HarvestCoriumPerSecond} /s";
        if (troop.RepairCoriumPerSecond > 0)
        {
            if (work != string.Empty)
                work = work + ", ";
            work = work + $"Oprava: {troop.RepairCoriumPerSecond} /s";
        }
        SetOptionalText(workText, work, neutral);
    }

    /// <summary>
    /// Vypíše bojové statistiky budovy (jen u věží, které útočí) a dohled.
    /// </summary>
    private void ShowBuildingStats(Building building)
    {
        if (building.Damage > 0)
        {
            string damage = $"Poškození: {building.Damage}";
            if (building.CanAttackAir)
                damage = damage + " (i na letce)";

            SetOptionalText(damageText, damage, neutral);
            SetOptionalText(rangeText, $"Dosah: {building.AttackRange:0.#}", neutral);
            // AttackCooldown je u budov počet výstřelů za sekundu (viz GenericAttacker.GetCooldown)
            SetOptionalText(attackSpeedText, $"Útoky: {building.AttackCooldown:0.##} /s", neutral);
        }

        if (building.SightRange > 0f)
            SetOptionalText(sightText, $"Dohled: {building.SightRange:0.#}", neutral);
    }

    // ------------------------------------------------------------------
    // ŽIVÉ INFORMACE JEDNOTKY
    // ------------------------------------------------------------------

    /// <summary>
    /// Obnoví stav, cíl a náklad jednotky. U prefabu (není ve hře) ukáže jen kapacitu nákladu.
    /// </summary>
    private void UpdateTroopLive(Troop troop)
    {
        UpdateCargoText(troop);

        if (!troop.IsSpawned)
            return;

        if (troop.IsMine())
            SetOptionalText(ownerText, "Vaše jednotka", green);
        else
            SetOptionalText(ownerText, "Nepřátelská jednotka", red);

        SetOptionalText(stateText, GetTroopStateName(troop), neutral);
        UpdateTargetText(troop.gameObject);
    }

    /// <summary>
    /// Česky, co jednotka zrovna dělá.
    /// </summary>
    private string GetTroopStateName(Troop troop)
    {
        Cargo cargo = troop as Cargo;
        if (cargo != null)
        {
            if (cargo.IsBuilding.Value) return "Stav: staví budovu";
            if (cargo.IsRepairing.Value) return "Stav: opravuje";
            if (cargo.IsHarvesting.Value) return "Stav: těží";
            if (cargo.IsDepositing.Value) return "Stav: vykládá";
        }

        // Stav skupiny zná jen majitel jednotky
        if (troop.IsMine() && troop.Group != null && troop.Group.State != TroopGroupState.Idle)
            return "Stav: " + GetGroupStateName(troop.Group.State);

        if (troop.IsMoving)
            return "Stav: v pohybu";

        return "Stav: nečinná";
    }

    // Český popisek stavu skupiny (stejné stavy jako v TroopUIController)
    private string GetGroupStateName(TroopGroupState state)
    {
        switch (state)
        {
            case TroopGroupState.Attacking: return "útočí";
            case TroopGroupState.Fleeing: return "utíká";
            case TroopGroupState.Harvesting: return "těží";
            case TroopGroupState.Scouting: return "průzkum";
            case TroopGroupState.Moving: return "přesun";
            case TroopGroupState.Depositing: return "vykládá";
            case TroopGroupState.Patrolling: return "hlídkuje";
            case TroopGroupState.Returning: return "vrací se";
        }
        return "nečinná";
    }

    /// <summary>
    /// Kolik krystalů veze Cargo. U prefabu jen kapacita.
    /// </summary>
    private void UpdateCargoText(Troop troop)
    {
        Cargo cargo = troop as Cargo;
        if (cargo == null || cargo.MaxCargo <= 0)
        {
            SetOptionalText(cargoText, string.Empty, neutral);
            return;
        }

        if (!cargo.IsSpawned)
        {
            SetOptionalText(cargoText, $"Kapacita: {cargo.MaxCargo} krystalů", neutral);
            return;
        }

        int amount = cargo.CoriumCargo.Value;
        Color color = neutral;
        if (amount >= cargo.MaxCargo)
            color = green;

        SetOptionalText(cargoText, $"Náklad: {amount} / {cargo.MaxCargo} krystalů", color);
    }

    /// <summary>
    /// Na koho objekt útočí (jednotka i věž). Bere synchronizovaný cíl z GenericAttacker.
    /// </summary>
    private void UpdateTargetText(GameObject source)
    {
        GenericAttacker attacker = source.GetComponent<GenericAttacker>();
        Component target = null;
        bool firing = false;
        if (attacker != null)
        {
            target = attacker.GetSyncedTarget();
            firing = attacker.IsFiringSynced();
        }

        if (target == null)
        {
            SetOptionalText(targetText, string.Empty, neutral);
            return;
        }

        string targetName = GetObjectName(target);
        if (firing)
            SetOptionalText(targetText, $"Útočí na: {targetName}", red);
        else
            SetOptionalText(targetText, $"Míří na: {targetName}", highlight);
    }

    // ------------------------------------------------------------------
    // ŽIVÉ INFORMACE BUDOVY
    // ------------------------------------------------------------------

    /// <summary>
    /// Obnoví stav, cíl, sklad a výrobu budovy. U prefabu ukáže jen kapacitu skladu.
    /// </summary>
    private void UpdateBuildingLive(Building building)
    {
        if (!building.IsSpawned)
        {
            if (building.GetCoriumCapacity() > 0)
                SetOptionalText(storageText, $"Kapacita skladu: {building.GetCoriumCapacity()} krystalů", neutral);
            return;
        }

        bool mine = building.IsMine();
        if (mine)
            SetOptionalText(ownerText, "Vaše budova", green);
        else
            SetOptionalText(ownerText, "Nepřátelská budova", red);

        UpdateBuildingState(building);
        UpdateTargetText(building.gameObject);

        // Sklad a výrobu nepřítele hráč vidět nemá
        if (mine)
        {
            UpdateStorageText(building);
            UpdateProductionText(building);
        }
    }

    /// <summary>
    /// Ve výstavbě (kolik procent), bez připojení k energii, nebo v provozu.
    /// </summary>
    private void UpdateBuildingState(Building building)
    {
        if (!building.IsConstructionComplete.Value)
        {
            int percent = 0;
            if (building.RequiredCorium > 0)
                percent = building.StoredCorium.Value * 100 / building.RequiredCorium;

            SetOptionalText(stateText, $"Ve výstavbě: {percent} %", highlight);
            return;
        }

        if (building.IsEnergyConsumer && !building.IsConnected.Value)
        {
            SetOptionalText(stateText, "Není připojená k energii", red);
            return;
        }

        SetOptionalText(stateText, "V provozu", green);
    }

    /// <summary>
    /// Kolik krystalů je ve skladu (jen Core a Storage).
    /// </summary>
    private void UpdateStorageText(Building building)
    {
        int capacity = building.GetCoriumCapacity();
        if (capacity <= 0)
        {
            SetOptionalText(storageText, string.Empty, neutral);
            return;
        }

        int stored = building.CoriumInStorage.Value;
        Color color = neutral;
        if (stored >= capacity)
            color = red;

        SetOptionalText(storageText, $"Sklad: {stored} / {capacity} krystalů", color);
    }

    /// <summary>
    /// Co budova vyrábí, kolik procent, kolik je ve frontě a za jak dlouho bude hotovo.
    /// </summary>
    private void UpdateProductionText(Building building)
    {
        BuildingSpawner spawner = building.GetComponent<BuildingSpawner>();
        if (spawner == null || !spawner.IsSpawned)
        {
            HideProduction();
            return;
        }

        int typeNumber = spawner.ProducingTroopType.Value;
        if (typeNumber < 0)
        {
            HideProduction();
            SetOptionalText(productionText, "Výroba: nic nevyrábí", neutral);
            return;
        }

        TroopType troopType = (TroopType)typeNumber;
        InspectorData data = FindTroopData(troopType);
        string troopName = troopType.ToString();
        if (data != null && !string.IsNullOrEmpty(data.DisplayName))
            troopName = data.DisplayName;

        int total = spawner.ProductionTotal.Value;
        int remaining = spawner.ProductionRemaining.Value;
        int percent = 100;
        if (total > 0)
            percent = (total - remaining) * 100 / total;

        string text = $"Vyrábí: {troopName} {percent} %";

        int waiting = spawner.QueueCount.Value - 1;
        if (waiting > 0)
            text = text + $" (+{waiting} ve frontě)";

        int speed = spawner.ProductionSpeed.Value;
        if (speed > 0 && remaining > 0)
        {
            int seconds = Mathf.CeilToInt((float)remaining / speed);
            text = text + $"\nHotovo asi za {seconds} s";
        }

        SetOptionalText(productionText, text, highlight);

        if (productionIcon != null)
        {
            Sprite icon = null;
            if (data != null)
                icon = data.Icon;

            productionIcon.sprite = icon;
            productionIcon.enabled = icon != null;
            productionIcon.gameObject.SetActive(icon != null);
        }

        if (productionProgress != null)
        {
            productionProgress.gameObject.SetActive(true);
            productionProgress.fillAmount = percent / 100f;
        }
    }

    // Schová ikonu a ukazatel výroby
    private void HideProduction()
    {
        if (productionIcon != null)
            productionIcon.gameObject.SetActive(false);

        if (productionProgress != null)
            productionProgress.gameObject.SetActive(false);
    }

    /// <summary>
    /// Vyprázdní všechna nová (nepovinná) pole – každý typ objektu si pak vyplní jen ta svoje.
    /// </summary>
    private void ClearExtraTexts()
    {
        SetOptionalText(ownerText, string.Empty, neutral);
        SetOptionalText(stateText, string.Empty, neutral);
        SetOptionalText(targetText, string.Empty, neutral);
        SetOptionalText(damageText, string.Empty, neutral);
        SetOptionalText(rangeText, string.Empty, neutral);
        SetOptionalText(attackSpeedText, string.Empty, neutral);
        SetOptionalText(sightText, string.Empty, neutral);
        SetOptionalText(speedText, string.Empty, neutral);
        SetOptionalText(workText, string.Empty, neutral);
        SetOptionalText(cargoText, string.Empty, neutral);
        SetOptionalText(storageText, string.Empty, neutral);
        SetOptionalText(productionText, string.Empty, neutral);
        HideProduction();
    }

    private static void SetText(TMP_Text text, string value, Color color)
    {
        if (text == null)
            return;

        text.text = value;
        text.color = color;
    }

    /// <summary>
    /// Jako SetText, ale prázdný text schová celý objekt – nepoužité řádky pak v panelu nezabírají místo.
    /// </summary>
    private static void SetOptionalText(TMP_Text text, string value, Color color)
    {
        if (text == null)
            return;

        bool show = !string.IsNullOrEmpty(value);
        if (text.gameObject.activeSelf != show)
            text.gameObject.SetActive(show);

        text.text = value;
        text.color = color;
    }
}
