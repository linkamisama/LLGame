using System.Collections.Generic;
using System.Diagnostics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

/// <summary>
/// 横版地图预览的编辑器入口：
///   LLGame/Map/Build Gameplay Scene  → 生成 Assets/Scenes/GameMap.unity（并加进 Build Settings）
///   LLGame/Map/Export Map JSON       → 跑 Assets/Editor/export_map.py 重新导出地图数据
///
/// 为什么用菜单生成场景，而不是手写 .unity：手写 YAML 需要脚本 guid，Unity 重新导入脚本后
/// guid 对不上就会出现「The referenced script on this Behaviour is missing」，整个场景空白
/// （WorldMapPreview 就踩过这个坑）。
/// </summary>
public static class GameMapSceneBuilder
{
    const string ScenePath = "Assets/Scenes/GameMap.unity";
    const string ExportScript = "Assets/Editor/export_map.py";

    [MenuItem("LLGame/Map/Build Gameplay Scene")]
    public static void Build()
    {
        System.IO.Directory.CreateDirectory("Assets/Scenes");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var camGo = new GameObject("Main Camera");
        camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.06f, 0.07f, 0.09f, 1f);
        cam.orthographic = true;
        cam.orthographicSize = 5f;
        camGo.transform.position = new Vector3(0f, 0f, -10f);
        camGo.AddComponent<AudioListener>();

        var root = new GameObject("GameMap");
        var bootstrap = root.AddComponent<GameMapBootstrap>();
        bootstrap.mapId = 100000000;
        bootstrap.zoom = 1f;

        var es = new GameObject("EventSystem", typeof(UnityEngine.EventSystems.EventSystem),
            typeof(UnityEngine.EventSystems.StandaloneInputModule));
        es.transform.SetParent(null);

        EditorSceneManager.SaveScene(scene, ScenePath);
        AddToBuildSettings(ScenePath);
        Selection.activeGameObject = root;
        Debug.Log("已生成横版地图场景：" + ScenePath + "（按 Play 试走；数据来源 " + ExportScript + "）");
    }

    [MenuItem("LLGame/Map/Export Map JSON")]
    public static void ExportMap()
    {
        string script = System.IO.Path.GetFullPath(ExportScript);
        if (!System.IO.File.Exists(script))
        {
            Debug.LogError("找不到导出脚本：" + script);
            return;
        }
        var info = new ProcessStartInfo("python", "\"" + script + "\"")
        {
            WorkingDirectory = System.IO.Path.GetDirectoryName(script),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        try
        {
            using (var process = Process.Start(info))
            {
                string stdout = process.StandardOutput.ReadToEnd();
                string stderr = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (!string.IsNullOrEmpty(stdout)) Debug.Log(stdout);
                if (!string.IsNullOrEmpty(stderr)) Debug.LogWarning(stderr);
                if (process.ExitCode != 0)
                    Debug.LogError("export_map.py 退出码 " + process.ExitCode);
                else
                    AssetDatabase.Refresh();
            }
        }
        catch (System.Exception e)
        {
            Debug.LogError("运行 export_map.py 失败：" + e.Message);
        }
    }

    [MenuItem("LLGame/Map/Export Map JSON", true)]
    public static bool ExportMapValidate()
    {
        return System.IO.File.Exists(ExportScript);
    }

    static void AddToBuildSettings(string path)
    {
        var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        if (!scenes.Exists(s => s.path == path))
            scenes.Add(new EditorBuildSettingsScene(path, true));
        EditorBuildSettings.scenes = scenes.ToArray();
    }
}
