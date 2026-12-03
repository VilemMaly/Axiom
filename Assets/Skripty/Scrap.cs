using Unity.Netcode;
using UnityEngine;

public class Scrap : Resource
{   
    public GameObject visual;
    public ResourceManager resourceManager;

    public override ResourceType Type
    {
        get { return ResourceType.Scrap; }
    }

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

            // Odregistrovat jen na serveru – resourceManager se nastavuje jen tady
            if (resourceManager != null)
                resourceManager.UnRegisterScrap(this);

            // Síťový objekt musí zničit server přes Despawn, klientům zmizí sám
            GetComponent<NetworkObject>().Despawn();
        }
    }

    public void setCoriumAmount(int coriumAmount)
    {
        if(!IsServer)
            return;
        CoriumAmount.Value = coriumAmount;
        MaxCoriumAmount.Value = coriumAmount;
    }
    public override void OnNetworkSpawn()
    {
        Debug.Log($"[Scrap] Scrap spawn s {CoriumAmount.Value} hodnotou");
    }

    [ClientRpc]
    public override void DepleteAnimationClientRpc()
    {
        // Sem případně animace vyčerpání šrotu.
        // Neodregistrovávat ani neničit tady: na klientovi je resourceManager null
        // (dřív to házelo NullReferenceException) a klient nesmí ničit síťový objekt.
    }
}
