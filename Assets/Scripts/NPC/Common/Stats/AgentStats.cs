using UnityEngine;

/// <summary>
/// Thông số chung của mọi NPC có máu (NPCAgentBase): máu, chờ anim trúng đạn trước khi chết, nhìn thấy mục tiêu, quỳ
/// đầu hàng. Lớp con: NPCStats (nghi phạm / phần NPC của đồng đội), HostageStats (con tin).
/// Asset lưu trong Assets/Scriptable Objects/NPC. Chỉ chứa thông số cấu hình, KHÔNG chứa trạng thái lúc chạy.
/// Tên trường trùng tên trường của component (Inspector dựa vào đó để ẩn trường trùng và tạo asset từ prefab).
/// Mặc định khác nhau theo loại NPC (vd. con tin yếu hơn) đặt trong constructor của lớp con.
/// </summary>
public abstract class AgentStats : ScriptableObject
{
    [Header("Health")]
    [SerializeField, Min(1f)] protected float _maxHealth = 100f;
    [Tooltip("Trúng đạn chết: chờ anim trúng đạn phát xong tối đa ngần này (giây) rồi mới phát anim chết. 0 = chết ngay.")]
    [SerializeField, Min(0f)] protected float _hitBeforeDeathMax = 2.6f;

    [Header("Target")]
    [Tooltip("Tag của người chơi (tìm mục tiêu mặc định theo tag này).")]
    [SerializeField] protected string _targetTag = "Player";

    [Header("Nhìn thấy")]
    [Tooltip("Nhìn thấy mục tiêu trong khoảng này (m).")]
    [SerializeField, Min(0f)] protected float _viewDistance = 15f;
    [SerializeField, Range(1f, 360f)] protected float _viewAngle = 120f;

    [Header("Đầu hàng")]
    [Tooltip("Chiều cao collider thân khi quỳ đầu hàng.")]
    [SerializeField, Min(0.1f)] protected float _kneelColliderHeight = 1.1f;

    public float MaxHealth => _maxHealth;
    public float HitBeforeDeathMax => _hitBeforeDeathMax;
    public string TargetTag => _targetTag;
    public float ViewDistance => _viewDistance;
    public float ViewAngle => _viewAngle;
    public float KneelColliderHeight => _kneelColliderHeight;
}
