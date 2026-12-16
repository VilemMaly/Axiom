using UnityEngine;

/// <summary>
/// Proč hra skončila.
/// </summary>
public enum GameEndReason
{
    CoreDestroyed,
    Surrender,
    AllAiDefeated
}

/// <summary>
/// Statistiky jednoho hráče z dohrané hry. Vyplní se na konci hry (GameSpawner),
/// přežije načtení nové scény (DontDestroyOnLoad) a přečte je scéna Stats.
/// Po návratu do menu se objekt smaže (StatsScreen).
/// </summary>
public class GameStats : MonoBehaviour
{
    [Header("Výsledek")]
    public bool LocalPlayerWon;
    public int WinnerPlayerNumber;
    public string Reason = "";

    [Header("Statistiky hráče")]
    public int Corium;
    public int Energy;
    public int UnlockedResearchCount;
    public float GameLengthSeconds;
    public string DoctrineName = "";

    /// <summary>
    /// Vrátí objekt se statistikami. Když ještě neexistuje, vytvoří ho.
    /// </summary>
    public static GameStats GetOrCreate()
    {
        GameStats stats = FindFirstObjectByType<GameStats>();
        if (stats != null) return stats;

        GameObject statsObject = new GameObject("GameStats");
        DontDestroyOnLoad(statsObject);
        return statsObject.AddComponent<GameStats>();
    }
}
