using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Staví ve světě vlajky na místa, kam hráč poslal skupinu.
/// Vlajky nejsou síťové objekty – vidí je jen hráč, který rozkaz zadal.
/// Dej na Player vedle TroopUIController.
/// </summary>
public class OrderFlags : MonoBehaviour
{
    [Header("Vlajka")]
    [Tooltip("Prefab vlajky (Prefaby/Vlajka).")]
    [SerializeField] private GameObject flagPrefab;
    [Tooltip("Index materiálu látky na modelu vlajky (0 = kovová tyč, 1 = látka).")]
    [SerializeField] private int clothMaterialIndex = 1;

    [Header("Barva látky podle rozkazu")]
    [SerializeField] private Material defendMaterial;
    [SerializeField] private Material attackMaterial;
    [SerializeField] private Material harvestMaterial;
    [SerializeField] private Material patrolMaterial;

    // Vlajky každé skupiny – při novém rozkazu se staré smažou
    private Dictionary<TroopGroup, List<GameObject>> flagsByGroup = new Dictionary<TroopGroup, List<GameObject>>();

    /// <summary>Modrá vlajka na místě obrany.</summary>
    public void ShowDefendFlag(TroopGroup group, Vector3 position)
    {
        ClearFlags(group);
        SpawnFlag(group, position, defendMaterial);
    }

    /// <summary>Červená vlajka na místě útoku.</summary>
    public void ShowAttackFlag(TroopGroup group, Vector3 position)
    {
        ClearFlags(group);
        SpawnFlag(group, position, attackMaterial);
    }

    /// <summary>Dvě zelené vlajky: místo těžby a místo vykládání.</summary>
    public void ShowHarvestFlags(TroopGroup group, Vector3 harvestPoint, Vector3 depositPoint)
    {
        ClearFlags(group);
        SpawnFlag(group, harvestPoint, harvestMaterial);
        SpawnFlag(group, depositPoint, harvestMaterial);
    }

    /// <summary>Dvě žluté vlajky: začátek a konec hlídky.</summary>
    public void ShowPatrolFlags(TroopGroup group, Vector3 start, Vector3 end)
    {
        ClearFlags(group);
        SpawnFlag(group, start, patrolMaterial);
        SpawnFlag(group, end, patrolMaterial);
    }

    /// <summary>Smaže všechny vlajky skupiny (např. průzkum žádnou vlajku nemá).</summary>
    public void ClearFlags(TroopGroup group)
    {
        if (group == null) return;
        if (!flagsByGroup.ContainsKey(group)) return;

        foreach (GameObject flag in flagsByGroup[group])
        {
            if (flag != null) Destroy(flag);
        }
        flagsByGroup.Remove(group);
    }

    // Postaví jednu vlajku na bod na terénu a obarví její látku
    private void SpawnFlag(TroopGroup group, Vector3 position, Material clothMaterial)
    {
        if (group == null) return;
        if (flagPrefab == null)
        {
            Debug.LogWarning("[OrderFlags] Není nastavený prefab vlajky", this);
            return;
        }

        GameObject flag = Instantiate(flagPrefab, position, Quaternion.identity);
        SetClothMaterial(flag, clothMaterial);

        if (!flagsByGroup.ContainsKey(group)) flagsByGroup[group] = new List<GameObject>();
        flagsByGroup[group].Add(flag);
    }

    // Vymění materiál látky, kovovou tyč nechá být
    private void SetClothMaterial(GameObject flag, Material clothMaterial)
    {
        if (clothMaterial == null) return;

        Renderer flagRenderer = flag.GetComponentInChildren<Renderer>();
        if (flagRenderer == null) return;

        Material[] materials = flagRenderer.sharedMaterials;
        if (clothMaterialIndex < 0 || clothMaterialIndex >= materials.Length) return;

        materials[clothMaterialIndex] = clothMaterial;
        flagRenderer.sharedMaterials = materials;
    }

    private void OnDestroy()
    {
        // Hráč zmizel (odpojení, konec hry) – vlajky po něm ve scéně nenecháme
        foreach (List<GameObject> flags in flagsByGroup.Values)
        {
            foreach (GameObject flag in flags)
            {
                if (flag != null) Destroy(flag);
            }
        }
        flagsByGroup.Clear();
    }
}
