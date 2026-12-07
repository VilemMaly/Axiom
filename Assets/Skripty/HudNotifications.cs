using System;
using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Nové hodnoty přidávat vždy na konec – číslo enumu se posílá po síti
public enum NotificationType { Info, Success, Warning, Danger, Error }

// Co se stane po kliknutí na upozornění (posílá se po síti, proto enum a ne funkce)
public enum NotificationAction { None, OpenGroup, FocusPosition, OpenResearch }

/// <summary>
/// Jedno upozornění. Vyplň pole, která potřebuješ, a pošli ho přes HudNotifications.Show
/// (u sebe) nebo HudNotifications.SendToPlayer (ze serveru konkrétnímu hráči).
/// </summary>
public class HudNotification
{
    public NotificationType Type = NotificationType.Info;
    public string Title = "";
    public string Message = "";

    // Jak dlouho zůstane upozornění na obrazovce. 0 = výchozí délka z Inspektoru.
    public float Duration = 0f;

    // Vlastní barva místo barvy podle typu
    public bool UseCustomColor = false;
    public Color CustomColor = Color.gray;

    // Akce po kliknutí
    public NotificationAction Action = NotificationAction.None;
    public int GroupId = -1;
    public Vector3 Position = Vector3.zero;

    // Vlastní funkce po kliknutí (funguje jen lokálně, po síti se poslat nedá)
    public Action OnClick = null;

    // Upozornění se stejným klíčem se během Cooldown sekund neukáže znovu.
    // Prázdný klíč = klíčem je nadpis + text.
    public string Key = "";
    // 0 = výchozí cooldown z Inspektoru
    public float Cooldown = 0f;

    // ---- Interní stav okénka (nastavuje HudNotifications) ----
    public RectTransform Rect;
    public float Age;
    public float ShowTime;
    public bool Closing;
    public float CloseAge;
    public bool HasPosition;
}

/// <summary>
/// Vyskakovací okénka v levém horním rohu HUD (jako "advancement" v Minecraftu).
/// Okénko vyjede zleva, chvíli zůstane, pak zajede zpět. Po kliknutí provede akci.
/// UI si skript vytvoří sám – stačí, aby existoval v game scéně (vytvoří ho PlayerResources).
/// </summary>
public class HudNotifications : MonoBehaviour
{
    private static HudNotifications instance;

    [Header("Umístění")]
    [Tooltip("Kam se okénka vloží. Když je prázdné, skript si vytvoří vlastní Canvas.")]
    [SerializeField] private RectTransform container;
    [Tooltip("Odsazení od levého horního rohu (v pixelech referenčního rozlišení 1920x1080).")]
    [SerializeField] private Vector2 margin = new Vector2(16f, 16f);
    [Tooltip("Mezera mezi okénky pod sebou.")]
    [SerializeField] private float spacing = 8f;

    [Header("Vzhled okénka")]
    [SerializeField] private float width = 380f;
    [SerializeField] private float height = 78f;
    [SerializeField] private float titleFontSize = 22f;
    [SerializeField] private float messageFontSize = 17f;
    [Tooltip("Volitelné písmo. Prázdné = výchozí písmo TextMeshPro.")]
    [SerializeField] private TMP_FontAsset font;
    [Tooltip("Šířka barevného proužku vlevo.")]
    [SerializeField] private float stripeWidth = 6f;

    [Header("Barvy podle typu")]
    [SerializeField] private Color infoColor = new Color(0.16f, 0.28f, 0.45f, 0.95f);
    [SerializeField] private Color successColor = new Color(0.12f, 0.4f, 0.18f, 0.95f);
    [SerializeField] private Color warningColor = new Color(0.55f, 0.36f, 0.05f, 0.95f);
    [SerializeField] private Color dangerColor = new Color(0.55f, 0.08f, 0.08f, 0.95f);
    [SerializeField] private Color errorColor = new Color(0.35f, 0.05f, 0.3f, 0.95f);
    [SerializeField] private Color titleColor = Color.white;
    [SerializeField] private Color messageColor = new Color(0.88f, 0.88f, 0.88f, 1f);

    [Header("Animace")]
    [Tooltip("Za kolik sekund okénko vyjede.")]
    [SerializeField] private float slideInTime = 0.35f;
    [Tooltip("Za kolik sekund okénko zajede zpět.")]
    [SerializeField] private float slideOutTime = 0.3f;
    [Tooltip("Výchozí doba, po kterou okénko zůstane vidět.")]
    [SerializeField] private float defaultDuration = 5f;
    [Tooltip("Jak rychle se okénka posunou nahoru, když jedno zmizí.")]
    [SerializeField] private float moveUpSpeed = 10f;
    [Tooltip("Když je myš nad okénkem, odpočet se zastaví.")]
    [SerializeField] private bool pauseOnHover = true;

    [Header("Fronta")]
    [Tooltip("Kolik okének může být vidět najednou. Další čekají ve frontě.")]
    [SerializeField] private int maxVisible = 4;
    [Tooltip("Kolik upozornění může čekat ve frontě. Další se zahodí.")]
    [SerializeField] private int maxWaiting = 10;
    [Tooltip("Výchozí doba, během které se stejné upozornění neukáže znovu.")]
    [SerializeField] private float defaultCooldown = 8f;

    [Header("Unity chyby")]
    [Tooltip("Ukazovat chyby z konzole Unity (Debug.LogError, výjimky).")]
    [SerializeField] private bool showUnityErrors = true;
    [Tooltip("Ukazovat i varování z konzole Unity (Debug.LogWarning).")]
    [SerializeField] private bool showUnityWarnings = false;
    [Tooltip("Maximální délka textu chyby v okénku.")]
    [SerializeField] private int maxErrorLength = 110;

    private readonly List<HudNotification> visible = new List<HudNotification>();
    private readonly List<HudNotification> waiting = new List<HudNotification>();
    // Klíč upozornění -> čas, kdy se smí ukázat znovu
    private readonly Dictionary<string, float> cooldowns = new Dictionary<string, float>();
    // Pojistka, aby chyba při zobrazení chyby nezpůsobila nekonečnou smyčku
    private bool handlingLog;

    // ============================================================
    // VEŘEJNÉ VOLÁNÍ
    // ============================================================

    /// <summary>
    /// Vytvoří objekt HudNotifications, pokud ve scéně ještě není. Volá PlayerResources u vlastníka.
    /// </summary>
    public static void CreateIfMissing()
    {
        if (instance != null) return;

        GameObject notificationsObject = new GameObject("HUD Notifications");
        notificationsObject.AddComponent<HudNotifications>();
    }

    /// <summary>
    /// Připraví nové upozornění. Další pole (akce, délka, barva...) můžeš nastavit před Show.
    /// </summary>
    public static HudNotification Create(NotificationType type, string title, string message)
    {
        HudNotification notification = new HudNotification();
        notification.Type = type;
        notification.Title = title;
        notification.Message = message;
        return notification;
    }

    /// <summary>
    /// Ukáže jednoduché upozornění u tohoto hráče.
    /// </summary>
    public static void Show(NotificationType type, string title, string message)
    {
        Show(Create(type, title, message));
    }

    /// <summary>
    /// Ukáže upozornění u tohoto hráče. Když okénko neexistuje (třeba v menu), nic se nestane.
    /// </summary>
    public static void Show(HudNotification notification)
    {
        if (instance == null || notification == null) return;
        instance.AddNotification(notification);
    }

    /// <summary>
    /// Server: pošle upozornění hráči s daným clientId. AI hráčům se nic neposílá.
    /// </summary>
    public static void SendToPlayer(ulong clientId, HudNotification notification)
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer || notification == null) return;

        // AI týmy nejsou připojení klienti, takže je tu nenajdeme
        NetworkClient client;
        if (!manager.ConnectedClients.TryGetValue(clientId, out client)) return;
        if (client.PlayerObject == null) return;

        PlayerResources resources = client.PlayerObject.GetComponent<PlayerResources>();
        if (resources != null) resources.SendNotification(notification);
    }

    // ============================================================
    // ŽIVOTNÍ CYKLUS
    // ============================================================

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;

        if (container == null) CreateOwnCanvas();
    }

    private void OnEnable()
    {
        Application.logMessageReceived += HandleUnityLog;
    }

    private void OnDisable()
    {
        Application.logMessageReceived -= HandleUnityLog;
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    private void Update()
    {
        // Volná místa doplníme z fronty
        while (visible.Count < maxVisible && waiting.Count > 0)
        {
            HudNotification next = waiting[0];
            waiting.RemoveAt(0);
            ShowNow(next);
        }

        // Odzadu, protože okénka z listu odebíráme
        for (int i = visible.Count - 1; i >= 0; i--)
        {
            bool finished = AnimateNotification(visible[i]);
            if (finished) RemoveNotification(i);
        }

        // Pozici po odebrání přepočítáme, aby se zbylá okénka posunula nahoru
        for (int i = 0; i < visible.Count; i++)
        {
            MoveToSlot(visible[i], i);
        }
    }

    // ============================================================
    // FRONTA
    // ============================================================

    private void AddNotification(HudNotification notification)
    {
        string key = notification.Key;
        if (string.IsNullOrEmpty(key)) key = notification.Title + "|" + notification.Message;

        // Stejné upozornění před chvílí – neukazovat, ať HUD nezahltí
        float allowedTime;
        if (cooldowns.TryGetValue(key, out allowedTime) && Time.unscaledTime < allowedTime) return;

        float cooldown = notification.Cooldown > 0f ? notification.Cooldown : defaultCooldown;
        cooldowns[key] = Time.unscaledTime + cooldown;

        if (waiting.Count >= maxWaiting) return;
        waiting.Add(notification);
    }

    private void ShowNow(HudNotification notification)
    {
        notification.ShowTime = notification.Duration > 0f ? notification.Duration : defaultDuration;
        notification.Age = 0f;
        notification.Closing = false;
        notification.HasPosition = false;
        notification.Rect = CreateNotificationObject(notification);
        visible.Add(notification);
    }

    private void RemoveNotification(int index)
    {
        HudNotification notification = visible[index];
        visible.RemoveAt(index);
        if (notification.Rect != null) Destroy(notification.Rect.gameObject);
    }

    // ============================================================
    // ANIMACE
    // ============================================================

    /// <summary>
    /// Posune okénko vodorovně (vyjetí / čekání / zajetí). Vrací true, když už zajelo a má se smazat.
    /// </summary>
    private bool AnimateNotification(HudNotification notification)
    {
        if (notification.Rect == null) return true;

        float deltaTime = Time.unscaledDeltaTime;
        float shownX = margin.x;
        float hiddenX = -width - 20f;
        float x;

        if (notification.Closing)
        {
            notification.CloseAge += deltaTime;
            float t = Mathf.Clamp01(notification.CloseAge / Mathf.Max(0.01f, slideOutTime));
            x = Mathf.Lerp(shownX, hiddenX, t * t);
            SetX(notification.Rect, x);
            return t >= 1f;
        }

        // Myš nad okénkem – necháme ho svítit, dokud hráč neodjede
        bool hovered = pauseOnHover && IsMouseOver(notification.Rect);
        if (!hovered || notification.Age < slideInTime) notification.Age += deltaTime;

        if (notification.Age < slideInTime)
        {
            float t = notification.Age / Mathf.Max(0.01f, slideInTime);
            // Na konci zpomalí, aby to vypadalo jako "vyjetí"
            float eased = 1f - (1f - t) * (1f - t);
            x = Mathf.Lerp(hiddenX, shownX, eased);
        }
        else
        {
            x = shownX;
        }
        SetX(notification.Rect, x);

        if (notification.Age >= slideInTime + notification.ShowTime) StartClosing(notification);
        return false;
    }

    /// <summary>
    /// Plynule posune okénko na jeho řádek (podle pořadí v seznamu).
    /// </summary>
    private void MoveToSlot(HudNotification notification, int index)
    {
        if (notification.Rect == null) return;

        float targetY = -margin.y - index * (height + spacing);
        Vector2 position = notification.Rect.anchoredPosition;

        // Nové okénko se rovnou objeví na svém řádku
        if (!notification.HasPosition)
        {
            position.y = targetY;
            notification.HasPosition = true;
        }
        else
        {
            position.y = Mathf.Lerp(position.y, targetY, 1f - Mathf.Exp(-moveUpSpeed * Time.unscaledDeltaTime));
        }
        notification.Rect.anchoredPosition = position;
    }

    private void StartClosing(HudNotification notification)
    {
        if (notification.Closing) return;
        notification.Closing = true;
        notification.CloseAge = 0f;
    }

    private void SetX(RectTransform rect, float x)
    {
        Vector2 position = rect.anchoredPosition;
        position.x = x;
        rect.anchoredPosition = position;
    }

    private bool IsMouseOver(RectTransform rect)
    {
        if (Mouse.current == null) return false;
        Vector2 mousePosition = Mouse.current.position.ReadValue();
        // Overlay canvas nepotřebuje kameru
        return RectTransformUtility.RectangleContainsScreenPoint(rect, mousePosition, null);
    }

    // ============================================================
    // KLIKNUTÍ
    // ============================================================

    /// <summary>
    /// Volá HudNotificationClick po kliknutí na okénko.
    /// </summary>
    public void OnNotificationClicked(RectTransform rect)
    {
        HudNotification notification = null;
        foreach (HudNotification shown in visible)
        {
            if (shown.Rect == rect) notification = shown;
        }
        if (notification == null || notification.Closing) return;

        StartClosing(notification);

        if (notification.OnClick != null) notification.OnClick.Invoke();

        if (notification.Action == NotificationAction.OpenGroup) OpenGroup(notification.GroupId);
        else if (notification.Action == NotificationAction.FocusPosition) FocusPosition(notification.Position);
        else if (notification.Action == NotificationAction.OpenResearch) OpenResearch();
    }

    /// <summary>
    /// Otevře panel jednotek a vybere v něm skupinu (stejně jako tlačítko skupiny).
    /// </summary>
    private void OpenGroup(int groupId)
    {
        GameObject player = GetLocalPlayer();
        if (player == null) return;

        MainUI mainUI = player.GetComponentInChildren<MainUI>(true);
        if (mainUI != null)
        {
            if (mainUI.isResearchVisible) mainUI.ToggleResearchVisibility();
            if (!mainUI.TroopOn) mainUI.ToggleTroop();
        }

        // Skupinu vybere server stejně jako GroupButtonClicked – kamera pak skupinu sleduje sama
        TroopInteractor interactor = player.GetComponent<TroopInteractor>();
        if (interactor != null) interactor.RequestActivateGroup(groupId);
    }

    /// <summary>
    /// Přesune kameru na místo upozornění (např. dostavěná budova).
    /// </summary>
    private void FocusPosition(Vector3 position)
    {
        GameObject player = GetLocalPlayer();
        if (player == null) return;

        // Otevřený panel jednotek by kameru hned vrátil ke skupině
        MainUI mainUI = player.GetComponentInChildren<MainUI>(true);
        if (mainUI != null && mainUI.TroopOn) mainUI.ToggleTroop();

        CameraController cameraController = player.GetComponent<CameraController>();
        if (cameraController != null) cameraController.PresunNaBod(position);
    }

    private void OpenResearch()
    {
        GameObject player = GetLocalPlayer();
        if (player == null) return;

        MainUI mainUI = player.GetComponentInChildren<MainUI>(true);
        if (mainUI != null && !mainUI.isResearchVisible) mainUI.ToggleResearchVisibility();
    }

    private GameObject GetLocalPlayer()
    {
        if (NetworkManager.Singleton == null || NetworkManager.Singleton.LocalClient == null) return null;
        NetworkObject playerObject = NetworkManager.Singleton.LocalClient.PlayerObject;
        if (playerObject == null) return null;
        return playerObject.gameObject;
    }

    // ============================================================
    // UNITY CHYBY
    // ============================================================

    /// <summary>
    /// Chyby z konzole Unity se ukážou jako upozornění typu Error.
    /// </summary>
    private void HandleUnityLog(string condition, string stackTrace, LogType type)
    {
        if (handlingLog) return;

        bool isError = type == LogType.Error || type == LogType.Exception || type == LogType.Assert;
        bool isWarning = type == LogType.Warning;
        if (isError && !showUnityErrors) return;
        if (isWarning && !showUnityWarnings) return;
        if (!isError && !isWarning) return;

        handlingLog = true;

        string message = condition;
        // Jen první řádek, celé znění je v konzoli
        int newLine = message.IndexOf('\n');
        if (newLine >= 0) message = message.Substring(0, newLine);
        if (message.Length > maxErrorLength) message = message.Substring(0, maxErrorLength) + "...";

        HudNotification notification;
        if (isError) notification = Create(NotificationType.Error, "Chyba", message);
        else notification = Create(NotificationType.Warning, "Varování (Unity)", message);
        AddNotification(notification);

        handlingLog = false;
    }

    // ============================================================
    // VYTVOŘENÍ UI
    // ============================================================

    private void CreateOwnCanvas()
    {
        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        // Nad ostatním HUD
        canvas.sortingOrder = 500;

        CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        gameObject.AddComponent<GraphicRaycaster>();

        container = GetComponent<RectTransform>();
    }

    /// <summary>
    /// Postaví okénko: pozadí v barvě typu, světlejší proužek vlevo, nadpis a text.
    /// </summary>
    private RectTransform CreateNotificationObject(HudNotification notification)
    {
        Color color = GetColor(notification);

        // Pozadí (na něj se kliká)
        GameObject root = new GameObject("Notification", typeof(RectTransform), typeof(Image));
        RectTransform rect = root.GetComponent<RectTransform>();
        rect.SetParent(container, false);
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(-width - 20f, -margin.y);

        Image background = root.GetComponent<Image>();
        background.color = color;

        HudNotificationClick click = root.AddComponent<HudNotificationClick>();
        click.Owner = this;

        // Proužek vlevo
        Color stripeColor = Color.Lerp(color, Color.white, 0.45f);
        stripeColor.a = 1f;
        GameObject stripe = new GameObject("Stripe", typeof(RectTransform), typeof(Image));
        RectTransform stripeRect = stripe.GetComponent<RectTransform>();
        stripeRect.SetParent(rect, false);
        stripeRect.anchorMin = new Vector2(0f, 0f);
        stripeRect.anchorMax = new Vector2(0f, 1f);
        stripeRect.pivot = new Vector2(0f, 0.5f);
        stripeRect.sizeDelta = new Vector2(stripeWidth, 0f);
        stripeRect.anchoredPosition = Vector2.zero;
        Image stripeImage = stripe.GetComponent<Image>();
        stripeImage.color = stripeColor;
        stripeImage.raycastTarget = false;

        float textLeft = stripeWidth + 12f;
        CreateText(rect, "Title", notification.Title, titleFontSize, FontStyles.Bold, titleColor,
            textLeft, 8f, titleFontSize + 6f);
        CreateText(rect, "Message", notification.Message, messageFontSize, FontStyles.Normal, messageColor,
            textLeft, 8f + titleFontSize + 6f, height - titleFontSize - 20f);

        return rect;
    }

    private void CreateText(RectTransform parent, string objectName, string text, float fontSize,
        FontStyles style, Color color, float left, float top, float textHeight)
    {
        GameObject textObject = new GameObject(objectName, typeof(RectTransform), typeof(TextMeshProUGUI));
        RectTransform rect = textObject.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        // Roztáhne se přes šířku okénka, výšku nastavíme ručně
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.offsetMin = new Vector2(left, -top - textHeight);
        rect.offsetMax = new Vector2(-10f, -top);

        TextMeshProUGUI tmp = textObject.GetComponent<TextMeshProUGUI>();
        if (font != null) tmp.font = font;
        tmp.text = text;
        tmp.fontSize = fontSize;
        tmp.fontStyle = style;
        tmp.color = color;
        tmp.alignment = TextAlignmentOptions.TopLeft;
        tmp.textWrappingMode = TextWrappingModes.Normal;
        tmp.overflowMode = TextOverflowModes.Ellipsis;
        tmp.raycastTarget = false;
    }

    private Color GetColor(HudNotification notification)
    {
        if (notification.UseCustomColor) return notification.CustomColor;

        if (notification.Type == NotificationType.Success) return successColor;
        if (notification.Type == NotificationType.Warning) return warningColor;
        if (notification.Type == NotificationType.Danger) return dangerColor;
        if (notification.Type == NotificationType.Error) return errorColor;
        return infoColor;
    }
}

/// <summary>
/// Pomocná komponenta na okénku – pošle kliknutí zpět do HudNotifications.
/// </summary>
public class HudNotificationClick : MonoBehaviour, IPointerClickHandler
{
    public HudNotifications Owner;

    public void OnPointerClick(PointerEventData eventData)
    {
        if (Owner != null) Owner.OnNotificationClicked(GetComponent<RectTransform>());
    }
}
