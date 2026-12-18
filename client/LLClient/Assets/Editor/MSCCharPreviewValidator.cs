using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 创角纸娃娃离线验收：默认男形象裁切尺寸与层级数量。
/// </summary>
public static class MSCCharPreviewValidator
{
    private const string MenuPath = "LLGame/Validate Char Create Preview";

    [MenuItem(MenuPath)]
    public static void ValidateFromMenu()
    {
        bool ok = RunValidation(out string report);
        if (ok)
            Debug.Log("[MSCCharPreview] PASS\n" + report);
        else
            Debug.LogError("[MSCCharPreview] FAIL\n" + report);
    }

    [MenuItem("LLGame/Validate Character Actions")]
    public static void ValidateActionsFromMenu()
    {
        bool ok = RunActionValidation(out string report);
        if (ok)
            Debug.Log("[MSCCharActions] PASS\n" + report);
        else
            Debug.LogError("[MSCCharActions] FAIL\n" + report);
    }

    /// <summary>逐个动作、逐帧 Apply 一遍，确认 actions.json 里每个动作都能出图层。</summary>
    public static bool RunActionValidation(out string report)
    {
        var lines = new List<string>();
        bool ok = true;

        var look = new MapleCharacterLook();
        look.SetDefault(false);

        var stage = new GameObject("MSC_ValidateActionsStage", typeof(RectTransform));
        var root = new GameObject("CharacterRoot", typeof(RectTransform), typeof(MapleCharacterRenderer));
        root.transform.SetParent(stage.transform, false);
        var renderer = root.GetComponent<MapleCharacterRenderer>();

        var book = CharacterActionBook.Instance;
        var actions = new List<string>(book.ActionNames);
        actions.Sort(System.StringComparer.Ordinal);
        if (actions.Count == 0)
        {
            ok = false;
            lines.Add("actions.json 没有读到任何动作");
        }
        int checkedFrames = 0;
        for (int a = 0; a < actions.Count; a++)
        {
            string action = actions[a];
            int frames = book.FrameCount(action);
            if (frames <= 0)
            {
                ok = false;
                lines.Add(action + ": no frames");
                continue;
            }

            for (int frame = 0; frame < frames; frame++)
            {
                renderer.Apply(look, action, frame);
                checkedFrames++;
                if (root.transform.childCount == 0)
                {
                    ok = false;
                    lines.Add(action + "[" + frame + "]: no pieces");
                }
            }
        }

        lines.Insert(0, "actions=" + actions.Count + " framesChecked=" + checkedFrames);
        Object.DestroyImmediate(stage);
        report = string.Join("\n", lines);
        return ok;
    }

    public static bool RunValidation(out string report)
    {
        var lines = new List<string>();
        bool ok = true;

        var look = new MapleCharacterLook();
        look.SetDefault(false);

        var stage = new GameObject("MSC_ValidateStage", typeof(RectTransform));
        var root = new GameObject("CharacterRoot", typeof(RectTransform), typeof(MapleCharacterRenderer));
        root.transform.SetParent(stage.transform, false);
        var rt = root.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(160f, 160f);
        rt.localScale = Vector3.one * 2f;

        var renderer = root.GetComponent<MapleCharacterRenderer>();
        renderer.Apply(look);

        var book = StandFrameBook.Instance;
        var expected = new Dictionary<string, Vector2>();
        void Expect(int itemId)
        {
            var entry = book.Get(itemId);
            if (entry == null) return;
            for (int i = 0; i < entry.pieces.Count; i++)
            {
                var p = entry.pieces[i];
                expected["Piece_" + p.role] = new Vector2(p.w, p.h);
            }
        }

        Expect(look.BodyId);
        Expect(look.faceId);
        Expect(look.hairId);
        Expect(look.coatId);
        Expect(look.pantsId);
        Expect(look.shoesId);
        Expect(look.weaponId);

        int childCount = root.transform.childCount;
        lines.Add("children=" + childCount);
        if (childCount < 7)
        {
            ok = false;
            lines.Add("expected at least 7 layers");
        }

        foreach (var kv in expected)
        {
            var t = root.transform.Find(kv.Key);
            if (t == null)
            {
                ok = false;
                lines.Add("missing " + kv.Key);
                continue;
            }

            var img = t.GetComponent<Image>();
            var s = img != null && img.sprite != null ? img.sprite.rect.size : Vector2.zero;
            if (s.x < 1f || s.y < 1f)
            {
                ok = false;
                lines.Add(kv.Key + " sprite empty");
                continue;
            }

            if (Mathf.Abs(s.x - kv.Value.x) > 0.5f || Mathf.Abs(s.y - kv.Value.y) > 0.5f)
            {
                ok = false;
                lines.Add(kv.Key + " sprite=" + s + " want=" + kv.Value);
            }

            var crt = t as RectTransform;
            if (Mathf.Abs(crt.sizeDelta.x - kv.Value.x) > 0.5f || Mathf.Abs(crt.sizeDelta.y - kv.Value.y) > 0.5f)
            {
                ok = false;
                lines.Add(kv.Key + " sizeDelta=" + crt.sizeDelta + " want=" + kv.Value);
            }

            if (s.x > 64f || s.y > 64f)
            {
                ok = false;
                lines.Add(kv.Key + " too large (full sheet?) " + s);
            }
        }

        Object.DestroyImmediate(stage);
        report = string.Join("\n", lines);
        return ok;
    }
}