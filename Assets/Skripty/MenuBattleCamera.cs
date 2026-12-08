using UnityEngine;

/// <summary>
/// Kamera bitvy na pozadí menu. Plynule sleduje střed skupiny jednotek,
/// stejně jako hráčova kamera, když má skupinu vybranou. Hráč s ní nehýbe.
/// Natočení kamery se nastavuje ve scéně, skript mění jen polohu.
/// </summary>
public class MenuBattleCamera : MonoBehaviour
{
    [Header("Sledování")]
    [Tooltip("Jak daleko od sledovaného bodu kamera stojí (ve směru pohledu).")]
    [SerializeField] private float distance = 35f;
    [Tooltip("Jak rychle kamera dojíždí za skupinou. Větší = rychleji.")]
    [SerializeField] private float followSmoothness = 1.5f;
    [Tooltip("Do jaké vzdálenosti se jednotky počítají do středu skupiny (zatoulané se nepočítají).")]
    [SerializeField] private float crowdRadius = 12f;

    private TroopGroup followedGroup;
    private Vector3 followedPoint;
    private bool hasPoint;

    /// <summary>
    /// Kamera začne sledovat skupinu.
    /// </summary>
    public void Follow(TroopGroup group)
    {
        followedGroup = group;
    }

    /// <summary>
    /// Kamera zůstane stát na místě.
    /// </summary>
    public void StopFollowing()
    {
        followedGroup = null;
    }

    private void LateUpdate()
    {
        // Když skupina zrovna nemá žádné jednotky (čeká na doplnění), kamera zůstane na posledním místě
        if (followedGroup != null && followedGroup.HasUnits())
        {
            followedPoint = followedGroup.GetCrowdCenter(crowdRadius);
            hasPoint = true;
        }
        if (!hasPoint) return;

        // Kamera se dívá šikmo dolů – couvne od bodu proti směru pohledu,
        // aby bod byl přesně uprostřed obrazu
        Vector3 target = followedPoint - transform.forward * distance;
        transform.position = Vector3.Lerp(transform.position, target, 1f - Mathf.Exp(-followSmoothness * Time.deltaTime));
    }
}
