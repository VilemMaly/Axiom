using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Nastavení jedné strany v testovací bitvě: typ jednotky, počet a výzkumy.
/// V testovací scéně jsou dva – jeden pro přátelské a jeden pro nepřátelské jednotky.
/// </summary>
public class BattleSidePanel : MonoBehaviour
{
    [Header("Ovládací prvky")]
    [Tooltip("Výběr typu jednotky.")]
    [SerializeField] private TMP_Dropdown troopTypeDropdown;
    [Tooltip("Pole pro počet jednotek.")]
    [SerializeField] private TMP_InputField countInput;
    [Tooltip("Objekt, do kterého se přidají zaškrtávací políčka výzkumů (např. Content ve Scroll View).")]
    [SerializeField] private Transform researchListParent;
    [Tooltip("Vzor zaškrtávacího políčka pro jeden výzkum. Ve scéně může být vypnutý.")]
    [SerializeField] private Toggle researchToggleTemplate;

    [Header("Limity")]
    [Tooltip("Nejvíc jednotek, které jde na jedné straně zvolit.")]
    [SerializeField] private int maxCount = 30;

    // Výzkumy ve stejném pořadí jako zaškrtávací políčka
    private readonly List<ResearchDefinition> researches = new List<ResearchDefinition>();
    private readonly List<Toggle> researchToggles = new List<Toggle>();

    /// <summary>
    /// Naplní nabídku typů jednotek a seznam výzkumů.
    /// </summary>
    public void Fill(List<ResearchDefinition> allResearches)
    {
        FillTroopTypes();
        FillResearches(allResearches);
    }

    private void FillTroopTypes()
    {
        troopTypeDropdown.ClearOptions();

        List<string> names = new List<string>();
        string[] typeNames = System.Enum.GetNames(typeof(TroopType));
        for (int i = 0; i < typeNames.Length; i++)
        {
            names.Add(typeNames[i]);
        }
        troopTypeDropdown.AddOptions(names);
        // Výchozí jednotka Mouse, ať se nezačíná nebojovým Cargem
        troopTypeDropdown.value = (int)TroopType.Mouse;
    }

    private void FillResearches(List<ResearchDefinition> allResearches)
    {
        researchToggleTemplate.gameObject.SetActive(false);

        foreach (ResearchDefinition research in allResearches)
        {
            Toggle toggle = Instantiate(researchToggleTemplate, researchListParent);
            toggle.gameObject.SetActive(true);
            toggle.isOn = false;

            TMP_Text label = toggle.GetComponentInChildren<TMP_Text>();
            if (label != null) label.text = research.DisplayName;

            researches.Add(research);
            researchToggles.Add(toggle);
        }
    }

    /// <summary>Typ jednotky vybraný v nabídce.</summary>
    public TroopType GetTroopType()
    {
        return (TroopType)troopTypeDropdown.value;
    }

    /// <summary>Počet jednotek z textového pole (vždy mezi 1 a maxCount).</summary>
    public int GetCount()
    {
        int count;
        if (!int.TryParse(countInput.text, out count)) count = 1;
        return Mathf.Clamp(count, 1, maxCount);
    }

    /// <summary>Výzkumy, které má hráč zaškrtnuté.</summary>
    public List<ResearchDefinition> GetSelectedResearches()
    {
        List<ResearchDefinition> selected = new List<ResearchDefinition>();
        for (int i = 0; i < researchToggles.Count; i++)
        {
            if (researchToggles[i].isOn) selected.Add(researches[i]);
        }
        return selected;
    }
}
