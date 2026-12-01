using UnityEngine;
using UnityEngine.UI;

/// <summary>Vizuální stav tlačítka pro jeden typ budovy.</summary>
public class BuildingSpawnButton : MonoBehaviour
{
    public Building.BuildingType buildingType;
    public bool unlocked;
    public Sprite lockedSprite;
    public Sprite unlockedSprite;
    private Image lockIcon;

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
