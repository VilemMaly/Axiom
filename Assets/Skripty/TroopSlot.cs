using UnityEngine;
using UnityEngine.UI;

public class TroopSlot : MonoBehaviour
{
    public Image icon;
    public bool hasTroop = false;
    public int SlotIndex;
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
    

}
