using UnityEngine;

public class ButtonSound : MonoBehaviour, ISoundVolume
{
    [SerializeField] private AudioClip audioClip;
    [SerializeField] private AudioSource audioSource;

    // Hlasitost z menu pauzy v procentech
    private float soundVolumePercent = 100f;

    private void Awake()
    {
        // Hlasitost, kterou si hráč nastavil v menu pauzy
        SetSoundVolume(PlayerPrefs.GetFloat(PauseMenu.SoundVolumeKey, 100f));
    }

    /// <summary>
    /// Nastaví hlasitost zvuku tlačítka v procentech (0–100).
    /// </summary>
    public void SetSoundVolume(float percent)
    {
        soundVolumePercent = Mathf.Clamp(percent, 0f, 100f);
    }

    /// <summary>
    /// Vrátí nastavenou hlasitost v procentech (0–100).
    /// </summary>
    public float GetSoundVolume()
    {
        return soundVolumePercent;
    }

    // Assign this method to the Button's On Click() event in the Inspector.
    public void PlaySound()
    {
        if (audioSource == null || audioClip == null)
        {
            Debug.LogWarning("ButtonSound needs an AudioSource and an AudioClip.", this);
            return;
        }

        audioSource.PlayOneShot(audioClip, soundVolumePercent / 100f);
    }
}