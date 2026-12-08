using UnityEngine;

[System.Serializable]
public class TroopDamageEffect
{
    public DamageType damageType;
    public AudioClip hitClip;
    public ParticleSystem particle;
}

/// <summary>
/// Přehraje částice a zvuk zásahu podle typu poškození.
/// Volá ho Troop (přes svůj ClientRpc) na každém počítači.
/// Dřív posílal RPC sám, ale sedí na zanořeném NetworkObjectu v prefabu jednotky
/// a ten nemusí být spawnutý (IsSpawned = false) – efekty se pak vůbec nepřehrály.
/// </summary>
public class DamageHitRelay : MonoBehaviour
{
    [Header("Hit efekty")]
    [SerializeField] private TroopDamageEffect[] damageEffects;
    [Tooltip("Zvětšení všech efektů zásahu (1 = původní velikost).")]
    [SerializeField] private float effectScale = 2.5f;
    [Tooltip("Efekt se ukáže uprostřed jednotky (střed collideru), ne u jejích nohou.")]
    [SerializeField] private bool playAtUnitCenter = true;

    [Header("Zvuk")]
    [SerializeField] private AudioSource audioSource;

    private Collider unitCollider;

    private void Awake()
    {
        unitCollider = GetComponentInParent<Collider>();

        // V prefabu není AudioSource nastavený – vezmeme ten z jednotky, ať je zásah slyšet
        if (audioSource == null)
            audioSource = GetComponentInParent<AudioSource>();

        if (damageEffects == null) return;

        // Zvětšení: částice mají Scaling Mode = Local, takže stačí měřítko jejich objektu
        foreach (TroopDamageEffect effect in damageEffects)
        {
            if (effect == null || effect.particle == null) continue;
            effect.particle.transform.localScale = Vector3.one * effectScale;
        }
    }

    /// <summary>Přehraje efekt zásahu na tomto počítači.</summary>
    public void PlayHit(DamageType damageType)
    {
        if (damageEffects == null)
            return;

        foreach (TroopDamageEffect effect in damageEffects)
        {
            if (effect == null || effect.damageType != damageType)
                continue;

            if (effect.particle != null)
            {
                if (playAtUnitCenter && unitCollider != null)
                    effect.particle.transform.position = unitCollider.bounds.center;

                effect.particle.Play();
            }

            if (audioSource != null && effect.hitClip != null)
                audioSource.PlayOneShot(effect.hitClip);

            return;
        }

        Debug.Log($"[DamageHitRelay] Pro typ poškození {damageType} není nastavený efekt zásahu");
    }
}
