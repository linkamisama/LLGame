using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 读取 MSC MakeCharInfo（来自官方 Etc/MakeCharInfo.json）。
/// </summary>
[Serializable]
public class MakeCharCatalog
{
    [Serializable]
    public class SlotOptions
    {
        public List<int> ids = new List<int>();
    }

    [Serializable]
    private class GenderTable
    {
        public SlotOptions slot0 = new SlotOptions();
        public SlotOptions slot1 = new SlotOptions();
        public SlotOptions slot2 = new SlotOptions();
        public SlotOptions slot3 = new SlotOptions();
        public SlotOptions slot4 = new SlotOptions();
        public SlotOptions slot5 = new SlotOptions();

        public SlotOptions GetSlot(int index)
        {
            switch (index)
            {
                case 0: return slot0;
                case 1: return slot1;
                case 2: return slot2;
                case 3: return slot3;
                case 4: return slot4;
                case 5: return slot5;
                default: return slot0;
            }
        }
    }

    [Serializable]
    private class Root
    {
        public GenderTable CharMale = new GenderTable();
        public GenderTable CharFemale = new GenderTable();
    }

    private static MakeCharCatalog _instance;
    private Root _root;

    public static MakeCharCatalog Instance
    {
        get
        {
            if (_instance == null)
                _instance = Load();
            return _instance;
        }
    }

    public static readonly string[] SlotFolders = { "Face", "Hair", "Coat", "Pants", "Shoes", "Weapon" };
    public static readonly string[] SlotLabels = { "脸型", "发型", "上衣", "裤子", "鞋子", "武器" };

    private static MakeCharCatalog Load()
    {
        var cat = new MakeCharCatalog();
        var ta = Resources.Load<TextAsset>("MSC/MakeCharInfo");
        if (ta == null)
        {
            Debug.LogWarning("[MakeCharCatalog] 缺少 Resources/MSC/MakeCharInfo.json");
            cat._root = new Root();
            return cat;
        }

        cat._root = Parse(ta.text);
        return cat;
    }

    private static Root Parse(string json)
    {
        var root = new Root();
        var node = MiniJson.Parse(json) as Dictionary<string, object>;
        if (node == null) return root;
        LoadGender(node, "CharMale", root.CharMale);
        LoadGender(node, "CharFemale", root.CharFemale);
        return root;
    }

    private static void LoadGender(Dictionary<string, object> node, string key, GenderTable table)
    {
        if (!node.TryGetValue(key, out object raw) || !(raw is Dictionary<string, object> slots))
            return;
        foreach (var kv in slots)
        {
            if (!int.TryParse(kv.Key, out int slotIndex) || slotIndex < 0 || slotIndex > 5)
                continue;
            if (!(kv.Value is Dictionary<string, object> options))
                continue;
            var list = table.GetSlot(slotIndex).ids;
            list.Clear();
            foreach (var opt in options.Values)
            {
                if (opt is long l) list.Add((int)l);
                else if (opt is double d) list.Add((int)d);
                else if (opt is int i) list.Add(i);
            }
            list.Sort();
        }
    }

    public IList<int> GetOptions(bool female, int slot)
    {
        var table = female ? _root.CharFemale : _root.CharMale;
        return table.GetSlot(slot).ids;
    }

    public static string SpriteResourcePath(string folder, int itemId)
    {
        return "MSC/Character/" + folder + "/" + itemId.ToString("D8");
    }

    public static int DefaultBodyId(bool female)
    {
        // 00002000 是身体/手臂皮肤，00012000 是头部皮肤；男女共用。
        return 2000;
    }
}

/// <summary>极简 JSON 解析，只够读 MakeCharInfo 嵌套字典。</summary>
internal static class MiniJson
{
    public static object Parse(string json)
    {
        return new Parser(json).ParseValue();
    }

    private sealed class Parser
    {
        private readonly string _s;
        private int _i;

        public Parser(string s) { _s = s ?? ""; }

        private char Peek => _i < _s.Length ? _s[_i] : '\0';
        private char Next() => _i < _s.Length ? _s[_i++] : '\0';

        public object ParseValue()
        {
            SkipWs();
            switch (Peek)
            {
                case '{': return ParseObject();
                case '[': return ParseArray();
                case '"': return ParseString();
                case 't': if (Match("true")) return true; break;
                case 'f': if (Match("false")) return false; break;
                case 'n': if (Match("null")) return null; break;
                default: return ParseNumber();
            }
            // 兜底：无法识别的字面量也必须推进指针，否则调用方会原地死循环（曾因 JSON 里出现 true 卡死编辑器）。
            if (Peek != '\0') Next();
            return null;
        }

        private bool Match(string word)
        {
            if (_i + word.Length > _s.Length) return false;
            if (string.CompareOrdinal(_s, _i, word, 0, word.Length) != 0) return false;
            _i += word.Length;
            return true;
        }

        private Dictionary<string, object> ParseObject()
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            Next();
            SkipWs();
            if (Peek == '}') { Next(); return dict; }
            while (true)
            {
                SkipWs();
                if (Peek == '\0') break; // 输入截断时不要原地死循环
                string key = ParseString();
                SkipWs();
                Next(); // :
                dict[key] = ParseValue();
                SkipWs();
                if (Peek == '}') { Next(); break; }
                Next(); // ,
            }
            return dict;
        }

        private List<object> ParseArray()
        {
            var list = new List<object>();
            Next();
            SkipWs();
            if (Peek == ']') { Next(); return list; }
            while (true)
            {
                SkipWs();
                if (Peek == '\0') break; // 输入截断时不要原地死循环
                list.Add(ParseValue());
                SkipWs();
                if (Peek == ']') { Next(); break; }
                Next();
            }
            return list;
        }

        private string ParseString()
        {
            Next();
            int start = _i;
            while (_i < _s.Length && _s[_i] != '"') _i++;
            string v = _s.Substring(start, _i - start);
            if (_i < _s.Length) _i++;
            return v;
        }

        private object ParseNumber()
        {
            int start = _i;
            while (_i < _s.Length && "0123456789.-".IndexOf(_s[_i]) >= 0) _i++;
            string num = _s.Substring(start, _i - start);
            if (num.IndexOf('.') >= 0 && double.TryParse(num, out double d)) return d;
            if (long.TryParse(num, out long l)) return l;
            return 0;
        }

        private void SkipWs()
        {
            while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;
        }
    }
}