
using System;
using System.Collections.Generic;
using Unity.Multiplayer.Tools.NetStats;
using Unity.Netcode;
using Unity.VisualScripting;
using UnityEngine;

/// <summary>
/// Vyhledává cíle a vykonává společné rozkazy jednotek ve skupině.
/// </summary>
public class TroopAI : MonoBehaviour
{
    #region Proměnné

    [Header("Nastavení AI")]
    [SerializeField] private float thinkInterval = 1f;
    [SerializeField] private float defendRadius = 12f;

    [Header("Hlídka (Patrol)")]
    [Tooltip("Jak blízko bodu hlídky musí skupina dojít, aby se otočila a šla zpět.")]
    [SerializeField] private float patrolPointRadius = 4f;
    [Tooltip("Jak daleko od trasy hlídky smí skupina pronásledovat nepřítele. Dál se vrací na trasu.")]
    [SerializeField] private float patrolLeashDistance = 25f;
    [Tooltip("Když je nepřítel tolikrát silnější než skupina, hlídka nebojuje a ustoupí na začátek trasy.")]
    [SerializeField] private float patrolRetreatStrengthRatio = 2.5f;
    [Tooltip("Po kolika sekundách bez pohybu se hlídka považuje za zaseknutou a jde k dalšímu bodu.")]
    [SerializeField] private float patrolStuckTime = 2f;

    [Header("Chytrý sběr – výběr suroviny")]
    [Tooltip("Jak často (v sekundách) skupina znovu spočítá skóre všech surovin.")]
    [SerializeField] private float harvestRethinkInterval = 5f;
    [Tooltip("Body za každou jednotku coria v surovině.")]
    [SerializeField] private float amountWeight = 0.5f;
    [Tooltip("Víc coria než tohle se do skóre nepočítá (aby obří ložisko nepřebilo všechno).")]
    [SerializeField] private int maxCountedAmount = 200;
    [Tooltip("Mínus body za každý metr od nejbližšího Core. Čím blíž základně, tím lépe.")]
    [SerializeField] private float baseDistanceWeight = 1f;
    [Tooltip("Mínus body za každý metr, který musí skupina k surovině ujít.")]
    [SerializeField] private float travelDistanceWeight = 0.3f;
    [Tooltip("Bonus pro surovinu, u které si nepamatujeme žádného nepřítele.")]
    [SerializeField] private float safeResourceBonus = 50f;
    [Tooltip("Mínus body za každý bod síly nepřítele zapamatovaného u suroviny.")]
    [SerializeField] private float dangerWeight = 0.5f;
    [Tooltip("Extra mínus, když je zapamatovaný nepřítel silnější než naše skupina.")]
    [SerializeField] private float strongerEnemyPenalty = 500f;
    [Tooltip("Jak moc vadí nepřítel na cestě mezi základnou a surovinou (násobek dangerWeight).")]
    [SerializeField] private float pathDangerFactor = 0.5f;
    [Tooltip("Mínus body za každou další naši skupinu, která už tuhle surovinu těží.")]
    [SerializeField] private float crowdingPenalty = 40f;
    [Tooltip("Bonus pro současný cíl, aby skupina pořád neskákala mezi podobnými surovinami.")]
    [SerializeField] private float currentTargetBonus = 30f;
    [Tooltip("Bonus pro surovinu, kterou skupině vybral hráč.")]
    [SerializeField] private float playerTargetBonus = 100f;
    [Tooltip("Když jde Cargo jinam než k cíli dál než tohle, dostane nový rozkaz.")]
    [SerializeField] private float harvestRetargetDistance = 10f;

    [Header("Chytrý sběr – útěk")]
    [Tooltip("Skupina se brání, jen když je její bojová síla aspoň tolikrát větší než síla nepřítele. Jinak utíká.")]
    [SerializeField] private float fightBackStrengthRatio = 1f;
    [Tooltip("Jak blízko bodu útěku musí skupina dojít, aby byla v bezpečí.")]
    [SerializeField] private float fleeArriveRadius = 10f;
    [Tooltip("Jak daleko skupina uteče, když nemá Core (nebo je nepřítel přímo u Core).")]
    [SerializeField] private float fleeDistance = 40f;
    [Tooltip("Před věží se utíká, jen když je jednotka blíž než dostřel věže + tato rezerva.")]
    [SerializeField] private float towerSafetyMargin = 5f;

    [Header("Chytrý sběr – doprovod")]
    [Tooltip("Jak daleko od svého Carga smí být bojová jednotka, než se k němu vrátí.")]
    [SerializeField] private float escortFollowDistance = 8f;

    [Header("Reference na skupinu")]
    private TroopGroup group;

    // Stav chytrého sběru
    private Resource harvestTarget;
    private float nextHarvestRethink;
    private Vector3 fleePoint;
    private float fleeOrderTime;
    private int fleeOrderedUnitCount;
    // Nejsilnější hrozba z posledního prohledání okolí (podle ní se utíká)
    private float strongestThreat;
    private Vector3 strongestThreatPosition;
    private TroopGroup strongestEnemyGroup;
    private float strongestEnemyGroupStrength;

    /// <summary>Surovina, kterou skupina právě těží (nebo null).</summary>
    public Resource HarvestTarget { get { return harvestTarget; } }

    // Stav hlídky
    private bool patrolGoingToEnd;
    private bool patrolMoveOrdered;
    private int patrolOrderedUnitCount;
    private float patrolOrderTime;
    private Vector3 patrolReturnPoint;

    [Header("Stav AI")]
    private float nextThink;
    private Vector3 defendPosition;

    // Uchovává poslední rozkazy k návratu jednotek na pozici.
    private readonly Dictionary<Troop, Vector3> idleReturnOrders =
        new Dictionary<Troop, Vector3>();

    #endregion


    #region Inicializace a veřejné příkazy

    public void Initialize(TroopGroup owner)
    {
        group = owner;
    }

    public void SetDefendPosition(Vector3 position)
    {
        defendPosition = position;
    }

    // Přepne skupinu do režimu sběru surovin.
    public void BeginHarvest()
    {
        // Nový rozkaz – cíl se hned vybere znovu
        harvestTarget = null;
        nextHarvestRethink = 0f;

        if (group != null)
            group.State = TroopGroupState.Harvesting;
    }

    /// <summary>Spustí hlídku od začátku – skupina nejdřív dojde na začáteční bod.</summary>
    public void BeginPatrol()
    {
        patrolGoingToEnd = false;
        patrolMoveOrdered = false;
        if (group != null)
            group.State = TroopGroupState.Patrolling;
    }

    #endregion


    #region Reakce na napadení

    // Reakce na napadení nepřátelskou skupinou.
    public void RespondTo(TroopGroup attacker)
    {
        Debug.Log($"[Troop AI] Responding to attack status: {group.State}");

        if (group == null || attacker == null || group.Units.Count == 0)
        {
            Debug.Log($"[Troop AI] Chyba v respond to útok status: {group.State}");
            return;
        }

        // Sběrači se rozhodují chytře – bránit se, nebo utéct
        if (group.Task == TroopGroupTask.Harvest)
        {
            float enemyStrength = EstimateCombatStrength(attacker.Units);
            HandleHarvestAttacked(GetGroupCenter(attacker), enemyStrength, $"skupina {attacker.GroupId}", attacker, null);
            return;
        }

        if (group.State == TroopGroupState.Attacking)
        {
            if (group.attackingBuilding)
            {
                group.attackingBuilding = false;
                group.respondingToAttack = true;

                // Zastavení původních příkazů jednotek.
                // Následně mohou zahájit útok na nepřátelskou skupinu.
                foreach (Troop troop in group.Units)
                {
                    troop.StopCurrentTask();
                }
            }

            bool anyAttacking = false;

            foreach (Troop troop in group.Units)
            {
                if (troop == null) continue;

                if (troop.hasTarget())
                {
                    anyAttacking = true;
                    Debug.Log($"[TroopAI] Group {group.GroupId} found attacking {troop.Type}");
                }
            }

            if (anyAttacking == false)
            {
                Debug.Log($"[TroopAI] Group {group.GroupId} is attacking but has no targets, responding to attacker {attacker.name} owned by {attacker.OwnerClientId}");
                group.AttackGroup(attacker);
            }
        }
        else if (group.State == TroopGroupState.Idle || group.State == TroopGroupState.Harvesting ||
                 group.State == TroopGroupState.Patrolling)
        {
            // Hlídka, která se vrací na trasu (Returning) nebo ustupuje (Fleeing), se schválně nebrání
            Debug.Log($"[TroopAI] Group {group.GroupId} is idle, harvesting or patrolling, responding to attacker {attacker.name} owned by {attacker.OwnerClientId}");
            group.AttackGroup(attacker);
        }
    }


    // Reakce na napadení nepřátelskou budovou.
    public void RespondTo(Building attacker)
    {
        Debug.Log($"[Troop AI] Responding to attack status: {group.State}");

        if (group == null || attacker == null || group.Units.Count == 0)
        {
            Debug.Log($"[Troop AI] Chyba v respond to útok status: {group.State}");
            return;
        }

        // Sběrači se rozhodují chytře – bránit se, nebo utéct
        if (group.Task == TroopGroupTask.Harvest)
        {
            float buildingStrength = EstimateBuildingStrength(attacker);
            HandleHarvestAttacked(attacker.transform.position, buildingStrength, $"budova {attacker.Type}", null, attacker);
            return;
        }

        if (group.State == TroopGroupState.Attacking)
        {
            bool anyAttacking = false;

            foreach (Troop troop in group.Units)
            {
                if (troop == null) continue;

                if (troop.hasTarget())
                {
                    anyAttacking = true;
                    Debug.Log($"[TroopAI] Group {group.GroupId} found attacking {troop.Type}");
                }
            }

            if (anyAttacking == false)
            {
                Debug.Log($"[TroopAI] Group {group.GroupId} is attacking but has no targets, responding to attacker {attacker.name} owned by {attacker.OwnerClientId}");
                group.AttackBuilding(attacker);
            }
        }
        else if (group.State == TroopGroupState.Idle || group.State == TroopGroupState.Harvesting ||
                 group.State == TroopGroupState.Patrolling)
        {
            Debug.Log($"[TroopAI] Group {group.GroupId} is idle, harvesting or patrolling, responding to attacker {attacker.name} owned by {attacker.OwnerClientId}");
            group.AttackBuilding(attacker);
        }
    }

    #endregion


    #region Hlavní smyčka AI

    private void Update()
    {
        if (group == null || Time.time < nextThink || !IsServer()) return;

        nextThink = Time.time + Mathf.Max(.1f, thinkInterval);

        group.Prune();

        if (group.Units.Count == 0) return;

        // Průběžné vyhledávání šrotu v okolí jednotek.
        scanForScrap();

        // ================================================
        // OBRANA
        // ================================================

        if (group.Task == TroopGroupTask.Defend)
        {
            ScanForAttackers(false);

            if (group.State == TroopGroupState.Idle)
                ReturnDistantUnitsToPoint(defendPosition);
        }

        // ================================================
        // ÚTOK
        // ================================================

        else if (group.Task == TroopGroupTask.Attack)
        {
            // 1. Nepřátelské jednotky mají přednost.
            ScanForAttackers(true);

            // 2. Skupina bojuje – jednotkám bez cíle se přiřadí nový cíl.
            if (group.State == TroopGroupState.Attacking)
            {
                bool anyCombatTarget = false;

                foreach (Troop troop in group.Units)
                {
                    if (troop != null &&
                        troop.GetComponent<GenericAttacker>() != null &&
                        troop.hasTarget())
                    {
                        anyCombatTarget = true;
                        break;
                    }
                }

                if (anyCombatTarget)
                {
                    foreach (Troop troop in group.Units)
                    {
                        if (troop != null &&
                            troop.GetComponent<GenericAttacker>() != null &&
                            !troop.hasTarget())
                        {
                            Debug.Log($"[TroopAI] Group {group.GroupId} has a unit {troop.name} without a target, returning it to attack objective");

                            if (group.TargetGroup != null && group.TargetGroup.Units.Count > 0)
                            {
                                Troop attackTroop = group.TargetGroup.Units[
                                    UnityEngine.Random.Range(0, group.TargetGroup.Units.Count)
                                ];

                                if (attackTroop == null || attackTroop.Health.Value <= 0)
                                {
                                    Debug.Log("[TroopAI] jednotka náhodně přiřazená je neplatná");
                                    continue;
                                }

                                troop.Attack(attackTroop);
                                troop.MoveTo(attackTroop.gameObject.transform.position);
                            }
                        }
                    }
                }

                Debug.Log($"[TroopAI] Group {group.GroupId} has any combat target: {anyCombatTarget}");

                if (!anyCombatTarget)
                {
                    group.State = TroopGroupState.Idle;
                    group.attackingBuilding = false;
                    group.respondingToAttack = false;
                }
            }

            // 3. Skupina je nečinná – vyhledá nepřátelské budovy v okolí.
            // Nalezená budova změní stav skupiny na Attacking.
            if (group.State == TroopGroupState.Idle)
                ScanForEnemyBuildings();

            // 4. Skupina stále nemá cíl – přesune se k místu útoku.
            if (group.State == TroopGroupState.Idle)
                ReturnDistantUnitsToPoint(GetAttackObjective());
        }

        // ================================================
        // SBĚR SUROVIN
        // ================================================

        else if (group.Task == TroopGroupTask.Harvest)
        {
            UpdateSmartHarvest();
        }

        // ================================================
        // HLÍDKA
        // ================================================

        else if (group.Task == TroopGroupTask.Patrol)
        {
            UpdatePatrol();
        }
    }

    #endregion


    #region Výběr útočných cílů

    // Určí cílovou pozici podle aktuálního cíle skupiny.
    private Vector3 GetAttackObjective()
    {
        if (group.TargetTroop != null && group.TargetTroop.Health.Value > 0)
            return group.TargetTroop.transform.position;

        if (group.TargetBuilding != null && group.TargetBuilding.Health.Value > 0)
            return group.TargetBuilding.transform.position;

        return group.ObjectivePosition;
    }


    // Vyhledá nejbližší nepřátelskou budovu v dosahu jednotek.
    private bool ScanForEnemyBuildings()
    {
        Building nearest = null;
        float best = float.MaxValue;
        Vector3 center = Center();

        foreach (Troop troop in group.Units)
        {
            if (troop == null || troop.GetComponent<GenericAttacker>() == null)
                continue;

            foreach (Building building in troop.Scan<Building>(TroopScanType.Building))
            {
                if (building == null ||
                    building.OwnerClientId == group.OwnerClientId ||
                    building.Health.Value <= 0)
                    continue;

                float distance = (building.transform.position - center).sqrMagnitude;

                if (distance < best)
                {
                    best = distance;
                    nearest = building;
                }
            }
        }

        if (nearest == null)
        {
            Debug.Log("[TroopAI] žádná budova nebyla nalezena");
            return false;
        }

        Debug.Log($"[TroopAI] nalezena nejbližší budova {nearest.Type}");
        group.AttackBuilding(nearest);

        return true;
    }


    // Vyhledá nepřátelské skupiny v okolí jednotek.
    private bool ScanForAttackers(bool attackAnyEnemy)
    {
        foreach (Troop unit in group.Units)
        {
            if (unit == null) continue;

            foreach (TroopGroup enemy in unit.ScanTroopGroups())
            {
                if (enemy == null || enemy.OwnerClientId == group.OwnerClientId)
                    continue;

                if (!attackAnyEnemy && enemy.Task != TroopGroupTask.Attack)
                    continue;

                group.HandleEnemyGroupDetected(enemy);
                return true;
            }
        }

        Debug.Log($"[TroopAI] Group {group.GroupId} found no attackers.");
        return false;
    }


    // Vybere nejslabší jednotku podle zdraví a útočné síly.
    private static Troop SelectWeakest(List<Troop> troops)
    {
        Troop weakest = null;
        float score = float.MaxValue;

        foreach (Troop troop in troops)
        {
            if (troop == null) continue;

            float value = troop.Health.Value +
                          troop.Damage * Mathf.Max(1f, troop.AttackRange);

            if (value < score)
            {
                score = value;
                weakest = troop;
            }
        }

        return weakest;
    }


    // Vypočítá celkovou bojovou sílu skupiny.
    private static float EstimateStrength(IReadOnlyList<Troop> troops)
    {
        float value = 0f;

        foreach (Troop troop in troops)
        {
            if (troop != null)
                value += troop.Health.Value +
                         troop.Damage * Mathf.Max(1f, troop.AttackRange);
        }

        return value;
    }


    // Bojová síla – počítají se jen jednotky, které umí útočit (Cargo se nepočítá).
    private static float EstimateCombatStrength(IReadOnlyList<Troop> troops)
    {
        float value = 0f;

        foreach (Troop troop in troops)
        {
            if (troop == null || troop.Damage <= 0 || troop.GetComponent<GenericAttacker>() == null)
                continue;

            value += troop.Health.Value + troop.Damage * Mathf.Max(1f, troop.AttackRange);
        }

        return value;
    }


    // Síla útočné budovy (věže), počítaná stejně jako u jednotek.
    private static float EstimateBuildingStrength(Building building)
    {
        if (building == null) return 0f;
        return building.Health.Value + building.Damage * Mathf.Max(1f, building.AttackRange);
    }

    #endregion


    #region Pohyb a rozmístění jednotek

    // Vrátí příliš vzdálené jednotky na určenou pozici.
    private void ReturnDistantUnitsToPoint(Vector3 destination)
    {
        if (group == null || group.State != TroopGroupState.Idle || !IsServer())
            return;

        int unitCount = group.Units.Count;

        for (int i = 0; i < unitCount; i++)
        {
            Troop troop = group.Units[i];

            if (troop == null) continue;

            // Jednotka je dostatečně blízko cílové pozice.
            if (Vector3.Distance(troop.transform.position, destination) <= defendRadius)
            {
                idleReturnOrders.Remove(troop);
                continue;
            }

            // Kontrola, zda už jednotka nemá stejný pohybový rozkaz.
            bool sameOrder =
                idleReturnOrders.TryGetValue(troop, out Vector3 previousDestination) &&
                (previousDestination - destination).sqrMagnitude <= 0.25f;

            if (sameOrder && troop.IsMoving) continue;

            troop.RequestMove(destination, i, unitCount);
            idleReturnOrders[troop] = destination;
        }
    }


    // Vypočítá střední pozici všech jednotek ve skupině.
    private Vector3 Center()
    {
        Vector3 center = Vector3.zero;
        int count = 0;

        foreach (Troop troop in group.Units)
        {
            if (troop != null)
            {
                center += troop.transform.position;
                count++;
            }
        }

        return count > 0 ? center / count : transform.position;
    }

    #endregion


    #region Vyhledávání surovin

    // Vyhledá šrot v okolí jednotek a zaregistruje ho do správce surovin.
    private void scanForScrap()
    {
        foreach (Troop troop in group.Units)
        {
            foreach (Resource resource in troop.Scan<Resource>(TroopScanType.Scrap))
            {
                if (resource == null || resource.Depleted || resource.CoriumAmount.Value <= 0)
                    continue;

                if (resource is Scrap)
                {
                    group.Owner.ResourceManager.RegisterScrap(resource as Scrap);
                }
            }
        }
    }

    #endregion


    #region Chytrý sběr – rozhodování

    /// <summary>
    /// Rozhodovací strom sběru. Jde se odshora dolů:
    /// 1. utíkáme → jen řešíme útěk,
    /// 2. rozhlédneme se (zapíšeme nepřátele, smažeme ověřená bezpečná místa, případně utečeme),
    /// 3. skončil boj → zpátky ke sběru,
    /// 4. podle skóre vybereme nejlepší surovinu,
    /// 5. Cargo těží a vozí suroviny.
    /// </summary>
    private void UpdateSmartHarvest()
    {
        ResourceManager resourceManager = GetResourceManager();
        if (resourceManager == null) return;

        // 1. Útěk
        if (group.State == TroopGroupState.Fleeing)
        {
            UpdateHarvestFlee(resourceManager);
            return;
        }

        // 2. Rozhlédnout se kolem
        if (ScanHarvestSurroundings(resourceManager)) return;

        // 3. Boj skončil – nikdo z naší skupiny už nemá cíl
        if (group.State == TroopGroupState.Attacking && !AnyUnitHasTarget())
        {
            Debug.Log($"[TroopAI] Skupina {group.GroupId} dobojovala, vrací se ke sběru");
            group.State = TroopGroupState.Harvesting;
            group.attackingBuilding = false;
            group.respondingToAttack = false;
        }

        // 4. Výběr suroviny
        UpdateHarvestTarget(resourceManager);

        // 5. Rozkazy pro Cargo
        UpdateHarvestOrders();

        // 6. Bojové jednotky chodí s Cargem a chrání ho
        UpdateEscorts();
    }


    /// <summary>
    /// Bojové jednotky ve sběrné skupině doprovází Cargo.
    /// Každá jednotka si vezme jedno Cargo (rozdělí se rovnoměrně) a drží se u něj.
    /// Jednotky, které zrovna bojují, se nechávají bojovat.
    /// </summary>
    private void UpdateEscorts()
    {
        // Seznam Carga ve skupině
        List<Cargo> cargos = new List<Cargo>();
        foreach (Troop troop in group.Units)
        {
            Cargo cargo = troop as Cargo;
            if (cargo != null) cargos.Add(cargo);
        }

        if (cargos.Count == 0) return;

        int escortIndex = 0;

        foreach (Troop troop in group.Units)
        {
            if (troop == null || troop is Cargo) continue;
            if (troop.GetComponent<GenericAttacker>() == null) continue;

            // Každá další bojová jednotka hlídá další Cargo (dokola)
            Cargo protectedCargo = cargos[escortIndex % cargos.Count];
            escortIndex++;

            // Bojuje – nerušit
            if (troop.hasTarget()) continue;

            Vector3 cargoPosition = protectedCargo.transform.position;

            // Je dost blízko svého Carga
            if (FlatDistance(troop.transform.position, cargoPosition) <= escortFollowDistance) continue;

            // Už jde k němu – není potřeba dávat rozkaz znovu
            if (troop.IsMoving && FlatDistance(troop.AgentDestination, cargoPosition) <= escortFollowDistance * 0.5f)
                continue;

            troop.MoveTo(cargoPosition);
        }
    }


    /// <summary>
    /// Někdo na sběrače zaútočil. Zapíše nebezpečí a rozhodne se:
    /// když jsme dost silní, bráníme se, jinak utíkáme.
    /// </summary>
    private void HandleHarvestAttacked(Vector3 threatPosition, float enemyStrength, string source,
        TroopGroup attackerGroup, Building attackerBuilding)
    {
        ResourceManager resourceManager = GetResourceManager();
        if (resourceManager == null) return;

        // Zapamatovat si nepřítele i u suroviny, kterou jsme těžili
        resourceManager.ReportDanger(threatPosition, enemyStrength, source);
        if (harvestTarget != null)
            resourceManager.ReportDanger(harvestTarget.transform.position, enemyStrength, source);

        // Už utíkáme nebo už bojujeme – nic nového
        if (group.State == TroopGroupState.Fleeing) return;
        if (group.State == TroopGroupState.Attacking && AnyUnitHasTarget()) return;

        float myStrength = EstimateCombatStrength(group.Units);

        if (myStrength > 0f && myStrength >= enemyStrength * fightBackStrengthRatio)
        {
            Debug.Log($"[TroopAI] Sběrači skupiny {group.GroupId} se brání ({myStrength} vs {enemyStrength})");

            if (attackerGroup != null) group.AttackGroup(attackerGroup);
            else if (attackerBuilding != null) group.AttackBuilding(attackerBuilding);
            return;
        }

        Debug.Log($"[TroopAI] Sběrači skupiny {group.GroupId} jsou slabší ({myStrength} vs {enemyStrength}), utíkají");
        StartHarvestFlee(threatPosition);
    }


    /// <summary>
    /// Rozhlédne se kolem všech jednotek. Viděné nepřátele zapíše jako nebezpečí.
    /// Když nikoho nevidí, smaže nebezpečí v okolí (místo je ověřené jako bezpečné).
    /// Vrací true, když skupina začala utíkat.
    /// </summary>
    private bool ScanHarvestSurroundings(ResourceManager resourceManager)
    {
        float seenStrength = ScanHarvestThreats(resourceManager);

        if (seenStrength <= 0f)
        {
            ClearSafeDangers(resourceManager);
            return false;
        }

        // Už se bráníme – neutíkat uprostřed boje, který jsme si vybrali
        if (group.State == TroopGroupState.Attacking) return false;

        float myStrength = EstimateCombatStrength(group.Units);

        if (strongestThreat > 0f && strongestThreat > myStrength * fightBackStrengthRatio)
        {
            Debug.Log($"[TroopAI] Sběrači skupiny {group.GroupId} vidí silnějšího nepřítele ({strongestThreat}), utíkají");
            StartHarvestFlee(strongestThreatPosition);
            return true;
        }

        // Doprovod je silnější – nepřátelskou skupinu napadne dřív, než se dostane k Cargu
        if (strongestEnemyGroup != null && myStrength > 0f &&
            myStrength >= strongestEnemyGroupStrength * fightBackStrengthRatio)
        {
            Debug.Log($"[TroopAI] Doprovod skupiny {group.GroupId} útočí na skupinu {strongestEnemyGroup.GroupId}, aby chránil Cargo");
            group.AttackGroup(strongestEnemyGroup);
        }

        return false;
    }


    /// <summary>
    /// Najde nepřátele v dohledu jednotek, zapíše je do paměti nebezpečí
    /// a vrátí jejich celkovou sílu. Nejsilnější hrozbu uloží do strongestThreat.
    /// </summary>
    private float ScanHarvestThreats(ResourceManager resourceManager)
    {
        strongestThreat = 0f;
        strongestEnemyGroup = null;
        strongestEnemyGroupStrength = 0f;
        float totalStrength = 0f;

        // Každého nepřítele počítáme jen jednou, i když ho vidí víc jednotek
        List<TroopGroup> countedGroups = new List<TroopGroup>();
        List<Building> countedBuildings = new List<Building>();

        foreach (Troop unit in group.Units)
        {
            if (unit == null) continue;

            // Nepřátelské skupiny
            foreach (TroopGroup enemy in unit.ScanTroopGroups())
            {
                if (enemy == null || enemy.OwnerClientId == group.OwnerClientId || enemy.Units.Count == 0)
                    continue;
                if (countedGroups.Contains(enemy)) continue;
                countedGroups.Add(enemy);

                // Skupina bez útočníků (např. cizí sběrači) nás neohrožuje
                float strength = EstimateCombatStrength(enemy.Units);
                if (strength <= 0f) continue;

                Vector3 enemyCenter = GetGroupCenter(enemy);
                resourceManager.ReportDanger(enemyCenter, strength, $"skupina {enemy.GroupId}");
                totalStrength += strength;
                RememberStrongestThreat(enemyCenter, strength);

                // Nejsilnější nepřátelská skupina – na tu případně zaútočí doprovod
                if (strength > strongestEnemyGroupStrength)
                {
                    strongestEnemyGroupStrength = strength;
                    strongestEnemyGroup = enemy;
                }
            }

            // Nepřátelské věže
            foreach (Building building in unit.Scan<Building>(TroopScanType.Building))
            {
                if (!IsDangerousBuilding(building)) continue;
                if (countedBuildings.Contains(building)) continue;
                countedBuildings.Add(building);

                float strength = EstimateBuildingStrength(building);
                Vector3 buildingPosition = building.transform.position;
                resourceManager.ReportDanger(buildingPosition, strength, $"budova {building.Type}");
                totalStrength += strength;

                // Před věží utíkáme jen když na nás opravdu dostřelí
                if (IsAnyUnitNear(buildingPosition, building.AttackRange + towerSafetyMargin))
                    RememberStrongestThreat(buildingPosition, strength);
            }
        }

        return totalStrength;
    }


    private void RememberStrongestThreat(Vector3 position, float strength)
    {
        if (strength <= strongestThreat) return;

        strongestThreat = strength;
        strongestThreatPosition = position;
    }


    // Nepřátelská dostavěná budova, která umí střílet.
    private bool IsDangerousBuilding(Building building)
    {
        if (building == null) return false;
        if (building.OwnerClientId == group.OwnerClientId) return false;
        if (building.Health.Value <= 0 || building.Damage <= 0) return false;
        if (!building.IsConstructionComplete.Value) return false;
        return building.GetComponent<GenericAttacker>() != null;
    }


    // True, když je některá jednotka skupiny blíž než radius.
    private bool IsAnyUnitNear(Vector3 position, float radius)
    {
        foreach (Troop unit in group.Units)
        {
            if (unit != null && FlatDistance(unit.transform.position, position) <= radius)
                return true;
        }

        return false;
    }


    // Nikdo z jednotek nevidí nepřítele → nebezpečí v jejich okolí už neplatí.
    private void ClearSafeDangers(ResourceManager resourceManager)
    {
        if (resourceManager.Dangers.Count == 0) return;

        foreach (Troop unit in group.Units)
        {
            if (unit == null || unit.SightRange <= 0f) continue;

            // Jen kousek pod hranicí dohledu, aby místo bylo opravdu vidět
            resourceManager.ClearDangersNear(unit.transform.position, unit.SightRange * 0.8f);
        }
    }


    // True, když některá útočná jednotka skupiny má cíl.
    private bool AnyUnitHasTarget()
    {
        foreach (Troop troop in group.Units)
        {
            if (troop != null && troop.GetComponent<GenericAttacker>() != null && troop.hasTarget())
                return true;
        }

        return false;
    }


    private ResourceManager GetResourceManager()
    {
        if (group == null || group.Owner == null) return null;
        return group.Owner.ResourceManager;
    }

    #endregion


    #region Chytrý sběr – útěk

    /// <summary>Zastaví sběr i boj a pošle celou skupinu do bezpečí.</summary>
    private void StartHarvestFlee(Vector3 threatPosition)
    {
        foreach (Troop troop in group.Units)
        {
            if (troop == null) continue;

            troop.StopCurrentTask();

            Cargo cargo = troop as Cargo;
            if (cargo != null)
            {
                cargo.IsHarvesting.Value = false;
                cargo.IsDepositing.Value = false;
            }
        }

        group.attackingBuilding = false;
        group.respondingToAttack = false;
        group.State = TroopGroupState.Fleeing;

        // Po útěku se cíl vybere znovu – zapamatované nebezpečí sníží skóre starého cíle
        harvestTarget = null;

        fleePoint = GetHarvestFleePoint(threatPosition);
        OrderFleeMove(fleePoint);

        Debug.Log($"[TroopAI] Skupina {group.GroupId} utíká na {fleePoint}");
    }


    /// <summary>
    /// Kam utéct: k základně (Core), kde nás ubrání věže.
    /// Když Core nemáme nebo je nepřítel přímo u něj, utečeme směrem od nepřítele mimo jeho dohled.
    /// </summary>
    private Vector3 GetHarvestFleePoint(Vector3 threatPosition)
    {
        Vector3 center = Center();
        Core core = FindNearestCore(center);

        if (core != null && FlatDistance(core.transform.position, threatPosition) > fleeDistance)
            return core.transform.position;

        Vector3 away = center - threatPosition;
        away.y = 0f;
        if (away.sqrMagnitude < 0.01f) away = Vector3.forward;

        return center + away.normalized * fleeDistance;
    }


    private void OrderFleeMove(Vector3 point)
    {
        int count = group.Units.Count;

        for (int i = 0; i < count; i++)
        {
            Troop troop = group.Units[i];
            if (troop != null) troop.RequestMove(point, i, count);
        }

        fleeOrderTime = Time.time;
        fleeOrderedUnitCount = count;
    }


    /// <summary>
    /// Skupina utíká. Když dojde do bezpečí a nikoho nevidí, vrátí se ke sběru.
    /// </summary>
    private void UpdateHarvestFlee(ResourceManager resourceManager)
    {
        bool arrived = FlatDistance(Center(), fleePoint) <= fleeArriveRadius;
        bool stopped = AllUnitsStopped(fleeOrderTime);

        if (!arrived && !stopped)
        {
            // Rozkaz znovu jen když do skupiny přibyla jednotka
            if (fleeOrderedUnitCount != group.Units.Count)
                OrderFleeMove(fleePoint);
            return;
        }

        // Nepřítel je pořád vidět – čekáme v bezpečí (u základny nás brání věže)
        if (ScanHarvestThreats(resourceManager) > 0f) return;

        Debug.Log($"[TroopAI] Skupina {group.GroupId} je v bezpečí, vybírá nový cíl sběru");
        group.State = TroopGroupState.Harvesting;
        harvestTarget = null;
        nextHarvestRethink = 0f;
    }

    #endregion


    #region Chytrý sběr – skóre surovin

    // Znovu vybere cíl, když ten starý zmizel nebo uplynul čas na přepočet.
    private void UpdateHarvestTarget(ResourceManager resourceManager)
    {
        bool targetInvalid = harvestTarget == null || harvestTarget.Depleted;
        if (!targetInvalid && Time.time < nextHarvestRethink) return;

        nextHarvestRethink = Time.time + Mathf.Max(0.5f, harvestRethinkInterval);

        Resource best = ChooseBestResource(resourceManager);

        if (best != harvestTarget)
        {
            string bestName = best != null ? best.name : "nic";
            Debug.Log($"[TroopAI] Skupina {group.GroupId} mění cíl sběru na {bestName}");
        }

        harvestTarget = best;
    }


    /// <summary>Spočítá skóre všech známých surovin a vrátí tu nejlepší.</summary>
    private Resource ChooseBestResource(ResourceManager resourceManager)
    {
        Vector3 center = Center();

        // Základna = nejbližší Core. Bez Core bereme jako základnu pozici skupiny.
        Core core = FindNearestCore(center);
        Vector3 basePosition = center;
        if (core != null) basePosition = core.transform.position;

        float myStrength = EstimateCombatStrength(group.Units);

        Resource best = null;
        float bestScore = float.MinValue;

        foreach (Resource resource in resourceManager.Resources)
        {
            if (resource == null || resource.Depleted) continue;

            float score = ScoreResource(resource, resourceManager, center, basePosition, myStrength);

            if (score > bestScore)
            {
                bestScore = score;
                best = resource;
            }
        }

        return best;
    }


    /// <summary>
    /// Skóre jedné suroviny. Čím víc, tím lepší. Každý řádek je jedna podmínka,
    /// nové podmínky se přidávají jako další řádky.
    /// </summary>
    private float ScoreResource(Resource resource, ResourceManager resourceManager,
        Vector3 groupCenter, Vector3 basePosition, float myStrength)
    {
        Vector3 position = resource.transform.position;
        float score = 0f;

        // 1. Kolik coria v surovině je
        int amount = Mathf.Min(resource.CoriumAmount.Value, maxCountedAmount);
        score += amount * amountWeight;

        // 2. Blízkost k základně
        score -= FlatDistance(position, basePosition) * baseDistanceWeight;

        // 3. Jak daleko musí skupina jít
        score -= FlatDistance(position, groupCenter) * travelDistanceWeight;

        // 4. Zapamatovaný nepřítel u suroviny
        float danger = resourceManager.GetDangerStrengthNear(position);

        if (danger <= 0f)
        {
            score += safeResourceBonus;
        }
        else
        {
            score -= danger * dangerWeight;

            if (danger > myStrength)
                score -= strongerEnemyPenalty;
        }

        // 5. Nepřítel na cestě mezi základnou a surovinou (bez toho, co už je přímo u suroviny)
        float pathDanger = resourceManager.GetDangerStrengthOnPath(basePosition, position) - danger;
        if (pathDanger > 0f)
            score -= pathDanger * dangerWeight * pathDangerFactor;

        // 6. Surovinu už těží jiná naše skupina
        score -= CountOtherGroupsHarvesting(resource) * crowdingPenalty;

        // 7. Současný cíl – ať skupina zbytečně nepřebíhá
        if (resource == harvestTarget)
            score += currentTargetBonus;

        // 8. Surovina, kterou vybral hráč
        if (resource == group.TargetResource)
            score += playerTargetBonus;

        return score;
    }


    // Kolik jiných našich skupin už tuhle surovinu těží.
    private int CountOtherGroupsHarvesting(Resource resource)
    {
        if (group.Owner == null) return 0;

        int count = 0;

        foreach (TroopGroup other in group.Owner.MyGroups)
        {
            if (other == null || other == group || other.AI == null) continue;
            if (other.Task != TroopGroupTask.Harvest) continue;

            if (other.AI.HarvestTarget == resource)
                count++;
        }

        return count;
    }


    // Surovinu u sebe Cargo cestou těží jen tehdy, když u ní není zapamatovaný nepřítel.
    private bool IsSafeNearbyResource(Resource resource, ResourceManager resourceManager)
    {
        if (resource == harvestTarget) return true;
        if (resourceManager == null) return true;
        return resourceManager.GetDangerStrengthNear(resource.transform.position) <= 0f;
    }


    // Nejbližší vlastní Core k pozici, nebo null.
    private Core FindNearestCore(Vector3 position)
    {
        if (group.Owner == null || group.Owner.BuildingInteractor == null) return null;

        Core nearest = null;
        float nearestDistance = float.MaxValue;

        foreach (Building building in group.Owner.BuildingInteractor.MyBuildings)
        {
            if (building == null || building.OwnerClientId != group.OwnerClientId) continue;
            if (building.Type != Building.BuildingType.Core) continue;

            Core core = building as Core;
            if (core == null) continue;

            float distance = FlatDistance(core.transform.position, position);

            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = core;
            }
        }

        return nearest;
    }

    #endregion


    #region Sběr a ukládání surovin

    private void UpdateHarvestOrders()
    {
        foreach (Troop troop in group.Units)
        {
            if (!(troop is Cargo cargo)) continue;

            if (group.Owner == null || group.Owner.BuildingInteractor == null)
                return;

            IReadOnlyList<Building> buildings = group.Owner.BuildingInteractor.MyBuildings;

            // ================================================
            // SBĚR SUROVIN
            // ================================================

            if (!cargo.IsCargoFull && !(cargo.IsDepositing.Value && cargo.HasCargo))
            {
                cargo.IsDepositing.Value = false;
                cargo.IsHarvesting.Value = false;

                // Cíl vybírá celá skupina podle skóre (viz ChooseBestResource)
                ResourceManager resourceManager = group.Owner.ResourceManager;

                // Vyhledání surovin v okolí samotné jednotky.
                Resource scannedResource = null;
                float scannedResourceDistance = float.MaxValue;
                bool targetInSight = false;

                foreach (Resource resource in cargo.Scan<Resource>(TroopScanType.Scrap))
                {
                    Debug.Log("[TroopAI] Scan scrapu kolem sebe");

                    if (resource == null || resource.Depleted || resource.CoriumAmount.Value <= 0)
                        continue;

                    if (resource is Scrap)
                    {
                        resourceManager.RegisterScrap(resource as Scrap);
                    }

                    if (resource == harvestTarget) targetInSight = true;

                    // Cestou se těží jen bezpečné suroviny
                    if (!IsSafeNearbyResource(resource, resourceManager)) continue;

                    float distance = (resource.transform.position - cargo.transform.position).sqrMagnitude;

                    if (distance < scannedResourceDistance)
                    {
                        scannedResource = resource;
                        scannedResourceDistance = distance;
                    }
                }

                // Pokud není dostupná žádná surovina, jednotka ukončí aktuální úkol.
                if (harvestTarget == null)
                {
                    Debug.Log("[TroopAI] Žádný resource poblíž");
                    cargo.StopCurrentTask();
                    cargo.status.Value = Troop.State.idle;
                    continue;
                }

                // Vyhledání koria v okolí jednotky.
                foreach (Resource resource in cargo.Scan<Resource>(TroopScanType.Coria))
                {
                    Debug.Log("[TroopAI] Scan coria kolem sebe");

                    if (resource == null || resource.Depleted || resource.CoriumAmount.Value <= 0)
                        continue;

                    if (resource == harvestTarget) targetInSight = true;

                    // Cestou se těží jen bezpečné suroviny
                    if (!IsSafeNearbyResource(resource, resourceManager)) continue;

                    float distance = (resource.transform.position - cargo.transform.position).sqrMagnitude;

                    if (distance < scannedResourceDistance)
                    {
                        Debug.Log("[TroopAI] Našlo se korium kolem sebe");
                        scannedResource = resource;
                        scannedResourceDistance = distance;
                    }
                }

                // Vybraný cíl skupiny má přednost, když ho Cargo vidí.
                if (targetInSight)
                    scannedResource = harvestTarget;

                // Cargo jde jinam než k cíli (cíl se mezitím změnil) – musí dostat nový rozkaz.
                bool goingElsewhere =
                    FlatDistance(cargo.AgentDestination, harvestTarget.transform.position) > harvestRetargetDistance;

                // Zahájení sběru nebo přesun k vybrané surovině.
                if (scannedResource != null)
                {
                    Debug.Log("[TroopAI] cargo harvestuje");
                    cargo.IsHarvesting.Value = true;
                    cargo.Harvest(scannedResource);
                }
                else if (cargo.status.Value != Troop.State.moving || !cargo.IsMoving || goingElsewhere)
                {
                    Debug.Log("[TroopAI] pohyb k vybrané surovině");
                    cargo.MoveTo(harvestTarget.transform.position);
                }

                continue;
            }

            // ================================================
            // UKLÁDÁNÍ SUROVIN
            // ================================================

            cargo.IsHarvesting.Value = false;

            // Vyhledání nejbližší budovy, která potřebuje Corium.
            Building depositTarget = null;
            Building.BuildingType selectedBuildingType = Building.BuildingType.Core;
            float depositDistance = float.MaxValue;

            foreach (Building building in buildings)
            {
                if (building == null ||
                    building.OwnerClientId != group.OwnerClientId ||
                    building.MissingCorium <= 0)
                    continue;

                float distance = (building.transform.position - cargo.transform.position).sqrMagnitude;

                if (distance < depositDistance)
                {
                    depositTarget = building;
                    selectedBuildingType = building.Type;
                    depositDistance = distance;
                }
            }

            // Pokud žádná budova nepotřebuje Corium, vyhledá nejbližší Core.
            if (depositTarget == null)
            {
                float nearestCoreDistance = float.MaxValue;

                foreach (Building building in buildings)
                {
                    if (building == null ||
                        building.OwnerClientId != group.OwnerClientId ||
                        building.Type != Building.BuildingType.Core)
                        continue;

                    float distance = (building.transform.position - cargo.transform.position).sqrMagnitude;

                    if (distance < nearestCoreDistance)
                    {
                        depositTarget = building;
                        selectedBuildingType = building.Type;
                        nearestCoreDistance = distance;
                    }
                }
            }

            // Pokud není dostupná žádná cílová budova, jednotka ukončí úkol.
            if (depositTarget == null)
            {
                cargo.IsDepositing.Value = false;
                cargo.StopCurrentTask();
                cargo.status.Value = Troop.State.idle;
                continue;
            }

            // Vyhledání vhodné budovy v okolí jednotky.
            Building scannedBuilding = null;
            float scannedBuildingDistance = float.MaxValue;

            foreach (Building building in cargo.Scan<Building>(TroopScanType.Building))
            {
                if (building == null ||
                    building.OwnerClientId != group.OwnerClientId ||
                    building.Type != selectedBuildingType ||
                    (selectedBuildingType != Building.BuildingType.Core && building.MissingCorium <= 0))
                    continue;

                float distance = (building.transform.position - cargo.transform.position).sqrMagnitude;

                if (distance < scannedBuildingDistance)
                {
                    scannedBuilding = building;
                    scannedBuildingDistance = distance;
                }
            }

            // Zahájení ukládání nebo přesun k cílové budově.
            if (scannedBuilding != null)
            {
                cargo.IsDepositing.Value = true;
                cargo.Deposit(scannedBuilding);
            }
            else if (cargo.status.Value != Troop.State.moving || !cargo.IsMoving)
            {
                cargo.MoveTo(depositTarget.transform.position);
            }
        }
    }


    // Vyhledá nejbližší dostupnou surovinu podle zadané pozice.
    private Resource FindNearestResource(Vector3 from)
    {
        Resource best = null;
        float bestDistance = float.MaxValue;

        ResourceManager resourceManager =
            group != null && group.Owner != null ? group.Owner.ResourceManager : null;

        if (resourceManager == null) return null;

        foreach (Resource resource in resourceManager.Resources)
        {
            if (resource == null || resource.Depleted || resource.CoriumAmount.Value <= 0)
                continue;

            float distance = (resource.transform.position - from).sqrMagnitude;

            if (distance < bestDistance)
            {
                best = resource;
                bestDistance = distance;
            }
        }

        return best;
    }

    #endregion


    #region Hlídka (Patrol)

    /// <summary>
    /// Rozhodovací strom hlídky. Jde se odshora dolů – první krok, který něco udělá,
    /// rozhodování ukončí. Nové chování se přidává jako další krok.
    /// </summary>
    private void UpdatePatrol()
    {
        // 1. Skupina se vrací na trasu nebo ustupuje – dokud nedojde, nic jiného neřeší.
        if (group.State == TroopGroupState.Returning || group.State == TroopGroupState.Fleeing)
        {
            UpdatePatrolReturn();
            return;
        }

        // 2. Skupina bojuje.
        if (group.State == TroopGroupState.Attacking)
        {
            UpdatePatrolCombat();
            return;
        }

        // 3. Jakýkoli jiný stav (např. po doplnění jednotek) vrátíme do hlídkování.
        if (group.State != TroopGroupState.Patrolling)
        {
            group.State = TroopGroupState.Patrolling;
            patrolMoveOrdered = false;
        }

        // 4. Nepřátelské jednotky poblíž trasy mají přednost.
        if (ScanForPatrolEnemies()) return;

        // 5. Nepřátelské budovy poblíž trasy.
        if (ScanForPatrolBuildings()) return;

        // 6. Nikdo tu není – chodíme mezi body tam a zpět.
        UpdatePatrolWalk();
    }


    // Chůze mezi začátkem a koncem hlídky.
    private void UpdatePatrolWalk()
    {
        Vector3 point = GetPatrolPoint();

        bool arrived = FlatDistance(Center(), point) <= patrolPointRadius;

        // Když se všechny jednotky zastavily (např. bod je za překážkou), bereme to jako dojití.
        if (arrived || (patrolMoveOrdered && AllUnitsStopped(patrolOrderTime)))
        {
            patrolGoingToEnd = !patrolGoingToEnd;
            patrolMoveOrdered = false;
            point = GetPatrolPoint();
            Debug.Log($"[TroopAI] Hlídka skupiny {group.GroupId} se otáčí, jde na {(patrolGoingToEnd ? "konec" : "začátek")}");
        }

        // Rozkaz k pohybu dáme znovu i tehdy, když do skupiny přibyla jednotka.
        if (!patrolMoveOrdered || patrolOrderedUnitCount != group.Units.Count)
            OrderPatrolMove(point);
    }


    // Boj během hlídky – hlídá vzdálenost od trasy a sílu nepřítele.
    private void UpdatePatrolCombat()
    {
        Vector3 center = Center();

        // a) Skupina se nechala vylákat moc daleko od trasy → vrací se.
        if (DistanceToPatrolRoute(center) > patrolLeashDistance)
        {
            Debug.Log($"[TroopAI] Hlídka skupiny {group.GroupId} je moc daleko od trasy, vrací se");
            StartPatrolReturn(ClosestPointOnPatrolRoute(center), TroopGroupState.Returning);
            return;
        }

        // b) Nepřítel je mnohem silnější → ústup na začátek trasy.
        if (group.TargetGroup != null && ShouldRetreatFrom(group.TargetGroup))
        {
            Debug.Log($"[TroopAI] Hlídka skupiny {group.GroupId} ustupuje před silnějším nepřítelem");
            patrolGoingToEnd = false;
            StartPatrolReturn(group.PatrolStart, TroopGroupState.Fleeing);
            return;
        }

        // c) Jednotky bez cíle dostanou nový cíl. Když už nikdo nebojuje, boj skončil.
        bool anyTarget = GivePatrolTargetsToIdleUnits();

        if (!anyTarget)
        {
            Debug.Log($"[TroopAI] Hlídka skupiny {group.GroupId} dobojovala, pokračuje v hlídce");
            group.State = TroopGroupState.Patrolling;
            group.attackingBuilding = false;
            group.respondingToAttack = false;
            patrolMoveOrdered = false;
        }
    }


    // Návrat na trasu po boji nebo ústup na začátek.
    private void UpdatePatrolReturn()
    {
        bool arrived = FlatDistance(Center(), patrolReturnPoint) <= patrolPointRadius;

        if (arrived || AllUnitsStopped(patrolOrderTime))
        {
            Debug.Log($"[TroopAI] Hlídka skupiny {group.GroupId} je zpět na trase");
            group.State = TroopGroupState.Patrolling;
            patrolMoveOrdered = false;
            return;
        }

        // Rozkaz znovu jen když do skupiny přibyla jednotka
        if (patrolOrderedUnitCount != group.Units.Count)
            OrderPatrolMove(patrolReturnPoint);
    }


    // Zastaví boj a pošle skupinu na zadaný bod.
    private void StartPatrolReturn(Vector3 point, TroopGroupState newState)
    {
        foreach (Troop troop in group.Units)
        {
            if (troop != null) troop.StopCurrentTask();
        }

        group.attackingBuilding = false;
        group.respondingToAttack = false;
        group.State = newState;
        patrolReturnPoint = point;
        OrderPatrolMove(point);
    }


    // Pošle všechny jednotky na bod ve formaci.
    private void OrderPatrolMove(Vector3 point)
    {
        int count = group.Units.Count;

        for (int i = 0; i < count; i++)
        {
            Troop troop = group.Units[i];
            if (troop != null) troop.RequestMove(point, i, count);
        }

        patrolMoveOrdered = true;
        patrolOrderedUnitCount = count;
        patrolOrderTime = Time.time;
    }


    // Bod, ke kterému hlídka právě jde.
    private Vector3 GetPatrolPoint()
    {
        if (patrolGoingToEnd) return group.PatrolEnd;
        return group.PatrolStart;
    }


    // Hledá nepřátelské skupiny, které jsou dost blízko trasy.
    private bool ScanForPatrolEnemies()
    {
        foreach (Troop unit in group.Units)
        {
            if (unit == null) continue;

            foreach (TroopGroup enemy in unit.ScanTroopGroups())
            {
                if (enemy == null || enemy.OwnerClientId == group.OwnerClientId || enemy.Units.Count == 0)
                    continue;

                // Nepřítele daleko od trasy ignorujeme, jinak by ho hlídka honila přes celou mapu.
                if (DistanceToPatrolRoute(GetGroupCenter(enemy)) > patrolLeashDistance)
                    continue;

                if (ShouldRetreatFrom(enemy))
                {
                    Debug.Log($"[TroopAI] Hlídka skupiny {group.GroupId} vidí silnějšího nepřítele, ustupuje");
                    patrolGoingToEnd = false;
                    StartPatrolReturn(group.PatrolStart, TroopGroupState.Fleeing);
                    return true;
                }

                Debug.Log($"[TroopAI] Hlídka skupiny {group.GroupId} útočí na skupinu {enemy.GroupId}");
                group.HandleEnemyGroupDetected(enemy);
                if (group.State == TroopGroupState.Attacking) return true;
            }
        }

        return false;
    }


    // Hledá nejbližší nepřátelskou budovu poblíž trasy.
    private bool ScanForPatrolBuildings()
    {
        Building nearest = null;
        float best = float.MaxValue;
        Vector3 center = Center();

        foreach (Troop troop in group.Units)
        {
            if (troop == null || troop.GetComponent<GenericAttacker>() == null)
                continue;

            foreach (Building building in troop.Scan<Building>(TroopScanType.Building))
            {
                if (building == null ||
                    building.OwnerClientId == group.OwnerClientId ||
                    building.Health.Value <= 0)
                    continue;

                if (DistanceToPatrolRoute(building.transform.position) > patrolLeashDistance)
                    continue;

                float distance = (building.transform.position - center).sqrMagnitude;

                if (distance < best)
                {
                    best = distance;
                    nearest = building;
                }
            }
        }

        if (nearest == null) return false;

        Debug.Log($"[TroopAI] Hlídka skupiny {group.GroupId} útočí na budovu {nearest.Type}");
        group.AttackBuilding(nearest);
        return group.State == TroopGroupState.Attacking;
    }


    // Jednotkám bez cíle přidělí nový cíl. Vrací false, když už nebojuje žádná jednotka.
    private bool GivePatrolTargetsToIdleUnits()
    {
        bool anyTarget = false;

        foreach (Troop troop in group.Units)
        {
            if (troop != null && troop.GetComponent<GenericAttacker>() != null && troop.hasTarget())
            {
                anyTarget = true;
                break;
            }
        }

        if (!anyTarget) return false;

        foreach (Troop troop in group.Units)
        {
            if (troop == null || troop.GetComponent<GenericAttacker>() == null || troop.hasTarget())
                continue;

            // Nejdřív nepřátelské jednotky, potom budova
            if (group.TargetGroup != null && group.TargetGroup.Units.Count > 0)
            {
                Troop enemy = group.TargetGroup.Units[UnityEngine.Random.Range(0, group.TargetGroup.Units.Count)];
                if (enemy == null || enemy.Health.Value <= 0) continue;

                troop.Attack(enemy);
                troop.MoveTo(enemy.transform.position);
            }
            else if (group.TargetBuilding != null && group.TargetBuilding.Health.Value > 0)
            {
                troop.Attack(group.TargetBuilding);
                troop.MoveTo(group.TargetBuilding.transform.position);
            }
        }

        return true;
    }


    // Ustoupit má smysl jen když je nepřítel mnohem silnější a skupina ještě není na začátku trasy.
    // Na začátku trasy už neustupuje a brání se.
    private bool ShouldRetreatFrom(TroopGroup enemy)
    {
        if (FlatDistance(Center(), group.PatrolStart) <= patrolPointRadius * 2f)
            return false;

        float myStrength = EstimateStrength(group.Units);
        float enemyStrength = EstimateStrength(enemy.Units);

        return enemyStrength > myStrength * patrolRetreatStrengthRatio;
    }


    // True, když se žádná jednotka nehýbe a od posledního rozkazu uplynula chvíle.
    private bool AllUnitsStopped(float orderTime)
    {
        if (Time.time < orderTime + patrolStuckTime) return false;

        foreach (Troop troop in group.Units)
        {
            if (troop != null && troop.IsMoving) return false;
        }

        return true;
    }


    // Nejbližší bod na úsečce mezi začátkem a koncem hlídky.
    private Vector3 ClosestPointOnPatrolRoute(Vector3 position)
    {
        Vector3 start = group.PatrolStart;
        Vector3 end = group.PatrolEnd;

        Vector3 route = end - start;
        route.y = 0f;
        Vector3 toPosition = position - start;
        toPosition.y = 0f;

        float lengthSqr = route.sqrMagnitude;
        if (lengthSqr < 0.01f) return start;

        // Jak daleko podél trasy bod leží: 0 = začátek, 1 = konec
        float t = Vector3.Dot(toPosition, route) / lengthSqr;
        t = Mathf.Clamp01(t);

        return start + (end - start) * t;
    }


    private float DistanceToPatrolRoute(Vector3 position)
    {
        return FlatDistance(position, ClosestPointOnPatrolRoute(position));
    }


    // Vzdálenost bez výšky – letecké jednotky jsou výš nad zemí.
    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }


    // Střed libovolné skupiny (i nepřátelské).
    private static Vector3 GetGroupCenter(TroopGroup otherGroup)
    {
        Vector3 center = Vector3.zero;
        int count = 0;

        foreach (Troop troop in otherGroup.Units)
        {
            if (troop != null)
            {
                center += troop.transform.position;
                count++;
            }
        }

        if (count == 0) return otherGroup.transform.position;
        return center / count;
    }

    #endregion


    #region Síťová kontrola

    // Ověří, zda aktuální instance běží na serveru.
    private bool IsServer()
    {
        return NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;
    }

    #endregion
}
