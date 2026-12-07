using UnityEngine;
using UnityEngine.AI;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Zobrazí 3D model (prefab) v UI. Vlastní kamera vidí jen tento model
/// a kreslí ho do RenderTexture, kterou ukazuje RawImage.
/// Model se pomalu otáčí, myší ho jde natočit do stran i nahoru/dolů
/// a po puštění myši se vrátí zpět do původního úhlu.
/// </summary>
[RequireComponent(typeof(RawImage))]
public class ModelPreview : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    [Header("Scéna náhledu")]
    [Tooltip("Vrstva (0-31), na kterou se model dá. Kamera náhledu vidí jen tuhle vrstvu.")]
    [SerializeField] private int previewLayer = 31;
    [Tooltip("Místo ve světě, kam se model schová, aby ho neviděla herní kamera.")]
    [SerializeField] private Vector3 stagePosition = new Vector3(0f, -1000f, 0f);
    [Tooltip("Šířka obrázku náhledu v pixelech. Výška se dopočítá podle velikosti RawImage.")]
    [SerializeField] private int textureSize = 512;
    [Tooltip("Barva pozadí. Alfa 0 = průhledné pozadí.")]
    [SerializeField] private Color backgroundColor = new Color(0f, 0f, 0f, 0f);

    [Header("Kamera")]
    [Tooltip("O kolik stupňů se kamera dívá na model shora.")]
    [SerializeField] private float cameraPitch = 15f;
    [Tooltip("Čím větší číslo, tím dál je kamera od modelu.")]
    [SerializeField] private float distanceMultiplier = 1.1f;

    [Header("Světlo")]
    [Tooltip("Barva slabého světla nad modelem, aby model nebyl tmavý.")]
    [SerializeField] private Color lightColor = new Color(1f, 0.97f, 0.9f);
    [Tooltip("Síla světla nad modelem.")]
    [SerializeField] private float lightIntensity = 2.5f;

    [Header("Otáčení")]
    [Tooltip("Rychlost samovolného otáčení (stupně za sekundu).")]
    [SerializeField] private float autoRotateSpeed = 20f;
    [Tooltip("Jak moc se model otočí při tažení myší.")]
    [SerializeField] private float dragSpeed = 0.4f;
    [Tooltip("Maximální náklon nahoru/dolů (stupně).")]
    [SerializeField] private float maxTilt = 60f;
    [Tooltip("Jak rychle se model po puštění myši vrací do původního úhlu.")]
    [SerializeField] private float returnSpeed = 5f;

    private RawImage rawImage;
    private RenderTexture renderTexture;
    private GameObject stage;
    private Transform pivot;
    private Camera previewCamera;
    private Light previewLight;

    private GameObject currentModel;
    private GameObject currentPrefab;

    // Úhel samovolného otáčení.
    private float autoYaw;
    // Natočení myší, po puštění se vrací k nule.
    private float dragYaw;
    private float tilt;
    private bool dragging;

    /// <summary>
    /// Ukáže daný prefab. Když je prefab null, náhled se schová.
    /// </summary>
    public void Show(GameObject prefab)
    {
        if (prefab == null)
        {
            Hide();
            return;
        }

        if (previewCamera == null)
            CreateStage();

        gameObject.SetActive(true);

        // Stejný model už ukazujeme, nebudeme ho vytvářet znovu.
        if (prefab == currentPrefab && currentModel != null)
            return;

        RemoveModel();
        currentModel = CreateModelCopy(prefab);
        currentPrefab = prefab;

        autoYaw = 0f;
        dragYaw = 0f;
        tilt = 0f;
        dragging = false;

        previewCamera.enabled = isActiveAndEnabled;
    }

    /// <summary>
    /// Schová náhled a smaže model.
    /// </summary>
    public void Hide()
    {
        RemoveModel();
        if (previewCamera != null) previewCamera.enabled = false;
        gameObject.SetActive(false);
    }

    private void OnEnable()
    {
        // Kamera kreslí jen když je náhled vidět, jinak zbytečně zatěžuje hru.
        if (previewCamera != null && currentModel != null)
            previewCamera.enabled = true;
    }

    private void OnDisable()
    {
        if (previewCamera != null)
            previewCamera.enabled = false;
        dragging = false;
    }

    private void OnDestroy()
    {
        if (stage != null)
            Destroy(stage);

        if (renderTexture != null)
        {
            renderTexture.Release();
            Destroy(renderTexture);
        }
    }

    private void Update()
    {
        if (currentModel == null)
            return;

        // unscaledDeltaTime, aby se model točil i když je hra pozastavená.
        float delta = Time.unscaledDeltaTime;

        if (!dragging)
        {
            autoYaw += autoRotateSpeed * delta;
            dragYaw = Mathf.Lerp(dragYaw, 0f, returnSpeed * delta);
            tilt = Mathf.Lerp(tilt, 0f, returnSpeed * delta);
        }

        // Náklon jde kolem vodorovné osy kamery, otáčení kolem svislé osy.
        Quaternion tiltRotation = Quaternion.AngleAxis(tilt, previewCamera.transform.right);
        Quaternion yawRotation = Quaternion.AngleAxis(autoYaw + dragYaw, Vector3.up);
        pivot.rotation = tiltRotation * yawRotation;
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        dragging = true;
    }

    public void OnDrag(PointerEventData eventData)
    {
        dragYaw -= eventData.delta.x * dragSpeed;
        tilt += eventData.delta.y * dragSpeed;
        tilt = Mathf.Clamp(tilt, -maxTilt, maxTilt);
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        dragging = false;
    }

    /// <summary>
    /// Vytvoří schované místo ve světě s kamerou a RenderTexture.
    /// </summary>
    private void CreateStage()
    {
        rawImage = GetComponent<RawImage>();

        stage = new GameObject("ModelPreviewStage");
        stage.transform.position = stagePosition;

        GameObject pivotObject = new GameObject("Pivot");
        pivot = pivotObject.transform;
        pivot.SetParent(stage.transform, false);

        GameObject cameraObject = new GameObject("PreviewCamera");
        cameraObject.transform.SetParent(stage.transform, false);
        previewCamera = cameraObject.AddComponent<Camera>();
        previewCamera.clearFlags = CameraClearFlags.SolidColor;
        previewCamera.backgroundColor = backgroundColor;
        previewCamera.cullingMask = 1 << previewLayer;
        previewCamera.nearClipPlane = 0.01f;
        previewCamera.farClipPlane = 1000f;
        previewCamera.enabled = false;

        // Bodové světlo nad modelem. Náhled je daleko pod mapou, takže herní scénu neosvítí.
        GameObject lightObject = new GameObject("PreviewLight");
        lightObject.transform.SetParent(stage.transform, false);
        previewLight = lightObject.AddComponent<Light>();
        previewLight.type = LightType.Point;
        previewLight.color = lightColor;
        previewLight.intensity = lightIntensity;
        previewLight.shadows = LightShadows.None;

        // Obrázek má stejný poměr stran jako RawImage, aby se model neroztáhl.
        int width = textureSize;
        int height = textureSize;
        Rect rect = rawImage.rectTransform.rect;
        if (rect.width > 0f && rect.height > 0f)
            height = Mathf.RoundToInt(textureSize * rect.height / rect.width);

        renderTexture = new RenderTexture(width, height, 16);
        previewCamera.targetTexture = renderTexture;
        rawImage.texture = renderTexture;
    }

    /// <summary>
    /// Vytvoří kopii prefabu jen pro zobrazení (bez herních skriptů)
    /// a nastaví kameru tak, aby byl celý vidět.
    /// </summary>
    private GameObject CreateModelCopy(GameObject prefab)
    {
        pivot.rotation = Quaternion.identity;

        // Kopii vytvoříme pod vypnutým objektem, aby se nespustily herní
        // skripty (Awake, Start, síťová logika).
        GameObject holder = new GameObject("ModelHolder");
        holder.SetActive(false);
        holder.transform.SetParent(pivot, false);

        GameObject model = Instantiate(prefab, holder.transform);
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;

        RemoveGameplayComponents(model);
        SetLayer(model.transform);

        holder.SetActive(true);

        // Posuneme model tak, aby se otáčel kolem svého středu.
        Bounds bounds = GetBounds(model);
        model.transform.position += pivot.position - bounds.center;

        PlaceCamera(bounds);
        return holder;
    }

    /// <summary>
    /// Smaže herní skripty a vypne věci, které v náhledu nemají co dělat.
    /// Animator a renderery zůstanou, takže model vypadá stejně jako ve hře.
    /// </summary>
    private void RemoveGameplayComponents(GameObject model)
    {
        // Mažeme odzadu: skript, který jiný skript potřebuje (RequireComponent),
        // bývá v seznamu dřív, takže se smaže až po tom, kdo ho potřebuje.
        MonoBehaviour[] scripts = model.GetComponentsInChildren<MonoBehaviour>(true);
        for (int i = scripts.Length - 1; i >= 0; i--)
        {
            DestroyImmediate(scripts[i]);
        }

        NavMeshAgent[] agents = model.GetComponentsInChildren<NavMeshAgent>(true);
        foreach (NavMeshAgent agent in agents)
            agent.enabled = false;

        Collider[] colliders = model.GetComponentsInChildren<Collider>(true);
        foreach (Collider modelCollider in colliders)
            modelCollider.enabled = false;

        // Ukazatele zdraví apod. v náhledu nechceme.
        Canvas[] canvases = model.GetComponentsInChildren<Canvas>(true);
        foreach (Canvas canvas in canvases)
            canvas.enabled = false;
    }

    private void SetLayer(Transform target)
    {
        target.gameObject.layer = previewLayer;
        foreach (Transform child in target)
            SetLayer(child);
    }

    private Bounds GetBounds(GameObject model)
    {
        Renderer[] renderers = model.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0)
            return new Bounds(model.transform.position, Vector3.one);

        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        return bounds;
    }

    /// <summary>
    /// Postaví kameru před model (na jeho přední stranu) tak, aby se celý vešel do obrazu.
    /// </summary>
    private void PlaceCamera(Bounds bounds)
    {
        float radius = bounds.extents.magnitude;
        if (radius < 0.01f) radius = 0.5f;

        float halfFov = previewCamera.fieldOfView * 0.5f * Mathf.Deg2Rad;
        float distance = radius / Mathf.Sin(halfFov) * distanceMultiplier;

        // Otočení o 180°, aby kamera koukala na přední stranu modelu.
        Quaternion rotation = Quaternion.Euler(cameraPitch, 180f, 0f);
        previewCamera.transform.rotation = rotation;
        previewCamera.transform.position = pivot.position - rotation * Vector3.forward * distance;

        PlaceLight(radius);
    }

    /// <summary>
    /// Dá světlo nad model, trochu ke kameře, ať je osvícená strana, na kterou se díváme.
    /// Dosah se řídí velikostí modelu, aby malé i velké modely byly osvícené stejně.
    /// </summary>
    private void PlaceLight(float radius)
    {
        Vector3 towardCamera = previewCamera.transform.position - pivot.position;
        towardCamera.y = 0f;
        towardCamera = towardCamera.normalized;

        previewLight.transform.position = pivot.position + Vector3.up * radius * 1.5f + towardCamera * radius;
        // Pojistka: náhled je 1000 jednotek pod mapou, světlo na mapu nikdy nesmí dosáhnout
        previewLight.range = Mathf.Min(radius * 6f, 200f);
    }

    private void RemoveModel()
    {
        if (currentModel != null)
            Destroy(currentModel);

        currentModel = null;
        currentPrefab = null;
    }
}
