using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Kreslí přes obrázek minimapy ikony jednotek a budov.
/// Svoje jednotky a budovy ukazuje vždy, nepřátelské jen když je hráč vidí (nejsou v mlze).
/// Dej na objekt s RawImage minimapy (vedle MinimapClickUI).
/// </summary>
[RequireComponent(typeof(RawImage))]
public class MinimapIcons : MonoBehaviour
{
    [System.Serializable]
    public class TroopIcon
    {
        public TroopType Type;
        public Sprite Icon;
    }

    [System.Serializable]
    public class BuildingIcon
    {
        public Building.BuildingType Type;
        public Sprite Icon;
    }

    [Header("Ikony")]
    [SerializeField] private List<TroopIcon> troopIcons = new List<TroopIcon>();
    [SerializeField] private List<BuildingIcon> buildingIcons = new List<BuildingIcon>();
    [Tooltip("Kolečko pod ikonou, obarví se podle týmu.")]
    [SerializeField] private Sprite backgroundSprite;

    [Header("Vzhled")]
    [Tooltip("Velikost ikony jednotky v procentech šířky minimapy.")]
    [SerializeField] private float troopIconPercent = 15f;
    [Tooltip("Velikost ikony budovy v procentech šířky minimapy.")]
    [SerializeField] private float buildingIconPercent = 21f;
    [SerializeField] private Color friendlyColor = new Color(0.2f, 0.6f, 1f, 0.9f);
    [SerializeField] private Color enemyColor = new Color(1f, 0.25f, 0.2f, 0.9f);

    [Header("Obnovování")]
    [Tooltip("Jak často se ikony přepočítají (sekundy).")]
    [SerializeField] private float refreshInterval = 0.1f;

    private RawImage minimapImage;
    private RectTransform minimapRect;
    private Camera minimapCamera;
    private float refreshTimer;
    private float nextCameraSearch;

    // Připravené ikony – znovu je používáme, místo vytváření nových každý snímek
    private List<Image> backgrounds = new List<Image>();
    private List<Image> icons = new List<Image>();
    private int usedIcons;

    private void Awake()
    {
        minimapImage = GetComponent<RawImage>();
        minimapRect = GetComponent<RectTransform>();
    }

    private void Update()
    {
        refreshTimer += Time.unscaledDeltaTime;
        if (refreshTimer < refreshInterval) return;
        refreshTimer = 0f;

        if (minimapCamera == null) FindMinimapCamera();
        if (minimapCamera == null) return;

        RefreshIcons();
    }

    /// <summary>
    /// Kamera minimapy je ve scéně mapy. Poznáme ji podle toho, že kreslí do stejné textury,
    /// jakou ukazuje náš RawImage.
    /// </summary>
    private void FindMinimapCamera()
    {
        // Hledání je pomalé, tak to nezkoušíme každý snímek
        if (Time.unscaledTime < nextCameraSearch) return;
        nextCameraSearch = Time.unscaledTime + 1f;

        if (minimapImage.texture == null) return;

        Camera[] cameras = FindObjectsByType<Camera>(FindObjectsInactive.Include);
        foreach (Camera camera in cameras)
        {
            if (camera.targetTexture == minimapImage.texture)
            {
                minimapCamera = camera;
                return;
            }
        }
    }

    private void RefreshIcons()
    {
        usedIcons = 0;

        foreach (Building building in Building.AllBuildings)
        {
            if (building == null || !building.IsSpawned) continue;

            bool mine = building.IsMine();
            if (!mine && !building.IsModelVisibleLocally()) continue;

            PlaceIcon(building.transform.position, GetBuildingSprite(building.Type), mine, buildingIconPercent);
        }

        foreach (Troop troop in Troop.AllTroops)
        {
            if (troop == null || !troop.IsSpawned) continue;

            bool mine = troop.IsMine();
            if (!mine && !troop.IsModelVisibleLocally()) continue;

            PlaceIcon(troop.transform.position, GetTroopSprite(troop.Type), mine, troopIconPercent);
        }

        // Ikony, které tentokrát nebyly potřeba, schováme
        for (int i = usedIcons; i < backgrounds.Count; i++)
        {
            if (backgrounds[i].gameObject.activeSelf) backgrounds[i].gameObject.SetActive(false);
        }
    }

    /// <summary>
    /// Umístí další volnou ikonu na místo, kde je objekt na minimapě.
    /// </summary>
    private void PlaceIcon(Vector3 worldPosition, Sprite sprite, bool mine, float sizePercent)
    {
        // 0..1 = objekt je v záběru kamery minimapy
        Vector3 viewport = minimapCamera.WorldToViewportPoint(worldPosition);
        if (viewport.x < 0f || viewport.x > 1f || viewport.y < 0f || viewport.y > 1f) return;

        if (usedIcons >= backgrounds.Count) CreateIcon();

        Image background = backgrounds[usedIcons];
        Image icon = icons[usedIcons];
        usedIcons++;

        Rect rect = minimapRect.rect;
        float size = rect.width * sizePercent / 100f;

        RectTransform backgroundRect = background.rectTransform;
        backgroundRect.anchoredPosition = new Vector2(viewport.x * rect.width, viewport.y * rect.height);
        backgroundRect.sizeDelta = new Vector2(size, size);

        if (mine) background.color = friendlyColor;
        else background.color = enemyColor;

        icon.sprite = sprite;
        icon.enabled = sprite != null;

        if (!background.gameObject.activeSelf) background.gameObject.SetActive(true);
    }

    /// <summary>
    /// Vytvoří jednu ikonu: barevné kolečko a v něm obrázek jednotky nebo budovy.
    /// </summary>
    private void CreateIcon()
    {
        GameObject backgroundObject = new GameObject("MinimapIcon", typeof(RectTransform), typeof(Image));
        backgroundObject.transform.SetParent(transform, false);
        Image background = backgroundObject.GetComponent<Image>();
        background.sprite = backgroundSprite;
        background.raycastTarget = false; // kliknutí musí projít na minimapu

        // Kotva v levém dolním rohu minimapy – pozice je pak přímo viewport * velikost
        RectTransform backgroundRect = background.rectTransform;
        backgroundRect.anchorMin = Vector2.zero;
        backgroundRect.anchorMax = Vector2.zero;
        backgroundRect.pivot = new Vector2(0.5f, 0.5f);

        GameObject iconObject = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        iconObject.transform.SetParent(backgroundObject.transform, false);
        Image icon = iconObject.GetComponent<Image>();
        icon.raycastTarget = false;
        icon.preserveAspect = true;

        // Ikona vyplní kolečko s malým okrajem
        RectTransform iconRect = icon.rectTransform;
        iconRect.anchorMin = new Vector2(0.1f, 0.1f);
        iconRect.anchorMax = new Vector2(0.9f, 0.9f);
        iconRect.offsetMin = Vector2.zero;
        iconRect.offsetMax = Vector2.zero;

        backgrounds.Add(background);
        icons.Add(icon);
    }

    private Sprite GetTroopSprite(TroopType type)
    {
        foreach (TroopIcon entry in troopIcons)
        {
            if (entry != null && entry.Type == type) return entry.Icon;
        }
        return null;
    }

    private Sprite GetBuildingSprite(Building.BuildingType type)
    {
        foreach (BuildingIcon entry in buildingIcons)
        {
            if (entry != null && entry.Type == type) return entry.Icon;
        }
        return null;
    }
}
