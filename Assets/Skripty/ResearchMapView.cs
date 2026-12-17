using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Mapa výzkumů: kolečkem myši se přibližuje a oddaluje (ke kurzoru),
/// tažením se stisknutým kolečkem (nebo levým tlačítkem) se mapa posouvá.
/// Patří na objekt s průhledným Image (aby chytal myš), obsah je jeho potomek.
/// </summary>
public class ResearchMapView : MonoBehaviour, IDragHandler, IScrollHandler
{
    [Header("Odkazy")]
    [Tooltip("Objekt s tlačítky výzkumů (Spawn). Ten se posouvá a zvětšuje.")]
    [SerializeField] private RectTransform content;

    [Header("Přiblížení")]
    [Tooltip("Přiblížení po otevření mapy (1 = normální velikost).")]
    [SerializeField] private float startZoom = 0.65f;
    [Tooltip("Kolikrát se mapa zvětší/zmenší za jeden krok kolečka.")]
    [SerializeField] private float zoomStep = 1.1f;
    [Tooltip("Nejmenší přiblížení (oddálení).")]
    [SerializeField] private float minZoom = 0.4f;
    [Tooltip("Největší přiblížení.")]
    [SerializeField] private float maxZoom = 2f;

    [Header("Posun")]
    [Tooltip("Jak daleko od středu jde mapu odsunout (v pixelech).")]
    [SerializeField] private float maxPan = 1500f;
    [Tooltip("Jde mapu posouvat i tažením levým tlačítkem myši (na prázdném místě mapy).")]
    [SerializeField] private bool allowLeftDrag = true;

    [Header("Posun na vybraný výzkum")]
    [Tooltip("Zhruba za kolik sekund mapa dojede na vybraný výzkum. Větší číslo = pomalejší posun.")]
    [SerializeField] private float centerTime = 0.4f;

    private bool isCentering;
    private Vector2 centerTarget;
    private Vector2 centerVelocity;

    /// <summary>
    /// Začne mapu hladce posouvat, dokud nebude dané místo mapy uprostřed.
    /// </summary>
    public void MoveToCenter(Vector2 mapPosition)
    {
        if (content == null) return;

        // Mapa se posune opačným směrem, než kde výzkum leží.
        centerTarget = LimitPosition(-mapPosition * content.localScale.x);
        centerVelocity = Vector2.zero;
        isCentering = true;
    }

    private void Update()
    {
        if (!isCentering) return;

        content.anchoredPosition = Vector2.SmoothDamp(content.anchoredPosition, centerTarget,
            ref centerVelocity, centerTime, Mathf.Infinity, Time.unscaledDeltaTime);

        // Skoro v cíli: přichytit přesně na místo a skončit.
        if (Vector2.Distance(content.anchoredPosition, centerTarget) < 0.5f)
        {
            content.anchoredPosition = centerTarget;
            isCentering = false;
        }
    }

    /// <summary>
    /// Vrátí mapu na střed a na výchozí přiblížení.
    /// </summary>
    public void ResetView()
    {
        if (content == null) return;

        isCentering = false;
        content.anchoredPosition = Vector2.zero;
        content.localScale = new Vector3(startZoom, startZoom, 1f);
    }

    /// <summary>
    /// Tažení se stisknutým kolečkem (nebo levým tlačítkem) posouvá mapu přesně s kurzorem.
    /// </summary>
    public void OnDrag(PointerEventData eventData)
    {
        if (content == null) return;

        bool middle = eventData.button == PointerEventData.InputButton.Middle;
        bool left = allowLeftDrag && eventData.button == PointerEventData.InputButton.Left;
        if (!middle && !left) return;

        // Hráč posouvá mapu sám, automatický posun mu do toho nemluví.
        isCentering = false;

        // Pozice kurzoru teď a v minulém snímku, převedené do souřadnic mapy.
        RectTransform area = (RectTransform)content.parent;
        Vector2 pointerNow;
        Vector2 pointerBefore;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(area, eventData.position, eventData.pressEventCamera, out pointerNow);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(area, eventData.position - eventData.delta, eventData.pressEventCamera, out pointerBefore);

        SetPosition(content.anchoredPosition + (pointerNow - pointerBefore));
    }

    /// <summary>
    /// Kolečko přibližuje/oddaluje. Místo pod kurzorem zůstane pod kurzorem.
    /// </summary>
    public void OnScroll(PointerEventData eventData)
    {
        if (content == null) return;

        float scroll = eventData.scrollDelta.y;
        if (scroll == 0f) return;

        isCentering = false;

        float zoom = content.localScale.x;
        if (scroll > 0f)
            zoom = zoom * zoomStep;
        else
            zoom = zoom / zoomStep;
        zoom = Mathf.Clamp(zoom, minZoom, maxZoom);

        // Bod mapy pod kurzorem před a po změně přiblížení.
        Vector2 pointBefore;
        Vector2 pointAfter;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(content, eventData.position, eventData.enterEventCamera, out pointBefore);
        content.localScale = new Vector3(zoom, zoom, 1f);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(content, eventData.position, eventData.enterEventCamera, out pointAfter);

        // Posuneme mapu tak, aby původní bod byl zase pod kurzorem.
        SetPosition(content.anchoredPosition + (pointAfter - pointBefore) * zoom);
    }

    /// <summary>
    /// Nastaví pozici mapy, ale nepustí ji moc daleko od středu.
    /// </summary>
    private void SetPosition(Vector2 position)
    {
        content.anchoredPosition = LimitPosition(position);
    }

    private Vector2 LimitPosition(Vector2 position)
    {
        position.x = Mathf.Clamp(position.x, -maxPan, maxPan);
        position.y = Mathf.Clamp(position.y, -maxPan, maxPan);
        return position;
    }
}
