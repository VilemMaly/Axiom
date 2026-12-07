using TMPro;
using Unity.Netcode;
using UnityEngine;

public class PlayerResources : NetworkBehaviour
{
    // Corium a MaxCorium jsou jen součet všech skladů hráče (Core + Storage).
    // Nastavuje je RecalculateCorium(), nikdy je neměň přímo.
    public NetworkVariable<int> Corium = new NetworkVariable<int>(100);
    public NetworkVariable<int> Energy = new NetworkVariable<int>(50);
    public NetworkVariable<int> MaxCorium = new NetworkVariable<int>(200);
    public NetworkVariable<int> MaxEnergy = new NetworkVariable<int>(100);
    public NetworkVariable<int> Cores = new NetworkVariable<int>(0);
    public NetworkVariable<int> Atlas = new NetworkVariable<int>(0);

    // Počáteční corium je teď v Core (Core.startingCorium)
    [SerializeField] private int startingEnergy = 50;

    [Header("HUD refs")]
    [SerializeField] private TMP_Text coriumText;
    [SerializeField] private TMP_Text coriumStatusText;
    [SerializeField] private TMP_Text energyText;
    [SerializeField] private TMP_Text energyStatusText;
    [SerializeField] private GameObject hudRoot; // celý HUD canvas/panel
    [SerializeField] public Color LoseColor;
    [SerializeField] public Color ProfitColor;
    [SerializeField] public Color NeutralColor;
    [Header("Přepočet za minutu")]
    [Tooltip("Za kolik posledních sekund se počítá změna surovin. 60 = skutečná změna za poslední minutu.")]
    [SerializeField] private int rateWindowSeconds = 60;
    [Tooltip("Kolik sekund se musí nasbírat, než se začne změna ukazovat (dřív by byla moc nepřesná).")]
    [SerializeField] private int minSecondsForRate = 5;

    private float timer = 0;
    // Hodnoty surovin z posledních sekund (jedna hodnota za sekundu, dokola)
    private int[] coriumHistory;
    private int[] energyHistory;
    private int historyIndex;
    private int historyCount;
    public override void OnNetworkSpawn()
    {

        if (IsServer)
        {
            // Corium se doplní, až se postaví Core se svým počátečním coriem
            Corium.Value = 0;
            Energy.Value = startingEnergy;
            MaxCorium.Value = 0;
            MaxEnergy.Value = startingEnergy;
        }

        // HUD vidí jen vlastník, ne soupeř
        if (!IsOwner)
        {
            hudRoot.SetActive(false);
            return;
        }

        Corium.OnValueChanged += (_, _) => UpdateCoriumText();
        Energy.OnValueChanged += (oldVal, newVal) => UpdateEnergyText(newVal);
        MaxCorium.OnValueChanged += (_, _) => UpdateCoriumText();
        Corium.OnValueChanged += CheckCoriumNotifications;

        UpdateCoriumText();
        UpdateEnergyText(Energy.Value);

        // Vyskakovací upozornění v levém horním rohu HUD
        HudNotifications.CreateIfMissing();
    }

    public override void OnNetworkDespawn()
    {
        Corium.OnValueChanged -= CheckCoriumNotifications;
        base.OnNetworkDespawn();
    }
    public void Update()
    {
        if(!IsOwner)
            return;
        // Jednou za sekundu si zapíšeme suroviny a přepočítáme změnu za minutu
        timer += Time.deltaTime;
        if (timer < 1f) return;
        timer = 0f;

        RecordResourceHistory();
        UpdateRateTexts();
    }

    /// <summary>
    /// Uloží aktuální corium a energii do historie (nejstarší hodnota se přepíše).
    /// </summary>
    private void RecordResourceHistory()
    {
        // Historie drží o jednu hodnotu víc, než je okno – první a poslední pak dělí přesně rateWindowSeconds
        if (coriumHistory == null)
        {
            coriumHistory = new int[rateWindowSeconds + 1];
            energyHistory = new int[rateWindowSeconds + 1];
        }

        coriumHistory[historyIndex] = Corium.Value;
        energyHistory[historyIndex] = Energy.Value;
        historyIndex = (historyIndex + 1) % coriumHistory.Length;
        if (historyCount < coriumHistory.Length) historyCount++;
    }

    /// <summary>
    /// Vypíše, o kolik se suroviny změnily za poslední minutu.
    /// Dokud nemáme celou minutu, změnu z kratší doby přepočítáme na minutu.
    /// </summary>
    private void UpdateRateTexts()
    {
        int seconds = historyCount - 1;
        if (seconds < minSecondsForRate)
        {
            SetRateText(coriumStatusText, 0);
            SetRateText(energyStatusText, 0);
            return;
        }

        // Nejstarší uložená hodnota leží hned za tou nejnovější
        int oldestIndex = (historyIndex - historyCount + coriumHistory.Length) % coriumHistory.Length;

        int coriumChange = Corium.Value - coriumHistory[oldestIndex];
        int energyChange = Energy.Value - energyHistory[oldestIndex];

        SetRateText(coriumStatusText, Mathf.RoundToInt(coriumChange * 60f / seconds));
        SetRateText(energyStatusText, Mathf.RoundToInt(energyChange * 60f / seconds));
    }

    private void SetRateText(TMP_Text text, int perMinute)
    {
        if (text == null) return;

        if (perMinute > 0)
        {
            text.color = ProfitColor;
            text.text = $"+{perMinute}/m";
        }
        else if (perMinute < 0)
        {
            text.color = LoseColor;
            text.text = $"{perMinute}/m";
        }
        else
        {
            text.color = NeutralColor;
            text.text = "0/m";
        }
    }

    void UpdateCoriumText()
    {
        SetHudNumber(coriumText, Corium.Value);
    }

    /// <summary>
    /// Zobrazí číslo v HUD. Když má text UiNumberCounter, číslo se plynule dopočítá.
    /// </summary>
    private void SetHudNumber(TMP_Text text, int value)
    {
        UiNumberCounter counter = text.GetComponent<UiNumberCounter>();
        if (counter != null)
            counter.SetValue(value);
        else
            text.text = value.ToString();
    }

    // ============================================================
    // UPOZORNĚNÍ V HUD
    // ============================================================

    /// <summary>
    /// U vlastníka: upozorní, když dojdou krystaly nebo jsou sklady plné.
    /// </summary>
    private void CheckCoriumNotifications(int previousValue, int newValue)
    {
        // Bez skladů (MaxCorium 0) hráč ještě nemá Core – nic nehlásit
        if (MaxCorium.Value <= 0) return;

        if (previousValue > 0 && newValue <= 0)
        {
            HudNotification notification = HudNotifications.Create(NotificationType.Danger,
                "Došly krystaly", "Ve skladech není žádné corium. Pošli sběrače těžit!");
            notification.Cooldown = 30f;
            HudNotifications.Show(notification);
        }
        else if (previousValue < MaxCorium.Value && newValue >= MaxCorium.Value)
        {
            HudNotification notification = HudNotifications.Create(NotificationType.Info,
                "Sklady jsou plné", "Další corium se nevejde. Postav Storage.");
            notification.Cooldown = 60f;
            HudNotifications.Show(notification);
        }
    }

    /// <summary>
    /// Server: pošle upozornění jen hráči, kterému patří tento objekt.
    /// </summary>
    public void SendNotification(HudNotification notification)
    {
        if (!IsServer || !IsSpawned || notification == null) return;

        // Po síti nejde poslat null text
        string title = notification.Title != null ? notification.Title : "";
        string message = notification.Message != null ? notification.Message : "";
        string key = notification.Key != null ? notification.Key : "";

        ClientRpcParams rpcParams = new ClientRpcParams();
        rpcParams.Send = new ClientRpcSendParams { TargetClientIds = new[] { OwnerClientId } };
        ShowNotificationClientRpc((int)notification.Type, title, message, notification.Duration,
            notification.UseCustomColor, notification.CustomColor, (int)notification.Action,
            notification.GroupId, notification.Position, key, notification.Cooldown, rpcParams);
    }

    [ClientRpc]
    private void ShowNotificationClientRpc(int type, string title, string message, float duration,
        bool useCustomColor, Color customColor, int action, int groupId, Vector3 position,
        string key, float cooldown, ClientRpcParams rpcParams = default)
    {
        HudNotification notification = new HudNotification();
        notification.Type = (NotificationType)type;
        notification.Title = title;
        notification.Message = message;
        notification.Duration = duration;
        notification.UseCustomColor = useCustomColor;
        notification.CustomColor = customColor;
        notification.Action = (NotificationAction)action;
        notification.GroupId = groupId;
        notification.Position = position;
        notification.Key = key;
        notification.Cooldown = cooldown;
        HudNotifications.Show(notification);
    }
    void UpdateEnergyText(int value)
    {
        SetHudNumber(energyText, value);
    }

    /// <summary>
    /// Utratí corium a energii. Corium se bere z Core (když není, z libovolného skladu).
    /// </summary>
    public bool TrySpend(int coriumCost, int energyCost)
    {
        return TrySpend(coriumCost, energyCost, GetCorePosition());
    }

    /// <summary>
    /// Utratí corium a energii. Corium se bere nejdřív z nejbližšího skladu k pozici.
    /// </summary>
    public bool TrySpend(int coriumCost, int energyCost, Vector3 position)
    {
        if (coriumCost <= 0 && energyCost <= 0)
        {
            return true; // Není co utratit, takže úspěch
        }
        /*
        Debug.Log($"[PlayerResources] {name} hráč {OwnerClientId} se snaží utratit: " +
            $"{coriumCost} coria, {energyCost} energie. " +
            $"Aktuálně má: {Corium.Value} coria, {Energy.Value} energie.");*/
        if (Corium.Value < coriumCost || Energy.Value < energyCost)
            return false;

        TakeCoriumFromStorages(coriumCost, position);
        Energy.Value -= energyCost;
        /*
        Debug.Log($"[PlayerResources] {name} hráč {OwnerClientId} utratil: " +
            $"{coriumCost} coria, {energyCost} energie. " +
            $"Zbývá: {Corium.Value} coria, {Energy.Value} energie.");*/
        return true;
    }

    /// <summary>
    /// Přidá corium a energii. Corium se uloží do Core (když není, do libovolného skladu).
    /// </summary>
    public void Add(int corium, int energy)
    {
        Add(corium, energy, GetCorePosition());
    }

    /// <summary>
    /// Přidá corium a energii. Corium se uloží nejdřív do nejbližšího skladu k pozici.
    /// </summary>
    public void Add(int corium, int energy, Vector3 position)
    {
        Debug.Log($"[PlayerResources] {name} hráč {OwnerClientId} získal: " +
            $"{corium} coria, {energy} energie. " +
            $"Předtím měl: {Corium.Value} coria, {Energy.Value} energie.");
        // Přidáme jen tolik, kolik se vejde do skladů, zbytek propadne
        PutCoriumToStorages(corium, position);
        Energy.Value = Mathf.Min(Energy.Value + energy, MaxEnergy.Value);
    }

    public void AddMaxEnergy(int amount)
    {
        MaxEnergy.Value += amount;
        Debug.Log($"[PlayerResources] {name} přidal +{amount} max energie hráči {OwnerClientId}. " +
        $"Nový max: {MaxEnergy.Value}");
    }

    /// <summary>
    /// Sníží maximální kapacitu coria (volá Storage při zničení).
    /// Aktuální corium se ořízne, pokud přesáhne nový limit.
    /// </summary>
    public void RemoveMaxEnergy(int amount)
    {
        MaxEnergy.Value -= amount;
    }

    // ============================================================
    // CORIUM VE SKLADECH (Core a Storage)
    // ============================================================

    /// <summary>
    /// Spočítá corium a maximální corium hráče jako součet všech jeho skladů.
    /// Volá se (jen na serveru), kdykoliv se corium ve skladu změní,
    /// nebo když se sklad postaví či zničí.
    /// </summary>
    public void RecalculateCorium()
    {
        if (!IsServer) return;

        BuildingInteractor interactor = GetComponent<BuildingInteractor>();
        if (interactor == null) return;

        int total = 0;
        int max = 0;

        foreach (Building building in interactor.MyBuildings)
        {
            if (building == null || !building.CanStoreCorium()) continue;

            total += building.CoriumInStorage.Value;
            max += building.GetCoriumCapacity();
        }

        MaxCorium.Value = max;
        Corium.Value = total;
    }

    /// <summary>
    /// Vezme corium ze skladů, nejdřív z toho nejbližšího k pozici.
    /// </summary>
    private void TakeCoriumFromStorages(int amount, Vector3 position)
    {
        BuildingInteractor interactor = GetComponent<BuildingInteractor>();
        if (interactor == null) return;

        // Dokud zbývá co vzít, bereme z nejbližšího skladu, který ještě něco má
        while (amount > 0)
        {
            Building nearest = null;
            float nearestDistance = float.MaxValue;

            foreach (Building building in interactor.MyBuildings)
            {
                if (building == null || !building.CanStoreCorium()) continue;
                if (building.CoriumInStorage.Value <= 0) continue;

                float distance = (building.transform.position - position).sqrMagnitude;
                if (distance < nearestDistance)
                {
                    nearest = building;
                    nearestDistance = distance;
                }
            }

            // Žádný sklad už nic nemá
            if (nearest == null) return;

            int taken = nearest.TakeCorium(amount);
            // Pojistka proti nekonečné smyčce
            if (taken <= 0) return;
            amount -= taken;
        }
    }

    /// <summary>
    /// Uloží corium do skladů, nejdřív do toho nejbližšího k pozici.
    /// Co se nikam nevejde, propadne.
    /// </summary>
    private void PutCoriumToStorages(int amount, Vector3 position)
    {
        BuildingInteractor interactor = GetComponent<BuildingInteractor>();
        if (interactor == null) return;

        // Dokud zbývá co uložit, dáváme do nejbližšího skladu, který má volné místo
        while (amount > 0)
        {
            Building nearest = null;
            float nearestDistance = float.MaxValue;

            foreach (Building building in interactor.MyBuildings)
            {
                if (building == null || !building.CanStoreCorium()) continue;
                if (building.GetFreeCoriumSpace() <= 0) continue;

                float distance = (building.transform.position - position).sqrMagnitude;
                if (distance < nearestDistance)
                {
                    nearest = building;
                    nearestDistance = distance;
                }
            }

            // Všechny sklady jsou plné
            if (nearest == null) return;

            int added = nearest.PutCorium(amount);
            // Pojistka proti nekonečné smyčce
            if (added <= 0) return;
            amount -= added;
        }
    }

    /// <summary>
    /// Pozice prvního Core hráče. Když Core není, vrátí pozici hráče.
    /// </summary>
    private Vector3 GetCorePosition()
    {
        BuildingInteractor interactor = GetComponent<BuildingInteractor>();
        if (interactor == null) return transform.position;

        foreach (Building building in interactor.MyBuildings)
        {
            if (building != null && building.Type == Building.BuildingType.Core)
                return building.transform.position;
        }

        return transform.position;
    }
}
