using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[Serializable]
public class TroopSprites
{
    public TroopType troopType;
    public Sprite troopSprite;
}

public class TroopUIController : MonoBehaviour
{
    private enum GroundOrder { None, Defend, Attack, Harvest, Patrol }

    [SerializeField] private List<TroopSprites> troopSprites;
    [SerializeField] private List<TroopSlot> troopSlots;
    [SerializeField] private List<TroopSpawnButton> troopSpawns;
    private TroopGroup selectedTroopGroup;

    [Header("Ground order cursors")]
    [SerializeField] private Sprite defendHoverSprite;
    [SerializeField] private Sprite attackHoverSprite;
    [SerializeField] private Sprite harvestHoverSprite;
    [Tooltip("Ikona u myši při zadávání hlídky (2 kliknutí: začátek a konec).")]
    [SerializeField] private Sprite patrolHoverSprite;
    [Tooltip("Ikona u myši před druhým klikem sběru (místo vykládání, např. sklad). Prázdné = zůstane první ikona.")]
    [SerializeField] private Sprite harvestSecondHoverSprite;
    [Tooltip("Ikona u myši před druhým klikem hlídky (konec trasy). Prázdné = zůstane první ikona.")]
    [SerializeField] private Sprite patrolSecondHoverSprite;

    [Header("Popisek u myši při zadávání rozkazu")]
    [Tooltip("Objekt s pozadím popisku (dítě hoverImage). Schová se, když popisek nemá text.")]
    [SerializeField] private GameObject hoverHint;
    [Tooltip("Text popisku vedle ikony u myši.")]
    [SerializeField] private TMP_Text hoverHintText;
    [SerializeField] private string defendHint = "Vyber místo k obraně";
    [SerializeField] private string attackHint = "Vyber místo útoku";
    [SerializeField] private string harvestFirstHint = "Vyber místo těžby (nejbližší zdroj coria)";
    [SerializeField] private string harvestSecondHint = "Vyber místo vykládání (nejbližší sklad)";
    [SerializeField] private string patrolFirstHint = "Vyber začátek hlídky";
    [SerializeField] private string patrolSecondHint = "Vyber konec hlídky";
    [SerializeField] private Camera mainCamera;
    [SerializeField] private LayerMask groundLayerMask;
    [SerializeField] private float maxGroundRaycastDistance = 200f;
    public MainUI mainUI;

    [Header("Vlajky rozkazů")]
    [Tooltip("Staví vlajky na místa rozkazů. Když chybí, najde se na stejném objektu.")]
    [SerializeField] private OrderFlags orderFlags;

    public Image hoverImage;
    private bool hovering = false;

    // Tlačítko jednotky, na kterém hráč stiskl myš (nebo null)
    private TroopSpawnButton pressedSpawnButton;

    [SerializeField] private TroopSpawner troopSpawner;
    private InputSystem_Actions controls;

    [Header("Doplňování jednotek")]
    [Tooltip("Přepínač, kterým se zapíná automatické doplňování vybrané skupiny.")]
    [SerializeField] private Toggle refillToggle;
    [Tooltip("Křížek, který je vidět, když je doplňování vypnuté (fajfku řídí sám Toggle).")]
    [SerializeField] private GameObject refillOffIcon;

    [Header("Status skupiny")]
    [Tooltip("Text, který ukazuje, co vybraná skupina právě dělá.")]
    [SerializeField] private TMP_Text statusText;
    [Tooltip("Barva textu, když skupina nic nedělá.")]
    [SerializeField] private Color idleColor = new Color(0.8f, 0.8f, 0.8f);
    [Tooltip("Barva textu, když skupina útočí.")]
    [SerializeField] private Color attackingColor = new Color(1f, 0.25f, 0.2f);
    [Tooltip("Barva textu, když skupina utíká.")]
    [SerializeField] private Color fleeingColor = new Color(1f, 0.85f, 0.2f);
    [Tooltip("Barva textu, když skupina těží.")]
    [SerializeField] private Color harvestingColor = new Color(0.3f, 1f, 0.35f);
    [Tooltip("Barva textu, když skupina prozkoumává.")]
    [SerializeField] private Color scoutingColor = new Color(0.7f, 0.45f, 1f);
    [Tooltip("Barva textu, když se skupina přesouvá.")]
    [SerializeField] private Color movingColor = new Color(0.3f, 0.6f, 1f);
    [Tooltip("Barva textu, když skupina vykládá suroviny.")]
    [SerializeField] private Color depositingColor = new Color(0.6f, 1f, 0.6f);
    [Tooltip("Barva textu, když skupina hlídkuje.")]
    [SerializeField] private Color patrollingColor = new Color(0f, 0.9f, 1f);
    [Tooltip("Barva textu, když se skupina vrací.")]
    [SerializeField] private Color returningColor = new Color(1f, 0.6f, 0.2f);

    // Naposledy ukázaný stav, ať text nepřepisujeme každý snímek
    private TroopGroupState shownState;
    private bool statusShown;

    [Header("Název a cíl skupiny")]
    [Tooltip("Text pod nadpisem TROOPS, ukazuje vybranou skupinu (např. Skupina A).")]
    [SerializeField] private TMP_Text groupNameText;
    [Tooltip("Hlavní pozadí troop UI – lehce se obarví barvou záložky vybrané skupiny.")]
    [SerializeField] private Image groupBackground;
    [Tooltip("Jak moc se pozadí obarví barvou skupiny (0 = vůbec, 1 = úplně).")]
    [SerializeField, Range(0f, 1f)] private float groupTintStrength = 0.25f;
    [Tooltip("Barvy záložek skupin A, B, C, D (stejné jako písmena na záložkách).")]
    [SerializeField] private Color[] groupColors = new Color[]
    {
        new Color(0f, 1f, 0.208f),
        new Color(1f, 0f, 0.063f),
        new Color(1f, 0.883f, 0f),
        new Color(1f, 1f, 1f)
    };
    [Tooltip("Text, který ukazuje cíl (úkol) vybrané skupiny, např. Cíl: útok.")]
    [SerializeField] private TMP_Text goalText;

    // Naposledy ukázaný cíl, ať text nepřepisujeme každý snímek
    private TroopGroupTask shownTask;
    private bool goalShown;

    [Header("Sledování skupiny (kamera + Unit Selection)")]
    [Tooltip("Velikost kroužku Unit Selection ve středu vybrané skupiny.")]
    [SerializeField] private float groupSelectionScale = 3f;
    [Tooltip("Do jaké vzdálenosti se jednotky počítají jako 'pohromadě' při hledání středu skupiny.")]
    [SerializeField] private float groupCrowdRadius = 8f;
    [Tooltip("Inspektor hráče – ovládá kroužek Unit Selection. Když chybí, najde se na hráči.")]
    [SerializeField] private Inspector inspector;
    [Tooltip("Kamera hráče. Když chybí, najde se na hráči.")]
    [SerializeField] private CameraController cameraController;

    // Jednotka ve slotu, nad kterým je právě myš (nebo null)
    private Troop hoveredSlotTroop;

    private Vector2 mousePosition;

    private TroopType currentTroopType;

    // po stisknutí levého tlačítka jde ikona posouvat, a vtáhnout do požadovaného políčka, indexu v troop groupu a po uvolnění
    // levého tlačítka se snaží server spawnout tu jednotku, jestli to je možné, tak se změní obrázek na ten aktuálně zvolený

    [SerializeField] private GraphicRaycaster graphicRaycaster;
    [SerializeField] private EventSystem eventSystem;

    private PointerEventData pointerData;
    private List<RaycastResult> results = new List<RaycastResult>();
    private bool missingUiReferencesLogged;
    private GroundOrder pendingGroundOrder;

    // Hlídka potřebuje dvě kliknutí – první bod si pamatujeme, dokud nepřijde druhý
    private bool patrolHasStart;
    private Vector3 patrolStartPoint;

    // Sběr taky potřebuje dvě kliknutí – první je bod těžby, druhý bod vykládání
    private bool harvestHasFirstPoint;
    private Vector3 harvestFirstPoint;

    private void Awake()
    {
        ResolveUiReferences();
    }

    private bool ResolveUiReferences()
    {
        // Player is spawned at runtime, so a scene EventSystem cannot be
        // assigned to this prefab asset in the Inspector.
        if (eventSystem == null)
            eventSystem = EventSystem.current;

        if (graphicRaycaster == null)
            graphicRaycaster = GetComponentInChildren<GraphicRaycaster>(true);

        if (eventSystem == null || graphicRaycaster == null)
        {
            if (!missingUiReferencesLogged)
            {
                Debug.LogError("TroopUIController needs an active EventSystem and a GraphicRaycaster to detect troop UI drops.", this);
                missingUiReferencesLogged = true;
            }
            return false;
        }

        if (pointerData == null)
            pointerData = new PointerEventData(eventSystem);

        missingUiReferencesLogged = false;
        return true;
    }

    public GameObject GetUIAtPosition(Vector2 screenPosition)
    {
        if (!ResolveUiReferences())
            return null;

        pointerData.position = screenPosition;

        results.Clear();
        graphicRaycaster.Raycast(pointerData, results);

        if (results.Count > 0)
        {
            return results[0].gameObject;
        }
        else if (results.Count == 1)
        {
            return results[0].gameObject;
        }

        return null;
    }
    
    public void SetSelectedTroopGroup(TroopGroup troopGroup)
    {
        if (selectedTroopGroup != null)
        {
            selectedTroopGroup.UnitDespawned -= TroopDeleted;
            selectedTroopGroup.UnitAdded -= TroopAdded;
        }
        selectedTroopGroup = troopGroup;
        // Nová skupina – status se musí překreslit, i kdyby měla stejný stav jako ta stará
        statusShown = false;
        goalShown = false;
        if (selectedTroopGroup == null) return;
        UpdateTroopUI();
        UpdateGroupHeader();

        // Přepínač ukáže stav nové skupiny, ale nesmí přitom poslat změnu zpátky
        if (refillToggle != null) refillToggle.SetIsOnWithoutNotify(selectedTroopGroup.RefillUnits);
        UpdateRefillIcon();
        selectedTroopGroup.UnitDespawned += TroopDeleted;
        selectedTroopGroup.UnitAdded += TroopAdded;
    }

    /// <summary>
    /// Překreslí sloty podle jednotek, které ve skupině opravdu jsou.
    /// Volá MainUI při zapnutí panelu – mezitím se mohly jednotky postavit nebo umřít.
    /// </summary>
    public void RefreshTroopUI()
    {
        UpdateTroopUI();
    }

    public void SetSelectedTroopGroupById(int groupId)
    {
        TroopInteractor interactor = GetComponent<TroopInteractor>();
        if (interactor == null) interactor = GetComponentInParent<TroopInteractor>();
        if (interactor == null)
        {
            Debug.LogWarning("TroopUIController cannot request a troop group without a TroopInteractor.", this);
            return;
        }
        interactor.RequestActivateGroup(groupId);
    }

    /// <summary>Volá se při kliknutí na přepínač doplňování.</summary>
    public void OnRefillToggleChanged(bool isOn)
    {
        UpdateRefillIcon();
        if (selectedTroopGroup == null) return;
        TroopInteractor interactor = GetComponentInParent<TroopInteractor>();
        if (interactor != null) interactor.SetGroupRefill(selectedTroopGroup, isOn);
    }

    // Křížek je vidět jen při vypnutém doplňování
    private void UpdateRefillIcon()
    {
        if (refillToggle == null || refillOffIcon == null) return;
        refillOffIcon.SetActive(!refillToggle.isOn);
    }

    public void RegisterTroopGroup(TroopGroup troopGroup)
    {
        if (troopSpawner == null) troopSpawner = GetComponent<TroopSpawner>();
        if (troopSpawner != null) troopSpawner.RegisterTroopGroup(troopGroup);
    }

    private Sprite GetTroopSprite(TroopType troopType)
    {
        if (troopSprites == null)
            return null;

        foreach (var troopSprite in troopSprites)
        {
            if (troopSprite.troopType == troopType)
            {
                return troopSprite.troopSprite;
            }
        }
        return null;
    }

    private TroopSlot GetTroopSlot(int spriteIndex)
    {
        return troopSlots == null
            ? null
            : troopSlots.Find(slot => slot != null && slot.SlotIndex == spriteIndex);
    }

    /// <summary>
    /// Vrátí jednotku vybrané skupiny, která stojí v daném slotu (nebo null).
    /// </summary>
    public Troop GetTroopInSlot(int slotIndex)
    {
        if (selectedTroopGroup == null) return null;

        foreach (Troop troop in selectedTroopGroup.Units)
        {
            if (troop != null && troop.groupSpriteIndex == slotIndex)
                return troop;
        }
        return null;
    }

    private void UpdateTroopUI()
    {
        if (selectedTroopGroup == null)
            return;

        // Nejdřív všechny sloty vyprázdnit
        foreach (TroopSlot troopSlot in troopSlots)
        {
            if (troopSlot == null) continue;
            Image icon = troopSlot.GetIcon();
            if (icon == null) continue;

            icon.sprite = null;
            troopSlot.hasTroop = false;
            icon.gameObject.SetActive(false);
        }

        // Pak ukázat jednotky, které ve skupině opravdu jsou
        foreach (Troop troop in selectedTroopGroup.Units)
        {
            if (troop == null) continue;
            ShowTroopInSlot(troop.groupSpriteIndex, troop.Type);
        }
    }

    // Ukáže ikonu jednotky v daném slotu
    private void ShowTroopInSlot(int slotIndex, TroopType troopType)
    {
        TroopSlot troopSlot = GetTroopSlot(slotIndex);
        if (troopSlot == null) return;
        Image icon = troopSlot.GetIcon();
        if (icon == null) return;

        icon.sprite = GetTroopSprite(troopType);
        troopSlot.hasTroop = true;
        icon.gameObject.SetActive(true);
    }

    // Jednotka se dostala do vybrané skupiny (u klienta přijde až po síťovém spawnu)
    private void TroopAdded(Troop troop)
    {
        if (troop == null) return;
        ShowTroopInSlot(troop.groupSpriteIndex, troop.Type);
    }

    public void UnlockTroop(TroopType Type)
    {
        foreach(TroopSpawnButton spawnButton in troopSpawns)
        {
            if(spawnButton.troopType == Type)
            {
                spawnButton.UnLock();
            }
        }
    }

    public void TroopHovering(TroopType troopType)
    {
        if (hoverImage != null)
        {
            Sprite troopSprite = GetTroopSprite(troopType);
            if (troopSprite != null)
            {
                // Ikonu tu jen připravíme, ukáže ji až MouseMoved – jinak by blikla na staré pozici
                hoverImage.sprite = troopSprite;
                SetHoverHint(string.Empty);
                hovering = true;
                currentTroopType = troopType;
            }
        }
    }

    public void MouseMoved(Vector2 position)
    {
        mousePosition = position;
        if (hovering)
        {
            hoverImage.transform.position = mousePosition;
            hoverImage.gameObject.SetActive(true);
        }
    }

    public void MouseCursorPressed()
    {
        GameObject uiElement = GetUIAtPosition(mousePosition);
        if (uiElement != null)
        {
            TroopSpawnButton troopButton = uiElement.GetComponent<TroopSpawnButton>();
            if (troopButton != null && troopButton.unlocked)
            {
                TroopType troopType = troopButton.troopType;
                TroopHovering(troopType);
                // Zapamatujeme tlačítko – puštění nad ním samým znamená obyčejné kliknutí
                pressedSpawnButton = troopButton;
            }
            else if (troopButton != null)
            {
                // Zamčená jednotka se na server vůbec nepošle, takže upozornění ukážeme tady
                ShowTroopNotResearched(troopButton.troopType);
            }
        }
    }

    /// <summary>
    /// Ukáže upozornění, že jednotka ještě není vyzkoumaná.
    /// </summary>
    private void ShowTroopNotResearched(TroopType troopType)
    {
        HudNotification notification = HudNotifications.Create(NotificationType.Warning,
            "Nevyzkoumáno",
            $"Jednotku {troopType} nemáš vyzkoumanou. Nejdřív ji odemkni ve výzkumu.");
        notification.Key = "troop_not_researched_" + troopType;
        notification.Action = NotificationAction.OpenResearch;
        HudNotifications.Show(notification);
    }

    public void MouseCursorReleased()
    {
        // Hlídka má vlastní zpracování, protože čeká na dvě kliknutí
        if (pendingGroundOrder == GroundOrder.Patrol)
        {
            HandlePatrolClick();
            return;
        }

        // Sběr má taky vlastní zpracování (dvě kliknutí)
        if (pendingGroundOrder == GroundOrder.Harvest)
        {
            HandleHarvestClick();
            return;
        }

        if (pendingGroundOrder != GroundOrder.None)
        {
            CompleteGroundOrder();
            return;
        }

        GameObject uiElement = GetUIAtPosition(mousePosition);
        if (uiElement != null)
        {
            TroopSlot troopSlot = uiElement.GetComponent<TroopSlot>();
            if (troopSlot != null && hovering)
            {
                // Zde můžete implementovat logiku pro spawnování jednotky na serveru
                // Například zavolat metodu na serveru s typem jednotky a indexem slotu
                Debug.Log($"Spawning troop of type {hoverImage.sprite.name} in slot.");
                if (selectedTroopGroup == null || troopSpawner == null)
                    return;
                troopSpawner.RequestSpawnTroopOfType(currentTroopType, selectedTroopGroup, troopSlot.SlotIndex);


            }

            // Kliknutí na tlačítko jednotky (stisk i puštění nad ním) přidá jednotku do prvního volného slotu
            TroopSpawnButton releasedButton = uiElement.GetComponent<TroopSpawnButton>();
            if (releasedButton != null && releasedButton == pressedSpawnButton && hovering)
                SpawnIntoFreeSlot(currentTroopType);
        }
        pressedSpawnButton = null;
        if (hovering)
        {
            hoverImage.gameObject.SetActive(false);
            hovering = false;
        }
    }

    /// <summary>
    /// Požádá o jednotku do prvního volného slotu vybrané skupiny.
    /// Když je skupina plná, nic se nestane.
    /// </summary>
    private void SpawnIntoFreeSlot(TroopType troopType)
    {
        if (selectedTroopGroup == null || troopSpawner == null || troopSlots == null)
            return;

        foreach (TroopSlot troopSlot in troopSlots)
        {
            if (troopSlot == null || troopSlot.hasTroop) continue;

            // Slot hned označíme jako obsazený, ať další rychlé kliknutí nevybere stejný.
            // Když server žádost odmítne, TroopSpawnRejected slot zase uvolní.
            troopSlot.hasTroop = true;
            troopSpawner.RequestSpawnTroopOfType(troopType, selectedTroopGroup, troopSlot.SlotIndex);
            return;
        }

        Debug.Log("[TroopUIController] Skupina je plná, jednotku nelze přidat");
    }

    /// <summary>Začne výběr cílového bodu pro rozkaz bránit.</summary>
    public void Defend()
    {
        BeginGroundOrder(GroundOrder.Defend, defendHoverSprite, defendHint);
    }

    /// <summary>Začne výběr cílového bodu pro rozkaz útočit.</summary>
    public void Attack()
    {
        BeginGroundOrder(GroundOrder.Attack, attackHoverSprite, attackHint);
    }

    /// <summary>
    /// Začne zadávání sběru. Hráč pak klikne dvakrát do mapy:
    /// první klik je bod těžby (u něj se hledají suroviny),
    /// druhý bod vykládání (u něj se hledají budovy na vyložení).
    /// </summary>
    public void Harvest()
    {
        harvestHasFirstPoint = false;
        BeginGroundOrder(GroundOrder.Harvest, harvestHoverSprite, harvestFirstHint);
    }

    /// <summary>
    /// Začne zadávání hlídky. Hráč pak klikne dvakrát do mapy:
    /// první klik je začátek hlídky, druhý konec.
    /// </summary>
    public void Patrol()
    {
        patrolHasStart = false;
        BeginGroundOrder(GroundOrder.Patrol, patrolHoverSprite, patrolFirstHint);
    }

    /// <summary>
    /// Zapne vybrané skupině průzkum. Nepotřebuje bod na mapě –
    /// skupina sama obchází krystaly, kde dlouho nebyla.
    /// </summary>
    public void Scout()
    {
        if (selectedTroopGroup == null)
        {
            Debug.LogWarning("[TroopUIController] Nelze zadat průzkum: není vybraná skupina.", this);
            return;
        }

        selectedTroopGroup.SetTask(TroopGroupTask.Scout);
        // Průzkum nemá žádné místo, staré vlajky skupiny smažeme
        if (orderFlags != null) orderFlags.ClearFlags(selectedTroopGroup);
    }

    // Zpracuje jedno kliknutí při zadávání hlídky.
    private void HandlePatrolClick()
    {
        Vector3 point;
        if (!TryGetGroundPoint(out point))
        {
            // Klik na UI nebo mimo zem – zadávání hlídky zrušíme
            Debug.Log("[TroopUIController] Zadávání hlídky zrušeno");
            pendingGroundOrder = GroundOrder.None;
            patrolHasStart = false;
            HideHoverImage();
            mainUI.ToggleTroop();
            return;
        }

        // První klik – zapamatujeme začátek a čekáme na druhý (ikona u myši zůstává)
        if (!patrolHasStart)
        {
            patrolStartPoint = point;
            patrolHasStart = true;
            ShowOrderCursor(patrolSecondHoverSprite, patrolSecondHint);
            Debug.Log($"[TroopUIController] Začátek hlídky: {point}, čekám na konec");
            return;
        }

        // Druhý klik – máme oba body, pošleme rozkaz
        pendingGroundOrder = GroundOrder.None;
        patrolHasStart = false;
        HideHoverImage();

        if (selectedTroopGroup != null)
        {
            selectedTroopGroup.SetPatrol(patrolStartPoint, point);
            if (orderFlags != null) orderFlags.ShowPatrolFlags(selectedTroopGroup, patrolStartPoint, point);
        }

        mainUI.ToggleTroop();
    }

    // Zpracuje jedno kliknutí při zadávání sběru.
    private void HandleHarvestClick()
    {
        Vector3 point;
        if (!TryGetGroundPoint(out point))
        {
            // Klik na UI nebo mimo zem – zadávání sběru zrušíme
            Debug.Log("[TroopUIController] Zadávání sběru zrušeno");
            pendingGroundOrder = GroundOrder.None;
            harvestHasFirstPoint = false;
            HideHoverImage();
            mainUI.ToggleTroop();
            return;
        }

        // První klik – zapamatujeme bod těžby a čekáme na bod vykládání
        if (!harvestHasFirstPoint)
        {
            harvestFirstPoint = point;
            harvestHasFirstPoint = true;
            ShowOrderCursor(harvestSecondHoverSprite, harvestSecondHint);
            Debug.Log($"[TroopUIController] Bod těžby: {point}, čekám na bod vykládání");
            return;
        }

        // Druhý klik – máme oba body, pošleme rozkaz
        pendingGroundOrder = GroundOrder.None;
        harvestHasFirstPoint = false;
        HideHoverImage();

        if (selectedTroopGroup != null)
        {
            selectedTroopGroup.SetHarvestPoints(harvestFirstPoint, point);
            if (orderFlags != null) orderFlags.ShowHarvestFlags(selectedTroopGroup, harvestFirstPoint, point);
        }

        mainUI.ToggleTroop();
    }

    // Najde bod na zemi pod myší. Vrací false, když je myš nad UI nebo nic netrefí.
    private bool TryGetGroundPoint(out Vector3 point)
    {
        point = Vector3.zero;

        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            return false;

        if (mainCamera == null) mainCamera = Camera.main;
        if (mainCamera == null) return false;

        RaycastHit hit;
        Ray ray = mainCamera.ScreenPointToRay(mousePosition);
        if (!Physics.Raycast(ray, out hit, maxGroundRaycastDistance, groundLayerMask))
            return false;

        point = hit.point;
        return true;
    }

    private void BeginGroundOrder(GroundOrder order, Sprite cursorSprite, string hint)
    {
        if (selectedTroopGroup == null)
        {
            Debug.LogWarning($"Nelze zadat rozkaz {order}: není vybraná troop group.", this);
            return;
        }
        if (hoverImage == null || cursorSprite == null)
        {
            Debug.LogWarning($"Nelze zadat rozkaz {order}: hover image nebo jeho sprite není nastavený.", this);
            return;
        }

        pendingGroundOrder = order;
        hovering = true;
        hoverImage.sprite = cursorSprite;
        hoverImage.gameObject.SetActive(true);
        hoverImage.transform.position = mousePosition;
        SetHoverHint(hint);

        // dočasně skrýt ui jednotek
        mainUI.ToggleTroop();
    }

    private void CompleteGroundOrder()
    {
        // Spotřebuj klik i při kliknutí na UI nebo mimo zem, aby režim nezůstal viset.
        GroundOrder order = pendingGroundOrder;
        pendingGroundOrder = GroundOrder.None;
        if (UnityEngine.EventSystems.EventSystem.current != null &&
            UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject())
        {
            HideHoverImage();
            return;
        }

        if (mainCamera == null) mainCamera = Camera.main;
        if (mainCamera == null || !Physics.Raycast(mainCamera.ScreenPointToRay(mousePosition), out RaycastHit hit,
                maxGroundRaycastDistance, groundLayerMask))
        {
            HideHoverImage();
            return;
        }

        TroopGroup group = selectedTroopGroup;
        HideHoverImage();
        if (group == null) return;

        switch (order)
        {
            case GroundOrder.Defend:
                group.SetTask(TroopGroupTask.Defend, hit.point);
                if (orderFlags != null) orderFlags.ShowDefendFlag(group, hit.point);
                break;
            case GroundOrder.Attack:
                group.SetTask(TroopGroupTask.Attack, hit.point);
                if (orderFlags != null) orderFlags.ShowAttackFlag(group, hit.point);
                break;
        }
        mainUI.ToggleTroop();
        hovering = false;
    }

    private void HideHoverImage()
    {
        if (hoverImage != null) hoverImage.gameObject.SetActive(false);
        hovering = false;
        SetHoverHint(string.Empty);
    }

    /// <summary>
    /// Mezi dvěma kliknutími rozkazu vymění ikonu u myši a popisek (např. krystal -> sklad).
    /// </summary>
    private void ShowOrderCursor(Sprite sprite, string hint)
    {
        if (hoverImage != null && sprite != null) hoverImage.sprite = sprite;
        SetHoverHint(hint);
    }

    /// <summary>
    /// Nastaví popisek vedle ikony u myši. Prázdný text popisek schová.
    /// </summary>
    private void SetHoverHint(string hint)
    {
        bool show = !string.IsNullOrEmpty(hint);
        if (hoverHintText != null) hoverHintText.text = hint;
        if (hoverHint != null && hoverHint.activeSelf != show) hoverHint.SetActive(show);
    }

    private void TroopSpawnRejected(int groupId, int spriteIndex)
    {
        // Rejection can arrive after the player selected another group. Reconcile
        // the requested slot with the actual group contents.
        if (selectedTroopGroup == null || selectedTroopGroup.GroupId != groupId)
            return;

        TroopSlot rejectedSlot = GetTroopSlot(spriteIndex);
        if (rejectedSlot == null || rejectedSlot.GetIcon() == null)
            return;

        Troop existingTroop = null;
        foreach (Troop troop in selectedTroopGroup.Units)
        {
            if (troop != null && troop.groupSpriteIndex == spriteIndex)
            {
                existingTroop = troop;
                break;
            }
        }

        rejectedSlot.hasTroop = existingTroop != null;
        rejectedSlot.icon.sprite = existingTroop != null ? GetTroopSprite(existingTroop.Type) : null;
        rejectedSlot.icon.gameObject.SetActive(existingTroop != null);
    }

    private void TroopSpawnAccepted(int groupId, int spriteIndex, TroopType troopType)
    {
        if (selectedTroopGroup == null || selectedTroopGroup.GroupId != groupId)
            return;

        ShowTroopInSlot(spriteIndex, troopType);
    }

    private void TroopDeleted(Troop troop)
    {
        if (troop == null || selectedTroopGroup == null)
            return;

        if (troop.Group == selectedTroopGroup)
        {
            TroopSlot troopSlot = GetTroopSlot(troop.groupSpriteIndex);
            if (troopSlot != null && troopSlot.GetIcon() != null)
            {
                troopSlot.icon.sprite = null;
                troopSlot.hasTroop = false;
                troopSlot.icon.gameObject.SetActive(false);
            }
        }
    }

    void Start()
    {
        hoverImage.gameObject.SetActive(false);
        // Ikony mají různý poměr stran – bez tohoto by se roztáhly do tvaru obrázku
        hoverImage.preserveAspect = true;

        if (orderFlags == null) orderFlags = GetComponent<OrderFlags>();

        troopSpawner = GetComponent<TroopSpawner>();
        if(troopSpawner == null)
        {
            Debug.LogError("TroopSpawner reference is not set in TroopUIController.");
        }
        if (troopSpawner != null)
        {
            troopSpawner.SpawnRequestRejected += TroopSpawnRejected;
            troopSpawner.SpawnRequestAccepted += TroopSpawnAccepted;
        }

        if (refillToggle != null)
        {
            refillToggle.SetIsOnWithoutNotify(false);
            refillToggle.onValueChanged.AddListener(OnRefillToggleChanged);
            UpdateRefillIcon();
        }

        StartCoroutine(WaitForInputManager());
    }

    private void OnDestroy()
    {
        if (troopSpawner != null)
        {
            troopSpawner.SpawnRequestRejected -= TroopSpawnRejected;
            troopSpawner.SpawnRequestAccepted -= TroopSpawnAccepted;
        }
        if (selectedTroopGroup != null)
        {
            selectedTroopGroup.UnitDespawned -= TroopDeleted;
            selectedTroopGroup.UnitAdded -= TroopAdded;
        }
        if (refillToggle != null)
            refillToggle.onValueChanged.RemoveListener(OnRefillToggleChanged);

        // Ovládání žije dál v InputManageru – bez odhlášení by volalo zničený objekt
        if (controls != null)
        {
            controls.UI.Point.performed -= OnPointMoved;
            controls.UI.Click.performed -= OnClickPressed;
            controls.UI.Click.canceled -= OnClickReleased;
        }
    }

    void Update()
    {
        UpdateStatusText();
        UpdateGoalText();
        UpdateGroupFollow();
    }

    /// <summary>
    /// Volá TroopSlot, když na slot s jednotkou najede myš (troop) nebo z něj odjede (null).
    /// </summary>
    public void SetHoveredSlotTroop(Troop troop)
    {
        hoveredSlotTroop = troop;
    }

    /// <summary>
    /// Když je otevřený panel jednotek, kamera i kroužek sledují vybranou skupinu.
    /// Když je myš nad slotem s jednotkou, kamera jede za tou jednotkou.
    /// </summary>
    private void UpdateGroupFollow()
    {
        // Kopie hráče ostatních klientů – kameru ovládá jen vlastník
        if (mainUI == null || !mainUI.IsOwner) return;
        if (inspector == null) inspector = GetComponent<Inspector>();
        if (cameraController == null) cameraController = GetComponent<CameraController>();
        if (inspector == null || cameraController == null) return;

        bool panelOpen = mainUI.TroopOn;

        // Myš je nad slotem s jednotkou – kroužek pod ni dá Inspector sám (ShowTroopFromUi),
        // tady jen posuneme kameru
        if (panelOpen && hoveredSlotTroop != null)
        {
            inspector.HideGroupSelection();
            cameraController.SledujBod(hoveredSlotTroop.transform.position);
            return;
        }

        // Skupina má jednotky – kroužek a kamera jdou do středu největšího shluku
        if (panelOpen && selectedTroopGroup != null && selectedTroopGroup.HasUnits())
        {
            Vector3 center = selectedTroopGroup.GetCrowdCenter(groupCrowdRadius);
            inspector.ShowGroupSelection(center, groupSelectionScale);
            cameraController.SledujBod(center);
            return;
        }

        // Panel je zavřený nebo skupina nemá jednotky – kamera je volná
        inspector.HideGroupSelection();
        cameraController.PrestanSledovat();
    }

    // Ukáže stav vybrané skupiny. Stav se mění v AI na serveru, proto ho hlídáme každý snímek.
    private void UpdateStatusText()
    {
        if (statusText == null || selectedTroopGroup == null) return;

        TroopGroupState state = selectedTroopGroup.State;
        if (statusShown && state == shownState) return;

        statusText.text = GetStatusName(state);
        statusText.color = GetStatusColor(state);
        shownState = state;
        statusShown = true;
    }

    /// <summary>
    /// Ukáže název vybrané skupiny v barvě její záložky a lehce obarví pozadí troop UI.
    /// </summary>
    private void UpdateGroupHeader()
    {
        if (selectedTroopGroup == null) return;

        Color color = GetGroupColor(selectedTroopGroup.GroupId);

        if (groupNameText != null)
        {
            groupNameText.text = "Skupina " + GetGroupLetter(selectedTroopGroup.GroupId);
            groupNameText.color = color;
        }

        if (groupBackground != null)
        {
            // Bílá = původní barva pozadí, takže jen trochu přimícháme barvu skupiny
            Color backgroundColor = Color.Lerp(Color.white, color, groupTintStrength);
            groupBackground.color = backgroundColor;
        }
    }

    // Písmeno skupiny jako na záložkách (1 = A, 2 = B, ...)
    private string GetGroupLetter(int groupId)
    {
        if (groupId == 1) return "A";
        if (groupId == 2) return "B";
        if (groupId == 3) return "C";
        if (groupId == 4) return "D";
        return groupId.ToString();
    }

    // Barva záložky skupiny (skupina 1 = první barva v seznamu)
    private Color GetGroupColor(int groupId)
    {
        int index = groupId - 1;
        if (groupColors == null || index < 0 || index >= groupColors.Length) return Color.white;
        return groupColors[index];
    }

    // Ukáže cíl (úkol) vybrané skupiny. Mění se jen při novém rozkazu.
    private void UpdateGoalText()
    {
        if (goalText == null || selectedTroopGroup == null) return;

        TroopGroupTask task = selectedTroopGroup.Task;
        if (goalShown && task == shownTask) return;

        goalText.text = "Cíl: " + GetGoalName(task);
        shownTask = task;
        goalShown = true;
    }

    // Český popisek cíle skupiny
    private string GetGoalName(TroopGroupTask task)
    {
        switch (task)
        {
            case TroopGroupTask.Attack: return "útok";
            case TroopGroupTask.Defend: return "obrana";
            case TroopGroupTask.Harvest: return "sběr a stavění budov";
            case TroopGroupTask.Scout: return "průzkum";
            case TroopGroupTask.Patrol: return "hlídka";
            default: return "žádný";
        }
    }

    // Český popisek pro stav skupiny
    private string GetStatusName(TroopGroupState state)
    {
        switch (state)
        {
            case TroopGroupState.Attacking: return "ÚTOČÍ";
            case TroopGroupState.Fleeing: return "UTÍKÁ";
            case TroopGroupState.Harvesting: return "TĚŽÍ";
            case TroopGroupState.Scouting: return "PRŮZKUM";
            case TroopGroupState.Moving: return "PŘESUN";
            case TroopGroupState.Depositing: return "VYKLÁDÁ";
            case TroopGroupState.Patrolling: return "HLÍDKUJE";
            case TroopGroupState.Returning: return "VRACÍ SE";
            default: return "ČEKÁ";
        }
    }

    // Barva textu pro stav skupiny (nastavuje se v Inspektoru)
    private Color GetStatusColor(TroopGroupState state)
    {
        switch (state)
        {
            case TroopGroupState.Attacking: return attackingColor;
            case TroopGroupState.Fleeing: return fleeingColor;
            case TroopGroupState.Harvesting: return harvestingColor;
            case TroopGroupState.Scouting: return scoutingColor;
            case TroopGroupState.Moving: return movingColor;
            case TroopGroupState.Depositing: return depositingColor;
            case TroopGroupState.Patrolling: return patrollingColor;
            case TroopGroupState.Returning: return returningColor;
            default: return idleColor;
        }
    }
    private IEnumerator WaitForInputManager()
    {
        yield return new WaitUntil(() => InputManager.StaticClass != null);
        if (InputManager.StaticClass != null && InputManager.StaticClass.Controls != null)
        {
            controls = InputManager.StaticClass.Controls;
            // Pojmenované metody (ne lambdy), aby šly v OnDestroy zase odebrat
            controls.UI.Point.performed += OnPointMoved;
            controls.UI.Click.performed += OnClickPressed;
            controls.UI.Click.canceled += OnClickReleased;
        }
    }

    private void OnPointMoved(UnityEngine.InputSystem.InputAction.CallbackContext ctx)
    {
        MouseMoved(ctx.ReadValue<Vector2>());
    }

    private void OnClickPressed(UnityEngine.InputSystem.InputAction.CallbackContext ctx)
    {
        MouseCursorPressed();
    }

    private void OnClickReleased(UnityEngine.InputSystem.InputAction.CallbackContext ctx)
    {
        MouseCursorReleased();
    }
}
