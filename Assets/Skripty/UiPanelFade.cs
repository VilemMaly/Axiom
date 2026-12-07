using UnityEngine;

/// <summary>
/// Když se panel zapne (SetActive(true)), plynule se objeví:
/// zprůhlednění z 0 na 1 a lehké zvětšení na normální velikost.
/// Stačí přidat na panel, ostatní kód se měnit nemusí.
/// </summary>
public class UiPanelFade : MonoBehaviour
{
    [Tooltip("Jak dlouho trvá objevení panelu (sekundy).")]
    [SerializeField] private float duration = 0.15f;
    [Tooltip("Z jaké velikosti panel naroste (1 = bez zvětšení).")]
    [SerializeField] private float startScale = 0.95f;

    private CanvasGroup canvasGroup;
    private Vector3 normalScale;
    private float timer;

    private void Awake()
    {
        canvasGroup = GetComponent<CanvasGroup>();
        if (canvasGroup == null) canvasGroup = gameObject.AddComponent<CanvasGroup>();
        normalScale = transform.localScale;
    }

    private void OnEnable()
    {
        timer = 0f;
        canvasGroup.alpha = 0f;
        transform.localScale = normalScale * startScale;
    }

    private void OnDisable()
    {
        // Ať panel příště nezačne napůl průhledný
        canvasGroup.alpha = 1f;
        transform.localScale = normalScale;
    }

    private void Update()
    {
        if (timer >= duration) return;

        timer += Time.unscaledDeltaTime;
        float t = Mathf.Clamp01(timer / duration);
        // Na konci zpomalí
        float eased = 1f - (1f - t) * (1f - t);

        canvasGroup.alpha = eased;
        transform.localScale = normalScale * Mathf.Lerp(startScale, 1f, eased);
    }
}
