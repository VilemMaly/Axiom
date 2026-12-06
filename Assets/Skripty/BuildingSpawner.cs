using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public class BuildingSpawner : NetworkBehaviour
{
    public int coriumPerSecond = 1;
    public StatusBar troopLoading;

    [Header("Efekty při dokončení jednotky")]
    [SerializeField] private AudioSource completionAudioSource;
    [SerializeField] private AudioClip completionSound;
    [SerializeField] private Animator completionAnimator;

    [Header("Efekty při začátku výroby")]
    [SerializeField] private AudioSource startAudioSource;
    [SerializeField] private AudioClip startSound;

    private static readonly int IsFinishedTrigger = Animator.StringToHash("isFinished");
    private static readonly int IsStartingTrigger = Animator.StringToHash("isStarting");

    [Header("Povolené typy jednotek")]
    [SerializeField] private List<TroopType> allowedTroopTypes = new List<TroopType>();

    /// <summary>Raised once for each unit completed by this building.</summary>
    public event Action<int, Building, int, int> loadingFinished;

    private struct QueuedTroop { public int Index; public int GroupId; public int SpriteIndex; public QueuedTroop(int index, int groupId, int spriteIndex) { Index = index; GroupId = groupId; SpriteIndex = spriteIndex; } }
    private readonly Queue<QueuedTroop> troopQueue = new Queue<QueuedTroop>();
    private readonly Dictionary<int, Troop> troopDefinitions = new Dictionary<int, Troop>();
    [SerializeField] public Transform spawnPoint;
    [SerializeField] public Transform rallyPoint;
    private float time;
    private int troopCost;
    private int troopCostMax;
    private PlayerResources resources;
    private Building currentBuilding;

    // Stav výroby pro inspektor. Fronta je jen na serveru, proto ho posíláme přes NetworkVariable.
    // ProducingTroopType = (int)TroopType, která se právě vyrábí, -1 = nic se nevyrábí.
    public NetworkVariable<int> ProducingTroopType = new(-1, writePerm: NetworkVariableWritePermission.Server);
    // Kolik coria ještě chybí do dokončení jednotky a kolik stojí celá
    public NetworkVariable<int> ProductionRemaining = new(writePerm: NetworkVariableWritePermission.Server);
    public NetworkVariable<int> ProductionTotal = new(writePerm: NetworkVariableWritePermission.Server);
    // Kolik jednotek je ve frontě (včetně té, která se právě vyrábí)
    public NetworkVariable<int> QueueCount = new(writePerm: NetworkVariableWritePermission.Server);
    // Rychlost výroby (Coria/s) – mění ji výzkum, proto ji posíláme taky
    public NetworkVariable<int> ProductionSpeed = new(writePerm: NetworkVariableWritePermission.Server);

    public bool HasQueuedTroops => troopQueue.Count > 0;

    public bool CanSpawn(TroopType troopType) => allowedTroopTypes.Contains(troopType);

    public int CountQueuedTroopsOfType(TroopType troopType)
    {
        int count = 0;
        foreach (QueuedTroop queued in troopQueue)
        {
            if (troopDefinitions.TryGetValue(queued.Index, out Troop troop) &&
                troop != null && troop.Type == troopType)
            {
                count++;
            }
        }

        return count;
    }

    public int CountQueuedTroopsForGroup(int groupId)
    {
        int count = 0;
        foreach (QueuedTroop queued in troopQueue) if (queued.GroupId == groupId) count++;
        return count;
    }

    public int CountQueuedTroopsForSlot(int groupId, int spriteIndex)
    {
        int count = 0;
        foreach (QueuedTroop queued in troopQueue)
            if (queued.GroupId == groupId && queued.SpriteIndex == spriteIndex) count++;
        return count;
    }

    public override void OnNetworkSpawn()
    {
        currentBuilding = GetComponent<Building>();

        if (IsServer && NetworkManager.Singleton.ConnectedClients.TryGetValue(OwnerClientId, out var ownerClient) &&
            ownerClient.PlayerObject != null)
        {
            resources = ownerClient.PlayerObject.GetComponent<PlayerResources>();
        }
    }

    public override void OnNetworkDespawn()
    {
        loadingFinished = null;
        troopQueue.Clear();
        troopDefinitions.Clear();
        base.OnNetworkDespawn();
    }

    private void Update()
    {
        if (!IsServer || troopQueue.Count == 0 || currentBuilding == null || !currentBuilding.IsOperational)
            return;

        if (troopCost <= 0)
        {
            CompleteCurrentTroop();
            return;
        }

        time += Time.deltaTime;
        if (time < 1f)
            return;

        time -= 1f;
        if (resources == null)
            return;

        // Továrna si vezme jen tolik, kolik hráč zrovna má. Jinak by se po
        // upgradu rychlosti (např. 100 Coria/s) výroba úplně zastavila,
        // když by hráč měl méně Coria než coriumPerSecond.
        int amountToSpend = Mathf.Min(coriumPerSecond, troopCost);
        if (amountToSpend > resources.Corium.Value)
            amountToSpend = resources.Corium.Value;

        if (amountToSpend <= 0 || !resources.TrySpend(amountToSpend, 0, transform.position))
            return;

        troopCost -= amountToSpend;
        UpdateLoadingStatus();

        if (troopCost <= 0)
            CompleteCurrentTroop();
    }

    /// <summary>Adds an indexed troop request to this building's production queue.</summary>
    public bool EnqueueTroop(int troopIndex, Troop troop, int groupId, int spriteIndex)
    {
        if (!IsServer || troopIndex < 0 || troop == null || !CanSpawn(troop.Type) || coriumPerSecond <= 0 || troop.Cost < 0)
            return false;

        troopDefinitions[troopIndex] = troop;
        troopQueue.Enqueue(new QueuedTroop(troopIndex, groupId, spriteIndex));

        if (troopQueue.Count == 1)
            BeginCurrentTroop();
        else
            UpdateProductionState();

        return true;
    }

    private void BeginCurrentTroop()
    {
        if (troopQueue.Count == 0)
            return;

        int troopIndex = troopQueue.Peek().Index;
        if (!troopDefinitions.TryGetValue(troopIndex, out Troop troop) || troop == null)
        {
            Debug.LogError($"[BuildingSpawner] Chybí definice jednotky pro index {troopIndex}.", this);
            troopQueue.Dequeue();
            if (troopQueue.Count > 0)
                BeginCurrentTroop();
            else
                ClearQueue();
            return;
        }

        troopCost = troop.Cost;
        troopCostMax = troop.Cost;
        time = 0f;
        Debug.Log($"[BuildingSpawner] {currentBuilding.Type} začíná vyrábět {troop.Type} (cena {troop.Cost}) rychlostí {coriumPerSecond} Coria/s.", this);
        UpdateLoadingStatus();
        PlayStartEffectsClientRpc();
    }

    private void CompleteCurrentTroop()
    {
        if (troopQueue.Count == 0)
            return;

        QueuedTroop completed = troopQueue.Dequeue();
        int completedTroopIndex = completed.Index;
        bool hasNextTroop = troopQueue.Count > 0;

        if (hasNextTroop)
            BeginCurrentTroop();
        else
        {
            troopCost = 0;
            troopCostMax = 0;
            time = 0f;
        }

        loadingFinished?.Invoke(completedTroopIndex, currentBuilding, completed.GroupId, completed.SpriteIndex);
        PlayCompletionEffectsClientRpc();

        if (currentBuilding.Type == Building.BuildingType.Core && currentBuilding is Core core)
            core.OpenAndCloseClientRpc();

        if (!hasNextTroop)
            ClearQueue();
    }

    [ClientRpc]
    private void PlayCompletionEffectsClientRpc()
    {
        if (completionAudioSource != null && completionSound != null)
            completionAudioSource.PlayOneShot(completionSound);

        if (completionAnimator != null)
            completionAnimator.SetTrigger(IsFinishedTrigger);
    }

    [ClientRpc]
    private void PlayStartEffectsClientRpc()
    {
        if (startAudioSource != null && startSound != null)
            startAudioSource.PlayOneShot(startSound);

        if (completionAnimator != null)
            completionAnimator.SetTrigger(IsStartingTrigger);
    }

    private void ClearQueue()
    {
        troopQueue.Clear();
        troopDefinitions.Clear();
        troopCost = 0;
        troopCostMax = 0;
        time = 0f;
        loadingFinished = null;
        UpdateLoadingStatus();
    }

    private void UpdateLoadingStatus()
    {
        if (troopLoading != null)
            troopLoading.SetValue(troopCost, troopCostMax);

        updateStatusClientRpc(troopCost, troopCostMax);
        UpdateProductionState();
    }

    /// <summary>
    /// Jen server: zapíše stav výroby do síťových proměnných, aby ho inspektor viděl i u klienta.
    /// </summary>
    private void UpdateProductionState()
    {
        if (!IsServer || !IsSpawned) return;

        ProductionRemaining.Value = troopCost;
        ProductionTotal.Value = troopCostMax;
        QueueCount.Value = troopQueue.Count;
        ProductionSpeed.Value = coriumPerSecond;
        ProducingTroopType.Value = GetCurrentTroopType();
    }

    // Typ jednotky na začátku fronty jako číslo, -1 = fronta je prázdná
    private int GetCurrentTroopType()
    {
        if (troopQueue.Count == 0) return -1;

        Troop troop;
        if (!troopDefinitions.TryGetValue(troopQueue.Peek().Index, out troop) || troop == null)
            return -1;

        return (int)troop.Type;
    }

    [ClientRpc]
    private void updateStatusClientRpc(int cost, int costmax)
    {
        if (troopLoading != null)
            troopLoading.SetValue(cost, costmax);
    }
}
