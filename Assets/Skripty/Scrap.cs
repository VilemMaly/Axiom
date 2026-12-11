using Unity.Netcode;
using UnityEngine;

public class Scrap : Resource
{
    public GameObject visual;
    public ResourceManager resourceManager;

    [Header("Rozbitý model")]
    [Tooltip("Kořen rozbitého modelu (kousky s Rigidbody). Prázdné = obyčejný šrot, nic se nerozletí.")]
    [SerializeField] private Transform brokenModel;
    [Tooltip("Jak silně se kousky rozletí do stran (náhodný směr).")]
    [SerializeField] private float sideForce = 4f;
    [Tooltip("Jak silně kousky vyskočí nahoru.")]
    [SerializeField] private float upForce = 3f;
    [Tooltip("Jak moc se kousky při rozletu roztočí.")]
    [SerializeField] private float spinForce = 3f;
    [Tooltip("Za kolik sekund kousky zamrznou (vypne se fyzika, ušetří výkon).")]
    [SerializeField] private float settleTime = 5f;

    [Header("Barvy týmů (stejné jako u původního modelu)")]
    [SerializeField] private Material red;
    [SerializeField] private Material green;
    [SerializeField] private Material orange;
    [SerializeField] private Material blue;

    // Šrot z AI jednotky/budovy má zelenou barvu. Nastavuje jen server.
    public NetworkVariable<bool> FromAi = new(false, writePerm: NetworkVariableWritePermission.Server);

    private Rigidbody[] pieces;
    private float settleTimer;
    private bool settled = true;

    public override ResourceType Type
    {
        get { return ResourceType.Scrap; }
    }

    /// <summary>
    /// Má tenhle šrot rozbitý model? Podle toho SpawnScrap pozná,
    /// jestli ho má postavit přesně na místo původního objektu.
    /// </summary>
    public bool HasBrokenModel()
    {
        return brokenModel != null;
    }

    public override void DepleteResource(Troop harvester, int amount)
    {
        if (!IsServer || Depleted || amount <= 0 || harvester is not Cargo cargo)
            return;

        int actualAmount = Mathf.Min(amount, CoriumAmount.Value);
        if (actualAmount <= 0)
            return;

        CoriumAmount.Value -= actualAmount;
        cargo.AddToCargo(actualAmount);

        if (CoriumAmount.Value <= 0)
        {
            DepleteAnimationClientRpc();

            // Odregistrovat jen na serveru – resourceManager se nastavuje jen tady
            if (resourceManager != null)
                resourceManager.UnRegisterScrap(this);

            // Síťový objekt musí zničit server přes Despawn, klientům zmizí sám
            GetComponent<NetworkObject>().Despawn();
        }
    }

    public void setCoriumAmount(int coriumAmount)
    {
        if(!IsServer)
            return;
        CoriumAmount.Value = coriumAmount;
        MaxCoriumAmount.Value = coriumAmount;
    }

    public void SetFromAi(bool fromAi)
    {
        if (!IsServer)
            return;
        FromAi.Value = fromAi;
    }

    public override void OnNetworkSpawn()
    {
        Debug.Log($"[Scrap] Scrap spawn s {CoriumAmount.Value} hodnotou");

        if (brokenModel == null)
            return;

        // Barva se může dozvědět až chvíli po spawnu, proto i OnValueChanged
        FromAi.OnValueChanged += OnFromAiChanged;

        MoveRootToGround();
        ApplyTeamColor();
        Explode();
    }

    public override void OnNetworkDespawn()
    {
        FromAi.OnValueChanged -= OnFromAiChanged;
    }

    private void OnFromAiChanged(bool previousValue, bool newValue)
    {
        ApplyTeamColor();
    }

    /// <summary>
    /// Šrot se spawne přesně na místě původního objektu (i ve vzduchu u letadel).
    /// Kousky tam mají zůstat, ale samotný šrot (kolider pro sběr) má ležet na zemi.
    /// Počítá si to každý hráč sám, ze stejných dat mu vyjde stejné místo.
    /// </summary>
    private void MoveRootToGround()
    {
        Vector3 modelPosition = brokenModel.position;
        Quaternion modelRotation = brokenModel.rotation;

        if (Physics.Raycast(transform.position + Vector3.up * 5f, Vector3.down, out RaycastHit groundHit, 200f, LayerMask.GetMask("Ground")))
        {
            transform.position = groundHit.point;
        }

        brokenModel.position = modelPosition;
        brokenModel.rotation = modelRotation;
    }

    /// <summary>
    /// Přebarví kousky stejně jako TroopMaterial/BuildingMaterial původní model:
    /// AI = zelená, vlastní = modrá, nepřítel = červená.
    /// Vnitřek zlomu (materiál "Fracture_inside") zůstává.
    /// </summary>
    private void ApplyTeamColor()
    {
        Material teamMaterial;
        if (FromAi.Value)
            teamMaterial = green;
        else if (IsOwner)
            teamMaterial = blue;
        else
            teamMaterial = red;

        if (teamMaterial == null)
            return;

        Renderer[] renderers = brokenModel.GetComponentsInChildren<Renderer>(true);
        foreach (Renderer pieceRenderer in renderers)
        {
            Material[] materials = pieceRenderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                if (materials[i] != null && materials[i].name.Contains("Fracture_inside"))
                    continue;
                materials[i] = teamMaterial;
            }
            pieceRenderer.sharedMaterials = materials;
        }
    }

    /// <summary>
    /// Každý kousek dostane náhodný směr do strany, trochu nahoru a roztočí se.
    /// Je to jen efekt – každý hráč ho má trochu jiný, na hru to nemá vliv.
    /// </summary>
    private void Explode()
    {
        pieces = brokenModel.GetComponentsInChildren<Rigidbody>();

        // Kousky nesmí narážet do kolideru samotného šrotu, jinak by je vystřelil ven
        Collider rootCollider = GetComponent<Collider>();

        // Kousky jsou jen efekt: nesmí narážet do jednotek ani budov.
        // Jinak by je jednotky odkopávaly, kousek by zamrzl ve vzduchu na projíždějícím
        // tanku a na klientovi by je ještě nezničený model budovy/jednotky vystřelil pryč.
        LayerMask ignoredLayers = LayerMask.GetMask("Troop", "Building");

        foreach (Rigidbody piece in pieces)
        {
            piece.excludeLayers = ignoredLayers;

            if (rootCollider != null)
            {
                Collider pieceCollider = piece.GetComponent<Collider>();
                if (pieceCollider != null)
                    Physics.IgnoreCollision(rootCollider, pieceCollider);
            }

            piece.isKinematic = false;

            Vector2 randomDirection = Random.insideUnitCircle.normalized;
            Vector3 force = new Vector3(randomDirection.x, 0f, randomDirection.y) * sideForce;
            force.y = upForce * Random.Range(0.5f, 1f);

            piece.AddForce(force, ForceMode.VelocityChange);
            piece.AddTorque(Random.insideUnitSphere * spinForce, ForceMode.VelocityChange);
        }

        settleTimer = settleTime;
        settled = false;
    }

    private void Update()
    {
        if (settled)
            return;

        settleTimer -= Time.deltaTime;
        if (settleTimer <= 0f)
            Settle();
    }

    /// <summary>
    /// Kousky dopadly – vypneme jim fyziku a kolider šrotu roztáhneme
    /// přes všechny kousky, ať jde šrot vybrat kliknutím kamkoliv.
    /// </summary>
    private void Settle()
    {
        settled = true;

        foreach (Rigidbody piece in pieces)
        {
            if (piece != null)
                piece.isKinematic = true;
        }

        FitColliderToPieces();
    }

    private void FitColliderToPieces()
    {
        BoxCollider box = GetComponent<BoxCollider>();
        if (box == null)
            return;

        Renderer[] renderers = brokenModel.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0)
            return;

        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        // Bounds jsou ve světových souřadnicích, kolider potřebuje lokální
        box.center = transform.InverseTransformPoint(bounds.center);
        box.size = new Vector3(
            bounds.size.x / transform.lossyScale.x,
            bounds.size.y / transform.lossyScale.y,
            bounds.size.z / transform.lossyScale.z);
    }

    [ClientRpc]
    public override void DepleteAnimationClientRpc()
    {
        // Sem případně animace vyčerpání šrotu.
        // Neodregistrovávat ani neničit tady: na klientovi je resourceManager null
        // (dřív to házelo NullReferenceException) a klient nesmí ničit síťový objekt.
    }
}
