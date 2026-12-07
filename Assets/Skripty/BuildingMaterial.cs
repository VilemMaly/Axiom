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

    [Header("Animace stavění")]
    [Tooltip("Kolik procent výšky model vyjede za sekundu. Menší číslo = pomalejší, plynulejší stavba.")]
    [SerializeField] private float riseSpeedPercent = 20f;
    [Tooltip("Jak moc se model při vyjíždění třese do stran (ve světových jednotkách).")]
    [SerializeField] private float shakeStrength = 0.06f;
    [Tooltip("O kolik se model na konci stavby krátce zvětší (0.06 = o 6 %).")]
    [SerializeField] private float finishPopScale = 0.06f;
    [Tooltip("Jak dlouho trvá poskočení na konci stavby.")]
    [SerializeField] private float finishPopDuration = 0.35f;

    private Renderer[] modelRenderers;
    private Vector3 normalLocalPosition;
    private Vector3 normalLocalScale;
    private float modelHeight;
    private bool modelBuildDataInitialized;

    // Procenta, která poslal server, a procenta, která jsou právě vidět
    private bool hasBuildPercent;
    private float targetPercent = 100f;
    private float shownPercent = 100f;
    private float popTimer = -1f;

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
        normalLocalScale = model.transform.localScale;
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
        targetPercent = percent;

        // První hodnota (právě položená nebo už hotová budova) se nastaví hned, bez animace
        if (!hasBuildPercent)
        {
            hasBuildPercent = true;
            shownPercent = percent;
            ApplyModelHeight(shownPercent, 0f);
        }
    }

    /// <summary>
    /// Plynule posouvá model nahoru k procentům, která poslal server.
    /// Jen vzhled – o postupu stavby dál rozhoduje server.
    /// </summary>
    private void Update()
    {
        if (model == null || !hasBuildPercent || modelHeight <= 0f) return;

        if (shownPercent < targetPercent)
        {
            shownPercent = Mathf.MoveTowards(shownPercent, targetPercent, riseSpeedPercent * Time.deltaTime);

            // Při vyjíždění se model lehce třese, jako by se stavěl
            float shake = Mathf.Sin(Time.time * 45f) * shakeStrength;
            ApplyModelHeight(shownPercent, shake);

            // Dojel nahoru – spustíme poskočení
            if (shownPercent >= 100f)
            {
                ApplyModelHeight(100f, 0f);
                popTimer = 0f;
            }
        }
        else if (shownPercent > targetPercent)
        {
            // Pokles (např. oprava hodnoty ze serveru) bez animace
            shownPercent = targetPercent;
            ApplyModelHeight(shownPercent, 0f);
        }

        UpdateFinishPop();
    }

    /// <summary>
    /// Posune model tak, aby daná část jeho výšky byla nad zemí.
    /// </summary>
    private void ApplyModelHeight(float percent, float sideOffset)
    {
        float distanceToLower = modelHeight * (1f - percent / 100f);

        // Používáme původní pozici, aby se posun při opakovaném volání nesčítal.
        model.transform.localPosition = normalLocalPosition + Vector3.down * distanceToLower + Vector3.right * sideOffset;
    }

    /// <summary>
    /// Na konci stavby se model krátce zvětší a vrátí zpátky.
    /// </summary>
    private void UpdateFinishPop()
    {
        if (popTimer < 0f) return;

        popTimer += Time.deltaTime;
        float t = Mathf.Clamp01(popTimer / finishPopDuration);
        // Sinus jde 0 -> 1 -> 0, takže model naroste a zase se vrátí
        float grow = Mathf.Sin(t * Mathf.PI) * finishPopScale;
        model.transform.localScale = normalLocalScale * (1f + grow);

        if (t >= 1f)
        {
            model.transform.localScale = normalLocalScale;
            popTimer = -1f;
        }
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
}
