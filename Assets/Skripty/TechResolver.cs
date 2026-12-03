using Unity.Netcode;
using UnityEngine;

public class TechResolver : NetworkBehaviour
{
    private PlayerTechnology research;

    private void Awake()
    {
        research = GetComponent<PlayerTechnology>();
    }

    public void AddBoost(Troop troop)
    {
        if (troop == null || research == null)
            return;

        foreach (ResearchDefinition researchDefinition in research.unlockedResearches)
        {
            foreach (UpgradeDefinition upgrade in researchDefinition.Upgrades)
            {
                if (upgrade == null ||
                    upgrade.TargetType != UpgradeTargetType.Troop ||
                    upgrade.TroopType != troop.Type)
                    continue;

                Debug.Log($"Aplikuji {GetUpgradeName(upgrade)}", troop);
                HandleTroopUpgrade(troop, upgrade);
            }
        }
    }

    public void HandleTroopUpgrade(Troop troop, UpgradeDefinition upgrade)
    {
        float value = upgrade.Value;

        if (upgrade.ValueType == UpgradeValueType.Percentage)
            value /= 100f;

        switch (upgrade.StatType)
        {
            case UpgradeStatType.MaxHealth:
                int oldMaxHealth = troop.MaxHealth;
                troop.MaxHealth = upgrade.ValueType == UpgradeValueType.Flat
                    ? oldMaxHealth + Mathf.RoundToInt(value)
                    : Mathf.RoundToInt(oldMaxHealth * (1f + value));

                troop.Health.Value += troop.MaxHealth - oldMaxHealth;
                break;

            case UpgradeStatType.Damage:
                troop.Damage = upgrade.ValueType == UpgradeValueType.Flat
                    ? troop.Damage + (int)value
                    : Mathf.RoundToInt(troop.Damage * (1f + value));
                break;

            case UpgradeStatType.AttackRange:
                troop.AttackRange = upgrade.ValueType == UpgradeValueType.Flat
                    ? troop.AttackRange + value
                    : troop.AttackRange * (1f + value);
                break;

            case UpgradeStatType.AttackSpeed:
                troop.AttackSpeed = upgrade.ValueType == UpgradeValueType.Flat
                    ? troop.AttackSpeed + value
                    : troop.AttackSpeed * (1f + value);
                break;

            case UpgradeStatType.MovementSpeed:
                troop.GetComponent<UnityEngine.AI.NavMeshAgent>().speed =
                    upgrade.ValueType == UpgradeValueType.Flat
                    ? troop.GetComponent<UnityEngine.AI.NavMeshAgent>().speed + value
                    : troop.GetComponent<UnityEngine.AI.NavMeshAgent>().speed * (1f + value);
                break;

            case UpgradeStatType.SightRange:
                troop.SightRange = upgrade.ValueType == UpgradeValueType.Flat
                    ? troop.SightRange + value
                    : troop.SightRange * (1f + value);
                break;

            case UpgradeStatType.DepositSpeed:
                troop.DepositCoriumPerSecond = upgrade.ValueType == UpgradeValueType.Flat
                    ? troop.DepositCoriumPerSecond + Mathf.RoundToInt(value)
                    : Mathf.RoundToInt(troop.DepositCoriumPerSecond * (1f + value));
                break;

            case UpgradeStatType.RepairPower:
                troop.RepairCoriumPerSecond = upgrade.ValueType == UpgradeValueType.Flat
                    ? troop.RepairCoriumPerSecond + (int)value
                    : Mathf.RoundToInt(troop.RepairCoriumPerSecond * (1f + value));
                break;

            case UpgradeStatType.HarvestSpeed:
                troop.HarvestCoriumPerSecond = upgrade.ValueType == UpgradeValueType.Flat
                    ? troop.HarvestCoriumPerSecond + Mathf.RoundToInt(value)
                    : Mathf.RoundToInt(troop.HarvestCoriumPerSecond * (1f + value));
                break;

            case UpgradeStatType.CargoCapacity:
                troop.MaxCargo = upgrade.ValueType == UpgradeValueType.Flat
                    ? troop.MaxCargo + (int)value
                    : Mathf.RoundToInt(troop.MaxCargo * (1f + value));
                break;
        }
    }

    /// <summary>
    /// Po dokončení výzkumu dá upgrade i jednotkám, které už hráč má
    /// (např. rychlejší těžba Carga). Nové jednotky ho dostanou v AddBoost při spawnu.
    /// </summary>
    public void ApplyUpgradeToExistingTroops(UpgradeDefinition upgrade)
    {
        if (!IsServer || upgrade == null) return;

        TroopInteractor interactor = GetComponent<TroopInteractor>();
        if (interactor == null) return;

        foreach (TroopGroup group in interactor.MyGroups)
        {
            if (group == null) continue;

            foreach (Troop troop in group.Units)
            {
                if (troop == null || !troop.IsSpawned || troop.Type != upgrade.TroopType)
                    continue;

                HandleTroopUpgrade(troop, upgrade);
            }
        }
    }

    public void AddBoost(Building building)
    {
        if (building == null || research == null)
            return;

        foreach (ResearchDefinition researchDefinition in research.unlockedResearches)
        {
            if (researchDefinition == null || researchDefinition.Upgrades == null)
                continue;

            foreach (UpgradeDefinition upgrade in researchDefinition.Upgrades)
            {
                if (upgrade == null ||
                    upgrade.TargetType != UpgradeTargetType.Building ||
                    upgrade.BuildingType != building.Type)
                    continue;

                // Rychlost výroby se nedává při spawnu, ale až po dostavění (ApplyProductionSpeed).
                if (upgrade.StatType == UpgradeStatType.ProductionSpeed)
                    continue;

                Debug.Log($"Aplikuji {GetUpgradeName(upgrade)}", building);
                if (upgrade.BuildingTierUpgrade)
                    building.UpgradeBuilding(upgrade.BuildingUpgradeTier);
                HandleBuildingUpgrade(building, upgrade);
            }
        }
    }

    private void HandleBuildingUpgrade(Building building, UpgradeDefinition upgrade)
    {
        float value = upgrade.Value;
        if (upgrade.ValueType == UpgradeValueType.Percentage)
            value /= 100f;

        switch (upgrade.StatType)
        {
            case UpgradeStatType.MaxHealth:
                int oldMaxHealth = building.MaxHealth;
                building.MaxHealth = upgrade.ValueType == UpgradeValueType.Flat
                    ? oldMaxHealth + Mathf.RoundToInt(value)
                    : Mathf.RoundToInt(oldMaxHealth * (1f + value));

                if (building.IsServer)
                    building.Health.Value += building.MaxHealth - oldMaxHealth;
                break;

            case UpgradeStatType.Damage:
                building.Damage = upgrade.ValueType == UpgradeValueType.Flat
                    ? building.Damage + Mathf.RoundToInt(value)
                    : Mathf.RoundToInt(building.Damage * (1f + value));
                break;

            case UpgradeStatType.AttackRange:
                building.AttackRange = upgrade.ValueType == UpgradeValueType.Flat
                    ? building.AttackRange + value
                    : building.AttackRange * (1f + value);
                break;

            case UpgradeStatType.AttackSpeed:
                building.AttackSpeed = upgrade.ValueType == UpgradeValueType.Flat
                    ? building.AttackSpeed + value
                    : building.AttackSpeed * (1f + value);
                break;

            case UpgradeStatType.SightRange:
                building.SightRange = upgrade.ValueType == UpgradeValueType.Flat
                    ? building.SightRange + value
                    : building.SightRange * (1f + value);
                break;

            // ProductionSpeed tu záměrně není – řeší se po dostavění v ApplyProductionSpeed.
        }
    }

    /// <summary>
    /// Zvýší rychlost výroby (Corium za sekundu) u továrny s BuildingSpawnerem.
    /// </summary>
    private void UpgradeProductionSpeed(Building building, UpgradeDefinition upgrade, float value)
    {
        BuildingSpawner spawner = building.GetComponent<BuildingSpawner>();
        if (spawner == null)
        {
            Debug.LogWarning($"[TechResolver] Budova {building.name} nemá BuildingSpawner, rychlost výroby nejde zvýšit.", building);
            return;
        }

        if (upgrade.ValueType == UpgradeValueType.Flat)
            spawner.coriumPerSecond = spawner.coriumPerSecond + Mathf.RoundToInt(value);
        else
            spawner.coriumPerSecond = Mathf.RoundToInt(spawner.coriumPerSecond * (1f + value));

        Debug.Log($"[TechResolver] {building.name} teď vyrábí rychlostí {spawner.coriumPerSecond} Coria/s.", building);
    }

    /// <summary>
    /// Volá budova po dostavění. Projde vyzkoumané výzkumy hráče a z jejich
    /// upgradů použije ty, které zvyšují rychlost výroby právě tohoto typu budovy.
    /// </summary>
    public void ApplyProductionSpeed(Building building)
    {
        if (!IsServer || building == null || research == null) return;

        foreach (ResearchDefinition researchDefinition in research.unlockedResearches)
        {
            if (researchDefinition == null || researchDefinition.Upgrades == null)
                continue;

            foreach (UpgradeDefinition upgrade in researchDefinition.Upgrades)
            {
                if (upgrade == null ||
                    upgrade.TargetType != UpgradeTargetType.Building ||
                    upgrade.StatType != UpgradeStatType.ProductionSpeed ||
                    upgrade.BuildingType != building.Type)
                    continue;

                float value = upgrade.Value;
                if (upgrade.ValueType == UpgradeValueType.Percentage)
                    value /= 100f;

                UpgradeProductionSpeed(building, upgrade, value);
            }
        }
    }

    /// <summary>
    /// Po dokončení výzkumu zrychlí výrobu u už dostavěných budov hráče.
    /// Rozestavěné budovy ho dostanou samy po dostavění (ApplyProductionSpeed).
    /// </summary>
    public void ApplyProductionSpeedToExistingBuildings(UpgradeDefinition upgrade)
    {
        if (!IsServer || upgrade == null) return;

        BuildingInteractor interactor = GetComponent<BuildingInteractor>();
        if (interactor == null) return;

        foreach (Building building in interactor.MyBuildings)
        {
            if (building == null || building.Type != upgrade.BuildingType)
                continue;

            // Rozestavěná budova si upgrade vezme sama, až se dostaví.
            if (!building.IsConstructionComplete.Value)
                continue;

            float value = upgrade.Value;
            if (upgrade.ValueType == UpgradeValueType.Percentage)
                value /= 100f;

            UpgradeProductionSpeed(building, upgrade, value);
        }
    }

    private static string GetUpgradeName(UpgradeDefinition upgrade)
    {
        return string.IsNullOrWhiteSpace(upgrade.DisplayName)
            ? upgrade.name
            : upgrade.DisplayName;
    }

}
