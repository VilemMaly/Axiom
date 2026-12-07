using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Netcode;
using Unity.VisualScripting;
using System.Collections;
/// <summary>
/// Edge-scrolling + akční ovládání kamery (RTS styl) + zoom ortografické kamery.
/// Skript patří na PRÁZDNÝ PARENT objekt, který se pohybuje.
/// Hlavní kamera je jeho child a do pole "Cílová kamera" se přiřadí z editoru.
/// Akce se mapují přes Input Action Asset (přetáhni konkrétní akce do polí níže).
/// Vyžaduje balíček "Input System" a
/// Project Settings > Player > Active Input Handling = "Input System Package (New)".
/// </summary>
[DisallowMultipleComponent]
public class CameraController : NetworkBehaviour
{
    [Header("Reference")]
    [Tooltip("Hlavní kamera (child tohoto objektu). Používá se pro určení směru pohybu a pro zoom.")]
    [SerializeField] private Camera cilovaKamera;
    [SerializeField] private AudioListener audioListener;
    [SerializeField] private BuildingPlacementController buildingPlacementController;

    [Header("Nastavení okraje obrazovky")]
    [Tooltip("Kolik pixelů od okraje obrazovky spustí posun kamery.")]
    [SerializeField, Min(0f)] private float hranicePixelu = 20f;
    [Tooltip("Zapnout/vypnout posun kamery přes okraj obrazovky myší.")]
    [SerializeField] private bool povolitEdgeScroll = true;

    [Header("Rychlost pohybu")]
    [Tooltip("Maximální rychlost pohybu kamery.")]
    [SerializeField, Min(0f)] private float maxRychlost = 20f;
    [Tooltip("Jak rychle kamera zrychluje na maximální rychlost.")]
    [SerializeField, Min(0f)] private float akcelerace = 40f;
    [Tooltip("Jak rychle kamera zpomaluje na nulu, když není žádný vstup.")]
    [SerializeField, Min(0f)] private float deakcelerace = 60f;

    [Tooltip("Rychlost zoomu v jednotkách ortho size za sekundu (frame-rate nezávislé).")]
    [SerializeField, Min(0f)] private float rychlostZoomu = 10f;
    [Tooltip("Minimální velikost ortho size.")]
    [SerializeField, Min(0.01f)] private float minVelikost = 3f;
    [Tooltip("Maximální velikost ortho size.")]
    [SerializeField, Min(0.01f)] private float maxVelikost = 30f;
    [Tooltip("Plynulost přiblížení/oddálení (vyšší = rychlejší dojezd na cílovou hodnotu).")]
    [SerializeField, Min(0.0001f)] private float plynulostZoomu = 10f;

    [Header("Volitelné")]
    [Tooltip("Pokud kurzor opustí okno hry, edge-scroll se zastaví (akce fungují dál).")]
    [SerializeField] private bool zastavitMimoOkno = true;

    [Header("Výška nad terénem")]
    [Tooltip("Zapnout/vypnout automatické udržování výšky nad terénem.")]
    [SerializeField] private bool udrzovatVyskuNadZemi = true;
    [Tooltip("Požadovaná výška objektu (kamery) nad povrchem terénu.")]
    [SerializeField, Min(0f)] private float pozadovanaVyskaNadZemi = 15f;
    [Tooltip("Vrstva terénu použitá pro raycast zjišťující výšku země pod kamerou.")]
    [SerializeField] private LayerMask vrstvaTerenu;
    [Tooltip("Kolik snímků (frames) uplyne mezi jednotlivými raycasty pro zjištění výšky terénu. Nemusí se dělat každý frame, terén se nemění.")]
    [SerializeField, Min(1)] private int intervalRaycastuSnimky = 30;
    [Tooltip("Maximální vzdálenost raycastu směrem dolů pro detekci terénu.")]
    [SerializeField, Min(0f)] private float maxVzdalenostRaycastu = 500f;
    [Tooltip("Plynulost přesunu na cílovou výšku (vyšší = rychlejší dojezd, stejný princip jako u zoomu).")]
    [SerializeField, Min(0.0001f)] private float plynulostVysky = 5f;

    [Header("Hranice mapy")]
    [Tooltip("Omezit pohyb kamery na čtvercovou oblast kolem středu mapy.")]
    [SerializeField] private bool omezitHranice = true;
    [Tooltip("Střed mapy (world space). Používají se pouze složky X a Z, Y se ignoruje.")]
    [SerializeField] private Vector3 stredMapy = Vector3.zero;
    [Tooltip("Polovina délky strany čtverce – jak daleko od středu se kamera může dostat v každém směru (v jednotkách world space).")]
    [SerializeField, Min(0f)] private float polovinaStranyMapy = 50f;
    public bool povolitZoom;

    [Header("Sledování (panel jednotek)")]
    [Tooltip("Plynulost přesunu kamery na sledovaný bod (vyšší = rychlejší dojezd).")]
    [SerializeField, Min(0.0001f)] private float plynulostSledovani = 4f;

    // Když je true, kamera se drží na sledovaném bodě a hráč s ní nehýbe
    private bool sledujeBod;
    private Vector3 sledovanyBod;

    private float aktualniRychlost = 0f;
    private float cilovaVelikostZoomu;

    private int pocitadloSnimkuVysky = 0;
    private float cilovaVyskaY;
    private bool mameCilovouVysku = false;

    /// <summary>
    /// Statická reference na kameru lokálního hráče. Nastavuje ji sám vlastník
    /// v Start() (do statiky nelze přiřadit z inspectoru) a uklízí v OnDestroy().
    /// Ostatní skripty (např. Troop) ji používají místo drahého/nespolehlivého Camera.main.
    /// </summary>
    public static Camera LocalCamera { get; private set; }

    private void Reset()
    {
        cilovaKamera = GetComponentInChildren<Camera>();
    }

    private void Start()
    {
        if(!IsOwner)
        {
            Destroy(cilovaKamera.gameObject);
            enabled = false;
            return;
        }

        if (cilovaKamera != null && cilovaKamera.orthographic)
            cilovaVelikostZoomu = cilovaKamera.orthographicSize;

        if (udrzovatVyskuNadZemi)
            ZjistiVyskuTerenu();

        Vector3 pocatecniRotace = transform.eulerAngles;
        cameraYaw = pocatecniRotace.y;
        cameraPitch = Mathf.Clamp(Mathf.DeltaAngle(0f, pocatecniRotace.x), -89f, 89f);
        if (cilovaKamera != null)
        {
            Vector3 lokalniRotaceKamery = cilovaKamera.transform.localEulerAngles;
            cameraYaw += Mathf.DeltaAngle(0f, lokalniRotaceKamery.y);
            cilovaKamera.transform.localRotation = Quaternion.Euler(
                Mathf.DeltaAngle(0f, lokalniRotaceKamery.x),
                0f,
                0f);
        }

        transform.rotation = Quaternion.Euler(cameraPitch, cameraYaw, 0f);

        LocalCamera = cilovaKamera;
        StartCoroutine(WaitForInputManager());
        
    }

        private IEnumerator WaitForInputManager()
    {
        yield return new WaitUntil(() => InputManager.StaticClass != null);
        InputManager.StaticClass.Controls.Player.RotateCamera.performed += StartRotation;
        InputManager.StaticClass.Controls.Player.RotateCamera.canceled += StopRotation;
    }

    private void OnDestroy()
    {
        if (InputManager.StaticClass != null)
        {
            InputManager.StaticClass.Controls.Player.RotateCamera.performed -= StartRotation;
            InputManager.StaticClass.Controls.Player.RotateCamera.canceled -= StopRotation;
        }

        // Uklidit static referenci, ale jen pokud pořád ukazuje na tuhle instanci -
        // jinak bys mohl vynulovat kameru jinému (pozdě-joinujícímu) hráči.
        if (LocalCamera == cilovaKamera)
            LocalCamera = null;
    }

    private void Update()
    {
        if (cilovaKamera == null)
        {
            Debug.LogWarning("CameraController: Není přiřazená kamera v inspektoru.", this);
            return;
        }

        if (sledujeBod)
            ZpracujSledovani();
        else
            ZpracujPohyb();
        ZpracujZoom();
        ZpracujVyskuNadZemi();
        RotateCamera();
    }

    private Vector2 lastCursorPosition;
    private bool rotating;
    private float cameraYaw;
    private float cameraPitch;

    [Tooltip("Citlivost rotace v úhlových stupních na pixel pohybu myši.")]
    [Min(0f)] public float rotationSpeed = 0.2f;

    private void PivotRotateCamera(Vector2 mouseDelta)
    {
        Vector3 pivot = transform.position + transform.forward * 2f;
        Quaternion oldRotation = transform.rotation;
        cameraYaw += mouseDelta.x * rotationSpeed;
        cameraPitch = Mathf.Clamp(cameraPitch - mouseDelta.y * rotationSpeed, -89f, 89f);
        Quaternion newRotation = Quaternion.Euler(cameraPitch, cameraYaw, 0f);
        Quaternion rotationDelta = newRotation * Quaternion.Inverse(oldRotation);

        transform.position = pivot + rotationDelta * (transform.position - pivot);
        transform.rotation = newRotation;
    }

    private void RotateCamera()
    {
        if (!rotating)
            return;

        Vector2 cursorPosition = InputManager.StaticClass.Controls.UI.Point.ReadValue<Vector2>();
        Vector2 mouseDelta = cursorPosition - lastCursorPosition;
        lastCursorPosition = cursorPosition;
        PivotRotateCamera(mouseDelta);
    }

    private void StartRotation(InputAction.CallbackContext context)
    {
        rotating = true;
        lastCursorPosition = InputManager.StaticClass.Controls.UI.Point.ReadValue<Vector2>();
    }

    private void StopRotation(InputAction.CallbackContext context)
    {
        rotating = false;
    }
    private void ZpracujPohyb()
    {
        Vector2 smerEdge = povolitEdgeScroll ? ZjistiSmerOdOkraju() : Vector2.zero;
        Vector2 smerAkci = InputManager.StaticClass != null ? InputManager.StaticClass.Controls.Player.Move.ReadValue<Vector2>() : Vector2.zero;

        Vector2 smer2D = smerEdge + smerAkci;
        if (smer2D.sqrMagnitude > 1f)
            smer2D.Normalize();

        bool jeVstup = smer2D.sqrMagnitude > 0.0001f;
        float cilovaRychlost = jeVstup ? maxRychlost : 0f;
        float rychlostZmeny = jeVstup ? akcelerace : deakcelerace;

        // MoveTowards škáluje podle Time.deltaTime -> nezávislé na FPS
        aktualniRychlost = Mathf.MoveTowards(aktualniRychlost, cilovaRychlost, rychlostZmeny * Time.deltaTime);

        if (aktualniRychlost <= 0.0001f)
        {
            OmezPozici();
            return;
        }

        Transform kamTransform = cilovaKamera.transform;

        Vector3 dopredu = kamTransform.forward;
        dopredu.y = 0f;
        dopredu.Normalize();

        Vector3 doprava = kamTransform.right;
        doprava.y = 0f;
        doprava.Normalize();

        Vector3 smer3D = (doprava * smer2D.x + dopredu * smer2D.y).normalized;

        // Posun škálovaný Time.deltaTime -> stejná ujetá vzdálenost za sekundu bez ohledu na FPS
        transform.position += smer3D * aktualniRychlost * Time.deltaTime;

        OmezPozici();
    }

    /// <summary>
    /// Kamera se bude plynule držet na tomto bodě (např. střed skupiny jednotek).
    /// Volá se každý snímek, dokud se má bod sledovat.
    /// </summary>
    public void SledujBod(Vector3 bod)
    {
        sledujeBod = true;
        sledovanyBod = bod;
    }

    /// <summary>
    /// Kamera přestane sledovat bod a hráč s ní zase může volně hýbat.
    /// </summary>
    public void PrestanSledovat()
    {
        sledujeBod = false;
    }

    /// <summary>
    /// Kamera okamžitě skočí tak, aby se dívala na bod (např. po kliknutí na upozornění v HUD).
    /// </summary>
    public void PresunNaBod(Vector3 bod)
    {
        if (cilovaKamera == null) return;

        // Stejný výpočet jako v ZpracujSledovani – kamera se dívá šikmo dolů
        Vector3 smerPohledu = cilovaKamera.transform.forward;
        Vector3 cil = bod;
        if (smerPohledu.y < -0.01f)
        {
            float vyska = cilovaKamera.transform.position.y - bod.y;
            float vzdalenost = vyska / -smerPohledu.y;
            cil = bod - smerPohledu * vzdalenost;
        }

        cil.y = transform.position.y;
        transform.position = cil;
        aktualniRychlost = 0f;
        OmezPozici();
    }

    /// <summary>
    /// Plynule posune kameru tak, aby se dívala doprostřed na sledovaný bod.
    /// </summary>
    private void ZpracujSledovani()
    {
        aktualniRychlost = 0f;

        // Kamera se dívá šikmo dolů – spočítáme, kde musí stát,
        // aby střed obrazu padl přesně na sledovaný bod
        Vector3 smerPohledu = cilovaKamera.transform.forward;
        Vector3 cil = sledovanyBod;
        if (smerPohledu.y < -0.01f)
        {
            float vyska = cilovaKamera.transform.position.y - sledovanyBod.y;
            float vzdalenost = vyska / -smerPohledu.y;
            cil = sledovanyBod - smerPohledu * vzdalenost;
        }

        // Výšku dál řídí ZpracujVyskuNadZemi, tady měníme jen X a Z
        cil.y = transform.position.y;
        transform.position = Vector3.Lerp(transform.position, cil, 1f - Mathf.Exp(-plynulostSledovani * Time.deltaTime));

        OmezPozici();
    }

    /// <summary>
    /// Ořízne pozici parent objektu (kamery) na čtvercovou oblast kolem stredMapy.
    /// </summary>
    private void OmezPozici()
    {
        if (!omezitHranice)
            return;

        Vector3 pozice = transform.position;

        pozice.x = Mathf.Clamp(pozice.x, stredMapy.x - polovinaStranyMapy, stredMapy.x + polovinaStranyMapy);
        pozice.z = Mathf.Clamp(pozice.z, stredMapy.z - polovinaStranyMapy, stredMapy.z + polovinaStranyMapy);

        transform.position = pozice;
    }

    /// <summary>
    /// Každých <see cref="intervalRaycastuSnimky"/> snímků pošle raycast dolů a zjistí,
    /// v jaké výšce je terén. Mezi jednotlivými raycasty se objekt plynule (Lerp)
    /// přesouvá na naposledy zjištěnou cílovou výšku, takže to nevypadá trhaně,
    /// i když se výška terénu kontroluje jen občas.
    /// </summary>
    private void ZpracujVyskuNadZemi()
    {
        if (!udrzovatVyskuNadZemi)
            return;

        pocitadloSnimkuVysky++;
        if (pocitadloSnimkuVysky >= intervalRaycastuSnimky)
        {
            pocitadloSnimkuVysky = 0;
            ZjistiVyskuTerenu();
        }

        if (!mameCilovouVysku)
            return;

        Vector3 pozice = transform.position;
        pozice.y = Mathf.Lerp(pozice.y, cilovaVyskaY, 1f - Mathf.Exp(-plynulostVysky * Time.deltaTime));
        transform.position = pozice;
    }

    /// <summary>
    /// Pošle raycast směrem dolů z bodu vysoko nad aktuální pozicí (aby fungoval i po
    /// prudké změně terénu) a nastaví cilovaVyskaY na výšku zásahu + požadovaný odstup.
    /// Pokud raycast nic netrefí (mimo terén, díra v collideru...), poslední zjištěná
    /// výška se zachová, aby kamera nespadla do nekonečna.
    /// </summary>
    private void ZjistiVyskuTerenu()
    {
        Vector3 pocatekRaycastu = transform.position + Vector3.up * maxVzdalenostRaycastu * 0.5f;

        if (Physics.Raycast(pocatekRaycastu, Vector3.down, out RaycastHit zasah, maxVzdalenostRaycastu, vrstvaTerenu))
        {
            cilovaVyskaY = zasah.point.y + pozadovanaVyskaNadZemi;
            mameCilovouVysku = true;
        }
        else
        {
            Debug.LogWarning("CameraController: Raycast na terén nic netrefil, výška se nemění.", this);
        }
    }

    private Vector2 ZjistiSmerOdOkraju()
    {
        if (Mouse.current == null)
            return Vector2.zero;

        Vector2 pozice = Mouse.current.position.ReadValue();

        if (zastavitMimoOkno && !JeKurzorVOkne(pozice))
            return Vector2.zero;

        Vector2 smer = Vector2.zero;

        if (pozice.x <= hranicePixelu)
            smer.x = -1f;
        else if (pozice.x >= Screen.width - hranicePixelu)
            smer.x = 1f;

        if (pozice.y <= hranicePixelu)
            smer.y = -1f;
        else if (pozice.y >= Screen.height - hranicePixelu)
            smer.y = 1f;

        return smer.normalized;
    }

    private bool JeKurzorVOkne(Vector2 pozice)
    {
        return pozice.x >= 0f && pozice.x <= Screen.width &&
               pozice.y >= 0f && pozice.y <= Screen.height;
    }

    private void ZpracujZoom()
    {
        if (buildingPlacementController != null && buildingPlacementController.IsPlacingBuilding)
            return;
        if (!povolitZoom || !cilovaKamera.orthographic)
            return;

        float smerZoomu = 0f;
        if (InputManager.StaticClass != null && InputManager.StaticClass.Controls.Player.Zoom.IsPressed()) smerZoomu -= 1f; // menší ortho size = přiblížení
        if (InputManager.StaticClass != null && InputManager.StaticClass.Controls.Player.Unzoom.IsPressed()) smerZoomu += 1f;     // větší ortho size = oddálení

        // Kolečko nad UI (např. mapa výzkumů) nemá zoomovat kameru.
        if (UnityEngine.EventSystems.EventSystem.current != null &&
            UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject())
            smerZoomu = 0f;

        if (Mathf.Abs(smerZoomu) > 0.0001f)
        {
            // Násobeno Time.deltaTime -> rychlost zoomu je nezávislá na FPS
            cilovaVelikostZoomu += smerZoomu * rychlostZoomu * Time.deltaTime;
            cilovaVelikostZoomu = Mathf.Clamp(cilovaVelikostZoomu, minVelikost, maxVelikost);
            pozadovanaVyskaNadZemi = cilovaVelikostZoomu; // udržovat výšku nad terénem podle zoomu
        }

        cilovaKamera.orthographicSize = Mathf.Lerp(
            cilovaKamera.orthographicSize,
            cilovaVelikostZoomu,
            1f - Mathf.Exp(-plynulostZoomu * Time.deltaTime));
    }

    /// <summary>
    /// Rychlost zoomu kolečkem (nastavuje se v menu Esc).
    /// </summary>
    public float GetRychlostZoomu()
    {
        return rychlostZoomu;
    }

    public void SetRychlostZoomu(float hodnota)
    {
        rychlostZoomu = hodnota;
    }

    /// <summary>
    /// Maximální rychlost pohybu kamery WASD (nastavuje se v menu Esc).
    /// </summary>
    public float GetRychlostPohybu()
    {
        return maxRychlost;
    }

    public void SetRychlostPohybu(float hodnota)
    {
        maxRychlost = hodnota;
    }

    /// <summary>
    /// Citlivost otáčení kamery při držení kolečka (nastavuje se v menu Esc).
    /// </summary>
    public float GetCitlivostOtaceni()
    {
        return rotationSpeed;
    }

    public void SetCitlivostOtaceni(float hodnota)
    {
        rotationSpeed = hodnota;
    }

    private void OnDrawGizmosSelected()
    {
        if (!omezitHranice)
            return;

        Gizmos.color = Color.yellow;
        Vector3 stred = new Vector3(stredMapy.x, transform.position.y, stredMapy.z);
        Vector3 velikost = new Vector3(polovinaStranyMapy * 2f, 0.1f, polovinaStranyMapy * 2f);
        Gizmos.DrawWireCube(stred, velikost);
    }
}