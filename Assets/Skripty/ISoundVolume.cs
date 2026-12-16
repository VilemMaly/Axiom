/// <summary>
/// Objekt, který má vlastní zdroje zvuku a jde mu nastavit hlasitost.
/// </summary>
public interface ISoundVolume
{
    /// <summary>Nastaví hlasitost všech zvuků objektu v procentech (0–100).</summary>
    void SetSoundVolume(float percent);

    /// <summary>Vrátí nastavenou hlasitost v procentech (0–100).</summary>
    float GetSoundVolume();
}
