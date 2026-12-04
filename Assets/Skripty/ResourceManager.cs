using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Záznam o nebezpečí na mapě: tady jsme potkali nepřítele s touto silou.
/// Podle těchto záznamů si AI sběru vybírá bezpečnější suroviny.
/// </summary>
public class ResourceDanger
{
    public Vector3 Position;
    // Odhad bojové síly nepřítele, kterého jsme tu viděli
    public float EnemyStrength;
    // Kdy jsme nepřítele tu viděli naposledy (Time.time)
    public float LastSeenTime;
    // Jen pro logy – kdo tu byl (skupina nebo budova)
    public string Source;
}

public class ResourceManager : NetworkBehaviour
{
    [Header("Paměť nebezpečí")]
    [Tooltip("Jak daleko od místa nebezpečí se suroviny považují za ohrožené.")]
    [SerializeField] private float dangerRadius = 20f;
    [Tooltip("Za kolik sekund se nebezpečí samo zapomene. 0 = nezapomíná se, dokud ho někdo neověří.")]
    [SerializeField] private float dangerForgetTime = 240f;

    private readonly HashSet<Resource> resources = new();

    // Všechna místa, kde jsme potkali nepřítele (vede jen server)
    private readonly List<ResourceDanger> dangers = new List<ResourceDanger>();

    public HashSet<Resource> Resources => resources;
    public List<ResourceDanger> Dangers { get { return dangers; } }
    public float DangerRadius { get { return dangerRadius; } }

    public override void OnNetworkSpawn()
    {
        if (!IsServer)
            return;

        resources.Clear();

        foreach (Resource resource in FindObjectsByType<Resource>(
                     FindObjectsInactive.Include,
                     FindObjectsSortMode.None))
        {
            resources.Add(resource);
        }
    }

    private void Update()
    {
        if (!IsServer) return;
        ForgetOldDangers();
    }

    public bool RegisterScrap(Scrap scrap)
    {
        Debug.Log("[ResourceManager] Registrace scrap");
        scrap.resourceManager = this;
        return resources.Add(scrap);
    }

    public void UnRegisterScrap(Scrap scrap)
    {
        Debug.Log("[ResourceManager] Deregistrace scrap");
        resources.Remove(scrap);
    }


    #region Paměť nebezpečí

    /// <summary>
    /// Zapíše, že na této pozici byl nepřítel s danou silou.
    /// Když už blízko nějaký záznam je, jen ho aktualizuje (aby se záznamy nehromadily).
    /// </summary>
    public void ReportDanger(Vector3 position, float enemyStrength, string source)
    {
        if (enemyStrength <= 0f) return;

        ResourceDanger existing = FindDangerNear(position, dangerRadius * 0.5f);

        if (existing != null)
        {
            // Pamatujeme si tu nejsilnější skupinu, kterou jsme tu viděli
            if (enemyStrength > existing.EnemyStrength)
                existing.EnemyStrength = enemyStrength;

            existing.Position = position;
            existing.LastSeenTime = Time.time;
            existing.Source = source;
            return;
        }

        ResourceDanger danger = new ResourceDanger();
        danger.Position = position;
        danger.EnemyStrength = enemyStrength;
        danger.LastSeenTime = Time.time;
        danger.Source = source;
        dangers.Add(danger);

        Debug.Log($"[ResourceManager] Nové nebezpečí u {position}, síla {enemyStrength}, zdroj {source}");
    }

    /// <summary>
    /// Naše jednotka byla blízko a nikoho neviděla – nebezpečí v tomto okolí smažeme.
    /// </summary>
    public void ClearDangersNear(Vector3 position, float radius)
    {
        for (int i = dangers.Count - 1; i >= 0; i--)
        {
            if (FlatDistance(dangers[i].Position, position) <= radius)
            {
                Debug.Log($"[ResourceManager] Nebezpečí u {dangers[i].Position} ověřeno jako bezpečné, mažu");
                dangers.RemoveAt(i);
            }
        }
    }

    /// <summary>Smaže všechna nebezpečí (např. když to hráč resetuje).</summary>
    public void ClearAllDangers()
    {
        dangers.Clear();
        Debug.Log("[ResourceManager] Všechna nebezpečí smazána");
    }

    /// <summary>Součet síly všech nepřátel zapamatovaných v okolí pozice.</summary>
    public float GetDangerStrengthNear(Vector3 position)
    {
        float strength = 0f;

        foreach (ResourceDanger danger in dangers)
        {
            if (FlatDistance(danger.Position, position) <= dangerRadius)
                strength += danger.EnemyStrength;
        }

        return strength;
    }

    /// <summary>
    /// Součet síly nepřátel, kteří jsou blízko cesty mezi dvěma body
    /// (např. mezi základnou a surovinou).
    /// </summary>
    public float GetDangerStrengthOnPath(Vector3 from, Vector3 to)
    {
        float strength = 0f;

        foreach (ResourceDanger danger in dangers)
        {
            Vector3 closest = ClosestPointOnLine(from, to, danger.Position);

            if (FlatDistance(danger.Position, closest) <= dangerRadius)
                strength += danger.EnemyStrength;
        }

        return strength;
    }

    // Najde záznam nebezpečí blízko pozice, nebo null.
    private ResourceDanger FindDangerNear(Vector3 position, float radius)
    {
        foreach (ResourceDanger danger in dangers)
        {
            if (FlatDistance(danger.Position, position) <= radius)
                return danger;
        }

        return null;
    }

    // Staré záznamy, které už dlouho nikdo neviděl, zapomeneme.
    private void ForgetOldDangers()
    {
        if (dangerForgetTime <= 0f) return;

        for (int i = dangers.Count - 1; i >= 0; i--)
        {
            if (Time.time - dangers[i].LastSeenTime > dangerForgetTime)
            {
                Debug.Log($"[ResourceManager] Nebezpečí u {dangers[i].Position} zapomenuto (dlouho neviděno)");
                dangers.RemoveAt(i);
            }
        }
    }

    // Nejbližší bod na úsečce from-to k danému bodu.
    private static Vector3 ClosestPointOnLine(Vector3 from, Vector3 to, Vector3 point)
    {
        Vector3 line = to - from;
        line.y = 0f;
        Vector3 toPoint = point - from;
        toPoint.y = 0f;

        float lengthSqr = line.sqrMagnitude;
        if (lengthSqr < 0.01f) return from;

        // 0 = začátek úsečky, 1 = konec
        float t = Vector3.Dot(toPoint, line) / lengthSqr;
        t = Mathf.Clamp01(t);

        return from + (to - from) * t;
    }

    // Vzdálenost bez výšky.
    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }

    #endregion


    #region Paměť průzkumu

    // Kdy naši průzkumníci naposledy byli u krystalu (Time.time). Vede jen server.
    private readonly Dictionary<Resource, float> scoutVisitTimes = new Dictionary<Resource, float>();

    /// <summary>Zapíše, že průzkumníci právě byli u tohoto krystalu.</summary>
    public void MarkScouted(Resource resource)
    {
        if (resource == null) return;
        scoutVisitTimes[resource] = Time.time;
    }

    /// <summary>Kdy jsme u krystalu byli naposledy. Vrací -1, když jsme tam ještě nebyli.</summary>
    public float GetScoutVisitTime(Resource resource)
    {
        float visitTime;
        if (resource != null && scoutVisitTimes.TryGetValue(resource, out visitTime))
            return visitTime;

        return -1f;
    }

    #endregion
}
