using Unity.Netcode;
using UnityEngine;

public class BuildingMaterial : NetworkBehaviour
{
    // zelená = AI, modrá = lokální hráč,
    // červená = protihráč, žlutá = další hráč

    [SerializeField] public GameObject model;
    [SerializeField] Material red;
    [SerializeField] Material green;
    [SerializeField] Material orange;
    [SerializeField] Material blue;

    private Renderer[] modelRenderers;
    private Vector3 normalLocalPosition;
    private float modelHeight;
    private bool modelBuildDataInitialized;

    public override void OnNetworkSpawn()
    {
        Building building = GetComponent<Building>();
        if (building != null && building.IsAi)
        {
            // AI budova je vždy zelená (host ji sice vlastní, ale není jeho)
            ApplyMaterial(false, 0);
            return;
        }

        // Barvu nesmíme brát podle ID vlastníka – host má ID 0, a to je
        // v přepínači zelená (AI). Každý nepřítel-hráč je proto červený (ID 1).
        if (IsOwner)
            ApplyMaterial(true, (int)OwnerClientId);
        else
            ApplyMaterial(false, 1);
    }

    void Start()
    {
        InitializeModelBuildData();
    }

    /// <summary>
    /// Změří výšku modelu. Musí proběhnout dřív, než se model skryje v mlze války,
    /// protože skrytý model má nulovou velikost.
    /// </summary>
    public void InitializeModelBuildData()
    {
        if (modelBuildDataInitialized) return;
        if (model == null)
            {
                Debug.LogWarning("[BuildingMaterial] Nemá žádný model");
                return;
            }

        normalLocalPosition = model.transform.localPosition;
        modelRenderers = model.GetComponentsInChildren<Renderer>(true);

        if (modelRenderers.Length == 0)
        {
            Debug.LogWarning("[BuildingMaterial] Model nemá žádný Renderer, nelze zjistit jeho výšku.", model);
            modelBuildDataInitialized = true;
            return;
        }

        // Bounds je ohraničující krabice kolem Rendereru. Začneme první krabicí
        // a postupně ji rozšíříme tak, aby zahrnovala všechny části modelu.
        Bounds modelBounds = modelRenderers[0].bounds;
        for (int i = 1; i < modelRenderers.Length; i++)
        {
            if (modelRenderers[i] != null)
                modelBounds.Encapsulate(modelRenderers[i].bounds);
        }

        // size.y je celková výška této krabice ve světových jednotkách.
        modelHeight = modelBounds.size.y;
        modelBuildDataInitialized = true;
        Debug.Log($"[BuildingMaterial] Proběhla inicializace build data modelu");
    }

    /// <summary>
    /// Nastaví, jaká část výšky modelu má být nad zemí.
    /// 100 = běžná poloha, 50 = polovina modelu pod zemí.
    /// </summary>
    [ClientRpc]
    public void SetBuildPercentClientRpc(int percent)
    {
        if (model == null)
            {
                Debug.Log($"[BuildingMaterial] Nemá žádný přiřazený model");
                return;
            }

        InitializeModelBuildData();
        if (modelHeight <= 0f)
            {
                Debug.Log($"[BuildingMaterial] Výška modelu je menší než nebo stejná než 0");
                return;
            }

        percent = Mathf.Clamp(percent, 0, 100);
        float fractionAboveGround = percent / 100f;
        float distanceToLower = modelHeight * (1f - fractionAboveGround);

        // Používáme původní pozici, aby se posun při opakovaném volání nesčítal.
        model.transform.localPosition = normalLocalPosition + Vector3.down * distanceToLower;
        Debug.Log($"[BuildingMaterial] Výška modelu nad zemí nastavena na {percent} procent");
    }

    // Ghost není síťový objekt, proto ho inicializuje placement controller přímo.
    public void ApplyMaterial(bool isOwner, int id)
    {
        if (model == null)
        {
            Debug.LogError(
                "BuildingModelSpawn: Není přiřazen model!",
                this
            );
            return;
        }

        if (modelRenderers == null || modelRenderers.Length == 0)
        {
            modelRenderers = model.GetComponentsInChildren<Renderer>(true);

            if (modelRenderers.Length == 0)
            {
                Renderer mainRenderer = model.GetComponent<Renderer>();

                if (mainRenderer != null)
                {
                    modelRenderers = new Renderer[] { mainRenderer };
                }
            }
        }

        if (modelRenderers.Length == 0)
        {
            Debug.LogError(
                "BuildingModelSpawn: Model nemá žádný Renderer!",
                model
            );
            return;
        }

        Material selectedMaterial = null;

        if (isOwner)
        {
            selectedMaterial = blue;
        }
        else
        {
            switch (id)
            {
                case 1:
                    selectedMaterial = red;
                    break;

                case 0:
                    selectedMaterial = green;
                    break;

                case 2:
                    selectedMaterial = orange;
                    break;
            }
        }

        if (selectedMaterial == null)
        {
            Debug.LogWarning(
                $"BuildingModelSpawn: Pro hráče s ID {id} není přiřazen materiál.",
                this
            );
            return;
        }

        foreach (Renderer modelRenderer in modelRenderers)
        {
            if (modelRenderer != null)
            {
                Material[] materials = modelRenderer.materials;

                for (int i = 0; i < materials.Length; i++)
                {
                    materials[i] = selectedMaterial;
                }

                modelRenderer.materials = materials;
            }
        }
    }

    void Update()
    {

    }
}
