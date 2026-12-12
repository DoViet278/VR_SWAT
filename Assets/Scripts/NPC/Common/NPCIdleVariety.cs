using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Idle ngẫu nhiên khi đứng im (Enemy, Teammate, Hostage): NPC đứng yên thảnh thơi liền một khoảng ngẫu nhiên
/// (Interval) thì phát ngẫu nhiên một state IdleFidget0..N trong Base Layer (nhìn quanh, kiểm tra súng, gãi đầu, đổi chân...),
/// không lặp lại cái vừa phát. Hết clip tự về Locomotion (transition trong controller), rồi đếm lại.
/// - Chỉ phát khi thật sự rảnh: đang ở state Locomotion (đứng, không ngồi), không đi / quay / né đường, agent không còn
///   đường phải đi, không ngắm súng / thay đạn / ném bom; nghi phạm không giao chiến; đồng đội không có địch / không canh
///   nghi phạm; con tin không sợ hãi / bị bắt giữ; chưa đầu hàng / chết; không phải quay mặt nhiều về hướng nhìn.
/// - Đang phát mà hết rảnh (phải đi, giao chiến, bị bắn, ngắm súng...) thì cắt ngay, chuyển mượt về Locomotion.
/// Controller không có state IdleFidget thì component không làm gì. Dựng state bằng Tools > VR SWAT > NPC > Setup Random Idles.
/// NPC.Awake / Hostage.Awake tự gắn component này.
/// </summary>
[DisallowMultipleComponent]
public class NPCIdleVariety : MonoBehaviour
{
    private const int MaxStates = 10;
    private static readonly int LocomotionHash = Animator.StringToHash("Locomotion");
    private static readonly int MoveXHash = Animator.StringToHash("MoveX");
    private static readonly int MoveYHash = Animator.StringToHash("MoveY");
    private static readonly int CrouchHash = Animator.StringToHash("IsCrouching");
    private static readonly int AimingHash = Animator.StringToHash("Aiming");
    private static readonly int ScaredHash = Animator.StringToHash("Scared");
    private static readonly int SurrenderedHash = Animator.StringToHash("Surrendered");

    [Tooltip("Bật / tắt idle ngẫu nhiên.")]
    [SerializeField] private bool _enabled = true;
    [Tooltip("Đứng im liền một khoảng ngẫu nhiên trong đoạn này (giây) thì phát một idle ngẫu nhiên.")]
    [SerializeField] private Vector2 _interval = new(4f, 10f);
    [Tooltip("Thời gian chuyển mượt vào idle (giây).")]
    [SerializeField] private float _blendIn = 0.35f;
    [Tooltip("Thời gian chuyển mượt về Locomotion khi phải cắt ngang (giây).")]
    [SerializeField] private float _blendOut = 0.2f;
    [Tooltip("Phải quay mặt về hướng nhìn lệch quá ngần này (độ) thì không phát / cắt idle (để NPC quay được).")]
    [SerializeField] private float _maxFacingError = 30f;

    private Animator _animator;
    private NPCLocomotion _loco;
    private NavMeshAgent _agent;
    private NPC _npc;
    private Teammate _mate;
    private Hostage _hostage;
    private NPCWeaponHolder _holder;
    private readonly List<int> _states = new();
    private bool _hasAiming, _hasScared, _hasCrouch, _hasSurrendered;
    private float _idleSince = -1f;
    private float _wait;
    private int _last = -1;
    private int _playing = -1;

    /// <summary>Số idle ngẫu nhiên controller có.</summary>
    public int Count => _states.Count;

    /// <summary>Đang phát idle ngẫu nhiên (chỉ số state, -1 = không).</summary>
    public int Playing => _playing;

    /// <summary>Số lần đã phát (để test).</summary>
    public int PlayCount { get; private set; }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            if (!value) Stop();
        }
    }

    public static void Ensure(GameObject go)
    {
        if (go != null && !go.TryGetComponent(out NPCIdleVariety _)) go.AddComponent<NPCIdleVariety>();
    }

    private void Awake()
    {
        _animator = GetComponentInChildren<Animator>();
        _loco = GetComponent<NPCLocomotion>();
        _agent = GetComponent<NavMeshAgent>();
        _npc = GetComponent<NPC>();
        _mate = GetComponent<Teammate>();
        _hostage = GetComponent<Hostage>();
        _holder = GetComponentInChildren<NPCWeaponHolder>();
        if (_animator == null) return;
        for (int i = 0; i < MaxStates; i++)
        {
            int hash = Animator.StringToHash($"IdleFidget{i}");
            if (_animator.HasState(0, hash)) _states.Add(hash);
        }
        foreach (AnimatorControllerParameter p in _animator.parameters)
        {
            if (p.nameHash == AimingHash) _hasAiming = true;
            else if (p.nameHash == ScaredHash) _hasScared = true;
            else if (p.nameHash == CrouchHash) _hasCrouch = true;
            else if (p.nameHash == SurrenderedHash) _hasSurrendered = true;
        }
        ResetWait();
    }

    private void OnDisable()
    {
        _idleSince = -1f;
        _playing = -1;
    }

    private void Update()
    {
        if (_animator == null || _states.Count == 0 || !_animator.isActiveAndEnabled) return;
        bool free = _enabled && IsFree();
        int current = CurrentState();

        if (_playing >= 0)
        {
            bool stillPlaying = current == _states[_playing];
            if (!stillPlaying && current == LocomotionHash) { _playing = -1; ResetWait(); } // hết clip, đã về Locomotion
            else if (!free && stillPlaying) Stop();
            else if (!stillPlaying && current != LocomotionHash) _playing = -1;           // bị state khác chen (chết, đầu hàng...)
            return;
        }

        if (!free || current != LocomotionHash || _animator.IsInTransition(0))
        {
            // Animator còn kẹt ở clip idle mà component đã mất dấu: vẫn phải cắt, không thì NPC không quay người được.
            if (!free && _states.Contains(current)) _animator.CrossFadeInFixedTime(LocomotionHash, _blendOut, 0);
            _idleSince = -1f;
            return;
        }
        if (_idleSince < 0f) _idleSince = Time.time;
        if (Time.time - _idleSince < _wait) return;
        Play();
    }

    /// <summary>Phát ngay một idle ngẫu nhiên (bỏ qua thời gian chờ, vẫn phải đang rảnh). Trả false nếu không phát được.</summary>
    public bool PlayNow()
    {
        if (_states.Count == 0 || !IsFree() || CurrentState() != LocomotionHash) return false;
        Play();
        return true;
    }

    private void Play()
    {
        int index = Random.Range(0, _states.Count);
        if (_states.Count > 1 && index == _last) index = (index + 1 + Random.Range(0, _states.Count - 1)) % _states.Count;
        _last = index;
        _playing = index;
        PlayCount++;
        if (_holder != null && MayLowerGun) _holder.StopAiming(); // đồng đội đứng canh: tạm hạ súng trong lúc phát idle
        _animator.CrossFadeInFixedTime(_states[index], _blendIn, 0);
    }

    /// <summary>Cắt idle đang phát, chuyển mượt về Locomotion.</summary>
    public void Stop()
    {
        if (_playing < 0) return;
        _playing = -1;
        if (_animator != null && _animator.isActiveAndEnabled && CurrentState() != LocomotionHash)
            _animator.CrossFadeInFixedTime(LocomotionHash, _blendOut, 0);
        _idleSince = -1f;
        ResetWait();
    }

    private void ResetWait() => _wait = Random.Range(Mathf.Min(_interval.x, _interval.y), Mathf.Max(_interval.x, _interval.y));

    private int CurrentState()
    {
        AnimatorStateInfo info = _animator.IsInTransition(0) ? _animator.GetNextAnimatorStateInfo(0) : _animator.GetCurrentAnimatorStateInfo(0);
        return info.shortNameHash;
    }

    /// <summary>
    /// Đồng đội đứng canh chỗ (HoldAim: lệnh xong / chờ lệnh), không có địch / không canh nghi phạm: được tạm hạ súng để phát
    /// idle (TeammateNodeUtils.HoldAim không giơ súng lại khi đang phát idle). Thấy địch thì idle bị cắt, giơ súng ngay.
    /// </summary>
    private bool MayLowerGun => _mate != null && _mate.Order == TeammateOrder.HoldAim && !_mate.HasEnemyTarget && !_mate.HasGuardTarget;

    /// <summary>NPC đang thảnh thơi đứng im (được phát / tiếp tục phát idle).</summary>
    private bool IsFree()
    {
        if (_hasCrouch && _animator.GetBool(CrouchHash)) return false;
        if (_hasSurrendered && _animator.GetBool(SurrenderedHash)) return false;
        bool lowerGunOk = MayLowerGun;
        if (_hasAiming && _animator.GetBool(AimingHash) && !lowerGunOk) return false;
        if (_hasScared && _animator.GetBool(ScaredHash)) return false;
        if (new Vector2(_animator.GetFloat(MoveXHash), _animator.GetFloat(MoveYHash)).sqrMagnitude > 0.0025f) return false;

        if (_loco != null)
        {
            if (!_loco.enabled || _loco.IsTurning || _loco.IsYielding || _loco.CurrentSpeed > 0.05f) return false;
            Vector3? look = _loco.HasAttention ? _loco.AttentionPoint : _loco.LookTarget != null ? _loco.LookTarget.position : (Vector3?)null;
            if (look.HasValue)
            {
                Vector3 d = look.Value - transform.position;
                d.y = 0f;
                if (d.sqrMagnitude > 0.01f && Vector3.Angle(transform.forward, d) > _maxFacingError) return false;
            }
        }
        if (_agent != null && _agent.enabled && _agent.isOnNavMesh
            && (_agent.pathPending || (_agent.hasPath && _agent.remainingDistance > _agent.stoppingDistance + 0.15f)))
            return false;

        if (_holder != null && ((_holder.IsAiming && !lowerGunOk) || _holder.IsReloading || _holder.IsThrowing)) return false;
        if (_npc != null && (_npc.IsDead || _npc.IsDying || _npc.IsSurrendered || _npc.IsAlerted || _npc.CanSeeTarget)) return false;
        if (_mate != null && (_mate.HasEnemyTarget || _mate.HasGuardTarget)) return false;
        if (_hostage != null && (_hostage.IsDead || _hostage.IsDying || _hostage.IsSurrendered || _hostage.IsHeld || _hostage.IsScared)) return false;
        return true;
    }
}
