using System;
using System.Collections.Generic;
using Unity.Netcode;
using Unity.Services.Matchmaker.Models;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class ResearchUiController : NetworkBehaviour
{
    [SerializeField] private Transform uiPanel;
    [SerializeField] private Transform ResearchParent;
    [SerializeField] private GameObject doctrinePrefab;
    [SerializeField] private GameObject researchPrefab;
    [SerializeField] private Vector2 gridSpacing = new Vector2(200, 200);
    [SerializeField] private GameObject researchParent;

    [Header("Čáry návazností výzkumů")]
    [Tooltip("Textura čáry. Když je prázdná, čára je jen jednobarevná.")]
    [SerializeField] private Sprite lineSprite;
    [Tooltip("Barva čáry.")]
    [SerializeField] private Color lineColor = Color.white;
    [Tooltip("Tloušťka čáry v pixelech.")]
    [SerializeField] private float lineThickness = 6f;
    [Tooltip("Jak daleko od středu tlačítka čára začíná a končí (zhruba polovina velikosti ikony).")]
    [SerializeField] private float lineOffset = 65f;

    [Header("Kruhové rozložení výzkumů")]
    [Tooltip("Vzdálenost mezi kruhy. Každá další úroveň závislosti je o tolik dál od středu.")]
    [SerializeField] private float ringDistance = 220f;
    [Tooltip("Největší úhel, do kterého se rozevře větev dál od středu (ve stupních).")]
    [SerializeField] private float maxBranchAngle = 90f;
    [Tooltip("O kolik jde tlačítko při tažení natáhnout dál, než je jeho čára dlouhá.")]
    [SerializeField] private float maxStretch = 80f;
    [Tooltip("Mapa výzkumů (posun a zoom). Po vytvoření výzkumů se vrátí na střed.")]
    [SerializeField] private ResearchMapView mapView;

    // Výzkumy vybrané doktríny, ze kterých se staví strom.
    private readonly List<ResearchDefinition> doctrineResearches = new List<ResearchDefinition>();

    private ResearchInspectorUI inspectorUI;
    private Vector3 position;
    private bool isVisible = false;
    private PlayerTechnology playerTechnology;
    private readonly List<ResearchPopup> researchPopups = new List<ResearchPopup>();

    // Ikona cheat doktríny v menu (null, když hráč cheat doktrínu nemá)
    private GameObject cheatDoctrineIcon;
    private bool cheatDoctrineShown = false;

    private void Update()
    {
        // Klávesy čte jen hráč, kterému menu patří
        if (!IsOwner) return;
        if (Keyboard.current == null) return;

        if (Keyboard.current.numpadMultiplyKey.wasPressedThisFrame)
            ShowCheatDoctrine();
    }

    /// <summary>
    /// Ukáže v menu skrytou cheat doktrínu (jen pro testování).
    /// </summary>
    private void ShowCheatDoctrine()
    {
        if (cheatDoctrineIcon == null || cheatDoctrineShown) return;

        cheatDoctrineShown = true;
        cheatDoctrineIcon.SetActive(true);
        Debug.Log("[ResearchUiController] Cheat doktrína je odkrytá");
    }

    private void Start()
    {
        playerTechnology = GetComponent<PlayerTechnology>();
        inspectorUI = GetComponent<ResearchInspectorUI>();

        SpawnDoctrinePrefabs();
        inspectorUI.SetPlayerTechnology(playerTechnology);
        AddEmptyClick();
    }

    /// <summary>
    /// Přidá na pozadí research menu skript, který po kliknutí do prázdna zruší výběr.
    /// </summary>
    private void AddEmptyClick()
    {
        MainUI mainUI = GetComponent<MainUI>();
        if (mainUI == null || mainUI.researchParent == null) return;

        ResearchEmptyClick emptyClick = mainUI.researchParent.AddComponent<ResearchEmptyClick>();
        emptyClick.Setup(inspectorUI);
    }


    public void SpawnDoctrinePrefabs()
    {
        int cycle = 0;

foreach (DoctrineDefinition doctrine in playerTechnology.Doctrines)
{
    if (doctrine.DoctrineType == DoctrineType.None)
        continue;

    GameObject spawnedDoctrine = Instantiate(doctrinePrefab, uiPanel);

    // Cheat doktrína je na začátku skrytá, ukáže se až klávesou * (viz Update)
    if (doctrine.DoctrineType == DoctrineType.Cheat)
    {
        cheatDoctrineIcon = spawnedDoctrine;
        spawnedDoctrine.SetActive(false);
    }

    RectTransform rect = spawnedDoctrine.GetComponent<RectTransform>();

    int column = cycle / 4;
    int row = cycle % 4;

    rect.anchoredPosition = new Vector2(
        column * gridSpacing.x,
        -row * gridSpacing.y
    );

    DoctrinePopup doctrinePopup = spawnedDoctrine.GetComponent<DoctrinePopup>();
    doctrinePopup.Fill(doctrine);

    cycle++;

    doctrinePopup.Opened += inspectorUI.ClickDoctrine;
    doctrinePopup.Hovered += inspectorUI.HoverDoctrine;

}

    }

    /// <summary>
    /// Odstraní z menu tlačítka všech doktrín (volá se po výběru doktríny).
    /// </summary>
    private void RemoveDoctrineButtons()
    {
        foreach (Transform child in uiPanel)
        {
            if (child.GetComponent<DoctrinePopup>() != null)
                Destroy(child.gameObject);
        }

        // Cheat doktrína je taky pryč, klávesa * už ji neukáže
        cheatDoctrineIcon = null;
        Debug.Log("[ResearchUiController] Doktrína vybrána, tlačítka doktrín odstraněna");
    }

    private void hideIcons(bool wasOpened, DoctrinePopup notThisOne)
    {
        if(!wasOpened)
        {
            showIcons();
            return;
        }
        foreach (Transform child in uiPanel)
        {
            DoctrinePopup popupIcon = child.GetComponent<DoctrinePopup>();

            if (popupIcon != null && popupIcon != notThisOne)
            {
                child.GameObject().SetActive(false);
            }
        }
    }
    private void showIcons()
    {
        foreach (Transform child in uiPanel)
        {
            // Skrytou cheat doktrínu neukazovat, dokud ji hráč neodkryl
            if (child.gameObject == cheatDoctrineIcon && !cheatDoctrineShown)
                continue;

            child.GameObject().SetActive(true);
        }
    }

    [ClientRpc]
    public void SpawnResearchPrefabsClientRpc(DoctrineType Doctrinetype)
    {
        DoctrineDefinition selectedDoctrine = null;
        foreach (DoctrineDefinition doctrine in playerTechnology.Doctrines)
        {
            if (doctrine.DoctrineType == Doctrinetype)
            {
                selectedDoctrine = doctrine;
            }
        }
        if (selectedDoctrine == null)
            return;

        // Doktrína jde vybrat jen jednou za hru, tlačítka doktrín už nejsou potřeba
        RemoveDoctrineButtons();

        researchParent.SetActive(true);
        Debug.Log("Client rpc spawn research");

        doctrineResearches.Clear();
        foreach (ResearchDefinition research in selectedDoctrine.Researches)
        {
            if (research != null)
                doctrineResearches.Add(research);
        }

        // Výzkumy, které na ničem nezávisí, jsou základ stromu.
        List<ResearchDefinition> roots = GetChildResearches(null);

        if (roots.Count == 1)
        {
            // Jeden základní výzkum dáme doprostřed, ostatní kolem něj.
            SpawnResearchButton(roots[0], Vector2.zero, null);
            PlaceChildren(roots[0], 0, 90f, 360f);
        }
        else
        {
            // Víc základních výzkumů rozprostřeme do kruhu kolem prázdného středu.
            PlaceChildren(null, 0, 90f, 360f);
        }

        SpawnResearchLines();

        if (mapView != null)
            mapView.ResetView();
    }

    /// <summary>
    /// Rozmístí výzkumy, které závisí na "parent", do výseče kolem jeho směru.
    /// Každá další úroveň je o jeden kruh dál od středu.
    /// </summary>
    /// <param name="parent">Výzkum, na kterém závisí (null = základní výzkumy).</param>
    /// <param name="parentDepth">Na kolikátém kruhu je parent (0 = střed).</param>
    /// <param name="centerAngle">Směr větve ve stupních (90 = nahoru).</param>
    /// <param name="sector">Jak široká výseč (ve stupních) je pro děti k dispozici.</param>
    private void PlaceChildren(ResearchDefinition parent, int parentDepth, float centerAngle, float sector)
    {
        List<ResearchDefinition> children = GetChildResearches(parent);
        if (children.Count == 0)
            return;

        // Dál od středu se větve rozevírají jen trochu, ne do celého kruhu.
        if (parentDepth > 0 && sector > maxBranchAngle)
            sector = maxBranchAngle;

        float childSector = sector / children.Count;
        ResearchPopup parentPopup = FindPopup(parent);

        for (int i = 0; i < children.Count; i++)
        {
            ResearchDefinition child = children[i];

            // Ochrana: každý výzkum se vytvoří jen jednou.
            if (FindPopup(child) != null)
                continue;

            // Děti se rozdělí rovnoměrně po výseči, každé má uprostřed svůj kousek.
            float angle = centerAngle - sector / 2f + childSector * (i + 0.5f);
            int depth = parentDepth + 1;
            Vector2 position = AngleToDirection(angle) * depth * ringDistance;

            SpawnResearchButton(child, position, parentPopup);
            PlaceChildren(child, depth, angle, childSector);
        }
    }

    /// <summary>
    /// Vrátí výzkumy, které jsou ve stromu přímo pod "parent".
    /// Pro parent = null vrátí základní výzkumy (bez požadavků).
    /// </summary>
    private List<ResearchDefinition> GetChildResearches(ResearchDefinition parent)
    {
        List<ResearchDefinition> children = new List<ResearchDefinition>();

        foreach (ResearchDefinition research in doctrineResearches)
        {
            if (GetLayoutParent(research) == parent)
                children.Add(research);
        }

        return children;
    }

    /// <summary>
    /// Výzkum, pod který se ve stromu tento výzkum zavěsí:
    /// první požadovaný výzkum, který je ve stejné doktríně. Jinak null.
    /// </summary>
    private ResearchDefinition GetLayoutParent(ResearchDefinition research)
    {
        if (research.RequiredResearches == null)
            return null;

        foreach (ResearchDefinition required in research.RequiredResearches)
        {
            if (required != null && doctrineResearches.Contains(required))
                return required;
        }

        return null;
    }

    /// <summary>
    /// Převede úhel ve stupních na směr (0 = doprava, 90 = nahoru).
    /// </summary>
    private Vector2 AngleToDirection(float angle)
    {
        float radians = angle * Mathf.Deg2Rad;
        return new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
    }

    /// <summary>
    /// Vytvoří tlačítko výzkumu na dané pozici a nastaví mu domovskou pozici pro pružný návrat.
    /// </summary>
    private void SpawnResearchButton(ResearchDefinition research, Vector2 position, ResearchPopup parentPopup)
    {
        GameObject spawnedResearch = Instantiate(researchPrefab, ResearchParent);

        RectTransform rect = spawnedResearch.GetComponent<RectTransform>();
        // Kotva doprostřed, střed mapy je pozice (0, 0).
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;

        ResearchPopup researchPopup = spawnedResearch.GetComponent<ResearchPopup>();
        researchPopup.Fill(research);
        researchPopup.Opened += inspectorUI.ClickResearch;
        // Až po ClickResearch, aby už inspektor věděl, jestli je výzkum vybraný.
        researchPopup.Opened += CenterResearch;
        researchPopup.Hovered += inspectorUI.HoverResearch;

        // Tlačítko jde odtáhnout jen kousek dál, než je délka čáry k výzkumu, na kterém závisí.
        RectTransform parentRect = null;
        float maxDistance = maxStretch;
        if (parentPopup != null)
        {
            parentRect = parentPopup.GetComponent<RectTransform>();
            maxDistance = Vector2.Distance(position, parentRect.anchoredPosition) + maxStretch;
        }
        researchPopup.SetHome(position, parentRect, maxDistance);

        researchPopups.Add(researchPopup);
    }

    /// <summary>
    /// Po vybrání výzkumu posune mapu tak, aby byl uprostřed.
    /// </summary>
    private void CenterResearch(ResearchDefinition research)
    {
        // Druhé kliknutí výběr ruší, mapa pak zůstane, kde je.
        if (!inspectorUI.IsResearchSelected(research)) return;

        ResearchPopup popup = FindPopup(research);
        if (popup == null || mapView == null) return;

        mapView.MoveToCenter(popup.HomePosition);
    }

    /// <summary>
    /// Spojí každý výzkum čárou se všemi výzkumy, které vyžaduje.
    /// </summary>
    private void SpawnResearchLines()
    {
        foreach (ResearchPopup popup in researchPopups)
        {
            ResearchDefinition research = popup.Research;
            if (research == null || research.RequiredResearches == null)
                continue;

            foreach (ResearchDefinition required in research.RequiredResearches)
            {
                ResearchPopup requiredPopup = FindPopup(required);

                // Požadovaný výzkum není v menu (např. startovní technologie).
                if (requiredPopup == null)
                    continue;

                SpawnLine(requiredPopup.GetComponent<RectTransform>(), popup.GetComponent<RectTransform>());
            }
        }
    }

    /// <summary>
    /// Najde tlačítko výzkumu v menu, případně vrátí null.
    /// </summary>
    private ResearchPopup FindPopup(ResearchDefinition research)
    {
        if (research == null)
            return null;

        foreach (ResearchPopup popup in researchPopups)
        {
            if (popup != null && popup.Research == research)
                return popup;
        }

        return null;
    }

    /// <summary>
    /// Vytvoří 2D čáru (UI Image) mezi dvěma tlačítky. Čára je sleduje sama (ResearchLine).
    /// </summary>
    private void SpawnLine(RectTransform from, RectTransform to)
    {
        GameObject line = new GameObject("ResearchLine");
        RectTransform rect = line.AddComponent<RectTransform>();
        rect.SetParent(ResearchParent, false);

        Image image = line.AddComponent<Image>();
        image.sprite = lineSprite;
        image.color = lineColor;
        // Čára nesmí zachytávat myš, jinak by blokovala tlačítka a posun mapy.
        image.raycastTarget = false;

        ResearchLine researchLine = line.AddComponent<ResearchLine>();
        researchLine.Setup(from, to, lineOffset, lineThickness);

        // Čáry se kreslí pod tlačítky.
        rect.SetAsFirstSibling();
    }

    private void HidePopups(ResearchPopup notThisOne, ResearchDefinition ignoredResearch)
    {
        if (notThisOne == null)
            return;

        for (int i = researchPopups.Count - 1; i >= 0; i--)
        {
            ResearchPopup popup = researchPopups[i];
            if (popup == null || popup == notThisOne)
                continue;

            popup.GameObject().SetActive(false);
        }
    }
    private void ShowPopups()
    {
        for (int i = researchPopups.Count - 1; i >= 0; i--)
        {
            ResearchPopup popup = researchPopups[i];

            popup.GameObject().SetActive(true);
        }
    }
}
