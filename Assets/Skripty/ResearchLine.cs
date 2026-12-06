using UnityEngine;

/// <summary>
/// 2D čára mezi dvěma tlačítky výzkumů. Každý snímek se přepočítá,
/// takže čára sleduje tlačítka i při tažení a pružném návratu.
/// </summary>
public class ResearchLine : MonoBehaviour
{
    private RectTransform rect;
    private RectTransform from;
    private RectTransform to;
    private float edgeOffset;
    private float thickness;

    /// <summary>
    /// Nastaví, která tlačítka čára spojuje.
    /// </summary>
    /// <param name="fromResearch">Výzkum, na kterém se závisí.</param>
    /// <param name="toResearch">Výzkum, který na něm závisí.</param>
    /// <param name="offset">Jak daleko od středu tlačítka čára začíná (okraj ikony).</param>
    /// <param name="lineThickness">Tloušťka čáry.</param>
    public void Setup(RectTransform fromResearch, RectTransform toResearch, float offset, float lineThickness)
    {
        rect = GetComponent<RectTransform>();
        from = fromResearch;
        to = toResearch;
        edgeOffset = offset;
        thickness = lineThickness;

        // Stejná kotva jako tlačítka výzkumů.
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);

        UpdateLine();
    }

    // LateUpdate, aby se čára nastavila až po pohybu tlačítek v tomto snímku.
    private void LateUpdate()
    {
        UpdateLine();
    }

    /// <summary>
    /// Natáhne čáru od okraje jednoho tlačítka k okraji druhého.
    /// </summary>
    private void UpdateLine()
    {
        if (from == null || to == null) return;

        Vector2 direction = to.anchoredPosition - from.anchoredPosition;
        float distance = direction.magnitude;

        // Čára začíná a končí na okraji ikon, ne v jejich středu.
        float length = distance - edgeOffset * 2f;
        if (length < 0f) length = 0f;

        rect.anchoredPosition = from.anchoredPosition + direction / 2f;
        rect.sizeDelta = new Vector2(thickness, length);

        // Obdélník je svisle, otočíme ho směrem ke druhému tlačítku.
        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        rect.localEulerAngles = new Vector3(0f, 0f, angle - 90f);
    }
}
