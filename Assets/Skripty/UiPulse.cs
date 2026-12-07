using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Prvek UI (obrázek nebo text) jemně pulzuje průhledností,
/// aby přitáhl pozornost. Pulzuje, dokud je zapnutý.
/// </summary>
[RequireComponent(typeof(Graphic))]
public class UiPulse : MonoBehaviour
{
    [Tooltip("Nejnižší průhlednost během pulzu (0–1).")]
    [SerializeField] private float minAlpha = 0.55f;
    [Tooltip("Kolik pulzů za sekundu.")]
    [SerializeField] private float pulsesPerSecond = 0.8f;

    private Graphic graphic;
    private float normalAlpha;

    private void Awake()
    {
        graphic = GetComponent<Graphic>();
        normalAlpha = graphic.color.a;
    }

    private void Update()
    {
        // Sinus jde od -1 do 1, převedeme ho na 0 až 1
        float wave = (Mathf.Sin(Time.unscaledTime * pulsesPerSecond * Mathf.PI * 2f) + 1f) * 0.5f;
        SetAlpha(Mathf.Lerp(minAlpha, 1f, wave) * normalAlpha);
    }

    private void OnDisable()
    {
        if (graphic != null) SetAlpha(normalAlpha);
    }

    private void SetAlpha(float alpha)
    {
        Color color = graphic.color;
        color.a = alpha;
        graphic.color = color;
    }
}
