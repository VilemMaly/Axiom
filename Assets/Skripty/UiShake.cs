using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Krátce zatřese prvkem UI a zbarví ho do červena.
/// Používá se jako „ne, na tohle nemáš“ (např. málo surovin).
/// Zavolej Shake() z jiného skriptu.
/// </summary>
public class UiShake : MonoBehaviour
{
    [SerializeField] private float duration = 0.35f;
    [Tooltip("O kolik pixelů se prvek maximálně posune.")]
    [SerializeField] private float strength = 8f;
    [SerializeField] private Color flashColor = new Color(1f, 0.3f, 0.3f);

    private RectTransform rect;
    private Graphic graphic;
    private Vector2 normalPosition;
    private Color normalColor;
    private float timer;
    private bool shaking;

    private void Awake()
    {
        rect = GetComponent<RectTransform>();
        graphic = GetComponent<Graphic>();
    }

    /// <summary>Spustí zatřesení.</summary>
    public void Shake()
    {
        if (rect == null) Awake();

        // Výchozí pozici a barvu si pamatujeme jen když se zrovna netřese,
        // jinak bychom si uložili posunutou pozici
        if (!shaking)
        {
            normalPosition = rect.anchoredPosition;
            if (graphic != null) normalColor = graphic.color;
        }

        shaking = true;
        timer = 0f;
    }

    private void Update()
    {
        if (!shaking) return;

        timer += Time.unscaledDeltaTime;
        float t = Mathf.Clamp01(timer / duration);

        // Rychlé kmitání do stran, které postupně slábne
        float offset = Mathf.Sin(timer * 60f) * strength * (1f - t);
        rect.anchoredPosition = normalPosition + new Vector2(offset, 0f);

        if (graphic != null) graphic.color = Color.Lerp(flashColor, normalColor, t);

        if (t >= 1f) StopShake();
    }

    private void OnDisable()
    {
        if (shaking) StopShake();
    }

    private void StopShake()
    {
        shaking = false;
        rect.anchoredPosition = normalPosition;
        if (graphic != null) graphic.color = normalColor;
    }
}
