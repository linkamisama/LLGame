using System.Collections.Generic;
using UnityEngine;

/// <summary>一条鱼的静态资料。id 与图片文件名、服务端 fish_catalog.h 一致。</summary>
public class FishInfo
{
    public int id;
    public string name;      // 中文名
    public string en;        // 英文名（原图鉴名）
    public int stars;        // 1-5 星，同时决定稀有度与售价
    public int depth;        // 出没深度（米）
    public string seasons;   // 出没季节

    public FishInfo(int id, string name, string en, int stars, int depth, string seasons)
    {
        this.id = id; this.name = name; this.en = en;
        this.stars = stars; this.depth = depth; this.seasons = seasons;
    }
}

/// <summary>
/// 鱼类图鉴静态表：150 条，取自《无尽冬日》钓鱼图鉴（1★30 / 2★30 / 3★25 / 4★25 / 5★40）。
/// 图片放在 Resources/FishUI/<id>.png，按需懒加载并缓存。
/// </summary>
public static class FishCatalog
{
    public static readonly FishInfo[] All = new FishInfo[]
    {
        new FishInfo(10001, "玫瑰鳑鲏", "Rosy Bitterling", 1, 10, "春夏"),
        new FishInfo(10002, "海蛞蝓", "Sea Slug", 1, 100, "春秋"),
        new FishInfo(10003, "扁虫", "Flatworm", 1, 200, "春冬"),
        new FishInfo(10004, "霓虹灯鱼", "Neon Tetra", 1, 10, "秋冬"),
        new FishInfo(10005, "接吻鱼", "Kissing Gourami", 1, 100, "夏冬"),
        new FishInfo(10006, "青鳉", "Ricefish", 1, 200, "夏秋"),
        new FishInfo(10007, "甜虾", "Sweet Shrimp", 1, 100, ""),
        new FishInfo(10008, "蛋白石曼龙", "Opaline Gourami", 1, 300, ""),
        new FishInfo(10009, "水晶鳀", "Crystal Anchovy", 1, 10, "春夏"),
        new FishInfo(10010, "日本竹荚鱼", "Japanese Jack Mackerel", 1, 100, "春秋"),
        new FishInfo(10011, "枯叶龟", "Leaf Turtle", 1, 200, "春冬"),
        new FishInfo(10012, "红剑尾鱼", "Red Swordtail", 1, 10, "秋冬"),
        new FishInfo(10013, "小蟹", "Small Crab", 1, 100, "夏冬"),
        new FishInfo(10014, "寄居蟹", "Hermit Crab", 1, 200, "夏秋"),
        new FishInfo(10015, "海参", "Sea Cucumber", 1, 10, "春夏"),
        new FishInfo(10016, "翡翠龟", "Emerald Turtle", 1, 100, "春秋"),
        new FishInfo(10017, "蟾鱼", "Toadfish", 1, 200, "春冬"),
        new FishInfo(10018, "蓝鳃太阳鱼", "Bluegill Sunfish", 1, 10, "秋冬"),
        new FishInfo(10019, "小海星", "Small Starfish", 1, 100, "夏冬"),
        new FishInfo(10020, "水母", "Jellyfish", 1, 200, "夏秋"),
        new FishInfo(10021, "罗非鱼", "Tilapia", 1, 10, "春夏"),
        new FishInfo(10022, "海鲈", "Sea Bass", 1, 100, "春秋"),
        new FishInfo(10023, "黑海鲈", "Black Sea Bass", 1, 200, "春冬"),
        new FishInfo(10024, "河豚", "Blowfish", 1, 10, "秋冬"),
        new FishInfo(10025, "欧亚鲦", "Eurasian Dace", 1, 100, "夏冬"),
        new FishInfo(10026, "香鱼", "Ayu Sweetfish", 1, 200, "夏秋"),
        new FishInfo(10027, "三文鱼", "Salmon", 1, 100, ""),
        new FishInfo(10028, "比目鱼", "Flatfish", 1, 300, ""),
        new FishInfo(10029, "丝带鳗", "Ribbon Eel", 1, 100, ""),
        new FishInfo(10030, "鲶鱼", "Catfish", 1, 300, ""),
        new FishInfo(10031, "白金龙纹鲈", "Platinum Peacock Bass", 2, 100, "春夏"),
        new FishInfo(10032, "草尾孔雀鱼", "Grass Guppy", 2, 200, "春秋"),
        new FishInfo(10033, "剑尾孔雀鱼", "Swordtail Guppy", 2, 300, "春冬"),
        new FishInfo(10034, "萤火鱿", "Firefly Squid", 2, 300, "秋冬"),
        new FishInfo(10035, "玻璃孔雀鱼", "Glass Guppy", 2, 200, "夏冬"),
        new FishInfo(10036, "冠尾孔雀鱼", "Crowntail Guppy", 2, 100, "夏秋"),
        new FishInfo(10037, "燕尾孔雀鱼", "Tuxedo Guppy", 2, 100, "春夏"),
        new FishInfo(10038, "蛇皮孔雀鱼", "Snakeskin Guppy", 2, 200, "春秋"),
        new FishInfo(10039, "马赛克孔雀鱼", "Mosaic Guppy", 2, 300, "春冬"),
        new FishInfo(10040, "熊猫孔雀鱼", "Panda Guppy", 2, 100, "秋冬"),
        new FishInfo(10041, "白化孔雀鱼", "Albino Guppy", 2, 200, "夏冬"),
        new FishInfo(10042, "丝鳍孔雀鱼", "Ribbon Fin Guppy", 2, 300, "夏秋"),
        new FishInfo(10043, "扇贝", "Scallop", 2, 100, "春夏"),
        new FishInfo(10044, "法螺", "Triton's Trumpet", 2, 200, "春秋"),
        new FishInfo(10045, "龙睛金鱼", "Telescope Goldfish", 2, 300, "春冬"),
        new FishInfo(10046, "侏儒章鱼", "Pygmy Octopus", 2, 100, "秋冬"),
        new FishInfo(10047, "蓝倒吊", "Blue Tang", 2, 200, "夏冬"),
        new FishInfo(10048, "啄鱼", "Nibblefish", 2, 300, "夏秋"),
        new FishInfo(10049, "彩鳍鱼", "Colorfin Fish", 2, 100, ""),
        new FishInfo(10050, "海胆", "Sea Urchin", 2, 100, ""),
        new FishInfo(10051, "贻贝", "Mussel", 2, 300, ""),
        new FishInfo(10052, "巨螯蟹", "Jumbo Crab", 2, 100, "春夏"),
        new FishInfo(10053, "狮子鱼", "Lionfish", 2, 200, "春秋"),
        new FishInfo(10054, "鹦鹉螺", "Nautilus", 2, 300, "春冬"),
        new FishInfo(10055, "淡水龙虾", "Freshwater Lobster", 2, 100, "秋冬"),
        new FishInfo(10056, "落日鲑", "Sunset Salmon", 2, 200, "夏冬"),
        new FishInfo(10057, "吸口鲶", "Suckermouth Catfish", 2, 300, "夏秋"),
        new FishInfo(10058, "白斑狗鱼", "Northern Pike", 2, 100, ""),
        new FishInfo(10059, "帝王鲑", "Chinook Salmon", 2, 300, ""),
        new FishInfo(10060, "细长䲟鱼", "Slender Sharksucker", 2, 300, ""),
        new FishInfo(10061, "螳螂虾", "Mantis Shrimp", 3, 100, "春夏"),
        new FishInfo(10062, "蓝莓金鱼", "Blueberry Goldfish", 3, 200, "春秋"),
        new FishInfo(10063, "大闸蟹", "Chinese Mitten Crab", 3, 300, "春冬"),
        new FishInfo(10064, "红腹食人鱼", "Wimple Piranha", 3, 100, "秋冬"),
        new FishInfo(10065, "铅笔海胆", "Slate Pencil Urchin", 3, 200, "夏冬"),
        new FishInfo(10066, "黑唇珍珠贝", "Black-lip Pearl Oyster", 3, 300, "夏秋"),
        new FishInfo(10067, "烙饼章鱼", "Flapjack Octopus", 3, 200, ""),
        new FishInfo(10068, "梭子蟹", "Swimming Crab", 3, 400, ""),
        new FishInfo(10069, "蓝海星", "Blue Sea Star", 3, 400, ""),
        new FishInfo(10070, "洋流游者", "Ocean Dwellers", 3, 100, "春夏"),
        new FishInfo(10071, "鳙鱼", "Bighead Carp", 3, 200, "春秋"),
        new FishInfo(10072, "三眼鲽", "Three-eyed Flounder", 3, 300, "春冬"),
        new FishInfo(10073, "银鲹", "Silver Trevally", 3, 100, "秋冬"),
        new FishInfo(10074, "小丑鱼", "Clownfish", 3, 200, "夏冬"),
        new FishInfo(10075, "白面刺尾鱼", "White-faced Surgeonfish", 3, 300, "夏秋"),
        new FishInfo(10076, "大口黑鲈", "Largemouth Bass", 3, 100, "春夏"),
        new FishInfo(10077, "橙纹小丑鱼", "Orange Clownfish", 3, 200, "春秋"),
        new FishInfo(10078, "虎鱼", "Tigerfish", 3, 300, "春冬"),
        new FishInfo(10079, "鲉鱼", "Scorpionfish", 3, 100, "秋冬"),
        new FishInfo(10080, "金带皂鲈", "Goldribbon Soapfish", 3, 200, "夏冬"),
        new FishInfo(10081, "流光鲑", "Gleaming Salmon", 3, 300, "夏秋"),
        new FishInfo(10082, "龙虾", "Lobster", 3, 200, ""),
        new FishInfo(10083, "假面旗鱼", "Masked Bannerfish", 3, 200, ""),
        new FishInfo(10084, "真鲷", "Sea Bream", 3, 200, ""),
        new FishInfo(10085, "红岩龟", "Red Rock Turtle", 3, 400, ""),
        new FishInfo(10086, "斗鱼", "Betta", 4, 400, ""),
        new FishInfo(10087, "海月水母", "Moon Jellyfish", 4, 400, ""),
        new FishInfo(10088, "红海星", "Red Starfish", 4, 500, ""),
        new FishInfo(10089, "麒麟鱼", "Mandarinfish", 4, 500, ""),
        new FishInfo(10090, "蓝环章鱼", "Blue-ringed Octopus", 4, 500, ""),
        new FishInfo(10091, "皇帝神仙鱼", "Emperor Angelfish", 4, 300, "春夏"),
        new FishInfo(10092, "乌鳢", "Blackfish", 4, 400, "春秋"),
        new FishInfo(10093, "黑斑猪齿鱼", "Blackspot Tuskfish", 4, 500, "春冬"),
        new FishInfo(10094, "吸血鬼乌贼", "Vampire Squid", 4, 300, "秋冬"),
        new FishInfo(10095, "北梭鱼", "Bonefish", 4, 400, "夏冬"),
        new FishInfo(10096, "刺河豚", "Pufferfish", 4, 500, "夏秋"),
        new FishInfo(10097, "条纹石鲈", "Striped Beakfish", 4, 200, ""),
        new FishInfo(10098, "哥布林鱼", "Goblinfish", 4, 400, ""),
        new FishInfo(10099, "日本刺尾鱼", "Japan Surgeonfish", 4, 500, ""),
        new FishInfo(10100, "锦鲤", "Koi Fish", 4, 500, ""),
        new FishInfo(10101, "鳗鳅", "Eel Loach", 4, 300, "春夏"),
        new FishInfo(10102, "裸胸鳝", "Moray Eel", 4, 400, "春秋"),
        new FishInfo(10103, "帝王蟹", "King Crab", 4, 500, "春冬"),
        new FishInfo(10104, "灯笼鱼", "Lanternfish", 4, 300, "秋冬"),
        new FishInfo(10105, "杆菊石", "Baculite", 4, 400, "夏冬"),
        new FishInfo(10106, "大头河豚", "Big Head Pufferfish", 4, 500, "夏秋"),
        new FishInfo(10107, "幽灵鱼", "Phantomfish", 4, 200, ""),
        new FishInfo(10108, "皇带鱼", "Giant Oarfish", 4, 400, ""),
        new FishInfo(10109, "锦绣龙虾", "Spiny Lobster", 4, 500, ""),
        new FishInfo(10110, "剑鱼", "Saberfish", 4, 400, ""),
        new FishInfo(10111, "蓝宝石鱼", "Sapphirefish", 5, 400, "春夏"),
        new FishInfo(10112, "海猪", "Sea Pig", 5, 450, "春秋"),
        new FishInfo(10113, "日本蜘蛛蟹", "Japanese Spider Crab", 5, 500, "春冬"),
        new FishInfo(10114, "金点狐狸鱼", "Gold Spotted Foxface", 5, 400, "秋冬"),
        new FishInfo(10115, "海神石斑", "Neptune Grouper", 5, 450, "夏冬"),
        new FishInfo(10116, "薄荷神仙鱼", "Peppermint Angelfish", 5, 500, "夏秋"),
        new FishInfo(10117, "菲律宾蝴蝶鱼", "Philippine Butterflyfish", 5, 300, ""),
        new FishInfo(10118, "翡翠鳉鱼", "Emerald Pupfish", 5, 530, ""),
        new FishInfo(10119, "蓝龙虾", "Blue Lobster", 5, 530, ""),
        new FishInfo(10120, "潮间行者", "Tideland Walker", 5, 530, ""),
        new FishInfo(10121, "金鳟", "Golden Trout", 5, 400, "春夏"),
        new FishInfo(10122, "蓝鳍金枪鱼", "Bluefin Tuna", 5, 450, "春秋"),
        new FishInfo(10123, "大王具足虫", "Giant Isopod", 5, 500, "春冬"),
        new FishInfo(10124, "金龙鱼", "Golden Arowana", 5, 400, "秋冬"),
        new FishInfo(10125, "小飞象章鱼", "Dumbo Octopus", 5, 450, "夏冬"),
        new FishInfo(10126, "巨珠石斑", "Giant Pearl Grouper", 5, 500, "夏秋"),
        new FishInfo(10127, "阿基里斯倒吊", "Achilles Tang", 5, 300, ""),
        new FishInfo(10128, "镰刀蝴蝶鱼", "Scythe Butterflyfish", 5, 300, ""),
        new FishInfo(10129, "白食人鱼", "White Piranha", 5, 400, ""),
        new FishInfo(10130, "苏眉鱼", "Humphead Wrasse", 5, 400, "春夏"),
        new FishInfo(10131, "紫晶巨蛤", "Amethyst Giant Clam", 5, 450, "春秋"),
        new FishInfo(10132, "中华鲟", "Chinese Sturgeon", 5, 500, "春冬"),
        new FishInfo(10133, "深海蝙蝠鱼", "Deep-sea Batfish", 5, 400, "秋冬"),
        new FishInfo(10134, "巨型章鱼", "Giant Octopus", 5, 450, "夏冬"),
        new FishInfo(10135, "匙吻鲟", "Paddlefish", 5, 500, "夏秋"),
        new FishInfo(10136, "西伯利亚哲罗鲑", "Siberian Taimen", 5, 400, "春夏"),
        new FishInfo(10137, "黄金猛鱼", "Golden Dorado", 5, 450, "春秋"),
        new FishInfo(10138, "玄甲武士", "Black Armored Warrior", 5, 500, "春冬"),
        new FishInfo(10139, "刺鲟", "Thorn Sturgeon", 5, 400, "秋冬"),
        new FishInfo(10140, "马林鱼", "Marlin", 5, 450, "夏冬"),
        new FishInfo(10141, "大齿锯鳐", "Largetooth Sawfish", 5, 500, "夏秋"),
        new FishInfo(10142, "锚鲨", "Anchorshark", 5, 400, "春夏"),
        new FishInfo(10143, "泰坦海兽", "Titan Sea Beast", 5, 450, "春秋"),
        new FishInfo(10144, "赤红笛鲷", "Crimson Snapper", 5, 500, "春冬"),
        new FishInfo(10145, "装甲龟", "Armored Turtle", 5, 400, "秋冬"),
        new FishInfo(10146, "红斑巨龟", "Red-spotted Giant Turtle", 5, 450, "夏冬"),
        new FishInfo(10147, "钢齿鲨", "Steel-toothed Shark", 5, 500, "夏秋"),
        new FishInfo(10148, "天使鲨", "Angel Shark", 5, 530, ""),
        new FishInfo(10149, "奇虾", "Anomalocaris", 5, 530, ""),
        new FishInfo(10150, "盾皮鱼", "Placodermi", 5, 530, ""),
    };

    static readonly Dictionary<int, FishInfo> byId = new Dictionary<int, FishInfo>();
    static readonly Dictionary<int, Sprite> spriteCache = new Dictionary<int, Sprite>();

    static FishCatalog()
    {
        for (int i = 0; i < All.Length; i++) byId[All[i].id] = All[i];
    }

    public static int Count { get { return All.Length; } }

    public static FishInfo Get(int id)
    {
        FishInfo info;
        return byId.TryGetValue(id, out info) ? info : null;
    }

    /// <summary>
    /// 取鱼图。Sprite 拿不到时退回贴图动态造一个，保证图鉴一定有图可显示。
    /// （项目默认 3D 导入模式，PNG 一旦缺 .meta 就会被导成 Texture2D，
    ///  此时 Resources.Load&lt;Sprite&gt; 返回 null —— 图鉴格子就只剩文字。）
    /// </summary>
    public static Sprite GetSprite(int id)
    {
        Sprite sp;
        if (spriteCache.TryGetValue(id, out sp)) return sp;

        sp = Resources.Load<Sprite>("FishUI/" + id);
        if (sp == null)
        {
            Texture2D tex = Resources.Load<Texture2D>("FishUI/" + id);
            if (tex != null)
            {
                sp = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height),
                    new Vector2(0.5f, 0.5f), 100f);
                sp.name = "FishUI_" + id;
                Debug.LogWarning("[FishCatalog] " + id + " 导入类型不是 Sprite，已用贴图兜底生成");
            }
            else
            {
                Debug.LogWarning("[FishCatalog] 缺少鱼图 Resources/FishUI/" + id);
            }
        }
        spriteCache[id] = sp;
        return sp;
    }

    /// <summary>自检用：150 条鱼里实际能取到几张图。</summary>
    public static int CountLoadableSprites()
    {
        int n = 0;
        for (int i = 0; i < All.Length; i++)
        {
            if (GetSprite(All[i].id) != null) n++;
        }
        return n;
    }

    public static string RarityName(int stars)
    {
        switch (stars)
        {
            case 1: return "普通";
            case 2: return "少见";
            case 3: return "稀有";
            case 4: return "史诗";
            case 5: return "传说";
            default: return "未知";
        }
    }

    public static Color RarityColor(int stars)
    {
        switch (stars)
        {
            case 1: return new Color(0.74f, 0.77f, 0.82f, 1f);
            case 2: return new Color(0.36f, 0.64f, 0.98f, 1f);
            case 3: return new Color(0.36f, 0.82f, 0.54f, 1f);
            case 4: return new Color(0.74f, 0.46f, 0.98f, 1f);
            case 5: return new Color(1.00f, 0.79f, 0.30f, 1f);
            default: return Color.white;
        }
    }

    /// <summary>单条鱼的卖价，与服务端 fish_price() 必须一致。</summary>
    public static int SellPrice(int stars)
    {
        switch (stars)
        {
            case 1: return 5;
            case 2: return 15;
            case 3: return 40;
            case 4: return 120;
            case 5: return 400;
            default: return 1;
        }
    }
}
