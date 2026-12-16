using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Windows 独立包：无边框透明窗口，空白处点击穿透到桌面；桌宠态可拖动宠物本体移动窗口。
/// 登录/聊天态保留边框方便拉伸，登录成功后切成无边框桌宠小窗。
/// 依赖 Player Settings：关闭 DXGI Flip Model、开启 Preserve Framebuffer Alpha、窗口模式为 Windowed。
/// 编辑器里不改窗口，避免影响正常预览。
/// </summary>
public class TransparentWindow : MonoBehaviour
{
    [Tooltip("窗口保持在其他程序之上")]
    public bool alwaysOnTop = true;

    [Tooltip("没有点到界面时，鼠标事件交给桌面")]
    public bool clickThroughEmpty = true;

    const int GWL_STYLE = -16;
    const int GWL_EXSTYLE = -20;
    const int WS_CAPTION = 0x00C00000;
    const int WS_THICKFRAME = 0x00040000;
    const long WS_POPUP = 0x80000000L;
    const int WS_EX_TRANSPARENT = 0x00000020;
    const uint SWP_NOSIZE = 0x0001;
    const uint SWP_NOMOVE = 0x0002;
    const uint SWP_NOZORDER = 0x0004;
    const uint SWP_NOACTIVATE = 0x0010;
    const uint SWP_FRAMECHANGED = 0x0020;
    const uint SWP_SHOWWINDOW = 0x0040;
    const int SM_XVIRTUALSCREEN = 76;
    const int SM_YVIRTUALSCREEN = 77;
    const int SM_CXVIRTUALSCREEN = 78;
    const int SM_CYVIRTUALSCREEN = 79;
    const int SW_MINIMIZE = 6;
    const int SW_RESTORE = 9;

    static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);

    IntPtr hwnd;
    bool clickThrough;
    bool mapPet;
    int previousWidth, previousHeight;

    public void SetMapMode(bool pet, int width, int height)
    {
#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
        EndDrag();
        bool switching = pet != mapPet;
        if (hwnd == IntPtr.Zero) ApplyWindow();
        if (pet && !mapPet && hwnd != IntPtr.Zero && GetWindowRect(hwnd, out RectNative rect))
        {
            previousWidth = rect.right - rect.left;
            previousHeight = rect.bottom - rect.top;
        }
        if (!pet && mapPet && previousWidth > 0 && previousHeight > 0)
        {
            width = previousWidth;
            height = previousHeight;
        }
        mapPet = pet;
        clickThroughEmpty = pet;
        SetClickThrough(false);
        // 首次进地图只切换鼠标穿透。Resize 使用外框尺寸，不能再传入客户区尺寸。
        if (!switching) return;
        SetFrameless(pet);
        Resize(pet ? 196 : width, pet ? 216 : height);
#endif
    }
    bool panelsPrepared;
    bool frameless;
    bool dragging;
    int dragGrabX;
    int dragGrabY;
    // 最小化期间不碰窗口：记下待办，还原后再补上，避免 SetWindowPos 把窗口又拉回来
    int pendingResizeW;
    int pendingResizeH;
    bool pendingResizeKeepBottom;
    bool hasPendingResize;
    bool pendingFrameless;
    bool hasPendingFrameless;
    readonly List<RaycastResult> hits = new List<RaycastResult>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (!Application.isPlaying || Application.isEditor) return;
        if (FindObjectOfType<TransparentWindow>() != null) return;
        var go = new GameObject("TransparentWindow");
        DontDestroyOnLoad(go);
        go.AddComponent<TransparentWindow>();
    }

    void Start()
    {
#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
        // 窗口失焦 / 最小化时仍然跑 Update，否则全局快捷键和收包都会停
        Application.runInBackground = true;
        ApplyWindow();
        PrepareCameras();
#else
        enabled = false;
#endif
    }

    void Update()
    {
#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
        if (hwnd == IntPtr.Zero)
        {
            ApplyWindow();
            return;
        }
        if (KeyboardTypingWatch.ConsumeMinimizeToggle() != 0) ToggleMinimize();
        // 最小化期间一律不动窗口，不然 SetWindowPos(SWP_SHOWWINDOW) 会把它显示回来
        if (IsIconic(hwnd)) return;
        PreparePanels();
        if (clickThroughEmpty) UpdateClickThrough();
#endif
    }

    /// <summary>Ctrl+H：最小化窗口，再按一次还原并置回顶层。</summary>
    void ToggleMinimize()
    {
        if (hwnd == IntPtr.Zero) ApplyWindow();
        if (hwnd == IntPtr.Zero) return;

        if (!IsIconic(hwnd))
        {
            SetClickThrough(false);
            ShowWindow(hwnd, SW_MINIMIZE);
            return;
        }

        ShowWindow(hwnd, SW_RESTORE);
        SetWindowPos(hwnd, alwaysOnTop ? HWND_TOPMOST : HWND_NOTOPMOST,
            0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
        SetForegroundWindow(hwnd);
        // 还原后补上最小化期间积压的窗口设置
        if (hasPendingFrameless)
        {
            hasPendingFrameless = false;
            SetFrameless(pendingFrameless);
        }
        if (hasPendingResize)
            Resize(pendingResizeW, pendingResizeH, pendingResizeKeepBottom);
    }

    void ApplyWindow()
    {
        hwnd = FindUnityWindow();
        if (hwnd == IntPtr.Zero) return;

        // 启动时（登录页）保留标题栏和粗边框，才能拖动、拉伸。
        // 登录成功后 GameClient 会调 SetFrameless(true) 切成桌宠小窗。
        long style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
        style |= WS_CAPTION | WS_THICKFRAME;
        SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(style));

        var margins = new Margins { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
        DwmExtendFrameIntoClientArea(hwnd, ref margins);

        IntPtr z = alwaysOnTop ? HWND_TOPMOST : HWND_NOTOPMOST;
        SetWindowPos(hwnd, z, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
        PrepareCameras();
    }

    /// <summary>桌宠态切无边框小窗，聊天/登录态恢复可拉伸边框。</summary>
    public void SetFrameless(bool value)
    {
#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
        if (hwnd == IntPtr.Zero) ApplyWindow();
        if (hwnd == IntPtr.Zero) return;
        if (IsIconic(hwnd))
        {
            pendingFrameless = value;
            hasPendingFrameless = true;
            return;
        }
        if (frameless == value) return;
        frameless = value;

        long style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
        if (value)
        {
            style &= ~(WS_CAPTION | WS_THICKFRAME);
            style |= WS_POPUP;
        }
        else
        {
            style &= ~WS_POPUP;
            style |= WS_CAPTION | WS_THICKFRAME;
        }
        SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(style));
        SetWindowPos(hwnd, alwaysOnTop ? HWND_TOPMOST : HWND_NOTOPMOST,
            0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
#endif
    }

    /// <summary>
    /// 改变窗口像素尺寸。keepBottom 为真时钉住窗口底边，聊天条会从宠物头顶长出来。
    /// </summary>
    public void Resize(int width, int height, bool keepBottom = false)
    {
#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
        pendingResizeW = width;
        pendingResizeH = height;
        pendingResizeKeepBottom = keepBottom;
        hasPendingResize = true;
        if (hwnd == IntPtr.Zero) ApplyWindow();
        if (hwnd == IntPtr.Zero || IsIconic(hwnd)) return;
        if (!GetWindowRect(hwnd, out RectNative rect)) return;

        int oldW = rect.right - rect.left;
        int oldH = rect.bottom - rect.top;
        int x = rect.left + (oldW - width) / 2;
        int y = keepBottom ? rect.bottom - height : rect.top + (oldH - height) / 2;

        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        int vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        if (x < vx) x = vx;
        if (y < vy) y = vy;
        if (x + width > vx + vw) x = vx + vw - width;
        if (y + height > vy + vh) y = vy + vh - height;

        SetWindowPos(hwnd, IntPtr.Zero, x, y, width, height,
            SWP_NOZORDER | SWP_NOACTIVATE);
        hasPendingResize = false;
#endif
    }

    /// <summary>记下光标相对窗口左上角的偏移，之后拖动都按这个抓点摆窗口。</summary>
    public void BeginDrag()
    {
#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
        if (hwnd == IntPtr.Zero) ApplyWindow();
        if (hwnd == IntPtr.Zero || IsIconic(hwnd)) return;
        if (!GetCursorPos(out Point cursor)) return;
        if (!GetWindowRect(hwnd, out RectNative rect)) return;
        dragGrabX = cursor.x - rect.left;
        dragGrabY = cursor.y - rect.top;
        dragging = true;
        SetClickThrough(false);
#endif
    }

    /// <summary>把窗口放到当前光标下，保持按下时的相对位置。不用指针增量，避免和窗口移动互相抵消。</summary>
    public void DragToCursor()
    {
#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
        if (!dragging) BeginDrag();
        if (!dragging || hwnd == IntPtr.Zero || IsIconic(hwnd)) return;
        if (!GetCursorPos(out Point cursor)) return;
        SetWindowPos(hwnd, IntPtr.Zero,
            cursor.x - dragGrabX, cursor.y - dragGrabY, 0, 0,
            SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
#endif
    }

    public void EndDrag()
    {
        dragging = false;
    }

    static void PrepareCameras()
    {
        var cameras = Camera.allCameras;
        for (int i = 0; i < cameras.Length; i++)
        {
            cameras[i].clearFlags = CameraClearFlags.SolidColor;
            cameras[i].backgroundColor = new Color(0f, 0f, 0f, 0f);
        }
    }

    void PreparePanels()
    {
        if (panelsPrepared) return;
        bool found = false;
        var images = Resources.FindObjectsOfTypeAll<Image>();
        for (int i = 0; i < images.Length; i++)
        {
            Image image = images[i];
            if (!image.gameObject.scene.IsValid()) continue;
            string name = image.gameObject.name;
            if (name == "LoginPanel" || name == "PetPanel")
            {
                // 面板底色透明且不接收射线，空白区域才能穿透到桌面
                Color c = image.color;
                c.a = 0f;
                image.color = c;
                image.raycastTarget = false;
                found = true;
            }
            else if (name == "Card" || name == "TopBar" || name == "ChatScroll" || name == "PetImage")
            {
                image.raycastTarget = true;
            }
        }
        if (found) panelsPrepared = true;
    }

    void UpdateClickThrough()
    {
        // 拖动中保持接收鼠标，穿透样式来回切换会把窗口抖开
        if (dragging)
        {
            SetClickThrough(false);
            return;
        }

        bool inside;
        bool overUi = IsPointerOverUi(out inside);
        // 在边框上时不要穿透，否则拖不动、拉不了大小
        SetClickThrough(mapPet ? !overUi : inside && !overUi);
    }

    void SetClickThrough(bool value)
    {
        if (value == clickThrough || hwnd == IntPtr.Zero || IsIconic(hwnd)) return;
        clickThrough = value;

        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        if (clickThrough) ex |= WS_EX_TRANSPARENT;
        else ex &= ~WS_EX_TRANSPARENT;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));

        IntPtr z = alwaysOnTop ? HWND_TOPMOST : HWND_NOTOPMOST;
        SetWindowPos(hwnd, z, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
    }

    bool IsPointerOverUi(out bool insideClient)
    {
        insideClient = false;
        if (EventSystem.current == null) return false;
        if (!GetCursorPos(out Point screen)) return false;
        if (!ScreenToClient(hwnd, ref screen)) return false;
        if (!GetClientRect(hwnd, out RectNative client)) return false;
        if (client.right <= 0 || client.bottom <= 0) return false;
        insideClient = screen.x >= 0 && screen.y >= 0 && screen.x < client.right && screen.y < client.bottom;

        float x = screen.x * (Screen.width / (float)client.right);
        float y = Screen.height - screen.y * (Screen.height / (float)client.bottom);
        if (mapPet) return MapPetWindow.Contains(new Vector2(x, y));
        var data = new PointerEventData(EventSystem.current)
        {
            position = new Vector2(x, y)
        };
        hits.Clear();
        EventSystem.current.RaycastAll(data, hits);
        return hits.Count > 0;
    }

    static IntPtr FindUnityWindow()
    {
        enumFound = IntPtr.Zero;
        enumPid = GetCurrentProcessId();
        EnumWindows(EnumCallback, IntPtr.Zero);
        return enumFound != IntPtr.Zero ? enumFound : GetActiveWindow();
    }

    static IntPtr enumFound;
    static uint enumPid;
    static readonly EnumWindowsProc EnumCallback = OnEnumWindow;

    static bool OnEnumWindow(IntPtr hWnd, IntPtr lParam)
    {
        uint pid;
        GetWindowThreadProcessId(hWnd, out pid);
        if (pid != enumPid || !IsWindowVisible(hWnd)) return true;
        var className = new StringBuilder(64);
        GetClassName(hWnd, className, className.Capacity);
        if (className.ToString() != "UnityWndClass") return true;
        enumFound = hWnd;
        return false;
    }

    static IntPtr GetWindowLongPtr(IntPtr hWnd, int index)
    {
        return IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, index) : GetWindowLong32(hWnd, index);
    }

    static IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value)
    {
        return IntPtr.Size == 8
            ? SetWindowLongPtr64(hWnd, index, value)
            : SetWindowLong32(hWnd, index, value);
    }

    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct Margins
    {
        public int cxLeftWidth;
        public int cxRightWidth;
        public int cyTopHeight;
        public int cyBottomHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Point
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RectNative
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("kernel32.dll")]
    static extern uint GetCurrentProcessId();

    [DllImport("user32.dll")]
    static extern IntPtr GetActiveWindow();

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    static extern IntPtr GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    static extern IntPtr SetWindowLong32(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hWnd, out RectNative lpRect);

    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out Point lpPoint);

    [DllImport("user32.dll")]
    static extern bool ScreenToClient(IntPtr hWnd, ref Point lpPoint);

    [DllImport("user32.dll")]
    static extern bool GetClientRect(IntPtr hWnd, out RectNative lpRect);

    [DllImport("dwmapi.dll")]
    static extern uint DwmExtendFrameIntoClientArea(IntPtr hWnd, ref Margins pMarInset);
}
