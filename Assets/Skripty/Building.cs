using System.Collections.Generic;
using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

[RequireComponent(typeof(BuildingMaterial))]
public abstract class Building : NetworkBehaviour, IDamageable, ISoundVolume
{
    /// <summary>Raised on the server when this building enters or leaves an energy shortage.</summary>
    public event Action<Building, bool> EnergyShortageChanged;
    public bool LacksEnergy { get; private set; }
    // Kopie LacksEnergy pro klienty – podle ní se nad budovou ukáže ikona "nemá elektřinu". Nastavuje jen server.
    public NetworkVariable<bool> NoEnergy = new(false, writePerm: NetworkVariableWritePermission.Server);
    [Header("Stats – nastav v Inspectoru na prefabu")]
    public int MaxHealth;
    public int RequiredCorium;
    public int MaxBuildingAmount;
    public int CoriumConsumption;
    public int EnergyConsumption;
    public int CoriumProduction;
    public int EnergyProduction;
    public int Level;
    public int Damage;
    public float AttackRange;
    public float AttackSpeed;
    public float AttackCooldown;
    public float SightRange;
    [Header("Označení výběru")]
    [Tooltip("Velikost kroužku Unit Selection pod budovou (násobí se ještě nastavením v Inspector skriptu).")]
    public float SelectionScale = 1f;
    [Header("Air combat")]
    [Tooltip("Can this building attack air units?")]
    public bool CanAttackAir;
    public bool IsPowerSource;
    public bool IsEnergyConsumer;
    private bool IsDestroyed = false;
    // true = budovu vidí nepřítel (mlha války). Nastavuje jen server.
    public NetworkVariable<bool> isVisible = new(false, writePerm: NetworkVariableWritePermission.Server);
    private StatusBar statusBar = null;
    public GameObject visibilityMap;
    // true = budova odhaluje mlhu svému hráči (je dostavěná a má energii). Nastavuje jen server.
    public NetworkVariable<bool> RevealsFog = new(false, writePerm: NetworkVariableWritePermission.Server);
    [SerializeField] private NavMeshObstacle BuildingObstacle;
    [Tooltip("Jak často server kontroluje, jestli budovu vidí nepřítel (v sekundách).")]
    [SerializeField, Min(0.05f)] private float visibilityScanInterval = 0.25f;
    private float nextVisibilityScanTime;

    // Všechny budovy ve hře – server z nich zjišťuje, kdo koho vidí
    public static readonly List<Building> AllBuildings = new List<Building>();

    // Tým AI hráče, kterému budova patří. ulong.MaxValue = budova patří hráči.
    // Nastavuje ho AIPlayer PŘED spawnem (AI budovy vlastní server = host).
    public NetworkVariable<ulong> AiTeamId = new(ulong.MaxValue, writePerm: NetworkVariableWritePermission.Server);

    /// <summary>
    /// Tým budovy. Hráčova budova má tým = ID vlastníka, AI budova tým svého AI hráče.
    /// Porovnávej podle něj přítel/nepřítel (stejně jako Troop.TeamId).
    /// </summary>
    public ulong TeamId
    {
        get
        {
            if (IsAi) return AiTeamId.Value;
            return OwnerClientId;
        }
    }

    /// <summary>
    /// Patří budova AI hráči? Taková budova nemá hráčský objekt (zdroje, výzkum, energii).
    /// </summary>
    public bool IsAi
    {
        get { return AiTeamId.Value != ulong.MaxValue; }
    }

    /// <summary>
    /// Je to budova hráče, který sedí u TOHOTO počítače? IsOwner nestačí – host "vlastní" i AI budovy.
    /// </summary>
    public bool IsMine()
    {
        if (NetworkManager.Singleton == null) return false;
        return TeamId == NetworkManager.Singleton.LocalClientId;
    }

    public enum BuildingType
    {
        Core,
        LaserTower,
        Battery,
        Mine,
        Factory,
        Wall,
        Radar,
        EnergyPlant,
        Gate,
        Storage,
        connector,
        RoboFactory,
        AirPort
    }

    public abstract BuildingType Type { get; }

    public NetworkVariable<int> Health =
        new NetworkVariable<int>(
            writePerm: NetworkVariableWritePermission.Server);

    public NetworkVariable<int> StoredCorium =
        new NetworkVariable<int>(
            writePerm: NetworkVariableWritePermission.Server);

    // Corium uložené ve skladu budovy (jen Core a Storage).
    // Pozor: StoredCorium výš je něco jiného – to je corium vložené do stavby.
    public NetworkVariable<int> CoriumInStorage =
        new NetworkVariable<int>(
            writePerm: NetworkVariableWritePermission.Server);

    protected PlayerResources OwnerResources { get; private set; }

    // Budova existuje a může přijímat damage / fungovat.
    public bool IsOperational { get; set; } = false;

    public NetworkVariable<bool> IsConnected =
        new NetworkVariable<bool>(
            writePerm: NetworkVariableWritePermission.Server);

    public NetworkVariable<bool> IsConstructionComplete =
        new NetworkVariable<bool>(
            writePerm: NetworkVariableWritePermission.Server);

    // Trvalá značka pro aktuální instanci: po dokončení stavby zůstane true,
    // i když se později změní nebo resetuje její stav konstrukce.
    private bool wasEverBuilt;

    public bool NeedsConstruction =>
        !IsConstructionComplete.Value;

    public int MissingCorium =>
        RequiredCorium - StoredCorium.Value;

    public bool CanReceiveCorium =>
        !IsConstructionComplete.Value;

    private BuildingMaterial buildingMaterial;
    public int scrapDropped;
    public GameObject scrapPrefab;

    // Budovu zboural hráč sám (tlačítko Zničit / klávesa Q).
    // Pak se scrap počítá podle procent stavby, ne podle wasEverBuilt.
    private bool wasDemolished;
    private int demolishScrapAmount;

    public void ReceiveCorium(int amount)
    {
        StoredCorium.Value += amount;
        
        if (StoredCorium.Value >= RequiredCorium)
        {
            // Pamatujeme si, jestli se budova dostavěla právě teď (a ne už dřív).
            bool justFinished = !IsConstructionComplete.Value;

            if (IsServer)
            {
                StoredCorium.Value = RequiredCorium;
                IsConstructionComplete.Value = true;
                wasEverBuilt = true;
            }

            OnBuilt();

            // Dokončení musí nastavit základní stav nezávisle na tom, jestli
            // konkrétní budova přepisuje OnBuilt() a volá base.OnBuilt().
            if (IsServer)
            {
                Health.Value = MaxHealth;
                UpdateBuildingObstacle();

                if (justFinished)
                {
                    ApplyResearchAfterBuilt();
                    NotifyOwner(NotificationType.Success, "Stavba dokončena", $"{Type} je postavená.", "built_" + Type, 0f);
                }

                // Dostavěný sklad zvýší hráči maximální corium
                if (justFinished && GetCoriumCapacity() > 0 && OwnerResources != null)
                    OwnerResources.RecalculateCorium();
            }
        }

        if (!IsServer)
            return;

        if(RequiredCorium <= 0)
        {
            buildingMaterial.SetBuildPercentClientRpc(100);      
        }
        else
        {
            buildingMaterial.SetBuildPercentClientRpc(5+ (int) ( (float) ((float)StoredCorium.Value/(float)RequiredCorium)*100));
        }

        if (IsConstructionComplete.Value)
            return;

    }

    // Všechny zdroje zvuku budovy (střelba, výbuch, výroba...)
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
    /// Nastaví hlasitost všech zvuků budovy v procentech (0–100).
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
        AllBuildings.Add(this);

        // Hlasitost, kterou si hráč nastavil v menu pauzy
        SetSoundVolume(PlayerPrefs.GetFloat(PauseMenu.SoundVolumeKey, 100f));

        visibilityMap.gameObject.transform.localScale =
            new Vector3(SightRange/2, SightRange/2, SightRange/2);
        // Mlhu odhalují jen moje budovy (ne AI budovy, které host technicky vlastní)
        if (!IsMine())
        {
            Destroy(visibilityMap);
        }
        // Nedostavěná budova nebo budova bez energie mlhu neodhaluje
        RevealsFog.OnValueChanged += OnRevealsFogChanged;
        SetFogRevealLocally(RevealsFog.Value);

        BuildingObstacle = GetComponent<NavMeshObstacle>();
        if (BuildingObstacle != null)
            BuildingObstacle.enabled = false;

        IsConstructionComplete.OnValueChanged += OnConstructionCompleteChanged;

        // AI nemá hráčský objekt, takže ani suroviny (jinak by platil host)
        if (IsServer && !IsAi)
        {
            var client = NetworkManager.Singleton.ConnectedClients[OwnerClientId];
            OwnerResources = client.PlayerObject.GetComponent<PlayerResources>();
        }

        if (IsServer)
        {
            if(scrapDropped <= 0)
            {
                scrapDropped = (int)((float) RequiredCorium * 0.5f);
            }
        }

        // AI nemá výzkum, takže ani vylepšení
        if ((IsOwner || IsServer) && !IsAi)
        {
            if (NetworkManager.Singleton.ConnectedClients.TryGetValue(OwnerClientId, out var ownerClient) &&
                ownerClient.PlayerObject != null)
            {
                TechResolver techResolver = ownerClient.PlayerObject.GetComponent<TechResolver>();
                techResolver?.AddBoost(this);
            }
        }

        IsOperational = true;

        buildingMaterial = GetComponent<BuildingMaterial>();

        // Nepřátelská budova se zobrazí jen když ji vidíme (i pro hráče připojené později)
        isVisible.OnValueChanged += OnIsVisibleChanged;
        if (!IsMine())
            SetVisibilityLocally(isVisible.Value);

        // AI budovy si eviduje AIPlayer, do seznamu hosta nepatří
        if ((IsOwner || IsServer) && !IsAi)
        {
            BuildingInteractor interactor = NetworkManager.Singleton.ConnectedClients[OwnerClientId].PlayerObject.GetComponent<BuildingInteractor>();
            if (interactor != null)
            {
                if (!interactor.RegisterBuilding(this))
                {
                    
                    if(IsServer)
                    {
                        NetworkObject.Despawn();
                        Debug.LogWarning($"[Building-DIAG] {name} se nepodařilo zaregistrovat v BuildingInteractoru.");
                        // pokud se nepodařilo zaregistrovat, tak se budova zničí (despawnne) a hráč dostane zpět corium.
                        // příště by se to mělo kontrolovat ještě před spawnem, aby se to nestalo.
                    }
                        
                }
            }
                
            else
                Debug.LogWarning($"[Building-DIAG] {name} nenašel BuildingInteractor na vlastním PlayerObjectu.");
        }

        // Inicializace IsConstructionComplete podle StoredCorium.
        if(IsServer)
        {
            ReceiveCorium(0);
            Health.Value = IsConstructionComplete.Value ? MaxHealth : 1;
        }

        UpdateBuildingObstacle();
        
        
        Debug.Log(
            $"[Building] {Type} spawned for client {OwnerClientId}. " +
            $"IsOperational={IsOperational}, " +
            $"IsConstructionComplete={IsConstructionComplete.Value}"
        );

        if(GetComponent<BuildingSpawner>() != null)
        {
            statusBar = GetComponent<BuildingSpawner>().troopLoading;
        }
        // Budovy bez spawneru mohou mít StatusBar jen kvůli ikoně elektřiny
        if (statusBar == null)
            statusBar = GetComponent<StatusBar>();
        UpdateStatusBarVisibility();

        NoEnergy.OnValueChanged += OnNoEnergyChanged;
        IsConnected.OnValueChanged += OnIsConnectedChanged;
        UpdateNoEnergyIcon();
    }

    public override void OnNetworkDespawn()
    {
        AllBuildings.Remove(this);
        isVisible.OnValueChanged -= OnIsVisibleChanged;
        RevealsFog.OnValueChanged -= OnRevealsFogChanged;
        IsConstructionComplete.OnValueChanged -= OnConstructionCompleteChanged;
        NoEnergy.OnValueChanged -= OnNoEnergyChanged;
        IsConnected.OnValueChanged -= OnIsConnectedChanged;
        onDestroy();
        IsOperational = false;
        // OnNetworkDespawn can run as part of disconnect cleanup, after the
        // owning client has already been removed from ConnectedClients.
        NetworkManager networkManager = NetworkManager.Singleton;
        if ((IsOwner || IsServer) && !IsAi && networkManager != null &&
            networkManager.ConnectedClients.TryGetValue(OwnerClientId, out var ownerClient) &&
            ownerClient.PlayerObject != null)
        {
            BuildingInteractor interactor = ownerClient.PlayerObject.GetComponent<BuildingInteractor>();
            if (interactor != null)
                interactor.UnregisterBuilding(this);
            else
                Debug.LogWarning($"[Building-DIAG] {name} nenašel BuildingInteractor na vlastním PlayerObjectu.");
        }
        if (IsServer && wasDemolished)
        {
            // 0 % postavené budovy = žádný scrap (kromě coria uloženého uvnitř)
            int amount = demolishScrapAmount + GetExtraScrapAmount();
            if (amount > 0 && scrapPrefab != null)
                SpawnScrap(scrapPrefab, transform.position, transform.rotation, OwnerClientId, amount, IsAi);
        }
        else if(IsServer && wasEverBuilt)
        {
            int amount = scrapDropped + GetExtraScrapAmount();
            SpawnScrap(scrapPrefab, transform.position, transform.rotation, OwnerClientId, amount, IsAi);
        }

        // Zničený sklad už se nepočítá – hráč přijde o jeho corium i kapacitu
        if (IsServer && GetCoriumCapacity() > 0 && OwnerResources != null && OwnerResources.IsSpawned)
            OwnerResources.RecalculateCorium();
        
        base.OnNetworkDespawn();
    }
    
    /// <summary>
    /// Po dostavění se budova podívá, co má hráč vyzkoumané, a požádá
    /// TechResolver o upgrady, které platí až pro hotovou budovu (rychlost výroby).
    /// </summary>
    private void ApplyResearchAfterBuilt()
    {
        if (!IsServer || IsAi) return;

        if (!NetworkManager.Singleton.ConnectedClients.TryGetValue(OwnerClientId, out var ownerClient) ||
            ownerClient.PlayerObject == null)
            return;

        TechResolver techResolver = ownerClient.PlayerObject.GetComponent<TechResolver>();
        if (techResolver != null)
            techResolver.ApplyProductionSpeed(this);
    }

    public virtual void onDestroy()
    {
        
    }
    public virtual void OnBuilt()
    {
        UpdateBuildingObstacle();
    }

    // ============================================================
    // SKLAD CORIA (Core a Storage)
    // ============================================================

    /// <summary>
    /// Kolik coria se do budovy vejde. 0 = budova corium neskladuje.
    /// Přepisují ji jen Core a Storage.
    /// </summary>
    public virtual int GetCoriumCapacity()
    {
        return 0;
    }

    /// <summary>
    /// Kolik coria navíc se přidá do šrotu, když budova zanikne
    /// (k části ceny budovy). Storage si to přepíše na corium, které v něm leželo.
    /// </summary>
    public virtual int GetExtraScrapAmount()
    {
        return 0;
    }

    /// <summary>
    /// True, když budova umí skladovat corium (je to sklad a je dostavěná).
    /// </summary>
    public bool CanStoreCorium()
    {
        if (GetCoriumCapacity() <= 0) return false;
        if (!IsSpawned) return false;
        return IsConstructionComplete.Value;
    }

    /// <summary>
    /// Kolik coria se ještě do skladu vejde.
    /// </summary>
    public int GetFreeCoriumSpace()
    {
        return GetCoriumCapacity() - CoriumInStorage.Value;
    }

    /// <summary>
    /// Uloží corium do skladu (jen server). Vrátí, kolik se opravdu vešlo.
    /// </summary>
    public int PutCorium(int amount)
    {
        if (!IsServer || amount <= 0 || !CanStoreCorium()) return 0;

        int added = Mathf.Min(amount, GetFreeCoriumSpace());
        if (added <= 0) return 0;

        CoriumInStorage.Value += added;
        if (OwnerResources != null) OwnerResources.RecalculateCorium();
        return added;
    }

    /// <summary>
    /// Vezme corium ze skladu (jen server). Vrátí, kolik se opravdu vzalo.
    /// </summary>
    public int TakeCorium(int amount)
    {
        if (!IsServer || amount <= 0 || !CanStoreCorium()) return 0;

        int taken = Mathf.Min(amount, CoriumInStorage.Value);
        if (taken <= 0) return 0;

        CoriumInStorage.Value -= taken;
        if (OwnerResources != null) OwnerResources.RecalculateCorium();
        return taken;
    }

    private void OnConstructionCompleteChanged(bool previousValue, bool newValue)
    {
        UpdateBuildingObstacle();
        UpdateStatusBarVisibility();
    }

    private void UpdateStatusBarVisibility()
    {
        if (statusBar == null || statusBar.pivot == null)
            return;

        statusBar.pivot.gameObject.SetActive(
            IsConstructionComplete.Value && (IsMine() || isVisible.Value));
    }

    private void OnNoEnergyChanged(bool previousValue, bool newValue)
    {
        UpdateNoEnergyIcon();
    }

    private void OnIsConnectedChanged(bool previousValue, bool newValue)
    {
        UpdateNoEnergyIcon();
    }

    /// <summary>
    /// Ukáže ikonu "nemá elektřinu" nad budovou. Vidí ji jen majitel budovy –
    /// nepřítel nemá vědět, že budova nefunguje.
    /// Ikona svítí, když v síti chybí elektřina, nebo když budova (spotřebič)
    /// není do sítě vůbec připojená – pak se k ní elektřina nedostane.
    /// </summary>
    private void UpdateNoEnergyIcon()
    {
        if (statusBar == null) return;

        bool notConnected = IsEnergyConsumer && !IsConnected.Value;
        bool show = (NoEnergy.Value || notConnected) && IsMine();
        statusBar.SetNoEnergyIcon(show);
    }

    private void UpdateBuildingObstacle()
    {
        if (BuildingObstacle != null)
            BuildingObstacle.enabled = IsConstructionComplete.Value;
    }

    /// <summary>Called by the server when research grants this building an upgrade tier.</summary>
    public virtual void UpgradeBuilding(int tier)
    {
    }

    private void OnIsVisibleChanged(bool previousValue, bool newValue)
    {
        // Svoje budovy vidím vždycky
        if (IsMine()) return;
        SetVisibilityLocally(newValue);
    }

    private void OnRevealsFogChanged(bool previousValue, bool newValue)
    {
        SetFogRevealLocally(newValue);
    }

    /// <summary>
    /// Zapne/vypne objekt, který na tomto počítači odhaluje mlhu kolem budovy.
    /// </summary>
    private void SetFogRevealLocally(bool reveal)
    {
        // Cizí budovy visibilityMap nemají (smaže se při spawnu)
        if (visibilityMap == null) return;
        visibilityMap.SetActive(reveal);
    }

    /// <summary>
    /// Server: mlhu odhaluje jen dostavěná budova, která funguje (má energii a je v síti).
    /// </summary>
    private void UpdateRevealsFogServer()
    {
        bool reveal = IsConstructionComplete.Value && IsOperational;
        if (RevealsFog.Value != reveal)
            RevealsFog.Value = reveal;
    }

    private void SetVisibilityLocally(bool visible)
    {
        // Režim bez mlhy války (test, bitva v menu) – vidí se všechno
        if (Troop.RevealAll) visible = true;

        UpdateStatusBarVisibility();
        if (buildingMaterial != null && buildingMaterial.model != null)
        {
            // Výšku modelu je potřeba změřit ještě před skrytím
            buildingMaterial.InitializeModelBuildData();
            buildingMaterial.model.SetActive(visible);
        }
    }

    /// <summary>
    /// Je model budovy na TOMTO počítači vidět (není skrytý v mlze války)?
    /// </summary>
    public bool IsModelVisibleLocally()
    {
        if (buildingMaterial == null || buildingMaterial.model == null) return true;
        return buildingMaterial.model.activeSelf;
    }
    public void searchForEnergyConnections()
    {
        if (!IsServer)
            return;
        IsConnected.Value = true;
        // Zdroj musí hledat spotřebitele i v případě, že sám energii
        // nespotřebovává. Ostatní nespotřebitelské budovy (např. zdi)
        // ale nejsou součástí energetické sítě a nesmí ji přeposílat.
        if (!IsPowerSource && !IsEnergyConsumer)
            return;
        // vyhledá budovy v okolí, které nejsou připojené k síti budov a připojí je k sobě, pokud jsou v dosahu.

            // vytvoří sphere collider s lehkou pamětí, aby se našly všechny budovy v dosahu s určitým layer maskem (např. "Building").
            Collider[] hitColliders = Physics.OverlapSphere(
                transform.position,
                SightRange,
                LayerMask.GetMask("Building"),
                QueryTriggerInteraction.Ignore
            );
            // pro každou budovu, která je v dosahu a není připojená k síti budov, se zavolá metoda searchForEnergyConnections (rekurzivně).
            foreach (var hitCollider in hitColliders)
            {
                    Building building = hitCollider.GetComponentInParent<Building>();
                if (building != null && building != this &&
                    building.IsEnergyConsumer && !building.IsConnected.Value)
                {
                    building.IsConnected.Value = true;
                    building.searchForEnergyConnections();
                    // spojí visuálně kabel mezi zdrojem energie a budovou, která je v dosahu na obou klientech (server a vlastník budovy).
                    CableManager cableManager = NetworkManager.Singleton.ConnectedClients[OwnerClientId].PlayerObject.GetComponent<CableManager>();
                    if (cableManager != null)
                    {
                        cableManager.CreateCableClientRpc(
                            transform.position,
                            building.transform.position,
                            building.LacksEnergy
                        );
                    }
                    else
                    {
                        Debug.LogWarning($"[Building-DIAG] {name} nenašel CableManager na vlastním PlayerObjectu.");
                    }
                }
            }
        
    }

    /// <summary>
    /// Serverová logika budovy.
    /// </summary>
    public virtual void UpdateBuilding()
    {
    }

    private float operationTimer = 0f;

    private const float OperationInterval = 1f;

    private void Update()
    {
        if (!IsServer)
            return;

        UpdateVisibilityServer();
        UpdateRevealsFogServer();

        if (!IsConstructionComplete.Value)
        {
            IsOperational = false;
            OnElectricityAvailabilityChanged(false);
            return;
        }

        // AI budova neplatí provoz ani nepotřebuje energetickou síť – funguje pořád
        if (IsAi)
        {
            IsOperational = true;
            UpdateBuilding();
            return;
        }

        if (IsEnergyConsumer == true && IsConnected.Value == false)
        {
            // budoucí vylepšení: animace, že budova je odpojená od sítě a nefunguje, dokud se znovu nepřipojí k síti budov.
            IsOperational = false;
            OnElectricityAvailabilityChanged(false);
            return;
        }
        // ------------------------------------------------------------
        // KONTROLA SPOTŘEBY - 1x ZA SEKUNDU
        // ------------------------------------------------------------

        operationTimer += Time.deltaTime;

        if (operationTimer >= OperationInterval)
        {
            operationTimer -= OperationInterval;

            UpdateOperation();
        }

        // ------------------------------------------------------------
        // LOGIKA BUDOVY - KAŽDÝ FRAME
        // ------------------------------------------------------------

        if (IsOperational)
        {
            UpdateBuilding();
        }
    }

    /// <summary>
    /// Server: jednou za chvíli zjistí, jestli budovu vidí některý nepřítel.
    /// Jakmile ji nepřítel jednou objeví, zůstane mu vidět napořád.
    /// </summary>
    private void UpdateVisibilityServer()
    {
        // Už objevená budova se znovu neschovává
        if (isVisible.Value)
            return;

        if (Time.time < nextVisibilityScanTime)
            return;
        nextVisibilityScanTime = Time.time + visibilityScanInterval;

        if (IsSeenByEnemyServer())
            isVisible.Value = true;
    }

    /// <summary>
    /// Vidí tuhle budovu některá nepřátelská jednotka nebo budova?
    /// Počítá se s dohledem (SightRange) toho, kdo se dívá.
    /// </summary>
    private bool IsSeenByEnemyServer()
    {
        foreach (Troop troop in Troop.AllTroops)
        {
            if (troop == null || troop.TeamId.Value == TeamId) continue;
            if (troop.CanSeePosition(transform.position)) return true;
        }

        foreach (Building building in AllBuildings)
        {
            if (building == null || building.TeamId == TeamId) continue;
            if (building.CanSeePosition(transform.position)) return true;
        }

        return false;
    }

    /// <summary>
    /// Vidí tahle budova na dané místo? Jen dostavěná a funkční budova má dohled.
    /// </summary>
    public bool CanSeePosition(Vector3 position)
    {
        if (!IsOperational || !IsConstructionComplete.Value || SightRange <= 0f) return false;
        return Vector3.Distance(transform.position, position) <= SightRange;
    }

    private void UpdateOperation()
    {
        if (!IsServer)
            return;

        if (!IsConstructionComplete.Value)
        {
            IsOperational = false;
            OnElectricityAvailabilityChanged(false);
            return;
        }

        if (OwnerResources == null)
        {
            IsOperational = false;
            OnElectricityAvailabilityChanged(false);
            return;
        }

        // ------------------------------------------------------------
        // URČENÍ SKUTEČNÉ SPOTŘEBY
        // ------------------------------------------------------------

        int actualCoriumConsumption = CoriumConsumption;
        int actualEnergyConsumption = EnergyConsumption;

        // ------------------------------------------------------------
        // CORIUM
        //
        // Pokud budova vyrábí Corium a produkce by dosáhla/překročila
        // maximální kapacitu, nemusí platit CoriumConsumption.
        // ------------------------------------------------------------

        if (CoriumProduction > 0)
        {
            int missingCorium = OwnerResources.MaxCorium.Value - OwnerResources.Corium.Value;

            if (missingCorium <= 0)
            {
                actualEnergyConsumption = 0;
                actualCoriumConsumption = 0;
            }
        }

        // ------------------------------------------------------------
        // ENERGIE
        //
        // Pokud budova vyrábí Energii a produkce by dosáhla/překročila
        // maximální kapacitu, nemusí platit EnergyConsumption.
        // ------------------------------------------------------------

        if (EnergyProduction > 0)
        {
            int missingEnergy = OwnerResources.MaxEnergy.Value - OwnerResources.Energy.Value;

            if (missingEnergy <= 0)
            {
                actualEnergyConsumption = 0;
                actualCoriumConsumption = 0;
            }
        }

        // ------------------------------------------------------------
        // ZAPLACENÍ PROVOZU
        // ------------------------------------------------------------

        SetEnergyShortage(OwnerResources.Energy.Value < actualEnergyConsumption);
        OnElectricityAvailabilityChanged(!LacksEnergy);

        if (!OwnerResources.TrySpend(
            actualCoriumConsumption,
            actualEnergyConsumption,
            transform.position))
        {
            IsOperational = false;

            Debug.Log(
                $"[Building] {Type} ({name}) hráč {OwnerClientId} " +
                $"nemá dostatek coria/energie. Budova je OFFLINE."
            );

            return;
        }

        // ------------------------------------------------------------
        // BUDOVA JE ONLINE
        // ------------------------------------------------------------

        IsOperational = true;

        // Produkce proběhne až po úspěšném zaplacení provozu.
        OwnerResources.Add(
            CoriumProduction,
            EnergyProduction,
            transform.position
        );
        /*
        Debug.Log(
            $"[Building] {Type} ({name}) hráč {OwnerClientId} " +
            $"zaplatil provoz: Corium={actualCoriumConsumption}, " +
            $"Energy={actualEnergyConsumption}. " +
            $"Produkce: Corium={CoriumProduction}, " +
            $"Energy={EnergyProduction}. " +
            $"Budova je ONLINE."
        );*/

        UpdateProduction();
    }

    private void SetEnergyShortage(bool lacksEnergy)
    {
        if (LacksEnergy == lacksEnergy)
            return;

        LacksEnergy = lacksEnergy;
        NoEnergy.Value = lacksEnergy;
        EnergyShortageChanged?.Invoke(this, lacksEnergy);

        // Jeden společný klíč – při výpadku sítě nepřijde upozornění za každou budovu
        if (lacksEnergy)
            NotifyOwner(NotificationType.Danger, "Došla elektřina", $"{Type} nemá dost elektřiny a nefunguje.", "energy_shortage", 30f);
    }

    // ============================================================
    // UPOZORNĚNÍ V HUD
    // ============================================================

    // Kdy smí budova znovu ohlásit, že je pod útokem (jen server)
    private float nextAttackNotifyTime;
    private const float AttackNotifyCooldown = 20f;

    /// <summary>
    /// Server: pošle upozornění majiteli budovy. Kliknutí přesune kameru k budově.
    /// AI budovy nemají OwnerResources, takže se jim nic neposílá.
    /// </summary>
    private void NotifyOwner(NotificationType type, string title, string message, string key, float cooldown)
    {
        if (!IsServer || OwnerResources == null) return;

        HudNotification notification = HudNotifications.Create(type, title, message);
        notification.Action = NotificationAction.FocusPosition;
        notification.Position = transform.position;
        notification.Key = key;
        notification.Cooldown = cooldown;
        OwnerResources.SendNotification(notification);
    }

    private void NotifyUnderAttack()
    {
        if (Time.time < nextAttackNotifyTime) return;
        nextAttackNotifyTime = Time.time + AttackNotifyCooldown;

        NotifyOwner(NotificationType.Danger, "Varování", $"Budova {Type} je pod útokem!", "building_attack", 15f);
    }

    /// <summary>Server-side hook for buildings that need to react to available power.</summary>
    protected virtual void OnElectricityAvailabilityChanged(bool hasEnoughEnergy)
    {
    }

    // Zavolá se, když se úspěšně zaplatí provoz budovy
    // a je online, aby se mohlo dělat něco navíc
    // (např. těžit corium, vyrábět energii, atd.).
    public virtual void UpdateProduction()
    {
    }

    public virtual void TakeDamage(int damage)
    {
        if (!IsServer || IsDestroyed)
            return;

        if (Health.Value - damage <= 0)
        {
            // DŮLEŽITÉ:
            // Budova se označí jako mrtvá JEŠTĚ PŘED DestroyBuilding().
            // Díky tomu domino exploze nemůže tuto budovu znovu poškodit
            // a spustit její DestroyBuilding().
            Health.Value = 0;
            IsDestroyed = true;

            NotifyOwner(NotificationType.Danger, "Budova zničena", $"{Type} byla zničena.", "", 0f);
            DestroyBuilding();
        }
        else
        {
            Health.Value -= damage;
            NotifyUnderAttack();
        }
    }

    // ============================================================
    // ZBOURÁNÍ BUDOVY HRÁČEM
    // ============================================================

    /// <summary>
    /// Kolik procent budovy je postavené (0–100). Hotová budova má vždy 100.
    /// </summary>
    public int GetBuildPercent()
    {
        if (IsConstructionComplete.Value) return 100;
        if (RequiredCorium <= 0) return 100;

        int percent = StoredCorium.Value * 100 / RequiredCorium;
        if (percent > 100) percent = 100;
        return percent;
    }

    /// <summary>
    /// Smí hráč tuhle budovu zbourat? Jen svoji a ne Core (bez Core by hráč prohrál).
    /// </summary>
    public bool CanBeDemolished()
    {
        if (!IsSpawned) return false;
        if (Type == BuildingType.Core) return false;
        return IsMine();
    }

    /// <summary>
    /// Klient žádá o zbourání budovy. Server zkontroluje, že budova patří tomu, kdo žádá.
    /// </summary>
    [ServerRpc(RequireOwnership = false)]
    public void RequestDemolishServerRpc(ServerRpcParams rpcParams = default)
    {
        ulong senderId = rpcParams.Receive.SenderClientId;
        if (IsAi || senderId != OwnerClientId)
        {
            Debug.LogWarning($"[Building] Klient {senderId} nesmí zbourat cizí budovu {Type}.");
            return;
        }

        if (Type == BuildingType.Core) return;

        Demolish();
    }

    /// <summary>
    /// Zbourá budovu. Scrap = scrapDropped × procenta stavby (0 % = žádný scrap).
    /// Volá jen server.
    /// </summary>
    public void Demolish()
    {
        if (!IsServer || IsDestroyed) return;
        if (!NetworkObject.IsSpawned) return;

        int percent = GetBuildPercent();
        demolishScrapAmount = scrapDropped * percent / 100;
        wasDemolished = true;

        // Stejně jako u zničení – ať ji nic dalšího už nepoškodí
        IsDestroyed = true;
        Health.Value = 0;

        Debug.Log($"[Building] {Type} zbourána hráčem ({percent} % postavená, scrap {demolishScrapAmount}).");
        NetworkObject.Despawn();
    }

    protected virtual void DestroyBuilding()
    {
        if (!IsServer)
            return;

        if (!NetworkObject.IsSpawned)
            return;

        NetworkObject.Despawn();
    }

    // ============================================================
    // SDÍLENÁ SERVEROVÁ LOGIKA UMÍSTĚNÍ / SPAWNU BUDOVY
    // ============================================================

    public static bool TryValidatePosition(
        Vector3 desiredPosition,
        float checkRadius,
        LayerMask groundLayerMask,
        LayerMask obstacleLayerMask,
        float raycastStartHeight,
        float raycastMaxDistance,
        out Vector3 groundedPosition,
        out string failReason)
    {
        groundedPosition = desiredPosition;
        failReason = null;

        Vector3 rayOrigin = new Vector3(
            desiredPosition.x,
            desiredPosition.y + raycastStartHeight,
            desiredPosition.z
        );

        if (!Physics.Raycast(
            rayOrigin,
            Vector3.down,
            out RaycastHit hit,
            raycastMaxDistance,
            groundLayerMask,
            QueryTriggerInteraction.Ignore))
        {
            failReason = "Pod bodem není terén";
            return false;
        }

        groundedPosition = hit.point;

        if (Physics.CheckSphere(
            groundedPosition + Vector3.up * 0.5f,
            checkRadius,
            obstacleLayerMask,
            QueryTriggerInteraction.Ignore))
        {
            failReason = "Pozice je obsazená";
            return false;
        }

        return true;
    }

    public static bool ValidateCoreConstraints(
        BuildingType type,
        Vector3 playerSpawnPosition,
        Vector3 targetPosition,
        float maxCoreDistanceFromSpawn,
        PlayerResources ownerResources,
        out string failReason)
    {
        failReason = null;

        if (type != BuildingType.Core)
            return true;

        float distance =
            Vector3.Distance(playerSpawnPosition, targetPosition);

        if (distance > maxCoreDistanceFromSpawn)
        {
            failReason = "Core je příliš daleko od spawnu";
            return false;
        }

        if (ownerResources != null &&
            ownerResources.Cores.Value >= 1)
        {
            failReason = "Máš už postavené jádro";
            return false;
        }

        return true;
    }

    public static GameObject SpawnAndAssignOwnership(
        GameObject prefab,
        Vector3 groundedPosition,
        Quaternion rotation,
        ulong ownerClientId)
    {
        GameObject instance =
            Instantiate(prefab, groundedPosition, rotation);

        float baseOffset = ComputeGroundOffset(instance);

        if (baseOffset != 0f)
        {
            Vector3 pos = instance.transform.position;
            pos.y = groundedPosition.y + baseOffset;
            instance.transform.position = pos;
        }

        NetworkObject netObj =
            instance.GetComponent<NetworkObject>();

        if (netObj == null)
        {
            Debug.LogError(
                $"[Building] Prefab '{prefab.name}' " +
                $"nemá komponentu NetworkObject!"
            );

            Destroy(instance);
            return null;
        }

        netObj.SpawnWithOwnership(ownerClientId);

        return instance;
    }

public static GameObject SpawnScrap(
    GameObject prefab,
    Vector3 groundedPosition,
    Quaternion rotation,
    ulong ownerClientId,
    int scrapAmount,
    bool fromAi)
{
    GameObject instance;

    Scrap prefabScrap = prefab.GetComponent<Scrap>();
    if (prefabScrap != null && prefabScrap.HasBrokenModel())
    {
        // Rozbitý model musí začít přesně tam, kde stál původní model.
        // Na zem si šrot posune sám (Scrap.MoveRootToGround).
        instance = Instantiate(prefab, groundedPosition, rotation);
    }
    else
    {
        instance = SpawnScrapOnGround(prefab, groundedPosition, rotation);
    }


        NetworkObject netObj =
            instance.GetComponent<NetworkObject>();

        if (netObj == null)
        {
            Debug.LogError(
                $"[Building] Prefab '{prefab.name}' " +
                $"nemá komponentu NetworkObject!"
            );

            Destroy(instance);
            return null;
        }

        Scrap scrapSkript = instance.GetComponent<Scrap>();

        if(scrapSkript == null)
        {
            Debug.Log("Nenašel jsem žádný scrap skript, nemůže se spawnout");
        }
        

        netObj.SpawnWithOwnership(ownerClientId);

        scrapSkript.setCoriumAmount(scrapAmount);
        scrapSkript.SetFromAi(fromAi);

        return instance;
    }

    /// <summary>
    /// Obyčejný šrot (bez rozbitého modelu) postaví na zem pod místem zničení.
    /// </summary>
    private static GameObject SpawnScrapOnGround(GameObject prefab, Vector3 position, Quaternion rotation)
    {
        // najdeme zemi pod místem, kde se objekt zničil
        Vector3 groundPosition = position;

        if (Physics.Raycast(
            position + Vector3.up * 5f,
            Vector3.down,
            out RaycastHit groundHit,
            200f,
            LayerMask.GetMask("Ground")))
        {
            groundPosition = groundHit.point;
        }

        GameObject instance = Instantiate(prefab, groundPosition, rotation);

        float baseOffset = ComputeGroundOffset(instance);

        if (baseOffset != 0f)
        {
            Vector3 pos = instance.transform.position;
            pos.y = groundPosition.y + baseOffset;
            instance.transform.position = pos;
        }

        return instance;
    }

    public static float ComputeGroundOffset(GameObject instance)
    {
        Collider[] colliders =
            instance.GetComponentsInChildren<Collider>();

        if (colliders.Length == 0)
            return 0f;

        Bounds combined = colliders[0].bounds;

        for (int i = 1; i < colliders.Length; i++)
        {
            combined.Encapsulate(colliders[i].bounds);
        }

        return instance.transform.position.y - combined.min.y;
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
