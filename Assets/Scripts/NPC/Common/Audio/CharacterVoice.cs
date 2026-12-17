using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Events;

/// <summary>
/// Giọng nói của một nhân vật (NPC hoặc người chơi): phát câu theo NPCVoiceSet trên một AudioSource.
/// - Câu và clip lấy từ Voice Lines: loại câu → sự kiện (NPCVoiceSet) → câu có clip của giọng này.
///   Giọng chưa có clip cho câu đó thì im (không mượn giọng khác).
/// - Mỗi NPC một giọng: đặt sẵn ở _voice (đồng đội theo callsign), trống thì tự chọn giọng ít người cùng vai dùng.
/// - Ưu tiên: câu ưu tiên cao cắt câu thấp, câu thấp bị bỏ qua. Cooldown từng loại câu, pitch random nhẹ.
/// - Không lặp: câu và clip bốc kiểu "túi xáo trộn", không lặp liền.
/// - Đã chết (Death) thì khóa, không nói thêm câu nào.
/// </summary>
[DisallowMultipleComponent]
public class CharacterVoice : MonoBehaviour
{
    [SerializeField] private NPCVoiceSet _voiceSet;
    [Tooltip("Ghi đè Voice Lines của bộ giọng. Trống: dùng của bộ giọng.")]
    [SerializeField] private VRSwat.VoiceLines _lines;
    [Tooltip("Tên giọng (thư mục clip). Trống: tự chọn trong danh sách giọng của bộ giọng.")]
    [SerializeField] private string _voice;
    [Tooltip("Trống: tự tạo AudioSource ở xương đầu (Animator humanoid) hoặc trên object này.")]
    [SerializeField] private AudioSource _source;
    [SerializeField] private AudioMixerGroup _mixerGroup;

    [Header("Âm 3D")]
    [Tooltip("Tắt cho người chơi: âm 2D, nghe ngay trong đầu.")]
    [SerializeField] private bool _spatial = true;
    [Tooltip("Ghi đè các thiết lập phụ của AudioSource (priority, doppler, spread, spatializer, mixer). " +
             "Âm 3D + khoảng nghe (Min / Max Distance) LUÔN được áp, kể cả khi tắt.")]
    [SerializeField] private bool _configureSource = true;
    [Tooltip("Trong khoảng này nghe to nhất (m).")]
    [SerializeField] private float _minDistance = 1.5f;
    [Tooltip("Xa hơn khoảng này thì không nghe thấy (m). Càng lại gần càng to.")]
    [SerializeField] private float _maxDistance = 25f;
    [Tooltip("Dùng spatializer của project (Meta XR / Steam Audio...) nếu đã chọn trong Project Settings > Audio.")]
    [SerializeField] private bool _spatialize = true;

    [Header("Events")]
    [Tooltip("(loại câu, clip) mỗi khi bắt đầu nói: nhép miệng...")]
    public UnityEvent<VoiceLine, AudioClip> OnLine;

    private static readonly List<CharacterVoice> Active = new();
    private static readonly HashSet<string> Warned = new();

    private readonly Dictionary<VoiceLine, List<VRSwat.VoiceLines.Line>> _lineBags = new();
    private readonly Dictionary<VoiceLine, VRSwat.VoiceLines.Line> _lastLine = new();
    private readonly Dictionary<VRSwat.VoiceLines.Line, List<AudioClip>> _clipBags = new();
    private readonly Dictionary<VRSwat.VoiceLines.Line, AudioClip> _lastClip = new();
    private readonly List<VRSwat.VoiceLines.Line> _scratch = new();
    private readonly Dictionary<VoiceLine, float> _nextAllowed = new();
    private NPCVoiceSet.Entry _current;
    private string _picked;
    private bool _silenced;

    public NPCVoiceSet VoiceSet
    {
        get => _voiceSet;
        set
        {
            _voiceSet = value;
            _picked = null;
            ClearBags();
        }
    }

    /// <summary>Voice Lines đang dùng: của nhân vật này, không thì của bộ giọng.</summary>
    public VRSwat.VoiceLines Lines
    {
        get => _lines != null ? _lines : _voiceSet != null ? _voiceSet.Lines : null;
        set
        {
            _lines = value;
            ClearBags();
        }
    }

    /// <summary>Tên giọng đang dùng (tự chọn một lần nếu chưa đặt). Gán để cố định giọng.</summary>
    public string Voice
    {
        get
        {
            if (!string.IsNullOrEmpty(_voice)) return _voice;
            if (string.IsNullOrEmpty(_picked)) _picked = PickVoice();
            return _picked;
        }
        set
        {
            _voice = value;
            _picked = null;
            ClearBags();
        }
    }

    public AudioSource Source => _source;

    /// <summary>Đang nói một câu.</summary>
    public bool IsSpeaking => _source != null && _source.isPlaying;

    /// <summary>Loại câu đang nói (null nếu im lặng).</summary>
    public VoiceLine? CurrentLine => IsSpeaking && _current != null ? _current.Line : null;

    public float MinDistance => _minDistance;
    public float MaxDistance => _maxDistance;

    /// <summary>Âm 3D (NPC) hay 2D (người chơi).</summary>
    public bool Spatial
    {
        get => _spatial;
        set
        {
            _spatial = value;
            Configure(_source);
        }
    }

    private void Awake()
    {
        if (_source == null) _source = CreateSource();
        Configure(_source);
    }

    private void OnEnable() => Active.Add(this);

    private void OnDisable() => Active.Remove(this);

    private void Start() => _ = Voice; // chọn giọng ngay khi spawn

    /// <summary>
    /// Nói một câu loại line. Trả true nếu đã phát. Bỏ qua khi: giọng này không có clip, đang cooldown, đã chết,
    /// hoặc đang nói câu ưu tiên cao hơn.
    /// </summary>
    public bool Play(VoiceLine line)
    {
        if (_silenced || _voiceSet == null || _source == null) return false;
        NPCVoiceSet.Entry entry = _voiceSet.Get(line);
        if (entry == null) return false;
        if (_nextAllowed.TryGetValue(line, out float next) && Time.time < next) return false;

        if (IsSpeaking && _current != null)
        {
            bool higher = entry.Priority > _current.Priority;
            bool same = entry.Priority == _current.Priority && (entry.InterruptSamePriority || entry.Line != _current.Line);
            if (!higher && !same) return false;
        }

        AudioClip clip = NextClip(line, entry);
        if (line == VoiceLine.Death)
        {
            Stop(); // chết rồi thì câu đang nói cũng tắt, kể cả khi chưa có clip chết
            _silenced = true;
        }
        if (clip == null) return false;

        _source.Stop();
        _source.clip = clip;
        _source.volume = entry.Volume;
        _source.pitch = _voiceSet.BasePitchOf(Voice) * Random.Range(entry.Pitch.x, Mathf.Max(entry.Pitch.x, entry.Pitch.y));
        _source.Play();
        _current = entry;
        _nextAllowed[line] = Time.time + entry.Cooldown;
        OnLine?.Invoke(line, clip);
        return true;
    }

    /// <summary>Im lặng ngay.</summary>
    public void Stop()
    {
        if (_source != null) _source.Stop();
        _current = null;
    }

    /// <summary>Hồi sinh / tái sử dụng NPC: cho nói lại sau khi đã chết.</summary>
    public void ResetVoice()
    {
        _silenced = false;
        _nextAllowed.Clear();
        Stop();
    }

    // ---------- Nội bộ ----------

    private void ClearBags()
    {
        _lineBags.Clear();
        _lastLine.Clear();
        _clipBags.Clear();
        _lastClip.Clear();
    }

    /// <summary>Giọng cho nhân vật chưa đặt sẵn: trong các giọng đã có clip, lấy giọng ít người cùng vai dùng nhất.</summary>
    private string PickVoice()
    {
        if (_voiceSet == null) return null;
        var names = new List<string>();
        foreach (NPCVoiceSet.VoiceProfile v in _voiceSet.Voices)
            if (v != null && !string.IsNullOrEmpty(v.Name)) names.Add(v.Name);
        VRSwat.VoiceLines lines = Lines;
        if (lines != null && lines.lines != null)
        {
            List<string> recorded = names.FindAll(n => System.Array.Exists(lines.lines, l => l != null && l.HasClip(n)));
            if (recorded.Count > 0) names = recorded;
        }
        int best = int.MaxValue;
        var candidates = new List<string>();
        foreach (string n in names)
        {
            int used = 0;
            foreach (CharacterVoice other in Active)
                if (other != this && other._voiceSet == _voiceSet && (other._voice == n || other._picked == n)) used++;
            if (used < best)
            {
                best = used;
                candidates.Clear();
            }
            if (used == best) candidates.Add(n);
        }
        return candidates.Count > 0 ? candidates[Random.Range(0, candidates.Count)] : null;
    }

    /// <summary>Bốc một câu (có clip của giọng này) cho loại câu, rồi bốc một clip của câu đó. Null nếu không có.</summary>
    private AudioClip NextClip(VoiceLine line, NPCVoiceSet.Entry entry)
    {
        VRSwat.VoiceLines lines = Lines;
        string voice = Voice;
        if (lines == null || string.IsNullOrEmpty(voice)) return null;

        if (!_lineBags.TryGetValue(line, out List<VRSwat.VoiceLines.Line> bag))
            _lineBags[line] = bag = new List<VRSwat.VoiceLines.Line>();
        if (bag.Count == 0)
        {
            _scratch.Clear();
            if (entry.Events != null)
                foreach (string evt in entry.Events)
                    lines.FindEvent(evt, _scratch);
            foreach (VRSwat.VoiceLines.Line l in _scratch)
                if (l.HasClip(voice) && !bag.Contains(l)) bag.Add(l);
            if (bag.Count == 0)
            {
                if (Warned.Add($"{lines.name}/{voice}/{line}"))
                    Debug.LogWarning($"[Voice] {lines.name}: giọng {voice} chưa có clip cho câu {line}.", this);
                return null;
            }
        }
        _lastLine.TryGetValue(line, out VRSwat.VoiceLines.Line previousLine);
        VRSwat.VoiceLines.Line picked = Draw(bag, previousLine);
        _lastLine[line] = picked;

        if (!_clipBags.TryGetValue(picked, out List<AudioClip> clips))
            _clipBags[picked] = clips = new List<AudioClip>();
        if (clips.Count == 0)
            foreach (AudioClip c in picked.ClipsOf(voice))
                if (c != null) clips.Add(c);
        _lastClip.TryGetValue(picked, out AudioClip previousClip);
        AudioClip clip = Draw(clips, previousClip);
        _lastClip[picked] = clip;
        return clip;
    }

    /// <summary>Lấy ngẫu nhiên một phần tử ra khỏi túi, tránh phần tử vừa lấy lần trước.</summary>
    private static T Draw<T>(List<T> bag, T previous) where T : class
    {
        int i = Random.Range(0, bag.Count);
        if (bag.Count > 1 && bag[i] == previous) i = (i + 1) % bag.Count;
        T item = bag[i];
        bag.RemoveAt(i);
        return item;
    }

    private AudioSource CreateSource()
    {
        Transform parent = transform;
        Animator animator = GetComponentInChildren<Animator>();
        if (animator != null && animator.isHuman)
        {
            Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
            if (head != null) parent = head;
        }
        if (parent == transform && TryGetComponent(out AudioSource existing)) return existing;

        var go = new GameObject("Voice");
        go.transform.SetParent(parent, false);
        return go.AddComponent<AudioSource>();
    }

    private void Configure(AudioSource s)
    {
        if (s == null) return;
        s.playOnAwake = false;
        s.loop = false;
        if (_spatial) ApplyFalloff(s, _minDistance, _maxDistance);
        else s.spatialBlend = 0f;
        if (!_configureSource) return;
        s.dopplerLevel = 0f;
        s.spread = 0f;
        s.priority = 64; // giọng nói quan trọng hơn tiếng môi trường
        s.spatialize = _spatial && _spatialize;
        if (_mixerGroup != null) s.outputAudioMixerGroup = _mixerGroup;
    }

    /// <summary>
    /// Âm 3D theo khoảng cách: to nhất trong minDistance, nhỏ dần khi ra xa (kiểu 1/d như ngoài đời) và về 0 đúng tại
    /// maxDistance; xa hơn thì im hẳn. (Rolloff Logarithmic của Unity KHÔNG tắt tiếng ngoài Max Distance mà giữ
    /// nguyên mức minDistance / maxDistance, nên không dùng.)
    /// </summary>
    public static void ApplyFalloff(AudioSource s, float minDistance, float maxDistance)
    {
        if (s == null) return;
        minDistance = Mathf.Max(0.1f, minDistance);
        maxDistance = Mathf.Max(minDistance + 0.1f, maxDistance);
        s.spatialBlend = 1f; // 3D: 2D thì nghe như nhau ở mọi nơi
        s.minDistance = minDistance;
        s.maxDistance = maxDistance;
        s.rolloffMode = AudioRolloffMode.Custom;
        s.SetCustomCurve(AudioSourceCurveType.CustomRolloff, FalloffCurve(minDistance / maxDistance));
    }

    /// <summary>Đường âm lượng theo khoảng cách chuẩn hóa x = d / maxDistance (0..1): 1 khi x ≤ x0, 0 tại x = 1.</summary>
    private static AnimationCurve FalloffCurve(float x0)
    {
        const int steps = 16;
        var keys = new Keyframe[steps + 2];
        keys[0] = new Keyframe(0f, 1f);
        for (int i = 0; i <= steps; i++)
        {
            // Dồn mẫu về phía gần (đường dốc nhất ở đó).
            float t = (float)i / steps;
            float x = Mathf.Lerp(x0, 1f, t * t);
            float v = (x0 / x - x0) / (1f - x0); // 1/d dịch xuống để chạm 0 tại maxDistance
            keys[i + 1] = new Keyframe(x, Mathf.Clamp01(v));
        }
        // Tiếp tuyến tuyến tính giữa các mẫu: không vọt quá 1 hay xuống dưới 0.
        for (int i = 0; i < keys.Length; i++)
        {
            if (i > 0) keys[i].inTangent = Slope(keys[i - 1], keys[i]);
            if (i < keys.Length - 1) keys[i].outTangent = Slope(keys[i], keys[i + 1]);
        }
        return new AnimationCurve(keys);
    }

    private static float Slope(Keyframe a, Keyframe b)
    {
        float dx = b.time - a.time;
        return dx > 1e-5f ? (b.value - a.value) / dx : 0f;
    }

    private void OnValidate()
    {
        _minDistance = Mathf.Max(0.1f, _minDistance);
        _maxDistance = Mathf.Max(_minDistance + 0.1f, _maxDistance);
        if (Application.isPlaying && _source != null) Configure(_source); // chỉnh trong Play Mode áp ngay
        if (Application.isPlaying) ClearBags(); // đổi Voice Lines / biến thể trong Play Mode thì nạp lại túi
    }
}
