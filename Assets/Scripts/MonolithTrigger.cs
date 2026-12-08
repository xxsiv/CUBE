using UnityEngine;

public class MonolithTrigger : MonoBehaviour
{
    public void Interact()
    {
        if (GameLoopManager.Instance.CurrentState != GameLoopManager.GameState.Sandbox)
            return;

        GameLoopManager.Instance.StartTowerClimb();
        gameObject.SetActive(false);
    }
}