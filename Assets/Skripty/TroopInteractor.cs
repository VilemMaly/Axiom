using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public class TroopInteractor : NetworkBehaviour
{
    private Selector selector;
    private ResourceManager resourceManager;
    public ResourceManager ResourceManager => resourceManager;
    private BuildingInteractor buildingInteractor;
    public BuildingInteractor BuildingInteractor => buildingInteractor;

    [Tooltip("Komponenta Build - stejný GameObject jako Selector/TroopSpawner (Player NetworkObject).")]
    private Build build;

    // Skupiny vlastních jednotek tohoto hráče; jednotky se zařazují při network spawnu.
    private readonly List<TroopGroup> myGroups = new List<TroopGroup>();
    private int nextGroupId;

    [Header("Doplňování jednotek")]
    [Tooltip("Po kolika sekundách se znovu zkusí doplnit jednotku, když to server odmítl (např. chybí továrna).")]
    [SerializeField] private float refillRetryInterval = 5f;
    [Tooltip("Jak dlouho se čeká, když server jednotku přijal do fronty. Pak se to zkusí znovu (pro případ, že továrnu mezitím zničili).")]
    [SerializeField] private float refillQueuedWait = 60f;
    private TroopSpawner troopSpawner;
    public IReadOnlyList<TroopGroup> MyGroups => myGroups;

    private int BuildIndex;
    private Vector3 BuildPosition;
    private int BuildRotation;

    private void Awake()
    {
        resourceManager = GetComponent<ResourceManager>();
        if (resourceManager == null)
            Debug.LogError("[TroopInteractor] Chybí komponenta ResourceManager na tomto GameObjectu.", this);

        buildingInteractor = GetComponent<BuildingInteractor>();
        if (buildingInteractor == null)
            Debug.LogError("[TroopInteractor] Chybí komponenta BuildingInteractor na tomto GameObjectu.", this);
    }

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        selector = GetComponent<Selector>();
        build = GetComponent<Build>();

        troopSpawner = GetComponent<TroopSpawner>();
        if (troopSpawner != null) troopSpawner.SpawnRequestAccepted += OnRefillAccepted;
    }

    public override void OnDestroy()
    {
        if (troopSpawner != null) troopSpawner.SpawnRequestAccepted -= OnRefillAccepted;
        base.OnDestroy();
    }

    public TroopGroup CreateGroup()
    {
        if (!IsOwner && !IsServer) return null;
        TroopGroup group = CreateGroupLocal(nextGroupId++);
        if (IsOwner && !IsServer) CreateGroupServerRpc(group.GroupId);
        return group;
    }

    private TroopGroup CreateGroupLocal(int id)
    {
        GameObject groupObject = new GameObject($"Troop Group {myGroups.Count + 1}");
        groupObject.transform.SetParent(transform, false);
        TroopGroup group = groupObject.AddComponent<TroopGroup>();
        group.SetGroupId(id);
        group.SetOwner(this);
        myGroups.Add(group);
        nextGroupId = Mathf.Max(nextGroupId, id + 1);
        return group;
    }

    public void RegisterGroups(IEnumerable<TroopGroup> groups)
    {
        if (groups == null) return;
        foreach (TroopGroup group in groups)
        {
            if (group == null) continue;
            if (group.GroupId < 0)
                group.SetGroupId(nextGroupId);
            else if (FindGroupById(group.GroupId) != null && FindGroupById(group.GroupId) != group)
            {
                Debug.LogError($"[TroopInteractor] Duplicitní TroopGroup ID {group.GroupId}.", group);
                continue;
            }

            group.SetOwner(this);
            if (!myGroups.Contains(group)) myGroups.Add(group);
            nextGroupId = Mathf.Max(nextGroupId, group.GroupId + 1);
        }
    }

    [ServerRpc]
    private void CreateGroupServerRpc(int groupId, ServerRpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
        EnsureServerGroup(groupId);
    }

    /// <summary>Asks the server to ensure this player's group exists and confirms its ID back to the owner.</summary>
    public void RequestActivateGroup(int groupId)
    {
        if (!IsOwner || groupId < 0) return;
        ActivateGroupServerRpc(groupId);
    }

    [ServerRpc]
    private void ActivateGroupServerRpc(int groupId, ServerRpcParams rpcParams = default)
    {
        ulong requestingClientId = rpcParams.Receive.SenderClientId;
        if (requestingClientId != OwnerClientId) return;

        TroopGroup group = FindGroupById(groupId);
        if (group == null)
            group = EnsureServerGroup(groupId);

        bool groupExists = group != null;
        if (!groupExists)
            Debug.LogWarning($"[TroopInteractor] Nelze vytvořit skupinu {groupId} pro hráče {OwnerClientId}.");

        ActivateGroupClientRpc(groupId, groupExists, groupExists ? group.MaxUnits : 0,
            groupExists && group.RefillUnits, new ClientRpcParams
        {
            Send = new ClientRpcSendParams { TargetClientIds = new[] { requestingClientId } }
        });

        // Klient mohl skupinu právě vytvořit – pošleme mu i její aktuální stav
        if (groupExists) SendGroupStateToOwner(group);
    }

    /// <summary>
    /// Server pošle majiteli skupiny její nový stav, aby ho mohl ukázat v UI.
    /// </summary>
    internal void SendGroupStateToOwner(TroopGroup group)
    {
        if (!IsServer || !IsSpawned || group == null) return;
        // Host má skupinu přímo u sebe, nic posílat nemusí
        if (IsOwner) return;

        ClientRpcParams rpcParams = new ClientRpcParams();
        rpcParams.Send = new ClientRpcSendParams { TargetClientIds = new[] { OwnerClientId } };
        GroupStateClientRpc(group.GroupId, (int)group.State, rpcParams);
    }

    [ClientRpc]
    private void GroupStateClientRpc(int groupId, int stateValue, ClientRpcParams rpcParams = default)
    {
        if (IsServer) return;
        TroopGroup group = FindGroupById(groupId);
        if (group == null) return;
        group.State = (TroopGroupState)stateValue;
    }

    [ClientRpc]
    private void ActivateGroupClientRpc(int groupId, bool groupExists, int maxUnits, bool refillUnits, ClientRpcParams rpcParams = default)
    {
        if (!IsOwner || !groupExists) return;

        TroopGroup group = EnsureLocalGroup(groupId, maxUnits, refillUnits);
        if (group == null) return;
        TroopUIController uiController = GetComponentInChildren<TroopUIController>(true);
        if (uiController != null)
            uiController.SetSelectedTroopGroup(group);
    }

    private TroopGroup EnsureLocalGroup(int groupId, int maxUnits, bool refillUnits)
    {
        if (groupId < 0 || groupId > 1000) return null;
        TroopGroup group = FindGroupById(groupId);
        if (group == null) group = CreateGroupLocal(groupId);
        group.MaxUnits = maxUnits;
        group.RefillUnits = refillUnits;

        // Troops may have spawned before this client received the group's
        // activation response. Rebuild its local view from replicated troops.
        foreach (Troop troop in FindObjectsByType<Troop>(FindObjectsSortMode.None))
        {
            if (troop != null && troop.TeamId.Value == OwnerClientId &&
                troop.TroopGroupId.Value == groupId && troop.Group == null)
                group.AddUnit(troop);
        }
        return group;
    }

    internal void RequestGroupOrder(TroopGroup group, TroopGroupTask task, Vector3 position)
    {
        if (group == null || !myGroups.Contains(group) || !IsOwner || IsServer) return;
        SetGroupOrderServerRpc(group.GroupId, (int)task, position);
    }

    [ServerRpc]
    private void SetGroupOrderServerRpc(int groupId, int taskValue, Vector3 position, ServerRpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId || taskValue < 0 || taskValue > (int)TroopGroupTask.Scout) return;
        TroopGroup group = FindGroupById(groupId);
        if (group == null) group = EnsureServerGroup(groupId);
        if (group == null) return;
        if ((TroopGroupTask)taskValue == TroopGroupTask.Nothing) group.MoveOrder(position);
        else group.SetTask((TroopGroupTask)taskValue, position);
    }

    /// <summary>Pošle serveru rozkaz hlídky. Hlídka má dva body, proto má vlastní ServerRpc.</summary>
    internal void RequestPatrolOrder(TroopGroup group, Vector3 start, Vector3 end)
    {
        if (group == null || !myGroups.Contains(group) || !IsOwner || IsServer) return;
        SetPatrolOrderServerRpc(group.GroupId, start, end);
    }

    [ServerRpc]
    private void SetPatrolOrderServerRpc(int groupId, Vector3 start, Vector3 end, ServerRpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
        TroopGroup group = FindGroupById(groupId);
        if (group == null) group = EnsureServerGroup(groupId);
        if (group == null) return;
        group.SetPatrol(start, end);
    }

    /// <summary>Pošle serveru rozkaz sběru se dvěma body (těžba a vykládání).</summary>
    internal void RequestHarvestOrder(TroopGroup group, Vector3 harvestPoint, Vector3 depositPoint)
    {
        if (group == null || !myGroups.Contains(group) || !IsOwner || IsServer) return;
        SetHarvestOrderServerRpc(group.GroupId, harvestPoint, depositPoint);
    }

    [ServerRpc]
    private void SetHarvestOrderServerRpc(int groupId, Vector3 harvestPoint, Vector3 depositPoint, ServerRpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
        TroopGroup group = FindGroupById(groupId);
        if (group == null) group = EnsureServerGroup(groupId);
        if (group == null) return;
        group.SetHarvestPoints(harvestPoint, depositPoint);
    }

    // TroopGroup is intentionally a local MonoBehaviour, so RPCs carry only its
    // stable per-player ID. This also handles a spawn request arriving before
    // the separate group-creation RPC has been processed.
    internal TroopGroup EnsureServerGroup(int groupId)
    {
        if (!IsServer || groupId < 0 || groupId > 1000) return null;
        TroopGroup existing = FindGroupById(groupId);
        if (existing != null) return existing;
        // Group IDs may be assigned explicitly in the Inspector, so they do
        // not have to be created in sequential order.
        return CreateGroupLocal(groupId);
    }

    public TroopGroup FindGroupById(int groupId)
    {
        foreach (TroopGroup group in myGroups) if (group != null && group.GroupId == groupId) return group;
        return null;
    }

    public void MoveGroup(TroopGroup group, Vector3 destination) { if (myGroups.Contains(group)) group.MoveOrder(destination); }
    public void AttackGroup(TroopGroup group, TroopGroup enemyGroup)
    {
        if (group != null && myGroups.Contains(group)) group.AttackGroup(enemyGroup);
    }
    public void AttackEnemyGroup(TroopGroup group, Troop enemyMember)
    {
        if (group == null || enemyMember == null || !myGroups.Contains(group)) return;
        group.AttackGroup(FindForeignGroup(enemyMember));
    }
    private static TroopGroup FindForeignGroup(Troop member)
    {
        // Na serveru zná jednotka svou skupinu rovnou (tak se najde i skupina AI)
        if (member != null && member.Group != null) return member.Group;
        if (member == null || NetworkManager.Singleton == null || !NetworkManager.Singleton.ConnectedClients.TryGetValue(member.OwnerClientId, out NetworkClient client) || client.PlayerObject == null) return null;
        TroopInteractor interactor = client.PlayerObject.GetComponent<TroopInteractor>();
        return interactor != null ? interactor.FindGroupById(member.TroopGroupId.Value) : null;
    }
    public void AttackBuilding(TroopGroup group, Building target) { if (group != null && myGroups.Contains(group)) group.Attack(target); }
    public void Defend(TroopGroup group, Vector3 position) { if (group != null && myGroups.Contains(group)) group.SetTask(TroopGroupTask.Defend, position); }
    public void Harvest(TroopGroup group, Resource resource = null) { if (group != null && myGroups.Contains(group)) group.Harvest(resource); }

    void Update()
    {
        // Doplňování řídí vlastník – server o spawnu stejně rozhodne sám
        if (IsOwner) RefillGroups();
    }

    // ============================================================
    //  Seznam vlastních troopů
    // ============================================================

    public void RegisterTroop(Troop troop, TroopGroup group = null)
    {
        if (troop == null || troop.Group != null)
            return;
        TroopGroup targetGroup = null;
        if (targetGroup == null) targetGroup = FindGroupById(troop.TroopGroupId.Value);
        if (targetGroup == null) { Debug.LogError($"[TroopInteractor] Chybí skupina s ID {troop.TroopGroupId.Value} pro jednotku {troop.name}."); return; }
        targetGroup.AddUnit(troop);
    }

    /// <summary>
    /// Server: vrátí true, když má hráč alespoň jednu živou jednotku daného typu (např. Cargo).
    /// </summary>
    public bool HasTroopOfType(TroopType type)
    {
        foreach (TroopGroup group in myGroups)
        {
            if (group == null) continue;

            foreach (Troop troop in group.Units)
            {
                if (troop != null && troop.Type == type) return true;
            }
        }
        return false;
    }

    public bool isAllowedToSpawn(Troop troopToSpawn)
    {
        if (!IsServer || troopToSpawn == null)
            return false;
        
        int troopCount = 0;
        foreach (TroopGroup group in myGroups)
        {
            if (group != null) foreach (Troop spawnedTroops in group.Units)
                if (spawnedTroops != null && troopToSpawn.Type == spawnedTroops.Type) troopCount++;
        }

        BuildingInteractor buildingInteractor = GetComponent<BuildingInteractor>();
        if (buildingInteractor != null)
        {
            foreach (Building building in buildingInteractor.MyBuildings)
            {
                if (building == null)
                    continue;

                BuildingSpawner buildingSpawner = building.GetComponent<BuildingSpawner>();
                if (buildingSpawner != null)
                    troopCount += buildingSpawner.CountQueuedTroopsOfType(troopToSpawn.Type);
            }
        }

        if (troopCount >= troopToSpawn.MaxTroopAmount)
            return false;
        
        return true;
    }

    public void UnregisterTroop(Troop troop)
    {
        if (troop == null)
            return;

        if (troop.Group != null) troop.Group.RemoveUnit(troop);
    }

    // ============================================================
    //  Automatické doplňování jednotek
    // ============================================================

    /// <summary>
    /// Jednotka ve skupině zemřela – zapamatujeme si ji, aby šla doplnit.
    /// Pamatuje se i při vypnutém doplňování, takže po zapnutí se skupina doplní.
    /// </summary>
    internal void RememberMissingUnit(TroopGroup group, TroopType type, int slotIndex)
    {
        if (!IsOwner || group == null || slotIndex < 0) return;
        group.AddMissingUnit(type, slotIndex);
    }

    /// <summary>Zapne/vypne doplňování skupiny (volá UI přepínač). Hodnota se pošle i na server.</summary>
    public void SetGroupRefill(TroopGroup group, bool refill)
    {
        if (group == null || !myGroups.Contains(group)) return;
        group.RefillUnits = refill;
        Debug.Log($"[TroopInteractor] Doplňování skupiny {group.GroupId}: {refill}");

        if (IsOwner && !IsServer) SetGroupRefillServerRpc(group.GroupId, refill);
    }

    [ServerRpc]
    private void SetGroupRefillServerRpc(int groupId, bool refill, ServerRpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
        TroopGroup group = EnsureServerGroup(groupId);
        if (group != null) group.RefillUnits = refill;
    }

    /// <summary>Projde skupiny se zapnutým doplňováním a požádá server o chybějící jednotky.</summary>
    private void RefillGroups()
    {
        if (troopSpawner == null) return;

        foreach (TroopGroup group in myGroups)
        {
            if (group == null || !group.RefillUnits) continue;

            // Obyčejný for – seznam se může během žádosti změnit (host spawnuje hned)
            for (int i = 0; i < group.MissingUnits.Count; i++)
            {
                MissingUnit missing = group.MissingUnits[i];
                if (Time.time < missing.NextTryTime) continue;
                if (group.Units.Count >= group.MaxUnits) break;

                // Když server odmítne, zkusí se to znovu po refillRetryInterval
                missing.NextTryTime = Time.time + refillRetryInterval;
                Debug.Log($"[TroopInteractor] Doplňuji {missing.Type} do skupiny {group.GroupId}, slot {missing.SlotIndex}");
                troopSpawner.RequestSpawnTroopOfType(missing.Type, group, missing.SlotIndex);
            }
        }
    }

    /// <summary>Server jednotku zařadil do fronty – chvíli nežádat znovu, ať se nespamuje.</summary>
    private void OnRefillAccepted(int groupId, int slotIndex, TroopType troopType)
    {
        TroopGroup group = FindGroupById(groupId);
        if (group == null) return;

        MissingUnit missing = group.FindMissingUnit(slotIndex);
        if (missing != null) missing.NextTryTime = Time.time + refillQueuedWait;
    }

    public void ChooseTroop()
    {
        Troop troop = selector.SelectedTroop;
        if (troop == null)
        {
            Debug.Log("No troop selected for interaction.");
            return;
        }

        // Zde můžete přidat logiku pro interakci s jednotkou, například otevření panelu s informacemi o jednotce
        Debug.Log($"Interacting with troop: {troop.name}");
        StartCoroutine(selector.IWantATroop(selectedTroop => troop.OnSelectTroop(selectedTroop)));
    }

    public void ChooseResource()
    {
        Troop troop = selector.SelectedTroop;
        if (troop == null)
        {
            Debug.Log("No troop selected for interaction.");
            return;
        }

        // Zde můžete přidat logiku pro interakci s jednotkou, například otevření panelu s informacemi o jednotce
        Debug.Log($"Interacting with troop: {troop.name}");
        Debug.Log($"[TroopInteractor-DIAG] ChooseResource voláno pro troop={troop.name} (IsOwner={troop.IsOwner}, OwnerClientId={troop.OwnerClientId})");
        StartCoroutine(selector.IWantAResource(resource =>
        {
            Debug.Log($"[TroopInteractor-DIAG] IWantAResource callback: resource={(resource != null ? resource.name : "null")} -> voláno troop.OnSelectResource");
            troop.OnSelectResource(resource);
        }));
    }

    public void OrderSelectedGroupToHarvest()
    {
        Troop troop = selector.SelectedTroop;
        if (troop != null && troop.Group != null) troop.Group.Harvest();
    }

}
