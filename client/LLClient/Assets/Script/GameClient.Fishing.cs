// Shared overlay control used by rename and ranking. Keep this script GUID for existing Unity projects.
using UnityEngine;
using UnityEngine.UI;

public partial class GameClient
{
    /// <summary>面板内的按钮：min/max 是相对面板左下角的矩形（像素）。</summary>
    private Button MakePanelButton(Transform parent, string name, string label,
        Vector2 min, Vector2 max, Color bg, UnityEngine.Events.UnityAction action)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        RectTransform rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = Vector2.zero;
        rt.pivot = Vector2.zero;
        rt.offsetMin = min;
        rt.offsetMax = max;

        Image img = go.GetComponent<Image>();
        img.color = bg;
        img.raycastTarget = true;

        Text text = CreateMenuText(go.transform, "Label", label, 13, TextAnchor.MiddleCenter);
        SetRect(text.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
            new Vector2(0.5f, 0.5f));

        Button button = go.GetComponent<Button>();
        button.targetGraphic = img;
        button.onClick.AddListener(action);
        return button;
    }
}
