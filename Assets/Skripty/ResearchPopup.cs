
using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class ResearchPopup : MonoBehaviour, UnityEngine.EventSystems.IPointerEnterHandler,
    IBeginDragHandler, IDragHandler, IEndDragHandler
{
    [Header("Button")]
    [SerializeField] private Button iconButton;

    [Header("Icon")]
    [SerializeField] private Image iconImage;

    [Header("Pružný návrat po tažení")]
    [Tooltip("Síla pružiny, která táhne tlačítko zpět na jeho místo.")]
    [SerializeField] private float springStrength = 150f;
    [Tooltip("Tlumení kmitání. Menší číslo = tlačítko víc kmitá, než se zastaví.")]
    [SerializeField] private float springDamping = 6f;

    [Header("Přitahování kurzorem")]
    [Tooltip("Do jaké vzdálenosti od kurzoru jsou tlačítka přitahována.")]
    [SerializeField] private float cursorPullRadius = 150f;
    [Tooltip("Síla přitahování ke kurzoru. Když je stejná jako springStrength, tlačítko se posune zhruba napůl ke kurzoru.")]
    [SerializeField] private float cursorPullStrength = 100f;

    // Údaje pro tažení a pružný návrat.
    private RectTransform rect;
    private Canvas canvas;
    private Vector2 homePosition;
    private RectTransform parentResearch; // tlačítko výzkumu, na kterém tento závisí (může být null)
    private float maxDistance;
    private Vector2 dragOffset;
    private Vector2 velocity;
    private bool isDragging;

    public event Action<ResearchDefinition> Opened;
    public event Action<ResearchDefinition> Hovered;

    public bool IsVisible { get; private set; }

    private ResearchDefinition currentResearch;

    /// <summary>Výzkum, který toto tlačítko zobrazuje.</summary>
    public ResearchDefinition Research
    {
        get { return currentResearch; }
    }

    /// <summary>Místo v mapě, kam se tlačítko vždy vrací.</summary>
    public Vector2 HomePosition
    {
        get { return homePosition; }
    }

    private void Awake()
    {
        if (iconButton != null)
            iconButton.onClick.AddListener(IconClick);
    }

    private void OnDestroy()
    {
        if (iconButton != null)
            iconButton.onClick.RemoveListener(IconClick);
    }

    private void IconClick()
    {
        Opened?.Invoke(currentResearch);
    }

    public void OnPointerEnter(UnityEngine.EventSystems.PointerEventData eventData) => Hovered?.Invoke(currentResearch);

    /// <summary>
    /// Nastaví domovskou pozici tlačítka a jak daleko ho jde odtáhnout.
    /// </summary>
    /// <param name="position">Pozice, kam se tlačítko vždy vrátí.</param>
    /// <param name="parent">Tlačítko výzkumu, na kterém tento závisí (null = žádné).</param>
    /// <param name="maxDistanceFromParent">Nejdelší vzdálenost od parenta (nebo od domova, když parent není).</param>
    public void SetHome(Vector2 position, RectTransform parent, float maxDistanceFromParent)
    {
        rect = GetComponent<RectTransform>();
        canvas = GetComponentInParent<Canvas>();
        homePosition = position;
        parentResearch = parent;
        maxDistance = maxDistanceFromParent;
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        if (rect == null) return;
        if (eventData.button != PointerEventData.InputButton.Left) return;

        isDragging = true;
        velocity = Vector2.zero;

        // Zapamatujeme si, kde přesně jsme tlačítko chytili, aby neskočilo středem pod kurzor.
        dragOffset = rect.anchoredPosition - GetPointerPosition(eventData);
    }

    public void OnDrag(PointerEventData eventData)
    {
        // Tažení kolečkem nad tlačítkem posouvá celou mapu (tlačítko by ho jinak spolklo).
        if (eventData.button == PointerEventData.InputButton.Middle)
        {
            ResearchMapView mapView = GetComponentInParent<ResearchMapView>();
            if (mapView != null) mapView.OnDrag(eventData);
            return;
        }

        if (!isDragging) return;

        Vector2 target = GetPointerPosition(eventData) + dragOffset;
        rect.anchoredPosition = LimitDistance(target);
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        if (!isDragging) return;

        // Po puštění tlačítko vystřelí zpátky na své místo (řeší UpdateSpring).
        isDragging = false;
    }

    private void Update()
    {
        // Při tažení tlačítko drží myš, pružina ani kurzor na něj nepůsobí.
        if (rect == null || isDragging) return;

        UpdateSpring();
    }

    /// <summary>
    /// Pružina táhne tlačítko k domovu, kurzor ho přitahuje k sobě.
    /// Když kurzor rychle odjede, zbude jen pružina a tlačítko se domů vrátí s kmitáním.
    /// </summary>
    private void UpdateSpring()
    {
        // Omezení kroku, aby se pružina při záseku hry "neutrhla".
        float deltaTime = Mathf.Min(Time.unscaledDeltaTime, 0.033f);

        Vector2 toHome = homePosition - rect.anchoredPosition;
        Vector2 cursorPull = GetCursorPull();

        Vector2 force = toHome * springStrength + cursorPull;
        velocity += force * deltaTime;
        velocity -= velocity * springDamping * deltaTime;
        rect.anchoredPosition += velocity * deltaTime;

        // Když kurzor netahá, je skoro doma a skoro stojí, přichytí se přesně na místo.
        if (cursorPull == Vector2.zero && toHome.magnitude < 0.5f && velocity.magnitude < 5f)
        {
            rect.anchoredPosition = homePosition;
            velocity = Vector2.zero;
        }
    }

    /// <summary>
    /// Síla, kterou kurzor přitahuje tlačítko. Mimo cursorPullRadius je nulová.
    /// </summary>
    private Vector2 GetCursorPull()
    {
        if (Mouse.current == null) return Vector2.zero;

        RectTransform area = (RectTransform)rect.parent;
        Vector2 screenPosition = Mouse.current.position.ReadValue();
        Vector2 cursor;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(area, screenPosition, GetUICamera(), out cursor))
            return Vector2.zero;

        Vector2 toCursor = cursor - rect.anchoredPosition;
        float distance = toCursor.magnitude;
        if (distance >= cursorPullRadius)
            return Vector2.zero;

        // Čím blíž ke kurzoru, tím silnější tah. Na okraji pole je nulový,
        // takže tlačítko při odjezdu kurzoru nepoškubne.
        float closeness = 1f - distance / cursorPullRadius;
        return toCursor * cursorPullStrength * closeness;
    }

    /// <summary>
    /// Kamera UI: u Screen Space Overlay canvasu žádná (null).
    /// </summary>
    private Camera GetUICamera()
    {
        if (canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay)
            return null;

        return canvas.worldCamera;
    }

    /// <summary>
    /// Nepustí tlačítko dál od výzkumu, na kterém závisí, než je maxDistance.
    /// </summary>
    private Vector2 LimitDistance(Vector2 target)
    {
        Vector2 center = homePosition;
        if (parentResearch != null)
            center = parentResearch.anchoredPosition;

        Vector2 offset = target - center;
        if (offset.magnitude > maxDistance)
            offset = offset.normalized * maxDistance;

        return center + offset;
    }

    /// <summary>
    /// Pozice kurzoru v souřadnicích mapy výzkumů (rodiče tlačítka).
    /// </summary>
    private Vector2 GetPointerPosition(PointerEventData eventData)
    {
        RectTransform area = (RectTransform)rect.parent;
        Vector2 pointer;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(area, eventData.position, eventData.pressEventCamera, out pointer);
        return pointer;
    }

    /// <summary>
    /// Nastaví výzkum, který lze následně získat po kliknutí.
    /// </summary>
    public void Fill(ResearchDefinition data)
    {
        if (data == null)
        {
            Debug.LogError(
                "ResearchPopup: Fill obdržel null místo ResearchDefinition.",
                this
            );

            currentResearch = null;

            if (iconImage != null)
            {
                iconImage.sprite = null;
                iconImage.enabled = false;
            }

            return;
        }

        currentResearch = data;

        if (iconImage != null)
        {
            iconImage.sprite = data.Icon;
            iconImage.enabled = data.Icon != null;
        }
    }
}
