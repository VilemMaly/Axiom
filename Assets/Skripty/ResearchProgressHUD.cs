using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Ukazatel probíhajícího výzkumu nahoře uprostřed HUD.
/// Vlevo ikona výzkumu, uprostřed progress bar, vpravo procenta.
/// Když žádný výzkum neběží, panel se skryje.
/// </summary>
public class ResearchProgressHUD : MonoBehaviour
{
    [Header("Odkazy")]
    [Tooltip("Technologie hráče. Když je prázdné, najde se automaticky v rodičích.")]
    [SerializeField] private PlayerTechnology playerTechnology;

    [Tooltip("Panel, který se schová, když neběží výzkum. Nesmí to být objekt s tímto skriptem.")]
    [SerializeField] private GameObject panel;

    [Tooltip("Ikona výzkumu vlevo.")]
    [SerializeField] private Image researchIcon;

    [Tooltip("Výplň progress baru. Image musí mít Image Type = Filled, Fill Method = Horizontal.")]
    [SerializeField] private Image progressFill;

    [Tooltip("Text s procenty vpravo.")]
    [SerializeField] private TMP_Text percentText;

    // ID výzkumu, který je právě zobrazený (-1 = žádný).
    private int shownResearchId = -1;

    private void Start()
    {
        if (playerTechnology == null)
            playerTechnology = GetComponentInParent<PlayerTechnology>();

        HidePanel();
    }

    private void Update()
    {
        if (playerTechnology == null) return;

        int researchId = playerTechnology.CurrentSelectedResearchId;

        // Žádný výzkum neběží -> panel pryč.
        if (researchId == -1)
        {
            if (shownResearchId != -1)
                HidePanel();
            return;
        }

        // Začal nový výzkum -> nastavíme ikonu a ukážeme panel.
        if (researchId != shownResearchId)
            ShowResearch(researchId);

        UpdateProgress(playerTechnology.CurrentResearchProgressPercent);
    }

    /// <summary>
    /// Zobrazí panel a nastaví ikonu podle běžícího výzkumu.
    /// </summary>
    private void ShowResearch(int researchId)
    {
        shownResearchId = researchId;

        ResearchDefinition research = playerTechnology.GetResearch(researchId);

        if (researchIcon != null)
        {
            if (research != null && research.Icon != null)
            {
                researchIcon.sprite = research.Icon;
                researchIcon.enabled = true;
            }
            else
            {
                researchIcon.enabled = false;
            }
        }

        if (panel != null) panel.SetActive(true);
    }

    /// <summary>
    /// Nastaví výplň baru a text s procenty (procenta jsou 0–100).
    /// </summary>
    private void UpdateProgress(float percent)
    {
        if (progressFill != null)
            progressFill.fillAmount = percent / 100f;

        if (percentText != null)
            percentText.text = $"{percent:0}%";
    }

    private void HidePanel()
    {
        shownResearchId = -1;
        if (panel != null) panel.SetActive(false);
    }
}
