using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>直接裁切地图相机成片，透明区和 Windows 的鼠标穿透共用同一个椭圆。</summary>
[RequireComponent(typeof(Camera))]
public sealed class MapPetWindow : MonoBehaviour
{
    private Material mask;
    public static float PixelScale => Mathf.Min(0.8f, Mathf.Min(Screen.width / 122f, Screen.height / 134f));
    private static Vector2 Radii => new Vector2(58f, 64f) * PixelScale;

    public static bool Contains(Vector2 point)
    {
        Vector2 d = point - new Vector2(Screen.width, Screen.height) * 0.5f;
        Vector2 r = Radii;
        if (r.x <= 0 || r.y <= 0) return false;
        return (d.x * d.x) / (r.x * r.x) + (d.y * d.y) / (r.y * r.y) <= 1f;
    }

    public bool Prepare()
    {
        if (mask != null) return true;
        var shader = Resources.Load<Shader>("MSC/MapPetOval");
        if (shader == null || !shader.isSupported) return false;
        mask = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        return true;
    }

    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        if (mask == null) { Graphics.Blit(source, destination); return; }
        Vector2 r = Radii;
        mask.SetVector("_RadiusUV", new Vector4(r.x / Mathf.Max(1, Screen.width),
            r.y / Mathf.Max(1, Screen.height), 0f, 0f));
        Graphics.Blit(source, destination, mask);
    }

    private void OnDestroy()
    {
        if (mask != null) Destroy(mask);
    }
}

/// <summary>独立于地图 HUD 的两项右键菜单，缩为桌宠时仍能操作。</summary>
internal sealed class MapModeMenu
{
    private readonly RectTransform menu;
    private readonly TransparentWindow window;
    private readonly Camera camera;
    private readonly System.Action<bool> select;
    private bool dragging;

    public MapModeMenu(Transform parent, Camera camera, Font font, System.Action<bool> select)
    {
        this.camera = camera;
        this.select = select;
        window = Object.FindObjectOfType<TransparentWindow>();
        var canvas = new GameObject("ModeMenuCanvas", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
        canvas.transform.SetParent(parent, false);
        var layer = canvas.GetComponent<Canvas>();
        layer.renderMode = RenderMode.ScreenSpaceOverlay;
        layer.sortingOrder = 130;
        menu = MapCashShop.Box(canvas.transform, "Modes", 0, 0, 118, 72, new Color32(24, 42, 63, 255));
        menu.anchorMin = menu.anchorMax = Vector2.zero;
        menu.pivot = Vector2.one * 0.5f;
        AddMode(font, false, "世界模式", 4);
        AddMode(font, true, "桌宠模式", 37);
        Close();
    }

    private void AddMode(Font font, bool pet, string title, int y)
    {
        var row = MapCashShop.Box(menu, title, 4, y, 110, 31, new Color32(62, 109, 151, 255));
        MapChat.Label(row, title, font, 0, 0, 110, 31, 16, Color.white);
        var button = row.gameObject.AddComponent<Button>();
        button.targetGraphic = row.GetComponent<Image>();
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() => { Close(); select(pet); });
    }

    public void Close()
    {
        menu.gameObject.SetActive(false);
        if (dragging && window != null) window.EndDrag();
        dragging = false;
    }

    public void Tick(bool pet, Vector3 feet)
    {
        if (!Application.isFocused) { Close(); return; }
        Vector2 mouse = Input.mousePosition;
        bool open = menu.gameObject.activeSelf;
        if (open && (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(0) &&
            !RectTransformUtility.RectangleContainsScreenPoint(menu, mouse)))
        {
            Close();
            return;
        }
        if (pet && !open && window != null)
        {
            if (Input.GetMouseButtonDown(0) && MapPetWindow.Contains(mouse))
            {
                dragging = true;
                window.BeginDrag();
            }
            if (dragging && Input.GetMouseButton(0)) window.DragToCursor();
            else if (dragging) Close();
        }
        if (!Input.GetMouseButtonDown(1)) return;
        if (open) { Close(); return; }
        if (pet)
        {
            if (!MapPetWindow.Contains(mouse)) return;
        }
        else
        {
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
            Vector2 center = camera.WorldToScreenPoint(feet + Vector3.up * 0.34f);
            float px = Screen.height / (2f * camera.orthographicSize * GameMapView.PixelsPerUnit);
            if (Mathf.Abs(mouse.x - center.x) > 38 * px || Mathf.Abs(mouse.y - center.y) > 44 * px) return;
        }
        float scale = pet ? Mathf.Min(1, MapPetWindow.PixelScale / 1.25f) : Mathf.Clamp(Screen.height / 720f, 1, 1.5f);
        menu.localScale = Vector3.one * scale;
        menu.anchoredPosition = pet ? new Vector2(Screen.width, Screen.height) * 0.5f :
            new Vector2(Mathf.Clamp(mouse.x + 60 * scale, 60 * scale, Screen.width - 60 * scale),
                        Mathf.Clamp(mouse.y - 37 * scale, 37 * scale, Screen.height - 37 * scale));
        menu.gameObject.SetActive(true);
    }
}
