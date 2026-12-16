using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using System.Collections.Generic;
using Unity.VisualScripting;

// Další typy (bojové jednotky apod.) se přidají sem časem -
// stejný princip jako BuildingType u budov.
public enum TroopType
{
    Cargo,
    Mouse,
    Knight,
    Rocket,
    Tank,
    Medium,
    Bird,
    Radar,
    
}

public enum DamageType
{
    BigAutomaticGun,
    SmallAutomaticGun,
    Gauss,
    SmallGreenLaser,
    BlueBigPlasma,
    BlueSmallPlasma,
    EPC,
    RedMiddlePlasma,
    VioletBigPlasma,
    Explosion
}

public enum TroopScanType { Building, Troop, TroopGroup, Coria, Scrap }

[RequireComponent(typeof(NavMeshAgent))]
[RequireComponent(typeof(StatusBar))]
[RequireComponent(typeof(TroopMaterial))]
public abstract class Troop : NetworkBehaviour, IDamageable, ISoundVolume
{
    public enum State
    {
        moving,
        depositing,
        harvesting,
        attacking,
        escaping,
        idle
    }

    [Header("Typ")]
    public TroopType Type;

    [Header("Stats")]
    public int MaxHealth;
    public int Cost;
    [Tooltip("Dosah, na který jednotka vidí budovy ore a odhaluje mlhu")]
    public float SightRange;
    protected bool IsBusy;
    public float WorkRange = 0f;
    public int RepairCoriumPerSecond = 0;
    public int HarvestCoriumPerSecond = 0;
    public int MaxCargo = 0;
    public int DepositCoriumPerSecond = 0;
    public int Damage;
    [Tooltip("Dosah, na který jednotka útočí")]
    public float AttackRange;
    public float AttackSpeed;
    [Header("Označení výběru")]
    [Tooltip("Velikost kroužku Unit Selection pod jednotkou (násobí se ještě nastavením v Inspector skriptu).")]
    public float SelectionScale = 1f;
    [Header("Air combat")]
    [Tooltip("Can this troop attack air units?")]
    public bool CanAttackAir;
    [Tooltip("Is this troop an air unit?")]
    public bool IsAirUnit;

    [Header("Pohyb - NavMesh")]
    [SerializeField] private SpriteRenderer currentVisibility;
    [SerializeField] private LayerMask groundLayerMask;
    public int groupSpriteIndex;
    private float mapaHranice = 300f;
    // maximální validní poloměr pro přesun jednotky k bodu na mapě
    private float navMeshSampleRadius = 10f;
    [SerializeField] private float formationSpacing = 1.5f;

    [Header("Zaseknutí o jiné jednotky")]
    [Tooltip("Po kolika sekundách stání na místě se jednotce vypne vyhýbání.")]
    [SerializeField] private float stuckTime = 4f;
    [Tooltip("Na kolik sekund se vyhýbání vypne.")]
    [SerializeField] private float avoidanceOffTime = 2f;
    [Tooltip("O kolik se jednotka musí posunout, aby se nepočítala jako zaseknutá.")]
    [SerializeField] private float stuckMoveDistance = 1f;

    // Vyhýbání nastavené v editoru, ať víme, na co ho vrátit
    private ObstacleAvoidanceType editorAvoidance;
    private bool avoidanceOff;
    private float avoidanceOnTime;
    // Odkud a od kdy měříme, jestli se jednotka hýbe
    private Vector3 stuckCheckPosition;
    private float stuckCheckStart;

    // Kdy znovu zkusit postavit agenta na NavMesh, když se to po spawnu nepovedlo
    private float nextAgentPlaceTry;
    // Varování "nenašel NavMesh" vypíšeme jen jednou, ať nezaplaví konzoli
    private bool agentPlaceWarningLogged;

    [Header("Synchronizace pozice")]
    [SerializeField] private float positionSyncInterval = 1f;
    [SerializeField] private float positionSyncTolerance = 2f;

    [Header("Detekce budov")]
    [SerializeField] private LayerMask buildingLayerMask;
    [SerializeField] private float buildingDetectionRadius = 5f;
    [SerializeField] private float buildingDetectionInterval = 0.5f;

    [Header("Bojové efekty")]
    [SerializeField] private DamageHitRelay damageHitRelay;

    [Header("Pohyb - klient-side detekce chůze")]
    [Tooltip("Nad touto rychlostí Agenta se jednotka považuje za 'pohybující se' (pro walk animaci).")]
    [SerializeField] private float movingVelocityThreshold = 0.01f;
    [Tooltip("AudioSource s chůzovým zvukem; při lokálně detekované chůzi se přehrává ve smyčce.")]
    [SerializeField] private AudioSource walkAudioSource;
    public GameObject scrapPrefab;
    private static readonly int IsWalkingHash = Animator.StringToHash("isWalking");

    private bool isMoving;
    private bool combatMovementPaused;

    // true = jednotku vidí nepřítel (mlha války). Nastavuje jen server.
    public NetworkVariable<bool> isVisible = new(false, writePerm: NetworkVariableWritePermission.Server);
    public bool isDiscovered = false;

    // Všechny jednotky ve hře – server z nich zjišťuje, kdo koho vidí
    public static readonly List<Troop> AllTroops = new List<Troop>();
    // Testovací scéna zapne, aby byly vidět všechny jednotky i bez mlhy války
    public static bool RevealAll = false;
    Vector3 lastKnownPosition;
    private TroopMaterial troopMaterial;

    public bool IsMoving => isMoving;

    [SerializeField] public Animator Animator;

    public int framePerUpdate = 10;

    private int frameCountSinceUpdate = 0;

    public IReadOnlyList<Building> BuildingsInRange => buildingsInRange;
    

    private List<Building> buildingsInRange = new();
    private readonly Collider[] buildingResults = new Collider[64];
    private float nextBuildingScan;

    public int Kompenzace = 1;

    public int MaxTroopAmount;
    public TroopGroup Group { get; internal set; }
    public NetworkVariable<int> TroopGroupId = new(-1, writePerm: NetworkVariableWritePermission.Server);
    // Tým jednotky. Hráčova jednotka má tým = ID hráče, AI jednotka má vlastní číslo (např. 100).
    // Podle týmu se pozná přítel a nepřítel (OwnerClientId nestačí – AI jednotky vlastní server = host).
    public NetworkVariable<ulong> TeamId = new(ulong.MaxValue, writePerm: NetworkVariableWritePermission.Server);
    // Slot ve skupině (index v UI). Klient ho potřebuje znát kvůli UI a doplňování jednotek.
    public NetworkVariable<int> GroupSlotIndex = new(-1, writePerm: NetworkVariableWritePermission.Server);

    public NetworkVariable<int> Health = new NetworkVariable<int>(
        writePerm: NetworkVariableWritePermission.Server);

    protected bool IsOperational { get; private set; } = false;

    protected NavMeshAgent Agent { get; private set; }
    public Vector3 AgentDestination => Agent.destination;
    private StatusBar statusBar;

    public GameObject Scrap;
    public int scrapDropped;

    // ---------------------------------------------------------
    // Synchronizace pozice
    // ---------------------------------------------------------

    private float nextPositionSync;
    private float stoppingDistance = 5f;

    /// <summary>
    /// Patří jednotka AI hráči? (AI jednotku vlastní server, ale má jiný tým než vlastník)
    /// </summary>
    public bool IsAi
    {
        get { return TeamId.Value != OwnerClientId; }
    }

    /// <summary>
    /// Je to jednotka hráče, který sedí u TOHOTO počítače? Používá se pro zobrazení
    /// (barva, mlha války, výběr). IsOwner nestačí – host "vlastní" i AI jednotky.
    /// </summary>
    public bool IsMine()
    {
        if (NetworkManager.Singleton == null) return false;
        return TeamId.Value == NetworkManager.Singleton.LocalClientId;
    }

    public virtual void StopCurrentTask()
    {
        if (!IsServer) return;
        if (IsAgentReady()) Agent.isStopped = true;
        GetComponent<GenericAttacker>()?.ClearCommandedTargetServer();
    }

    /// <summary>Explicit combat API used by TroopAI after group target assignment.</summary>
    public void Attack(Troop target)
    {
        if (!IsServer || target == null || target.TeamId.Value == TeamId.Value || target.Health.Value <= 0) return;
        if(GetComponent<GenericAttacker>() != null)
        {
            if(GetComponent<GenericAttacker>().SetCommandedTargetServer(target) == true)
            {
                Debug.Log($"[Troop] {name} attacking {target.name} owned by {target.OwnerClientId}");
            }
        }
    }

    public void Attack(Building target)
    {
        if (!IsServer || target == null || target.TeamId == TeamId.Value || target.Health.Value <= 0) return;
        if(GetComponent<GenericAttacker>() != null)
        {
            if(GetComponent<GenericAttacker>().SetCommandedTargetServer(target) == true)
            {
                Debug.Log($"[Troop] {name} attacking {target.name} owned by {target.OwnerClientId}");
            }
        }
    }

    public virtual void AttackServer(Troop target) => Attack(target);

    public virtual List<T> Scan<T>(TroopScanType type) where T : Component
    {
        var found = new List<T>();
        if (!IsServer || SightRange <= 0f) return found;
        Collider[] hits = Physics.OverlapSphere(transform.position, SightRange, ~0, QueryTriggerInteraction.Collide);
        var seen = new HashSet<T>();
        foreach (Collider hit in hits)
        {
            if (hit == null) continue;
            Component component = type switch
            {
                TroopScanType.Building => hit.GetComponentInParent<Building>(),
                TroopScanType.Troop => hit.GetComponentInParent<Troop>(),
                TroopScanType.TroopGroup => hit.GetComponentInParent<Troop>()?.Group,
                TroopScanType.Coria => hit.GetComponentInParent<Corium>(),
                TroopScanType.Scrap => hit.GetComponentInParent<Scrap>(),
                _ => null
            };
            if (component is T match && seen.Add(match)) found.Add(match);
        }
        return found;
    }

    public virtual List<Building> ScanBuildings() => Scan<Building>(TroopScanType.Building);
    public virtual List<Troop> ScanTroops() => Scan<Troop>(TroopScanType.Troop);
    public virtual List<TroopGroup> ScanTroopGroups()
    {
        var groups = new HashSet<TroopGroup>();
        foreach (Troop troop in ScanTroops()) if (troop != null && troop.Group != null) groups.Add(troop.Group);
        return new List<TroopGroup>(groups);
    }
    public virtual List<Corium> ScanCoria() => Scan<Corium>(TroopScanType.Coria);

    public virtual void OnSelectBuilding(Building building)
    {
        Debug.Log("onselectbuilding");
    }

    public virtual void OnSelectTroop(Troop troop)
    {
        Debug.Log("onselecttroop");
    }

    public virtual void OnSelectResource(Resource resource)
    {
        Debug.Log("onselectresource");
    }

    // Všechny zdroje zvuku jednotky (chůze, střelba, výbuch...)
    private AudioSource[] soundSources;
    // Hlasitosti nastavené v prefabu – procenta se počítají z nich
    private float[] defaultVolumes;
    private float soundVolumePercent = 100f;

    private void Awake()
    {
        // Najít hned na začátku, protože některé efekty se později od objektu odpojí
        soundSources = GetComponentsInChildren<AudioSource>(true);
        defaultVolumes = new float[soundSources.Length];

        for (int i = 0; i < soundSources.Length; i++)
        {
            defaultVolumes[i] = soundSources[i].volume;
        }
    }

    /// <summary>
    /// Nastaví hlasitost všech zvuků jednotky v procentech (0–100).
    /// 100 % = hlasitost nastavená v prefabu. Platí jen na tomto počítači.
    /// </summary>
    public void SetSoundVolume(float percent)
    {
        soundVolumePercent = Mathf.Clamp(percent, 0f, 100f);

        for (int i = 0; i < soundSources.Length; i++)
        {
            // Odpojený efekt už mohl být zničený
            if (soundSources[i] == null) continue;
            soundSources[i].volume = defaultVolumes[i] * soundVolumePercent / 100f;
        }
    }

    /// <summary>
    /// Vrátí nastavenou hlasitost v procentech (0–100).
    /// </summary>
    public float GetSoundVolume()
    {
        return soundVolumePercent;
    }

    public override void OnNetworkSpawn()
    {
        // Na klientovi se slot musí převzít ze serveru, jinak by byl vždy 0
        if (!IsServer) groupSpriteIndex = GroupSlotIndex.Value;

        // Pojistka: když tým nikdo nenastavil, jednotka patří týmu svého vlastníka
        if (IsServer && TeamId.Value == ulong.MaxValue) TeamId.Value = OwnerClientId;

        AllTroops.Add(this);

        // Hlasitost, kterou si hráč nastavil v menu pauzy
        SetSoundVolume(PlayerPrefs.GetFloat(PauseMenu.SoundVolumeKey, 100f));

        currentVisibility.gameObject.transform.localScale =
            new Vector3(SightRange/2, SightRange/2, SightRange/2);
        // Odhalovat mlhu smí jen moje jednotky (ne AI jednotky, které host technicky vlastní)
        if (!IsMine())
        {
            Destroy(currentVisibility);
        }
        if (IsServer)
        {
            Health.Value = MaxHealth;
            if(scrapDropped <= 0)
            {
                scrapDropped = (int)((float) Cost * 0.5f);
            }
        }

        // Boost půjde na klientovi i server zvlášť, protože se stejně pravděpodobně bude kontrolovat vzdálenost při výstřelu rychlost atd
        // takže i kdyby si klient dal upgrade svůj tak by nefungoval
        // AI nemá hráčský objekt, takže nemá ani vylepšení
        if (!IsAi)
        {
            NetworkManager.Singleton.ConnectedClients[OwnerClientId]
                .PlayerObject.GetComponent<TechResolver>().AddBoost(this);
        }

        IsOperational = true;

        // AI jednotku si do skupiny přidá AiPlayer sám, hráčská skupina to není
        if ((IsOwner || IsServer) && !IsAi)
        {
            TroopInteractor interactor =
                NetworkManager.Singleton.ConnectedClients[OwnerClientId]
                .PlayerObject.GetComponent<TroopInteractor>();

            if (interactor != null)
                interactor.RegisterTroop(this, Group);
            else
                Debug.LogWarning(
                    $"[Troop-DIAG] {name} nenašel TroopInteractor na vlastním PlayerObjectu.");
        }

        statusBar = GetComponent<StatusBar>();

        statusBar.SetValue(Health.Value, MaxHealth);
        Health.OnValueChanged += OnHealthChanged;

        OnSpawned();

        troopMaterial = GetComponent<TroopMaterial>();

        // Nepřátelská jednotka se zobrazí jen když ji vidíme (i pro hráče připojené později)
        isVisible.OnValueChanged += OnIsVisibleChanged;
        if (!IsMine())
            SetVisibilityLocally(isVisible.Value);

        Agent = GetComponent<NavMeshAgent>();
        editorAvoidance = Agent.obstacleAvoidanceType;
        ResetStuckCheck();
        PlaceAgentOnNavMesh();
        // isStopped jde nastavit jen agentovi na NavMeshi. Klient, který se připojí,
        // dostane už existující (např. AI) jednotky dřív, než je agent na NavMeshi –
        // bez téhle podmínky Unity hodí chybu a editor se pozastaví (Error Pause).
        if (Agent.isOnNavMesh)
            Agent.isStopped = combatMovementPaused;
        if(GetComponent<GenericAttacker>() != null)
        {
            Agent.stoppingDistance = (AttackRange - 0.1f) / 2.0f;
        }
        else
        {
            Agent.stoppingDistance = stoppingDistance;
        }
        

        if (damageHitRelay == null)
            damageHitRelay = GetComponent<DamageHitRelay>();

        // Animator si má pamatovat parametry, i když se model v mlze skryje
        if (Animator != null)
        {
            Animator.keepAnimatorStateOnDisable = true;
            SetWalking(false);
        }

        if (walkAudioSource != null)
        {
            walkAudioSource.loop = true;
            walkAudioSource.Stop();
        }

        if (!Agent.isOnNavMesh)
        {
            Debug.LogWarning(
                $"[Troop-DIAG] {name} NENÍ na NavMeshi hned po spawnu!");
        }

        if (IsOwner)
            nextPositionSync = Time.time;

        Debug.Log(
            $"[Troop-DIAG] {name} OnNetworkSpawn | IsServer={IsServer} IsOwner={IsOwner} " +
            $"| pozice={transform.position} | Agent.isOnNavMesh={Agent.isOnNavMesh} " +
            $"| Agent.enabled={Agent.enabled}");

        if (!Agent.isOnNavMesh)
        {
            Debug.LogWarning(
                $"[Troop-DIAG] {name} NENÍ na NavMeshi hned po spawnu! " +
                $"Pozice {transform.position} pravděpodobně neodpovídá NavMeshi na tomto klientovi.");
        }
    }

    public override void OnNetworkDespawn()
    {
        IsOperational = false;
        AllTroops.Remove(this);
        Health.OnValueChanged -= OnHealthChanged;
        isVisible.OnValueChanged -= OnIsVisibleChanged;
        if (Group != null) Group.RemoveUnit(this);

        // V menu (bitva na pozadí) host nemá hráčský objekt, proto kontrola na null
        if ((IsOwner || IsServer) &&
            NetworkManager.Singleton != null &&
            NetworkManager.Singleton.LocalClient != null &&
            NetworkManager.Singleton.LocalClient.PlayerObject != null)
        {
            TroopInteractor interactor =
                NetworkManager.Singleton.LocalClient.PlayerObject
                .GetComponent<TroopInteractor>();

            if (interactor != null)
                interactor.UnregisterTroop(this);
        }
        if(IsServer)
        {
            Building.SpawnScrap(scrapPrefab, transform.position, transform.rotation, OwnerClientId, scrapDropped, IsAi);
        }
    }

    private void OnHealthChanged(int previousValue, int newValue)
    {
        statusBar.SetValue(newValue, MaxHealth);
    }
    
/*    private void ScanBuildings()
    {
        int count = Physics.OverlapSphereNonAlloc(
            transform.position,
            buildingDetectionRadius,
            buildingResults,
            buildingLayerMask);

        HashSet<Building> currentBuildings = new();

        for (int i = 0; i < count; i++)
        {
            if (buildingResults[i] == null)
                continue;

            Building building =
                buildingResults[i].GetComponentInParent<Building>();

            if (building == null)
                continue;

            currentBuildings.Add(building);

            if (!buildingsInRange.Contains(building))
            {
                buildingsInRange.Add(building);
                Debug.Log(
                    $"[Troop] {name} detekuje budovu {building.name} v dosahu.");
            }
        }

        for (int i = buildingsInRange.Count - 1; i >= 0; i--)
        {
            Building building = buildingsInRange[i];

            if (building == null || !currentBuildings.Contains(building))
            {
                if (building != null)
                {
                    Debug.Log(
                        $"[Troop] {name} ztrácí budovu {building.name} z dosahu.");
                }

                buildingsInRange.RemoveAt(i);
            }
        }
    }*/

    public virtual void OnSpawned() { }

    public virtual void UpdateTroop() { }

    public virtual void RepairBuilding(Building building) { }

    public virtual void BuildBuilding(Building building) { }

    public void RequestMove(
        Vector3 destination,
        int groupIndex = 0,
        int groupSize = 1)
    {
        if (IsServer)
        {
            MoveTo(ApplyFormationOffset(destination, groupIndex, groupSize));
            return;
        }
        if (!IsOwner)
        {
            Debug.LogWarning(
                $"[Troop-DIAG] {name} RequestMove voláno, ale IsOwner=false. Ignoruji.");
            return;
        }

        if (!IsOperational)
        {
            Debug.LogWarning(
                $"[Troop-DIAG] {name} RequestMove voláno, ale IsOperational=false. Ignoruji.");
            return;
        }

        Debug.Log(
            $"[Troop-DIAG] {name} RequestMove -> posílám ServerRpc, cíl={destination}");

        RequestMoveServerRpc(destination, groupIndex, groupSize);
    }

    public virtual void MoveTo(Vector3 destination)
    {
        if (!IsOperational || !IsServer)
        {
            Debug.Log(
                $"[Troop-DIAG] {name} MoveTo zamítnuto | " +
                $"IsOperational={IsOperational} IsServer={IsServer}");
            return;
        }

        bool sampled = NavMesh.SamplePosition(
            destination,
            out NavMeshHit hit,
            navMeshSampleRadius,
            NavMesh.AllAreas);

        if (!sampled)
        {
            Debug.LogWarning(
                $"[Troop-DIAG] {name} NavMesh.SamplePosition SELHALO " +
                $"pro cíl {destination}");
            return;
        }

        // Agent mimo NavMesh by hodil chybu (a editor by se pozastavil) – zkusíme ho postavit znovu
        if (!IsAgentReady() && !PlaceAgentOnNavMesh())
        {
            Debug.LogWarning($"[Troop] {name} nemůže jít k cíli, není na NavMeshi");
            return;
        }

        Agent.isStopped = false;

        Debug.Log(
            $"[Troop-DIAG] {name} [SERVER] SetDestination -> " +
            $"vstup={destination} vysamplovano={hit.position}");

        Agent.SetDestination(hit.position);

        MoveClientRpc(hit.position);
    }

    /// <summary>
    /// Jen server: jednotka zahodí cestu a zůstane stát (např. když má cíl v dosahu a střílí).
    /// </summary>
    public void StopMoving()
    {
        if (!IsServer || Agent == null || !Agent.enabled || !Agent.isOnNavMesh) return;

        // Už stojí – nic neposílat, volá se to při každém skenu cíle
        if (!Agent.hasPath && !Agent.pathPending) return;

        Agent.ResetPath();
        StopMovingClientRpc();
    }

    /// <summary>
    /// Má jednotka právě nějakou cestu, po které jde?
    /// </summary>
    public bool HasMovePath()
    {
        if (Agent == null || !Agent.enabled) return false;
        return Agent.hasPath || Agent.pathPending;
    }

    [ClientRpc]
    private void StopMovingClientRpc()
    {
        if (IsServer) return;
        if (Agent == null || !Agent.enabled || !Agent.isOnNavMesh) return;

        Agent.ResetPath();
    }

    [ClientRpc]
    private void MoveClientRpc(Vector3 destination)
    {
        if (IsServer)
            return;

        if (!IsAgentReady() && !PlaceAgentOnNavMesh())
        {
            Debug.LogWarning($"[Troop] {name} [CLIENT] nemůže jít k cíli, není na NavMeshi");
            return;
        }

        bool sampled = NavMesh.SamplePosition(
            destination,
            out NavMeshHit hit,
            navMeshSampleRadius,
            NavMesh.AllAreas);

        if (sampled)
        {
            Debug.Log(
                $"[Troop-DIAG] {name} [CLIENT] SetDestination -> " +
                $"od serveru přišlo={destination} lokálně={hit.position}");

            Agent.SetDestination(hit.position);
        }
        else
        {
            Debug.LogWarning(
                $"[Troop-DIAG] {name} [CLIENT] NavMesh.SamplePosition SELHALO " +
                $"pro {destination}.");
        }
    }

    // ---------------------------------------------------------
    // Klienti pravidelně posílají pozici serveru ke kontrole.
    // ---------------------------------------------------------

    private void SendPositionSync()
    {
        if (IsServer || !IsOperational)
            return;

        CheckPositionServerRpc(transform.position);
    }

    [ServerRpc(RequireOwnership = false)]
    private void CheckPositionServerRpc(Vector3 clientPosition, ServerRpcParams rpcParams = default)
    {
        if (!IsOperational || !NetworkManager.ConnectedClients.ContainsKey(rpcParams.Receive.SenderClientId))
            return;

        if (Vector3.Distance(clientPosition, transform.position) <= positionSyncTolerance)
        {
            return;
        }
        Debug.Log($"Position Sync {Vector3.Distance(clientPosition, transform.position)}");
        CorrectPositionClientRpc(transform.position);
    }

    [ClientRpc]
    private void CorrectPositionClientRpc(Vector3 serverPosition)
    {
        if (IsServer || Agent == null)
            return;

        transform.position = serverPosition;
    }

    [ServerRpc]
    public void RequestMoveServerRpc(
        Vector3 destination,
        int groupIndex = 0,
        int groupSize = 1,
        ServerRpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId)
        {
            Debug.LogWarning(
                $"[Troop-DIAG] {name} RequestMoveServerRpc zamítnuto - " +
                $"sender {rpcParams.Receive.SenderClientId} není owner ({OwnerClientId}).");

            return;
        }

        if (!IsOperational)
        {
            Debug.LogWarning(
                $"[Troop-DIAG] {name} RequestMoveServerRpc zamítnuto - " +
                $"IsOperational=false.");

            return;
        }

        if (Mathf.Abs(destination.x) > mapaHranice ||
            Mathf.Abs(destination.z) > mapaHranice)
        {
            Debug.LogWarning(
                $"[Troop-DIAG] {name} RequestMoveServerRpc zamítnuto - " +
                $"cíl {destination} mimo mapaHranice ({mapaHranice}).");

            return;
        }

        Vector3 finalDestination =
            ApplyFormationOffset(destination, groupIndex, groupSize);

        if (groundLayerMask.value != 0 &&
            !JeNaValidniZemi(finalDestination))
        {
            Debug.LogWarning(
                $"[Troop-DIAG] {name} RequestMoveServerRpc zamítnuto - " +
                $"JeNaValidniZemi selhalo pro {finalDestination}.");

            return;
        }

        Debug.Log(
            $"[Troop-DIAG] {name} RequestMoveServerRpc OK, " +
            $"volám MoveTo({finalDestination})");

        MoveTo(finalDestination);
    }

    private Vector3 ApplyFormationOffset(
        Vector3 center,
        int index,
        int groupSize)
    {
        if (groupSize <= 1)
            return center;

        int columns = Mathf.CeilToInt(Mathf.Sqrt(groupSize));
        int row = index / columns;
        int col = index % columns;

        float offsetX =
            (col - columns / 2f) * formationSpacing;

        float offsetZ =
            (row - columns / 2f) * formationSpacing;

        return center + new Vector3(offsetX, 0f, offsetZ);
    }

    private bool JeNaValidniZemi(Vector3 point)
    {
        bool hitSomething = Physics.Raycast(
            point + Vector3.up * 5f,
            Vector3.down,
            out RaycastHit hit,
            100f,
            groundLayerMask);

        if (!hitSomething)
        {
            Debug.LogWarning(
                $"[Troop-DIAG] JeNaValidniZemi - raycast z " +
                $"{point + Vector3.up * 5f} dolů NETREFIL nic.");
        }
        else
        {
            Debug.Log(
                $"[Troop-DIAG] JeNaValidniZemi - raycast trefil " +
                $"'{hit.collider.name}' na výšce {hit.point.y:F2}.");
        }

        return hitSomething;
    }

    public virtual void TakeDamage(int damage)
    {
        TakeDamage(damage, DamageType.BigAutomaticGun);
    }

    public virtual void TakeDamage(int damage, DamageType damageType)
    {
        if (!IsServer || !IsOperational || damage <= 0 || Health.Value <= 0)
            return;

        // Efekt zásahu na všech počítačích (i na hostovi)
        PlayHitEffectClientRpc(damageType);

        TakeDamageWithoutEffect(damage);
    }

    /// <summary>
    /// Server: ubere HP, ale efekt zásahu nespustí.
    /// Používá střelba, kde si efekt spustí každý počítač sám, až mu doletí střela (GenericAttacker).
    /// </summary>
    public void TakeDamageWithoutEffect(int damage)
    {
        if (!IsServer || !IsOperational || damage <= 0 || Health.Value <= 0)
            return;

        // Upozorní hráče, že jeho skupina dostává zásahy (má vlastní cooldown)
        if (Group != null) Group.NotifyUnderAttack();

        if ((Health.Value - damage) <= 0)
            Die();
        else
            Health.Value -= damage;
    }

    [ClientRpc]
    private void PlayHitEffectClientRpc(DamageType damageType)
    {
        PlayHitEffect(damageType);
    }

    /// <summary>Přehraje částice a zvuk zásahu jen na tomto počítači.</summary>
    public void PlayHitEffect(DamageType damageType)
    {
        if (damageHitRelay == null) return;
        // Cizí jednotku schovanou v mlze války nevidíme, takže ani její zásah
        if (!IsMine() && !IsModelVisibleLocally()) return;
        damageHitRelay.PlayHit(damageType);
    }

    protected virtual void Die()
    {
        if (!IsServer)
            return;

        IsOperational = false;
        Health.Value = 0;
        // Upozornění v HUD hráče, kterému jednotka patřila
        if (Group != null) Group.NotifyUnitLost(this);
        GetComponent<NetworkObject>().Despawn();
    }

    /// <summary>
    /// Server: zjistí, jestli tuhle jednotku vidí některý nepřítel, a uloží to do isVisible.
    /// Klienti pak podle isVisible jednotku zobrazí nebo skryjí (OnIsVisibleChanged).
    /// </summary>
    private void UpdateVisibilityServer()
    {
        bool seen = IsSeenByEnemyServer();
        if (isVisible.Value != seen)
            isVisible.Value = seen;
    }

    /// <summary>
    /// Vidí tuhle jednotku některá nepřátelská jednotka nebo budova?
    /// Počítá se s dohledem (SightRange) toho, kdo se dívá, ne téhle jednotky.
    /// </summary>
    private bool IsSeenByEnemyServer()
    {
        foreach (Troop troop in AllTroops)
        {
            if (troop == null || troop.TeamId.Value == TeamId.Value) continue;
            if (troop.CanSeePosition(transform.position)) return true;
        }

        foreach (Building building in Building.AllBuildings)
        {
            if (building == null || building.TeamId == TeamId.Value) continue;
            if (building.CanSeePosition(transform.position)) return true;
        }

        return false;
    }

    /// <summary>
    /// Server: vidí tuhle jednotku daný tým (některá jeho jednotka nebo budova)?
    /// Jednotky v mlze války se nedají pronásledovat ani na ně útočit – útočníci je "zapomenou".
    /// </summary>
    public bool IsSeenByTeam(ulong teamId)
    {
        // Testovací režim bez mlhy války – vidí se všechno
        if (RevealAll) return true;

        foreach (Troop troop in AllTroops)
        {
            if (troop == null || troop.TeamId.Value != teamId) continue;
            if (troop.CanSeePosition(transform.position)) return true;
        }

        foreach (Building building in Building.AllBuildings)
        {
            if (building == null || building.TeamId != teamId) continue;
            if (building.CanSeePosition(transform.position)) return true;
        }

        return false;
    }

    /// <summary>
    /// Vidí tahle jednotka na dané místo? (žije a místo je v jejím SightRange)
    /// </summary>
    public bool CanSeePosition(Vector3 position)
    {
        if (!IsOperational || Health.Value <= 0 || SightRange <= 0f) return false;
        return Vector3.Distance(transform.position, position) <= SightRange;
    }

    private void OnIsVisibleChanged(bool previousValue, bool newValue)
    {
        // Svoje jednotky vidím vždycky
        if (IsMine()) return;
        SetVisibilityLocally(newValue);
    }

    /// <summary>
    /// Je model jednotky na TOMTO počítači vidět (není skrytý v mlze války)?
    /// </summary>
    public bool IsModelVisibleLocally()
    {
        if (troopMaterial == null || troopMaterial.model == null) return true;
        return troopMaterial.model.activeSelf;
    }

    private void SetVisibilityLocally(bool visible)
    {
        if (RevealAll) visible = true;

        if (statusBar != null && statusBar.pivot != null)
            statusBar.pivot.gameObject.SetActive(visible);

        if (troopMaterial != null && troopMaterial.model != null)
        {
            bool wasHidden = !troopMaterial.model.activeSelf;
            troopMaterial.model.SetActive(visible);

            // Po znovuzobrazení modelu znovu nastavit animace,
            // jinak by jednotka mohla stát nebo střílet, i když jde
            if (visible && wasHidden)
                RefreshAnimatorState();
        }
    }

    /// <summary>
    /// Znovu nastaví animaci chůze a střelby podle aktuálního stavu.
    /// </summary>
    public void RefreshAnimatorState()
    {
        SetWalking(isMoving);

        GenericAttacker attacker = GetComponent<GenericAttacker>();
        if (attacker != null)
            attacker.RefreshAnimationState();
    }
    private void Update()
    {
        if (!IsOperational)
            return;

        // Agent se po spawnu nepostavil na NavMesh – zkoušíme to znovu, dokud se to nepovede
        if (Agent != null && !Agent.enabled && Time.time >= nextAgentPlaceTry)
        {
            nextAgentPlaceTry = Time.time + 0.5f;
            PlaceAgentOnNavMesh();
        }
        // -----------------------------------------------------
        // Klient -> server kontrola pozice
        // -----------------------------------------------------

        if (!IsServer && Time.time >= nextPositionSync)
        {
            nextPositionSync = Time.time + positionSyncInterval;
            SendPositionSync();
        }

        if (IsServer)
            CheckStuck();

        // Klient-side detekce pohybu
        UpdateMovementState();

        if (Time.time >= nextBuildingScan)
        {
            nextBuildingScan =
                Time.time + buildingDetectionInterval;

            buildingsInRange = ScanBuildings();
            if(IsServer)
            {
                UpdateVisibilityServer();
            }

        }

        frameCountSinceUpdate++;

        if (framePerUpdate - frameCountSinceUpdate <= 0)
        {
            UpdateTroop();
            frameCountSinceUpdate = 0;
        }
    }

    /// <summary>
    /// Jen server: když má jednotka jít, ale stojí na místě, na chvíli jí vypne vyhýbání,
    /// aby projela skrz jednotky, o které se zasekla.
    /// </summary>
    private void CheckStuck()
    {
        if (avoidanceOff)
        {
            if (Time.time < avoidanceOnTime) return;

            SetAvoidanceOffClientRpc(false);
            avoidanceOff = false;
            ResetStuckCheck();
            return;
        }

        // Jednotka, která má stát, nebo se od minula posunula, zaseknutá není
        float movedDistance = Vector3.Distance(transform.position, stuckCheckPosition);
        if (!ShouldBeMoving() || movedDistance > stuckMoveDistance)
        {
            ResetStuckCheck();
            return;
        }

        if (Time.time - stuckCheckStart < stuckTime) return;

        avoidanceOff = true;
        avoidanceOnTime = Time.time + avoidanceOffTime;
        SetAvoidanceOffClientRpc(true);
    }

    /// <summary>
    /// Má agent cíl, ke kterému ještě nedošel, a nestojí kvůli boji?
    /// </summary>
    private bool ShouldBeMoving()
    {
        if (!IsAgentReady()) return false;
        if (Agent.isStopped || !Agent.hasPath) return false;

        return Agent.remainingDistance > Agent.stoppingDistance;
    }

    private void ResetStuckCheck()
    {
        stuckCheckPosition = transform.position;
        stuckCheckStart = Time.time;
    }

    /// <summary>
    /// Vypne nebo vrátí vyhýbání. Běží i u klientů, protože si pohyb počítají sami.
    /// </summary>
    [ClientRpc]
    private void SetAvoidanceOffClientRpc(bool off)
    {
        // RPC může dorazit dřív, než se jednotka u klienta připraví
        if (Agent == null) return;

        if (off)
            Agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
        else
            Agent.obstacleAvoidanceType = editorAvoidance;
    }

    /// <summary>
    /// Je agent zapnutý a stojí na NavMeshi? Jen pak se mu smí volat SetDestination, isStopped apod.
    /// </summary>
    private bool IsAgentReady()
    {
        return Agent != null && Agent.enabled && Agent.isOnNavMesh;
    }

    /// <summary>
    /// Postaví agenta na nejbližší místo NavMeshe a zapne ho.
    /// Když NavMesh poblíž není, agenta nechá vypnutého – zapnutí by hodilo chybu
    /// "Failed to create agent" a editor by se pozastavil (Error Pause). Update to pak zkusí znovu.
    /// </summary>
    private bool PlaceAgentOnNavMesh()
    {
        if (Agent == null) return false;
        if (IsAgentReady()) return true;

        // Hledáme NavMesh pro stejný typ agenta, jaký má jednotka
        NavMeshQueryFilter filter = new NavMeshQueryFilter();
        filter.agentTypeID = Agent.agentTypeID;
        filter.areaMask = Agent.areaMask;

        NavMeshHit hit;
        if (!NavMesh.SamplePosition(transform.position, out hit, navMeshSampleRadius, filter))
        {
            if (!agentPlaceWarningLogged)
            {
                // Jen varování: klient může jednotku dostat dřív, než se mu načte mapa.
                // Update to zkusí znovu. LogError by kvůli tomu pozastavil editor (Error Pause).
                Debug.LogWarning($"[Troop] {name} nenašel NavMesh u pozice {transform.position}, agent zůstává vypnutý");
                agentPlaceWarningLogged = true;
            }
            return false;
        }

        // Agent má "nohy" o baseOffset níž než objekt. Vzdušné jednotky (Bird, Medium)
        // mají velký baseOffset, takže objekt musí být nad NavMeshem o tuhle výšku,
        // jinak jsou nohy hluboko pod zemí a agent NavMesh nenajde.
        float heightOffset = Agent.baseOffset * transform.lossyScale.y;
        Vector3 agentPosition = hit.position + Vector3.up * heightOffset;

        transform.position = agentPosition;
        Agent.enabled = true;

        // Pojistka: kdyby se agent po zapnutí sám nepřichytil, přesuneme ho na nalezený bod
        if (!Agent.isOnNavMesh)
            Agent.Warp(agentPosition);

        if (Agent.isOnNavMesh)
            agentPlaceWarningLogged = false;
        return Agent.isOnNavMesh;
    }

    public void SetWalking(bool walking)
    {
        if(Animator == null)
            return;
        Animator.SetBool(IsWalkingHash, walking);
    }

    /// <summary>
    /// Pauses/resumes the current NavMesh path while this troop is engaged in combat.
    /// Setting isStopped preserves the path so the agent continues toward its existing
    /// destination when combat ends.
    /// </summary>
    public void SetCombatMovementPaused(bool paused)
    {
        combatMovementPaused = paused;

        if (Agent != null && Agent.enabled && Agent.isOnNavMesh)
            {Agent.isStopped = paused;}
        else
        {
            Debug.Log($"[Troop] Jednotka nemůže zastavit, agent není v funkčním stavu");
        }
    }

    private void UpdateMovementState()
    {
        bool walking = Agent != null &&
                       Agent.enabled &&
                       Agent.isOnNavMesh &&
                       Agent.velocity.sqrMagnitude > movingVelocityThreshold;

        if (walking == isMoving)
            return;

        isMoving = walking;
        SetWalking(walking);

        if (walkAudioSource != null)
        {
            if (walking)
            {
                // V mlze války je model skrytý a AudioSource vypnutý – pak nehrát
                if (walkAudioSource.isActiveAndEnabled && !walkAudioSource.isPlaying)
                    walkAudioSource.Play();
            }
            else
            {
                walkAudioSource.Stop();
            }
        }

        OnMovingStateChanged(isMoving);
        
    }

    protected virtual void OnMovingStateChanged(bool isMoving) { }

    public bool IsNearEnough(Vector3 first, Vector3 second)
    {
        return Vector3.Distance(first, second) <
               SightRange + Kompenzace;
    }

    public bool hasTarget()
    {
        return GetComponent<GenericAttacker>()?.CurrentTarget != null;
    }

    public bool IsNearEnough(Vector3 first, Building second)
    {
        return Vector3.Distance(
            first,
            second.GameObject().transform.position) <
            SightRange + Kompenzace;
    }

    public bool IsNearEnough(Vector3 first, Troop second)
    {
        return Vector3.Distance(
            first,
            second.GameObject().transform.position) <
            SightRange + Kompenzace;
    }

    public bool IsNearEnough(Troop first, Vector3 second)
    {
        return Vector3.Distance(
            second,
            first.GameObject().transform.position) <
            SightRange + Kompenzace;
    }

    public bool IsNearEnough(Building first, Vector3 second)
    {
        return Vector3.Distance(
            second,
            first.GameObject().transform.position) <
            SightRange + Kompenzace;
    }

    public bool IsNearEnough(
        Building first,
        Building second)
    {
        return Vector3.Distance(
            second.GameObject().transform.position,
            first.GameObject().transform.position) <
            SightRange + Kompenzace;
    }

    public bool IsNearEnough(
        Troop first,
        Troop second)
    {
        return Vector3.Distance(
            second.GameObject().transform.position,
            first.GameObject().transform.position) <
            SightRange + Kompenzace;
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.cyan;

        Gizmos.DrawWireSphere(
            transform.position,
            SightRange);

        Gizmos.color = Color.red;

        Gizmos.DrawWireSphere(
            transform.position,
            AttackRange);
    }
#endif
}
