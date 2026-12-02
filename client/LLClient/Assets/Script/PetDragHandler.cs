using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// 挂在桌宠 PetImage 上：按住宠物拖动即可移动整个窗口（Windows 独立包）。
/// 与 Button 的点击互不冲突：拖动走 OnDrag，单击/双击仍由 Button.onClick 处理。
/// 右键单击：通知 GameClient 打开菜单；右键双击：取消菜单并关闭程序。
/// </summary>
public class PetDragHandler : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerClickHandler
{
    [Tooltip("右键双击关闭程序的判定间隔（秒）")]
    public float rightDoubleClickThreshold = 0.4f;

    TransparentWindow window;
    GameClient client;
    private float lastRightClickTime = -10f;
    private bool dragged;

    private void EnsureClient()
    {
        if (client == null) client = FindObjectOfType<GameClient>();
    }

    /// <summary>右键单击交给 GameClient 延迟弹菜单；右键双击取消菜单并退出。</summary>
    public void OnPointerClick(PointerEventData eventData)
    {
        if (dragged)
        {
            dragged = false;
            return;
        }
        EnsureClient();
        if (eventData.button == PointerEventData.InputButton.Right)
        {
            float now = Time.realtimeSinceStartup;
            if (now - lastRightClickTime <= rightDoubleClickThreshold)
            {
                lastRightClickTime = -10f;
                if (client != null) client.CancelPetRightClickMenu();
                Quit();
                return;
            }
            lastRightClickTime = now;
            // 单击先不弹，等过了双击判定窗口再由 GameClient 打开，避免挡住第二次右键
            if (client != null) client.OnPetRightClick();
        }
        else
        {
            // 左键/中键点击打断，避免间隔很久的两次右键误判为双击
            lastRightClickTime = -10f;
            if (client != null) client.CancelPetRightClickMenu();
        }
    }

    private static void Quit()
    {
        Debug.Log("[PetDragHandler] 右键双击，关闭程序");
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        dragged = false;
        window = FindObjectOfType<TransparentWindow>();
        if (window != null) window.BeginDrag();
    }

    public void OnDrag(PointerEventData eventData)
    {
        dragged = true;
        if (window == null) window = FindObjectOfType<TransparentWindow>();
        if (window != null) window.DragToCursor();
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        if (window != null) window.EndDrag();
    }
}
