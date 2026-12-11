using UnityEngine;
using UnityEngine.UI;
using Unity.Netcode;
using UnityEngine.InputSystem;
using System.Collections;

public class MainUI : NetworkBehaviour
{
    [Header("World UI")]
    public RectTransform uiPanel;
    public bool isVisible = true;

    [Header("Research UI")]
    public GameObject researchParent;
    public bool isResearchVisible = false;
    public bool BuildingOn = false;
    private ResearchUiController researchUiController;
    private InputSystem_Actions controls;

    [SerializeField] private GameObject buildingsPanel;

    [Header("Troop UI")]
    [SerializeField] private GameObject troopPanel;
    public bool TroopOn = false;
    [SerializeField] private GameObject mapPanel;
    public bool MapOn = false;

    public override void OnNetworkSpawn()
    {
        // Nastavení počáteční viditelnosti UI panelů.
        SetUIVisibility(isVisible);
        if (isResearchVisible)
            SetActiveTab("research");
        else if (BuildingOn)
            SetActiveTab("buildings");
        else if (TroopOn)
            SetActiveTab("troop");
        else if (MapOn)
            SetActiveTab("map");
        else
            SetActiveTab(null);


        if (!IsOwner)
            return;

        researchUiController = GetComponent<ResearchUiController>();
        StartCoroutine(WaitForInputManager());
    }

    private IEnumerator WaitForInputManager()
    {
        yield return new WaitUntil(() => InputManager.StaticClass != null);
        if (InputManager.StaticClass != null && InputManager.StaticClass.Controls != null)
        {
            controls = InputManager.StaticClass.Controls;
            controls.UI.Exit.performed += OnExitPerformed;
        }
    }
    private void OnDestroy()
    {
        if (controls != null)
            controls.UI.Exit.performed -= OnExitPerformed;
    }

    private void OnExitPerformed(InputAction.CallbackContext context)
    {
        PauseMenu pauseMenu = GetComponent<PauseMenu>();

        // Esc nejdřív zavře otevřený panel, až pak otevře menu
        if (pauseMenu != null && pauseMenu.IsOpen)
            pauseMenu.Close();
        else if (isResearchVisible)
            ToggleResearchVisibility();
        else if (MapOn || TroopOn || BuildingOn)
            SetActiveTab(null);
        else if (pauseMenu != null)
            pauseMenu.Open();
    }

    private void Update()
    {
        if (!IsOwner) return;
        if (Keyboard.current == null) return;

        // Klávesové zkratky panelů: X = research, C = buildings, V = troop, B = map
        if (Keyboard.current.xKey.wasPressedThisFrame)
        {
            ToggleResearchVisibility();
        }
        else if (Keyboard.current.cKey.wasPressedThisFrame)
        {
            CloseResearchIfOpen();
            ToggleBuilding();
        }
        else if (Keyboard.current.vKey.wasPressedThisFrame)
        {
            CloseResearchIfOpen();
            ToggleTroop();
        }
        else if (Keyboard.current.bKey.wasPressedThisFrame)
        {
            CloseResearchIfOpen();
            ToggleMap();
        }
    }

    /// <summary>
    /// Zavře Research panel přes ToggleResearchVisibility, aby se znovu zapnul i World UI panel.
    /// </summary>
    private void CloseResearchIfOpen()
    {
        if (isResearchVisible)
            ToggleResearchVisibility();
    }

    // Zapne nebo vypne World UI panel podle bool hodnoty.
    public void SetUIVisibility(bool visible)
    {
        isVisible = visible;

        if (uiPanel != null)
            uiPanel.gameObject.SetActive(isVisible);
    }

    // Přepne Building panel.
    public void ToggleBuilding()
    {
        SetActiveTab(BuildingOn ? null : "buildings");
    }

    /// <summary>
    /// Zavře Building panel, aby při stavění nepřekážel.
    /// </summary>
    public void CloseBuildingPanel()
    {
        if (BuildingOn) SetActiveTab(null);
    }

    /// <summary>
    /// Znovu otevře Building panel po skončení stavění.
    /// </summary>
    public void OpenBuildingPanel()
    {
        SetActiveTab("buildings");
    }

    // Přepne Troop panel.
    public void ToggleTroop()
    {
        SetActiveTab(TroopOn ? null : "troop");
    }

    // Přepne Map panel.
    public void ToggleMap()
    {
        SetActiveTab(MapOn ? null : "map");
    }

    // Přepne viditelnost World UI panelu.
    public void ToggleUIVisibility()
    {
        SetUIVisibility(!isVisible);
    }

    // Zapne nebo vypne celý Research panel.
    public void SetResearchVisibility(bool visible)
    {
        if (visible)
            SetActiveTab("research");
        else if (isResearchVisible)
            SetActiveTab(null);
    }

    // Přepne viditelnost Research panelu.
    public void ToggleResearchVisibility()
    {
        SetResearchVisibility(!isResearchVisible);
        ToggleUIVisibility();
    }

    // Udržuje obsahové panely vzájemně výlučné.
    private void SetActiveTab(string tab)
    {
        isResearchVisible = tab == "research";
        BuildingOn = tab == "buildings";
        TroopOn = tab == "troop";
        MapOn = tab == "map";

        if (researchParent != null)
            researchParent.SetActive(isResearchVisible);

        // Research menu překrývá hru – otevřený inspektor by jen překážel, proto ho zavřeme
        if (isResearchVisible)
        {
            Selector selector = GetComponent<Selector>();
            if (selector != null) selector.Deselect();
        }
        if (buildingsPanel != null)
            buildingsPanel.SetActive(BuildingOn);
        if (troopPanel != null)
            troopPanel.SetActive(TroopOn);

        // Při zapnutí panelu překreslit sloty – jednotky se mohly postavit, zatímco byl vypnutý
        if (TroopOn)
        {
            TroopUIController troopUI = GetComponentInChildren<TroopUIController>(true);
            if (troopUI != null) troopUI.RefreshTroopUI();
        }
        if (mapPanel != null)
            mapPanel.SetActive(MapOn);
    }
}
