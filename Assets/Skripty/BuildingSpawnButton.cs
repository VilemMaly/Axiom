using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Vizuální stav tlačítka pro jeden typ budovy.
/// Při najetí myší ukáže budovu a její cenu v inspektoru.
/// </summary>
public class BuildingSpawnButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public Building.BuildingType buildingType;
    public bool unlocked;
    public Sprite lockedSprite;
    public Sprite unlockedSprite;
    private Image lockIcon;

    private Inspector inspector;
    private BuildingPlacementController placementController;
    private bool hovered;

    private void Awake()
    {
        FindLockIcon();
        RefreshLockImage();
    }

    private void Start()
    {
        RefreshLockImage();
    }

    public void Lock()
    {
        unlocked = false;
        RefreshLockImage();
    }

    public void Unlock()
    {
        unlocked = true;
        RefreshLockImage();
    }

    // Zachová kompatibilitu s pojmenováním použitém v TroopSpawnButton.
    public void UnLock() => Unlock();

    /// <summary>Najetí myší – ukáže budovu a její cenu v inspektoru.</summary>
    public void OnPointerEnter(PointerEventData eventData)
    {
        // UI je dítě hráče, takže inspektor i controller najdeme v rodičích
        if (inspector == null) inspector = GetComponentInParent<Inspector>();
        if (placementController == null) placementController = GetComponentInParent<BuildingPlacementController>();
        if (inspector == null || placementController == null) return;

        inspector.ShowBuildingPrefab(placementController.GetBuildingPrefab(buildingType));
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

    private void RefreshLockImage()
    {
        if (lockIcon == null)
            return;

        lockIcon.sprite = unlocked ? unlockedSprite : lockedSprite;
    }

    private void FindLockIcon()
    {
        Image[] childImages = GetComponentsInChildren<Image>(true);
        Image firstChildImage = null;

        foreach (Image childImage in childImages)
        {
            if (childImage == null || childImage.transform == transform)
                continue;

            if (firstChildImage == null)
                firstChildImage = childImage;

            if (childImage.name.IndexOf("lock", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                lockIcon = childImage;
                return;
            }
        }

        lockIcon = firstChildImage;
        if (lockIcon == null)
            Debug.LogWarning($"{nameof(BuildingSpawnButton)} on '{name}' could not find a child Image for its lock icon.", this);
    }
}
