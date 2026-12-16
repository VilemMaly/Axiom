using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Optional callbacks implemented by the Building or Troop that owns this component.
/// These let each concrete type handle its own aiming and animation.
/// </summary>
public interface IGenericAttackerCallbacks
{
    float GetAttackCooldown(float defaultCooldown);
    void OnAttackTargetChanged(Animator attackAnimator, IDamageable target);
    void OnAttackAnimation(Animator attackAnimator, IDamageable target);
}

/// <summary>
/// Server-authoritative, reusable attack behaviour for a Building or Troop.
/// Add this component beside the owning Building/Troop.
/// </summary>
public class GenericAttacker : NetworkBehaviour
{
    private static readonly int FireSpeedHash = Animator.StringToHash("fireSpeed");
    private static readonly int FireAnimationSpeedHash = Animator.StringToHash("fireAnimationSpeed");
    private static readonly int FireCooldownHash = Animator.StringToHash("fireCooldown");

    [Header("Attack")]
    [SerializeField] private DamageType damageType = DamageType.BigAutomaticGun;
    [SerializeField] private Transform firePoint;
    [SerializeField] private bool alternateFirePoints;
    [SerializeField] private Transform alternateFirePoint;
    [SerializeField] private ParticleSystem shotParticle;
    [SerializeField] private AudioClip fireSfx;
    [Tooltip("AudioSource whose spatial settings determine where the shot is heard in 3D.")]
    [SerializeField] private AudioSource audioSource;
    [Tooltip("Animator used for attack parameters and animation callbacks. If empty, one is searched among children.")]
    [SerializeField] private Animator animator;
    [SerializeField] private LayerMask targetLayers = ~0;
    [SerializeField, Min(0.02f)] private float scanInterval = 0.25f;
    [Tooltip("Optional cooldown override. Zero uses the Building/Troop attack stat.")]
    [SerializeField, Min(0f)] private float cooldownOverride;
    [Tooltip("Duration in seconds of one fire animation loop at multiplier 1. The animation multiplier is calculated so the loop matches the shot cooldown.")]
    [SerializeField, Min(0.02f)] private float fireAnimationLoopDuration = 1f;
    [Tooltip("O kolik dál než AttackRange může cíl odejít, než se vypne animace střelby (aby na hranici dosahu neblikala).")]
    [SerializeField, Min(0f)] private float firingRangeHysteresis = 0.5f;
    [Tooltip("Jak daleko musí cíl odejít od místa, kam jednotka jde, aby za ním dostala nový rozkaz k pohybu.")]
    [SerializeField, Min(0.5f)] private float chaseRepathDistance = 2f;

    [Header("Animace výstřelu")]
    [Tooltip("Název stavu útočné animace v Animatoru (např. PhotonFire). Při každém výstřelu serveru se animace přetočí na místo, kde zbraň vystřelí, aby výstřel, částice a animace seděly. Prázdné = animaci nepřetáčet.")]
    [SerializeField] private string fireStateName = "";
    [Tooltip("Kde v útočné animaci (0 = začátek, 1 = konec) vystřelí firePoint.")]
    [SerializeField, Range(0f, 1f)] private float firePointAnimationTime = 0f;
    [Tooltip("Kde v útočné animaci (0 = začátek, 1 = konec) vystřelí alternateFirePoint (druhá ruka/hlaveň).")]
    [SerializeField, Range(0f, 1f)] private float alternateFirePointAnimationTime = 0.5f;

    // Synchronizovaný stav útoku – nastavuje ho jen server, čtou ho všichni.
    // Podle něj se nastavují animace na hostovi i na klientech stejně.
    // netTarget = na koho míříme (otáčení věže, směr výstřelu)
    // netFiring = cíl je v dosahu a opravdu se střílí (bool isShooting)
    private NetworkVariable<NetworkObjectReference> netTarget = new(
        writePerm: NetworkVariableWritePermission.Server);
    private NetworkVariable<bool> netFiring = new(
        writePerm: NetworkVariableWritePermission.Server);

    private readonly Collider[] results = new Collider[32];
    private Building sourceBuilding;
    private Troop sourceTroop;
    private IGenericAttackerCallbacks callbacks;
    private IDamageable lockedTarget;
    private Transform particleOriginalParent;
    // Letící střely uvnitř shotParticle (objekt Projectile). Samotný shotParticle je jen záblesk u hlavně.
    private readonly List<ParticleSystem> projectileParticles = new List<ParticleSystem>();

    // Efekt zásahu se pustí, až na tomto počítači skončí střela. Jen vizuál, HP ubírá server.
    private const string MainProjectileName = "Projectile";
    private ParticleSystem mainProjectile;
    private Troop waitingHitTarget;
    private float projectileCheckTime;
    private float nextScanTime;
    private float nextFireTime;
    private bool useAlternateFirePoint;
    private IDamageable commandedTarget;

    // Jen server: co naposledy nahlásil vlastník jednotky – vidí cíl u sebe (model není skrytý v mlze)?
    private ulong ownerSeesTargetId;
    private bool ownerSeesTarget;

    // Jen vlastník: co jsme naposledy poslali serveru (posílá se jen při změně)
    private ulong lastReportedTargetId;
    private bool lastReportedVisible;

    public IDamageable CurrentTarget => lockedTarget;
    public Transform FirePoint => firePoint;
    public Animator AttackAnimator => animator;

    /// <summary>
    /// Na koho jednotka/budova míří – podle synchronizovaného stavu, takže funguje i na klientovi (inspektor).
    /// </summary>
    public Component GetSyncedTarget()
    {
        if (!IsSpawned) return null;
        return GetTargetFromReference(netTarget.Value) as Component;
    }

    /// <summary>
    /// Střílí právě na cíl (je v dosahu)? Synchronizovaný stav, funguje i na klientovi.
    /// </summary>
    public bool IsFiringSynced()
    {
        if (!IsSpawned) return false;
        return netFiring.Value;
    }

    public bool TryAcquireTargetServer()
    {
        if (!IsServer || sourceTroop != null || !SourceIsAlive())
            return false;

        ValidateOrAcquireTarget();
        if (lockedTarget == null)
            return false;

        nextFireTime = Time.time;
        return true;
    }

    public override void OnNetworkSpawn()
    {
        sourceBuilding = GetComponent<Building>();
        sourceTroop = GetComponent<Troop>();
        callbacks = GetComponent(typeof(IGenericAttackerCallbacks)) as IGenericAttackerCallbacks;
        // Střelba musí jít do stejného Animatoru jako chůze (Troop.Animator)
        if (animator == null && sourceTroop != null)
            animator = sourceTroop.Animator;
        if (animator == null)
            animator = GetComponentInChildren<Animator>(true);

        if (sourceBuilding == null && sourceTroop == null)
        {
            Debug.LogError($"{nameof(GenericAttacker)} on {name} requires a Building or Troop on the same object.", this);
            enabled = false;
            return;
        }

        if (shotParticle != null)
        {
            shotParticle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            particleOriginalParent = shotParticle.transform.parent;
            if (shotParticle.transform != transform && shotParticle.transform.IsChildOf(transform))
                shotParticle.transform.SetParent(null, true);

            ParticleSystem.MainModule particleMain = shotParticle.main;
            particleMain.simulationSpace = ParticleSystemSimulationSpace.World;

            FindProjectileParticles();
            SetupShotParticleCollision();
        }
        if(alternateFirePoints)
            fireAnimationLoopDuration = fireAnimationLoopDuration / 2;

        // Model se v mlze skrývá a znovu ukazuje. Bez tohoto by Animator
        // při každém zapnutí zapomněl parametry (isShooting, isWalking).
        if (animator != null)
            animator.keepAnimatorStateOnDisable = true;

        netTarget.OnValueChanged += OnNetTargetChanged;
        netFiring.OnValueChanged += OnNetFiringChanged;

        // Nastavit aktuální stav hned po spawnu (důležité pro později připojené hráče)
        ApplyAttackState();
    }

    /// <summary>
    /// Najde v efektu výstřelu letící střely. Poznají se podle toho,
    /// že mají v prefabu zapnutý modul Collision (záblesky u hlavně ho zapnutý nemají).
    /// </summary>
    private void FindProjectileParticles()
    {
        projectileParticles.Clear();
        mainProjectile = null;

        ParticleSystem[] allParticles = shotParticle.GetComponentsInChildren<ParticleSystem>(true);
        foreach (ParticleSystem particle in allParticles)
        {
            if (!particle.collision.enabled)
                continue;

            projectileParticles.Add(particle);
            // Některé zbraně mají kolize i na vlně u hlavně, proto se střela hledá podle názvu
            if (particle.name == MainProjectileName)
                mainProjectile = particle;
        }

        if (projectileParticles.Count == 0)
            Debug.Log($"[GenericAttacker] {name} nemá v efektu výstřelu žádnou střelu se zapnutým modulem Collision");
    }

    /// <summary>
    /// Střela se zničí o zem a budovy, jednotkami proletí.
    /// Vlastní cíl (i jednotku) zasáhne přes modul Triggers – viz UpdateShotParticleTrigger.
    /// </summary>
    private void SetupShotParticleCollision()
    {
        foreach (ParticleSystem projectile in projectileParticles)
        {
            ParticleSystem.CollisionModule collision = projectile.collision;
            collision.type = ParticleSystemCollisionType.World;
            collision.collidesWith = LayerMask.GetMask("Ground", "Building");
            // 1 = částice při nárazu ztratí celý život, tedy zmizí
            collision.lifetimeLoss = 1f;

            // Střela musí letět, i když na ni hráč nekouká, jinak by se nepoznal její konec
            ParticleSystem.MainModule main = projectile.main;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

            // Vypustit střelu jen jednou, hned na začátku výstřelu. V prefabu se vypouští
            // celou dobu, takže po zničení střely o cíl hned vyletěla z hlavně další.
            ParticleSystem.EmissionModule emission = projectile.emission;
            emission.rateOverTime = 0f;
            ParticleSystem.Burst burst = new ParticleSystem.Burst(0f, main.maxParticles);
            emission.SetBursts(new ParticleSystem.Burst[] { burst });

            ParticleSystem.TriggerModule trigger = projectile.trigger;
            trigger.enabled = true;
            trigger.enter = ParticleSystemOverlapAction.Kill;
            trigger.inside = ParticleSystemOverlapAction.Kill;
            trigger.exit = ParticleSystemOverlapAction.Ignore;
            trigger.outside = ParticleSystemOverlapAction.Ignore;
        }
    }

    /// <summary>
    /// Do modulu Triggers dá jen collider aktuálního cíle, aby se o něj střela zničila.
    /// Volá se při každé změně cíle (i když cíl zemře nebo zmizí – pak je cíl null).
    /// </summary>
    private void UpdateShotParticleTrigger()
    {
        if (projectileParticles.Count == 0)
            return;

        Collider targetCollider = null;
        Component targetComponent = lockedTarget as Component;
        if (targetComponent != null)
        {
            targetCollider = targetComponent.GetComponentInChildren<Collider>();
            if (targetCollider == null)
                Debug.Log($"[GenericAttacker] cíl {targetComponent.name} nemá collider pro částice");
        }

        foreach (ParticleSystem projectile in projectileParticles)
        {
            // Střela je odpojená od jednotky, při vypínání scény už může být zničená
            if (projectile == null)
                continue;

            ParticleSystem.TriggerModule trigger = projectile.trigger;

            // Smazat všechny staré collidery. Mazat odzadu, ať se neposouvají indexy.
            // Takhle zmizí i collider cíle, který už byl zničený.
            for (int i = trigger.colliderCount - 1; i >= 0; i--)
            {
                trigger.RemoveCollider(i);
            }

            if (targetCollider != null)
                trigger.AddCollider(targetCollider);
        }
    }

    /// <summary>
    /// Běží na každém počítači: když střela skončila (narazila nebo jí došel čas), pustí efekt zásahu.
    /// </summary>
    private void CheckProjectileEnd()
    {
        if (waitingHitTarget == null || mainProjectile == null)
            return;

        // Těsně po výstřelu ještě částice neexistuje, vypadalo by to jako konec střely
        if (Time.time < projectileCheckTime)
            return;

        if (mainProjectile.particleCount == 0)
            PlayWaitingHitEffect();
    }

    /// <summary>
    /// Pustí částice a zvuk zásahu na jednotce, na kterou střela letěla.
    /// </summary>
    private void PlayWaitingHitEffect()
    {
        // Cíl mohl mezitím zemřít a zmizet
        if (waitingHitTarget != null)
            waitingHitTarget.PlayHitEffect(damageType);

        waitingHitTarget = null;
    }

    public override void OnNetworkDespawn()
    {
        waitingHitTarget = null;
        netTarget.OnValueChanged -= OnNetTargetChanged;
        netFiring.OnValueChanged -= OnNetFiringChanged;

        lockedTarget = null;
        commandedTarget = null;
        callbacks?.OnAttackTargetChanged(animator, null);
        UpdateShotParticleTrigger();

        if (shotParticle != null)
        {
            shotParticle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (particleOriginalParent != null)
                shotParticle.transform.SetParent(particleOriginalParent, true);
        }
    }

    private void Update()
    {
        if (!IsSpawned)
            return;

        CheckProjectileEnd();

        // Viditelnost (mlhu války) zná jen klient, proto ji vlastník jednotky hlásí serveru
        // AI jednotky mlhu neřeší (host by hlásil, co vidí on, ne AI)
        if (IsOwner && sourceTroop != null && !sourceTroop.IsAi)
            ReportTargetVisibility();

        // Cíle hledá jen server. Klienti jen přebírají netTarget a netFiring,
        // jinak si každý počítal vlastní cíl a animace se rozcházely.
        if (!IsServer)
            return;

        if (!SourceIsAlive())
        {
            SetTarget(null);
            UpdateFiringState();
            return;
        }

        if (Time.time >= nextScanTime)
        {
            nextScanTime = Time.time + Mathf.Max(0.02f, scanInterval);
            if (sourceTroop != null && commandedTarget == null)
                SetTarget(null);
            else
                ValidateOrAcquireTarget();
        }

        UpdateFiringState();

        if (lockedTarget == null || Time.time < nextFireTime)
            return;

        // troop ještě není u cíle, jen jde dál, cíl nerušit
        if (!IsValidTarget(lockedTarget))
            return;

        // Střílet jen když se opravdu střílí (netFiring) – podle toho běží i animace.
        // Dřív jednotka ubírala HP i když ještě šla a animace střelby neběžela.
        if (!netFiring.Value)
            return;

        float fireSpeed = GetCooldown();

        // Přičítat k plánovanému času, ne k Time.time. Jinak se každý výstřel
        // opozdí o kousek snímku, zpoždění se sčítá a střelba ujede animaci.
        nextFireTime = nextFireTime + fireSpeed;
        // Když je časovač hodně pozadu (např. nový cíl), nedohánět to dávkou výstřelů
        if (nextFireTime < Time.time)
            nextFireTime = Time.time + fireSpeed;
        if(sourceTroop != null)
        {
            Debug.Log($"[Generic Attacker] fireAt {lockedTarget} from {sourceTroop.Type}");
        }
        else if (sourceBuilding != null)
        {
            Debug.Log($"[Generic Attacker] fireAt {lockedTarget} from {sourceBuilding.Type}");
        }
        
        FireAt(lockedTarget, fireSpeed);
    }

        public virtual List<Troop> BuildingScanTroops()
        {
        var found = new List<Troop>();
        if (!IsServer || sourceBuilding.SightRange <= 0f) return found;
        Collider[] hits = Physics.OverlapSphere(transform.position, sourceBuilding.SightRange, targetLayers, QueryTriggerInteraction.Collide);
        foreach (Collider hit in hits)
        {
            if (hit == null) continue;
            Troop foundTroop = hit.GetComponentInParent<Troop>();

            if (foundTroop != null && foundTroop.TeamId.Value != GetMyTeamId())
            {
                if(foundTroop.IsAirUnit)
                {
                    if(sourceBuilding.CanAttackAir == true)
                    {
                        found.Add(foundTroop);
                        continue;
                    }
                }
                found.Add(foundTroop);
                
            }
        }
        return found;
    }

    /// <summary>Sets a troop's combat target. Troops never acquire targets autonomously.</summary>
    public bool SetCommandedTargetServer(IDamageable target)
    {
        if (!IsServer || sourceTroop == null || !SourceIsAlive() || !IsValidTarget(target, false))
            return false;

        // Na nepřítele schovaného v mlze války se útočit nedá
        Troop targetTroop = target as Troop;
        if (targetTroop != null && !targetTroop.IsSeenByTeam(GetMyTeamId()))
            return false;

        // TroopAI posílá stejný cíl opakovaně při každém přemýšlení.
        // Kdybychom pokaždé vynulovali nextFireTime, jednotka by střílela
        // tak často, jak AI přemýšlí, a ne podle AttackSpeed.
        if (commandedTarget == target && lockedTarget == target)
            return true;

        Debug.Log($"[GenericAttacker] nastavuju cíl na {target}");
        commandedTarget = target;
        SetTarget(target);
        // nextFireTime se tu NEnuluje. Dřív jednotka po zničení cíle hned
        // vystřelila na další a přeskočila tak AttackSpeed i animaci.
        return true;
    }

    public void ClearCommandedTargetServer()
    {
        if (!IsServer || sourceTroop == null) return;
        commandedTarget = null;
        SetTarget(null);
    }

    private void ValidateOrAcquireTarget()
    {
        if (sourceTroop != null)
        {
            if (commandedTarget == null || !IsValidTarget(commandedTarget, false))
            {
                commandedTarget = null;
                SetTarget(null);
                return;
            }

            // Nepřítel utekl do mlhy války – jednotka ho "zapomene" a přestane ho honit
            Troop targetTroop = commandedTarget as Troop;
            if (targetTroop != null && !targetTroop.IsSeenByTeam(GetMyTeamId()))
            {
                Debug.Log($"[GenericAttacker] {name} ztratil cíl {targetTroop.name} v mlze války");
                commandedTarget = null;
                SetTarget(null);
                sourceTroop.StopMoving();
                return;
            }

            SetTarget(commandedTarget);
            UpdateTroopTargetMovement(commandedTarget);
            return;
        }

        int count = Physics.OverlapSphereNonAlloc(
            transform.position,
            GetRange(),
            results,
            targetLayers,
            QueryTriggerInteraction.Collide);

        IDamageable nearest = null;
        float nearestDistance = float.PositiveInfinity;
        bool currentTargetDetected = false;

        for (int i = 0; i < count; i++)
        {
            Collider hit = results[i];
            if (hit == null)
                continue;

            IDamageable damageable = hit.GetComponentInParent(typeof(IDamageable)) as IDamageable;
            if (damageable == null)
                continue;

            Component damageableComponent = damageable as Component;
            if (damageableComponent == null || !IsValidTarget(damageable))
                continue;

            if (damageable == lockedTarget)
                currentTargetDetected = true;

            float distance = (damageableComponent.transform.position - transform.position).sqrMagnitude;
            if (distance < nearestDistance)
            {
                nearest = damageable;
                nearestDistance = distance;
            }
        }

        if (nearest == null)
        {
            nextFireTime = 0f;
            SetTarget(null);
            return;
        }

        if (nearest != lockedTarget && !currentTargetDetected)
            nextFireTime = 0f;

        SetTarget(nearest);
    }

    /// <summary>
    /// Tým, za který tenhle útočník bojuje (jednotka nebo budova, na které je).
    /// </summary>
    private ulong GetMyTeamId()
    {
        if (sourceTroop != null) return sourceTroop.TeamId.Value;
        if (sourceBuilding != null) return sourceBuilding.TeamId;
        return OwnerClientId;
    }

    protected bool IsValidTarget(IDamageable candidate, bool requireInRange = true)
    {
        Component candidateComponent = candidate as Component;
        if (candidateComponent == null ||
            ReferenceEquals(candidate, sourceBuilding) ||
            ReferenceEquals(candidate, sourceTroop))
            {
                Debug.Log("[Generic Attacker] candidate není validní protože je null nebo je tato budova nebo troop");
                return false;
                
            }
            

        NetworkBehaviour candidateNetworkBehaviour = candidateComponent as NetworkBehaviour;
        if (candidateNetworkBehaviour != null && !candidateNetworkBehaviour.IsSpawned)
            {
                Debug.Log("[Generic Attacker] candidate není validní protože není spawned nebo se snaží střelit na vlastní jednotku hráče");
                return false;
                }

        if (requireInRange && (candidateComponent.transform.position - transform.position).sqrMagnitude > GetRange() * GetRange())
        {
            Debug.Log("[Generic Attacker] candidate není validní protože je moc daleko");
            return false;
        }
            

        if (candidateComponent is Troop troop)
            return troop.TeamId.Value != GetMyTeamId() &&
                   troop.Health.Value > 0 &&
                   (!troop.IsAirUnit || CanAttackAir());

        if (candidateComponent is Building building)
        {
            return building.TeamId != GetMyTeamId() &&
                   building.Health.Value > 0;
        }

        Debug.Log("[Generic Attacker] candidate není validní protože nesplnil podmínky pro validaci");
        return false;
    }

    private bool CanAttackAir()
    {
        return sourceTroop != null ? sourceTroop.CanAttackAir : sourceBuilding != null && sourceBuilding.CanAttackAir;
    }

    private bool SourceIsAlive()
    {
        if (sourceTroop != null)
            return sourceTroop.Health.Value > 0;

        return sourceBuilding != null &&
               sourceBuilding.IsOperational &&
               sourceBuilding.Health.Value > 0 &&
               sourceBuilding.IsConstructionComplete.Value;
    }

    private float GetRange()
    {
        return sourceBuilding != null ? sourceBuilding.AttackRange : sourceTroop.AttackRange;
    }

    protected int GetDamage()
    {
        return sourceBuilding != null ? sourceBuilding.Damage : sourceTroop.Damage;
    }

    private float GetCooldown()
    {
        if (cooldownOverride > 0f)
            return cooldownOverride;

        float cooldown;
        if (sourceBuilding != null)
            cooldown = sourceBuilding.AttackCooldown > 0f ? 1/sourceBuilding.AttackCooldown : 1f;
        else
            cooldown = sourceTroop.AttackSpeed > 0f ? 1/sourceTroop.AttackSpeed : 1f;

        if (callbacks != null)
            cooldown = 1 / callbacks.GetAttackCooldown(cooldown);

        return Mathf.Max(0.02f, cooldown);
    }

    protected void SetTarget(IDamageable target)
    {
        if (lockedTarget == target)
            return;
        Debug.Log($"[GenericAttacker] {name} setting target to {target?.ToString() ?? "null"}");
        lockedTarget = target;
        if(target is Troop targetTroop)
        {
            // Bez skupiny jen zalogovat – dřív tu byl return, který přeskočil animaci i pohyb
            if (targetTroop.Group == null)
            {
                Debug.Log($"[GenericAttacker] {targetTroop.Type} nemá validní nebo žádnou skupinu");
            }
            else if(sourceTroop != null)
            {
                Debug.Log($"[GenericAttacker] Troop Mark attacked");
                targetTroop.Group.MarkAttacked(sourceTroop.Group);
            }
            else if(sourceBuilding != null)
            {
                Debug.Log($"[GenericAttacker] Building Mark attacked");
                targetTroop.Group.MarkAttacked(sourceBuilding);
            }
        }
        if(sourceTroop != null)
        {
            UpdateTroopTargetMovement(target);
        }

        // Server pošle nový cíl všem klientům
        if (IsServer && IsSpawned)
        {
            netTarget.Value = GetTargetReference(target);
            UpdateFiringState();
        }
    }

    /// <summary>
    /// Převede cíl na síťovou referenci, kterou jde poslat klientům.
    /// </summary>
    private NetworkObjectReference GetTargetReference(IDamageable target)
    {
        NetworkBehaviour targetBehaviour = target as NetworkBehaviour;
        if (targetBehaviour == null)
            return default;

        NetworkObject targetObject = targetBehaviour.NetworkObject;
        if (targetObject == null || !targetObject.IsSpawned)
            return default;

        return new NetworkObjectReference(targetObject);
    }

    /// <summary>
    /// Opačný převod – ze síťové reference zpět na cíl (na klientovi).
    /// </summary>
    private IDamageable GetTargetFromReference(NetworkObjectReference reference)
    {
        NetworkObject targetObject;
        if (!reference.TryGet(out targetObject))
            return null;

        return targetObject.GetComponent(typeof(IDamageable)) as IDamageable;
    }

    /// <summary>
    /// Jen server: zjistí, jestli je cíl v dosahu a jednotka opravdu střílí.
    /// Dřív se animace střelby zapnula hned po přiřazení cíle,
    /// takže jednotka "střílela", i když k cíli teprve šla.
    /// </summary>
    private void UpdateFiringState()
    {
        if (!IsServer || !IsSpawned)
            return;

        bool firing = false;
        Component targetComponent = lockedTarget as Component;

        if (targetComponent != null && SourceIsAlive())
        {
            float range = GetRange();

            // Když už střílí, nechat ho střílet o kousek dál (aby animace neblikala)
            if (netFiring.Value)
                range = range + firingRangeHysteresis;

            float distance = Vector3.Distance(targetComponent.transform.position, transform.position);
            if (distance <= range)
                firing = true;

            // Jednotka střílí jen na cíl, který hráč u sebe vidí – stejně jako se podle toho
            // zastavuje (UpdateTroopTargetMovement). Jinak k cíli ještě jde a nestřílí.
            if (sourceTroop != null && !OwnerSeesTarget(lockedTarget))
                firing = false;
        }

        // Měnit jen při změně – NetworkVariable posílá update jen když se hodnota liší
        if (netFiring.Value != firing)
            netFiring.Value = firing;
    }

    private void OnNetTargetChanged(NetworkObjectReference previousValue, NetworkObjectReference newValue)
    {
        ApplyAttackState();
    }

    private void OnNetFiringChanged(bool previousValue, bool newValue)
    {
        ApplyAttackState();
    }

    /// <summary>
    /// Znovu nastaví animaci útoku (např. když se model po mlze znovu ukáže).
    /// </summary>
    public void RefreshAnimationState()
    {
        ApplyAttackState();
    }

    /// <summary>
    /// Nastaví animaci útoku podle synchronizovaného stavu. Běží na hostovi i klientech.
    /// </summary>
    private void ApplyAttackState()
    {
        if (!IsSpawned)
            return;

        // Na klientovi je lockedTarget jen pro vizuál (míření, směr výstřelu).
        // Poškození se vždy počítá na serveru.
        if (!IsServer)
            lockedTarget = GetTargetFromReference(netTarget.Value);

        // Částice se mají zničit o nový cíl (nebo o žádný, když cíl zmizel)
        UpdateShotParticleTrigger();

        if (callbacks == null)
            return;

        // Když se nestřílí, pošle se null = vypnout animaci střelby
        if (!netFiring.Value)
        {
            callbacks.OnAttackTargetChanged(animator, null);
            return;
        }

        // Když cíl na klientovi neznáme, pošleme sebe – Knight apod. potřebují jen "není null"
        IDamageable animationTarget = lockedTarget;
        if (animationTarget == null && sourceTroop != null)
            animationTarget = sourceTroop;
        if (animationTarget == null && sourceBuilding != null)
            animationTarget = sourceBuilding;

        callbacks.OnAttackTargetChanged(animator, animationTarget);
    }

    private void UpdateTroopTargetMovement(IDamageable target)
    {
        if (sourceTroop == null)
            {
                Debug.Log("[Generic Attacker] Source troop neexistuje");
                return;
            }
            
        if(target == null)
            return;

        Component targetComponent = target as Component;
        if (targetComponent == null)
            return;

        Vector3 targetPosition = targetComponent.transform.position;

        // Cíl je v dosahu a hráč ho u sebe vidí – jednotka zastaví a střílí.
        // Dřív tu byl jen return, takže jednotka dál šla po staré cestě až k cíli.
        // Když je cíl v dosahu, ale hráč ho v mlze nevidí, jednotka jde dál k němu.
        bool inRange = Vector3.Distance(transform.position, targetPosition) <= GetRange();
        if (inRange && OwnerSeesTarget(target))
        {
            sourceTroop.StopMoving();
            return;
        }

        // Jednotka už jde tam, kde cíl je – není potřeba měnit cestu
        if (sourceTroop.HasMovePath() && FlatDistance(sourceTroop.AgentDestination, targetPosition) <= chaseRepathDistance)
            return;

        // Cíl odešel (třeba i mimo dohled všech jednotek) – jdeme za ním.
        // Dřív tu byla podmínka obráceně, takže jednotka za utíkajícím cílem nešla
        // a zůstala stát na jeho staré pozici.
        Debug.Log($"[GenericAttacker] {sourceTroop.name} pronásleduje cíl {target}");
        sourceTroop.MoveTo(targetPosition);
        /*
        Component targetComponent = target as Component;
        bool hasValidTarget = targetComponent != null && IsValidTarget(target, false);
        bool inRange = hasValidTarget &&
                       (targetComponent.transform.position - transform.position).sqrMagnitude <= GetRange() * GetRange();

        if(!hasValidTarget)
        {
            Debug.Log($"[Generic Attacker] Jednotka {sourceTroop.Type} nemá valid target na pohyb k němu");
        }
        SetTroopMovementPaused(inRange);
        if (hasValidTarget && !inRange && IsServer)
            sourceTroop.MoveTo(targetComponent.transform.position);*/
    }

    /// <summary>
    /// Jen vlastník jednotky: zjistí, jestli u sebe vidí model cíle, a při změně to pošle serveru.
    /// </summary>
    private void ReportTargetVisibility()
    {
        ulong targetId = 0;
        bool visible = false;

        NetworkBehaviour targetBehaviour = lockedTarget as NetworkBehaviour;
        if (targetBehaviour != null && targetBehaviour.IsSpawned)
        {
            targetId = targetBehaviour.NetworkObjectId;
            visible = IsTargetModelVisibleLocally(lockedTarget);
        }

        // Posílat jen při změně, ne každý snímek
        if (targetId == lastReportedTargetId && visible == lastReportedVisible)
            return;

        lastReportedTargetId = targetId;
        lastReportedVisible = visible;
        ReportTargetVisibilityServerRpc(targetId, visible);
    }

    /// <summary>
    /// Je model cíle na tomto počítači vidět? (Skrytý v mlze války = není.)
    /// </summary>
    private bool IsTargetModelVisibleLocally(IDamageable target)
    {
        Troop targetTroop = target as Troop;
        if (targetTroop != null)
            return targetTroop.IsModelVisibleLocally();

        Building targetBuilding = target as Building;
        if (targetBuilding != null)
            return targetBuilding.IsModelVisibleLocally();

        return false;
    }

    [ServerRpc]
    private void ReportTargetVisibilityServerRpc(ulong targetId, bool visible)
    {
        ownerSeesTargetId = targetId;
        ownerSeesTarget = visible;
    }

    /// <summary>
    /// Jen server: nahlásil vlastník jednotky, že právě tento cíl u sebe vidí?
    /// Kontroluje se i id, aby neplatila stará zpráva pro předchozí cíl.
    /// </summary>
    private bool OwnerSeesTarget(IDamageable target)
    {
        NetworkBehaviour targetBehaviour = target as NetworkBehaviour;
        if (targetBehaviour == null || !targetBehaviour.IsSpawned)
            return false;

        // AI nemá svůj počítač s mlhou války – vidí vše, co je v dosahu
        if (sourceTroop != null && sourceTroop.IsAi)
            return true;

        return ownerSeesTarget && ownerSeesTargetId == targetBehaviour.NetworkObjectId;
    }

    // Vzdálenost bez výšky – letecké jednotky jsou výš než bod na zemi, kam se jde.
    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }

    private void SetTroopMovementPaused(bool paused)
    {
        if (sourceTroop == null)
            return;

        sourceTroop.SetCombatMovementPaused(paused);
        if (IsServer)
            SetTroopMovementPausedClientRpc(paused);
    }

    [ClientRpc]
    private void SetTroopMovementPausedClientRpc(bool paused)
    {
        if (IsServer || sourceTroop == null)
            return;

        sourceTroop.SetCombatMovementPaused(paused);
    }

    protected virtual void FireAt(IDamageable target, float fireSpeed)
    {
        if (!IsValidTarget(target))
        {
            SetTarget(null);
            return;
        }

        if (target is Troop troopTarget)
            troopTarget.TakeDamageWithoutEffect(GetDamage());
        else
            target.TakeDamage(GetDamage());

        PlayAttackEffect(target, fireSpeed, true);
    }

    /// <summary>
    /// Server: pustí výstřel na všech počítačích.
    /// playHitEffect = po dopadu střely ukázat na cíli efekt zásahu.
    /// </summary>
    protected void PlayAttackEffect(IDamageable target, float fireSpeed, bool playHitEffect)
    {
        Transform selectedFirePoint = GetNextFirePoint();
        Vector3 origin = selectedFirePoint != null ? selectedFirePoint.position : transform.position;

        // Klienti potřebují vědět, ze které hlavně se střílí (kvůli místu v animaci)
        int firePointIndex = 0;
        if (alternateFirePoints && alternateFirePoint != null && selectedFirePoint == alternateFirePoint)
            firePointIndex = 1;

        // Pozice cíle se posílá klientům, aby efekt výstřelu mířil správně
        Component targetComponent = target as Component;
        bool hasTargetPosition = false;
        Vector3 targetPosition = Vector3.zero;
        if (targetComponent != null)
        {
            hasTargetPosition = true;
            targetPosition = targetComponent.transform.position;
        }

        // Prázdná reference = žádný efekt zásahu
        NetworkObjectReference hitTarget = default;
        if (playHitEffect)
            hitTarget = GetTargetReference(target);

        PlayShotClientRpc(origin, hasTargetPosition, targetPosition, fireSpeed, firePointIndex, hitTarget);
    }

    private Transform GetNextFirePoint()
    {
        if (!alternateFirePoints || alternateFirePoint == null)
            return firePoint;

        Transform selected = useAlternateFirePoint ? alternateFirePoint : firePoint;
        useAlternateFirePoint = !useAlternateFirePoint;
        return selected;
    }

    [ClientRpc]
    private void PlayShotClientRpc(Vector3 origin, bool hasTargetPosition, Vector3 targetPosition, float fireSpeed, int firePointIndex, NetworkObjectReference hitTarget)
    {
        // Předchozí střela ještě letí a nový výstřel ji smaže – její zásah ukázat hned
        PlayWaitingHitEffect();

        SetFireAnimatorSpeed(fireSpeed);

        // Animace, částice i zvuk se pustí ve stejné chvíli, kdy server ubral HP
        RestartFireAnimation(firePointIndex);
        PlayShotEffect(origin, hasTargetPosition, targetPosition);

        // Budovy efekt zásahu nemají, u nich vyjde null
        waitingHitTarget = GetTargetFromReference(hitTarget) as Troop;
        projectileCheckTime = Time.time + 0.05f;

        // Zbraň bez střely nemá na co čekat
        if (mainProjectile == null)
            PlayWaitingHitEffect();
    }

    /// <summary>
    /// Přetočí útočnou animaci na místo, kde zbraň vystřelí.
    /// Server střílí podle svého časovače a animace běží sama ve smyčce. Po změně cíle,
    /// po mlze války nebo se zpožděním sítě se rozešly – HP ubylo dřív, než animace
    /// vystřelila. Takhle se animace při každém výstřelu srovná se serverem.
    /// </summary>
    private void RestartFireAnimation(int firePointIndex)
    {
        if (animator == null || string.IsNullOrEmpty(fireStateName))
            return;

        // Model je skrytý v mlze války – Animator teď neběží
        if (!animator.isActiveAndEnabled)
            return;

        float startTime = firePointAnimationTime;
        if (firePointIndex == 1)
            startTime = alternateFirePointAnimationTime;

        animator.Play(fireStateName, 0, startTime);
    }

    /// <summary>
    /// Přehraje částice, zvuk výstřelu a callback animace.
    /// </summary>
    private void PlayShotEffect(Vector3 origin, bool hasTargetPosition, Vector3 targetPosition)
    {
        if (shotParticle != null)
        {
            shotParticle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            Transform particleTransform = shotParticle.transform;
            Vector3 destination = hasTargetPosition
                ? targetPosition
                : origin + particleTransform.forward;
            Vector3 direction = destination - origin;
            Quaternion rotation = direction.sqrMagnitude > 0.0001f
                ? Quaternion.LookRotation(direction.normalized, Vector3.up)
                : particleTransform.rotation;

            particleTransform.SetPositionAndRotation(origin, rotation);
            shotParticle.Play();
        }

        if (audioSource != null && fireSfx != null)
        {
            audioSource.PlayOneShot(fireSfx);
        }

        callbacks?.OnAttackAnimation(animator, lockedTarget);
    }

    private void SetFireAnimatorSpeed(float cooldown)
    {
        // Skrytý model (mlha války) – Animator neběží, nastaví se při dalším výstřelu
        if (animator == null || !animator.isActiveAndEnabled)
            return;

        // Match one animation loop (at its authored duration) to the time between shots.
        float safeCooldown = Mathf.Max(0.02f, cooldown);
        animator.SetFloat(FireCooldownHash, safeCooldown);
        animator.SetFloat(FireSpeedHash, safeCooldown);
        float safeAnimationDuration = Mathf.Max(0.02f, fireAnimationLoopDuration);
        animator.SetFloat(FireAnimationSpeedHash, safeAnimationDuration / safeCooldown);
    }

    private void OnDrawGizmosSelected()
    {
        float range = sourceBuilding != null
            ? sourceBuilding.AttackRange
            : sourceTroop != null ? sourceTroop.AttackRange : 0f;

        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, range);
    }
}
