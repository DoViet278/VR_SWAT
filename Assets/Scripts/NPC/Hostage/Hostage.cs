using System.Collections.Generic;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Events;

/// <summary>
/// Con tin (Hostage): giữ trạng thái + đồng bộ với Behavior Graph "Hostage" (Assets/Behaviour Graphs/Hostage).
///
/// Hành vi (graph chọn theo thứ tự ưu tiên, giống graph của NPC):
///   1. Bị còng (Restrained)      : quỳ, tay sau lưng, đứng yên tới hết màn; nói "Thank god you're here!" một lần.
///   2. Đầu hàng (Surrender)      : bị hô đủ số lần (random 1-3, Compliance.Order) -> quỳ giơ tay, chờ còng.
///   3. Bị khống chế (Held)       : nghi phạm giữ làm con tin -> đứng thẳng giơ tay run rẩy (state Held, làm lá chắn
///                                  trước nghi phạm), quay mặt về cảnh sát, van xin. Được buông mà kẻ giữ còn
///                                  nguy hiểm thì chạy khỏi hắn (nếu không thấy cảnh sát).
///   4. Chạy khỏi tiếng súng (Flee): nghe súng / nổ trong FleeHearRadius mà chưa thấy cảnh sát -> chạy tới chỗ khuất.
///   5. Ngồi ôm đầu (Cower)       : súng nổ trong CowerRadius / nổ gần -> ngồi ôm đầu tại chỗ tới khi yên CowerQuietTime.
///   6. Sợ hãi (Scared)           : thấy người chơi / đồng đội -> co người ôm đầu, kêu lên, quay về phía họ.
///   7. Kêu cứu (CallForHelp)     : chưa thấy ai -> thỉnh thoảng quỳ xuống gọi "Help!".
///   8. Di chuyển (MoveToWayPoint): đi qua các WayPoints (nếu có).
///   9. Đứng chờ (Idle).
///
/// Blackboard (gán trên BehaviorGraphAgent) là nguồn chính cho Target / WayPoints, Inspector dùng khi Blackboard trống
/// (cùng quy ước với NPC). Animator: Assets/Animators/Hostage/Hostage.controller. Di chuyển dùng NPCLocomotion.
/// </summary>
[RequireComponent(typeof(BehaviorGraphAgent), typeof(NavMeshAgent), typeof(NPCLocomotion))]
public class Hostage : NPCAgentBase, IComplianceReceiver
{
    private static readonly int ScaredHash = Animator.StringToHash("Scared");
    private static readonly int LocomotionHash = Animator.StringToHash("Locomotion");
    private static readonly int CallHelpHash = Animator.StringToHash("CallHelp");
    private static readonly int HeldHash = Animator.StringToHash("Held");
    private static readonly int DieFrontHash = Animator.StringToHash("DieFront");
    private static readonly int DieBackHash = Animator.StringToHash("DieBack");

    [Header("Stats (ScriptableObject)")]
    [Tooltip("Bộ thông số dùng chung (Assets/Scriptable Objects/NPC). Gán thì lúc vào màn chép mọi thông số từ đây " +
             "(nguồn chính). Trống: dùng giá trị Inspector bên dưới như cũ.")]
    [SerializeField] private HostageStats _stats;

    // _target, _targetTag, _viewDistance, _viewAngle, _wayPoints: NPCAgentBase (mặc định của con tin đặt trong Reset).

    [Header("Sợ hãi")]
    [Tooltip("Người chơi lại gần trong khoảng này thì biết ngay, kể cả sau lưng.")]
    [SerializeField] private float _senseDistance = 3f;
    [Tooltip("Mất dấu người chơi bao lâu (giây) thì hết sợ.")]
    [SerializeField] private float _scaredMemory = 6f;
    [Tooltip("Tốc độ quay mặt về phía người chơi khi sợ (độ/giây).")]
    [SerializeField] private float _faceThreatSpeed = 120f;

    [Header("Kêu cứu")]
    [SerializeField] private bool _callForHelp = true;
    [Tooltip("Khoảng nghỉ giữa 2 lần kêu cứu (giây, random trong khoảng).")]
    [SerializeField] private Vector2 _helpInterval = new(8f, 15f);
    [Tooltip("Thời gian một lần kêu cứu (giây), khớp với anim CallHelp.")]
    [SerializeField] private float _callForHelpDuration = 4f;

    [Header("Đầu hàng")]
    [Tooltip("Số lần người chơi hô thì con tin giơ tay.")]
    [SerializeField, Min(1)] private int _shoutsToComply = 1;
    [Tooltip("Như SWAT 4: số lần cần hô random trong ShoutsToComply..giá trị này. Nhỏ hơn ShoutsToComply = cố định.")]
    [SerializeField, Min(1)] private int _shoutsToComplyMax = 3;
    [Tooltip("Nhìn thấy người chơi liên tục bao lâu thì tự giơ tay (giây). 0 = chỉ giơ tay khi bị hô.")]
    [SerializeField] private float _autoComplyTime;
    // Chiều cao collider thân khi quỳ (_kneelColliderHeight): NPCAgentBase.

    [Header("Còng")]
    [Tooltip("Còng xong bao lâu (giây) thì chạy tiếp anim cuffedFlinchGrenade (state CuffedFlinch). " +
             "0 = chạy ngay trong frame còng; số âm = không chạy, chỉ giữ tư thế cuffedHitFront.")]
    [SerializeField] private float _cuffFlinchDelay = 0.6f;

    /// <summary>Còng xong bao lâu thì giật mình một nhịp (state CuffedFlinch). Âm = không giật.</summary>
    public float CuffFlinchDelay => _cuffFlinchDelay;

    [Header("Phản ứng tiếng súng / nổ (NPCHearing)")]
    [Tooltip("Nghe súng / nổ mà chưa thấy cảnh sát thì chạy ra xa nguồn tiếng.")]
    [SerializeField] private bool _fleeFromGunfire = true;
    [Tooltip("Tiếng súng / nổ trong khoảng này (m) thì bỏ chạy (xa hơn CowerRadius).")]
    [SerializeField] private float _fleeHearRadius = 15f;
    [Tooltip("Chạy tới chỗ cách nguồn tiếng ít nhất ngần này (m), ưu tiên chỗ khuất.")]
    [SerializeField] private float _fleeDistance = 8f;
    [Tooltip("Chỉ chạy vì tiếng nghe trong ngần này giây trở lại.")]
    [SerializeField] private float _fleeMemory = 4f;
    [Tooltip("Súng nổ trong khoảng này (m): ngồi ôm đầu tại chỗ thay vì chạy.")]
    [SerializeField] private float _cowerRadius = 5f;
    [Tooltip("Vụ nổ trong khoảng này (m): ngồi ôm đầu.")]
    [SerializeField] private float _explosionCowerRadius = 10f;
    [Tooltip("Ngồi ôm đầu tới khi yên ngần này giây.")]
    [SerializeField] private float _cowerQuietTime = 3f;
    [Tooltip("Chạy tới chỗ khuất rồi thì nấp (ngồi ôm đầu) ngần này giây, không đi tuần tra quay lại; thấy cảnh sát thì thôi.")]
    [SerializeField] private float _hideAfterFleeTime = 30f;

    [Header("Giọng nói (CharacterVoice ở NPCAgentBase, chưa có thì tự thêm; bộ giọng Audios/NPC/Hostage_Voice)")]
    [Tooltip("Đang sợ: rên / kêu lại sau mỗi khoảng này (giây, random trong khoảng).")]
    [SerializeField] private Vector2 _scaredVoiceInterval = new(5f, 9f);

    [Header("Events (Hostage; OnSurrendered / OnRestrained / OnDied: NPCAgentBase)")]
    public UnityEvent OnScared;

    /// <summary>Một con tin bất kỳ vừa chết / vừa bị còng.</summary>
    public static event System.Action<Hostage> AnyDied, AnyRestrained;

    private float _lastSeenTime = float.NegativeInfinity;
    private float _seenSince = -1f;
    private float _nextPerception;
    private float _nextHelpTime;
    private int _shoutsHeard;
    private int _shoutsNeeded = 1;
    private NPC _heldBy;
    private float _nextHeldVoice;
    private bool _heldAnim;
    private bool _wasScared;
    private bool _scaredAnim;
    private bool _faceThreat = true;
    private float _nextScaredVoice;
    private bool _seesTeammate;
    private GameObject _seenPolice; // người chơi / đồng đội vừa thấy (quay mặt về phía họ khi sợ)
    private float _lastCloseViolence = float.NegativeInfinity;
    private float _fleeNoiseTime = float.NegativeInfinity;
    private float _fledNoiseTime = float.NegativeInfinity;
    private Vector3 _fleeFrom;
    private float _hideUntil = float.NegativeInfinity;
    private float _cuffFlinchAt = -1f;

    /// <summary>Mọi con tin đang bật trong scene.</summary>
    public static readonly List<Hostage> Active = new();

    // Health, MaxHealth, IsDead, Target, WayPoints, SetSpawnRoute: NPCAgentBase.
    public float CallForHelpDuration => _callForHelpDuration;

    /// <summary>Đã bị hô đủ số lần (hoặc nhìn thấy đủ lâu): graph chuyển sang nhánh đầu hàng.</summary>
    public bool ComplyOrdered { get; private set; }

    /// <summary>Đang sợ: thấy người chơi, hoặc vừa thấy trong ScaredMemory giây.</summary>
    public bool IsScared => !IsDead && !IsSurrendered && _target != null && Time.time - _lastSeenTime <= _scaredMemory;

    /// <summary>Đến lúc kêu cứu: không sợ, chưa đầu hàng và đã hết thời gian nghỉ.</summary>
    public bool ShouldCallForHelp => _callForHelp && !IsDead && !IsSurrendered && !ComplyOrdered && !IsScared && Time.time >= _nextHelpTime;

    /// <summary>Có việc gấp hơn đi lại / đứng chờ (để Action đang chạy tự dừng cho graph chọn lại).</summary>
    public bool NeedsAttention => IsDead || IsSurrendered || ComplyOrdered || IsScared || ShouldCallForHelp || IsHeld || ShouldFlee || ShouldCower;

    /// <summary>Thấy người chơi hoặc một đồng đội (cảnh sát) trong tầm nhìn.</summary>
    public bool SeesPolice => CanSeeTarget || _seesTeammate;

    /// <summary>Súng nổ sát bên / nổ gần trong CowerQuietTime giây.</summary>
    public bool IsCloseViolence => !IsDead && !IsSurrendered && !ComplyOrdered && !IsHeld && Time.time - _lastCloseViolence < _cowerQuietTime;

    /// <summary>Đang nấp sau khi chạy khỏi tiếng súng (HideAfterFleeTime giây, tới khi thấy cảnh sát).</summary>
    public bool IsHiding => !IsDead && !IsSurrendered && !ComplyOrdered && !IsHeld && !SeesPolice && Time.time < _hideUntil;

    /// <summary>Ngồi ôm đầu tại chỗ: súng nổ sát bên / nổ gần, hoặc đang nấp sau khi chạy.</summary>
    public bool ShouldCower => IsCloseViolence || IsHiding;

    /// <summary>HostageFleeAction chạy tới nơi: nấp lại ở đó.</summary>
    public void BeginHiding() => _hideUntil = Time.time + _hideAfterFleeTime;

    /// <summary>Nghe súng / nổ trong FleeHearRadius (chưa xử lý), chưa thấy cảnh sát: bỏ chạy khỏi nguồn tiếng.</summary>
    public bool ShouldFlee => _fleeFromGunfire && !IsDead && !IsSurrendered && !ComplyOrdered && !IsHeld && !IsCloseViolence
                              && !SeesPolice && _fleeNoiseTime > _fledNoiseTime && Time.time - _fleeNoiseTime <= _fleeMemory;

    /// <summary>Nguồn tiếng cần chạy khỏi (tiếng súng / nổ gần nhất, hoặc kẻ vừa buông mình).</summary>
    public Vector3 FleeFrom => _fleeFrom;
    public float FleeDistance => _fleeDistance;

    /// <summary>HostageFleeAction đã xử lý tiếng hiện tại (đã chạy hoặc không có chỗ chạy).</summary>
    public void MarkFled() => _fledNoiseTime = _fleeNoiseTime;

    /// <summary>Đang bị nghi phạm khống chế làm con tin (EnemyTactics): đứng yên, van xin, không giơ tay được.</summary>
    public bool IsHeld => _heldBy != null && !_heldBy.IsDead && !_heldBy.IsSurrendered;
    public NPC HeldBy => IsHeld ? _heldBy : null;

    /// <summary>Nghi phạm bắt / buông con tin. Trả false nếu không bắt được (đã chết / giơ tay / bị còng / người khác giữ).</summary>
    public bool SetHeld(bool held, NPC by)
    {
        if (held)
        {
            if (IsDead || IsSurrendered || IsRestrained || (IsHeld && _heldBy != by)) return false;
            _heldBy = by;
            _lastSeenTime = Time.time;
            if (NPCActionUtils.TryGetAgent(gameObject, out NavMeshAgent agent)) { agent.ResetPath(); agent.isStopped = true; }
            Say(VoiceLine.Pleading);
            return true;
        }
        if (_heldBy != by && by != null) return false;
        // Được buông mà kẻ giữ vẫn còn nguy hiểm: chạy khỏi hắn (thấy cảnh sát thì ở lại sợ / chờ hô).
        if (_heldBy != null && !_heldBy.IsDead && !_heldBy.IsSurrendered) MarkThreatNoise(_heldBy.transform.position);
        _heldBy = null;
        if (!IsSurrendered && NPCActionUtils.TryGetAgent(gameObject, out NavMeshAgent a)) a.isStopped = false;
        return true;
    }

    // Lệnh hô của người chơi / đồng đội tới qua Compliance.Order -> ReceiveComplianceOrder (không nghe PlayerShout.Shouted
    // nữa, để không bị tính 2 lần).
    protected override void OnEnable()
    {
        base.OnEnable();
        Active.Add(this);
        NPCHearing.AnyHeard += OnHeard;
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        Active.Remove(this);
        NPCHearing.AnyHeard -= OnHeard;
    }

    /// <summary>Nghe tiếng nguy hiểm (súng, phá cửa, nổ) trong khoảng này (m) thì hoảng sợ.</summary>
    private const float ScareRadius = 12f;

    /// <summary>
    /// Nghe súng / nổ: trong ScareRadius thì sợ ngay; rất gần thì ngồi ôm đầu, xa hơn (trong FleeHearRadius) thì ghi lại để
    /// bỏ chạy.
    /// </summary>
    private void OnHeard(NPCHearing hearing, HeardNoise noise)
    {
        if (hearing == null || hearing.gameObject != gameObject || !noise.IsViolent || IsDead) return;
        if (NPCConditionUtils.IsWithin(NPCConditionUtils.EyeOf(gameObject), noise.Position, ScareRadius)) NotifyThreat();
        Vector3 d = noise.Position - transform.position;
        float dist = new Vector2(d.x, d.z).magnitude;
        float cower = noise.Type == NoiseType.Explosion ? _explosionCowerRadius : _cowerRadius;
        if (dist <= cower) _lastCloseViolence = Time.time;
        else if (dist <= _fleeHearRadius) MarkThreatNoise(noise.Position);
    }

    private void MarkThreatNoise(Vector3 from)
    {
        _fleeFrom = from;
        _fleeNoiseTime = Time.time;
    }

    protected override void Reset()
    {
        base.Reset();
        _maxHealth = 50f; // con tin yếu hơn nghi phạm (mặc định cũ của Hostage)
        _viewDistance = 12f;
        _viewAngle = 140f;
    }

    /// <summary>Bộ thông số dùng chung đang gán (null = dùng giá trị Inspector).</summary>
    public HostageStats Stats => _stats;

    /// <summary>Chép thông số từ Stats vào con tin lúc vào màn. Chỉ đọc asset (mọi con tin dùng chung).</summary>
    private void ApplyStats()
    {
        if (_stats == null) return;
        ApplyAgentStats(_stats); // máu tối đa, chờ anim trúng đạn, TargetTag, tầm nhìn, chiều cao khi quỳ
        _senseDistance = _stats.SenseDistance;
        _scaredMemory = _stats.ScaredMemory;
        _faceThreatSpeed = _stats.FaceThreatSpeed;
        _callForHelp = _stats.CallForHelp;
        _helpInterval = _stats.HelpInterval;
        _callForHelpDuration = _stats.CallForHelpDuration;
        _shoutsToComply = _stats.ShoutsToComply;
        _shoutsToComplyMax = _stats.ShoutsToComplyMax;
        _autoComplyTime = _stats.AutoComplyTime;
        _cuffFlinchDelay = _stats.CuffFlinchDelay;
        _fleeFromGunfire = _stats.FleeFromGunfire;
        _fleeHearRadius = _stats.FleeHearRadius;
        _fleeDistance = _stats.FleeDistance;
        _fleeMemory = _stats.FleeMemory;
        _cowerRadius = _stats.CowerRadius;
        _explosionCowerRadius = _stats.ExplosionCowerRadius;
        _cowerQuietTime = _stats.CowerQuietTime;
        _hideAfterFleeTime = _stats.HideAfterFleeTime;
        _scaredVoiceInterval = _stats.ScaredVoiceInterval;
    }

    private void Awake()
    {
        ApplyStats();
        InitAgent();
        if (_voice == null) _voice = gameObject.AddComponent<CharacterVoice>();
        _shoutsNeeded = Random.Range(_shoutsToComply, Mathf.Max(_shoutsToComply, _shoutsToComplyMax) + 1);
        ScheduleNextHelp();
        NPCDoorPassage.Ensure(gameObject); // không đi xuyên cửa đóng: tự mở cửa không khóa
        EnsureSharedComponents();
    }

    private void Start() => SyncWithBlackboard();

    private void Update()
    {
        if (IsDead) return;
        UpdatePerception();

        if (_heldBy != null && !IsHeld) SetHeld(false, null); // người giữ chết / đầu hàng: tự do
        if (IsHeld)
        {
            _lastSeenTime = Time.time; // bị khống chế: luôn sợ
            if (NPCActionUtils.TryGetAgent(gameObject, out NavMeshAgent agent) && !agent.isStopped) { agent.ResetPath(); agent.isStopped = true; }
            if (Time.time >= _nextHeldVoice)
            {
                _nextHeldVoice = Time.time + Random.Range(4f, 7f);
                if (!Say(VoiceLine.Pleading)) Say(VoiceLine.Scared);
            }
        }

        // Anim bị khống chế (state Held: đứng giơ tay run rẩy). Chỉ đổi khi IsHeld đổi (đọc parameters có cấp phát).
        bool heldAnim = IsHeld;
        if (heldAnim != _heldAnim)
        {
            _heldAnim = heldAnim;
            if (HasAnimatorParameter(HeldHash)) _animator.SetBool(HeldHash, heldAnim);
        }

        if (_scaredAnim && _faceThreat && !IsSurrendered) FaceThreat();

        // Còng xong: vào tư thế cuffedHitFront (state Cuffed) rồi giật mình một nhịp cuffedFlinchGrenade
        // (state CuffedFlinch), xong lại về Cuffed.
        if (_cuffFlinchAt > 0f && Time.time >= _cuffFlinchAt)
        {
            _cuffFlinchAt = -1f;
            if (_animator != null) _animator.SetTrigger(FlinchHash);
        }
    }

    // ---------- Nhận biết người chơi ----------

    private void UpdatePerception()
    {
        if (Time.time < _nextPerception) return;
        _nextPerception = Time.time + PerceptionInterval;
        // Đồng đội (cảnh sát AI) cũng làm con tin sợ / đứng lại chờ lệnh như người chơi.
        _seesTeammate = false;
        if (!IsSurrendered)
            foreach (Teammate mate in Teammate.Active)
                if (mate != null && (NPCConditionUtils.CanSee(gameObject, mate.gameObject, _viewDistance, _viewAngle)
                                     || NPCConditionUtils.IsWithin(transform.position, mate.transform.position, _senseDistance)))
                {
                    _seesTeammate = true;
                    _seenPolice = mate.gameObject;
                    _lastSeenTime = Time.time;
                    break;
                }
        if (IsSurrendered || _target == null) { CanSeeTarget = false; return; }

        CanSeeTarget = NPCConditionUtils.CanSee(gameObject, _target, _viewDistance, _viewAngle)
                       || NPCConditionUtils.IsWithin(transform.position, _target.transform.position, _senseDistance);
        if (CanSeeTarget)
        {
            _seenPolice = _target;
            _lastSeenTime = Time.time;
            if (_seenSince < 0f) _seenSince = Time.time;
            if (_autoComplyTime > 0f && Time.time - _seenSince >= _autoComplyTime) ComplyOrdered = true;
        }
        else
        {
            _seenSince = -1f;
        }

        bool scared = IsScared;
        if (scared && !_wasScared)
        {
            Say(VoiceLine.Scared);
            ScheduleScaredVoice();
            OnScared?.Invoke();
        }
        else if (scared && !ComplyOrdered && Time.time >= _nextScaredVoice)
        {
            // Sợ lâu: thỉnh thoảng kêu / rên lại (đang nói câu khác thì để lượt sau).
            if (_voice == null || !_voice.IsSpeaking) Say(VoiceLine.Scared);
            ScheduleScaredVoice();
        }
        _wasScared = scared;
    }

    /// <summary>Bị đe dọa (nổ gần, đạn sượt qua...): sợ ngay như khi thấy người chơi.</summary>
    public override void NotifyThreat()
    {
        if (IsDead || IsSurrendered) return;
        _lastSeenTime = Time.time;
    }

    /// <summary>NPCStun báo vừa bị choáng: sợ, kêu lên.</summary>
    public override void NotifyStunned()
    {
        if (IsDead || IsSurrendered) return;
        SetScared(true);
        _lastSeenTime = Time.time;
        Say(VoiceLine.Scared);
    }

    /// <summary>Hết choáng: thôi co người (đã giơ tay thì anim đầu hàng lo).</summary>
    public override void NotifyStunEnded()
    {
        if (!IsSurrendered) SetScared(false);
    }

    // ---------- Trả lời cho các component phản xạ chung (NPCAgentBase) ----------

    public override bool MayAttendNoise => base.MayAttendNoise && !IsHeld;
    public override bool IsRelaxed => base.IsRelaxed && !IsHeld && !IsScared;
    public override GameObject HeldByObject => IsHeld ? _heldBy.gameObject : null;

    /// <summary>Graph con tin vẫn chạy sau khi đầu hàng (nhánh chờ còng / bị còng).</summary>
    public override bool RunsGraphWhenSurrendered => true;

    /// <summary>
    /// Bị hô "Police! Get on the ground!" (người chơi hoặc đồng đội, qua Compliance.Order đã lọc khoảng cách / tường).
    /// Như SWAT 4: phải hô đủ số lần (random ShoutsToComply..ShoutsToComplyMax) mới giơ tay; đang bị choáng thì chịu
    /// ngay lần đầu. Trả true nếu lần này chịu giơ tay (0-1 giây sau mới quỳ).
    /// </summary>
    public bool ReceiveComplianceOrder(Vector3 issuerPosition, GameObject issuer = null)
    {
        if (IsDead || IsSurrendered || ComplyOrdered) return false;
        NotifyThreat();
        if (IsHeld && !_heldBy.IsComplying) // kẻ giữ vừa chịu hàng trong lượt hô này: coi như đã được tự do
        {
            Say(VoiceLine.Pleading); // đang bị khống chế: không dám giơ tay
            return false;
        }
        bool stunned = NPCStun.IsStunnedObject(gameObject);
        if (stunned || ++_shoutsHeard >= _shoutsNeeded)
        {
            ComplyOrdered = true;
            ComplyAfterDelay(); // tự quỳ sau 0-1 giây, kể cả khi graph đang dừng vì choáng
            return true;
        }
        if (!Say(VoiceLine.Pleading)) Say(VoiceLine.Scared); // chưa chịu giơ tay: van xin / hoảng lên
        return false;
    }

    private void FaceThreat()
    {
        GameObject threat = _seenPolice != null && _seenPolice.activeInHierarchy ? _seenPolice : _target;
        if (threat == null) return;
        // Đang quay nhìn tiếng súng (NPCNoiseAttention) thì thôi, kẻo hai bên giành nhau bước qua bước lại.
        if (TryGetComponent(out NPCLocomotion locomotion) && locomotion.HasAttention) return;
        // Quay bằng bước chân (không xoay trượt).
        NPCStepTurn.Of(gameObject).Face(threat.transform.position - transform.position, _faceThreatSpeed, 20f);
    }

    // ---------- Các hành động (Action của graph gọi) ----------

    /// <summary>Bật / tắt anim co người sợ hãi. faceThreat: quay mặt về phía người chơi (ngồi ôm đầu vì súng thì không).</summary>
    public void SetScared(bool value, bool faceThreat = true)
    {
        _scaredAnim = value && !IsSurrendered && !IsDead;
        _faceThreat = faceThreat;
        if (_animator != null) _animator.SetBool(ScaredHash, _scaredAnim);
    }

    /// <summary>Quỳ xuống gọi cứu (anim + tiếng). Trả thời gian kêu cứu.</summary>
    public float CallForHelp()
    {
        ScheduleNextHelp();
        if (IsDead || IsSurrendered) return 0f;
        if (_animator != null) _animator.SetTrigger(CallHelpHash);
        Say(VoiceLine.Help);
        return _callForHelpDuration;
    }

    /// <summary>Đang quỳ kêu cứu mà có việc gấp (súng nổ, thấy cảnh sát...): đứng dậy ngay, không diễn hết động tác.</summary>
    public void StopCallForHelp()
    {
        if (_animator == null || IsDead || IsSurrendered) return;
        _animator.ResetTrigger(CallHelpHash);
        bool blending = _animator.IsInTransition(0);
        int now = _animator.GetCurrentAnimatorStateInfo(0).shortNameHash, next = blending ? _animator.GetNextAnimatorStateInfo(0).shortNameHash : 0;
        // Đang quỳ, hoặc đang trên đường quỳ xuống. Đang đứng dậy sẵn rồi thì để nguyên.
        if (next == CallHelpHash || (now == CallHelpHash && !blending)) _animator.CrossFadeInFixedTime(LocomotionHash, 0.25f, 0);
    }

    private void ScheduleNextHelp() =>
        _nextHelpTime = Time.time + Random.Range(_helpInterval.x, Mathf.Max(_helpInterval.x, _helpInterval.y));

    private void ScheduleScaredVoice() =>
        _nextScaredVoice = Time.time + Random.Range(_scaredVoiceInterval.x, Mathf.Max(_scaredVoiceInterval.x, _scaredVoiceInterval.y));

    // ---------- Đầu hàng / còng (khuôn chung ở NPCAgentBase.Surrender / Restrain / Flinch) ----------

    /// <summary>Còn bị giữ thì đợi kẻ giữ buông / quỳ trước.</summary>
    protected override bool ComplyBlocked => IsHeld;

    /// <summary>Giơ tay: thôi sợ, không còn "thấy" người chơi (graph chuyển sang nhánh chờ còng).</summary>
    protected override void BeforeSurrender()
    {
        ComplyOrdered = true;
        CanSeeTarget = false;
        SetScared(false);
    }

    /// <summary>
    /// Chuỗi anim bị còng: Cuffed (cuffedHitFront) -> CuffedFlinch (cuffedFlinchGrenade) -> về lại Cuffed.
    /// Hẹn nhịp thứ hai thay vì set cả 2 trigger trong cùng frame: trigger Flinch đặt cùng lúc với Restrain
    /// sẽ bị tiêu ngay khi vừa vào Cuffed, cắt mất tư thế cuffedHitFront mà người chơi cần thấy.
    /// </summary>
    protected override void AfterRestrain()
    {
        _cuffFlinchAt = _cuffFlinchDelay < 0f ? -1f : Time.time + _cuffFlinchDelay;
        Say(VoiceLine.Cuffed);
    }

    protected override void AfterRestrained() => AnyRestrained?.Invoke(this);

    /// <summary>Giật mình (nổ gần) khi đang quỳ: kêu lên.</summary>
    protected override void OnFlinch() => Say(VoiceLine.Scared);

    // ---------- Sát thương (khuôn chung ở NPCAgentBase.ApplyDamage; con tin không có giáp) ----------

    /// <summary>Không biết kẻ bắn và không có đầu người chơi: lấy hướng từ người chơi (Target).</summary>
    protected override GameObject ShotFallbackOrigin => _target;

    /// <summary>Bị bắn: sợ ngay.</summary>
    protected override void HandleDamaged(DamageInfo info, float amount) => NotifyThreat();

    protected override void OnHurt(DamageInfo info)
    {
        Say(VoiceLine.Hurt);
        if (info.Type == DamageType.Bullet) PlayHit(LastHitFromBack);
    }

    /// <summary>Chết: tắt graph, đứng lại ngay. Trúng đạn: phát anim trúng đạn cho xong rồi mới phát anim chết.</summary>
    protected override void Die()
    {
        Debug.Log($"[Hostage] {name} chết ({LastDamage}).", this);
        StopBehaviorGraph();
        SetScared(false);
        StopMoving();
        Say(VoiceLine.Death); // ưu tiên cao nhất: cắt mọi câu đang nói, sau đó im hẳn
        OnDied?.Invoke();
        AnyDied?.Invoke(this);
        bool waitHit = LastDamage.Type == DamageType.Bullet && _hitBeforeDeathMax > 0f && PlayHit(LastHitFromBack);
        BeginDeath(waitHit);
    }

    /// <summary>
    /// Anim trúng đạn: đứng thì HitFront / HitBack (con tin chỉ có 2 hướng; hash ở NPCAgentBase), đang quỳ / bị còng thì
    /// giật mình (Flinch). false = không có anim.
    /// </summary>
    private bool PlayHit(bool fromBack)
    {
        if (_animator == null) return false;
        if (IsSurrendered)
        {
            _animator.SetTrigger(FlinchHash);
            return true;
        }
        int hash = fromBack ? HitBackHash : HitFrontHash;
        if (!HasAnimatorParameter(hash)) return false;
        _animator.SetTrigger(hash);
        return true;
    }

    /// <summary>Hết anim trúng đạn: tắt agent / collider, phát anim chết (đứng / quỳ), rồi ragdoll.</summary>
    protected override void PlayDeath()
    {
        if (TryGetComponent(out NavMeshAgent agent)) agent.enabled = false;
        foreach (Collider col in GetComponentsInChildren<Collider>()) col.enabled = false;
        // Animator: Surrendered chọn anim chết đứng / quỳ.
        if (_animator != null) _animator.SetTrigger(LastHitFromBack ? DieBackHash : DieFrontHash);
        NPCRagdoll.Begin(gameObject); // hết anim chết thì ragdoll nằm hẳn xuống đất
    }

    // ---------- Blackboard ----------

    private void SyncWithBlackboard()
    {
        SyncWayPointsWithBlackboard();

        bool hasTargetVar = ReadTargetFromBlackboard();
        if (_target == null) _target = FindTargetByTag();
        if (hasTargetVar) Set(TargetVar, _target);

        if (_target == null)
            Debug.LogWarning($"[Hostage] {name}: chưa có Target (không tìm thấy object tag '{_targetTag}').", this);
        WarnIfOffNavMesh("Hostage");
    }

    private void OnDrawGizmosSelected()
    {
        // Ngoài Play: vẽ theo Stats (nếu có), vì bản sao trên Hostage chỉ được chép lúc vào màn.
        HostageStats s = !Application.isPlaying ? _stats : null;
        float viewAngle = s != null ? s.ViewAngle : _viewAngle;
        float viewDistance = s != null ? s.ViewDistance : _viewDistance;
        float senseDistance = s != null ? s.SenseDistance : _senseDistance;

        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, senseDistance);
        DrawViewAndPatrolGizmos(viewDistance, viewAngle);
    }
}
