using UnityEngine;

/// <summary>
/// 纸娃娃动作播放器：按 actions.json 的 delays 逐帧切换。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(MapleCharacterRenderer))]
public class MapleCharacterAnimator : MonoBehaviour
{
    public string currentAction = "stand1";
    public bool loop = true;
    public bool playing = true;

    /// <summary>播放倍速：1 = 正常。走路速度加成（speed&gt;100%）时同步加快，脚才不会打滑。</summary>
    public float playRate = 1f;

    /// <summary>当前帧号，只读；调试角标与验收取证用。</summary>
    public int Frame => frame;

    /// <summary>当前动作总帧数，只读。</summary>
    public int FrameCount => CharacterActionBook.Instance.FrameCount(currentAction);

    private MapleCharacterRenderer renderer;
    private MapleCharacterLook look;
    private int frame;
    private float timer;

    private void Awake()
    {
        renderer = GetComponent<MapleCharacterRenderer>();
    }

    public void Configure(MapleCharacterLook characterLook)
    {
        look = characterLook;
        if (renderer == null) renderer = GetComponent<MapleCharacterRenderer>();
        Apply();
    }

    public void Play(string action, bool shouldLoop = true)
    {
        currentAction = string.IsNullOrEmpty(action) ? "stand1" : action;
        loop = shouldLoop;
        frame = 0;
        timer = 0f;
        playing = true;
        Apply();
    }

    public void Stop()
    {
        playing = false;
    }

    private void Update()
    {
        if (!playing || renderer == null || look == null) return;
        int count = CharacterActionBook.Instance.FrameCount(currentAction);
        if (count <= 0) return;

        float delay = Mathf.Max(0.01f, CharacterActionBook.Instance.Delay(currentAction, frame) / Mathf.Max(0.05f, playRate));
        timer += Time.deltaTime;
        while (timer >= delay)
        {
            timer -= delay;
            frame++;
            if (frame >= count)
            {
                if (loop) frame = 0;
                else { frame = count - 1; playing = false; }
            }
            Apply();
            if (!playing) break;
            delay = Mathf.Max(0.01f, CharacterActionBook.Instance.Delay(currentAction, frame) / Mathf.Max(0.05f, playRate));
        }
    }

    private void Apply()
    {
        if (renderer == null || look == null) return;
        renderer.Apply(look, currentAction, frame);
    }
}
