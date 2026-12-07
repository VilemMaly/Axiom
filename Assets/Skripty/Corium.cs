using Unity.Netcode;
using UnityEngine;

public class Corium : Resource
{
    public Material depletedMat;
    public Renderer visual;
    public override void DepleteResource(Troop harvester, int amount)
    {
        if (!IsServer || Depleted || amount <= 0 || harvester is not Cargo cargo)
            return;

        int actualAmount = Mathf.Min(amount, CoriumAmount.Value);
        if (actualAmount <= 0)
            return;

        CoriumAmount.Value -= actualAmount;
        cargo.AddToCargo(actualAmount);

        if (CoriumAmount.Value <= 0)
        {
            DepleteAnimationClientRpc();
            NotifyDepleted(cargo);
        }
    }

    /// <summary>
    /// Upozorní hráče, jehož sběrač ložisko vytěžil. Kliknutí přesune kameru k ložisku.
    /// </summary>
    private void NotifyDepleted(Cargo cargo)
    {
        // Sběrači AI nemají hráče (Owner je null)
        if (cargo.Group == null || cargo.Group.Owner == null) return;

        HudNotification notification = HudNotifications.Create(NotificationType.Warning,
            "Ložisko vyčerpáno", $"Skupina {cargo.Group.GroupId} vytěžila ložisko coria.");
        notification.Action = NotificationAction.FocusPosition;
        notification.Position = transform.position;
        HudNotifications.SendToPlayer(cargo.Group.Owner.OwnerClientId, notification);
    }

    [ClientRpc]
    public override void DepleteAnimationClientRpc()
    {
        // Zde můžete přidat animaci vyčerpání resource, pokud je potřeba
        visual.material = depletedMat;
        Debug.Log("Resource Depleted");
    }
}
