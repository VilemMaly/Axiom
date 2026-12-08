using System.Collections.Generic;
using System.Linq;
using System;
using Unity.Netcode;
using Unity.VisualScripting;
using UnityEngine;

public class Cargo : Troop
{
    [System.Serializable]
    public struct PendingBuildRequest
    {
        public int BuildingIndex;
        public Vector3 Position;
        public int Rotation;

        public PendingBuildRequest(int buildingIndex, Vector3 position, int rotation)
        {
            BuildingIndex = buildingIndex;
            Position = position;
            Rotation = rotation;
        }
    }

    private PlayerResources playerResources;
    public event System.Action<Cargo, int, Vector3, int, int> NearBuilding;
    private Building currentBuildTarget;
    private float nextBuildSendTime;
    [SerializeField] private bool GoingToBuilding;
    [SerializeField] private Vector3 BuildingPosition;
    private int BuildingIndex;
    private int BuildingRotation;
    [SerializeField] private List<PendingBuildRequest> pendingBuildQueue = new();
    [Header("Otáčení věže")]
    [Tooltip("Věž se otáčí pouze na klientovi, který vlastní toto Cargo.")]
    [SerializeField] private Transform turretTransform;
    [SerializeField, Min(0f)] private float turretTurnSpeed = 360f;
    public NetworkVariable<Troop.State> status = new(writePerm: NetworkVariableWritePermission.Server);
    private NetworkVariable<Vector3> turretTargetPosition =
        new(writePerm: NetworkVariableWritePermission.Server);
    public bool HasPendingBuildOrders => GoingToBuilding || pendingBuildQueue.Count > 0;
    public NetworkVariable<bool> IsBuilding = new(writePerm: NetworkVariableWritePermission.Server);
    public NetworkVariable<bool> IsRepairing = new(writePerm: NetworkVariableWritePermission.Server);

    [Header("Detekce resources")]
    [SerializeField] private LayerMask ResourceLayerMask;
    [SerializeField] private float resourceDetectionInterval = 0.5f;

    private readonly List<Resource> resourcesInRange = new();
    private readonly Collider[] resourceResults = new Collider[32];
    private float nextResourceScan;

    public IReadOnlyList<Resource> ResourcesInRange => resourcesInRange;

    private Resource currentTarget;
    private float nextHarvestTick;

    [Header("Efekty těžby a předání coria")]
    [Tooltip("ParticleSystem připojený v editoru; při spuštění se odpojí od Cargo.")]
    [SerializeField] private ParticleSystem transferParticle;
    [Tooltip("Pozice a směr, odkud efekt vyletí.")]
    [SerializeField] private Transform transferOrigin;
    [SerializeField] private AudioClip transferSound;
    [Tooltip("AudioSource pro prostorové přehrání zvuku.")]
    [SerializeField] private AudioSource transferAudioSource;
    private Transform transferParticleOriginalParent;

    [Header("Laserový paprsek")]
    [Tooltip("Prefab stálého paprsku (CargoLaser), který svítí k věci, kterou Cargo těží, staví nebo do které vykládá.")]
    [SerializeField] private CargoLaser laserPrefab;
    [Tooltip("Jak dlouho paprsek svítí po posledním předání coria. Předání je jednou za sekundu, " +
             "takže hodnota přes 1 s znamená, že paprsek při práci svítí bez přerušení.")]
    [SerializeField] private float laserHoldTime = 1.3f;
    private CargoLaser laser;
    // Kdy a kam naposledy proběhlo předání coria (zjištěno z PlayTransferEffectClientRpc)
    private float lastTransferTime = -100f;
    private Vector3 laserTarget;

    public NetworkVariable<bool> IsHarvesting = new(writePerm: NetworkVariableWritePermission.Server);

    public NetworkVariable<bool> IsDepositing = new(writePerm: NetworkVariableWritePermission.Server);
    private float nextDepositTick;

    /// <summary>Kolik coria už tahle jednotka nasbírala a veze v sobě.</summary>
    public NetworkVariable<int> CoriumCargo = new(writePerm: NetworkVariableWritePermission.Server);

    [Header("Pohyb")]
    [Tooltip("Cargo se nevyhýbá ostatním jednotkám a projede skrz ně. " +
             "Jinak se víc Carg při sběru zaseklo, když jela proti sobě.")]
    [SerializeField] private bool ignoreOtherUnits = true;

    public override void OnSpawned()
    {
        // Bez vyhýbání se Carga navzájem nezablokují (nastavuje se všude, ať pohyb sedí i u klienta)
        // (Agent v Troop se nastavuje až po OnSpawned, proto GetComponent)
        UnityEngine.AI.NavMeshAgent navAgent = GetComponent<UnityEngine.AI.NavMeshAgent>();
        if (ignoreOtherUnits && navAgent != null)
            navAgent.obstacleAvoidanceType = UnityEngine.AI.ObstacleAvoidanceType.NoObstacleAvoidance;

        if (transferParticle != null)
        {
            transferParticle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            transferParticleOriginalParent = transferParticle.transform.parent;
            if (transferParticle.transform != transform && transferParticle.transform.IsChildOf(transform))
                transferParticle.transform.SetParent(null, true);
        }
        if (laserPrefab != null)
            laser = Instantiate(laserPrefab, transform);
        if (IsServer)
            playerResources = NetworkManager.Singleton.ConnectedClients[OwnerClientId]
                .PlayerObject.GetComponent<PlayerResources>();
    }

    public override void OnNetworkDespawn()
    {
        base.OnNetworkDespawn();
        if (transferParticle == null)
            return;

        transferParticle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        if (transferParticleOriginalParent != null)
            transferParticle.transform.SetParent(transferParticleOriginalParent, true);
    }

    public bool IsCargoFull => CoriumCargo.Value >= MaxCargo;
    public bool HasCargo => CoriumCargo.Value > 0;


    public override void UpdateTroop()
    {
        UpdateTurretAim();
    }

    private void LateUpdate()
    {
        UpdateLaser();
    }

    /// <summary>
    /// Paprsek svítí, dokud Cargo pracuje (předalo corium v posledních laserHoldTime sekundách)
    /// a nejede. Řídí se zprávami ze serveru, takže ho všichni hráči vidí stejně.
    /// </summary>
    private void UpdateLaser()
    {
        if (laser == null) return;

        bool working = Time.time - lastTransferTime < laserHoldTime;
        bool moving = status.Value == Troop.State.moving;
        if (!working || moving || !IsModelVisibleLocally())
        {
            laser.Hide();
            return;
        }

        Vector3 origin = transform.position;
        if (transferOrigin != null) origin = transferOrigin.position;
        laser.Show(origin, laserTarget);
    }

    private void UpdateTurretAim()
    {
        if (!IsOwner || turretTransform == null || status.Value == Troop.State.moving)
            return;

        Vector3 direction = turretTargetPosition.Value - turretTransform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f)
            return;

        Quaternion desiredRotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
        turretTransform.rotation = Quaternion.RotateTowards(
            turretTransform.rotation,
            desiredRotation,
            turretTurnSpeed * Time.deltaTime);
    }

    public void Harvest(IHarvestable harvestable)
    {
        if (!IsServer || harvestable == null) return;
        turretTargetPosition.Value = harvestable.HarvestTransform.position;
        status.Value = Troop.State.harvesting;
        if (Time.time < nextHarvestTick) return;
        nextHarvestTick = Time.time + 1f;
        harvestable.DepleteResource(this, HarvestCoriumPerSecond);
        PlayTransferEffect(harvestable.HarvestTransform.position);
    }

    /// <summary>
    /// Vyloží corium do budovy: rozestavěné budově ho dá na stavbu,
    /// skladu (Core, Storage) ho uloží. Jednou za sekundu.
    /// </summary>
    public void Deposit(Building building)
    {
        if (!IsServer || building == null) return;
        turretTargetPosition.Value = building.transform.position;
        status.Value = Troop.State.depositing;

        if (Time.time < nextDepositTick) return;
        nextDepositTick = Time.time + 1f;

        int amount = Mathf.Min(DepositCoriumPerSecond, CoriumCargo.Value);
        if (amount <= 0) return;

        if (building.MissingCorium > 0)
        {
            // Rozestavěná budova – corium jde na stavbu
            amount = Mathf.Min(amount, building.MissingCorium);
            building.ReceiveCorium(amount);
            CoriumCargo.Value -= amount;
            PlayTransferEffect(building.transform.position);
        }
        else if (building.CanStoreCorium())
        {
            // Sklad – uloží se jen tolik, kolik se vejde
            int stored = building.PutCorium(amount);
            if (stored <= 0) return;

            CoriumCargo.Value -= stored;
            PlayTransferEffect(building.transform.position);
        }
    }

    /// <summary>
    /// Naloží corium ze skladu (Core, Storage), aby ho mohlo odvézt na stavbu.
    /// Jednou za sekundu.
    /// </summary>
    public void Withdraw(Building building)
    {
        if (!IsServer || building == null) return;
        turretTargetPosition.Value = building.transform.position;
        status.Value = Troop.State.depositing;

        if (Time.time < nextDepositTick) return;
        nextDepositTick = Time.time + 1f;

        int amount = Mathf.Min(DepositCoriumPerSecond, MaxCargo - CoriumCargo.Value);
        if (amount <= 0) return;

        int taken = building.TakeCorium(amount);
        if (taken <= 0) return;

        CoriumCargo.Value += taken;
        PlayTransferEffect(building.transform.position);
    }

    public override void MoveTo(Vector3 destination)
    {
        if (IsServer)
            status.Value = Troop.State.moving;
        base.MoveTo(destination);
    }

    /// <summary>
    /// Server sem připíše vytěžené corium. Volá se výhradně z Resource
    /// (konkrétně z Corium.DepleteResource) poté, co si ověří vlastnictví.
    /// </summary>
    public void AddToCargo(int amount)
    {
        if (!IsServer || amount <= 0)
            return;

        int added = Mathf.Min(amount, MaxCargo - CoriumCargo.Value);
        if (added <= 0)
            return;
        CoriumCargo.Value += added;
        if (currentTarget != null)
            PlayTransferEffect(currentTarget.transform.position);
    }

    private void PlayTransferEffect(Vector3 destination)
    {
        if (!IsServer)
            return;
        Vector3 origin = transferOrigin != null ? transferOrigin.position : transform.position;
        PlayTransferEffectClientRpc(origin, destination);
    }

    [ClientRpc]
    private void PlayTransferEffectClientRpc(Vector3 origin, Vector3 destination)
    {
        if(!IsOwner && !isVisible.Value)
        {
            return;
        }

        // Paprsek bude svítit k tomuto cíli (viz UpdateLaser)
        lastTransferTime = Time.time;
        laserTarget = destination;

        // Starý efekt výstřelu (transferParticle) se už nepřehrává, nahradil ho laser

        if (transferAudioSource != null && transferSound != null)
            transferAudioSource.PlayOneShot(transferSound);
    }

    [ServerRpc]
    private void RequestHarvestTargetServerRpc(NetworkObjectReference resourceReference, ServerRpcParams rpcParams = default)
    {
        // bezpečnost - pouze vlastník jednotky může dávat příkazy
        if (rpcParams.Receive.SenderClientId != OwnerClientId)
        {
            Debug.LogWarning($"[Cargo-DIAG] Těžba odmítnuta: RPC poslal cizí klient {rpcParams.Receive.SenderClientId}, vlastník Cargo={OwnerClientId}.", this);
            return;
        }

        if (!resourceReference.TryGet(out NetworkObject netObj))
        {
            Debug.LogWarning("[Cargo-DIAG] Těžba odmítnuta: reference na resource je neplatná.", this);
            return;
        }

        if (!netObj.TryGetComponent(out Resource resource))
        {
            Debug.LogWarning($"[Cargo-DIAG] Těžba odmítnuta: objekt {netObj.name} nemá komponentu Resource.", this);
            return;
        }

        // serverová kontrola: resource musí být skutečně v dosahu Cargou
        if (!resourcesInRange.Contains(resource))
        {
            Debug.LogWarning($"[Cargo-DIAG] Těžba odmítnuta: resource {resource.name} není v evidovaném dosahu Cargo.", this);
            return;
        }

        if (!IsNearEnough(resource.GameObject().transform.position, this))
        {
            Debug.LogWarning($"[Cargo-DIAG] Těžba odmítnuta: resource {resource.name} je příliš daleko.", this);
            return;
        }

        if (resource.Depleted)
        {
            Debug.LogWarning($"[Cargo-DIAG] Těžba odmítnuta: resource {resource.name} je vytěžený.", this);
            return;
        }

        currentTarget = resource;
        turretTargetPosition.Value = resource.transform.position;
        status.Value = Troop.State.harvesting;
        IsHarvesting.Value = true;
        nextHarvestTick = Time.time;
    }
}
