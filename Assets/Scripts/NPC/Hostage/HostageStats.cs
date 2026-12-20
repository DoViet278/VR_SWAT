using UnityEngine;

/// <summary>
/// Bộ thông số dùng chung cho con tin (component Hostage): máu, sợ hãi, kêu cứu, đầu hàng, còng, phản ứng tiếng súng.
/// Asset lưu trong Assets/Scriptable Objects/NPC. Target / WayPoints / giọng nói là riêng từng con tin, vẫn nằm trên Hostage.
/// </summary>
[CreateAssetMenu(menuName = "VR SWAT/NPC/Hostage Stats", fileName = "HostageStats")]
public class HostageStats : AgentStats
{
    // MaxHealth, HitBeforeDeathMax, TargetTag, ViewDistance, ViewAngle, KneelColliderHeight: AgentStats.
    // Mặc định riêng của con tin (yếu hơn, nhìn rộng hơn nghi phạm).
    public HostageStats()
    {
        _maxHealth = 50f;
        _viewDistance = 12f;
        _viewAngle = 140f;
    }

    [Header("Sợ hãi")]
    [Tooltip("Người chơi lại gần trong khoảng này thì biết ngay, kể cả sau lưng.")]
    [SerializeField, Min(0f)] private float _senseDistance = 3f;
    [Tooltip("Mất dấu người chơi bao lâu (giây) thì hết sợ.")]
    [SerializeField, Min(0f)] private float _scaredMemory = 6f;
    [Tooltip("Tốc độ quay mặt về phía người chơi khi sợ (độ/giây).")]
    [SerializeField, Min(0f)] private float _faceThreatSpeed = 120f;

    [Header("Kêu cứu")]
    [SerializeField] private bool _callForHelp = true;
    [Tooltip("Khoảng nghỉ giữa 2 lần kêu cứu (giây, random trong khoảng).")]
    [SerializeField] private Vector2 _helpInterval = new(8f, 15f);
    [Tooltip("Thời gian một lần kêu cứu (giây), khớp với anim CallHelp.")]
    [SerializeField, Min(0f)] private float _callForHelpDuration = 4f;

    [Header("Đầu hàng")]
    [Tooltip("Số lần người chơi hô thì con tin giơ tay.")]
    [SerializeField, Min(1)] private int _shoutsToComply = 1;
    [Tooltip("Số lần cần hô random trong ShoutsToComply..giá trị này. Nhỏ hơn ShoutsToComply = cố định.")]
    [SerializeField, Min(1)] private int _shoutsToComplyMax = 3;
    [Tooltip("Nhìn thấy người chơi liên tục bao lâu thì tự giơ tay (giây). 0 = chỉ giơ tay khi bị hô.")]
    [SerializeField, Min(0f)] private float _autoComplyTime;

    [Header("Còng")]
    [Tooltip("Còng xong bao lâu (giây) thì chạy anim cuffedFlinchGrenade. 0 = ngay; số âm = không chạy.")]
    [SerializeField] private float _cuffFlinchDelay = 0.6f;

    [Header("Phản ứng tiếng súng / nổ (NPCHearing)")]
    [Tooltip("Nghe súng / nổ mà chưa thấy cảnh sát thì chạy ra xa nguồn tiếng.")]
    [SerializeField] private bool _fleeFromGunfire = true;
    [Tooltip("Tiếng súng / nổ trong khoảng này (m) thì bỏ chạy (xa hơn CowerRadius).")]
    [SerializeField, Min(0f)] private float _fleeHearRadius = 15f;
    [Tooltip("Chạy tới chỗ cách nguồn tiếng ít nhất ngần này (m), ưu tiên chỗ khuất.")]
    [SerializeField, Min(0f)] private float _fleeDistance = 8f;
    [Tooltip("Chỉ chạy vì tiếng nghe trong ngần này giây trở lại.")]
    [SerializeField, Min(0f)] private float _fleeMemory = 4f;
    [Tooltip("Súng nổ trong khoảng này (m): ngồi ôm đầu tại chỗ thay vì chạy.")]
    [SerializeField, Min(0f)] private float _cowerRadius = 5f;
    [Tooltip("Vụ nổ trong khoảng này (m): ngồi ôm đầu.")]
    [SerializeField, Min(0f)] private float _explosionCowerRadius = 10f;
    [Tooltip("Ngồi ôm đầu tới khi yên ngần này giây.")]
    [SerializeField, Min(0f)] private float _cowerQuietTime = 3f;
    [Tooltip("Chạy tới chỗ khuất rồi thì nấp ngần này giây; thấy cảnh sát thì thôi.")]
    [SerializeField, Min(0f)] private float _hideAfterFleeTime = 30f;

    [Header("Giọng nói")]
    [Tooltip("Đang sợ: rên / kêu lại sau mỗi khoảng này (giây, random trong khoảng).")]
    [SerializeField] private Vector2 _scaredVoiceInterval = new(5f, 9f);

    public float SenseDistance => _senseDistance;
    public float ScaredMemory => _scaredMemory;
    public float FaceThreatSpeed => _faceThreatSpeed;
    public bool CallForHelp => _callForHelp;
    public Vector2 HelpInterval => _helpInterval;
    public float CallForHelpDuration => _callForHelpDuration;
    public int ShoutsToComply => _shoutsToComply;
    public int ShoutsToComplyMax => _shoutsToComplyMax;
    public float AutoComplyTime => _autoComplyTime;
    public float CuffFlinchDelay => _cuffFlinchDelay;
    public bool FleeFromGunfire => _fleeFromGunfire;
    public float FleeHearRadius => _fleeHearRadius;
    public float FleeDistance => _fleeDistance;
    public float FleeMemory => _fleeMemory;
    public float CowerRadius => _cowerRadius;
    public float ExplosionCowerRadius => _explosionCowerRadius;
    public float CowerQuietTime => _cowerQuietTime;
    public float HideAfterFleeTime => _hideAfterFleeTime;
    public Vector2 ScaredVoiceInterval => _scaredVoiceInterval;
}
