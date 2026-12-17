using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Kliknutí do prázdného místa research menu zruší výběr v inspektoru.
/// Na pozadí menu ho přidává ResearchUiController.
/// </summary>
public class ResearchEmptyClick : MonoBehaviour, IPointerClickHandler
{
    private ResearchInspectorUI inspectorUI;

    /// <summary>
    /// Nastaví inspektor, ve kterém se má výběr rušit.
    /// </summary>
    public void Setup(ResearchInspectorUI inspector)
    {
        inspectorUI = inspector;
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left) return;

        // Posouvání mapy tažením není kliknutí.
        if (eventData.dragging) return;

        // Sem dojdou i kliknutí na texty a ikony inspektoru, ty výběr rušit nemají.
        GameObject clicked = eventData.pointerPressRaycast.gameObject;
        if (clicked == null) return;

        bool isBackground = clicked == gameObject;
        bool isMap = clicked.GetComponent<ResearchMapView>() != null;
        if (isBackground || isMap)
            inspectorUI.Deselect();
    }
}
