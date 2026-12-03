using UnityEngine;

[CreateAssetMenu(fileName = "NewInspectorData", menuName = "Axiom/Inspector Data")]
public class InspectorData : ScriptableObject
{
    [Header("Kategorie")]
    [Tooltip("Zaškrtni, pokud data patří jednotce.")]
    [SerializeField] private bool troop;
    [Tooltip("Zaškrtni, pokud data patří budově.")]
    [SerializeField] private bool budova;
    [Tooltip("Zaškrtni, pokud data patří surovině (krystal, scrap).")]
    [SerializeField] private bool surovina;

    [Header("Typ")]
    [SerializeField] private TroopType troopType;
    [SerializeField] private Building.BuildingType buildingType;
    [SerializeField] private ResourceType resourceType;

    [Header("Zobrazované informace")]
    [SerializeField] private Sprite icon;
    [SerializeField] private string displayName;
    [TextArea(3, 8)]
    [SerializeField] private string description;

    public bool Troop => troop;
    public bool Budova => budova;
    public bool Surovina => surovina;
    public TroopType TroopType => troopType;
    public Building.BuildingType BuildingType => buildingType;
    public ResourceType ResourceType => resourceType;
    public Sprite Icon => icon;
    public string DisplayName => displayName;
    public string Description => description;
}
