using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

public partial class GameClient
{
    private GameObject charCreatePanel;
    private InputField charNameInput;
    private Text charCreateStatusText;
    private Text charCreateErrorText;
    private Toggle charFemaleToggle;
    private MapleCharacterRenderer charPreviewRenderer;
    private readonly MapleCharacterLook charDraftLook = new MapleCharacterLook();
    private readonly int[] charSlotIndices = new int[6];
    private readonly Text[] charSlotValueTexts = new Text[6];

    private void BindCharCreateUI(ref bool ok)
    {
        bool localOk = true;
        charCreatePanel = BindGo("SafeAreaRoot/CharCreatePanel", ref localOk);
        if (charCreatePanel == null)
            return;

        charNameInput = BindInput("SafeAreaRoot/CharCreatePanel/NameCard/NameInput", ref localOk);
        charCreateStatusText = BindText("SafeAreaRoot/CharCreatePanel/StatusText", ref localOk);
        charCreateErrorText = BindText("SafeAreaRoot/CharCreatePanel/ErrorText", ref localOk);
        charFemaleToggle = BindComp<Toggle>("SafeAreaRoot/CharCreatePanel/GenderToggle", ref localOk);

        var previewRoot = BindRect("SafeAreaRoot/CharCreatePanel/Stage/CharacterRoot", ref localOk);
        if (previewRoot != null)
        {
            charPreviewRenderer = previewRoot.GetComponent<MapleCharacterRenderer>();
            if (charPreviewRenderer == null)
                charPreviewRenderer = previewRoot.gameObject.AddComponent<MapleCharacterRenderer>();
            MapleCharacterRenderer.EnsureLayerImages(previewRoot, charPreviewRenderer);
        }

        for (int i = 0; i < 6; i++)
        {
            string row = "SafeAreaRoot/CharCreatePanel/Customizer/Row" + i;
            charSlotValueTexts[i] = BindText(row + "/ValueText", ref localOk);
            int slot = i;
            BindClick(row + "/PrevButton", () => CycleCharSlot(slot, -1), ref localOk);
            BindClick(row + "/NextButton", () => CycleCharSlot(slot, 1), ref localOk);
        }

        BindClick("SafeAreaRoot/CharCreatePanel/ConfirmButton", OnCharCreateConfirm, ref localOk);
        BindClick("SafeAreaRoot/CharCreatePanel/CancelButton", OnCharCreateCancel, ref localOk);

        if (charFemaleToggle != null)
            charFemaleToggle.onValueChanged.AddListener(OnCharGenderChanged);

        if (!localOk)
        {
            charCreatePanel = null;
            ok = false;
        }
    }

    private void InitCharCreateState()
    {
        if (charCreatePanel == null) return;
        charDraftLook.SetDefault(false);
        for (int i = 0; i < 6; i++)
            charSlotIndices[i] = 0;
        if (charFemaleToggle != null)
            charFemaleToggle.isOn = false;
        if (charNameInput != null)
            charNameInput.text = "";
        RefreshCharCreateUi();
    }

    private void ShowCharCreate(string loginBody)
    {
        if (charCreatePanel == null)
        {
            ShowPet(loginBody);
            return;
        }

        loggedIn = false;
        string[] parts = loginBody.Split('|');
        string name = parts.Length > 2 ? parts[2] : (userInput != null ? userInput.text : "");
        if (charNameInput != null && !string.IsNullOrEmpty(name))
            charNameInput.text = name;

        if (loginPanel != null) loginPanel.SetActive(false);
        chatPanel.SetActive(false);
        if (petPanel != null) petPanel.SetActive(false);
        charCreatePanel.SetActive(true);
        SetWindowMode(false, true);

        InitCharCreateState();
        LoadCharProfileForAccount(userInput != null ? userInput.text : name);
        if (charCreateStatusText != null)
            charCreateStatusText.text = "创建冒险角色";
    }

    private bool ShouldShowCharCreate(string account)
    {
        return charCreatePanel != null && !HasCharProfile(account);
    }

    private void RouteAfterAccountAuth(string body)
    {
        if (!IsOk(body))
        {
            if (loginErrorText != null) loginErrorText.text = body.StartsWith("ERR|") ? body : "失败: " + body;
            return;
        }

        string account = userInput != null ? userInput.text : "";
        if (ShouldShowCharCreate(account))
            ShowCharCreate(body);
        else
            ShowPet(body);
    }

    private void RefreshCharCreateUi()
    {
        if (charPreviewRenderer != null)
            charPreviewRenderer.Apply(charDraftLook);

        var cat = MakeCharCatalog.Instance;
        for (int s = 0; s < 6; s++)
        {
            if (charSlotValueTexts[s] == null) continue;
            charSlotValueTexts[s].text = MakeCharCatalog.SlotLabels[s] + " " + charDraftLook.GetSlot(s);
        }

        if (charCreateErrorText != null)
            charCreateErrorText.text = "";
    }

    private void CycleCharSlot(int slot, int dir)
    {
        var opts = MakeCharCatalog.Instance.GetOptions(charDraftLook.female, slot);
        if (opts == null || opts.Count == 0) return;
        charSlotIndices[slot] = (charSlotIndices[slot] + dir + opts.Count) % opts.Count;
        charDraftLook.SetSlot(slot, opts[charSlotIndices[slot]]);
        RefreshCharCreateUi();
    }

    private void OnCharGenderChanged(bool female)
    {
        charDraftLook.female = female;
        charDraftLook.SetDefault(female);
        for (int s = 0; s < 6; s++) charSlotIndices[s] = 0;
        RefreshCharCreateUi();
    }

    private void OnCharCreateCancel()
    {
        if (charCreatePanel != null) charCreatePanel.SetActive(false);
        if (loginPanel != null) loginPanel.SetActive(true);
        SetWindowMode(false, true);
        loggedIn = false;
    }

    private void OnCharCreateConfirm()
    {
        string name = charNameInput != null ? charNameInput.text.Trim() : "";
        if (string.IsNullOrEmpty(name))
        {
            if (charCreateErrorText != null) charCreateErrorText.text = "请输入角色名称";
            return;
        }
        if (name.Length < 2 || name.Length > 12)
        {
            if (charCreateErrorText != null) charCreateErrorText.text = "名称长度 2–12 字";
            return;
        }

        string account = userInput != null ? userInput.text : "";
        SaveCharProfile(account, name, charDraftLook);

        playerName = name;
        if (charCreatePanel != null) charCreatePanel.SetActive(false);
        ShowPet("OK|0|" + name);
        Send(Cmd.C2S_RENAME, name);
    }

    private static string CharProfileKey(string account)
    {
        return "LLGame.CharProfile." + (account ?? "");
    }

    private bool HasCharProfile(string account)
    {
        return !string.IsNullOrEmpty(account) && PlayerPrefs.HasKey(CharProfileKey(account));
    }

    private void LoadCharProfileForAccount(string account)
    {
        string key = CharProfileKey(account);
        if (!PlayerPrefs.HasKey(key)) return;
        string json = PlayerPrefs.GetString(key, "");
        if (string.IsNullOrEmpty(json)) return;
        try
        {
            var look = JsonUtility.FromJson<CharProfileDto>(json);
            if (look == null) return;
            charDraftLook.female = look.female;
            charDraftLook.faceId = look.faceId;
            charDraftLook.hairId = look.hairId;
            charDraftLook.coatId = look.coatId;
            charDraftLook.pantsId = look.pantsId;
            charDraftLook.shoesId = look.shoesId;
            charDraftLook.weaponId = look.weaponId;
            if (charNameInput != null && !string.IsNullOrEmpty(look.displayName))
                charNameInput.text = look.displayName;
            if (charFemaleToggle != null)
                charFemaleToggle.isOn = look.female;
            SyncSlotIndicesFromLook();
            RefreshCharCreateUi();
        }
        catch (Exception e)
        {
            Debug.LogWarning("[GameClient] 读取创角存档失败: " + e.Message);
        }
    }

    private void SyncSlotIndicesFromLook()
    {
        var cat = MakeCharCatalog.Instance;
        for (int s = 0; s < 6; s++)
        {
            var opts = cat.GetOptions(charDraftLook.female, s);
            int id = charDraftLook.GetSlot(s);
            int idx = 0;
            if (opts != null)
            {
                for (int i = 0; i < opts.Count; i++)
                {
                    if (opts[i] == id) { idx = i; break; }
                }
            }
            charSlotIndices[s] = idx;
        }
    }

    private void SaveCharProfile(string account, string displayName, MapleCharacterLook look)
    {
        if (string.IsNullOrEmpty(account)) return;
        var dto = new CharProfileDto
        {
            displayName = displayName,
            female = look.female,
            faceId = look.faceId,
            hairId = look.hairId,
            coatId = look.coatId,
            pantsId = look.pantsId,
            shoesId = look.shoesId,
            weaponId = look.weaponId
        };
        PlayerPrefs.SetString(CharProfileKey(account), JsonUtility.ToJson(dto));
        PlayerPrefs.Save();
    }

    [Serializable]
    private class CharProfileDto
    {
        public string displayName;
        public bool female;
        public int faceId;
        public int hairId;
        public int coatId;
        public int pantsId;
        public int shoesId;
        public int weaponId;
    }
}