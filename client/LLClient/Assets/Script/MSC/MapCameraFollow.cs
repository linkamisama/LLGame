using UnityEngine;

/// <summary>
/// 镜头跟随（SpriteRenderer 版）：直接移动正交相机，并在地图数据范围里夹住，
/// 同时把镜头位置告诉 GameMapView 去更新视差背景。
/// 单位：内部用 WZ 地图像素（y 向下），写相机时换算成世界坐标（/100, y 取反）。
/// </summary>
public class MapCameraFollow : MonoBehaviour
{
    public GameMapView view;
    public PlayerWalker target;
    public Camera cam;

    /// <summary>角色脚底往上抬多少像素再当镜头中心（原版镜头略高于脚底）。</summary>
    public float HeightOffset = 70f;
    public float Smoothing = 10f;

    /// <summary>视口尺寸（屏幕像素 / Canvas 单位 = 地图像素）。由 Bootstrap 每帧刷新。</summary>
    public Vector2 ViewportSize = new Vector2(960f, 540f);

    public bool PetFocus { get; set; }

    private Vector2 current;
    private bool initialised;

    private void LateUpdate()
    {
        if (view == null || target == null || view.Map == null || cam == null) return;

        if (PetFocus)
        {
            // 椭圆相对于脚底固定，不受地图边界、普通镜头缓动和地图缩放影响。
            var center = target.Position - new Vector2(0f, 34f);
            view.SetCamera(center.x, center.y);
            cam.transform.position = new Vector3(center.x / GameMapView.PixelsPerUnit,
                -center.y / GameMapView.PixelsPerUnit, -10f);
            cam.orthographicSize = Mathf.Max(1, Screen.height) /
                (2f * Mathf.Max(0.01f, MapPetWindow.PixelScale) * GameMapView.PixelsPerUnit);
            return;
        }

        float zoom = Mathf.Max(0.01f, view.Zoom);
        float halfW = ViewportSize.x * 0.5f / zoom;
        float halfH = ViewportSize.y * 0.5f / zoom;

        var bounds = view.Map.Data.bounds;
        float wantX = target.Position.x;
        float wantY = target.Position.y - HeightOffset;

        float minX = bounds.left + halfW;
        float maxX = bounds.right - halfW;
        wantX = minX > maxX ? (bounds.left + bounds.right) * 0.5f : Mathf.Clamp(wantX, minX, maxX);

        float minY = bounds.top + halfH;
        float maxY = bounds.bottom - halfH;
        wantY = minY > maxY ? (bounds.top + bounds.bottom) * 0.5f : Mathf.Clamp(wantY, minY, maxY);

        var want = new Vector2(wantX, wantY);
        if (!initialised)
        {
            current = want;
            initialised = true;
        }
        else
        {
            float t = 1f - Mathf.Exp(-Smoothing * Time.deltaTime);
            current = Vector2.Lerp(current, want, t);
        }

        view.SetCamera(current.x, current.y);
        cam.transform.position = new Vector3(current.x / GameMapView.PixelsPerUnit,
            -current.y / GameMapView.PixelsPerUnit, -10f);
        cam.orthographicSize = halfH / GameMapView.PixelsPerUnit;
    }

    /// <summary>换图/复位时直接对齐，不做插值。</summary>
    public void Snap()
    {
        initialised = false;
    }
}
