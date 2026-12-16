using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

// Co má skupina AI dělat po spawnu
public enum AiTask
{
    Patrol,
    Defend,
    Attack,
    Stand
}

/// <summary>Budova, kterou AI postaví na začátku hry.</summary>
[System.Serializable]
public class AiBuildingEntry
{
    [Tooltip("Prefab budovy (např. Core nebo RoboFactory).")]
    public GameObject prefab;
    [Tooltip("Prázdný objekt ve scéně – na jeho místě se budova na začátku hry postaví.")]
    public Transform spawnPoint;
}

/// <summary>
/// AI hráč na mapě. Na serveru postaví své budovy, spawne jednotky, dá je do vlastní
/// skupiny a nastaví jí rozkaz (hlídka, obrana, útok nebo stání na místě).
/// Mrtvé jednotky znovu vyrobí ve své budově (dokud ji má) a vrátí je do stejné skupiny.
/// Když hráč zničí všechny budovy AI, je AI vyřazena.
/// Jednotky i budovy vlastní server, ale patří do týmu teamId – proto je hráči berou jako nepřítele.
/// </summary>
public class AIPlayer : NetworkBehaviour
{
    [Header("Tým")]
    [Tooltip("Číslo týmu AI. Musí být jiné než ID hráčů (0, 1, 2...), proto třeba 100. " +
             "AI se stejným číslem jsou spojenci.")]
    [SerializeField] private ulong teamId = 100;

    [Header("Budovy")]
    [Tooltip("Budovy, které AI postaví na začátku hry. V budově, která umí danou jednotku vyrábět, " +
             "se doplňují mrtvé jednotky. Když hráč zničí všechny, AI je vyřazena.")]
    [SerializeField] private List<AiBuildingEntry> buildings = new List<AiBuildingEntry>();

    [Header("Jednotky")]
    [Tooltip("Typ jednotky. Prefab se vezme ze seznamu v TroopSpawneru na prefabu hráče.")]
    [SerializeField] private TroopType troopType = TroopType.Mouse;
    [Tooltip("Kolik jednotek se spawne.")]
    [SerializeField, Min(1)] private int troopCount = 1;
    [Tooltip("Jak daleko od sebe se jednotky při spawnu postaví.")]
    [SerializeField] private float spawnSpacing = 2f;

    [Header("Doplňování jednotek")]
    [Tooltip("Za kolik sekund budova vyrobí jednu mrtvou jednotku znovu.")]
    [SerializeField, Min(0f)] private float refillTime = 10f;

    [Header("Rozkaz")]
    [Tooltip("Patrol = chodí mezi body A a B. Defend / Attack = brání / útočí u bodu B. Stand = stojí na místě.")]
    [SerializeField] private AiTask task = AiTask.Patrol;
    [Tooltip("Bod A – odkud hlídka vychází.")]
    [SerializeField] private Transform pointA;
    [Tooltip("Bod B – kam hlídka jde (u Defend a Attack je to cíl).")]
    [SerializeField] private Transform pointB;

    [Header("Spuštění")]
    [Tooltip("Zapnuto = AI začne hned po načtení mapy. Vypnuto = čeká, až ji spustí jiný skript " +
             "(např. testovací scéna bitvy přes StartBattle).")]
    [SerializeField] private bool spawnOnStart = true;

    [Header("Scéna bez GameSpawneru")]
    [Tooltip("Prefab hráče, ze kterého se berou prefaby jednotek a výpočet výzkumů. " +
             "Vyplň jen ve scéně bez GameSpawneru (např. bitva na pozadí menu), jinak nech prázdné.")]
    [SerializeField] private GameObject playerPrefab;

    private TroopGroup group;

    /// <summary>Skupina jednotek této AI (null, dokud AI nezačala).</summary>
    public TroopGroup Group
    {
        get { return group; }
    }

    // Výzkumy, které se dají každé nové jednotce (používá testovací scéna bitvy)
    private readonly List<ResearchDefinition> troopResearches = new List<ResearchDefinition>();

    // Budovy, které AI postavila (jen na serveru)
    private readonly List<Building> myBuildings = new List<Building>();
    // Vyřazená AI už nic nedělá
    private bool isDefeated;

    /// <summary>Přišla už AI o všechny budovy?</summary>
    public bool IsDefeated
    {
        get { return isDefeated; }
    }

    // Výroba jedné chybějící jednotky
    private bool isProducing;
    private float productionDoneTime;

    public override void OnNetworkSpawn()
    {
        if (!IsServer) return;
        if (!spawnOnStart) return;

        SpawnBuildings();
        CreateGroup();
        SpawnTroops();
        GiveOrder();
    }

    /// <summary>
    /// Spustí AI ručně (testovací scéna bitvy): spawne zadaný počet jednotek daného typu,
    /// dá jim vybrané výzkumy a pošle je plnit rozkaz. Volá se jen na serveru a jen jednou.
    /// </summary>
    public void StartBattle(TroopType type, int count, List<ResearchDefinition> researches)
    {
        if (!IsServer || group != null) return;

        troopType = type;
        troopCount = count;
        troopResearches.Clear();
        troopResearches.AddRange(researches);

        // Budovy ze seznamu (v testovací scéně je seznam prázdný, v menu se plní přes AddBuilding)
        SpawnBuildings();
        CreateGroup();
        // Skupina má normálně limit 20 jednotek, v testu chceme přesně tolik, kolik hráč zvolil
        group.MaxUnits = count;
        SpawnTroops();
        GiveOrder();
    }

    /// <summary>
    /// Přidá budovu, kterou AI postaví při StartBattle. Volá se před StartBattle
    /// (bitva v menu si tak vybere továrnu podle náhodně zvoleného typu jednotky).
    /// </summary>
    public void AddBuilding(GameObject prefab, Transform spawnPoint)
    {
        AiBuildingEntry entry = new AiBuildingEntry();
        entry.prefab = prefab;
        entry.spawnPoint = spawnPoint;
        buildings.Add(entry);
    }

    public override void OnNetworkDespawn()
    {
        if (group != null) group.UnitDespawned -= OnUnitDied;
    }

    private void Update()
    {
        if (!IsServer || !IsSpawned || isDefeated || group == null) return;

        if (AreAllBuildingsDestroyed())
        {
            Defeat();
            return;
        }

        UpdateRefill();
    }

    // ============================================================
    //  Budovy
    // ============================================================

    /// <summary>
    /// Postaví budovy AI na jejich místech. Budovy jsou hned dostavěné.
    /// </summary>
    private void SpawnBuildings()
    {
        foreach (AiBuildingEntry entry in buildings)
        {
            if (entry == null || entry.prefab == null || entry.spawnPoint == null)
            {
                Debug.LogWarning($"[AIPlayer] {name} má v seznamu budov prázdnou položku (chybí prefab nebo místo).");
                continue;
            }

            SpawnBuilding(entry.prefab, entry.spawnPoint);
        }
    }

    /// <summary>
    /// Najde zem (vrstva Ground) pod bodem nebo nad ním, ať budova stojí na terénu
    /// stejně jako u hráče. Když zem nenajde, vrátí původní bod.
    /// </summary>
    private Vector3 FindGroundPosition(Vector3 point)
    {
        // Paprsek začíná vysoko nad bodem, takže najde zem i když je bod pod terénem
        Vector3 rayStart = point + Vector3.up * 50f;
        int groundMask = LayerMask.GetMask("Ground");

        RaycastHit hit;
        if (Physics.Raycast(rayStart, Vector3.down, out hit, 200f, groundMask, QueryTriggerInteraction.Ignore))
            return hit.point;

        Debug.LogWarning($"[AIPlayer] {name}: pod bodem {point} není zem (Ground), budova stojí na původním místě.");
        return point;
    }

    private void SpawnBuilding(GameObject prefab, Transform spawnPoint)
    {
        Vector3 position = FindGroundPosition(spawnPoint.position);
        GameObject instance = Instantiate(prefab, position, spawnPoint.rotation);
        Building building = instance.GetComponent<Building>();
        if (building == null)
        {
            Debug.LogWarning($"[AIPlayer] Prefab {prefab.name} nemá komponentu Building.");
            Destroy(instance);
            return;
        }

        // Tým a dostavění nastavit PŘED spawnem, ať je klienti dostanou hned
        building.AiTeamId.Value = teamId;
        building.StoredCorium.Value = building.RequiredCorium;

        // Obyčejný Spawn = vlastní ho server
        instance.GetComponent<NetworkObject>().Spawn();
        myBuildings.Add(building);
        Debug.Log($"[AIPlayer] {name} postavil budovu {building.Type} pro tým {teamId}");
    }

    /// <summary>
    /// Zničil hráč všechny budovy AI? AI bez budov v seznamu se vyřadit nedá.
    /// </summary>
    private bool AreAllBuildingsDestroyed()
    {
        if (myBuildings.Count == 0) return false;

        foreach (Building building in myBuildings)
        {
            // Zničená budova se despawne a Unity ji pak hlásí jako null
            if (building != null && building.IsSpawned) return false;
        }
        return true;
    }

    /// <summary>
    /// AI přišla o všechny budovy – je vyřazena a zmizí i její zbylé jednotky.
    /// </summary>
    private void Defeat()
    {
        isDefeated = true;
        Debug.Log($"[AIPlayer] {name} (tým {teamId}) přišel o všechny budovy a je vyřazen.");
        NotifyAllPlayers();

        // Kopie seznamu – despawn jednotky ji ze skupiny odebere
        List<Troop> troops = new List<Troop>(group.Units);
        foreach (Troop troop in troops)
        {
            if (troop != null && troop.IsSpawned) troop.NetworkObject.Despawn();
        }
        group.MissingUnits.Clear();

        // V bitvě na pozadí menu GameSpawner není, tam se nic neukončuje
        GameSpawner gameSpawner = FindFirstObjectByType<GameSpawner>();
        if (gameSpawner != null) gameSpawner.CheckSinglePlayerWin();
    }

    /// <summary>
    /// Upozornění v HUD pro všechny hráče, že AI soupeř byl vyřazen.
    /// </summary>
    private void NotifyAllPlayers()
    {
        if (NetworkManager.Singleton == null) return;

        foreach (ulong clientId in NetworkManager.Singleton.ConnectedClientsIds)
        {
            HudNotification notification = HudNotifications.Create(NotificationType.Success,
                "Soupeř vyřazen", $"AI soupeř {name} přišel o všechny budovy.");
            HudNotifications.SendToPlayer(clientId, notification);
        }
    }

    /// <summary>
    /// Najde postavenou budovu AI, která umí vyrábět daný typ jednotky.
    /// </summary>
    private Building FindFactoryFor(TroopType type)
    {
        foreach (Building building in myBuildings)
        {
            if (building == null || !building.IsSpawned) continue;
            if (!building.IsConstructionComplete.Value) continue;

            BuildingSpawner spawner = building.GetComponent<BuildingSpawner>();
            if (spawner != null && spawner.CanSpawn(type)) return building;
        }
        return null;
    }

    // ============================================================
    //  Jednotky
    // ============================================================

    /// <summary>
    /// Vytvoří skupinu AI (jen na serveru – AI rozhoduje jen server).
    /// </summary>
    private void CreateGroup()
    {
        GameObject groupObject = new GameObject($"AiGroup_{name}");
        groupObject.transform.SetParent(transform, false);
        group = groupObject.AddComponent<TroopGroup>();
        // NetworkObjectId je unikátní, takže se ID skupin dvou AI nepomíchají
        group.SetAiTeam(teamId, (int)NetworkObjectId);
        // Skupina AI nemá hráče, takže si mrtvé jednotky musíme zapamatovat sami
        group.UnitDespawned += OnUnitDied;
    }

    private void SpawnTroops()
    {
        GameObject prefab = FindTroopPrefab(troopType);
        if (prefab == null)
        {
            Debug.LogWarning($"[AIPlayer] Nenašel jsem prefab jednotky {troopType}. Je v seznamu TroopSpawneru na prefabu hráče?");
            return;
        }

        for (int i = 0; i < troopCount; i++)
        {
            // Jednotky vedle sebe v řadě, ať nestojí jedna v druhé
            Vector3 position = transform.position + transform.right * i * spawnSpacing;
            SpawnTroop(prefab, position, i);
        }
        Debug.Log($"[AIPlayer] {name} spawnul {troopCount}x {troopType} pro tým {teamId}");
    }

    private Troop SpawnTroop(GameObject prefab, Vector3 position, int slotIndex)
    {
        // Posunout bod na NavMesh, jinak by se jednotka nemohla hýbat
        NavMeshHit hit;
        if (NavMesh.SamplePosition(position, out hit, 10f, NavMesh.AllAreas))
            position = hit.position;

        GameObject instance = Instantiate(prefab, position, transform.rotation);
        Troop troop = instance.GetComponent<Troop>();

        // Tým a skupinu nastavit PŘED spawnem, ať je klienti dostanou hned
        troop.TeamId.Value = teamId;
        troop.TroopGroupId.Value = group.GroupId;
        troop.GroupSlotIndex.Value = slotIndex;
        troop.groupSpriteIndex = slotIndex;

        // Obyčejný Spawn = vlastní ho server
        instance.GetComponent<NetworkObject>().Spawn();
        group.AddUnit(troop);
        ApplyResearches(troop);
        return troop;
    }

    /// <summary>
    /// Dá jednotce vylepšení z vybraných výzkumů (jen ta, která patří jejímu typu).
    /// AI nemá vlastní hráčský objekt, proto použijeme TechResolver hosta – jen kvůli výpočtu.
    /// </summary>
    private void ApplyResearches(Troop troop)
    {
        if (troopResearches.Count == 0) return;

        TechResolver techResolver = FindTechResolver();
        if (techResolver == null) return;

        foreach (ResearchDefinition research in troopResearches)
        {
            foreach (UpgradeDefinition upgrade in research.Upgrades)
            {
                if (upgrade == null) continue;
                if (upgrade.TargetType != UpgradeTargetType.Troop) continue;
                if (upgrade.TroopType != troop.Type) continue;

                techResolver.HandleTroopUpgrade(troop, upgrade);
                Debug.Log($"[AIPlayer] {name}: jednotka {troop.name} dostala vylepšení z výzkumu {research.DisplayName}");
            }
        }
    }

    /// <summary>
    /// Jednotka ze skupiny zemřela – zapamatujeme si ji, aby se dala znovu vyrobit.
    /// </summary>
    private void OnUnitDied(Troop troop)
    {
        if (isDefeated || troop == null) return;
        group.AddMissingUnit(troop.Type, troop.groupSpriteIndex);
    }

    /// <summary>
    /// Vyrábí chybějící jednotky jednu po druhé. Výroba běží jen, když má AI
    /// budovu, která danou jednotku umí. Hotová jednotka jde do stejné skupiny
    /// a stejného slotu, takže pokračuje v rozkazu skupiny (např. v hlídce).
    /// </summary>
    private void UpdateRefill()
    {
        if (group.MissingUnits.Count == 0) return;

        MissingUnit missing = group.MissingUnits[0];
        Building factory = FindFactoryFor(missing.Type);
        if (factory == null)
        {
            // Budova chybí – výroba se zruší a začne znovu, až nějaká bude
            isProducing = false;
            return;
        }

        if (!isProducing)
        {
            isProducing = true;
            productionDoneTime = Time.time + refillTime;
            Debug.Log($"[AIPlayer] {name} začíná v budově {factory.Type} vyrábět {missing.Type} (slot {missing.SlotIndex})");
            return;
        }

        if (Time.time < productionDoneTime) return;

        isProducing = false;
        SpawnRefilledTroop(missing, factory);
    }

    private void SpawnRefilledTroop(MissingUnit missing, Building factory)
    {
        GameObject prefab = FindTroopPrefab(missing.Type);
        if (prefab == null)
        {
            Debug.LogWarning($"[AIPlayer] Nenašel jsem prefab jednotky {missing.Type}, nemůžu ji doplnit.");
            group.RemoveMissingUnit(missing.SlotIndex);
            return;
        }

        // Jednotka vyjede z výstupu budovy (spawnPoint), jinak ze středu budovy
        Vector3 position = factory.transform.position;
        BuildingSpawner spawner = factory.GetComponent<BuildingSpawner>();
        if (spawner != null && spawner.spawnPoint != null) position = spawner.spawnPoint.position;

        // AddUnit uvnitř SpawnTroop slot zase odebere ze seznamu chybějících
        Troop troop = SpawnTroop(prefab, position, missing.SlotIndex);
        Debug.Log($"[AIPlayer] {name} doplnil {missing.Type} do skupiny {group.GroupId}, slot {missing.SlotIndex}");

        // Hlídku si nová jednotka najde sama (TroopAI), u obrany a útoku ji pošleme k bodu B
        if ((task == AiTask.Defend || task == AiTask.Attack) && pointB != null)
            group.MoveUnit(troop, pointB.position);
    }

    /// <summary>
    /// Prefab jednotky se bere z TroopSpawneru na prefabu hráče,
    /// takže se seznam jednotek nemusí vyplňovat dvakrát.
    /// </summary>
    private GameObject FindTroopPrefab(TroopType type)
    {
        GameObject prefabOfPlayer = GetPlayerPrefab();
        if (prefabOfPlayer == null) return null;

        TroopSpawner troopSpawner = prefabOfPlayer.GetComponent<TroopSpawner>();
        if (troopSpawner == null) return null;

        Troop troop = troopSpawner.GetTroopPrefab(type);
        if (troop == null) return null;
        return troop.gameObject;
    }

    /// <summary>
    /// Prefab hráče: buď vyplněný přímo v AI (menu), nebo ten z GameSpawneru ve scéně.
    /// </summary>
    private GameObject GetPlayerPrefab()
    {
        if (playerPrefab != null) return playerPrefab;

        GameSpawner gameSpawner = FindFirstObjectByType<GameSpawner>();
        if (gameSpawner == null) return null;
        return gameSpawner.playerPrefab;
    }

    /// <summary>
    /// TechResolver jen spočítá vylepšení jednotky. Bere se z hráče hosta,
    /// a když host hráče nemá (menu), tak přímo z prefabu hráče.
    /// </summary>
    private TechResolver FindTechResolver()
    {
        NetworkObject hostPlayer = NetworkManager.Singleton.LocalClient.PlayerObject;
        if (hostPlayer != null) return hostPlayer.GetComponent<TechResolver>();

        GameObject prefabOfPlayer = GetPlayerPrefab();
        if (prefabOfPlayer == null) return null;
        return prefabOfPlayer.GetComponent<TechResolver>();
    }

    /// <summary>
    /// Nastaví skupině rozkaz stejně, jako by ho zadal hráč.
    /// </summary>
    private void GiveOrder()
    {
        if (group.Units.Count == 0) return;

        if (task == AiTask.Stand) return;

        if (pointB == null)
        {
            Debug.LogWarning($"[AIPlayer] {name} nemá nastavený bod B, jednotky budou stát.");
            return;
        }

        if (task == AiTask.Patrol)
        {
            Vector3 start = transform.position;
            if (pointA != null) start = pointA.position;
            group.SetPatrol(start, pointB.position);
        }
        else if (task == AiTask.Defend)
        {
            group.SetTask(TroopGroupTask.Defend, pointB.position);
        }
        else if (task == AiTask.Attack)
        {
            group.SetTask(TroopGroupTask.Attack, pointB.position);
        }
    }

    // Čára mezi body A a B v editoru, ať je vidět trasa hlídky, a místa budov
    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(transform.position, 1f);
        if (pointA != null && pointB != null)
            Gizmos.DrawLine(pointA.position, pointB.position);

        Gizmos.color = Color.yellow;
        foreach (AiBuildingEntry entry in buildings)
        {
            if (entry != null && entry.spawnPoint != null)
                Gizmos.DrawWireCube(entry.spawnPoint.position, Vector3.one * 3f);
        }
    }
}
