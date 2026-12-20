using UnityEngine;

/// <summary>
/// "Tính cách" của một loại nghi phạm cho NPCMorale: morale lúc vào màn, các ngưỡng và lượng morale bị trừ / hồi.
/// Asset lưu trong Assets/Scriptable Objects/NPC (vd. tạo thêm loại nhát gan / liều lĩnh chỉ bằng một asset mới).
/// Morale hiện tại là trạng thái lúc chạy, nằm trên NPCMorale, không nằm ở đây.
/// </summary>
[CreateAssetMenu(menuName = "VR SWAT/NPC/Morale Stats", fileName = "MoraleStats")]
public class NPCMoraleStats : ScriptableObject
{
    [Header("Morale lúc vào màn")]
    [Tooltip("Morale (0-1) lúc vào màn. Thấp = nhút nhát, dễ đầu hàng; cao = liều lĩnh.")]
    [SerializeField, Range(0f, 1f)] private float _morale = 0.7f;
    [Tooltip("Bật: vào màn lấy morale ngẫu nhiên trong Start Morale (bỏ qua Morale ở trên).")]
    [SerializeField] private bool _randomStartMorale;
    [Tooltip("Khoảng morale ngẫu nhiên lúc vào màn (chỉ dùng khi bật Random Start Morale).")]
    [SerializeField] private Vector2 _startMorale = new(0.5f, 0.9f);

    [Header("Ngưỡng")]
    [Tooltip("Morale dưới mức này: chuyển sang phòng thủ (ưu tiên nấp).")]
    [SerializeField, Range(0f, 1f)] private float _defensiveBelow = 0.6f;
    [Tooltip("Morale dưới mức này: hoảng loạn, và bị hô hàng là đầu hàng.")]
    [SerializeField, Range(0f, 1f)] private float _complyBelow = 0.35f;
    [Tooltip("Độ ngẫu nhiên (+/-) khi xét đầu hàng.")]
    [SerializeField, Range(0f, 0.2f)] private float _complyJitter = 0.05f;
    [Tooltip("Morale dưới mức này và đang thấy người chơi trong AutoSurrenderDistance: tự đầu hàng. 0 = tắt.")]
    [SerializeField, Range(0f, 1f)] private float _autoSurrenderBelow = 0.1f;
    [SerializeField, Min(0f)] private float _autoSurrenderDistance = 8f;

    [Header("Áp lực (lượng morale bị trừ)")]
    [Tooltip("Mỗi lần nghe người chơi hô hàng.")]
    [SerializeField] private float _shout = 0.1f;
    [Tooltip("Hệ số nhân thêm khi bị hô lúc chưa phát hiện người chơi (bị bất ngờ).")]
    [SerializeField] private float _surpriseMultiplier = 2f;
    [Tooltip("Mỗi lần bị bắn trúng.")]
    [SerializeField] private float _wounded = 0.12f;
    [Tooltip("Cộng thêm theo % máu mất của phát bắn (vd. 0.4 x 25% máu = 0.1).")]
    [SerializeField] private float _woundedPerHealth = 0.4f;
    [Tooltip("Đạn của người chơi bay sượt qua trong NearMissRadius (bị áp chế).")]
    [SerializeField] private float _nearMiss = 0.04f;
    [SerializeField, Min(0f)] private float _nearMissRadius = 1.5f;
    [Tooltip("Lựu đạn / flashbang nổ trong bán kính ảnh hưởng.")]
    [SerializeField] private float _explosion = 0.3f;
    [Tooltip("Thấy / ở gần đồng đội bị hạ.")]
    [SerializeField] private float _allyKilled = 0.2f;
    [Tooltip("Ở gần đồng đội đầu hàng.")]
    [SerializeField] private float _allySurrendered = 0.12f;
    [SerializeField, Min(0f)] private float _allyRadius = 20f;
    [Tooltip("Hết sạch đạn (một lần).")]
    [SerializeField] private float _outOfAmmo = 0.3f;
    [Tooltip("Máu tụt dưới LowHealthRatio (một lần).")]
    [SerializeField] private float _lowHealth = 0.15f;
    [SerializeField, Range(0f, 1f)] private float _lowHealthRatio = 0.35f;

    [Header("Tuân lệnh (SWAT 4)")]
    [Tooltip("Máu dưới LowHealthRatio: cộng ngần này vào ngưỡng đầu hàng khi bị hô.")]
    [SerializeField, Range(0f, 0.5f)] private float _woundedComplyBonus = 0.15f;
    [Tooltip("Vừa nổ súng trong ngần này giây (và không bị choáng) thì phớt lờ lệnh hô.")]
    [SerializeField, Min(0f)] private float _firingIgnoreTime = 1f;

    [Header("Củng cố / hồi phục")]
    [Tooltip("Mỗi phát bắn trúng người chơi.")]
    [SerializeField] private float _hitPlayer = 0.02f;
    [Tooltip("Hồi morale mỗi giây khi yên ổn, tối đa về mức ban đầu.")]
    [SerializeField, Min(0f)] private float _recoverPerSecond = 0.01f;
    [SerializeField, Min(0f)] private float _calmDelay = 12f;

    public float Morale => _morale;
    public bool RandomStartMorale => _randomStartMorale;
    public Vector2 StartMorale => _startMorale;
    public float DefensiveBelow => _defensiveBelow;
    public float ComplyBelow => _complyBelow;
    public float ComplyJitter => _complyJitter;
    public float AutoSurrenderBelow => _autoSurrenderBelow;
    public float AutoSurrenderDistance => _autoSurrenderDistance;
    public float Shout => _shout;
    public float SurpriseMultiplier => _surpriseMultiplier;
    public float Wounded => _wounded;
    public float WoundedPerHealth => _woundedPerHealth;
    public float NearMiss => _nearMiss;
    public float NearMissRadius => _nearMissRadius;
    public float Explosion => _explosion;
    public float AllyKilled => _allyKilled;
    public float AllySurrendered => _allySurrendered;
    public float AllyRadius => _allyRadius;
    public float OutOfAmmo => _outOfAmmo;
    public float LowHealth => _lowHealth;
    public float LowHealthRatio => _lowHealthRatio;
    public float WoundedComplyBonus => _woundedComplyBonus;
    public float FiringIgnoreTime => _firingIgnoreTime;
    public float HitPlayer => _hitPlayer;
    public float RecoverPerSecond => _recoverPerSecond;
    public float CalmDelay => _calmDelay;
}
