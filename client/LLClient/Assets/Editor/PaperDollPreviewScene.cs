using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 菜单 LLGame/Open Paper Doll Preview：打开只含默认男角色纸娃娃的预览场景。
/// </summary>
public static class PaperDollPreviewScene
{
    public const string ScenePath = "Assets/Scenes/PaperDollPreview.unity";

    [MenuItem("LLGame/Open Paper Doll Preview")]
    public static void Open()
    {
        Scene scene;
        if (!File.Exists(ScenePath))
        {
            scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            Build(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
        }
        else
        {
            scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        }

        EditorSceneManager.SetActiveScene(scene);
        MuteOtherCameras(scene);
        var view = SceneView.lastActiveSceneView;
        if (view != null)
            view.Frame(new Bounds(Vector3.zero, new Vector3(8f, 5f, 2f)), false);
        var root = GameObject.Find("CharacterRoot");
        if (root != null && root.scene == scene)
            Selection.activeGameObject = root;
    }

    private static void Build(Scene scene)
    {
        var camGo = new GameObject("Main Camera");
        SceneManager.MoveGameObjectToScene(camGo, scene);
        camGo.tag = "MainCamera";
        camGo.transform.position = new Vector3(0f, 0f, -10f);
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.10f, 0.11f, 0.14f, 1f);
        cam.orthographic = true;
        cam.orthographicSize = 5f;
        cam.nearClipPlane = 0.3f;
        cam.farClipPlane = 100f;
        camGo.AddComponent<AudioListener>();

        var canvasGo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        SceneManager.MoveGameObjectToScene(canvasGo, scene);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = cam;
        canvas.planeDistance = 10f;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280f, 720f);
        scaler.matchWidthOrHeight = 0.5f;

        var bg = new GameObject("Background", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        bg.transform.SetParent(canvasGo.transform, false);
        var bgRt = bg.GetComponent<RectTransform>();
        bgRt.anchorMin = Vector2.zero;
        bgRt.anchorMax = Vector2.one;
        bgRt.offsetMin = Vector2.zero;
        bgRt.offsetMax = Vector2.zero;
        var bgImg = bg.GetComponent<Image>();
        bgImg.color = new Color(0.10f, 0.11f, 0.14f, 1f);
        bgImg.raycastTarget = false;

        var root = new GameObject("CharacterRoot", typeof(RectTransform), typeof(MapleCharacterRenderer));
        root.transform.SetParent(canvasGo.transform, false);
        var rt = root.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = new Vector2(160f, 160f);
        rt.localScale = new Vector3(4f, 4f, 1f);
    }

    private static void MuteOtherCameras(Scene keep)
    {
        var cameras = Object.FindObjectsOfType<Camera>();
        for (int i = 0; i < cameras.Length; i++)
        {
            if (cameras[i].gameObject.scene == keep) continue;
            cameras[i].enabled = false;
        }

        var listeners = Object.FindObjectsOfType<AudioListener>();
        for (int i = 0; i < listeners.Length; i++)
        {
            if (listeners[i].gameObject.scene == keep) continue;
            listeners[i].enabled = false;
        }
    }
}
