using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Menu na klávese Esc: vzdát se a nastavení kamery (zoom, WASD, otáčení).
/// Otevírá a zavírá ho MainUI, protože tam se Esc už zpracovává.
/// </summary>
public class PauseMenu : NetworkBehaviour
{
    [Header("Panel")]
    [Tooltip("Panel menu, který se zapíná a vypíná klávesou Esc.")]
    [SerializeField] private GameObject menuPanel;

    [Header("Nastavení kamery")]
    [Tooltip("Slider rychlosti zoomu kolečkem.")]
    [SerializeField] private Slider zoomSlider;
    [Tooltip("Slider rychlosti pohybu kamery WASD.")]
    [SerializeField] private Slider moveSpeedSlider;
    [Tooltip("Slider citlivosti otáčení kamery při držení kolečka.")]
    [SerializeField] private Slider rotationSlider;

    [Header("Zvuk")]
    [Tooltip("Slider hlasitosti hudby (0–1). Na nule se hudba vypne.")]
    [SerializeField] private Slider musicSlider;

    [Header("Tlačítka")]
    [Tooltip("Tlačítko Vzdát se.")]
    [SerializeField] private Button surrenderButton;

    private CameraController cameraController;
    private Music music;

    public bool IsOpen = false;

    private void Start()
    {
        cameraController = GetComponent<CameraController>();
        music = GetComponent<Music>();

        if (menuPanel != null)
            menuPanel.SetActive(false);

        if (!IsOwner) return;

        if (zoomSlider != null)
            zoomSlider.onValueChanged.AddListener(OnZoomChanged);
        if (moveSpeedSlider != null)
            moveSpeedSlider.onValueChanged.AddListener(OnMoveSpeedChanged);
        if (rotationSlider != null)
            rotationSlider.onValueChanged.AddListener(OnRotationChanged);
        if (musicSlider != null)
            musicSlider.onValueChanged.AddListener(OnMusicVolumeChanged);
        if (surrenderButton != null)
            surrenderButton.onClick.AddListener(OnSurrenderClicked);
    }

    /// <summary>
    /// Otevře menu a nastaví slidery na aktuální hodnoty kamery.
    /// </summary>
    public void Open()
    {
        if (menuPanel == null) return;

        // Slidery se naplní před zapnutím panelu, ať ukazují skutečné hodnoty
        if (cameraController != null)
        {
            if (zoomSlider != null)
                zoomSlider.SetValueWithoutNotify(cameraController.GetRychlostZoomu());
            if (moveSpeedSlider != null)
                moveSpeedSlider.SetValueWithoutNotify(cameraController.GetRychlostPohybu());
            if (rotationSlider != null)
                rotationSlider.SetValueWithoutNotify(cameraController.GetCitlivostOtaceni());
        }

        if (music != null && musicSlider != null)
            musicSlider.SetValueWithoutNotify(music.GetVolume());

        menuPanel.SetActive(true);
        IsOpen = true;
    }

    /// <summary>
    /// Zavře menu.
    /// </summary>
    public void Close()
    {
        if (menuPanel != null)
            menuPanel.SetActive(false);
        IsOpen = false;
    }

    private void OnZoomChanged(float value)
    {
        if (cameraController != null)
            cameraController.SetRychlostZoomu(value);
    }

    private void OnMoveSpeedChanged(float value)
    {
        if (cameraController != null)
            cameraController.SetRychlostPohybu(value);
    }

    private void OnRotationChanged(float value)
    {
        if (cameraController != null)
            cameraController.SetCitlivostOtaceni(value);
    }

    private void OnMusicVolumeChanged(float value)
    {
        if (music != null)
            music.SetVolume(value);
    }

    private void OnSurrenderClicked()
    {
        Close();
        SurrenderServerRpc();
    }

    // Konec hry řeší server, klient ho jen požádá
    [ServerRpc]
    private void SurrenderServerRpc()
    {
        BuildingInteractor buildingInteractor = GetComponent<BuildingInteractor>();
        if (buildingInteractor != null)
            buildingInteractor.Surrender();
    }
}
