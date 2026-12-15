// 独立场景入口：固定走登录、查档或创角、进入地图流程。
public sealed class SampleSceneClient : GameClient
{
#if UNITY_EDITOR
    // 编辑器热重载后，旧场景快照有时会丢失相机上的启动组件。
    [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void RestoreEditorEntry()
    {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (scene.path != "Assets/Scenes/SampleScene.unity" || FindObjectOfType<GameClient>() != null) return;
        var camera = UnityEngine.Camera.main;
        if (camera != null && UnityEngine.GameObject.Find("LLGameUI/SafeAreaRoot/LoginPanel") != null)
            camera.gameObject.AddComponent<SampleSceneClient>();
    }
#endif

    protected override void Awake()
    {
        enterMapOnLogin = true;
        entryMapId = 100000000;
        base.Awake();
    }
}
