using System.Collections.Generic;
using TMPro;
using Unity.VisualScripting;
using UnityEngine;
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

    [Header("Barvy statistik")]
    [SerializeField] private Color red = Color.red;
    [SerializeField] private Color neutral = Color.white;
    [SerializeField] private Color green = Color.green;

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

    private void Update()
    {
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
        SetText(coriumText, string.Empty, neutral);
        SetText(energyText, string.Empty, neutral);
        InspectorPanel.SetActive(true);
        InspectorData data = inspectorData.Find(item =>
            item != null && item.Troop && item.TroopType == troop.Type);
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

        InspectorData data = inspectorData.Find(item =>
            item != null && item.Budova && item.BuildingType == building.Type);
        int coriumNet = building.CoriumProduction - building.CoriumConsumption;
        int energyNet = building.EnergyProduction - building.EnergyConsumption;
        SetText(coriumText, $"{coriumNet:+#;-#;0} corium/sec", coriumNet > 0 ? green : coriumNet < 0 ? red : neutral);
        SetText(energyText, $"{energyNet:+#;-#;0} energy/sec", energyNet > 0 ? green : energyNet < 0 ? red : neutral);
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

        // Surovina nemá životy, energii ani cenu
        SetText(healthText, string.Empty, neutral);
        SetText(energyText, string.Empty, neutral);
        SetText(costText, string.Empty, neutral);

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

        SetText(coriumText, $"{amount} / {max} korium", color);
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
        SetText(coriumText, string.Empty, neutral);
        SetText(energyText, string.Empty, neutral);
        SetText(costText, string.Empty, neutral);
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

    }

    private static void SetText(TMP_Text text, string value, Color color)
    {
        if (text == null)
            return;

        text.text = value;
        text.color = color;
    }
}
