using UnityEngine;

/// <summary>
/// Chú ý tiếng súng: nghe Gunshot (NPCHearing.AnyHeard) thì đứng yên quay mặt về hướng tiếng súng trong Duration giây
/// (NPCLocomotion.Attend; đang đi vẫn quay theo hướng đi).
/// - Phe địch / người lạ bắn: nhìn về chỗ người bắn.
/// - Phe mình bắn (đồng đội / người chơi với Teammate; nghi phạm khác với nghi phạm): nhìn về phía người đó đang bắn
///   (hướng mặt / hướng camera), không quay sang nhìn chính người bắn.
/// - Không giành hướng nhìn khi đang có việc riêng: nghi phạm đang thấy mục tiêu; đồng đội đang giao chiến / canh nghi phạm /
///   đang làm lệnh (trừ Follow hoặc lệnh đã xong); con tin đã chết / đầu hàng / bị giữ. Đang chú ý mà hết được phép thì thôi.
/// - Con tin đang đứng sợ (state Scared, không có clip quay): xoay thân từ từ về tiếng súng. Súng nổ gần (FleeHearRadius)
///   thì Hostage tự bỏ chạy ra xa, hướng đi đè lên hướng nhìn.
/// NPC (cả Teammate) và Hostage tự thêm lúc Awake.
/// </summary>
[DisallowMultipleComponent]
public class NPCNoiseAttention : MonoBehaviour
{
    [Tooltip("Quay mặt về hướng tiếng súng trong ngần này giây (mỗi phát mới tính lại).")]
    [SerializeField] private float _duration = 3f;
    [Tooltip("Phe mình bắn: nhìn tới điểm cách người bắn ngần này m theo hướng người đó bắn.")]
    [SerializeField] private float _friendlyLookDistance = 8f;
    [Tooltip("Con tin đang đứng sợ (state Scared): tốc độ xoay thân về tiếng súng (độ/giây).")]
    [SerializeField] private float _scaredTurnSpeed = 120f;
    [SerializeField] private bool _log;

    private const string ScaredState = "Scared";

    private NPC _npc;
    private Animator _animator;
    private Teammate _mate;
    private Hostage _hostage;
    private NPCLocomotion _locomotion;

    /// <summary>Số lần đã quay về tiếng súng (test / debug).</summary>
    public int AttentionCount { get; private set; }

    /// <summary>Điểm chú ý gần nhất.</summary>
    public Vector3 LastPoint { get; private set; }

    public float LastTime { get; private set; } = float.NegativeInfinity;

    public bool IsAttending => _locomotion != null && _locomotion.HasAttention;

    private void Awake()
    {
        _npc = GetComponent<NPC>();
        _mate = GetComponent<Teammate>();
        _hostage = GetComponent<Hostage>();
        _locomotion = GetComponent<NPCLocomotion>();
        _animator = GetComponent<Animator>();
    }

    private void OnEnable() => NPCHearing.AnyHeard += OnHeard;

    private void OnDisable()
    {
        NPCHearing.AnyHeard -= OnHeard;
        if (_locomotion != null) _locomotion.ClearAttention();
    }

    private void Update()
    {
        if (_locomotion == null || !_locomotion.HasAttention) return;
        if (!Allowed())
        {
            _locomotion.ClearAttention();
            return;
        }
        if (_hostage != null) TurnWhileScared();
    }

    /// <summary>
    /// Con tin đang ở state Scared (đứng sợ tại chỗ, không có clip quay nên NPCLocomotion không xoay): xoay thân từ từ
    /// về hướng tiếng súng.
    /// </summary>
    private void TurnWhileScared()
    {
        if (_animator == null && !TryGetComponent(out _animator)) return;
        if (_animator.IsInTransition(0) || !_animator.GetCurrentAnimatorStateInfo(0).IsName(ScaredState)) return;
        Vector3 d = _locomotion.AttentionPoint - transform.position;
        d.y = 0f;
        if (d.sqrMagnitude < 0.0001f) return;
        transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(d), _scaredTurnSpeed * Time.deltaTime);
    }

    private void OnHeard(NPCHearing hearing, HeardNoise noise)
    {
        if (hearing == null || hearing.gameObject != gameObject || noise.Type != NoiseType.Gunshot) return;
        if (_locomotion == null || !Allowed()) return;
        Vector3 point = PointFor(noise);
        _locomotion.Attend(point, _duration);
        AttentionCount++;
        LastPoint = point;
        LastTime = Time.time;
        if (_log) Debug.Log($"[Attention] {name}: quay về tiếng súng ({point}).", this);
    }

    private bool Allowed()
    {
        if (_hostage != null) return !_hostage.IsDead && !_hostage.IsSurrendered && !_hostage.IsHeld;
        if (_npc == null || _npc.IsDead || _npc.IsSurrendered) return false;
        if (_mate != null)
            return !_mate.HasEnemyTarget && !_mate.HasGuardTarget
                   && (_mate.Order == TeammateOrder.Follow || _mate.IsOrderFinished);
        return !_npc.CanSeeTarget; // nghi phạm đang thấy mục tiêu: nhánh giao chiến lo hướng nhìn
    }

    /// <summary>Người bắn cùng phe thì nhìn theo hướng họ bắn, không thì nhìn về chỗ người bắn.</summary>
    private Vector3 PointFor(HeardNoise noise)
    {
        if (!TryGetFriendlyAim(noise.Source, out Vector3 dir)) return noise.Position;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.0001f) return noise.Position;
        return noise.Position + dir.normalized * _friendlyLookDistance;
    }

    private bool TryGetFriendlyAim(GameObject source, out Vector3 dir)
    {
        dir = default;
        if (source == null || _npc == null) return false;
        NPC shooter = source.GetComponentInParent<NPC>();
        if (shooter != null)
        {
            if (shooter.Team != _npc.Team) return false;
            dir = shooter.transform.forward;
            return true;
        }
        if (source.GetComponentInParent<Hostage>() != null || !_npc.IsPolice) return false;
        // Không phải NPC / con tin: người chơi (súng người chơi báo tiếng với nguồn là gốc rig).
        Camera cam = Camera.main;
        dir = cam != null ? cam.transform.forward : source.transform.forward;
        return true;
    }

    public static void Ensure(GameObject go)
    {
        if (go != null && !go.TryGetComponent(out NPCNoiseAttention _)) go.AddComponent<NPCNoiseAttention>();
    }
}
