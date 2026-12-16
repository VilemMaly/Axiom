using System;
using System.Threading.Tasks;
using TMPro;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class Network : NetworkBehaviour
{
    [Header("UI")]
    [SerializeField] private TMP_InputField ipInput;
    [SerializeField] private TMP_InputField joinCodeInput;
    [SerializeField] private TMP_Text joinCodeText;

    [Header("Network Mode")]
    [Tooltip("TRUE = normal IP/LAN connection. FALSE = Unity Relay.")]
    [SerializeField] private bool localhostMode = true;

    [Header("Relay")]
    [Tooltip("Number of clients allowed to connect to the host.")]
    [SerializeField] private int maxConnections = 1;

    private bool servicesInitialized = false;

    [SerializeField] private Toggle localhostToggle;

    [Header("Hra pro jednoho hráče")]
    [Tooltip("Přepínač v menu. Zapnuto = tlačítko Host spustí mapu hned a na nikoho nečeká.")]
    [SerializeField] private Toggle singlePlayerToggle;

    [Header("Mapa")]
    [Tooltip("Výběr mapy v menu – odsud se bere, kterou scénu načíst.")]
    [SerializeField] private MapSelectMenu mapSelectMenu;

    [Header("Bitva na pozadí")]
    [Tooltip("Bitva na pozadí menu. Běží na vlastní síti, kterou je před hrou potřeba vypnout.")]
    [SerializeField] private MenuBattle menuBattle;

    public void SetLocalhostMode(bool value)
    {
        localhostMode = value;

        Debug.Log($"Network mode: {(localhostMode ? "LOCAL/IP" : "RELAY")}");
    }

    /// <summary>
    /// Spustí se samo při startu hry, ještě před načtením první scény (i když se hra pustí rovnou z mapy).
    /// - Hra běží dál i v okně bez focusu. Jinak se okno, na které hráč zrovna neklikl
    ///   (třeba virtuální hráč v Multiplayer Play Mode), zpomalí a jednotky na něm cukají.
    /// - Omezí počet snímků. Bez omezení hra jela stovky FPS a dvě instance (editor + virtuální hráč)
    ///   se praly o procesor a grafiku, takže ta druhá trhaně běžela.
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void SetupFrameRate()
    {
        Application.runInBackground = true;
        Application.targetFrameRate = 60;
        Debug.Log("[Network] Hra běží i bez focusu okna, snímky omezené na 60 FPS");
    }

    private void Start()
    {
        if (NetworkManager.Singleton != null)
        {
            NetworkManager.Singleton.OnClientConnectedCallback += OnClientConnected;
        }
        localhostMode = localhostToggle != null && localhostToggle.isOn;
    }

    private void OnDestroy()
    {
        if (NetworkManager.Singleton != null)
        {
            NetworkManager.Singleton.OnClientConnectedCallback -= OnClientConnected;
        }
    }

    // =========================================================
    // INITIALIZE UNITY SERVICES
    // =========================================================

    private async Task InitializeUnityServices()
    {
        if (!servicesInitialized)
        {
            await UnityServices.InitializeAsync();

            servicesInitialized = true;
        }

        if (!AuthenticationService.Instance.IsSignedIn)
        {
            await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }
    }

    // =========================================================
    // HOST
    // =========================================================

    public async void Host()
    {
        // Bitva na pozadí menu běží na vlastní síti – před skutečnou hrou ji vypneme
        if (menuBattle != null) await menuBattle.StopBattle();

        if (NetworkManager.Singleton.IsListening)
        {
            Debug.LogWarning("Network is already running.");
            return;
        }

        // Hra pro jednoho hráče se spustí hned, bez Relay a bez čekání
        if (IsSinglePlayerSelected())
        {
            StartSinglePlayer();
            return;
        }

        if (localhostMode)
        {
            StartLocalHost();
        }
        else
        {
            await StartRelayHost();
        }
    }

    // =========================================================
    // SINGLE PLAYER
    // =========================================================

    /// <summary>
    /// Chce hráč hrát sám? Buď zapnul přepínač v menu, nebo vybral mapu jen pro jednoho (testovací bitva).
    /// </summary>
    private bool IsSinglePlayerSelected()
    {
        if (singlePlayerToggle != null && singlePlayerToggle.isOn) return true;
        if (mapSelectMenu != null && mapSelectMenu.SelectedIsSinglePlayer) return true;
        return false;
    }

    private void StartSinglePlayer()
    {
        // Jen na tomto počítači, nikdo další se nepřipojuje
        UnityTransport transport = NetworkManager.Singleton.GetComponent<UnityTransport>();
        transport.SetConnectionData("127.0.0.1", 7777);

        if (!NetworkManager.Singleton.StartHost())
        {
            Debug.LogError("[Network] Nepodařilo se spustit hru pro jednoho hráče.");
            return;
        }

        string sceneName = GetSelectedSceneName();
        Debug.Log($"[Network] Spouštím mapu pro jednoho hráče: {sceneName}");
        NetworkManager.Singleton.SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
    }

    /// <summary>
    /// Název scény mapy, kterou hráč vybral v menu (výchozí Mapa2).
    /// </summary>
    private string GetSelectedSceneName()
    {
        if (mapSelectMenu == null) return "Mapa2";
        return mapSelectMenu.SelectedSceneName;
    }

    // =========================================================
    // LOCAL HOST
    // =========================================================

    private void StartLocalHost()
    {
        UnityTransport transport =
            NetworkManager.Singleton.GetComponent<UnityTransport>();

        // 0.0.0.0 znamená, že server naslouchá na všech
        // dostupných síťových rozhraních.
        transport.SetConnectionData(
            "0.0.0.0",
            7777
        );

        bool started = NetworkManager.Singleton.StartHost();

        if (!started)
        {
            Debug.LogError("Failed to start local Host.");
            return;
        }

        Debug.Log("Local Host started on port 7777.");
    }

    // =========================================================
    // RELAY HOST
    // =========================================================

    private async Task StartRelayHost()
    {
        try
        {
            Debug.Log("Initializing Unity Services...");

            await InitializeUnityServices();

            Debug.Log("Creating Relay allocation...");

            Allocation allocation =
                await RelayService.Instance.CreateAllocationAsync(
                    maxConnections
                );

            string joinCode =
                await RelayService.Instance.GetJoinCodeAsync(
                    allocation.AllocationId
                );

            Debug.Log($"Relay Join Code: {joinCode}");

            if (joinCodeText != null)
            {
                joinCodeText.text = joinCode;
            }

            UnityTransport transport =
                NetworkManager.Singleton.GetComponent<UnityTransport>();

            transport.SetRelayServerData(
                AllocationUtils.ToRelayServerData(
                    allocation,
                    "dtls"
                )
            );

            bool started = NetworkManager.Singleton.StartHost();

            if (!started)
            {
                Debug.LogError("Failed to start Relay Host.");
                return;
            }

            Debug.Log($"Relay Host started. Join Code: {joinCode}");
        }
        catch (Exception e)
        {
            Debug.LogError($"Relay Host failed: {e}");
        }
    }

    // =========================================================
    // JOIN
    // =========================================================

    public async void Join()
    {
        // Bitva na pozadí menu běží na vlastní síti – před připojením ji vypneme
        if (menuBattle != null) await menuBattle.StopBattle();

        if (NetworkManager.Singleton.IsListening)
        {
            Debug.LogWarning("Network is already running.");
            return;
        }

        if (localhostMode)
        {
            StartLocalClient();
        }
        else
        {
            await StartRelayClient();
        }
    }

    // =========================================================
    // LOCAL CLIENT
    // =========================================================

    private void StartLocalClient()
    {
        UnityTransport transport =
            NetworkManager.Singleton.GetComponent<UnityTransport>();

        string ip = "127.0.0.1";

        if (ipInput != null && !string.IsNullOrWhiteSpace(ipInput.text))
        {
            ip = ipInput.text.Trim();
        }

        transport.SetConnectionData(
            ip,
            7777
        );

        bool started = NetworkManager.Singleton.StartClient();

        if (!started)
        {
            Debug.LogError("Failed to start local Client.");
            return;
        }

        Debug.Log($"Local Client connecting to {ip}:7777");
    }

    // =========================================================
    // RELAY CLIENT
    // =========================================================

    private async Task StartRelayClient()
    {
        string joinCode = "";

        if (joinCodeInput != null)
        {
            joinCode = joinCodeInput.text.Trim();
        }

        if (string.IsNullOrEmpty(joinCode))
        {
            Debug.LogError("Join Code is empty.");
            return;
        }

        try
        {
            Debug.Log($"Joining Relay with code: {joinCode}");

            await InitializeUnityServices();

            JoinAllocation allocation =
                await RelayService.Instance.JoinAllocationAsync(
                    joinCode
                );

            UnityTransport transport =
                NetworkManager.Singleton.GetComponent<UnityTransport>();

            transport.SetRelayServerData(
                AllocationUtils.ToRelayServerData(
                    allocation,
                    "dtls"
                )
            );

            bool started = NetworkManager.Singleton.StartClient();

            if (!started)
            {
                Debug.LogError("Failed to start Relay Client.");
                return;
            }

            Debug.Log("Relay Client started successfully.");
        }
        catch (Exception e)
        {
            Debug.LogError($"Relay Join failed: {e}");
        }
    }

    // =========================================================
    // CLIENT CONNECTED
    // =========================================================

    private void OnClientConnected(ulong clientId)
    {
        if (!NetworkManager.Singleton.IsHost)
            return;

        // Ignoruj samotného hosta.
        if (clientId == NetworkManager.Singleton.LocalClientId)
            return;

        Debug.Log($"Client {clientId} connected.");

        NetworkManager.Singleton.SceneManager.LoadScene(
            GetSelectedSceneName(),
            LoadSceneMode.Single
        );
    }
}
