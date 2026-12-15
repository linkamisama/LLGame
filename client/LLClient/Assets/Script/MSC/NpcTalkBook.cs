using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// NPC 名字与台词（Resources/MSC/NpcString.json，由 Assets/Editor/export_npc_string.py 生成）。
/// </summary>
public static class NpcTalkBook
{
    [Serializable]
    public class Entry
    {
        public string name;
        public List<string> talk;
    }

    private static Dictionary<string, Entry> npcs;
    private static bool loaded;

    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        npcs = new Dictionary<string, Entry>();

        var asset = Resources.Load<TextAsset>("MSC/NpcString");
        if (asset == null)
        {
            Debug.LogWarning("[NpcTalkBook] 缺少 Resources/MSC/NpcString.json（先跑 export_npc_string.py）");
            return;
        }

        // JsonUtility 不能直接反序列化 Dictionary，这里用 MiniJson 解 {"npcs":{...}}
        var root = MiniJson.Parse(asset.text) as Dictionary<string, object>;
        if (root == null) return;
        object npcsRaw;
        if (!root.TryGetValue("npcs", out npcsRaw)) return;
        var table = npcsRaw as Dictionary<string, object>;
        if (table == null) return;

        foreach (var pair in table)
        {
            var node = pair.Value as Dictionary<string, object>;
            if (node == null) continue;
            var entry = new Entry { talk = new List<string>() };
            object nameRaw;
            if (node.TryGetValue("name", out nameRaw)) entry.name = nameRaw as string;
            object talkRaw;
            if (node.TryGetValue("talk", out talkRaw))
            {
                var list = talkRaw as List<object>;
                if (list != null)
                    foreach (var line in list)
                    {
                        var text = line as string;
                        if (!string.IsNullOrEmpty(text)) entry.talk.Add(text);
                    }
            }
            npcs[pair.Key] = entry;
        }
    }

    public static bool TryGet(string npcId, out string name, out IList<string> lines)
    {
        EnsureLoaded();
        name = null;
        lines = null;
        if (string.IsNullOrEmpty(npcId)) return false;
        Entry entry;
        if (!npcs.TryGetValue(npcId, out entry)) return false;
        name = string.IsNullOrEmpty(entry.name) ? npcId : entry.name;
        lines = entry.talk;
        return true;
    }

    public static string NameOf(string npcId)
    {
        string name;
        IList<string> lines;
        return TryGet(npcId, out name, out lines) ? name : null;
    }
}
