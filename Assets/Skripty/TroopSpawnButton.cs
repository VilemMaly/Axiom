using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class TroopSpawnButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public TroopType troopType;
    public bool unlocked = false;
    public Sprite lockedSprite;
    public Sprite unlockedSprite;
    [SerializeField] public Image LockIcon;

    private Inspector inspector;
    private TroopSpawner troopSpawner;
    private bool hovered;
    void Start()
    {
        if(unlocked)
        {
            UnLock();
        }
        else
        {
            Lock();
        }
    }

    // Update is called once per frame
    void Update()
    {
        
    }

    public void Lock()
    {
        unlocked = false;
        LockIcon.sprite = lockedSprite;
    }

    public void UnLock()
    {
        unlocked = true;
        LockIcon.sprite = unlockedSprite;
    }

    /// <summary>Najetí myší – ukáže jednotku a její cenu v inspektoru.</summary>
    public void OnPointerEnter(PointerEventData eventData)
    {
        // UI je dítě hráče, takže inspektor i spawner najdeme v rodičích
        if (inspector == null) inspector = GetComponentInParent<Inspector>();
        if (troopSpawner == null) troopSpawner = GetComponentInParent<TroopSpawner>();
        if (inspector == null || troopSpawner == null) return;

        inspector.ShowTroopPrefab(troopSpawner.GetTroopPrefab(troopType));
        hovered = true;
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        StopHover();
    }

    // Když se panel schová pod myší, OnPointerExit nepřijde – zavřeme inspektor tady
    private void OnDisable()
    {
        StopHover();
    }

    private void StopHover()
    {
        if (!hovered) return;

        hovered = false;
        if (inspector != null) inspector.EndUiHover();
    }
}
