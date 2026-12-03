using System;
using Unity.Netcode;
using Unity.VisualScripting;
using UnityEngine;

public class Core : Building
{

    public override BuildingType Type => BuildingType.Core;
    private Animator animace;
    public event Action<ulong> coreNotFunctional;

    [Header("Sklad coria")]
    [Tooltip("Kolik coria se vejde do Core.")]
    [SerializeField] private int coriumCapacity = 1000;
    [Tooltip("Kolik coria je v Core hned na začátku hry.")]
    [SerializeField] private int startingCorium = 1000;

    // Počáteční corium se smí dát jen jednou
    private bool startingCoriumGiven = false;

    public override void OnBuilt()
    {
        // OnBuilt se volá z OnNetworkSpawn, takže IsOperational už je true
        // a OwnerResources už je nastavené (na serveru)
        animace = this.GameObject().GetComponent<Animator>();
        GiveStartingCorium();
    }

    public override int GetCoriumCapacity()
    {
        return coriumCapacity;
    }

    /// <summary>
    /// Vloží do Core počáteční corium hráče (jen jednou, jen server).
    /// </summary>
    private void GiveStartingCorium()
    {
        if (!IsServer || startingCoriumGiven) return;

        startingCoriumGiven = true;
        PutCorium(startingCorium);
        Debug.Log($"[Core] {name} dostal počáteční corium {CoriumInStorage.Value} pro hráče {OwnerClientId}");
    }

    public override void onDestroy()
    {
        coreNotFunctional?.Invoke(OwnerClientId);
    }

    [ClientRpc]
    public void OpenAndCloseClientRpc()
    {
    }

    public override void UpdateBuilding()
    {
        // Trojitá pojistka:
        // 1) IsOperational - nastaví se JEN v OnNetworkSpawn, tedy JEN po Spawnu
        // 2) IsServer - těžba se počítá jen na serveru
        // 3) OwnerResources != null - pro jistotu, i kdyby se OnBuilt nějak minul
        if (!IsOperational)
            coreNotFunctional?.Invoke(OwnerClientId);
        if (!IsOperational || !IsServer || OwnerResources == null) return;

    }
    // budoucí animace při spawnu, jak padá z nebe a udělá v zemi díru
}
