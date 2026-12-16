using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>兼容旧预制体的窗口拖拽。地图模式菜单由 MapModeMenu 处理。</summary>
public class PetDragHandler : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    private TransparentWindow window;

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
