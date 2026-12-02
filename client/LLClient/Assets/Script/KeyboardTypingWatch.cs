using System;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;

/// <summary>
/// 监听本机按键，只统计「有键按下」，不读取、不保存按了哪个键。
/// 桌宠用这个计数切换打字动画，行为和只看按键节奏的桌面宠物一样。
/// </summary>
public static class KeyboardTypingWatch
{
    const int WH_KEYBOARD_LL = 13;
    const int WM_KEYDOWN = 0x0100;
    const int WM_SYSKEYDOWN = 0x0104;

    static IntPtr hook;
    static HookProc hookProc;
    static int pendingKeyDowns;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
        if (hook != IntPtr.Zero) return;
        hookProc = OnKey;
        hook = SetWindowsHookEx(WH_KEYBOARD_LL, hookProc, GetModuleHandle(null), 0);
        Application.quitting += Uninstall;
#endif
    }

    static void Uninstall()
    {
#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
        if (hook == IntPtr.Zero) return;
        UnhookWindowsHookEx(hook);
        hook = IntPtr.Zero;
#endif
    }

    /// <summary>取走自上次调用以来的按下次数，并清零。</summary>
    public static int ConsumeKeyDowns()
    {
#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
        return Interlocked.Exchange(ref pendingKeyDowns, 0);
#else
        return Input.anyKeyDown ? 1 : 0;
#endif
    }

    static IntPtr OnKey(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                Interlocked.Increment(ref pendingKeyDowns);
        }
        return CallNextHookEx(hook, nCode, wParam, lParam);
    }

    delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll")]
    static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string lpModuleName);
}
