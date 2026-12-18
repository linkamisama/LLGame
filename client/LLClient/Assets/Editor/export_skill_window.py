"""从项目中的 LLGame 资源导出 UISkill 与龙神 UISkillEx_CN 的图集及分级说明。"""
import json
import struct
import re
from pathlib import Path
from PIL import Image
from export_map import WzJson, page_index, parse_sprite_asset

assets = Path(__file__).resolve().parents[1]
root = assets.parents[2] / 'LLGame/Extracted'
if not root.exists():
    root = Path('D:/LLClient/LLGame/Extracted')
wz = root / 'Assets/WzAssets'
res = assets / 'Resources/MSC'
# 预制体的 Sprite path_id；普通与龙神标签各自有选中和未选中两套。
sources = {
    "Normal0": "-8684963587961842208",
    "Select0": "-8684963587961842208",
    "Normal1": "8559050812894854648",
    "Select1": "-3222457266765311513",
    "Normal2": "563445698827387358",
    "Select2": "-126869610301548341",
    "Normal3": "-6150618683535612777",
    "Select3": "-5289651040913737832",
    "Normal4": "-157768607698465534",
    "Select4": "-5032676259548893546",
    "ExNormal0": "5066001576090612416",
    "ExSelect0": "2657627342560183405",
    "ExNormal1": "-862173404174890027",
    "ExSelect1": "-7085638330298424857",
    "ExNormal2": "-7087593577217065387",
    "ExSelect2": "-5414769998774498695",
    "ExNormal3": "3315953566188451616",
    "ExSelect3": "-8362346852622025076",
    "ExNormal4": "-6543562963237128270",
    "ExSelect4": "-3927713459399275118",
    "ExNormal5": "-3856557258911219349",
    "ExSelect5": "-140441986974282009",
    "ExNormal6": "7228166775214170154",
    "ExSelect6": "-2326057537526324241",
    "ExNormal7": "-4897901738852053847",
    "ExSelect7": "6540749162342154509",
    "ExNormal8": "6363732484171391966",
    "ExSelect8": "6922259392393001952",
    "ExNormal9": "4081693604901507155",
    "ExSelect9": "5975505772578979829",
    "ExNormal10": "-3205744021177701072",
    "ExSelect10": "9123582160322321160",
    "NormalL": "2631731351005452031",
    "NormalC": "4947200581201846289",
    "NormalR": "4293647605240355584",
    "SelectL": "-6402868839085862104",
    "SelectC": "-6785335182071575063",
    "SelectR": "4715887158155936152",
    "ExNormalL": "-2580880910008124247",
    "ExNormalC": "-794220329592122607",
    "ExNormalR": "-8816969003191145114",
    "ExSelectL": "-8985450282582408661",
    "ExSelectC": "1703182686415412750",
    "ExSelectR": "2173943469917409284",
    "Up0": "1217142009359423477",
    "Up1": "590845077561212814",
    "Up2": "-7426054878326669108",
    "Up3": "653593236318234907",
    "Close0": "8158938440657584925",
    "Close1": "2298536680860532244",
    "Close2": "8619016421244486802",
    "Close3": "-4993490134346723200",
    "Talk0": "-7969268083849260512",
    "Talk1": "6197517507671236925",
    "Talk2": "-4284036732236455068",
    "Talk3": "-6223200427887580478",
    "Prev0": "-8056044686616366078",
    "Prev1": "343929622852998014",
    "Prev2": "4532956924746014280",
    "Next0": "7891045915194114199",
    "Next1": "-4478012890399472214",
    "Next2": "744475302955452389",
    "Row0": "-2911230746386516249",
    "Row1": "-540813477877066062",
    "ExRow0": "-77295794964820090",
    "ExRow1": "6603945155893427867",
    "Macro0": "-8202117707845498731",
    "Macro1": "-2015330178454756615",
    "Macro2": "77726581836669205",
    "Macro3": "-6479519942826164467",
    "Macro4": "598285855871523482",
    "Macro5": "7686805607215208170",
    "Macro6": "-7961683312262154530",
    "ExMacro0": "-1538711266747047175",
    "ExMacro1": "5514545506935902178",
    "ExMacro2": "-795397695399393364",
    "ExMacro3": "-7907263065939581060",
    "ExBg0": "-1281830434017879073",
    "ExBg1": "7685569080074558786",
    "Scroll0": "784326728923247052",
    "Scroll1": "-8192767669390470739",
    "Line0": "-1449170366387744774",
    "ExLine0": "-4347612331034703053",
    "Check0": "-3212721200755280488",
    "Check1": "-658591035301241941"
}
images = {key: Image.open(root / f'_by_type/Sprite/{pid}.png').convert('RGBA')
          for key, pid in sources.items()}
index = json.loads((res/'SkillIndex.json').read_text('utf-8'))['skills']
catalog = json.loads((res/'SkillCatalog.json').read_text('utf-8'))['skills']
tips = []
for job in sorted({s['job'] for s in index if 100 <= s['job'] <= 2218} - {800,900,1000,2000,2001}):
    sheet = wz / f'SpriteSheet/CN/Skill/{job}.asset'
    icon = parse_sprite_asset(sheet).get('info/icon')
    if not icon:
        raw = sheet.read_bytes()
        offset = raw.index(b'info/icon')+len('info/icon')
        icon = struct.unpack_from('<7f',raw,(offset+3)&~3)
    if icon:
        page, x, y, w, h, _, _ = icon
        file = f'{job}_{page_index(page)}.png'
        # 部分原始页 PNG 有损坏的 chunk，技能特效目录已保存修复页。
        source = res/'SkillEffect'/file
        with Image.open(source if source.exists() else sheet.with_name(file)) as tex:
            top = tex.height - int(y+h)
            images[f'Job{job}'] = tex.crop((int(x), top, int(x+w), top+int(h))).convert('RGBA')
    fields = {n:v for n,k,v in WzJson(wz/f'Json/Skill/{job}.wzjson').nodes() if v is not None}
    for skill in (s for s in index if s['job']==job):
        sid = skill['id']
        info = catalog.get(str(sid),{})
        lines = []
        for level in range(1, skill['level']+1):
            prefix = f'skill/{sid}/level/{level}/'
            template = (info.get('LevelDesc') or {}).get(str(level)) or info.get(f'H{level}') or info.get('H') or ''
            def value(m):
                key = m.group(1)
                v = fields.get(prefix+key)
                if key in ('absX','absPdd'):
                    v = abs(fields.get(prefix+key[3:].lower(),0))
                if key == 'timeMin':
                    v = fields[prefix+'time']//60
                if key in ('xSubHun','damageSubHun','xAddHun'):
                    param = 'damage' if key.startswith('damage') else 'x'
                    if sid in (3121002,3221002):
                        param = 'y'
                    if prefix+param in fields:
                        v = fields[prefix+param]+(100 if key.endswith('AddHun') else -100)
                if key == 'level':
                    v = level
                if sid in (21110002,21120002) and key in 'xyza':
                    sub = sid + (5 if sid==21110002 else 7) + int(key in 'za')
                    field = 'mpCon' if key in 'xz' else 'damage'
                    v = fields.get(f'skill/{sub}/level/{level}/{field}')
                if sid == 22161003:
                    v = fields.get(prefix+{'x':'hpCon','y':'mpCon','z':'x'}.get(key,key))
                if key == 'y' and sid in (15111002,22181000):
                    v = fields.get(prefix+'pdd')
                if key == 'M' and v is None and prefix+'mastery' in fields:
                    v = fields[prefix+'mastery']*5+10
                return str(v) if v is not None else m.group(0)
            line = re.sub(r'#([a-zA-Z]+)', value, template)
            if not line or re.search(r'#[A-Za-z]',line):
                # 字符串表缺少转换规则时，只列出技能等级节点中实际存在的数值。
                labels = {'hpCon':'消耗 HP','mpCon':'消耗 MP','damage':'攻击力(%)','time':'持续秒数',
                          'prop':'概率(%)','mobCount':'目标数','attackCount':'攻击次数','range':'范围',
                          'cooltime':'冷却秒数','speed':'移动速度','jump':'跳跃力','pad':'物理攻击',
                          'mad':'魔法攻击','pdd':'物理防御','mdd':'魔法防御'}
                line = '，'.join(f'{label} {fields[prefix+key]}' for key,label in labels.items()
                                if prefix+key in fields)
            lines.append(line)
        tips.append(dict(id=skill['id'],levels=lines))

books = json.loads((wz/'Json/String/CN/SkillBook.json').read_text('utf-8-sig'))
titles = [dict(id=int(k),title=v['Name']) for k,v in books.items() if k.isdigit() and 'Name' in v]
dragons = []
for job in (2200, *range(2210,2219)):
    file = wz/f'SpriteSheet/CN/Skill/Dragon/{job}.asset'
    table = parse_sprite_asset(file)
    data = file.read_bytes()
    fields = {n:v for n,_,v in WzJson(wz/f'Json/Skill/Dragon/{job}.wzjson').nodes()}
    pages = {}
    for frame in range(12):
        key = f'stand/{frame}'
        if key+'/delay' not in fields:
            continue
        if job == 2216:  # 2216_3.png 为空，与 2215 的站立序列、尺寸、锚点及延时相同
            prev = {n:v for n,_,v in WzJson(wz/'Json/Skill/Dragon/2215.wzjson').nodes()}
            assert all(fields[key+'/'+n]==prev[key+'/'+n] for n in ('delay','origin','lt','rb'))
            dragons.append(dict(job=job,key=f'Dragon2215_{frame}',x=int(fields[key+'/origin'][0]),
                                y=int(fields[key+'/origin'][1]),ms=fields[key+'/delay']))
            continue
        rect = table.get(key)
        if rect is None:
            offset = data.index(struct.pack('<I',len(key))+key.encode())+4+len(key)
            alias, = struct.unpack_from('<I', data, (offset+3)&~3)
            rect = list(table.values())[alias]
        page,x,y,width,height,_,_ = rect
        page = page_index(page)
        if page not in pages:
            pages[page] = Image.open(file.with_name(f'{job}_{page}.png')).convert('RGBA')
        tex = pages[page]
        top = tex.height-int(y+height)
        name = f'Dragon{job}_{frame}'
        images[name] = tex.crop((int(x),top,int(x+width),top+int(height)))
        ox,oy = fields[key+'/origin']
        dragons.append(dict(job=job,key=name,x=int(ox),y=int(oy),ms=fields[key+'/delay']))

atlas = Image.new('RGBA',(2048,2048))
regions = []
x=y=row=1
for key,img in sorted(images.items(),key=lambda p:-p[1].height):
    w,h = img.size
    if x+w>=atlas.width:
        y+=row+2
        x=row=1
    assert y+h<atlas.height
    atlas.paste(img,(x,y))
    regions.append(dict(key=key,x=x,y=atlas.height-y-h,w=w,h=h))
    row=max(row,h)
    x+=w+2
atlas.save(res/'UI/SkillWindow.png')
(res/'UI/SkillWindowData.json').write_text(json.dumps(dict(regions=regions,tips=tips,titles=titles,dragons=dragons),
    ensure_ascii=False,separators=(',',':')),encoding='utf-8')
print(len(regions),'sprites',len(tips),'skills',sum(bool(l) for t in tips for l in t['levels']),'rank descriptions')
