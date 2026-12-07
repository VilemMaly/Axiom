using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Obrazovka po konci hry (scéna Stats). Ukáže, kdo vyhrál, proč,
/// a statistiky hráče z GameStats. Tlačítko vrátí hráče do menu.
/// </summary>
public class StatsScreen : MonoBehaviour
{
    [Header("Výsledek")]
    [SerializeField] private TMP_Text resultText;
    [SerializeField] private TMP_Text reasonText;
    [SerializeField] private Color winColor = new Color(0.3f, 1f, 0.4f);
    [SerializeField] private Color loseColor = new Color(1f, 0.3f, 0.3f);

    [Header("Statistiky")]
    [SerializeField] private TMP_Text coriumText;
    [SerializeField] private TMP_Text energyText;
    [SerializeField] private TMP_Text researchText;
    [SerializeField] private TMP_Text timeText;
    [SerializeField] private TMP_Text doctrineText;

    [Header("Návrat")]
    [SerializeField] private Button backButton;
    [Tooltip("Název scény s menu.")]
    [SerializeField] private string menuSceneName = "Menu";

    private GameStats stats;

    private void Start()
    {
        // Hra mohla skončit v pauze – vrátíme normální čas a ukážeme myš
        Time.timeScale = 1f;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        if (backButton != null) backButton.onClick.AddListener(BackToMenu);

        stats = FindFirstObjectByType<GameStats>();
        if (stats == null)
        {
            Debug.LogWarning("[StatsScreen] Nenašel jsem GameStats, ukazuji prázdnou obrazovku.");
            SetText(resultText, "Hra skončila");
            SetText(reasonText, "");
            return;
        }

        ShowResult();
        ShowStats();
    }

    /// <summary>
    /// Velký nápis uprostřed: zelený, když vyhrál tento hráč, jinak červený.
    /// </summary>
    private void ShowResult()
    {
        SetText(resultText, $"Hráč {stats.WinnerPlayerNumber} vyhrál");
        if (resultText != null)
        {
            if (stats.LocalPlayerWon) resultText.color = winColor;
            else resultText.color = loseColor;
        }

        SetText(reasonText, stats.Reason);
    }

    private void ShowStats()
    {
        SetText(coriumText, $"Corium: {stats.Corium}");
        SetText(energyText, $"Energie: {stats.Energy}");
        SetText(researchText, $"Odemčené výzkumy: {stats.UnlockedResearchCount}");
        SetText(timeText, $"Délka hry: {FormatTime(stats.GameLengthSeconds)}");
        SetText(doctrineText, $"Doktrína: {stats.DoctrineName}");
    }

    /// <summary>Sekundy jako minuty:sekundy, např. 12:05.</summary>
    private string FormatTime(float seconds)
    {
        int totalSeconds = Mathf.FloorToInt(seconds);
        int minutes = totalSeconds / 60;
        int restSeconds = totalSeconds % 60;
        return $"{minutes}:{restSeconds:00}";
    }

    /// <summary>
    /// Smaže statistiky a načte menu stejně, jako když se hra spustí poprvé.
    /// </summary>
    public void BackToMenu()
    {
        if (stats != null) Destroy(stats.gameObject);
        SceneManager.LoadScene(menuSceneName, LoadSceneMode.Single);
    }

    private void SetText(TMP_Text text, string value)
    {
        if (text != null) text.text = value;
    }
}
