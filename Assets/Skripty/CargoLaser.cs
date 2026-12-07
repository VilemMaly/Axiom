using UnityEngine;

/// <summary>
/// Stálý modrý laserový paprsek Carga – svítí od Carga k věci, kterou zrovna těží,
/// staví nebo do které vykládá. Zapíná a vypíná ho Cargo (viz Cargo.UpdateLaser).
/// Na konci paprsku jiskří částice a svítí malé světlo.
/// </summary>
public class CargoLaser : MonoBehaviour
{
    [Header("Paprsek")]
    [Tooltip("Tenký jasný střed paprsku.")]
    [SerializeField] private LineRenderer coreLine;
    [Tooltip("Široká slabší záře kolem paprsku.")]
    [SerializeField] private LineRenderer glowLine;

    [Header("Konec paprsku")]
    [Tooltip("Objekt na konci paprsku (jiskry a světlo). Posouvá se k cíli.")]
    [SerializeField] private Transform impactPoint;
    [Tooltip("Jiskry na konci paprsku.")]
    [SerializeField] private ParticleSystem impactParticles;

    [Header("Blikání")]
    [Tooltip("O kolik se mění šířka paprsku (0.15 = o 15 %), aby paprsek vypadal živě.")]
    [SerializeField] private float flickerAmount = 0.15f;
    [Tooltip("Jak rychle paprsek bliká.")]
    [SerializeField] private float flickerSpeed = 25f;

    private float coreWidth;
    private float glowWidth;
    private bool isShown;

    private void Awake()
    {
        // Šířky z prefabu si zapamatujeme, blikání je pak jen násobí
        coreWidth = coreLine.widthMultiplier;
        glowWidth = glowLine.widthMultiplier;

        isShown = true;
        Hide();
    }

    /// <summary>
    /// Zapne paprsek (pokud ještě nesvítí) a natáhne ho mezi dva body.
    /// Volá se každý snímek, dokud má paprsek svítit.
    /// </summary>
    public void Show(Vector3 from, Vector3 to)
    {
        if (!isShown)
        {
            isShown = true;
            coreLine.enabled = true;
            glowLine.enabled = true;
            impactPoint.gameObject.SetActive(true);
            impactParticles.Play();
        }

        coreLine.SetPosition(0, from);
        coreLine.SetPosition(1, to);
        glowLine.SetPosition(0, from);
        glowLine.SetPosition(1, to);
        impactPoint.position = to;

        // Šířka trochu kolísá podle sinusu
        float flicker = 1f + Mathf.Sin(Time.time * flickerSpeed) * flickerAmount;
        coreLine.widthMultiplier = coreWidth * flicker;
        glowLine.widthMultiplier = glowWidth * flicker;
    }

    /// <summary>
    /// Vypne paprsek i jiskry.
    /// </summary>
    public void Hide()
    {
        if (!isShown) return;

        isShown = false;
        coreLine.enabled = false;
        glowLine.enabled = false;
        impactParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        impactPoint.gameObject.SetActive(false);
    }
}
