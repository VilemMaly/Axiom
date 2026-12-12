using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using System;
using System.Collections; // pro IEnumerator, přidej nahoru, pokud tam ještě není

public class Selector : NetworkBehaviour
{
    
    [Header("Zem")]
    [Tooltip("Vrstva terénu – pro IWantAGroundPoint")]
    [SerializeField] private LayerMask groundLayerMask;

    [Header("Input")]
    [SerializeField] private Camera mainCamera;
    [SerializeField] private LayerMask buildingLayer;
    [SerializeField] private LayerMask troopLayer;
    [SerializeField] private LayerMask resourceLayer;
    [SerializeField] private float maxRaycastDistance = 200f;

    [Header("Inspector")]
    [SerializeField] private Inspector inspector;
    [SerializeField, Min(0f)] private float inspectorHoverUpdateInterval = 0.5f;

    private Building selectedBuilding;
    private Troop selectedTroop;
    private Building hoveredBuilding;
    private Troop hoveredTroop;
    private Resource hoveredResource;
    private float inspectorHoverUpdateTimer;

    // Přes MainUI poznáme, že je otevřené research menu – inspektor pak zůstává zavřený
    private MainUI mainUI;

    public Building SelectedBuilding => selectedBuilding;
    public Troop SelectedTroop => selectedTroop;


    private void Awake()
    {
        if (inspector == null)
            inspector = GetComponent<Inspector>();

        mainUI = GetComponent<MainUI>();
    }

    public override void OnNetworkSpawn()
    {
        if (!IsOwner)
            return;

        StartCoroutine(SubscribeWhenReady());
    }

    private IEnumerator SubscribeWhenReady()
    {
        yield return new WaitUntil(() => InputManager.StaticClass != null);

        InputManager.StaticClass.Controls.UI.Click.canceled += OnSelectCanceled;
    }

    public override void OnNetworkDespawn()
    {
        if (!IsOwner)
            return;
        InputManager.StaticClass.Controls.UI.Click.canceled -= OnSelectCanceled;
    }

    /// <summary>Puštění tlačítka myši – vybere budovu/trooba pod kurzorem, jinak zruší výběr.</summary>
    private void OnSelectCanceled(InputAction.CallbackContext ctx)
    {
        if (IsPointerOverUI())
            return;

        Ray ray = GetMouseRay();
        LayerMask combinedMask = buildingLayer | troopLayer;

        if (Physics.Raycast(ray, out RaycastHit hit, maxRaycastDistance, combinedMask))
        {
            Building building = hit.collider.GetComponentInParent<Building>();
            if (building != null)
            {
                HandleBuildingClicked(building);
                return;
            }

            Troop troop = hit.collider.GetComponentInParent<Troop>();
            if (troop != null)
            {
                HandleTroopClicked(troop);
                return;
            }
        }

        Deselect();
    }

private bool IsPointerOverUI()
{
    return UnityEngine.EventSystems.EventSystem.current != null &&
           UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject();
}

private Ray GetMouseRay()
{
    Vector2 mousePos = Mouse.current.position.ReadValue();
    return mainCamera.ScreenPointToRay(mousePos);
}

// Čekají na příští select klik (mouse up) a teprve pak vrátí výsledek raycastu přes callback.
// Použití z jiného skriptu: StartCoroutine(selector.IWantABuilding(building => { ... }));

public IEnumerator IWantABuilding(Action<Building> callback)
{
    // podle layerů a raycastu zjistit, jestli je pod kurzorem budova, a vrátit ji. Pokud není, vrátit null.
    // měla by být použitelná pro ostatní skripty, které potřebují zjistit, na jakou budovu hráč kliknul (např. pro interakci s budovou nebo zjištění info o ní).
    bool clicked = false;
    void OnClick(InputAction.CallbackContext ctx) => clicked = true;

    InputManager.StaticClass.Controls.UI.Click.canceled += OnClick;
    yield return new WaitUntil(() => clicked);
    InputManager.StaticClass.Controls.UI.Click.canceled -= OnClick;

    Building result = null;
    if (!IsPointerOverUI() && Physics.Raycast(GetMouseRay(), out RaycastHit hit, maxRaycastDistance, buildingLayer))
        result = hit.collider.GetComponentInParent<Building>();
    Debug.Log($"hitnul jsem {result.Type}");
    callback?.Invoke(result);
}

public IEnumerator IWantATroop(Action<Troop> callback)
{
    bool clicked = false;
    void OnClick(InputAction.CallbackContext ctx) => clicked = true;

    InputManager.StaticClass.Controls.UI.Click.canceled += OnClick;
    yield return new WaitUntil(() => clicked);
    InputManager.StaticClass.Controls.UI.Click.canceled -= OnClick;

    Troop result = null;
    if (!IsPointerOverUI() && Physics.Raycast(GetMouseRay(), out RaycastHit hit, maxRaycastDistance, troopLayer))
        result = hit.collider.GetComponentInParent<Troop>();
    Debug.Log($"hitnul jsem {result.Type}");
    callback?.Invoke(result);
}

public IEnumerator IWantAResource(Action<Resource> callback)
{
    bool clicked = false;
    void OnClick(InputAction.CallbackContext ctx) => clicked = true;

    InputManager.StaticClass.Controls.UI.Click.canceled += OnClick;
    yield return new WaitUntil(() => clicked);
    InputManager.StaticClass.Controls.UI.Click.canceled -= OnClick;

    Resource result = null;
    if (!IsPointerOverUI() && Physics.Raycast(GetMouseRay(), out RaycastHit hit, maxRaycastDistance, resourceLayer))
        result = hit.collider.GetComponentInParent<Resource>();
    //Debug.Log($"hitnul jsem resource a má {result.CoriumAmount.Value} coria");
    Debug.Log("corium");
    callback?.Invoke(result);
}
// Čeká na příští select klik a vrátí bod na zemi (nebo null, pokud klik netrefil
// terén / byl nad UI). Použití: StartCoroutine(selector.IWantAGroundPoint(point => { ... }));
public IEnumerator IWantAGroundPoint(Action<Vector3?> callback)
{
    bool clicked = false;
    void OnClick(InputAction.CallbackContext ctx) => clicked = true;

    InputManager.StaticClass.Controls.UI.Click.canceled += OnClick;
    yield return new WaitUntil(() => clicked);
    InputManager.StaticClass.Controls.UI.Click.canceled -= OnClick;

    Vector3? result = null;
    if (!IsPointerOverUI() && TryGetGroundPoint(out Vector3 point))
        result = point;

    callback?.Invoke(result);
}

private void Update()
{
    if (!IsOwner)
        return;

    inspectorHoverUpdateTimer += Time.deltaTime;
    if (inspectorHoverUpdateTimer >= inspectorHoverUpdateInterval)
    {
        inspectorHoverUpdateTimer = 0f;
        UpdateInspectorHover();
    }

    // Klávesa Q zbourá budovu pod myší
    if (Keyboard.current != null && Keyboard.current.qKey.wasPressedThisFrame)
        DemolishBuildingUnderMouse();
}

/// <summary>
/// Najde budovu pod myší a pokusí se ji zbourat.
/// </summary>
private void DemolishBuildingUnderMouse()
{
    if (IsPointerOverUI()) return;

    RaycastHit hit;
    if (!Physics.Raycast(GetMouseRay(), out hit, maxRaycastDistance, buildingLayer)) return;

    Building building = hit.collider.GetComponentInParent<Building>();
    DemolishBuilding(building);
}

/// <summary>
/// Pošle serveru žádost o zbourání budovy (jen vlastní, ne Core) a zruší výběr.
/// Volá to klávesa Q i tlačítko Zničit v inspektoru.
/// </summary>
public void DemolishBuilding(Building building)
{
    if (building == null) return;
    if (!building.CanBeDemolished()) return;

    building.RequestDemolishServerRpc();
    Deselect();
}

private void UpdateInspectorHover()
{
    // Při otevřeném research menu inspektor neukazujeme (zavřel ho už MainUI)
    if (mainUI != null && mainUI.isResearchVisible)
        return;

    // Myš je nad tlačítkem nebo slotem v UI – inspektor teď patří jemu
    if (inspector != null && inspector.IsUiHover())
    {
        hoveredBuilding = null;
        hoveredTroop = null;
        hoveredResource = null;
        return;
    }

    // Inspektor je otevřený jen tehdy, když je kurzor nad budovou, jednotkou nebo surovinou
    Building building = null;
    Troop troop = null;
    Resource resource = null;
    bool canHover = !IsPointerOverUI();
    if (canHover && Physics.Raycast(GetMouseRay(), out RaycastHit hit, maxRaycastDistance, buildingLayer | troopLayer | resourceLayer))
    {
        building = hit.collider.GetComponentInParent<Building>();
        if (building == null)
            troop = hit.collider.GetComponentInParent<Troop>();
        if (building == null && troop == null)
            resource = hit.collider.GetComponentInParent<Resource>();
    }

    // Nepřátelské objekty schované v mlze války se nezobrazují
    if (building != null && !building.IsMine() && !building.isVisible.Value)
        building = null;
    if (troop != null && !troop.IsMine() && !troop.isVisible.Value)
        troop = null;

    // Pod myší nic není – inspektor ukazuje budovu vybranou levým kliknutím
    if (building == null && troop == null && resource == null && selectedBuilding != null)
        building = selectedBuilding;

    if (building == hoveredBuilding && troop == hoveredTroop && resource == hoveredResource)
        return;

    hoveredBuilding = building;
    hoveredTroop = troop;
    hoveredResource = resource;
    if (inspector == null)
        return;

    if (building != null)
        inspector.ShowInspector(building);
    else if (troop != null)
        inspector.ShowInspector(troop);
    else if (resource != null)
        inspector.ShowInspector(resource);
    else
        inspector.ClearInspector();
}

private bool TryGetGroundPoint(out Vector3 point)
{
    point = default;
    Ray ray = GetMouseRay();

    if (Physics.Raycast(ray, out RaycastHit hit, maxRaycastDistance, groundLayerMask))
    {
        point = hit.point;
        return true;
    }
    return false;
}

    // ---------- Budovy ----------

    private void HandleBuildingClicked(Building building)
    {
        if (selectedBuilding == building)
        {
            Deselect();
            return;
        }

        selectedTroop = null;
        selectedBuilding = building;
        hoveredBuilding = building;
        hoveredTroop = null;
        if (inspector != null)
            inspector.ShowInspector(building);
    }

    // ---------- Troopi ----------

    private void HandleTroopClicked(Troop troop)
    {
        if (selectedTroop == troop)
        {
            Deselect();
            return;
        }

        selectedBuilding = null;
        selectedTroop = troop;
        hoveredBuilding = null;
        hoveredTroop = troop;
        if (inspector != null)
            inspector.ShowInspector(troop);
    }

    // ---------- Společné ----------

    /// <summary>
    /// Zruší výběr budovy/jednotky a zavře inspektor.
    /// Volá se i zvenku, např. z MainUI při otevření research menu.
    /// </summary>
    public void Deselect()
    {
        selectedBuilding = null;
        selectedTroop = null;
        hoveredBuilding = null;
        hoveredTroop = null;
        hoveredResource = null;
        if (inspector != null)
            inspector.ClearInspector();
    }
}
