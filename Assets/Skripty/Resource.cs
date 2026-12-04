using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Druhy surovin na mapě. Podle typu inspektor najde správný popisek.
/// </summary>
public enum ResourceType
{
    Krystal,
    Scrap
}

/// <summary>
/// Základní třída pro sběratelné suroviny na mapě (Corium a případně další
/// typy v budoucnu). Konkrétní chování těžby (kolik se ubere, co se stane
/// po vyčerpání, komu se surovina připíše) řeší potomci - viz Corium.
/// </summary>
public abstract class Resource : NetworkBehaviour, IHarvestable
{
    public NetworkVariable<int> CoriumAmount = new(writePerm: NetworkVariableWritePermission.Server);
    // Kolik coria surovina měla na začátku – inspektor ukazuje "zbývá / max"
    public NetworkVariable<int> MaxCoriumAmount = new(writePerm: NetworkVariableWritePermission.Server);
    public int SpawnAmount = 100; // výchozí množství coria při spawnování resource

    [Header("Označení výběru")]
    [Tooltip("Velikost kroužku Unit Selection pod surovinou (násobí se ještě nastavením v Inspector skriptu).")]
    public float SelectionScale = 1f;

    /// <summary>
    /// Typ suroviny pro inspektor. Základ je krystal, Scrap si to přepíše.
    /// </summary>
    public virtual ResourceType Type
    {
        get { return ResourceType.Krystal; }
    }
    public bool Depleted => CoriumAmount.Value <= 0;
    public Transform HarvestTransform => transform;

    /// <summary>
    /// Server-side metoda (NENÍ to Rpc) - volá ji server sám za sebe
    /// z Cargo.UpdateTroop, poté co si už dřív přes
    /// RequestHarvestTargetServerRpc ověřil, že daná jednotka smí tento
    /// resource těžit. Nejde o síťové volání, které by překračovalo hranici
    /// klient/server, takže žádnou RpcParams/ownership kontrolu tu řešit
    /// nemusíme - tu už udělalo Cargo při přijetí cíle.
    /// </summary>
    public override void OnNetworkSpawn()
    {
        if (IsServer)
        {
            CoriumAmount.Value = SpawnAmount; // Příklad: výchozí množství coria
            MaxCoriumAmount.Value = SpawnAmount;
        }
    }
    public virtual void DepleteResource(Troop harvester, int amount)
    {
    }

    [ClientRpc]
    public virtual void DepleteAnimationClientRpc()
    {
        // Zde můžete přidat animaci vyčerpání resource, pokud je potřeba
    }
}
