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
    public Troop TargetTroop { get; private set; }
    public Building TargetBuilding { get; private set; }
    public Resource TargetResource { get; private set; }
    public bool attackingBuilding;
    public bool respondingToAttack;
    public ulong OwnerClientId => owner != null ? owner.OwnerClientId : ulong.MaxValue;
    public TroopGroup TargetGroup { get; private set; }
    public TroopAI AI => troopAI;

    private void Awake()
    {
        if (troopAI == null) troopAI = GetComponent<TroopAI>();
        if (troopAI == null) troopAI = gameObject.AddComponent<TroopAI>();
        troopAI.Initialize(this);
    }

    internal void SetOwner(TroopInteractor interactor) { owner = interactor; }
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

        Debug.Log($"[TroopGroup] Skupina {groupId} přišla o všechny jednotky, rozkaz {Task} zůstává.");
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

    public static List<Troop> GetUnitsInSameGroup(Troop member)
    {
        List<Troop> result = new List<Troop>();
        if (member == null || member.TroopGroupId.Value < 0) return result;
        foreach (Troop troop in FindObjectsByType<Troop>(FindObjectsSortMode.None))
            if (troop != null && troop.OwnerClientId == member.OwnerClientId && troop.TroopGroupId.Value == member.TroopGroupId.Value)
                result.Add(troop);
        return result;
    }

    public void SetTask(TroopGroupTask task, Vector3 position = default)
    {
        Debug.Log($"[TroopGroup] Group {groupId} assigned task {task} at {position}");
        owner?.RequestGroupOrder(this, task, position);
        StopAll();
        Task = task; ObjectivePosition = position; TargetTroop = null; TargetBuilding = null; TargetResource = null;
        State = task == TroopGroupTask.Harvest ? TroopGroupState.Harvesting : task == TroopGroupTask.Scout ? TroopGroupState.Scouting : task == TroopGroupTask.Defend ? TroopGroupState.Idle : TroopGroupState.Moving;
        if (task == TroopGroupTask.Defend) troopAI.SetDefendPosition(position);
        else if (task == TroopGroupTask.Scout || task == TroopGroupTask.Attack) MoveAll(position);
        else if (task == TroopGroupTask.Harvest) troopAI.BeginHarvest();
    }

    /// <summary>
    /// Nastaví skupině hlídku mezi dvěma body. Skupina chodí tam a zpět,
    /// útočí na nepřátele poblíž trasy a po boji se na trasu vrací.
    /// </summary>
    public void SetPatrol(Vector3 start, Vector3 end)
    {
        Debug.Log($"[TroopGroup] Skupina {groupId} hlídkuje mezi {start} a {end}");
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
        List<Troop> validTargets = new List<Troop>();
        foreach (Troop candidate in enemyGroup.Units)
            if (candidate != null && candidate.Health.Value > 0)
                validTargets.Add(candidate);
        if (validTargets.Count == 0) return;

        State = TroopGroupState.Attacking;
        foreach (Troop troop in units)
        {
            if (troop == null) continue;
            if (troop.hasTarget()) continue;
            // Jednotky bez zbraně (Cargo) k nepříteli neposíláme
            if (troop.GetComponent<GenericAttacker>() == null) continue;
            Troop target = validTargets[UnityEngine.Random.Range(0, validTargets.Count)];
            Debug.Log($"[TroopGroup] Group {groupId} attacking enemy group {enemyGroup.GroupId} owned by {enemyGroup.OwnerClientId} with troop {troop.Type} targeting {target.Type}");
            troop.Attack(target);
            troop.MoveTo(target.transform.position);
        }
    }

    private void AttackRandom(Building enemyBuilding)
    {
        if (enemyBuilding == null || enemyBuilding.OwnerClientId == OwnerClientId) 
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
            troop.Attack(target);
            troop.MoveTo(target.transform.position);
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
        troopAI.BeginHarvest();
    }

    internal void MarkAttacked(TroopGroup attacker)
    {
        if (attacker == null) return;
        Debug.Log($"[TroopGroup] Group {groupId} attacked by {(attacker != null ? attacker.groupId.ToString() : "unknown")}");
        troopAI.RespondTo(attacker);
    }
    internal void MarkAttacked(Building attacker)
    {
        if (attacker == null) return;
        Debug.Log($"[TroopGroup] Group {groupId} attacked by {(attacker != null ? attacker.Type : "unknown")}");
        troopAI.RespondTo(attacker);
    }

    private List<Troop> Snapshot() { Prune(); return new List<Troop>(units); }
}