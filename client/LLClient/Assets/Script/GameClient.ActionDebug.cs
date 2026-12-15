using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// RQ-001 纸娃娃动作调试入口：F6 切下一个动作，F7 回 stand1。
/// 桌宠态与创角预览态共用同一套按键，按当前活跃的动画器自动分派。
/// 判据以帧号推进为准：Console 打 [ActionDebug] 行，屏幕角标显示 action/frame。
/// </summary>
public partial class GameClient
{
    private const float ActionDebugHoldSeconds = 5f;
    private const string ActionDebugTag = "[ActionDebug]";

    private GameObject actionDebugRoot;
    private Text actionDebugLabel;
    private MapleCharacterAnimator actionDebugShown;
    private string actionDebugTargetName = "";
    private float actionDebugHideAt;

    /// <summary>消费本次 F6/F7；返回 false 表示没有可操作对象，按键继续走原有逻辑。</summary>
    private bool TryHandleActionDebugKeys()
    {
        bool reset = Input.GetKeyDown(KeyCode.F7);
        bool next = Input.GetKeyDown(KeyCode.F6);
        if (!next && !reset) return false;

        MapleCharacterAnimator animator = ResolveActionDebugAnimator(out string targetName);
        if (animator == null) return false;

        PlayActionDebug(animator, targetName, reset ? "stand1" : NextActionName(animator.currentAction));
        return true;
    }

    /// <summary>创角面板优先，其次桌宠；聊天打开时不接管，避免抢输入。</summary>
    private MapleCharacterAnimator ResolveActionDebugAnimator(out string targetName)
    {
        targetName = "";

        if (charCreatePanel != null && charCreatePanel.activeSelf && charPreviewAnimator != null)
        {
            targetName = "创角预览";
            return charPreviewAnimator;
        }

        bool chatOpen = chatPanel != null && chatPanel.activeSelf;
        if (petPanel != null && petPanel.activeSelf && !chatOpen && petCharacterAnimator != null)
        {
            targetName = "桌宠";
            return petCharacterAnimator;
        }

        return null;
    }

    private static List<string> SortedActionNames()
    {
        var names = new List<string>(CharacterActionBook.Instance.ActionNames);
        names.Sort(System.StringComparer.Ordinal);
        return names;
    }

    private static string NextActionName(string current)
    {
        List<string> names = SortedActionNames();
        if (names.Count == 0) return "stand1";
        int index = names.IndexOf(current);
        return names[(index + 1 + names.Count) % names.Count];
    }

    private void PlayActionDebug(MapleCharacterAnimator animator, string targetName, string action)
    {
        // RQ-001 口径：本轮统一全循环，原速（帧间隔沿用 actions.json 的 delays）。
        animator.Play(action, true);

        List<string> names = SortedActionNames();
        int frames = CharacterActionBook.Instance.FrameCount(action);
        int seq = names.IndexOf(action) + 1;

        Debug.Log($"{ActionDebugTag} {seq}/{names.Count} action={action} frames={frames} loop=1 frame=0 target={targetName}");
        Append("[纸娃娃] " + targetName + " 动作: " + action + " (" + frames + "帧)");

        actionDebugShown = animator;
        actionDebugTargetName = targetName;
        actionDebugHideAt = Time.unscaledTime + ActionDebugHoldSeconds;
        EnsureActionDebugLabel();
        RefreshActionDebugLabel();
    }

    /// <summary>角标只创建一次；重复按 F6 不新增节点。</summary>
    private void EnsureActionDebugLabel()
    {
        if (actionDebugRoot != null || uiRoot == null) return;

        actionDebugRoot = new GameObject("ActionDebugLabel", typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Image), typeof(ActionDebugTicker));
        actionDebugRoot.transform.SetParent(uiRoot.transform, false);

        RectTransform rt = actionDebugRoot.GetComponent<RectTransform>();
        SetRect(rt, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(-160f, -32f), new Vector2(160f, -6f), new Vector2(0.5f, 1f));

        Image bg = actionDebugRoot.GetComponent<Image>();
        bg.color = new Color(0.06f, 0.07f, 0.09f, 0.82f);
        bg.raycastTarget = false;

        actionDebugLabel = CreateMenuText(actionDebugRoot.transform, "Label", "", 12, TextAnchor.MiddleCenter);
        SetRect(actionDebugLabel.rectTransform, Vector2.zero, Vector2.one,
            new Vector2(6f, 0f), new Vector2(-6f, 0f), new Vector2(0.5f, 0.5f));
        AssignMenuFont(actionDebugRoot);

        actionDebugRoot.GetComponent<ActionDebugTicker>().owner = this;
        actionDebugRoot.SetActive(false);
    }

    /// <summary>每帧刷新角标；超过 5 秒自动隐藏。</summary>
    internal void RefreshActionDebugLabel()
    {
        if (actionDebugRoot == null) return;

        if (actionDebugShown == null || Time.unscaledTime >= actionDebugHideAt)
        {
            if (actionDebugRoot.activeSelf) actionDebugRoot.SetActive(false);
            return;
        }

        if (!actionDebugRoot.activeSelf) actionDebugRoot.SetActive(true);
        if (actionDebugLabel != null)
        {
            actionDebugLabel.text = "action=" + actionDebugShown.currentAction
                + "  frame=" + actionDebugShown.Frame + "/" + Mathf.Max(1, actionDebugShown.FrameCount)
                + "  loop=" + (actionDebugShown.loop ? 1 : 0)
                + "  " + actionDebugTargetName;
        }
    }
}

/// <summary>挂在角标节点上驱动刷新，避免改动 GameClient.Update 主循环。</summary>
public class ActionDebugTicker : MonoBehaviour
{
    public GameClient owner;

    private void Update()
    {
        if (owner != null) owner.RefreshActionDebugLabel();
    }
}
