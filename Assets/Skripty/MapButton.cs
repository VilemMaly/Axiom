using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Tlačítko jedné mapy v menu (obrázek mapy s názvem).
/// Po kliknutí ji vybere v MapSelectMenu. Vybraná mapa má zelený rámeček a jemně pulzuje velikostí.
/// </summary>
[RequireComponent(typeof(Button))]
public class MapButton : MonoBehaviour
{
    [Header("Mapa")]
    [Tooltip("Přesný název scény mapy (musí být v Build Profiles / Build Settings).")]
    [SerializeField] private string sceneName = "Mapa1";
    [Tooltip("Zapnuto = mapa pro jednoho hráče (testovací scéna). Host ji načte hned, nečeká na druhého hráče.")]
    [SerializeField] private bool singlePlayer = false;

    [Header("Vzhled")]
    [Tooltip("Zelený rámeček kolem obrázku – zapne se jen u vybrané mapy.")]
    [SerializeField] private GameObject selectedFrame;
    [Tooltip("O kolik se vybraná mapa zvětší na vrcholu pulzu (0.04 = o 4 %).")]
    [SerializeField] private float pulseAmount = 0.04f;
    [Tooltip("Kolik pulzů za sekundu.")]
    [SerializeField] private float pulsesPerSecond = 0.8f;

    [Header("Menu")]
    [Tooltip("Menu, které si pamatuje vybranou mapu.")]
    [SerializeField] private MapSelectMenu mapSelectMenu;

    private bool isSelected;
    private Vector3 normalScale;

    public string SceneName { get { return sceneName; } }
    public bool SinglePlayer { get { return singlePlayer; } }

    private void Awake()
    {
        normalScale = transform.localScale;
        GetComponent<Button>().onClick.AddListener(OnClicked);
    }

    private void Update()
    {
        if (!isSelected) return;

        // Sinus jde od -1 do 1, převedeme ho na 0 až 1
        float wave = (Mathf.Sin(Time.unscaledTime * pulsesPerSecond * Mathf.PI * 2f) + 1f) * 0.5f;
        transform.localScale = normalScale * (1f + wave * pulseAmount);
    }

    private void OnClicked()
    {
        mapSelectMenu.SelectMap(this);
    }

    /// <summary>
    /// Zapne nebo vypne vzhled vybrané mapy (rámeček a pulzování).
    /// </summary>
    public void SetSelected(bool selected)
    {
        isSelected = selected;
        if (selectedFrame != null) selectedFrame.SetActive(selected);
        if (!selected) transform.localScale = normalScale;
    }
}
