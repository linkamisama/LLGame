using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// 从 Maplestory_Classic_Data 重建 LLGame 导出目录的菜单工具。
/// 封装原本手动执行的两条 Python 导出命令与 Il2CppDumper 命令。
/// 所有路径可在 LLGame/Export Game Data/Settings 中配置，保存在 EditorPrefs。
/// </summary>
[InitializeOnLoad]
public static class LLGameDataExporter
{
    private const string PrefSource = "LLGame.Exporter.SourceData";
    private const string PrefOutput = "LLGame.Exporter.OutputRoot";
    private const string PrefPython = "LLGame.Exporter.Python";
    private const string PrefDumper = "LLGame.Exporter.Il2CppDumper";
    private const string PrefSkipDone = "LLGame.Exporter.SkipDone";

    private const string DefaultSource = @"E:\冒险岛online\mxdclassic\Maplestory_Classic_Data";
    private const string DefaultOutput = @"D:\LLClient\LLGame";
    private const string DefaultPython = "python";
    private const string DefaultDumper = @"D:\LLClient\LLGame\tools\Il2CppDumper-v39-sc\Il2CppDumper.exe";

    private struct ExportStep
    {
        public string Name;
        public string Exe;
        public string Args;
        public string WorkDir;
    }

    private static Process _process;
    private static readonly StringBuilder OutputBuffer = new StringBuilder();
    private static readonly object BufferLock = new object();
    private static readonly Queue<ExportStep> Queue = new Queue<ExportStep>();
    private static string _currentStep;
    private static bool _cancelled;

    static LLGameDataExporter()
    {
        EditorApplication.update += Tick;
    }

    // ---------- 路径配置 ----------

    private static string Source => EditorPrefs.GetString(PrefSource, DefaultSource);
    private static string Output => EditorPrefs.GetString(PrefOutput, DefaultOutput);
    private static string Python => EditorPrefs.GetString(PrefPython, DefaultPython);
    private static string Dumper => EditorPrefs.GetString(PrefDumper, DefaultDumper);
    private static bool SkipDone => EditorPrefs.GetBool(PrefSkipDone, true);

    // ---------- 菜单 ----------

    [MenuItem("LLGame/Export Game Data/Settings...", false, 0)]
    public static void OpenSettings()
    {
        LLGameExporterSettingsWindow.ShowWindow();
    }

    [MenuItem("LLGame/Export Game Data/Run Full Export", false, 10)]
    public static void RunFullExport()
    {
        if (!Prepare()) return;

        Queue.Clear();
        Queue.Enqueue(MakePythonStep("基础资源", "extract_maplestory_assets.py"));
        Queue.Enqueue(MakePythonStep("全量数据", "extract_maplestory_all.py"));
        Queue.Enqueue(MakeDumperStep());
        StartNext();
    }

    [MenuItem("LLGame/Export Game Data/Extract Basic Assets", false, 20)]
    public static void RunBasicAssets()
    {
        if (!Prepare()) return;
        Queue.Clear();
        Queue.Enqueue(MakePythonStep("基础资源", "extract_maplestory_assets.py"));
        StartNext();
    }

    [MenuItem("LLGame/Export Game Data/Extract All Data", false, 21)]
    public static void RunAllData()
    {
        if (!Prepare()) return;
        Queue.Clear();
        Queue.Enqueue(MakePythonStep("全量数据", "extract_maplestory_all.py"));
        StartNext();
    }

    [MenuItem("LLGame/Export Game Data/IL2CPP Dump", false, 22)]
    public static void RunIl2CppDump()
    {
        if (!PrepareDumper()) return;
        Queue.Clear();
        Queue.Enqueue(MakeDumperStep());
        StartNext();
    }

    [MenuItem("LLGame/Export Game Data/Export Character Actions", false, 23)]
    public static void RunCharacterActions()
    {
        if (_process != null && !_process.HasExited)
        {
            Debug.LogWarning("[LLGameExporter] 已有导出任务在运行，请先取消。");
            return;
        }
        if (!Directory.Exists(Source))
        {
            Debug.LogError("[LLGameExporter] 源目录不存在: " + Source);
            return;
        }

        string script = Path.Combine(Application.dataPath, "Editor", "export_character_actions.py");
        if (!File.Exists(script))
        {
            Debug.LogError("[LLGameExporter] 找不到纸娃娃动作导出脚本: " + script);
            return;
        }

        string clientRoot = Path.GetDirectoryName(Application.dataPath);
        Queue.Clear();
        Queue.Enqueue(new ExportStep
        {
            Name = "纸娃娃动作 (export_character_actions.py)",
            Exe = Python,
            Args = Quote(script) + " --llgame " + Quote(Output) + " --client " + Quote(clientRoot),
            WorkDir = Output
        });
        StartNext();
    }

    [MenuItem("LLGame/Export Game Data/Cancel Running Export", false, 90)]
    public static void Cancel()
    {
        if (_process == null || _process.HasExited)
        {
            Debug.Log("[LLGameExporter] 当前没有运行中的导出任务。");
            return;
        }
        _cancelled = true;
        try { _process.Kill(); }
        catch (Exception e) { Debug.LogWarning("[LLGameExporter] 终止进程失败: " + e.Message); }
    }

    // ---------- 步骤构造 ----------

    private static ExportStep MakePythonStep(string label, string scriptName)
    {
        string script = Path.Combine(Output, scriptName);
        var sb = new StringBuilder();
        sb.Append(Quote(script));
        sb.Append(" --src ").Append(Quote(Source));
        sb.Append(" --out ").Append(Quote(Output));
        if (SkipDone) sb.Append(" --skip-done");
        return new ExportStep
        {
            Name = label + " (" + scriptName + ")",
            Exe = Python,
            Args = sb.ToString(),
            WorkDir = Output
        };
    }

    private static ExportStep MakeDumperStep()
    {
        string gameAssembly = Path.GetFullPath(Path.Combine(Source, "..", "GameAssembly.dll"));
        string metadata = Path.Combine(Source, "il2cpp_data", "Metadata", "global-metadata.dat");
        string dumpOut = Path.Combine(Output, "Il2CppDump");
        return new ExportStep
        {
            Name = "IL2CPP Dump",
            Exe = Dumper,
            Args = Quote(gameAssembly) + " " + Quote(metadata) + " " + Quote(dumpOut),
            WorkDir = Output
        };
    }

    private static string Quote(string value)
    {
        return "\"" + value.Replace("\"", "\\\"") + "\"";
    }

    private static bool Prepare()
    {
        if (_process != null && !_process.HasExited)
        {
            Debug.LogWarning("[LLGameExporter] 已有导出任务在运行，请先取消。");
            return false;
        }
        if (!Directory.Exists(Source))
        {
            Debug.LogError("[LLGameExporter] 源目录不存在: " + Source);
            return false;
        }
        if (!File.Exists(Path.Combine(Output, "extract_maplestory_assets.py")) ||
            !File.Exists(Path.Combine(Output, "extract_maplestory_all.py")))
        {
            Debug.LogError("[LLGameExporter] 输出目录下找不到导出脚本: " + Output);
            return false;
        }
        if (string.IsNullOrEmpty(Python))
        {
            Debug.LogError("[LLGameExporter] 未配置 Python 解释器。");
            return false;
        }
        Directory.CreateDirectory(Output);
        return true;
    }

    private static bool PrepareDumper()
    {
        if (_process != null && !_process.HasExited)
        {
            Debug.LogWarning("[LLGameExporter] 已有导出任务在运行，请先取消。");
            return false;
        }
        if (!File.Exists(Dumper))
        {
            Debug.LogError("[LLGameExporter] Il2CppDumper 不存在: " + Dumper);
            return false;
        }
        string gameAssembly = Path.GetFullPath(Path.Combine(Source, "..", "GameAssembly.dll"));
        string metadata = Path.Combine(Source, "il2cpp_data", "Metadata", "global-metadata.dat");
        if (!File.Exists(gameAssembly)) Debug.LogError("[LLGameExporter] 找不到 GameAssembly.dll: " + gameAssembly);
        if (!File.Exists(metadata)) Debug.LogError("[LLGameExporter] 找不到 global-metadata.dat: " + metadata);
        return File.Exists(gameAssembly) && File.Exists(metadata);
    }

    // ---------- 进程调度 ----------

    private static void StartNext()
    {
        if (Queue.Count == 0)
        {
            Debug.Log("[LLGameExporter] 全部导出任务完成。");
            EditorUtility.ClearProgressBar();
            return;
        }

        ExportStep step = Queue.Dequeue();
        _currentStep = step.Name;
        _cancelled = false;
        lock (BufferLock) OutputBuffer.Clear();

        var psi = new ProcessStartInfo
        {
            FileName = step.Exe,
            Arguments = step.Args,
            WorkingDirectory = step.WorkDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        Debug.Log("[LLGameExporter] 开始: " + step.Name);
        try
        {
            _process = new Process { StartInfo = psi };
            _process.OutputDataReceived += OnOutput;
            _process.ErrorDataReceived += OnOutput;
            _process.Start();
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }
        catch (Exception e)
        {
            Debug.LogError("[LLGameExporter] 启动失败: " + e.Message);
            _process = null;
            StartNext();
        }
    }

    private static void OnOutput(object sender, DataReceivedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Data)) return;
        lock (BufferLock) OutputBuffer.AppendLine(e.Data);
    }

    private static void Tick()
    {
        if (_process == null) return;

        lock (BufferLock)
        {
            if (OutputBuffer.Length > 0)
            {
                string lines = OutputBuffer.ToString();
                OutputBuffer.Clear();
                Debug.Log("[LLGameExporter] " + lines.TrimEnd());
            }
        }

        if (!_process.HasExited) return;

        int code = _process.ExitCode;
        string finished = _currentStep;
        _process.Dispose();
        _process = null;

        if (_cancelled)
        {
            Debug.LogWarning("[LLGameExporter] 已取消: " + finished);
            Queue.Clear();
            EditorUtility.ClearProgressBar();
            return;
        }

        // 把最后一批输出读完
        lock (BufferLock)
        {
            if (OutputBuffer.Length > 0)
            {
                Debug.Log("[LLGameExporter] " + OutputBuffer.ToString().TrimEnd());
                OutputBuffer.Clear();
            }
        }

        if (code != 0)
        {
            Debug.LogError("[LLGameExporter] 失败(退出码 " + code + "): " + finished + "，后续步骤已跳过。");
            Queue.Clear();
            EditorUtility.ClearProgressBar();
            return;
        }

        Debug.Log("[LLGameExporter] 完成: " + finished);
        StartNext();
    }

    // ---------- 设置窗口 ----------

    private sealed class LLGameExporterSettingsWindow : EditorWindow
    {
        private string _source;
        private string _output;
        private string _python;
        private string _dumper;
        private bool _skipDone;
        private Vector2 _scroll;

        public static void ShowWindow()
        {
            var w = GetWindow<LLGameExporterSettingsWindow>("LLGame 导出设置");
            w.minSize = new Vector2(520f, 360f);
            w.Load();
            w.Show();
        }

        private void Load()
        {
            _source = EditorPrefs.GetString(PrefSource, DefaultSource);
            _output = EditorPrefs.GetString(PrefOutput, DefaultOutput);
            _python = EditorPrefs.GetString(PrefPython, DefaultPython);
            _dumper = EditorPrefs.GetString(PrefDumper, DefaultDumper);
            _skipDone = EditorPrefs.GetBool(PrefSkipDone, true);
        }

        private void Save()
        {
            EditorPrefs.SetString(PrefSource, _source);
            EditorPrefs.SetString(PrefOutput, _output);
            EditorPrefs.SetString(PrefPython, _python);
            EditorPrefs.SetString(PrefDumper, _dumper);
            EditorPrefs.SetBool(PrefSkipDone, _skipDone);
            Debug.Log("[LLGameExporter] 配置已保存。");
        }

        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.LabelField("从游戏数据目录重建 LLGame", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "依次执行：基础资源导出 → 全量数据导出 → IL2CPP Dump。\n" +
                "对应脚本位于 LLGame 根目录，可用 --src / --out 指定路径。",
                MessageType.Info);

            EditorGUILayout.Space(10f);
            _source = TextFieldWithBrowse("源数据目录 (Maplestory_Classic_Data)", _source, true);
            _output = TextFieldWithBrowse("输出目录 (LLGame)", _output, true);
            _python = TextFieldWithBrowse("Python 解释器", _python, false);
            _dumper = TextFieldWithBrowse("Il2CppDumper.exe", _dumper, false);
            _skipDone = EditorGUILayout.Toggle("跳过已完成 (--skip-done)", _skipDone);

            EditorGUILayout.Space(10f);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("保存", GUILayout.Height(26f))) Save();
            if (GUILayout.Button("检查环境", GUILayout.Height(26f))) CheckEnvironment();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(10f);
            EditorGUILayout.LabelField("执行", EditorStyles.boldLabel);
            if (GUILayout.Button("Run Full Export（全流程）", GUILayout.Height(30f)))
            {
                Save();
                RunFullExport();
            }
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("基础资源")) { Save(); RunBasicAssets(); }
            if (GUILayout.Button("全量数据")) { Save(); RunAllData(); }
            if (GUILayout.Button("IL2CPP")) { Save(); RunIl2CppDump(); }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndScrollView();
        }

        private static string TextFieldWithBrowse(string label, string value, bool folder)
        {
            EditorGUILayout.LabelField(label, EditorStyles.miniBoldLabel);
            EditorGUILayout.BeginHorizontal();
            value = EditorGUILayout.TextField(value);
            if (GUILayout.Button("...", GUILayout.Width(30f)))
            {
                string picked = folder
                    ? EditorUtility.OpenFolderPanel(label, value, "")
                    : EditorUtility.OpenFilePanel(label, Path.GetDirectoryName(value), Path.GetExtension(value));
                if (!string.IsNullOrEmpty(picked)) value = picked;
            }
            EditorGUILayout.EndHorizontal();
            return value;
        }

        private void CheckEnvironment()
        {
            Save();
            Debug.Log("[LLGameExporter] 源目录: " + (Directory.Exists(Source) ? "OK" : "缺失") + " -> " + Source);
            Debug.Log("[LLGameExporter] 导出脚本: " +
                (File.Exists(Path.Combine(Output, "extract_maplestory_assets.py")) &&
                 File.Exists(Path.Combine(Output, "extract_maplestory_all.py")) ? "OK" : "缺失"));
            Debug.Log("[LLGameExporter] Il2CppDumper: " + (File.Exists(Dumper) ? "OK" : "缺失") + " -> " + Dumper);

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = Python,
                    Arguments = "-c \"import UnityPy; print(UnityPy.__version__)\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    string version = p.StandardOutput.ReadToEnd().Trim();
                    p.WaitForExit(5000);
                    Debug.Log("[LLGameExporter] Python/UnityPy: " + (string.IsNullOrEmpty(version) ? "不可用" : version));
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[LLGameExporter] 无法启动 Python: " + e.Message);
            }
        }
    }
}
