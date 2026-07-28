using UnityEngine;
using UnityEngine.SceneManagement;

public class ClickToStart : MonoBehaviour
{
    private void Awake()
    {
        // Apply local API/base URLs before Bugfender.Start(), then attach network logging (no OnGUI).
        BugfenderNetworkDemo.ApplyLocalUrlsIfNeeded();
        BugfenderNetworkDemo.EnsureExists();

        Bugfender.Log("BF Game Initialized");
    }

    void Update()
    {
        if (Input.GetMouseButtonDown(0))
        {
            Bugfender.Log("User tapped - loading game scene");
            BugfenderNetworkDemo.FireForGameplayEvent("push-to-start");
            SceneManager.LoadScene(1);
        }
    }
}
