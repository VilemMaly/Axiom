using System.Collections;
using TMPro;
using UnityEngine;

/// <summary>
/// Výběr mapy v hlavním menu. Tlačítko "Mapy" posune hlavní menu animací do strany
/// a ukáže panel s mapami (jako přechod v PowerPointu). Po kliknutí na mapu se mapa
/// vybere a menu se posune zpět. Network si odsud bere, kterou scénu má načíst.
/// </summary>
public class MapSelectMenu : MonoBehaviour
{
    [Header("Panely")]
    [Tooltip("Panel s hlavním menu (Host, Join...).")]
    [SerializeField] private RectTransform mainPanel;
    [Tooltip("Panel s mapami. Na začátku stojí vpravo mimo obrazovku.")]
    [SerializeField] private RectTransform mapsPanel;

    [Header("Mapy")]
    [Tooltip("Všechna tlačítka map v panelu.")]
    [SerializeField] private MapButton[] mapButtons;
    [Tooltip("Mapa vybraná po spuštění hry.")]
    [SerializeField] private MapButton defaultMap;
    [Tooltip("Text v hlavním menu, kde se ukazuje název vybrané mapy (nepovinné).")]
    [SerializeField] private TMP_Text selectedMapText;

    [Header("Animace")]
    [Tooltip("Jak dlouho trvá posun panelů (v sekundách).")]
    [SerializeField] private float slideDuration = 0.45f;

    private MapButton selectedMap;
    private bool isSliding;

    /// <summary>Název scény vybrané mapy.</summary>
    public string SelectedSceneName
    {
        get
        {
            if (selectedMap == null) return "Mapa2";
            return selectedMap.SceneName;
        }
    }

    /// <summary>Je vybraná mapa jen pro jednoho hráče (testovací scéna)?</summary>
    public bool SelectedIsSinglePlayer
    {
        get
        {
            if (selectedMap == null) return false;
            return selectedMap.SinglePlayer;
        }
    }

    private void Start()
    {
        // Hlavní menu uprostřed, mapy schované vpravo
        mainPanel.anchoredPosition = Vector2.zero;
        mapsPanel.anchoredPosition = new Vector2(GetScreenWidth(), 0f);

        foreach (MapButton button in mapButtons)
        {
            button.SetSelected(false);
        }
        if (defaultMap != null) SelectMapWithoutSlide(defaultMap);
    }

    /// <summary>
    /// Tlačítko "Mapy" v hlavním menu – posune menu doleva a ukáže mapy.
    /// </summary>
    public void OpenMaps()
    {
        if (isSliding) return;
        float width = GetScreenWidth();
        StartCoroutine(Slide(-width, 0f));
    }

    /// <summary>
    /// Posune mapy zpět doprava a vrátí hlavní menu.
    /// </summary>
    public void CloseMaps()
    {
        if (isSliding) return;
        float width = GetScreenWidth();
        StartCoroutine(Slide(0f, width));
    }

    /// <summary>
    /// Volá MapButton po kliknutí: vybere mapu a vrátí se do menu.
    /// </summary>
    public void SelectMap(MapButton map)
    {
        SelectMapWithoutSlide(map);
        CloseMaps();
    }

    /// <summary>
    /// Tlačítko "Odejít" v hlavním menu – zavře hru.
    /// </summary>
    public void QuitGame()
    {
        Debug.Log("[MapSelectMenu] Ukončuji hru");
#if UNITY_EDITOR
        // V editoru Application.Quit nic nedělá, proto zastavíme Play mode
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void SelectMapWithoutSlide(MapButton map)
    {
        if (selectedMap != null) selectedMap.SetSelected(false);
        selectedMap = map;
        selectedMap.SetSelected(true);

        if (selectedMapText != null) selectedMapText.text = $"Mapa: {map.SceneName}";
        Debug.Log($"[MapSelectMenu] Vybrána mapa {map.SceneName}");
    }

    /// <summary>
    /// Plynule posune oba panely na nové pozice (hlavní menu a mapy jedou vedle sebe).
    /// </summary>
    private IEnumerator Slide(float mainTargetX, float mapsTargetX)
    {
        isSliding = true;

        float mainStartX = mainPanel.anchoredPosition.x;
        float mapsStartX = mapsPanel.anchoredPosition.x;
        float time = 0f;

        while (time < slideDuration)
        {
            time += Time.unscaledDeltaTime;
            // SmoothStep = pomalý rozjezd i dojezd, jako přechod v PowerPointu
            float t = Mathf.SmoothStep(0f, 1f, time / slideDuration);

            mainPanel.anchoredPosition = new Vector2(Mathf.Lerp(mainStartX, mainTargetX, t), 0f);
            mapsPanel.anchoredPosition = new Vector2(Mathf.Lerp(mapsStartX, mapsTargetX, t), 0f);
            yield return null;
        }

        mainPanel.anchoredPosition = new Vector2(mainTargetX, 0f);
        mapsPanel.anchoredPosition = new Vector2(mapsTargetX, 0f);
        isSliding = false;
    }

    /// <summary>
    /// Šířka plátna – o tolik se panely posouvají, aby úplně zajely mimo obrazovku.
    /// </summary>
    private float GetScreenWidth()
    {
        RectTransform canvas = mainPanel.parent as RectTransform;
        return canvas.rect.width;
    }
}
