using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(GenericAttacker))]
public class LaserTower : Building, IGenericAttackerCallbacks
{
    public override BuildingType Type => BuildingType.LaserTower;

    [Header("Laser Tower – cílení")]
    [SerializeField] private Transform turretPivot;
    [SerializeField] private float turretRotationSpeed = 180f;
    [SerializeField] private string shootingAnimationBool = "isShooting";

    [Header("Laser Tower – spotřeba energie")]
    [Tooltip("Kolikrát víc energie věž spotřebuje, když střílí. V klidu platí EnergyConsumption z prefabu.")]
    [SerializeField, Min(1)] private int shootingEnergyMultiplier = 10;

    private IDamageable currentTarget;
    // Spotřeba v klidu (hodnota z prefabu). -1 = ještě jsme si ji nezapamatovali.
    private int idleEnergyConsumption = -1;

    public float GetAttackCooldown(float defaultCooldown) => defaultCooldown;

    public void OnAttackTargetChanged(Animator attackAnimator, IDamageable target)
    {
        currentTarget = target;
        UpdateEnergyConsumption(target != null);

        if (attackAnimator != null && !string.IsNullOrWhiteSpace(shootingAnimationBool))
            attackAnimator.SetBool(shootingAnimationBool, target != null);
    }

    /// <summary>
    /// Když věž střílí, bere víc energie (proto se vyplatí baterie jako zásoba na boj).
    /// Spotřebu platí server v Building.UpdateOperation, tady se jen mění její výše.
    /// </summary>
    private void UpdateEnergyConsumption(bool isShooting)
    {
        if (idleEnergyConsumption < 0)
            idleEnergyConsumption = EnergyConsumption;

        if (isShooting)
            EnergyConsumption = idleEnergyConsumption * shootingEnergyMultiplier;
        else
            EnergyConsumption = idleEnergyConsumption;
    }

    public void OnAttackAnimation(Animator attackAnimator, IDamageable target)
    {
        // Bool is controlled by the current target, not by the delayed shot effect RPC.
    }

    private void LateUpdate()
    {
        if (currentTarget == null || turretPivot == null)
            return;

        Component targetComponent = currentTarget as Component;
        if (targetComponent == null)
            return;

        Vector3 direction = targetComponent.transform.position - turretPivot.position;
        direction.y = 0f;

        if (direction.sqrMagnitude < 0.001f)
            return;

        Quaternion targetRotation = Quaternion.LookRotation(direction);
        turretPivot.rotation = Quaternion.RotateTowards(
            turretPivot.rotation,
            targetRotation,
            turretRotationSpeed * Time.deltaTime);
    }


}
