using UnityEngine;

/// <summary>
/// Bộ thông số dùng chung cho component NPC (nghi phạm, và phần NPC của đồng đội). Máu, giáp, mũ, hệ số sát thương nhận vào
/// và sát thương mỗi viên của đồng đội cũng CHỈ nằm ở đây (Teammate_NPCStats), không có trong TeammateStats.
/// Asset lưu trong Assets/Scriptable Objects/NPC. Gán vào NPC.Stats thì đây là NGUỒN CHÍNH: lúc vào màn NPC chép
/// các giá trị này vào bản sao của nó rồi ghi lên Blackboard (AttackRange, Damage, ViewDistance...).
///
/// Chỉ chứa thông số cấu hình, KHÔNG chứa trạng thái lúc chạy (máu hiện tại, mục tiêu...): mọi NPC dùng chung một asset.
/// Tên trường trùng tên trường của NPC (Inspector của NPC dựa vào đó để ẩn trường trùng và tạo asset từ prefab).
/// </summary>
[CreateAssetMenu(menuName = "VR SWAT/NPC/NPC Stats", fileName = "NPCStats")]
public class NPCStats : AgentStats
{
    // MaxHealth, HitBeforeDeathMax, TargetTag, ViewDistance, ViewAngle, KneelColliderHeight: AgentStats.

    [Header("Health (NPC)")]
    [Tooltip("Máu hồi mỗi giây khi không bị bắn trong RegenDelay giây. 0 = không hồi.")]
    [SerializeField, Min(0f)] private float _regenPerSecond;
    [SerializeField, Min(0f)] private float _regenDelay = 5f;
    [Tooltip("Hệ số nhân sát thương nhận vào (độ khó). 0 = không mất máu.")]
    [SerializeField, Min(0f)] private float _damageTakenScale = 1f;
    [Tooltip("Áo giáp: chặn ngần này phần sát thương đạn trúng thân (nổ: một nửa).")]
    [SerializeField, Range(0f, 1f)] private float _bodyArmor;
    [Tooltip("Mũ: chặn ngần này phần sát thương đạn trúng đầu (trúng đầu x3).")]
    [SerializeField, Range(0f, 1f)] private float _helmet;
    // Xác giữ mãi (ragdoll vật lý, NPCRagdoll): không còn thời gian xóa xác.

    [Header("Target (NPC)")]
    [Tooltip("Phe Suspect: khi chọn giữa người chơi và đồng đội đang thấy, người chơi được trừ ngần này mét.")]
    [SerializeField] private float _playerPriority = 4f;
    [Tooltip("Đã có mục tiêu thì giữ ít nhất ngần này giây rồi mới đổi (không quay qua quay lại).")]
    [SerializeField, Min(0f)] private float _targetHoldTime = 1.5f;

    [Header("Combat (ghi lên Blackboard, cùng ViewDistance / ViewAngle)")]
    [SerializeField, Min(0f)] private float _attackRange = 10f;
    [SerializeField, Min(0f)] private float _damage = 10f;

    [Header("Cover (ghi lên Blackboard)")]
    [SerializeField, Min(0f)] private float _hideThreshold = 50f;
    [SerializeField, Min(0f)] private float _searchRadius = 10f;
    [SerializeField] private string _coverTag = "Cover";

    [Header("Awareness")]
    [Tooltip("Mất dấu Target quá số giây này thì thôi giao chiến, quay về tuần tra.")]
    [SerializeField, Min(0f)] private float _alertMemory = 8f;

    [Header("Cover combat")]
    [Tooltip("Số phát mỗi lần đứng dậy bắn từ chỗ nấp (random trong khoảng, gồm cả 2 đầu).")]
    [SerializeField] private Vector2Int _coverShots = new(2, 4);
    [Tooltip("Thời gian ngồi nấp (giây) giữa 2 lần đứng dậy bắn (random trong khoảng).")]
    [SerializeField] private Vector2 _coverHideTime = new(3f, 5f);
    [Tooltip("Thời gian ngồi xuống lúc mới tới chỗ nấp, đủ để anim Crouch chạy hết 1 lần rồi mới đứng dậy bắn.")]
    [SerializeField, Min(0f)] private float _crouchSettleTime = 0.6f;
    [Tooltip("Thời gian từ lúc đứng dậy tới phát bắn đầu tiên (chờ anim đứng lên).")]
    [SerializeField, Min(0f)] private float _standUpTime = 0.4f;

    [Header("Surrender")]
    [Tooltip("Giây từ lúc bắt đầu anim đầu hàng (đứng, sDropWeapon1) tới lúc súng rời tay.")]
    [SerializeField, Min(0f)] private float _dropWeaponTimeStanding = 1.5f;
    [Tooltip("Giây từ lúc bắt đầu anim đầu hàng (đang ngồi, cDropWeapon1) tới lúc súng rời tay.")]
    [SerializeField, Min(0f)] private float _dropWeaponTimeCrouching = 1.2f;

    public float RegenPerSecond => _regenPerSecond;
    public float RegenDelay => _regenDelay;
    public float DamageTakenScale => _damageTakenScale;
    public float BodyArmor => _bodyArmor;
    public float Helmet => _helmet;

    public float PlayerPriority => _playerPriority;
    public float TargetHoldTime => _targetHoldTime;

    public float AttackRange => _attackRange;
    public float Damage => _damage;

    public float HideThreshold => _hideThreshold;
    public float SearchRadius => _searchRadius;
    public string CoverTag => _coverTag;

    public float AlertMemory => _alertMemory;

    public Vector2Int CoverShots => _coverShots;
    public Vector2 CoverHideTime => _coverHideTime;
    public float CrouchSettleTime => _crouchSettleTime;
    public float StandUpTime => _standUpTime;

    public float DropWeaponTimeStanding => _dropWeaponTimeStanding;
    public float DropWeaponTimeCrouching => _dropWeaponTimeCrouching;
}
