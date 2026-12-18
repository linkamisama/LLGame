# LLGame / MapleStory 2D 世界地图预览

## 打开场景

打开：

`Assets/Scenes/WorldMapPreview.unity`

按 Play 后显示 2D 世界地图。

- 图片资源：`Assets/Resources/WorldMap/*.png`
- UI 运行时构建：`Assets/Script/MSC/WorldMapBootstrap.cs`
- 地图切换/缩放：`Assets/Script/MSC/WorldMapViewer.cs`
- 左右方向键 / A、D 或底部按钮切换地图
- 滚轮缩放，鼠标拖拽平移

## 资源来源

来自 LLGame 导出目录：

`D:\LLClient\LLGame\Extracted\Assets\WzAssets\SpriteSheet\CN\Map\WorldMap`

包含：

- `WorldMap000_0.png` 彩虹岛
- `WorldMap010/011/012` 金银岛等
- `WorldMap020/021` 等大陆
- `WorldMap_0.png` 总图

## 说明

这次是 **2D 世界地图 UI**，不是 3D 地形。

如果你要的是进入地图后的 **横版游戏场景**（MapleStory 的 Back / Tile / Obj / Foothold），那是另一套 `WzAssets/Json/Map/Map/Map*/...` 数据，需要继续按地图数据铺 2D Sprite。
