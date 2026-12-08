using System;
using System.Collections.Generic;
using UnityEngine;

// Nové hodnoty přidávat vždy na konec – číslo enumu se posílá po síti
public enum TroopGroupState { Idle, Attacking, Fleeing, Harvesting, Scouting, Moving, Depositing, Patrolling, Returning }
public enum TroopGroupTask { Nothing, Defend, Attack, Harvest, Scout, Patrol }

/// <summary>Jednotka, která ve skupině zemřela a čeká na doplnění.</summary>
public class MissingUnit
{
    public TroopType Type;
    public int SlotIndex;
    // Kdy se smí znovu poslat žádost o spawn (aby se server nezahltil)
    public float NextTryTime;
}

/// <summary>A player's controllable collection of troops and its shared orders.</summary>
[DisallowMultipleComponent]
public class TroopGroup : MonoBehaviour
{
    [SerializeField] private int maxUnits = 20;
    [SerializeField] private int groupId = -1;
    [SerializeField] private bool refillUnits;
    private TroopAI troopAI;
    private readonly List<Troop> units = new List<Troop>();
    // Mrtvé jednotky, které se mají doplnit (vede si je jen vlastník skupiny)
    private readonly List<MissingUnit> missingUnits = new List<MissingUnit>();
    private TroopInteractor owner;

    public IReadOnlyList<Troop> Units => units;
    public List<MissingUnit> MissingUnits { get { return missingUnits; } }
    public int MaxUnits { get => maxUnits; set => maxUnits = Mathf.Max(1, value); }
    public int GroupId => groupId;
    public bool RefillUnits { get => refillUnits; set => refillUnits = value; }
    public TroopInteractor Owner => owner;
    private TroopGroupState state = TroopGroupState.Idle;
    public TroopGroupState State
    {
        get => state;
        internal set
        {
            if (state == value) return;
            state = value;
            // AI běží jen na serveru – majitel skupiny potřebuje stav vidět ve svém UI
            if (owner != null) owner.SendGroupStateToOwner(this);
        }
    }
    public TroopGroupTask Task { get; private set; } = TroopGroupTask.Nothing;
    public event Action<Troop> UnitDespawned;
    // Volá se, když se do skupiny přidá jednotka (u klienta až po síťovém spawnu)
    public event Action<Troop> UnitAdded;
    public Vector3 ObjectivePosition { get; private set; }
    // Dva body, mezi kterými skupina hlídkuje (jen u rozkazu Patrol)
    public Vector3 PatrolStart { get; private set; }
    public Vector3 PatrolEnd { get; private set; }
    // Dva body pro sběr (jen u rozkazu Harvest zadaného přes UI):
    // u HarvestPoint se hledají suroviny, u DepositPoint budovy na vykládání
    public Vector3 HarvestPoint { get; private set; }
    public Vector3 DepositPoint { get; private set; }
    // False = hráč body nezadal, AI hledá jako dřív (podle středu skupiny a Core)
    public bool HasHarvestPoints { get; private set; }
    public Troop TargetTroop { get; private set; }
    public Building TargetBuilding { get; private set; }
    public Resource TargetResource { get; private set; }
    public bool attackingBuilding;
    public bool respondingToAttack;
    public ulong OwnerClientId => owner != null ? owner.OwnerClientId : ulong.MaxValue;
    // Tým skupiny AI hráče (hráčská skupina má tým podle svého vlastníka)
    private ulong aiTeamId = ulong.MaxValue;
    /// <summary>Tým skupiny – podle něj se pozná přítel a nepřítel.</summary>
    public ulong TeamId
    {
        get
        {
            if (owner != null) return owner.OwnerClientId;
            return aiTeamId;
        }
    }
    public TroopGroup TargetGroup { get; private set; }
    public TroopAI AI => troopAI;

    // Upozornění v HUD – jak často se smí opakovat (v sekundách)
    private float attackNotifyCooldown = 30f;
    private float spottedNotifyCooldown = 30f;
    private float spottedCheckInterval = 2f;
    private float nextAttackNotifyTime;
    private float nextSpottedNotifyTime;
    private float nextSpottedCheckTime;

    private void Awake()
    {
        if (troopAI == null) troopAI = GetComponent<TroopAI>();
        if (troopAI == null) troopAI = gameObject.AddComponent<TroopAI>();
        troopAI.Initialize(this);
    }

    internal void SetOwner(TroopInteractor interactor) { owner = interactor; }
    /// <summary>Volá AiPlayer: skupina nepatří žádnému hráči, ale AI týmu.</summary>
    public void SetAiTeam(ulong teamId, int id)
    {
        aiTeamId = teamId;
        groupId = id;
    }
    internal void SetGroupId(int id) { groupId = id; }
    public bool AddUnit(Troop troop)
    {
        if (troop == null || units.Contains(troop) || units.Count >= maxUnits) return false;
        units.Add(troop);
        troop.Group = this;
        RemoveMissingUnit(troop.groupSpriteIndex);
        if (UnitAdded != null) UnitAdded.Invoke(troop);
        return true;
    }

    public void RemoveUnit(Troop troop)
    {
        if (troop == null || !units.Remove(troop)) return;
        UnitDespawned?.Invoke(troop);
        troop.Group = null;
        if (owner != null) owner.RememberMissingUnit(this, troop.Type, troop.groupSpriteIndex);

        // Skupina bez jednotek si nechává svůj rozkaz (Task, ObjectivePosition, TargetBuilding),
        // aby doplněné jednotky pokračovaly tam, kde ty staré skončily.
        if (units.Count == 0) ResetCombatState();
    }

    /// <summary>
    /// Zruší jen dočasný stav boje (koho právě bijeme), ale ponechá rozkaz skupiny.
    /// Volá se, když zemřou všechny jednotky.
    /// </summary>
    private void ResetCombatState()
    {
        TargetGroup = null;
        attackingBuilding = false;
        respondingToAttack = false;

        if (Task == TroopGroupTask.Harvest) State = TroopGroupState.Harvesting;
        else if (Task == TroopGroupTask.Scout) State = TroopGroupState.Scouting;
        else if (Task == TroopGroupTask.Patrol) State = TroopGroupState.Patrolling;
        else State = TroopGroupState.Idle;

        Debug.Log($"[TroopGroup] Skupina {GetGroupLetter()} přišla o všechny jednotky, rozkaz {Task} zůstává.");
    }

    /// <summary>Zapamatuje si jednotku, která se má do daného slotu doplnit.</summary>
    public void AddMissingUnit(TroopType type, int slotIndex)
    {
        // V jednom slotu může chybět jen jedna jednotka
        RemoveMissingUnit(slotIndex);

        MissingUnit missing = new MissingUnit();
        missing.Type = type;
        missing.SlotIndex = slotIndex;
        missing.NextTryTime = 0f;
        missingUnits.Add(missing);
    }

    /// <summary>Slot je zase obsazený, už ho není potřeba doplňovat.</summary>
    public void RemoveMissingUnit(int slotIndex)
    {
        for (int i = missingUnits.Count - 1; i >= 0; i--)
        {
            if (missingUnits[i].SlotIndex == slotIndex) missingUnits.RemoveAt(i);
        }
    }

    public MissingUnit FindMissingUnit(int slotIndex)
    {
        foreach (MissingUnit missing in missingUnits)
        {
            if (missing.SlotIndex == slotIndex) return missing;
        }
        return null;
    }

    public void Prune() { for (int i = units.Count - 1; i >= 0; i--) if (units[i] == null) units.RemoveAt(i); }

    /// <summary>
    /// Má skupina aspoň jednu živou jednotku?
    /// </summary>
    public bool HasUnits()
    {
        foreach (Troop troop in units)
        {
            if (troop != null) return true;
        }
        return false;
    }

    /// <summary>
    /// Najde místo, kde je nejvíc jednotek skupiny pohromadě, a vrátí jejich střed.
    /// Jednotky, které se zatoulaly daleko, střed neovlivní.
    /// Před voláním zkontroluj HasUnits().
    /// </summary>
    public Vector3 GetCrowdCenter(float radius)
    {
        // 1) Najdeme jednotku, která má kolem sebe nejvíc sousedů
        Troop crowdTroop = null;
        int bestCount = -1;
        foreach (Troop troop in units)
        {
            if (troop == null) continue;

            int count = CountUnitsNear(troop.transform.position, radius);
            if (count > bestCount)
            {
                bestCount = count;
                crowdTroop = troop;
            }
        }

        if (crowdTroop == null) return transform.position;

        // 2) Spočítáme průměrnou polohu jednotek v jejím okolí
        Vector3 crowdPosition = crowdTroop.transform.position;
        Vector3 sum = Vector3.zero;
        int sumCount = 0;
        foreach (Troop troop in units)
        {
            if (troop == null) continue;
            if (Vector3.Distance(troop.transform.position, crowdPosition) > radius) continue;

            sum += troop.transform.position;
            sumCount++;
        }

        return sum / sumCount;
    }

    // Kolik jednotek skupiny stojí do vzdálenosti radius od bodu
    private int CountUnitsNear(Vector3 position, float radius)
    {
        int count = 0;
        foreach (Troop troop in units)
        {
            if (troop == null) continue;
            if (Vector3.Distance(troop.transform.position, position) <= radius) count++;
        }
        return count;
    }

    public static List<Troop> GetUnitsInSameGroup(Troop member)
    {
        List<Troop> result = new List<Troop>();
        if (member == null || member.TroopGroupId.Value < 0) return result;
        foreach (Troop troop in FindObjectsByType<Troop>(FindObjectsSortMode.None))
            if (troop != null && troop.TeamId.Value == member.TeamId.Value && troop.TroopGroupId.Value == member.TroopGroupId.Value)
                result.Add(troop);
        return result;
    }

    public void SetTask(TroopGroupTask task, Vector3 position = default)
    {
        Debug.Log($"[TroopGroup] Group {groupId} assigned task {task} at {position}");
        owner?.RequestGroupOrder(this, task, position);
        StopAll();
        Task = task; ObjectivePosition = position; TargetTroop = null; TargetBuilding = null; TargetResource = null;
        HasHarvestPoints = false;
        State =task == TroopGroupTask.Harvest ? TroopGroupState.Harvesting : task == TroopGroupTask.Scout ? TroopGroupState.Scouting : task == TroopGroupTask.Defend ? TroopGroupState.Idle : TroopGroupState.Moving;
        if (task == TroopGroupTask.Defend) troopAI.SetDefendPosition(position);
        else if (task == TroopGroupTask.Attack) MoveAll(position);
        else if (task == TroopGroupTask.Scout) troopAI.BeginScout();
        else if (task == TroopGroupTask.Harvest) troopAI.BeginHarvest();
    }

    /// <summary>Zapomene nepřátelskou skupinu, na kterou jsme útočili (např. když průzkumníci utekli).</summary>
    internal void ClearTargetGroup()
    {
        TargetGroup = null;
    }

    /// <summary>
    /// Zapomene nepřátelskou skupinu i jednotku, na kterou jsme útočili
    /// (nepřítel zmizel v mlze války). Skupina se pak vrátí ke svému úkolu.
    /// </summary>
    internal void ForgetEnemyTarget()
    {
        TargetGroup = null;
        TargetTroop = null;
        respondingToAttack = false;
    }

    /// <summary>
    /// Server: vidí náš tým aspoň jednu jednotku z nepřátelské skupiny?
    /// </summary>
    public bool CanSeeGroup(TroopGroup enemyGroup)
    {
        if (enemyGroup == null) return false;

        foreach (Troop enemy in enemyGroup.Units)
        {
            if (enemy == null || enemy.Health.Value <= 0) continue;
            if (enemy.IsSeenByTeam(TeamId)) return true;
        }

        return false;
    }

    /// <summary>
    /// Nastaví skupině hlídku mezi dvěma body. Skupina chodí tam a zpět,
    /// útočí na nepřátele poblíž trasy a po boji se na trasu vrací.
    /// </summary>
    public void SetPatrol(Vector3 start, Vector3 end)
    {
        Debug.Log($"[TroopGroup] Skupina {GetGroupLetter()} hlídkuje mezi {start} a {end}");
        if (owner != null) owner.RequestPatrolOrder(this, start, end);
        StopAll();
        Task = TroopGroupTask.Patrol;
        ObjectivePosition = start;
        PatrolStart = start;
        PatrolEnd = end;
        TargetTroop = null;
        TargetBuilding = null;
        TargetResource = null;
        TargetGroup = null;
        attackingBuilding = false;
        respondingToAttack = false;
        State = TroopGroupState.Patrolling;
        troopAI.BeginPatrol();
    }

    /// <summary>
    /// Nastaví skupině sběr podle dvou bodů. Suroviny se hledají nejblíž bodu těžby,
    /// budovy na vykládání nejblíž bodu vykládání.
    /// </summary>
    public void SetHarvestPoints(Vector3 harvestPoint, Vector3 depositPoint)
    {
        Debug.Log($"[TroopGroup] Skupina {GetGroupLetter()} těží u {harvestPoint} a vykládá u {depositPoint}");
        if (owner != null) owner.RequestHarvestOrder(this, harvestPoint, depositPoint);
        StopAll();
        Task = TroopGroupTask.Harvest;
        ObjectivePosition = harvestPoint;
        HarvestPoint = harvestPoint;
        DepositPoint = depositPoint;
        HasHarvestPoints = true;
        TargetTroop = null;
        TargetBuilding = null;
        TargetResource = null;
        TargetGroup = null;
        attackingBuilding = false;
        respondingToAttack = false;
        State = TroopGroupState.Harvesting;
        troopAI.BeginHarvest();
    }

    public void Attack(Troop target)
    {
        if (target == null) return;
        foreach (Troop troop in Snapshot()) troop.StopCurrentTask();
        TargetTroop = target; TargetBuilding = null;
        if (target.Group != null) SetTargetGroup(target.Group);
        MoveAll(target.transform.position);
        State = TroopGroupState.Attacking;
    }

    public void Attack(Building target)
    {
        if (target == null) return;
        foreach (Troop troop in Snapshot()) troop.StopCurrentTask();
        TargetTroop = null; TargetBuilding = target;
        if (target != null) SetTargetBuilding(target);
        MoveAll(target.transform.position);
        State = TroopGroupState.Attacking;
    }

    public void AttackGroup(TroopGroup enemyGroup)
    {
        if (enemyGroup == null || enemyGroup == this || enemyGroup.Units.Count <= 0) return;
        TargetGroup = enemyGroup;
        AttackRandom(enemyGroup);
    }

    public void AttackBuilding(Building enemyBuilding)
    {
        if (enemyBuilding == null) return;
        // cíl měníme jen když ten původní neexistuje nebo je zničený
        if (TargetBuilding == null || TargetBuilding.Health.Value <= 0) TargetBuilding = enemyBuilding;
        AttackRandom(TargetBuilding);
    }

    private void AttackRandom(TroopGroup enemyGroup)
    {
        if (enemyGroup == null || enemyGroup == this) return;
        enemyGroup.Prune();

        bool anyAlive = false;
        foreach (Troop candidate in enemyGroup.Units)
            if (candidate != null && candidate.Health.Value > 0)
                anyAlive = true;
        if (!anyAlive) return;

        State = TroopGroupState.Attacking;
        foreach (Troop troop in units)
        {
            if (troop == null) continue;
            // Jednotky bez zbraně (Cargo) k nepříteli neposíláme
            if (troop.GetComponent<GenericAttacker>() == null) continue;

            // Jednotka už bojuje – jen zkontrolovat, jestli nehoní někoho daleko
            if (troop.hasTarget())
            {
                RetargetIfTooFar(troop, enemyGroup);
                continue;
            }

            Troop target = PickTargetFor(troop, enemyGroup);
            if (target == null) continue;
            Debug.Log($"[TroopGroup] Group {groupId} attacking enemy group {enemyGroup.GroupId} owned by {enemyGroup.OwnerClientId} with troop {troop.Type} targeting {target.Type}");
            // K cíli jednotku dovede GenericAttacker (a v dosahu ji zastaví)
            troop.Attack(target);
        }
    }

    /// <summary>
    /// Vybere cíl pro jednotku z nepřátelské skupiny.
    /// Náhodně jen z nepřátel, na které jednotka dosáhne. Když na nikoho nedosáhne, vezme nejbližšího.
    /// Dřív se bral náhodný nepřítel z celé skupiny – i čerstvě spawnutý daleko na základně,
    /// a jednotka pak prošla kolem nepřátel v dosahu a nezastavila se.
    /// </summary>
    public Troop PickTargetFor(Troop attacker, TroopGroup enemyGroup)
    {
        if (attacker == null || enemyGroup == null) return null;

        List<Troop> inRange = new List<Troop>();
        Troop nearest = null;
        float nearestDistance = float.MaxValue;

        foreach (Troop candidate in enemyGroup.Units)
        {
            if (!CanAttackTroop(attacker, candidate)) continue;

            float distance = Vector3.Distance(attacker.transform.position, candidate.transform.position);
            if (distance <= attacker.AttackRange)
                inRange.Add(candidate);

            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = candidate;
            }
        }

        if (inRange.Count > 0)
            return inRange[UnityEngine.Random.Range(0, inRange.Count)];

        return nearest;
    }

    /// <summary>
    /// Když jednotka míří na nepřítele mimo svůj dosah, ale jiný nepřítel ze skupiny
    /// je v dosahu, přepne se na něj. Jednotka tak nejde přes bojiště za vzdáleným cílem.
    /// </summary>
    public void RetargetIfTooFar(Troop troop, TroopGroup enemyGroup)
    {
        if (troop == null || enemyGroup == null) return;

        GenericAttacker attacker = troop.GetComponent<GenericAttacker>();
        if (attacker == null) return;

        // Budovy a jiné cíle neměníme, jen jednotky
        Troop currentTarget = attacker.CurrentTarget as Troop;
        if (currentTarget == null) return;

        // Cíl zadaný hráčem nepřebíjíme
        if (currentTarget == TargetTroop) return;

        float distance = Vector3.Distance(troop.transform.position, currentTarget.transform.position);
        if (distance <= troop.AttackRange) return;

        Troop newTarget = PickTargetFor(troop, enemyGroup);
        if (newTarget == null || newTarget == currentTarget) return;

        // Přepnout jen na nepřítele, který je opravdu v dosahu
        float newDistance = Vector3.Distance(troop.transform.position, newTarget.transform.position);
        if (newDistance > troop.AttackRange) return;

        Debug.Log($"[TroopGroup] {troop.name} mění cíl na {newTarget.name}, původní cíl je mimo dosah");
        troop.Attack(newTarget);
    }

    // Může jednotka na tohoto nepřítele vůbec útočit? (živý, cizí, letecký jen když umí na vzduch)
    private bool CanAttackTroop(Troop attacker, Troop candidate)
    {
        if (candidate == null) return false;
        if (candidate.Health.Value <= 0) return false;
        if (candidate.TeamId.Value == attacker.TeamId.Value) return false;
        if (candidate.IsAirUnit && !attacker.CanAttackAir) return false;
        // Nepřítele v mlze války nevidíme, takže na něj ani necílíme
        if (!candidate.IsSeenByTeam(attacker.TeamId.Value)) return false;
        return true;
    }

    private void AttackRandom(Building enemyBuilding)
    {
        if (enemyBuilding == null || enemyBuilding.TeamId == TeamId) 
        {
            Debug.Log($"[TroopGroup] Building neexistuje nebo je vlastněn stejným hráčem");
            return;
        }

        if (enemyBuilding.Health.Value <= 0)
        {
            Debug.Log($"[TroopGroup] Building je už zničený a nemá životy");
            return;
        }

        State = TroopGroupState.Attacking;
        foreach (Troop troop in units)
        {
            if (troop == null) continue;
            if (troop.hasTarget()) continue;
            // Jednotky bez zbraně (Cargo) k nepříteli neposíláme
            if (troop.GetComponent<GenericAttacker>() == null) continue;
            Building target = enemyBuilding;
            Debug.Log($"[TroopGroup] Group {groupId} attacking enemy building {enemyBuilding.Type} owned by {enemyBuilding.OwnerClientId} with troop {troop.Type} targeting {target.Type}");
            // K cíli jednotku dovede GenericAttacker (a v dosahu ji zastaví)
            troop.Attack(target);
        }
    }

    internal void HandleEnemyGroupDetected(TroopGroup enemyGroup)
    {
        if(State == TroopGroupState.Attacking) return;
        if (enemyGroup == null || enemyGroup == this) return;
        Debug.Log($"[TroopGroup] Group {groupId} detected enemy group {enemyGroup.GroupId} owned by {enemyGroup.OwnerClientId}");
        // Hlídka útočí na každého nepřítele, kterého uvidí (vzdálenost od trasy hlídá TroopAI)
        if (enemyGroup.State == TroopGroupState.Attacking || Task == TroopGroupTask.Attack || Task == TroopGroupTask.Patrol)
        {
            AttackGroup(enemyGroup);
            MarkAttacked(enemyGroup);
            State = TroopGroupState.Attacking;
        }
    }

    private void SetTargetGroup(TroopGroup target)
    {
        TargetGroup = target;
    }
    private void SetTargetBuilding(Building target)
    {
        attackingBuilding = true;
        respondingToAttack = false;
        TargetBuilding = target;
    }

    private static Troop SelectWeakest(IReadOnlyList<Troop> candidates)
    {
        Troop target = null;
        float score = float.MaxValue;
        foreach (Troop candidate in candidates)
        {
            if (candidate == null) continue;
            float value = candidate.Health.Value + candidate.Damage * Mathf.Max(1f, candidate.AttackRange);
            if (value < score) { score = value; target = candidate; }
        }
        return target;
    }


    public void MoveAll(Vector3 destination)
    {
        if (Task == TroopGroupTask.Attack) State = TroopGroupState.Idle;
        else if (Task == TroopGroupTask.Scout) State = TroopGroupState.Scouting;
        // U hlídky řídí stav TroopAI, tady ho neměníme
        else if (Task != TroopGroupTask.Harvest && Task != TroopGroupTask.Defend && Task != TroopGroupTask.Patrol) State = TroopGroupState.Moving;
        Prune();
        int count = units.Count;
        for (int i = 0; i < count; i++) units[i].RequestMove(destination, i, count);
    }

    public void MoveOrder(Vector3 destination)
    {
        owner?.RequestGroupOrder(this, TroopGroupTask.Nothing, destination);
        StopAll();
        TargetTroop = null; TargetBuilding = null; TargetResource = null;
        MoveAll(destination);
    }

    public void MoveUnit(Troop troop, Vector3 destination) { if (units.Contains(troop)) troop.RequestMove(destination); }
    public void AssignUnit(Troop troop, Building building) { if (units.Contains(troop) && building != null) troop.OnSelectBuilding(building); }
    public void AssignUnit(Troop troop, Troop target) { if (units.Contains(troop) && target != null) troop.OnSelectTroop(target); }
    public void StopAll()
    {
        Prune(); foreach (Troop troop in units) troop.StopCurrentTask();
        Task = TroopGroupTask.Nothing; State = TroopGroupState.Idle;
    }
    public void AssignAll(Building building) { if (building == null) return; foreach (Troop troop in Snapshot()) troop.OnSelectBuilding(building); }
    public void AssignAll(Troop target) { if (target == null) return; foreach (Troop troop in Snapshot()) troop.OnSelectTroop(target); }
    public void Harvest(Resource resource = null)
    {
        StopAll();
        TargetResource = resource; Task = TroopGroupTask.Harvest; State = TroopGroupState.Harvesting;
        HasHarvestPoints = false;
        troopAI.BeginHarvest();
    }

    internal void MarkAttacked(TroopGroup attacker)
    {
        if (attacker == null) return;
        NotifyUnderAttack();
        Debug.Log($"[TroopGroup] Group {groupId} attacked by {(attacker != null ? attacker.groupId.ToString() : "unknown")}");
        troopAI.RespondTo(attacker);
    }
    internal void MarkAttacked(Building attacker)
    {
        if (attacker == null) return;
        NotifyUnderAttack();
        Debug.Log($"[TroopGroup] Group {groupId} attacked by {(attacker != null ? attacker.Type : "unknown")}");
        troopAI.RespondTo(attacker);
    }

    private List<Troop> Snapshot() { Prune(); return new List<Troop>(units); }

    // ============================================================
    // UPOZORNĚNÍ V HUD (volá se jen na serveru)
    // ============================================================

    /// <summary>
    /// Pošle upozornění hráči, kterému skupina patří. Kliknutí na něj otevře tuto skupinu.
    /// </summary>
    private void NotifyOwner(HudNotification notification)
    {
        // Skupiny AI nemají hráče, kterému by se upozornění ukázalo
        if (owner == null) return;

        notification.Action = NotificationAction.OpenGroup;
        notification.GroupId = groupId;
        HudNotifications.SendToPlayer(owner.OwnerClientId, notification);
    }

    /// <summary>
    /// Skupinu někdo napadl – upozorní hráče (nejvýš jednou za attackNotifyCooldown).
    /// Kliknutí na upozornění otevře panel jednotek s touto skupinou.
    /// Volá se i z Troop.TakeDamage, takže zachytí každý zásah (střela, raketa, výbuch).
    /// </summary>
    internal void NotifyUnderAttack()
    {
        if (Time.time < nextAttackNotifyTime) return;
        nextAttackNotifyTime = Time.time + attackNotifyCooldown;

        HudNotification notification = HudNotifications.Create(NotificationType.Danger,
            "Skupina pod útokem", $"Nepřítel útočí na skupinu {GetGroupLetter()}! Klikni pro otevření skupiny.");
        notification.Key = "group_attack_" + groupId;
        NotifyOwner(notification);
    }

    /// <summary>
    /// Písmeno skupiny, jak ho hráč vidí na tlačítkách (1 = A, 2 = B, ...).
    /// </summary>
    private string GetGroupLetter()
    {
        if (groupId == 1) return "A";
        if (groupId == 2) return "B";
        if (groupId == 3) return "C";
        if (groupId == 4) return "D";
        return groupId.ToString();
    }

    /// <summary>
    /// Volá TroopAI: když skupina vidí cizí skupinu a nikdo z nich neútočí, upozorní hráče.
    /// </summary>
    internal void CheckEnemySpotted()
    {
        if (owner == null) return;
        if (Time.time < nextSpottedCheckTime || Time.time < nextSpottedNotifyTime) return;
        nextSpottedCheckTime = Time.time + spottedCheckInterval;

        // Když už bojujeme, hráč dostane upozornění "pod útokem"
        if (State == TroopGroupState.Attacking) return;

        foreach (Troop troop in units)
        {
            if (troop == null) continue;

            foreach (TroopGroup enemy in troop.ScanTroopGroups())
            {
                if (enemy == null || enemy.TeamId == TeamId) continue;
                if (enemy.State == TroopGroupState.Attacking) continue;
                if (!enemy.HasUnits()) continue;

                nextSpottedNotifyTime = Time.time + spottedNotifyCooldown;
                NotifyOwner(HudNotifications.Create(NotificationType.Warning,
                    "Nepřítel na dohled", $"Skupina {GetGroupLetter()} vidí nepřátelskou skupinu."));
                return;
            }
        }
    }

    /// <summary>
    /// Volá Troop.Die: jednotka ve skupině padla. Když byla poslední, je zničená celá skupina.
    /// </summary>
    internal void NotifyUnitLost(Troop deadTroop)
    {
        if (owner == null || deadTroop == null) return;

        bool anyAlive = false;
        foreach (Troop troop in units)
        {
            if (troop != null && troop != deadTroop && troop.Health.Value > 0) anyAlive = true;
        }

        HudNotification notification;
        if (anyAlive)
        {
            notification = HudNotifications.Create(NotificationType.Warning,
                "Ztráta jednotky", $"Skupina {GetGroupLetter()} přišla o jednotku {deadTroop.Type}.");
            // Více padlých v jedné bitvě = jedno upozornění
            notification.Key = "unit_lost_" + groupId;
            notification.Cooldown = 10f;
        }
        else
        {
            notification = HudNotifications.Create(NotificationType.Danger,
                "Skupina zničena", $"Skupina {GetGroupLetter()} přišla o všechny jednotky.");
            notification.Key = "group_destroyed_" + groupId;
        }
        NotifyOwner(notification);
    }
}