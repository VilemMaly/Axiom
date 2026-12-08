using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

/// <summary>
/// Bitva na pozadí hlavního menu. Spustí síť jen na tomto počítači (host bez hráče),
/// oběma AI náhodně vybere typ jednotek, jejich počet a výzkumy, postaví jim jádro
/// a továrnu (doplňuje mrtvé jednotky) a pošle je bojovat na stejné místo.
/// Kamera sleduje jednu ze skupin. Hráč bitvu nijak neovládá.
/// Před skutečnou hrou (Host / Join) ji Network vypne přes StopBattle.
/// </summary>
public class MenuBattle : MonoBehaviour
{
    [Header("Síť")]
    [Tooltip("NetworkManager této scény (menu).")]
    [SerializeField] private NetworkManager networkManager;

    [Header("AI hráči")]
    [Tooltip("První AI (vypnuté Spawn On Start, vyplněný Player Prefab).")]
    [SerializeField] private AIPlayer firstAi;
    [Tooltip("Druhá AI (vypnuté Spawn On Start, jiné Team Id než první).")]
    [SerializeField] private AIPlayer secondAi;

    [Header("Budovy")]
    [Tooltip("Prefab jádra (Core), které dostanou obě AI.")]
    [SerializeField] private GameObject corePrefab;
    [Tooltip("Továrny. Každá AI dostane tu, která umí vyrábět její náhodně zvolenou jednotku.")]
    [SerializeField] private List<GameObject> factoryPrefabs = new List<GameObject>();
    [Tooltip("Místo jádra první AI.")]
    [SerializeField] private Transform firstCorePoint;
    [Tooltip("Místo továrny první AI.")]
    [SerializeField] private Transform firstFactoryPoint;
    [Tooltip("Místo jádra druhé AI.")]
    [SerializeField] private Transform secondCorePoint;
    [Tooltip("Místo továrny druhé AI.")]
    [SerializeField] private Transform secondFactoryPoint;

    [Header("Jednotky")]
    [Tooltip("Prefab hráče – odsud se berou výzkumy ze všech doktrín.")]
    [SerializeField] private GameObject playerPrefab;
    [Tooltip("Typy jednotek, ze kterých se pro každou stranu náhodně vybírá.")]
    [SerializeField] private List<TroopType> troopTypes = new List<TroopType>();
    [Tooltip("Nejmenší počet jednotek na jedné straně.")]
    [SerializeField, Min(1)] private int minCount = 3;
    [Tooltip("Největší počet jednotek na jedné straně.")]
    [SerializeField, Min(1)] private int maxCount = 10;
    [Tooltip("Šance (0 až 1), že strana dostane jeden konkrétní výzkum své jednotky.")]
    [SerializeField, Range(0f, 1f)] private float researchChance = 0.5f;

    [Header("Kamera")]
    [Tooltip("Kamera, která sleduje jednu ze skupin.")]
    [SerializeField] private MenuBattleCamera battleCamera;

    // Běží síť pro bitvu na pozadí?
    private bool isRunning;
    // Dostaly už AI rozkaz k bitvě?
    private bool battleStarted;
    // AI, jejíž skupinu sleduje kamera (její jednotky jsou modré, druhé červené)
    private AIPlayer followedAi;

    private void Awake()
    {
        // Po odpojení ze hry se menu může načíst dřív, než se starý NetworkManager smaže.
        // Singleton by pak ukazoval na ten starý (a po jeho smazání na nic) – menu musí používat svůj.
        if (networkManager != null && NetworkManager.Singleton != networkManager)
            networkManager.SetSingleton();
    }

    private void Start()
    {
        if (NetworkManager.Singleton == null)
        {
            Debug.LogWarning("[MenuBattle] Ve scéně chybí NetworkManager, bitva na pozadí se nespustí.");
            return;
        }

        // Síť už běží (např. se právě připojujeme) – bitvu nespouštíme
        if (NetworkManager.Singleton.IsListening) return;

        StartLocalHost();
    }

    private void OnDestroy()
    {
        if (isRunning) Troop.RevealAll = false;
    }

    private void Update()
    {
        if (!isRunning || battleStarted) return;

        // AI jsou objekty ve scéně a spawnou se až po startu hosta
        if (!firstAi.IsSpawned || !secondAi.IsSpawned) return;

        StartBattle();
    }

    /// <summary>
    /// Spustí hosta jen pro tento počítač. Hráčský objekt se nevytvoří,
    /// takže v menu není žádné herní UI.
    /// </summary>
    private void StartLocalHost()
    {
        UnityTransport transport = NetworkManager.Singleton.GetComponent<UnityTransport>();

        // Náhodný port, ať se nepřou dvě spuštěné hry na jednom počítači (a nebere 7777 pro skutečnou hru).
        // Naslouchá jen na 127.0.0.1, takže se k bitvě nikdo zvenku nepřipojí.
        ushort port = (ushort)Random.Range(20000, 40000);
        transport.SetConnectionData("127.0.0.1", port, "127.0.0.1");

        // V bitvě na pozadí není mlha války
        Troop.RevealAll = true;

        if (!NetworkManager.Singleton.StartHost())
        {
            Debug.LogError("[MenuBattle] Nepodařilo se spustit síť pro bitvu na pozadí.");
            Troop.RevealAll = false;
            return;
        }

        isRunning = true;
        Debug.Log($"[MenuBattle] Síť pro bitvu na pozadí běží (port {port}).");
    }

    /// <summary>
    /// Oběma AI vybere náhodnou armádu, postaví jim budovy a pošle je do boje.
    /// </summary>
    private void StartBattle()
    {
        battleStarted = true;

        List<ResearchDefinition> allResearches = FindAllResearches();
        PrepareSide(firstAi, firstCorePoint, firstFactoryPoint, allResearches);
        PrepareSide(secondAi, secondCorePoint, secondFactoryPoint, allResearches);

        // Kamera sleduje náhodně jednu ze stran
        followedAi = firstAi;
        if (Random.value < 0.5f) followedAi = secondAi;

        ColorSides();

        if (battleCamera != null) battleCamera.Follow(followedAi.Group);
        Debug.Log($"[MenuBattle] Bitva spuštěna, kamera sleduje {followedAi.name}.");
    }

    /// <summary>
    /// Náhodný typ, počet a výzkumy jednotek pro jednu AI, k tomu jádro a továrna.
    /// </summary>
    private void PrepareSide(AIPlayer ai, Transform corePoint, Transform factoryPoint, List<ResearchDefinition> allResearches)
    {
        if (troopTypes.Count == 0)
        {
            Debug.LogWarning("[MenuBattle] Seznam typů jednotek je prázdný.");
            return;
        }

        TroopType type = troopTypes[Random.Range(0, troopTypes.Count)];
        int count = Random.Range(minCount, maxCount + 1);
        List<ResearchDefinition> researches = PickResearches(type, allResearches);

        ai.AddBuilding(corePrefab, corePoint);

        GameObject factory = FindFactoryFor(type);
        if (factory != null)
            ai.AddBuilding(factory, factoryPoint);
        else
            Debug.LogWarning($"[MenuBattle] Žádná továrna v seznamu neumí vyrábět {type}, mrtvé jednotky se nedoplní.");

        ai.StartBattle(type, count, researches);
        Debug.Log($"[MenuBattle] {ai.name}: {count}x {type}, výzkumů: {researches.Count}");
    }

    /// <summary>
    /// Najde v seznamu továrnu, která umí vyrábět daný typ jednotky.
    /// </summary>
    private GameObject FindFactoryFor(TroopType type)
    {
        foreach (GameObject prefab in factoryPrefabs)
        {
            if (prefab == null) continue;

            BuildingSpawner spawner = prefab.GetComponent<BuildingSpawner>();
            if (spawner != null && spawner.CanSpawn(type)) return prefab;
        }
        return null;
    }

    // ============================================================
    //  Výzkumy
    // ============================================================

    /// <summary>
    /// Posbírá všechny výzkumy ze všech doktrín v prefabu hráče.
    /// </summary>
    private List<ResearchDefinition> FindAllResearches()
    {
        List<ResearchDefinition> result = new List<ResearchDefinition>();
        if (playerPrefab == null) return result;

        PlayerTechnology technology = playerPrefab.GetComponent<PlayerTechnology>();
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

    /// <summary>
    /// Náhodně vybere výzkumy, které vylepšují daný typ jednotky.
    /// </summary>
    private List<ResearchDefinition> PickResearches(TroopType type, List<ResearchDefinition> allResearches)
    {
        List<ResearchDefinition> result = new List<ResearchDefinition>();
        foreach (ResearchDefinition research in allResearches)
        {
            if (!ImprovesTroop(research, type)) continue;
            if (Random.value < researchChance) result.Add(research);
        }
        return result;
    }

    // Má výzkum aspoň jedno vylepšení pro tento typ jednotky?
    private bool ImprovesTroop(ResearchDefinition research, TroopType type)
    {
        foreach (UpgradeDefinition upgrade in research.Upgrades)
        {
            if (upgrade == null) continue;
            if (upgrade.TargetType == UpgradeTargetType.Troop && upgrade.TroopType == type) return true;
        }
        return false;
    }

    // ============================================================
    //  Barvy stran
    // ============================================================

    /// <summary>
    /// Obě AI jsou normálně zelené. Sledovaná strana bude modrá (jako hráčovy jednotky),
    /// druhá červená, ať se v bitvě dají rozlišit. Doplněné jednotky se obarví při přidání do skupiny.
    /// </summary>
    private void ColorSides()
    {
        AIPlayer otherAi = firstAi;
        if (followedAi == firstAi) otherAi = secondAi;

        if (followedAi.Group != null)
        {
            foreach (Troop troop in followedAi.Group.Units) ColorTroop(troop, true);
            followedAi.Group.UnitAdded += OnFollowedUnitAdded;
        }

        if (otherAi.Group != null)
        {
            foreach (Troop troop in otherAi.Group.Units) ColorTroop(troop, false);
            otherAi.Group.UnitAdded += OnOtherUnitAdded;
        }
    }

    private void OnFollowedUnitAdded(Troop troop)
    {
        ColorTroop(troop, true);
    }

    private void OnOtherUnitAdded(Troop troop)
    {
        ColorTroop(troop, false);
    }

    private void ColorTroop(Troop troop, bool followed)
    {
        if (troop == null) return;
        TroopMaterial material = troop.GetComponent<TroopMaterial>();
        if (material == null) return;

        // true = modrá jako vlastní jednotky, ID 1 = červená jako nepřítel
        if (followed)
            material.ApplyMaterial(true, 0);
        else
            material.ApplyMaterial(false, 1);
    }

    // ============================================================
    //  Vypnutí
    // ============================================================

    /// <summary>
    /// Vypne bitvu i síť, aby šla spustit skutečná hra (Host / Join).
    /// Počká, než se síť opravdu vypne – teprve pak jde spustit znovu.
    /// </summary>
    public async Task StopBattle()
    {
        if (!isRunning) return;
        isRunning = false;

        if (battleCamera != null) battleCamera.StopFollowing();
        Troop.RevealAll = false;

        DespawnTroopsAndBuildings();
        NetworkManager.Singleton.Shutdown();

        // Shutdown proběhne až na konci snímku, do té doby síť pořád běží
        while (NetworkManager.Singleton.IsListening)
        {
            await Task.Yield();
        }

        RemoveBattleObjects();

        // Destroy maže objekty až na konci snímku – počkáme, ať je nenajde nová hra
        await Task.Yield();
        Debug.Log("[MenuBattle] Bitva na pozadí vypnuta.");
    }

    /// <summary>
    /// Despawne jednotky a budovy ještě za běhu sítě. Při despawnu z nich vypadne šrot –
    /// kdyby se to stalo až během vypínání sítě, šrot by po vypnutí zůstal ve scéně.
    /// Takhle je šrot normálně spawnutý a síť ho při vypnutí sama smaže.
    /// </summary>
    private void DespawnTroopsAndBuildings()
    {
        Troop[] troops = FindObjectsByType<Troop>();
        foreach (Troop troop in troops)
        {
            if (troop.IsSpawned) troop.NetworkObject.Despawn();
        }

        Building[] buildings = FindObjectsByType<Building>();
        foreach (Building building in buildings)
        {
            if (building.IsSpawned) building.NetworkObject.Despawn();
        }
    }

    /// <summary>
    /// AI jsou objekty ve scéně – vypnutí sítě je jen despawne
    /// a se skutečnou hrou by se spawnuly znovu, proto je smažeme.
    /// </summary>
    private void RemoveBattleObjects()
    {
        if (firstAi != null) Destroy(firstAi.gameObject);
        if (secondAi != null) Destroy(secondAi.gameObject);
    }
}
