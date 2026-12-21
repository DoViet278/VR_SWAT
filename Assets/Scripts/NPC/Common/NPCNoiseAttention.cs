using UnityEngine;

/// <summary>
/// Chú ý tiếng nguy hiểm (súng, bom / flash nổ, phá cửa: NPCHearing.AnyHeard): đứng yên thì quay mặt về hướng đó vài giây
/// (NPCLocomotion.Attend). Đang đi thì vẫn quay theo hướng đi; node tuần tra tự dừng lại để nhìn.
/// - Nổ / phá cửa nhìn lâu hơn tiếng súng và không bị tiếng súng ngay sau đó kéo đi chỗ khác.
/// - Súng nổ liên tiếp từ cùng một phía chỉ kéo dài thời gian nhìn, không quay đi quay lại.
/// - Phe địch / người lạ bắn: nhìn về chỗ người bắn.
/// - Phe mình bắn (đồng đội / người chơi với Teammate; nghi phạm khác với nghi phạm): nhìn về phía người đó đang bắn
///   (hướng mặt / hướng camera), không quay sang nhìn chính người bắn.
/// - Không giành hướng nhìn khi đang có việc riêng (NPCAgentBase.MayAttendNoise, từng loại tự trả lời): nghi phạm đang thấy mục tiêu; đồng đội đang giao chiến / canh nghi phạm /
///   đang làm lệnh (trừ Follow hoặc lệnh đã xong); con tin đã chết / đầu hàng / bị giữ. Đang chú ý mà hết được phép thì thôi.
/// - Con tin đang đứng sợ (state Scared, không có clip quay): bước chân quay về tiếng súng (NPCStepTurn). Súng nổ gần (FleeHearRadius)
///   thì Hostage tự bỏ chạy ra xa, hướng đi đè lên hướng nhìn.
/// NPC (cả Teammate) và Hostage tự thêm lúc Awake.
/// </summary>
[DisallowMultipleComponent]
public class NPCNoiseAttention : MonoBehaviour
{
    [Tooltip("Quay mặt về hướng tiếng súng trong ngần này giây (mỗi phát mới tính lại).")]
    [SerializeField] private float _duration = 3f;
    [Tooltip("Quay mặt về chỗ nổ (lựu đạn, flash) / cửa vừa bị phá trong ngần này giây.")]
    [SerializeField] private float _blastDuration = 4f;
    [Tooltip("Vừa nghe nổ / phá cửa thì trong ngần này giây tiếng súng ở hướng khác không kéo mắt đi.")]
    [SerializeField] private float _blastFocus = 1.5f;
    [Tooltip("Phe mình bắn: nhìn tới điểm cách người bắn ngần này m theo hướng người đó bắn.")]
    [SerializeField] private float _friendlyLookDistance = 8f;
    [Tooltip("Con tin đang đứng sợ (state Scared): tốc độ xoay thân về tiếng súng (độ/giây).")]
    [SerializeField] private float _scaredTurnSpeed = 120f;
    [SerializeField] private bool _log;

    private const string ScaredState = "Scared";
    private const float SameDirection = 25f; // độ

    private NPC _npc;
    private Animator _animator;
    private NPCAgentBase _agent;
    private bool _hasScaredState; // controller có state Scared (con tin)
    private NPCLocomotion _locomotion;

    /// <summary>Số lần đã quay về tiếng súng (test / debug).</summary>
    public int AttentionCount { get; private set; }

    /// <summary>Điểm chú ý gần nhất.</summary>
    public Vector3 LastPoint { get; private set; }

    public float LastTime { get; private set; } = float.NegativeInfinity;

    /// <summary>Loại tiếng động gần nhất đã quay về.</summary>
    public NoiseType LastType { get; private set; }

    public bool IsAttending => _locomotion != null && _locomotion.HasAttention;

    private void Awake()
    {
        _npc = GetComponent<NPC>();
        _agent = GetComponent<NPCAgentBase>();
        _locomotion = GetComponent<NPCLocomotion>();
        _animator = GetComponent<Animator>();
    }

    private void Start() =>
        _hasScaredState = _animator != null && _animator.HasState(0, Animator.StringToHash(ScaredState));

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
        if (_hasScaredState) TurnWhileScared();
    }

    /// <summary>
    /// Con tin đang ở state Scared (đứng sợ tại chỗ, không có clip quay nên NPCLocomotion không xoay): bước chân quay
    /// về hướng tiếng súng.
    /// </summary>
    private void TurnWhileScared()
    {
        if (_animator.IsInTransition(0) || !_animator.GetCurrentAnimatorStateInfo(0).IsName(ScaredState)) return;
        NPCStepTurn.Of(gameObject).Face(_locomotion.AttentionPoint - transform.position, _scaredTurnSpeed, 20f);
    }

    private void OnHeard(NPCHearing hearing, HeardNoise noise)
    {
        if (hearing == null || hearing.gameObject != gameObject || !noise.IsViolent) return;
        if (_locomotion == null || !Allowed()) return;
        bool blast = noise.Type != NoiseType.Gunshot;
        Vector3 point = PointFor(noise);
        if (_locomotion.HasAttention)
        {
            if (!blast && LastType != NoiseType.Gunshot && Time.time - LastTime < _blastFocus) return;
            // Vẫn phía đó: nhìn tiếp chỗ cũ, chỉ gia hạn.
            if (!blast && LastType == NoiseType.Gunshot && Vector3.Angle(Flat(point), Flat(LastPoint)) < SameDirection) point = LastPoint;
        }
        _locomotion.Attend(point, blast ? _blastDuration : _duration);
        AttentionCount++;
        LastPoint = point;
        LastTime = Time.time;
        LastType = noise.Type;
        if (_log) Debug.Log($"[Attention] {name}: quay về tiếng {noise.Type} ({point}).", this);
    }

    private Vector3 Flat(Vector3 point)
    {
        Vector3 d = point - transform.position;
        d.y = 0f;
        return d;
    }

    private bool Allowed() => _agent != null && _agent.MayAttendNoise;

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
        if (source.GetComponentInParent<NPCAgentBase>() != null || !_npc.IsPolice) return false;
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
