using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class TroopSlot : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public Image icon;
    public bool hasTroop = false;
    public int SlotIndex;

    private Inspector inspector;
    private TroopUIController troopUI;
    private bool hovered;
    public void SetIcon(Sprite newIcon)
    {
        icon.sprite = newIcon;
        hasTroop = true;
    }
    /// <summary>
    /// Vrátí obrázek ikony. Najde ho i tehdy, když panel ještě nebyl zapnutý
    /// (Start se u vypnutého panelu nespustí, takže ikona by jinak zůstala prázdná).
    /// </summary>
    public Image GetIcon()
    {
        if (icon != null) return icon;

        // true = hledá i ve vypnutých objektech
        Image[] images = GetComponentsInChildren<Image>(true);
        foreach (Image image in images)
        {
            if (image.gameObject != gameObject)
            {
                icon = image;
                break;
            }
        }
        return icon;
    }

    void Start()
    {
        // hasTroop se tu už nenuluje – UI controller ho mohl nastavit dřív, než se panel poprvé zapnul
        GetIcon();
    }

    /// <summary>Najetí myší – když ve slotu stojí jednotka, ukáže její inspektor (životy atd.).</summary>
    public void OnPointerEnter(PointerEventData eventData)
    {
        if (!hasTroop) return;

        // UI je dítě hráče, takže inspektor i UI jednotek najdeme v rodičích
        if (inspector == null) inspector = GetComponentInParent<Inspector>();
        if (troopUI == null) troopUI = GetComponentInParent<TroopUIController>();
        if (inspector == null || troopUI == null) return;

        Troop troop = troopUI.GetTroopInSlot(SlotIndex);
        if (troop == null) return;

        inspector.ShowTroopFromUi(troop);
        // Kamera najede na jednotku (řeší TroopUIController)
        troopUI.SetHoveredSlotTroop(troop);
        hovered = true;
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        StopHover();
    }

    // Když se panel schová pod myší, OnPointerExit nepřijde – zavřeme inspektor tady
    private void OnDisable()
    {
        StopHover();
    }

    private void StopHover()
    {
        if (!hovered) return;

        hovered = false;
        if (inspector != null) inspector.EndUiHover();
        if (troopUI != null) troopUI.SetHoveredSlotTroop(null);
    }
}
