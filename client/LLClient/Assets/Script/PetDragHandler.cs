using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// 挂在桌宠 PetImage 上：按住宠物拖动即可移动整个窗口（Windows 独立包）。
/// 与 Button 的点击互不冲突：拖动走 OnDrag，单击/双击仍由 Button.onClick 处理。
/// </summary>
public class PetDragHandler : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    TransparentWindow window;

    public void OnBeginDrag(PointerEventData eventData)
    {
        window = FindObjectOfType<TransparentWindow>();
        if (window != null) window.BeginDrag();
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (window == null) window = FindObjectOfType<TransparentWindow>();
        if (window != null) window.DragToCursor();
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        if (window != null) window.EndDrag();
    }
}
