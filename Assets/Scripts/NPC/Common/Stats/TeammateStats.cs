using UnityEngine;

/// <summary>
/// Bộ thông số dùng chung cho đồng đội (component Teammate): máu / giáp, đội hình, giao chiến, luật nổ súng, clear phòng,
/// phá khóa, còng, hô hàng. Asset lưu trong Assets/Scriptable Objects/NPC.
/// Thông số riêng từng người (Slot, CallSign, đi theo người chơi lúc vào màn, bất tử, giọng nói, ô test) vẫn nằm trên Teammate.
/// </summary>
[CreateAssetMenu(menuName = "VR SWAT/NPC/Teammate Stats", fileName = "TeammateStats")]
public class TeammateStats : ScriptableObject
{
    [Header("Máu / giáp (ghi đè NPC lúc vào màn)")]
    [SerializeField, Min(1f)] private float _maxHealth = 150f;
    [Tooltip("Áo giáp SWAT: chặn ngần này phần sát thương đạn trúng thân (nổ: một nửa).")]
    [SerializeField, Range(0f, 1f)] private float _bodyArmor = 0.5f;
    [Tooltip("Mũ chống đạn: chặn ngần này phần sát thương đạn trúng đầu.")]
    [SerializeField, Range(0f, 1f)] private float _helmet = 0.35f;
    [Tooltip("Nhân sát thương nhận vào (độ khó, 1 = bình thường).")]
    [SerializeField, Min(0f)] private float _damageScale = 1f;
    [Tooltip("Máu dưới tỉ lệ này: lùi về sau lưng người chơi thay vì đứng bắn.")]
    [SerializeField, Range(0f, 1f)] private float _lowHealthRatio = 0.25f;

    [Header("Đi theo người chơi")]
    [Tooltip("Người đứng sát người chơi cách người chơi ngần này (m).")]
    [SerializeField, Min(0f)] private float _followDistance = 1.5f;
    [Tooltip("Hai đồng đội đi hàng một cách nhau ngần này (m).")]
    [SerializeField, Min(0f)] private float _fileSpacing = 1.3f;
    [Tooltip("Cover Me: người đi trước cách người chơi ngần này (m).")]
    [SerializeField, Min(0f)] private float _pointDistance = 1.8f;
    [Tooltip("Xa chỗ đứng hơn mức này thì chạy.")]
    [SerializeField, Min(0f)] private float _runDistance = 5f;

    [Header("Giao chiến")]
    [Tooltip("Chĩa súng vào nghi phạm đe dọa ngần này giây (phản xạ) rồi mới bắn nếu nó chưa đầu hàng. Đồng đội không hô hàng.")]
    [SerializeField, Min(0f)] private float _shoutWait = 0.5f;
    [Tooltip("Không dùng: đồng đội không hô hàng (chỉ người chơi hô).")]
    [SerializeField, Min(0f)] private float _shoutCooldown = 2f;
    [Tooltip("Số viên mỗi loạt (gồm cả 2 đầu).")]
    [SerializeField] private Vector2Int _burst = new(2, 3);
    [SerializeField, Min(0.01f)] private float _fireInterval = 0.12f;
    [Tooltip("Nghỉ giữa 2 loạt (giây).")]
    [SerializeField] private Vector2 _burstPause = new(0.4f, 0.8f);
    [SerializeField, Range(0f, 1f)] private float _accuracy = 0.85f;
    [SerializeField, Min(0f)] private float _damage = 35f;
    [Tooltip("Bán kính 'ống' kiểm tra đường đạn (m): người chơi / đồng đội trong ống thì không bắn.")]
    [SerializeField, Min(0f)] private float _safetyRadius = 0.3f;
    [Tooltip("Đường đạn bị chắn bởi người chơi / đồng đội: bước ngang ngần này mét.")]
    [SerializeField, Min(0f)] private float _sideStep = 1f;

    [Header("Luật nổ súng")]
    [Tooltip("Chỉ bắn nghi phạm chưa đầu hàng có mức đe dọa >= mức này.")]
    [SerializeField] private ThreatLevel _fireAtThreat = ThreatLevel.Medium;
    [Tooltip("Nghi phạm nổ súng trong ngần này giây trước thì vẫn coi là đe dọa cao.")]
    [SerializeField, Min(0f)] private float _recentFireMemory = 3f;
    [Tooltip("Không dùng: đồng đội không hô hàng (chỉ người chơi hô).")]
    [SerializeField, Min(0f)] private float _reShoutInterval = 3f;

    [Header("Clear phòng")]
    [Tooltip("Chĩa súng vào mỗi góc ngần này giây (sau khi đã quay tới).")]
    [SerializeField, Min(0f)] private float _cornerDwell = 0.6f;
    [Tooltip("Tối đa bao nhiêu góc mỗi người (ngoài điểm cuối nhìn vào giữa phòng).")]
    [SerializeField, Range(1, 5)] private int _maxCorners = 3;

    [Header("Phá khóa")]
    [Tooltip("Ngồi phá khóa ngần này giây thì cửa hết khóa.")]
    [SerializeField, Min(0f)] private float _pickLockTime = 5f;
    [Tooltip("Hiện thanh tiến trình (UnlockProgressBar trong scene) khi phá khóa.")]
    [SerializeField] private bool _showPickProgress = true;

    [Header("Canh nghi phạm")]
    [Tooltip("Đứng cách nghi phạm đã đầu hàng trong khoảng này (m).")]
    [SerializeField] private Vector2 _guardDistance = new(2f, 3f);

    [Header("Còng / soi gương")]
    [Tooltip("Còng một người mất ngần này giây (random trong khoảng).")]
    [SerializeField] private Vector2 _restrainTime = new(2f, 3f);
    [Tooltip("Soi gương dưới khe cửa ngần này giây rồi báo.")]
    [SerializeField, Min(0f)] private float _mirrorTime = 2f;

    [Header("Hô hàng / choáng")]
    [Tooltip("Không dùng: đồng đội không hô hàng (chỉ người chơi hô).")]
    [SerializeField, Min(0f)] private float _shoutRadius = 12f;
    [Tooltip("Không dùng: đồng đội không hô hàng (chỉ người chơi hô).")]
    [SerializeField, Min(0f)] private float _shoutThroughWallsRadius = 4f;
    [Tooltip("Giảm cường độ choáng của flashbang (0 = như dân thường, 1 = miễn nhiễm).")]
    [SerializeField, Range(0f, 1f)] private float _flashResistance = 0.6f;

    [Header("Giọng nói")]
    [Tooltip("Khoảng nghỉ tối thiểu giữa 2 lần kêu trúng đạn (giây).")]
    [SerializeField, Min(0f)] private float _hitVoiceCooldown = 3f;

    public float MaxHealth => _maxHealth;
    public float BodyArmor => _bodyArmor;
    public float Helmet => _helmet;
    public float DamageScale => _damageScale;
    public float LowHealthRatio => _lowHealthRatio;
    public float FollowDistance => _followDistance;
    public float FileSpacing => _fileSpacing;
    public float PointDistance => _pointDistance;
    public float RunDistance => _runDistance;
    public float ShoutWait => _shoutWait;
    public float ShoutCooldown => _shoutCooldown;
    public Vector2Int Burst => _burst;
    public float FireInterval => _fireInterval;
    public Vector2 BurstPause => _burstPause;
    public float Accuracy => _accuracy;
    public float Damage => _damage;
    public float SafetyRadius => _safetyRadius;
    public float SideStep => _sideStep;
    public ThreatLevel FireAtThreat => _fireAtThreat;
    public float RecentFireMemory => _recentFireMemory;
    public float ReShoutInterval => _reShoutInterval;
    public float CornerDwell => _cornerDwell;
    public int MaxCorners => _maxCorners;
    public float PickLockTime => _pickLockTime;
    public bool ShowPickProgress => _showPickProgress;
    public Vector2 GuardDistance => _guardDistance;
    public Vector2 RestrainTime => _restrainTime;
    public float MirrorTime => _mirrorTime;
    public float ShoutRadius => _shoutRadius;
    public float ShoutThroughWallsRadius => _shoutThroughWallsRadius;
    public float FlashResistance => _flashResistance;
    public float HitVoiceCooldown => _hitVoiceCooldown;
}
