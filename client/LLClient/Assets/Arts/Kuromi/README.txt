库洛米（Kuromi）2D 游戏素材 / Unity 导入说明
================================================

本目录由 WorkBuddy 自动生成，按用途分类，全部 PNG 为真透明 RGBA。


【目录结构】

Sprites/              静态透明立绘（推荐直接当角色贴图用）
  kuromi_idle.png       待机（贴纸风）
  kuromi_typing.png     电脑前打字
  kuromi_fishing.png    钓鱼

Sequences/            高分辨率序列帧（逐帧 PNG，Unity 里用 Grid 切片）
  Idle_8f/              待机呼吸 8 帧
  Typing_8f/            打字呼吸 8 帧
  Fishing_8f/           钓鱼呼吸 8 帧
  TypingAction_16f/     打字动作加强版 16 帧
  TypingMouseLoop_24f/  打字+鼠标移动循环 24 帧（鼠标全程固定，推荐）
  TypingVideo_24f/      图生视频抽帧版 24 帧（早期版本）

SpriteSheets/         已打包好的精灵表（idle / typing / fishing，附预览图）

PixelArt/             Codixel 像素风动画（128~160px，适合像素游戏）
  Base/                像素底图 + 正/侧/背/闭眼四种视图
  Frames/              逐帧：IdleBlink_10f（呼吸+眨眼，推荐）、
                       Turn_12f（真转身）、Jump_8f、SideWalk_8f、
                       Wave_8f（挥手效果弱，仅作参考）
  Sheets/              已打包像素精灵表
  Previews/            像素动画 GIF 预览

References/           三视图、侧视图、背视图、闭眼图等 AI/透明参考素材

Previews/             所有动画 GIF（仅用于肉眼检查，Unity 不支持直接播放 GIF）

Tools/                生成脚本与原始说明文档（可复现/再生成）


【Unity 导入设置】

1. 选中所有 PNG → Inspector：
   - Texture Type: Sprite (2D and UI)
   - Alpha Is Transparency: 勾选（本目录 PNG 已是真透明，不勾也不会有白边）
   - Filter Mode: 高分辨率图用 Bilinear；PixelArt/ 下必须设为 Point
   - Compression: None（像素图必须 None，否则颜色发糊）
   - Pixels Per Unit: 按项目比例统一设置

2. 序列帧动画：
   - 把某一帧文件夹里的 PNG 拖入 Scene，或做成 Sprite Atlas
   - Animation Clip → Samples 建议 12（打字/鼠标建议 12~16）
   - 勾选 Loop Time
   - 呼吸/眨眼循环：IdleBlink_10f 用 8 fps；转身 12 帧用 12 fps

3. GIF 不能作为贴图动画使用，只用来预览；真正进游戏的是 PNG 序列帧。


【选用建议】

- 通用角色立绘 / UI 头像：Sprites/kuromi_idle.png
- 场景动画（贴纸风）：Sequences/TypingMouseLoop_24f + Idle_8f + Fishing_8f
- 像素风游戏：PixelArt/Frames/IdleBlink_10f、Turn_12f、Jump_8f
- 不建议交付：Wave_8f（Q 版手臂与身体连体，挥手几乎看不出）、SideWalk_8f（短脚迈步差异仅 1~2px，只能当“移动中”）


【注意】

库洛米是 Sanrio（三丽鸥）版权角色。本素材仅供个人学习与原型开发使用；
若要公开发布或商业使用，请先取得版权方授权，或将角色改为原创设计。
