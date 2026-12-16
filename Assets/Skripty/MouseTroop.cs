using Unity.Netcode;
using UnityEngine;

[RequireComponent(typeof(GenericAttacker))]
public class MouseTroop : Troop, IGenericAttackerCallbacks
{
    [Header("Mouse – útok")]
    [SerializeField] private string shootingAnimationBool = "isShooting";

    private GenericAttacker attacker;

    public override void OnSpawned()
    {
        attacker = GetComponent<GenericAttacker>();
    }

    public float GetAttackCooldown(float defaultCooldown) => AttackSpeed;

    /// <summary>
    /// Když jednotka přestane střílet, vypne animaci střelby.
    /// </summary>
    public void OnAttackTargetChanged(Animator attackAnimator, IDamageable target)
    {
        // S novým cílem se animace nezapíná – zbraň se ještě nabíjí
        // a zpětný ráz by se přehrál bez výstřelu. Zapne ji až OnAttackAnimation.
        if (target == null)
            SetShootingAnimation(attackAnimator, false);
    }

    /// <summary>
    /// Volá se při každém skutečném výstřelu, na hostovi i na klientech.
    /// </summary>
    public void OnAttackAnimation(Animator attackAnimator, IDamageable target)
    {
        SetShootingAnimation(attackAnimator, true);
    }

    private void SetShootingAnimation(Animator attackAnimator, bool shooting)
    {
        if (attackAnimator == null || string.IsNullOrWhiteSpace(shootingAnimationBool))
            return;

        attackAnimator.SetBool(shootingAnimationBool, shooting);
    }

    [ServerRpc]
    public void RequestForceAttackServerRpc(ServerRpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId || attacker == null)
            return;

        attacker.TryAcquireTargetServer();
    }
}
