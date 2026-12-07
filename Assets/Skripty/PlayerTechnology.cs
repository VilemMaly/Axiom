using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Autoritativní stav doktrín a výzkumu konkrétního hráče.
/// Síťové proměnné může měnit pouze server. UI klient čte jejich stav
/// a mění jej výhradně prostřednictvím ServerRpc.
/// </summary>
public class PlayerTechnology : NetworkBehaviour
{
    private readonly NetworkVariable<DoctrineType> selectedDoctrine =
        new NetworkVariable<DoctrineType>(
            DoctrineType.None,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

    private readonly NetworkVariable<int> selectedResearchId =
        new NetworkVariable<int>(
            -1,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

    private readonly NetworkVariable<float> researchProgressPercent =
        new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    public readonly List<ResearchDefinition> unlockedResearches =
        new List<ResearchDefinition>();

    [Header("Technology Data")]
    [SerializeField] private DoctrineDefinition[] doctrines;
    [SerializeField] private List<ResearchDefinition> starttechnology = new List<ResearchDefinition>();

    private PlayerResources playerResources;

    // Jednoduchý serverový stav právě probíhajícího výzkumu.
    private bool isResearchInProgress;
    private int energyCostPerSecond;
    private float lastTimeSpent;
    private float researchProgressSeconds;
    private ResearchDefinition activeResearch;
    private ResearchUiController researchUiController;
    public TroopUIController TroopUI;
    [SerializeField] private BuildingMenuUI buildingMenuUI;

    /// <summary>Aktuální síťový stav doktríny. Pouze pro čtení.</summary>
    public DoctrineType SelectedDoctrineValue => selectedDoctrine.Value;

    /// <summary>Aktuální ID běžícího výzkumu, případně prázdný řetězec. Pouze pro čtení.</summary>
    public int CurrentSelectedResearchId => selectedResearchId.Value;
    public float CurrentResearchProgressPercent => researchProgressPercent.Value;

    /// <summary>Datový katalog doktrín používaný controllerem UI.</summary>
    public IReadOnlyList<DoctrineDefinition> Doctrines =>
        doctrines ?? Array.Empty<DoctrineDefinition>();

    /// <summary>Vyvolá se při změně síťové proměnné vybrané doktríny.</summary>
    public event Action<DoctrineType, DoctrineType> SelectedDoctrineChanged;

    /// <summary>Vyvolá se při změně ID právě běžícího výzkumu.</summary>
    public event Action<int, int> SelectedResearchChanged;

    /// <summary>Vyvolá se při despawnu tohoto síťového objektu.</summary>
    public event Action<PlayerTechnology> NetworkObjectDespawned;

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        playerResources = GetComponent<PlayerResources>();
        researchUiController = GetComponent<ResearchUiController>();
        if (buildingMenuUI == null)
            buildingMenuUI = GetComponentInChildren<BuildingMenuUI>(true);

        if (IsServer)
        {
            AddStartTechnologies();

            // Normalizace staršího/null stavu. Výchozí hodnota nové instance
            // je už DoctrineType.None a prázdné ResearchId.
            if (selectedResearchId.Value == null)
                selectedResearchId.Value = -1;

            if (playerResources == null)
            {
                Debug.LogError(
                    $"[{nameof(PlayerTechnology)}] Na hráčově NetworkObjectu chybí PlayerResources. Výzkumy nelze spouštět.",
                    this
                );
            }
        }

        // Události registrujeme v OnNetworkSpawn, kdy už je NetworkObject
        // síťově aktivní a počáteční hodnoty jsou synchronizované.
        selectedDoctrine.OnValueChanged -= HandleSelectedDoctrineValueChanged;
        selectedDoctrine.OnValueChanged += HandleSelectedDoctrineValueChanged;

        selectedResearchId.OnValueChanged -= HandleSelectedResearchValueChanged;
        selectedResearchId.OnValueChanged += HandleSelectedResearchValueChanged;
    }

    private void AddStartTechnologies()
    {
        if (starttechnology == null)
            return;

        foreach (ResearchDefinition research in starttechnology)
        {
            if (research == null || IsResearchUnlocked(research.ResearchId))
                continue;

            unlockedResearches.Add(research);
            AddResearchClientRpc(research.ResearchId);
        }
    }

    public override void OnNetworkDespawn()
    {
        selectedDoctrine.OnValueChanged -= HandleSelectedDoctrineValueChanged;
        selectedResearchId.OnValueChanged -= HandleSelectedResearchValueChanged;

        if (IsServer && isResearchInProgress)
        {
            Debug.LogWarning(
                $"[{nameof(PlayerTechnology)}] Síťový objekt hráče byl despawnut během výzkumu. Výzkum byl přerušen bez vrácení již zaplaceného Coria.",
                this
            );
        }

        isResearchInProgress = false;
        activeResearch = null;
        lastTimeSpent = 0f;
        researchProgressSeconds = 0f;

        NetworkObjectDespawned?.Invoke(this);
        base.OnNetworkDespawn();
    }

    private void Update()
    {
        if (!IsServer || !IsSpawned || !isResearchInProgress)
            return;

        if (activeResearch == null)
        {
            AbortActiveResearch("Aktivní ResearchDefinition již není dostupná.");
            return;
        }

        if (playerResources == null)
        {
            AbortActiveResearch("Chybí PlayerResources.");
            return;
        }

        lastTimeSpent += Time.deltaTime;

        // Výzkum se posouvá po celých sekundách, za každou se nejprve
        // zaplatí energetický náklad. while pokryje i delší frame hitch.
        while (lastTimeSpent >= 1f && isResearchInProgress)
        {
            lastTimeSpent -= 1f;

            if (energyCostPerSecond > 0 &&
                !playerResources.TrySpend(0, energyCostPerSecond))
            {
                AbortActiveResearch(
                    $"Nedostatek energie pro pokračování výzkumu '{activeResearch.DisplayName}'."
                );
                return;
            }

            researchProgressSeconds += 1f;
            researchProgressPercent.Value = activeResearch.ResearchTime <= 0f
                ? 0f
                : Mathf.Clamp01(researchProgressSeconds / activeResearch.ResearchTime) * 100f;

            if (researchProgressSeconds >= activeResearch.ResearchTime)
            {
                Debug.Log("Výzkum dokončen");
                CompleteActiveResearch();
                return;
            }
        }
    }

    /// <summary>
    /// Požádá server o výběr doktríny pro hráče, kterému tento NetworkObject patří.
    /// UI musí potvrzení vyhodnotit až podle SelectedDoctrineValue.
    /// </summary>
    [ServerRpc(RequireOwnership = false)]
    public void SetSelectedDoctrineServerRpc(
        DoctrineType doctrine,
        ServerRpcParams rpcParams = default
    )
    {
        if (!IsAuthorizedRequest(rpcParams, "výběr doktríny"))
            return;

        if (doctrine == DoctrineType.None || GetDoctrine(doctrine) == null)
        {
            Debug.LogWarning(
                $"[{nameof(PlayerTechnology)}] Zamítnut neplatný požadavek na doktrínu '{doctrine}'.",
                this
            );
            return;
        }

        // Doktrínu jde vybrat jen jednou za hru.
        if (selectedDoctrine.Value != DoctrineType.None)
        {
            Debug.Log($"[{nameof(PlayerTechnology)}] Doktrína '{selectedDoctrine.Value}' už je vybraná, jinou vybrat nelze.", this);
            return;
        }

        selectedDoctrine.Value = doctrine;
        Debug.Log($"[{nameof(PlayerTechnology)}] Server nastavil doktrínu '{doctrine}' pro OwnerClientId {OwnerClientId}.", this);
        researchUiController.SpawnResearchPrefabsClientRpc(doctrine);
        
    }

    /// <summary>Vrátí definici doktríny podle jejího typu, případně null.</summary>
    public DoctrineDefinition GetDoctrine(DoctrineType type)
    {
        if (doctrines == null || type == DoctrineType.None)
            return null;

        for (int i = 0; i < doctrines.Length; i++)
        {
            DoctrineDefinition doctrine = doctrines[i];
            if (doctrine != null && doctrine.DoctrineType == type)
                return doctrine;
        }

        return null;
    }

    private DoctrineDefinition GetDoctrineByType(DoctrineType type)
    {
        foreach(DoctrineDefinition doctrine in Doctrines)
        {
            if(doctrine.doctrineType == type)
                return doctrine;
        }
        return null;
    }
    /// <summary>Vrátí kanonickou definici výzkumu z katalogu PlayerTechnology, případně null.</summary>
    public ResearchDefinition GetResearch(int researchId)
    {
        if (researchId == -1)
            return null;

        foreach(ResearchDefinition research in GetDoctrineByType(SelectedDoctrineValue).Researches)
        {
            if(research.researchId == researchId)
                return research;
        }

        return null;
    }

    /// <summary>
    /// Požádá server o zahájení výzkumu. Server validuje identitu hráče,
    /// doktrínu, požadavky a zdroje ještě před nastavením síťového stavu.
    /// </summary>
    [ServerRpc(RequireOwnership = false)]
    public void SelectResearchServerRpc(
        int researchId,
        ServerRpcParams rpcParams = default
    )
    {
        if (!IsAuthorizedRequest(rpcParams, "zahájení výzkumu"))
            return;

        if (researchId < 0)
        {
            Debug.LogWarning($"[{nameof(PlayerTechnology)}] Zamítnut požadavek s prázdným ResearchId.", this);
            return;
        }

        // Opakované potvrzení už běžícího výzkumu nic nestrhává podruhé.
        if (isResearchInProgress)
        {
            if (selectedResearchId.Value == researchId)
            {
                Debug.Log($"[{nameof(PlayerTechnology)}] Výzkum '{researchId}' už běží; další platba nebyla provedena.", this);
            }
            else
            {
                Debug.LogWarning(
                    $"[{nameof(PlayerTechnology)}] Zamítnut výzkum '{researchId}', protože už běží jiný výzkum '{selectedResearchId.Value}'.",
                    this
                );
            }

            return;
        }

        ResearchDefinition research = GetResearch(researchId);
        if (research == null)
        {
            Debug.LogWarning($"[{nameof(PlayerTechnology)}] Zamítnut neznámý ResearchId '{researchId}'.", this);
            return;
        }

        if (research.CoriumCost < 0 ||
            research.ResearchTime <= 0f ||
            float.IsNaN(research.ResearchTime) ||
            float.IsInfinity(research.ResearchTime) ||
            research.EnergyPerSecond < 0f ||
            float.IsNaN(research.EnergyPerSecond) ||
            float.IsInfinity(research.EnergyPerSecond))
        {
            Debug.LogError(
                $"[{nameof(PlayerTechnology)}] Výzkum '{research.DisplayName}' má neplatnou cenu, délku nebo energetický náklad.",
                research
            );
            return;
        }

        if (selectedDoctrine.Value == DoctrineType.None)
        {
            Debug.LogWarning($"[{nameof(PlayerTechnology)}] Výzkum '{research.DisplayName}' nelze spustit bez vybrané doktríny.", this);
            return;
        }

        DoctrineDefinition selectedDoctrineDefinition = GetDoctrine(selectedDoctrine.Value);
        if (selectedDoctrineDefinition == null || !DoctrineContainsResearch(selectedDoctrineDefinition, research.ResearchId))
        {
            Debug.LogWarning(
                $"[{nameof(PlayerTechnology)}] Zamítnut výzkum '{research.DisplayName}', protože nepatří do aktuálně vybrané doktríny '{selectedDoctrine.Value}'.",
                this
            );
            return;
        }

        if (IsResearchUnlocked(research.ResearchId))
        {
            Debug.LogWarning($"[{nameof(PlayerTechnology)}] Výzkum '{research.DisplayName}' už byl dokončen.", this);
            return;
        }

        if (!AreResearchRequirementsUnlocked(research))
            return;

        if (playerResources == null)
        {
            Debug.LogError($"[{nameof(PlayerTechnology)}] Nelze spustit výzkum: PlayerResources chybí.", this);
            return;
        }

        if (playerResources.Corium.Value < research.CoriumCost)
        {
            Debug.LogWarning(
                $"[{nameof(PlayerTechnology)}] Nedostatek Coria pro '{research.DisplayName}'. Potřeba: {research.CoriumCost}, dostupné: {playerResources.Corium.Value}.",
                this
            );
            return;
        }

        // Corium se odečte před změnou SelectedResearchId. Pokud platba selže,
        // síťový stav zůstane beze změny a výzkum nezačne.
        if (!playerResources.TrySpend(research.CoriumCost, 0))
        {
            Debug.LogWarning($"[{nameof(PlayerTechnology)}] TrySpend odmítl platbu za výzkum '{research.DisplayName}'. Výzkum nebyl zahájen.", this);
            return;
        }

        activeResearch = research;
        isResearchInProgress = true;
        lastTimeSpent = 0f;
        researchProgressSeconds = 0f;
        researchProgressPercent.Value = 0f;
        energyCostPerSecond = Mathf.CeilToInt(research.EnergyPerSecond);
        selectedResearchId.Value = research.ResearchId;

        Debug.Log(
            $"[{nameof(PlayerTechnology)}] Zahájen výzkum '{research.DisplayName}'. Corium: {research.CoriumCost}, energie/s: {energyCostPerSecond}, délka: {research.ResearchTime} s.",
            this
        );
    }

    private bool IsAuthorizedRequest(ServerRpcParams rpcParams, string actionName)
    {
        ulong senderClientId = rpcParams.Receive.SenderClientId;

        if (senderClientId != OwnerClientId)
        {
            Debug.LogWarning(
                $"[{nameof(PlayerTechnology)}] Zamítnut požadavek na {actionName}: klient {senderClientId} není vlastníkem tohoto objektu (OwnerClientId {OwnerClientId}).",
                this
            );
            return false;
        }

        return true;
    }

    private bool DoctrineContainsResearch(DoctrineDefinition doctrine, int researchId)
    {
        if (doctrine == null || doctrine.Researches == null)
            return false;

        for (int i = 0; i < doctrine.Researches.Count; i++)
        {
            ResearchDefinition listedResearch = doctrine.Researches[i];
            if (listedResearch != null &&
                listedResearch.ResearchId == researchId)
            {
                return true;
            }
        }

        return false;
    }

    private bool AreResearchRequirementsUnlocked(ResearchDefinition research)
    {
        if (research.RequiredResearches == null)
            return true;

        for (int i = 0; i < research.RequiredResearches.Count; i++)
        {
            ResearchDefinition requirement = research.RequiredResearches[i];

            if (requirement == null || requirement.ResearchId < 0)
            {
                Debug.LogError(
                    $"[{nameof(PlayerTechnology)}] Výzkum '{research.DisplayName}' obsahuje neplatný požadovaný výzkum.",
                    research
                );
                return false;
            }

            if (!IsResearchUnlocked(requirement.ResearchId))
            {
                Debug.LogWarning(
                    $"[{nameof(PlayerTechnology)}] Výzkum '{research.DisplayName}' vyžaduje nejprve dokončit '{requirement.DisplayName}'.",
                    this
                );
                return false;
            }
        }

        return true;
    }

    public bool IsResearchUnlocked(int researchId)
    {
        for (int i = 0; i < unlockedResearches.Count; i++)
        {
            ResearchDefinition unlocked = unlockedResearches[i];
            if (unlocked != null &&
                unlocked.ResearchId == researchId)
            {
                return true;
            }
        }

        return false;
    }

    private void CompleteActiveResearch()
    {
        if (!IsServer || activeResearch == null)
            return;

        ResearchDefinition completedResearch = activeResearch;

        if (!IsResearchUnlocked(completedResearch.ResearchId))
        {
            unlockedResearches.Add(completedResearch);
            AddResearchClientRpc(completedResearch.ResearchId);
        }
            

        isResearchInProgress = false;
        activeResearch = null;
        energyCostPerSecond = 0;
        lastTimeSpent = 0f;
        researchProgressSeconds = 0f;
        researchProgressPercent.Value = 0f;
        selectedResearchId.Value = -1;

        Debug.Log($"[{nameof(PlayerTechnology)}] Výzkum '{completedResearch.DisplayName}' byl dokončen.", this);

        // Upozornění v HUD – kliknutí otevře výzkum
        HudNotification notification = HudNotifications.Create(NotificationType.Success,
            "Výzkum dokončen", $"{completedResearch.DisplayName} je vyzkoumáno.");
        notification.Action = NotificationAction.OpenResearch;
        HudNotifications.SendToPlayer(OwnerClientId, notification);

        foreach (UpgradeDefinition upgrade in completedResearch.Upgrades)
        {
            if (upgrade == null)
                continue;

            // Rychlost výroby se hned projeví i u továren, které hráč už má.
            if (upgrade.TargetType == UpgradeTargetType.Building &&
                upgrade.StatType == UpgradeStatType.ProductionSpeed)
            {
                TechResolver techResolver = GetComponent<TechResolver>();
                if (techResolver != null)
                    techResolver.ApplyProductionSpeedToExistingBuildings(upgrade);
            }

            // Těžba, předávání, kapacita a opravy Carga se hned projeví i u jednotek, které hráč už má.
            bool isCargoWorkUpgrade = upgrade.StatType == UpgradeStatType.HarvestSpeed ||
                                      upgrade.StatType == UpgradeStatType.DepositSpeed ||
                                      upgrade.StatType == UpgradeStatType.CargoCapacity ||
                                      upgrade.StatType == UpgradeStatType.RepairPower;
            if (upgrade.TargetType == UpgradeTargetType.Troop && isCargoWorkUpgrade)
            {
                TechResolver techResolver = GetComponent<TechResolver>();
                if (techResolver != null)
                    techResolver.ApplyUpgradeToExistingTroops(upgrade);
            }

            if (!upgrade.BuildingTierUpgrade || upgrade.BuildingUpgradeTier < 1)
                continue;

            RequestBuildingUpgradeClientRpc(
                completedResearch.ResearchId,
                upgrade.UpgradeId,
                upgrade.BuildingType,
                upgrade.BuildingUpgradeTier);
        }
    }

    [ClientRpc]
    private void RequestBuildingUpgradeClientRpc(
        int researchId,
        string upgradeId,
        Building.BuildingType buildingType,
        int tier)
    {
        if (!IsOwner)
            return;

        GetComponent<BuildingInteractor>()?.RequestResearchBuildingUpgrade(researchId, upgradeId, buildingType, tier);
    }

    public bool TryGetUnlockedBuildingUpgrade(
        int researchId,
        string upgradeId,
        Building.BuildingType buildingType,
        int tier)
    {
        if (!IsServer || tier < 1)
            return false;

        for (int i = 0; i < unlockedResearches.Count; i++)
        {
            ResearchDefinition research = unlockedResearches[i];
            if (research == null || research.ResearchId != researchId || research.Upgrades == null)
                continue;

            for (int upgradeIndex = 0; upgradeIndex < research.Upgrades.Count; upgradeIndex++)
            {
                UpgradeDefinition upgrade = research.Upgrades[upgradeIndex];
                if (upgrade != null && upgrade.UpgradeId == upgradeId && upgrade.BuildingTierUpgrade &&
                    upgrade.TargetType == UpgradeTargetType.Building && upgrade.BuildingType == buildingType &&
                    upgrade.BuildingUpgradeTier == tier)
                    return true;
            }
        }

        return false;
    }

    [ClientRpc]
    private void AddResearchClientRpc(int researchId)
    {
        if(!IsOwner)
            return;

        ResearchDefinition research = FindResearch(researchId);
        if (research != null && !IsResearchUnlocked(researchId))
            unlockedResearches.Add(research);
        Debug.Log("Výzkum přidán na klientu");

        // Odemykáme přímo podle dokončeného výzkumu. CheckTroopResearched
        // na klientovi vždy vrací false (kontroluje IsServer), proto se dřív
        // jednotky odemkly jen u hosta.
        if (research != null && TroopUI != null)
        {
            foreach (TroopType type in research.UnlockedTroops)
                TroopUI.UnlockTroop(type);
        }

        if (buildingMenuUI == null)
            buildingMenuUI = GetComponentInChildren<BuildingMenuUI>(true);

        if (research != null && buildingMenuUI != null)
        {
            foreach (Building.BuildingType type in research.UnlockedBuildings)
                buildingMenuUI.UnlockBuilding(type);
        }
    }

    private ResearchDefinition FindResearch(int researchId)
    {
        if (doctrines == null)
            return null;

        foreach (DoctrineDefinition doctrine in doctrines)
        {
            if (doctrine == null || doctrine.Researches == null)
                continue;

            foreach (ResearchDefinition research in doctrine.Researches)
            {
                if (research != null && research.ResearchId == researchId)
                    return research;
            }
        }

        return null;
    }

    private void AbortActiveResearch(string reason)
    {
        if (!IsServer)
            return;

        string researchName = "None";

        isResearchInProgress = false;
        activeResearch = null;
        energyCostPerSecond = 0;
        lastTimeSpent = 0f;
        researchProgressSeconds = 0f;
        researchProgressPercent.Value = 0f;
        selectedResearchId.Value = -1;

        Debug.LogWarning(
            $"[{nameof(PlayerTechnology)}] Výzkum '{researchName}' byl přerušen. Důvod: {reason} Již zaplacené Corium se nevrací.",
            this
        );
    }

    private void HandleSelectedDoctrineValueChanged(DoctrineType previous, DoctrineType current)
    {
        SelectedDoctrineChanged?.Invoke(previous, current);
    }

    private void HandleSelectedResearchValueChanged(int previous, int current)
    {
        SelectedResearchChanged?.Invoke(previous, current);
    }

    public bool CheckTroopResearched(Troop troop)
    {
        if(!IsServer)
            return false;
        foreach(ResearchDefinition research in unlockedResearches)
        {
            if(research.UnlockedTroops.Count > 0)
            {
                foreach(TroopType unlockedTroop in research.UnlockedTroops)
                {
                    if(troop.Type == unlockedTroop)
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    public bool CheckTroopResearched(TroopType troopType)
    {
        if(!IsServer)
            return false;
        foreach(ResearchDefinition research in unlockedResearches)
        {
            if(research.UnlockedTroops.Count > 0)
            {
                foreach(TroopType unlockedTroop in research.UnlockedTroops)
                {
                    if(troopType == unlockedTroop)
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    public bool CheckBuildingResearched(Building building)
    {
        return building != null && CheckBuildingResearched(building.Type);
    }

    public bool CheckBuildingResearched(Building.BuildingType buildingType)
    {
        foreach(ResearchDefinition research in unlockedResearches)
        {
            if (research == null || research.UnlockedBuildings == null)
                continue;

            if(research.UnlockedBuildings.Count > 0)
            {
                foreach(Building.BuildingType unlockedBuilding in research.UnlockedBuildings)
                {
                    if(buildingType == unlockedBuilding)
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }
}
