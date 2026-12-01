using System.Collections.Generic;
using UnityEngine;

/// <summary>Ovládá zamčení a odemčení tlačítek budov v menu.</summary>
public class BuildingMenuUI : MonoBehaviour
{
    [SerializeField] private List<BuildingSpawnButton> buildingSpawns = new List<BuildingSpawnButton>();

    private void Awake()
    {
        RefreshButtons();
    }

    /// <summary>Odemkne v menu všechna tlačítka odpovídající typu budovy.</summary>
    public void UnlockBuilding(Building.BuildingType buildingType)
    {
        if (buildingSpawns == null)
            return;

        foreach (BuildingSpawnButton spawnButton in buildingSpawns)
        {
            if (spawnButton != null && spawnButton.buildingType == buildingType)
                spawnButton.Unlock();
        }
    }

    public void LockBuilding(Building.BuildingType buildingType)
    {
        if (buildingSpawns == null)
            return;

        foreach (BuildingSpawnButton spawnButton in buildingSpawns)
        {
            if (spawnButton != null && spawnButton.buildingType == buildingType)
                spawnButton.Lock();
        }
    }

    private void RefreshButtons()
    {
        if (buildingSpawns == null)
            return;

        foreach (BuildingSpawnButton spawnButton in buildingSpawns)
        {
            if (spawnButton != null)
            {
                if (spawnButton.unlocked)
                    spawnButton.Unlock();
                else
                    spawnButton.Lock();
            }
        }
    }
}
