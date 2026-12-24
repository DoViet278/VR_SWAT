using UnityEngine;

/// <summary>Kiểu đi, quyết định tiếng bước chân to hay nhỏ và nghi phạm nghe được bao xa.</summary>
public enum FootstepGait
{
    /// <summary>Đi khom, hoặc người chơi đẩy cần nhẹ để rón rén.</summary>
    Quiet,
    Walk,
    Run,
}

/// <summary>
/// Tiếng bước chân dùng chung cho NPC (NPCFootsteps) và người chơi (PlayerFootsteps): clip, âm lượng, khoảng nghe.
/// Đặt trong Resources (Assets/Audios/NPC/Resources/Footsteps) để không phải kéo tham chiếu vào từng prefab.
/// Thay tiếng: kéo clip khác vào Clips. Tạo lại asset: menu Tools > VR SWAT > NPC > Setup Footsteps.
/// </summary>
[CreateAssetMenu(menuName = "VR SWAT/Footstep Set", fileName = "Footsteps")]
public class NPCFootstepSet : ScriptableObject
{
    public const string ResourcePath = "Footsteps";

    [System.Serializable]
    public struct GaitSettings
    {
        [Range(0f, 1f)] public float Volume;
        [Tooltip("Nghi phạm nghe được bước chân của người chơi / đồng đội trong ngần này mét (tường, cửa làm ngắn lại). 0 = không nghe.")]
        public float HearingRadius;
    }

    [Tooltip("Mỗi bước lấy ngẫu nhiên một clip, không lặp liền.")]
    [SerializeField] private AudioClip[] _clips;
    [SerializeField] private GaitSettings _quiet = new() { Volume = 0.12f, HearingRadius = 1.5f };
    [SerializeField] private GaitSettings _walk = new() { Volume = 0.4f, HearingRadius = 5f };
    [SerializeField] private GaitSettings _run = new() { Volume = 0.75f, HearingRadius = 9f };

    [Header("Người chơi nghe thấy")]
    [Tooltip("Trong khoảng này nghe to nhất (m).")]
    [SerializeField] private float _minDistance = 1.5f;
    [Tooltip("Xa hơn khoảng này thì không nghe thấy (m).")]
    [SerializeField] private float _maxDistance = 14f;
    [Tooltip("Nhân âm lượng bước chân của chính người chơi.")]
    [SerializeField, Range(0f, 1f)] private float _playerVolume = 0.5f;
    [Tooltip("Pitch ngẫu nhiên quanh 1.")]
    [SerializeField, Range(0f, 0.3f)] private float _pitchJitter = 0.08f;

    private static NPCFootstepSet s_Instance;
    private int _lastClip = -1;

    /// <summary>Bộ tiếng dùng chung. Thiếu asset thì dùng thông số mặc định: không có tiếng nhưng nghi phạm vẫn nghe được.</summary>
    public static NPCFootstepSet Instance
    {
        get
        {
            if (s_Instance != null) return s_Instance;
            s_Instance = Resources.Load<NPCFootstepSet>(ResourcePath);
            if (s_Instance != null) return s_Instance;
            Debug.LogWarning($"[Footsteps] Không tìm thấy Resources/{ResourcePath}: bước chân không có tiếng.");
            return s_Instance = CreateInstance<NPCFootstepSet>();
        }
    }

    public int ClipCount => _clips != null ? _clips.Length : 0;
    public float PlayerVolume => _playerVolume;
    public float MaxDistance => _maxDistance;

    public GaitSettings Of(FootstepGait gait) => gait switch
    {
        FootstepGait.Quiet => _quiet,
        FootstepGait.Run => _run,
        _ => _walk,
    };

    /// <summary>AudioSource 3D cho bước chân, là con của owner (không đụng AudioSource có sẵn).</summary>
    public AudioSource CreateSource(Transform owner)
    {
        var go = new GameObject("Footsteps");
        go.transform.SetParent(owner, false);
        AudioSource s = go.AddComponent<AudioSource>();
        s.playOnAwake = false;
        s.dopplerLevel = 0f;
        s.priority = 160; // nhường giọng nói, tiếng súng
        CharacterVoice.ApplyFalloff(s, _minDistance, _maxDistance);
        return s;
    }

    /// <summary>Phát một bước chân tại point. Ngoài khoảng nghe thì bỏ qua; sau tường / cửa đóng thì nhỏ lại. Trả true nếu có phát.</summary>
    public bool Play(AudioSource source, Vector3 point, FootstepGait gait, float volumeScale = 1f)
    {
        if (source == null || ClipCount == 0) return false;
        Transform ear = PlayerRig.Head;
        if (ear == null || Vector3.Distance(ear.position, point) > _maxDistance) return false;

        int i = Random.Range(0, _clips.Length);
        if (i == _lastClip) i = (i + 1) % _clips.Length;
        _lastClip = i;
        if (_clips[i] == null) return false;

        GameObject player = PlayerRig.Player;
        float through = NPCSoundOcclusion.Loudness(point + Vector3.up * 0.1f, ear.position,
            player != null ? player.transform : null, source.transform.parent);
        source.transform.position = point;
        source.pitch = 1f + Random.Range(-_pitchJitter, _pitchJitter);
        source.PlayOneShot(_clips[i], Of(gait).Volume * volumeScale * through);
        return true;
    }
}
