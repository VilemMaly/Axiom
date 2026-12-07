using TMPro;
using UnityEngine;

/// <summary>
/// Číslo v textu se při změně plynule „dopočítá“ na novou hodnotu
/// a krátce blikne zeleně (přibylo) nebo červeně (ubylo).
/// Dej na objekt s TMP textem a volej SetValue místo nastavování textu.
/// </summary>
[RequireComponent(typeof(TMP_Text))]
public class UiNumberCounter : MonoBehaviour
{
    [Header("Animace")]
    [Tooltip("Za kolik sekund číslo dojede na novou hodnotu.")]
    [SerializeField] private float countDuration = 0.4f;
    [Tooltip("Jak dlouho trvá bliknutí barvou.")]
    [SerializeField] private float flashDuration = 0.5f;

    [Header("Barvy")]
    [SerializeField] private Color gainColor = new Color(0.4f, 1f, 0.5f);
    [SerializeField] private Color lossColor = new Color(1f, 0.4f, 0.35f);

    private TMP_Text text;
    private Color normalColor;
    private Color flashColor;

    private bool hasValue;
    private float startValue;
    private int targetValue;
    private float countTimer;
    private float flashTimer;

    private void Awake()
    {
        text = GetComponent<TMP_Text>();
        normalColor = text.color;
        // Na začátku nic neanimujeme
        countTimer = countDuration;
        flashTimer = flashDuration;
    }

    /// <summary>
    /// Nastaví novou hodnotu. Poprvé se nastaví hned, pak už plynule.
    /// </summary>
    public void SetValue(int value)
    {
        if (text == null) Awake();

        // První hodnota (start hry) se jen zobrazí, bez animace
        if (!hasValue)
        {
            hasValue = true;
            targetValue = value;
            startValue = value;
            text.text = value.ToString();
            return;
        }

        if (value == targetValue) return;

        if (value > targetValue) flashColor = gainColor;
        else flashColor = lossColor;

        // Začneme od čísla, které je právě vidět
        startValue = GetShownValue();
        targetValue = value;
        countTimer = 0f;
        flashTimer = 0f;
    }

    private void Update()
    {
        if (!hasValue) return;

        if (countTimer < countDuration)
        {
            countTimer += Time.unscaledDeltaTime;
            text.text = Mathf.RoundToInt(GetShownValue()).ToString();
        }

        if (flashTimer < flashDuration)
        {
            flashTimer += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(flashTimer / flashDuration);
            text.color = Color.Lerp(flashColor, normalColor, t);
        }
    }

    /// <summary>Hodnota, která má být v tuto chvíli vidět.</summary>
    private float GetShownValue()
    {
        if (countDuration <= 0f) return targetValue;

        float t = Mathf.Clamp01(countTimer / countDuration);
        // Ke konci zpomalí, vypadá to přirozeněji
        float eased = 1f - (1f - t) * (1f - t);
        return Mathf.Lerp(startValue, targetValue, eased);
    }
}
