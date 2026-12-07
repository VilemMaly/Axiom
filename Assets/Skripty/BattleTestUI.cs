using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Testovací scéna bitvy. Hráč si pro obě strany vybere typ a počet jednotek a výzkumy.
/// Po stisku Start obě AI (přátelská i nepřátelská) spawnou jednotky a pošlou je útočit
/// na stejné místo, kde se střetnou a bojují pomocí běžného TroopAI.
/// Scéna je jen pro jednoho hráče (hosta), proto se AI spouští přímo, bez ServerRpc.
/// </summary>
public class BattleTestUI : MonoBehaviour
{
    [Header("Panely stran")]
    [Tooltip("Nastavení přátelských jednotek.")]
    [SerializeField] private BattleSidePanel friendlyPanel;
    [Tooltip("Nastavení nepřátelských jednotek.")]
    [SerializeField] private BattleSidePanel enemyPanel;

    [Header("AI hráči")]
    [Tooltip("AIPlayer přátelské strany (vypnuté Spawn On Start).")]
    [SerializeField] private AIPlayer friendlyAi;
    [Tooltip("AIPlayer nepřátelské strany (vypnuté Spawn On Start, jiné Team Id).")]
    [SerializeField] private AIPlayer enemyAi;

    [Header("UI")]
    [Tooltip("Celé okno nastavení – po startu bitvy se schová.")]
    [SerializeField] private GameObject setupWindow;
    [Tooltip("Tlačítko, které spustí bitvu.")]
    [SerializeField] private Button startButton;

    private void Awake()
    {
        // V testu chceme vidět všechny jednotky, i když nejsou naše
        Troop.RevealAll = true;
    }

    private void Start()
    {
        List<ResearchDefinition> allResearches = FindAllResearches();
        friendlyPanel.Fill(allResearches);
        enemyPanel.Fill(allResearches);

        startButton.onClick.AddListener(OnStartClicked);
        setupWindow.SetActive(true);
    }

    private void OnDestroy()
    {
        Troop.RevealAll = false;
    }

    /// <summary>
    /// Posbírá všechny výzkumy ze všech doktrín (bere je z prefabu hráče v GameSpawneru).
    /// </summary>
    private List<ResearchDefinition> FindAllResearches()
    {
        List<ResearchDefinition> result = new List<ResearchDefinition>();

        GameSpawner gameSpawner = FindFirstObjectByType<GameSpawner>();
        if (gameSpawner == null || gameSpawner.playerPrefab == null)
        {
            Debug.LogWarning("[BattleTestUI] Nenašel jsem GameSpawner s prefabem hráče, seznam výzkumů bude prázdný.");
            return result;
        }

        PlayerTechnology technology = gameSpawner.playerPrefab.GetComponent<PlayerTechnology>();
        if (technology == null) return result;

        foreach (DoctrineDefinition doctrine in technology.Doctrines)
        {
            if (doctrine == null) continue;

            foreach (ResearchDefinition research in doctrine.Researches)
            {
                // Stejný výzkum může být ve více doktrínách – v seznamu stačí jednou
                if (research != null && !result.Contains(research)) result.Add(research);
            }
        }
        return result;
    }

    private void OnStartClicked()
    {
        if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer)
        {
            Debug.LogWarning("[BattleTestUI] Bitvu může spustit jen host.");
            return;
        }

        friendlyAi.StartBattle(friendlyPanel.GetTroopType(), friendlyPanel.GetCount(), friendlyPanel.GetSelectedResearches());
        enemyAi.StartBattle(enemyPanel.GetTroopType(), enemyPanel.GetCount(), enemyPanel.GetSelectedResearches());

        setupWindow.SetActive(false);
        Debug.Log("[BattleTestUI] Bitva spuštěna.");
    }
}
