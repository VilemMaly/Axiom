using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Občas pustí ambientní hudbu (Map_theme_v1 / v2) ve vhodnou chvíli:
/// když hráč objeví další krystaly, cizí budovu nebo cizí jednotku.
/// Šance je malá a mezi skladbami je pauza, ať hraje jen 1–2× za hru.
/// Běží jen na počítači hráče, kterému patří (hudba se nesynchronizuje).
/// </summary>
public class Music : NetworkBehaviour
{
    [Header("Zvuk")]
    [Tooltip("AudioSource, přes který hraje hudba (2D, bez smyčky).")]
    [SerializeField] private AudioSource audioSource;
    [Tooltip("Ambientní skladby, ze kterých se náhodně vybírá.")]
    [SerializeField] private AudioClip[] clips;

    [Header("Krystaly")]
    [Tooltip("Po kolika objevených krystalech se zkusí pustit hudba.")]
    [SerializeField] private int crystalsPerChance = 5;
    [Tooltip("Šance (0–1), že se hudba pustí po objevení dalších krystalů.")]
    [SerializeField] private float crystalChance = 0.1f;

    [Header("Nepřátelé")]
    [Tooltip("Šance (0–1) při objevení nové cizí budovy.")]
    [SerializeField] private float enemyBuildingChance = 0.05f;
    [Tooltip("Šance (0–1) při objevení nové cizí jednotky.")]
    [SerializeField] private float enemyTroopChance = 0.02f;

    [Header("Časování")]
    [Tooltip("Kolik sekund po začátku hry se hudba ještě nesmí pustit.")]
    [SerializeField] private float startDelay = 120f;
    [Tooltip("Minimální pauza v sekundách mezi dvěma skladbami.")]
    [SerializeField] private float minPauseBetweenTracks = 600f;
    [Tooltip("Jak často (v sekundách) se kontroluje, co hráč nově objevil.")]
    [SerializeField] private float checkInterval = 2f;

    // Klíč, pod kterým se hlasitost ukládá mezi hrami
    private const string VolumeKey = "MusicVolume";

    // Co už hráč viděl – každá věc se počítá jen jednou za hru
    private HashSet<Resource> seenCrystals = new HashSet<Resource>();
    private HashSet<Building> seenEnemyBuildings = new HashSet<Building>();
    private HashSet<Troop> seenEnemyTroops = new HashSet<Troop>();

    private int crystalsSinceLastChance = 0;
    private float nextCheckTime = 0f;
    private float nextAllowedPlayTime = 0f;
    private float volume = 1f;

    public override void OnNetworkSpawn()
    {
        // Hudbu slyší jen hráč u svého počítače
        if (!IsOwner)
        {
            enabled = false;
            return;
        }

        volume = PlayerPrefs.GetFloat(VolumeKey, 1f);
        if (audioSource != null)
        {
            audioSource.loop = false;
            audioSource.playOnAwake = false;
            audioSource.volume = volume;
        }

        nextAllowedPlayTime = Time.time + startDelay;
    }

    private void Update()
    {
        if (Time.time < nextCheckTime) return;
        nextCheckTime = Time.time + checkInterval;

        CheckCrystals();
        CheckEnemyBuildings();
        CheckEnemyTroops();
    }

    /// <summary>
    /// Vrátí aktuální hlasitost hudby (0–1) – pro slider v menu.
    /// </summary>
    public float GetVolume()
    {
        return volume;
    }

    /// <summary>
    /// Nastaví hlasitost hudby (0–1). Na nule se hudba úplně vypne.
    /// </summary>
    public void SetVolume(float value)
    {
        volume = Mathf.Clamp01(value);
        PlayerPrefs.SetFloat(VolumeKey, volume);

        if (audioSource == null) return;
        audioSource.volume = volume;

        if (volume <= 0f && audioSource.isPlaying)
            audioSource.Stop();
    }

    /// <summary>
    /// Najde nově objevené krystaly. Každých pár krystalů je šance na hudbu.
    /// </summary>
    private void CheckCrystals()
    {
        Resource[] resources = FindObjectsByType<Resource>(FindObjectsSortMode.None);
        foreach (Resource resource in resources)
        {
            if (resource.Type != ResourceType.Krystal) continue;
            if (seenCrystals.Contains(resource)) continue;
            if (!CanISeePosition(resource.transform.position)) continue;

            seenCrystals.Add(resource);
            crystalsSinceLastChance++;

            if (crystalsSinceLastChance >= crystalsPerChance)
            {
                crystalsSinceLastChance = 0;
                TryPlay(crystalChance, "objeveno " + crystalsPerChance + " krystalů");
            }
        }
    }

    /// <summary>
    /// Najde cizí budovy, které se právě objevily z mlhy války.
    /// </summary>
    private void CheckEnemyBuildings()
    {
        foreach (Building building in Building.AllBuildings)
        {
            if (building == null || building.IsMine()) continue;
            if (seenEnemyBuildings.Contains(building)) continue;
            if (!building.IsModelVisibleLocally()) continue;

            seenEnemyBuildings.Add(building);
            TryPlay(enemyBuildingChance, "objevena cizí budova");
        }
    }

    /// <summary>
    /// Najde cizí jednotky, které se právě objevily z mlhy války.
    /// </summary>
    private void CheckEnemyTroops()
    {
        foreach (Troop troop in Troop.AllTroops)
        {
            if (troop == null || troop.IsMine()) continue;
            if (seenEnemyTroops.Contains(troop)) continue;
            if (!troop.IsModelVisibleLocally()) continue;

            seenEnemyTroops.Add(troop);
            TryPlay(enemyTroopChance, "objevena cizí jednotka");
        }
    }

    /// <summary>
    /// Vidí na dané místo některá moje jednotka nebo budova?
    /// </summary>
    private bool CanISeePosition(Vector3 position)
    {
        foreach (Troop troop in Troop.AllTroops)
        {
            if (troop == null || !troop.IsMine()) continue;
            if (Vector3.Distance(troop.transform.position, position) <= troop.SightRange) return true;
        }

        foreach (Building building in Building.AllBuildings)
        {
            if (building == null || !building.IsMine()) continue;
            if (Vector3.Distance(building.transform.position, position) <= building.SightRange) return true;
        }

        return false;
    }

    /// <summary>
    /// S danou šancí pustí náhodnou skladbu – jen když zrovna nic nehraje
    /// a od minulé skladby uběhla dost dlouhá pauza.
    /// </summary>
    private void TryPlay(float chance, string reason)
    {
        if (audioSource == null || clips == null || clips.Length == 0) return;
        if (volume <= 0f) return;
        if (audioSource.isPlaying) return;
        if (Time.time < nextAllowedPlayTime) return;
        if (Random.value > chance) return;

        AudioClip clip = clips[Random.Range(0, clips.Length)];
        audioSource.clip = clip;
        audioSource.Play();

        // Další skladba nejdřív po dohrání téhle a pauze
        nextAllowedPlayTime = Time.time + clip.length + minPauseBetweenTracks;
        Debug.Log($"[Music] Hraje {clip.name} ({reason})");
    }
}
