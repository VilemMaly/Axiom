using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Při najetí myší prvek UI plynule zvětší, při kliknutí krátce zmenší.
/// Volitelně přehraje zvuk při najetí a při kliknutí.
/// Stačí přidat na tlačítko nebo slot, nic dalšího není potřeba nastavovat.
/// </summary>
public class UiHoverScale : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler, ISoundVolume
{
    [Header("Velikost")]
    [Tooltip("Zvětšení při najetí myší (1 = beze změny).")]
    [SerializeField] private float hoverScale = 1.08f;
    [Tooltip("Zmenšení při stisku tlačítka myši.")]
    [SerializeField] private float pressedScale = 0.95f;
    [Tooltip("Jak rychle se velikost mění. Větší číslo = rychleji.")]
    [SerializeField] private float speed = 18f;

    [Header("Zvuky (nepovinné)")]
    [SerializeField] private AudioClip hoverSound;
    [SerializeField] private AudioClip clickSound;
    [SerializeField] private float volume = 0.4f;

    private Vector3 normalScale;
    private bool hovered;
    private bool pressed;
    // Hlasitost z menu pauzy v procentech
    private float soundVolumePercent = 100f;

    private void Awake()
    {
        normalScale = transform.localScale;

        // Hlasitost, kterou si hráč nastavil v menu pauzy
        SetSoundVolume(PlayerPrefs.GetFloat(PauseMenu.SoundVolumeKey, 100f));
    }

    /// <summary>
    /// Nastaví hlasitost zvuku tlačítka v procentech (0–100).
    /// </summary>
    public void SetSoundVolume(float percent)
    {
        soundVolumePercent = Mathf.Clamp(percent, 0f, 100f);
    }

    /// <summary>
    /// Vrátí nastavenou hlasitost v procentech (0–100).
    /// </summary>
    public float GetSoundVolume()
    {
        return soundVolumePercent;
    }

    private void Update()
    {
        float targetMultiplier = 1f;
        if (hovered) targetMultiplier = hoverScale;
        if (pressed) targetMultiplier = pressedScale;

        Vector3 target = normalScale * targetMultiplier;
        // unscaledDeltaTime, aby efekt fungoval i v pauze
        float t = 1f - Mathf.Exp(-speed * Time.unscaledDeltaTime);
        transform.localScale = Vector3.Lerp(transform.localScale, target, t);
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        hovered = true;
        PlaySound(hoverSound);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        hovered = false;
        pressed = false;
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        pressed = true;
        PlaySound(clickSound);
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        pressed = false;
    }

    // Když se prvek schová pod myší, OnPointerExit nepřijde – vrátíme velikost hned
    private void OnDisable()
    {
        hovered = false;
        pressed = false;
        transform.localScale = normalScale;
    }

    private void PlaySound(AudioClip clip)
    {
        if (clip == null || Camera.main == null) return;

        AudioSource.PlayClipAtPoint(clip, Camera.main.transform.position, volume * soundVolumePercent / 100f);
    }
}
