# LLGame / MapleStory 「能走动的横版地图」

这是进图之后的那套地图：**Back（背景）/ Tile（地表）/ Obj（装饰物）/ Foothold（可站立线）/
Portal（传送门）/ ladderRope（梯子绳子）/ life（NPC、怪物）**。
不是 `WorldMapPreview.unity` 那个 2D 世界地图 UI。

- 渲染：**SpriteRenderer**（世界坐标，100 像素 = 1 单位），镜头是真正的正交相机
- 角色：复用现有纸娃娃（uGUI Image），放在一个 1:100 的**世界空间 Canvas** 里，和 SpriteRenderer 用 sortingOrder 混排
- 单位：地图像素 = WZ 原坐标，Unity 世界坐标 = `(x/100, -y/100)`

## 进游戏就进射手村（默认行为）

`GameClient` 已经接好：**登录/创角成功 → 直接进 `entryMapId`（默认 100000000 射手村）**，
角色用当前账号的纸娃娃外观，出生点是地图数据里 `pt=0` 的传送门。

| Inspector 字段（GameClient） | 说明 |
|---|---|
| `enterMapOnLogin` | 登录后直接进地图；取消勾选就退回「登录后先显示桌宠」 |
| `entryMapId` | 进哪张图，默认 `100000000` 射手村 |
| `entryMapZoom` | 进图时的缩放，默认 1 |
| `mapWindowWidth / mapWindowHeight` | 地图模式窗口尺寸，默认 960×600（仅 Windows 独立包会真的改窗口） |

从地图点「回桌宠」回桌宠后，右键菜单里有「进入游戏」可以再进地图，不用重新登录。
代码：`Assets/Script/GameClient.Map.cs`（partial，只动这一处即可关掉整条链路）。

## 操作

| 键 | 作用 |
|---|---|
| `←/A` `→/D` | 左右走 |
| `↑/W` | 站传送门上 → **换图**；在梯子/绳子下 → **攀爬**；站在 NPC 旁边 → **对话** |
| `↓/S` | 爬的时候往下 |
| `空格 / Alt` | 跳（爬的时候是跳下来） |
| `Ctrl / Z` | **普攻**（用当前武器的真实攻击动作，打身前 95px 的怪物） |
| `1~6` | **技能**（按角色职业出技能栏，底下那行会写出每个键对应什么技能） |
| `I` | **背包 / 装备**：左边是身上装备，右边是背包，点背包里的装备直接换 |
| `Q / E` | 缩小 / 放大 |
| `R` | 回出生点 |

站到可用传送门上，屏幕下方会出现「按 ↑ 进入 xxx」。

## 战斗（基础版）

- 攻击动作按武器挑：单手剑/短刀/杖/拳套 `swingO1`、双手剑 `swingT1`、矛/长枪 `swingP1`、弓/火枪 `shoot1`、弩 `shoot2`、指虎 `swingT2`（`SkillActions.DefaultAttackAction`）
- 出招 35% 的时候判定命中：身前 95px、上下 70px 的怪物挨打
- **伤害走原版公式**（`MapleDamage`）：`(主属性×4 + 副属性) × 武器攻击力 / 100 × 技能倍率 × 熟练度(85%~100%)`
  - 战士/海盗/新手：力量 + 敏捷　法师：智力 + 运气　弓手：敏捷 + 力量　飞侠：运气 + 敏捷
  - **武器攻击力用身上武器的 incPAD**（`ItemStats.json`）；防具的力量/敏捷/智力/运气加成也计入
- 怪物血量用 WZ 的 `info/maxHP`，挨打播 `hit1` + 闪白 + 小幅击退，血量归零播 `die1` → 消失 → **4 秒后原位复活**
- 伤害数字飘在怪物头上（红字 = 这一下打死）

### 掉落 / 经验 / 升级

- 打死怪：**掉金币**（按怪物等级估：`等级×2.2 + 随机`），金币会抛一下落地，**走近 34px 自动捡**，飘「+N 金币」。
- **掉道具**：35% 概率掉杂项道具，**6% 概率掉装备**（可换装）。都走近 38px 自动捡，飘「拾取 / 装备：xxx」。
- **掉落表是真实数据**：`Reward.wz` 没在这次的导出里，所以 `export_drop.py` 用 **WZ 里的名字匹配**还原——
  用怪物名去匹配杂项道具名（最长公共子串 / 包含关系），结果写进 `Resources/MSC/DropTable.json`：

  | 怪物 | 掉落 |
  |---|---|
  | 蜗牛 / 蓝蜗牛 / 红蜗牛 | 蓝色蜗牛壳 / 红色蜗牛壳 |
  | 蘑菇仔 / 花蘑菇 / 绿蘑菇 / 蓝蘑菇 | 花蘑菇盖 / 绿蘑菇盖 / 蓝蘑菇盖 |
  | 木妖 | 木块 |
  | 绿水灵 | 绿水灵珠 |
  | 猪猪 / 漂漂猪 | 猪头 |
  | 铁甲猪 | 铁甲猪蹄 |

  12/12 只怪都匹配上了（这是真名匹配，不是随机）。等拿到 `Reward.wz` 直接换表即可。
- **装备掉落**只会掉「有纸娃娃素材」的装备（`actions.json` 里有的那批），不会掉出隐形装备。
- **经验**：怪物 `info/exp`（已导出到 Mob JSON），击杀立刻结算；底部飘「+N EXP」。
- **升级**：经验表用原版 1~30 级经典数值，30 级以后按 ×1.12 递增近似；升级给 `最大HP+5 / 最大MP+3 / AP+5`，满血满蓝，AP 自动加到本职业主属性，HUD 飘「升级！Lv.X」。
- HP/MP/金币/道具数/等级显示在 HUD 第一行；MP 每 2 秒回 1 点。

### 装备数值

- `export_item.py` 从 `Json/Character/<槽>/<id>.wzjson` 导出 **2444 件装备**的 `incPAD/incMAD/incPDD/incSTR/incDEX/incINT/incLUK/reqLevel/attackSpeed` 到 `Resources/MSC/ItemStats.json`。
- **武器攻击力不再按等级估**：直接用身上武器的 `incPAD`（魔法武器用 `incMAD`），找不到才退回 `15 + 2×等级`。
- 防具的力量/敏捷/智力/运气加成会累加进伤害公式（`PlayerStats.Effective*`）。
- 默认角色（男）：剑 `1302000` incPAD 17、上衣 `1040002`、裤子 `1060002`、鞋 `1072001`。
- **背包 / 换装（I 键）**：左边列身上 11 个槽位和它们的数值，右边列背包装备（带图标），点一下直接换；
  换装会重算属性、重画纸娃娃、刷新武器攻击动作，旧装备自动回背包。
- 道具图标：`export_item_icon.py` 从 `SpriteSheet/CN/Item/Etc` 和 `Character/<槽>` 的 `info/icon` 裁出来，
  `Resources/MSC/ItemIcon/<id>.png`（2373 张，1.6 MB）。

### 全部装备素材（可换装范围）

- `export_all_items.py` 把**所有装备**的纸娃娃数据导出来：**4478 件**（帽子 928 / 衣服 461 / 套服 594 /
  裤子 406 / 鞋 499 / 手套 269 / 盾 51 / 披风 234 / 饰品 220 / 武器 816）。
- 数据按件拆到 `Resources/MSC/Character/item/<id>.json`（55.3 MB），**运行时按需加载**
  （`CharacterActionBook.Get` 第一次查某件装备时才读，之后走内存字典），不会把 55MB 一次性读进来。
- 图集复制到 `Resources/MSC/Character/<槽>/<id8>.png`（4446 张，73.4 MB）；`Resources/MSC` 合计约 262 MB。
- 每件只存**真实存在的动作帧**，缺帧由渲染器回退：`该帧 → 该动作第 0 帧 → stand1 → walk1 → 旧 stand 数据`。
  少数装备（部分现金武器/鞋）连 stand1 都没有，会被 `ItemCatalog.HasArt` 挡在掉落/换装之外，不会出现隐形装备。
- 想缩小体积：`python export_all_items.py --folders Weapon,Coat` 只导某几个槽位。
- 实际可用的换装池：**4078 件**（4478 件里有 400 件在这次的 WZ 版本里连 `stand1`/`walk1` 帧都没有，被 `HasArt` 排除；没有一件是缺图集的）。

### 进度回写服务器

- 新增协议 `C2S_SAVE_CHAR = 120 / S2C_SAVE_CHAR_RESP = 220`，body 12 段：
  `level|exp|hp|maxHp|mp|maxMp|str|dex|int|luk|ap|job`
- 客户端每 5 秒检查一次（只在等级/经验变化时发），**回桌宠时再强制发一次**。
- 服务端校验范围（和 `decode_character` 同一套上限）、**拒绝等级倒退**，写进 `profiles.txt` 里该账号的 `character` 字段 ——
  下次登录 `C2S_CHAR_QUERY` 拿到的就是新等级。
- **金币和背包仍然只在本地**（服务端的 Profile 只有 `coins`（钓鱼币）和鱼的实例，没有通用道具背包）。

### MP / 冷却

- 技能消耗和冷却用 Skill.wz 的真实数值（`export_skill_index.py` 导出 `mpCon / damage / cooltimeMs`）：
  蓝不够会飘「MP 不足」，冷却中会飘「冷却 X.Xs」，技能栏底部也会显示每个技能的 MP 消耗和剩余冷却。
- 魔法技能用 `mad`（魔法伤害%）而不是 `damage`，导出时已经做了兼容。

## 技能（1~6）

- 技能栏按角色**职业**出：`Resources/MSC/SkillIndex.json`（`export_skill_index.py` 生成）里有 `id / job / name / fx`，
  取本职业 → 父职业（111→110→100→0）依次补满 6 个；`fx = 0` 的（只有图标、没有特效帧）直接跳过，保证按了看得见东西。
- 按键释放：`SkillActions.ActionsForSkill(skillId)` 取该技能的 action，没有就退回武器普攻动作；
  特效由 `SkillEffectPlayer` 播（和纸娃娃共用那张 1:100 世界空间 Canvas，所以 **WZ origin / 手部锚点直接对得上**）。
- 特效选择沿用展示器那套规则：多套施法特效按 0/1 交替配对，多组命中取第 0 组；`level = 0` 取最高等级特效。
- 命中：动作 35% 时结算，范围 **170×110px**，伤害 25~40 随机；有弹道/命中特效的技能会把命中帧对齐到最近那只怪身上。
- 新手（job 0）能放的是基础技能（蜗牛投掷术、恢复、疾走、跳跃…），它们原版没有专属 action，所以播的是武器攻击动作 + 技能特效。

技能特效资源来自 `Resources/MSC/SkillEffect/<id>.json`（672 个技能 / 120 张图集，之前展示器那轮导出的）。

## 角色行走（原版物理）

实现思路来自原版 MapleStory 的移动手感（LLGame 是 IL2CPP，符号全哈希、Ghidra 函数按地址命名，
存量导出里**读不到它的移动代码**，只有 DummyDll 的字符串常量和字段偏移，所以按原版参数还原）：

| 参数 | 值 | 说明 |
|---|---|---|
| 走速 | **125 px/s @100%** | 走路 4 帧 × 120ms = 0.48s 一循环，位移 60px，正好对上脚步 |
| 起跳初速 | **555 px/s** | 跳高 77px，滞空 0.56s |
| 重力 | **2000 px/s²** | |
| 最大下落 | **670 px/s** | |
| 跳跃距离 | 约 69px @100% 速度 | |

- `speed` / `jump` 是角色属性（百分比，默认 100），`PlayerWalker.WalkSpeed / JumpSpeed` 由此换算；
  跳跃用 `sqrt(jump%)` 缩放初速（和原版一致量级）。
- **装备加成**：`ItemStats` 里的 `incSpeed` / `incJump`（`ItemCatalog` 的 `spd` / `jmp`）已经接进 `PlayerStats.Speed / JumpPower`：
  鞋子/披风/帽子/饰品上带「速+」「跳+」的，换上立刻生效（HUD 第一行能看到 `速度 112% 跳跃 103%`）。
  当前导出的 2373 件里 **118 件带速度、44 件带跳跃**（最高 +30 速 / +50 跳）。
- **技能加速 buff**：`SkillIndex.json` 新增 `speed / jump / time`（从 `Skill.wz` 的 `level/n/speed|jump|time` 读），
  释放时由 `PlayerStats.ApplyBuff` 挂上，不叠加、取更强的一次、到期自动失效（HUD 显示「加速 Ns」）。
  18 个技能带这类数值，例如 **轻功**（4101003/4201003）+40% 速 / +20% 跳 / 200s、**疾风步** +20% 速 / 12s、**超人变形** +40%/+20%/120s。
  `time = 0` 的是被动技能（如 3110000 疾风步），不挂临时 buff。
- **等级限制**：换装会检查 `reqLevel`，等级不够会在头顶飘「需要等级 N」。
- **动画倍速**：`MapleCharacterAnimator.playRate` 跟着 `speed%` 变，speed>100% 时走路动画同步加快，脚不打滑。
- **下跳**：站在 foothold 上按 `↓ + 跳` → 穿过当前平台下落（0.22s 内不吃 foothold），原版下平台就是这么做。
- **foothold 不是横向碰撞体**：每帧先自由移动 `x`，再重新找「脚底下最近的一条线」（`FindGroundAt`，±40px），
  所以不会因为 next / prev 链条断裂被卡在平台侧面；脚下没线就往下掉。原版 2D 就是靠"站线"而不是物理碰撞。
- 走上坡/下坡沿 foothold 插值；脚下找不到线（或落差 >40px）就自然下落；小台阶（≤40px）直接吸附，不做瞬移/抖动。
- **地图边界夹取**：`ClampToMapX` 把 `x` 夹在 `bounds.left+6 ~ bounds.right-6`（原版 VR 边界），
  走到最左/最右会贴住边界，不会走出地图；空中也同样夹取，所以不会被击退/跳飞出图。
- **下跳只穿起跳时脚下那一块平台**（记 segment id），不是"0.22 秒内不吃 foothold"——
  否则薄平台（70px 间距）会被一口气穿两层掉下去。
- **坐标约定（踩过两次坑）**：`position` 是 WZ 坐标（y 向下），`FootholdMap.YAt()` 返回 Unity 坐标（y 向上），
  所有 `position.y = YAt(...)` 必须写成 `position.y = -YAt(...)`，下台阶判断也是「WZ 的 y 变大」。

### 离线验收

```bat
cd client/LLClient/Assets/Editor
python accept_player_walk.py                 # 默认 4 张图
python accept_player_walk.py 104040000
```

它把 `PlayerWalker` / `FootholdMap` 的逻辑 1:1 搬到 Python，跑 7 个场景：
站着不动 3s / 向右走 3s / 向左走 2s / 原地跳 / 下跳穿平台 / 长跑 60s / 走到左右边界被夹住，
任何一项不符合预期都会标 FAIL（当前 4 张图 28 项全过）。

## NPC 对话

- 走近 NPC（60px 内）底部提示「按 ↑ 和 XX 对话」，按 ↑ 弹出对话框：黄色名字 + 白色台词，`↑/空格/回车` 下一句，`Esc` 关掉。
- 台词和名字来自 `Resources/MSC/NpcString.json`（`export_npc_string.py` 从 `String.wz/CN/Npc.json` 导出）。
- 注意 String 表的键是**去掉前导零**的数字（`0020000` → `20000`），导出时按 `int(id)` 归一化，输出仍用 life 里的 7 位 id 作键，运行时不用再转换。
- 覆盖面：已有 13 张图里 92 个 NPC，**73 个有名字 / 62 个有台词**；没台词的会显示「（……）」。
- 对话期间锁住移动/攻击/技能（`PlayerWalker.SetInputBlocked`），关掉对话就恢复。

## 单独看地图

1. Unity 菜单 **LLGame → Map → Build Gameplay Scene**（生成 `Assets/Scenes/GameMap.unity` 并加进 Build Settings）
2. 打开该场景，按 **Play**

也可以任意空场景里建一个 GameObject，挂 `GameMapBootstrap`，填 `mapId` 直接 Play。

## 数据怎么来

原版数据在：

- 地图布局：`Json/Map/Map/Map*/<mapId>.wzjson`
- 地图图集：`SpriteSheet/CN/Map/{Back,Tile,Obj}/<set>.asset` + `<set>_<page>.png`
- NPC 图集：`SpriteSheet/CN/Npc/<id>.asset` + `<id>_<page>.png`
- 怪物图集：`SpriteSheet/CN/Mob/<id>.asset` + `<id>_<page>.png`

导出命令（`Assets/Editor/`）：

```bat
:: 1. 地图（Back/Tile/Obj/foothold/portal/ladder/life 全部一起导）
python export_map.py --map 100000000 --map 101000000 --map 104000000

:: 2. 地图里用到的 NPC（也可以 --npc 指定）
python export_npc.py --from-map 100000000 --from-map 104000000

:: 3. 地图里用到的怪物
python export_mob.py --mob 0100100 0100101
```

Unity 菜单 **LLGame → Map → Export Map JSON** 等价于跑第 1 条。

输出：

- `Assets/Resources/MSC/Map/<mapId>.json` — 布局（WZ 原坐标，y 向下）
- `Assets/Resources/MSC/Map/<mapId>/<n>.png` — **只裁本图用到的帧并去重**（整页图集几十 MB，不能整页拷）
- `Assets/Resources/MSC/Npc/<id>.json` + `<id>_<page>.png` — NPC 帧（整页拷，NPC 图集本身很小）
- `Assets/Resources/MSC/Mob/<id>.json` + `<id>_<page>.png` — 怪物帧

当前已导出（13 张图，射手村的传送门闭环都能走通）：

| 地图 | 内容 |
|---|---|
| 0 | 彩虹岛 · 蘑菇村西入口（新手图，NPC 2，传送门 13） |
| 100000000 | 射手村（NPC 26，传送门 34） |
| 100000001 / 100000002 / 100000100 / 100000200 / 100010000 / 106010000 | 射手村周边 |
| 101000000 | 魔法密林（37 个梯子绳子） |
| 104000000 / 104030000 / 104040000 / 104040001 | 彩虹岛一带 |
| 104040000 / 100010000 / 106010000 / 104030000 / 104040001 | 带怪物（可看巡逻） |

没导出的目标图按下 ↑ 不会传送，只在 Console 打一条「找不到地图数据」。要补就再跑 `export_map.py --map <id>`。

## 各节点的解析方式

| 节点 | 解析 |
|---|---|
| `back/<i>` | `bS`=图集名、`no`=帧号 → `back/<no>`；`ani`≠0 时用 `ani/<no>/<f>` |
| `<layer>/tile/<i>` | 图集名来自 **`<layer>/info/tS`**（不是 tile 自己的 `u`），帧键 `u/no` |
| `<layer>/obj/<i>` | `oS`=图集名，帧键 `l0/l1/l2/f` |
| `foothold/<layer>/<group>/<seg>` | `x1,y1,x2,y2,prev,next`；竖线（x1==x2）是台阶立面 / 平台侧墙 |
| `portal/<i>` | `pn` 名字、`pt` 类型、`tm` 目标图、`tn` 目标门名。`tm = 999999999` 是原版的「无目标」占位，不给用 |
| `ladderRope/<i>` | `x, y1(上), y2(下), l`（1 梯子 / 0 绳子）、`uf` |
| `life/<i>` | `type`（`n` NPC / `m` 怪物）、`id`、`x,y`、`f` 朝向、`fh` 绑定 foothold、`rx0..rx1` 巡逻范围 |

> **朝向坑**：怪物 / NPC 的 WZ 原图和纸娃娃一样是**朝左画的**。
> `life/f` 是「是否镜像」：`0` = 原图朝左，`1` = 镜像朝右；
> `MapActor.SetFacing(right)` 里因此是 `scale.x = -1` 表示朝右。
> 巡逻时每帧按 `movingRight` 重设朝向，否则出生朝左的怪会「倒着走」。

### 坐标约定（和 AGENTS.md 第九节一致）

| 数据 | 含义 |
|---|---|
| asset 记录 | `[pageBits, x, y, w, h, px, py]` |
| `x / y` | Unity 纹理坐标，**左下原点**，`Rect(x, y, w, h)` 直接用，不翻转 |
| `px / py` | WZ origin 归一化：`px = originX / w`，`py = 1 - originY / h`，直接当 Sprite pivot |
| 地图里的 `x / y` | **origin 落在哪个地图坐标**，所以 `pivot = (px, py)` + 世界坐标 `(x/100, -y/100)` 就是原版摆放 |
| `tile` 的 `x / y` | 图块**左上角**（tileset 的 py ≈ 1） |
| foothold/ladder/life 的 `y` | WZ 向下；内部统一 `unityY = -y` |

## 绘制顺序（sortingOrder）

按原版「layer 决定前后」的深度关系，压进 Unity 的 16 位 sortingOrder
（**必须在 -32768~32767 之间**，超过会回绕，表现就是一堆东西消失或被乱盖）：

```
back(front=0)   -2000 + i*10
obj(L)           L*4000 + z*2                (0 ~ 400)
tile(L)          L*4000 + 1000 - zM*2        (760 ~ 1000)
怪物 / 角色 / NPC  L*4000 + 2000 - group       (1800 ~ 2000；怪物 -1，NPC +3)
drop             L*4000 + 2000 - group + 7
back(front=1)    30500 + i*10
伤害数字          31500
```

- 同一 layer 内是 **obj → tile → 角色**：角色踩在自己这层地面上，
  会站在**同层**的房子/草前面；下一层的 obj/tile 才会盖住角色。这和原版
  `obj(2000+L*30000+z) < tile(19990+L*30000-zM*10) < actor(29992+L*30000-group*10)`
  的相对顺序一致。
- 所以角色在 layer 1 的地面时，layer 0/1 的草和灌木都在人后面，
  只有 layer 2/3 的前景草/树才盖住角色。
- `tile.zM` 是负权：同一 layer 里 zM 越大越靠后。
- 同 `(layer, zM)` 的地表块按 WZ 原始顺序排（下标稳定排序）。
- `back.type`：`0` 单张 / `1` 横向平铺 / `2` 纵向平铺 / `3` 双向平铺 / `4+` 横向平铺。
- `back.rx / ry` 是视差百分比（负数 = 更远，移动更慢），每帧按镜头位置重算。
- foothold 的 `layer` 已写进地图 JSON（`export_map.py` 里从 `foothold/<layer>/<group>/<seg>` 读取）。
- 原版 tile 深度还有 `canvas.z`，导出数据里没有，暂时按 0 处理（只影响同层 tile 的微调）。
- **镜头边界**优先用 WZ 的 `info/VRLeft/VRRight/VRTop/VRBottom`；没有 VR 的图用
  geometry 包围盒再按原版 fallback 外扩（左右 20、上 60、下 100）。否则镜头会被地形夹太低，
  天空和背景大树会被裁掉（地图 0 的 VRTop 是 -480，地形 top 只有 50）。
- **角色左右夹取**用所有 foothold 的左右极值，不用镜头边界（镜头外扩会让角色多走 20px 再掉下去）。

## 传送点特效

- 原版普通传送门（`portal/pt = 2`）在地面播放 `MapHelper/portal/game/pv`：
  **8 帧竖直光柱**（底部锚定，pivot py≈0.03~0.05），循环播放；出生点 `pt=0`、脚本门 `pt=9`、隐藏门 `h=1` 不画。
- `ph/default/portalStart|Continue|Exit` 是**门**的贴图（77×120），`psh/1..4` 是其他类型的门/形状，
  不是普通传送门的光柱，别混用。
- 导出：`python export_portal.py`（从 LLGame 的 SpriteSet bundle 取 8 帧到 `Resources/MSC/Portal/`）。
- 排序：`ActorOrderAt(portal, -100)`，压在同层地面之上、角色之下，人踩在传送点上时脚在光圈前面。

## 代码结构

| 文件 | 作用 |
|---|---|
| `Assets/Editor/export_map.py` | 地图导出（WZJS 读取 + 图集裁帧 + JSON） |
| `Assets/Editor/export_portal.py` | 传送点特效导出（MapHelper/portal/game/pv，8 帧） |
| `Assets/Editor/export_npc.py` | NPC 帧导出 |
| `Assets/Editor/export_mob.py` | 怪物帧导出（含 maxHP/level） |
| `Assets/Editor/export_item.py` | 装备/道具数值（incPAD、属性加成、杂项道具价格） |
| `Assets/Editor/export_all_items.py` | **全部装备的纸娃娃数据**（按件写 `Character/item/<id>.json`，运行时懒加载） |
| `Assets/Editor/export_item_icon.py` | 道具/装备图标（2373 张） |
| `Assets/Editor/export_drop.py` | 掉落表（按 WZ 名字匹配） |
| `Assets/Editor/export_skill_index.py` | 技能索引（职业 + 特效 + MP/伤害/冷却） |
| `Assets/Editor/export_npc_string.py` | NPC 名字 / 台词 |
| `Assets/Editor/MapTextureImporter.cs` | 地图贴图导入规则（点采样、无压缩、不缩放、无 mipmap） |
| `Assets/Editor/GameMapSceneBuilder.cs` | 生成场景 / 触发导出的菜单 |
| `Assets/Script/MSC/MapData.cs` | 地图 JSON 模型 + 精灵缓存 |
| `Assets/Script/MSC/GameMapView.cs` | SpriteRenderer 铺图 + 视差 + 传送门/梯子查询 + 生成 life / 传送点特效 |
| `Assets/Script/MSC/PortalEffect.cs` | 传送点特效（MapHelper/portal/game/pv，8 帧循环） |
| `Assets/Script/MSC/FootholdMap.cs` | foothold 碰撞（落地 / 沿线走 / 竖线当墙 / 附近找线） |
| `Assets/Script/MSC/PlayerWalker.cs` | 走 / 跳 / 下台阶 / 爬梯绳 / 踩传送门 |
| `Assets/Script/MSC/MapCameraFollow.cs` | 正交相机跟随 + 地图边界夹取 |
| `Assets/Script/MSC/ActorSheets.cs` | NPC / 怪物图集加载与精灵缓存 |
| `Assets/Script/MSC/MapActor.cs` | NPC / 怪物播放、巡逻、受击、死亡复活 |
| `Assets/Script/MSC/PlayerCombat.cs` | 普攻：动作、命中判定、伤害 |
| `Assets/Script/MSC/PlayerSkills.cs` | 技能：1~6 释放、MP/冷却、动作 + 特效 + 命中 |
| `Assets/Script/MSC/PlayerStats.cs` | 等级 / 经验 / HP/MP / 属性 / AP / 金币 |
| `Assets/Script/MSC/MapleDamage.cs` | 伤害公式 |
| `Assets/Script/MSC/ItemCatalog.cs` | 装备/道具数值表 + 掉落表 |
| `Assets/Script/MSC/MapBagUI.cs` | 背包 / 装备面板（I） |
| `Assets/Script/MSC/MesosDrop.cs` | 掉金币 + 自动拾取 |
| `Assets/Script/MSC/ItemDrop.cs` | 掉道具 + 自动拾取 |
| `Assets/Script/MSC/MapSkillBook.cs` | 技能索引：按职业 111→110→100→0 补技能栏 |
| `Assets/Script/MSC/MapDamagePopup.cs` | 伤害数字（世界空间 Canvas） |
| `Assets/Script/MSC/NpcTalkBook.cs` | NPC 名字 / 台词表 |
| `Assets/Script/MSC/GameMapBootstrap.cs` | 入口：世界 / 角色世界空间 Canvas / HUD / 换图 |
| `Assets/Script/GameClient.Map.cs` | 登录后进地图、回桌宠、右键菜单「进入游戏」 |

## 已知简化

1. **换装只支持有素材的装备**：4478 件已全部导出，但少数装备在这个 WZ 版本里没有 stand1 帧（部分现金武器/鞋），会被 `HasArt` 拦住；纸娃娃的部位顺序仍按约定表。
2. **掉落表是名字匹配还原的**：`Reward.wz` 没导出，`export_drop.py` 用怪物名 ↔ 道具名匹配；拿到真表直接替换 `DropTable.json`。
3. **金币/背包不回写服务器**：服务端 Profile 只有钓鱼币和鱼的实例，没有通用背包字段。
4. **NPC 只有台词**：没有商店 / 任务 / 传送，`talk` 里全部台词按顺序播。
5. 经验表 1~30 级是原版经典数值，30 级以后是按 ×1.12 递增的近似值。
6. 传送门只认 `tm`（目标是另一张图的那种）；`pt=2` 的脚本传送门（如进副本、转职）忽略。
7. 梯子/绳子：只在 `↑` 触发、到顶/到底自动下车；没有原版的「在绳子上左右晃」。
8. 一部分 NPC（当前 90 个里的 20 个）在这次的 WZ 版本里没有图集，会被静默跳过（Console 有 skip 记录）。
9. 台阶只做「走下去自然下落」，没有下坡平滑。
10. `seat`、`reactor`、`ToolTip` 没做。
11. 换图时旧地图的 Sprite 会释放，但贴图本身由 `Resources` 常驻；连续换很多图内存会涨（Unity 不主动卸载 Resources）。

## 下一步可以做的

- 导出更多装备的纸娃娃素材（现在只有 43 件能穿），换装才有意思
- 真掉落表：补 `Reward.wz` 导出，替换 `DropTable.json`
- 背包通用字段进服务端 Profile（现在只存等级/经验/属性）
- 怪物反击 / HP 条 / 死亡惩罚
- 把 `Resources` 换成 Addressables/AssetBundle，换图时真正卸载
