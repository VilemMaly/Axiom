using UnityEngine;
using UnityEngine.UI;

public class TroopSpawnButton : MonoBehaviour
{
    public TroopType troopType;
    public bool unlocked = false;
    public Sprite lockedSprite;
    public Sprite unlockedSprite;
    [SerializeField] public Image LockIcon;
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
}
