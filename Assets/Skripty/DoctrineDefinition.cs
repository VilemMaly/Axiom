using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(
    fileName = "NewDoctrine",
    menuName = "Axiom/Technology/Doctrine Definition"
)]
public class DoctrineDefinition : ScriptableObject
{
    [Header("Basic Information")]
    [SerializeField] private string doctrineId;
    [SerializeField] private string displayName;
    [TextArea(2, 5)]
    [SerializeField] private string description;
    [SerializeField] private Sprite icon;

    [Tooltip("Volitelný 3D model. Když je vyplněný, inspektor ukáže místo ikony otáčející se model.")]
    [SerializeField] private GameObject previewPrefab;

    [Header("Doctrine")]
    [SerializeField] public DoctrineType doctrineType;

    [Header("Research")]
    [SerializeField] private List<ResearchDefinition> researches = new List<ResearchDefinition>();

    public string DoctrineId => doctrineId;
    public string DisplayName => displayName;
    public string Description => description;
    public Sprite Icon => icon;
    public GameObject PreviewPrefab => previewPrefab;
    public DoctrineType DoctrineType => doctrineType;
    public IReadOnlyList<ResearchDefinition> Researches => researches;
}

public enum DoctrineType
{
    Iron,
    Logistics,
    Energy,
    Defense,
    None,
    // Jen pro testování. V menu je skrytá, ukáže se klávesou * na numerické klávesnici.
    // Je až za None, aby se nezměnila čísla doktrín už uložených v assetech.
    Cheat
}