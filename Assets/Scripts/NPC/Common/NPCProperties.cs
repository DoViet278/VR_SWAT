using System.Collections;
using System.Collections.Generic;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Events;
using UnityEngine.Serialization;


/// <summary>Phe của NPC. Suspect = địch, Police = đồng đội của người chơi.</summary>
public enum Team
{
    Suspect,
    Police,
}

/// <summary>
/// Thành phần chính của NPC: giữ máu và đồng bộ thông số với Blackboard của Behavior Graph
/// để Conditions / Actions đọc chung một nguồn.
///
/// Thông số (thứ tự ưu tiên):
/// 1. Có gán Stats (NPCStats, ScriptableObject trong Assets/Scriptable Objects/NPC): Stats là NGUỒN CHÍNH. Lúc vào màn
///    NPC chép thông số từ Stats rồi GHI AttackRange, Damage, ViewDistance, ViewAngle, HideThreshold, SearchRadius, CoverTag
///    lên Blackboard để Conditions / Actions đọc đúng giá trị đó.
/// 2. Không gán Stats (cách cũ): NPC ĐỌC các biến đó từ Blackboard (giá trị > 0); Inspector chỉ dùng khi Blackboard thiếu.
/// WayPoints / Target là riêng từng NPC trong scene, không nằm trong Stats. NPC luôn GHI Health (máu hiện tại) lên Blackboard.
///
/// Đầu hàng (Surrender): tắt Behavior Graph, thả súng, quỳ giơ tay (anim complyXXX). Khi đã đầu hàng, NPC tự xử lý
/// trúng đạn / chết (graph đã tắt). Restrain = bị còng. Có NPCMorale thì morale quyết định khi nào đầu hàng
/// và cách đánh (nấp nhiều hay ít, bắn chuẩn hay không).
///
/// Phe (Team):
/// - Suspect: Target là người chơi hoặc đồng đội (phe Police) đang nhìn thấy, ưu tiên người chơi
///   (điểm = khoảng cách, người chơi trừ PlayerPriority m; ai vừa bắn / chĩa súng vào nó trong 2 s được chọn trước).
///   Giữ mục tiêu ít nhất TargetHoldTime giây rồi mới đổi.
/// - Police: Target là NPC phe Suspect gần nhất đang nhìn thấy, còn sống, chưa đầu hàng (không tìm tag Player).
/// </summary>
[RequireComponent(typeof(BehaviorGraphAgent), typeof(NavMeshAgent), typeof(NPCLocomotion))]
public class NPC : NPCAgentBase
{
    public const string HealthVar = "Health";
    public const string IndexVar = "Index";
    public const string AttackRangeVar = "AttackRange";
    public const string DamageVar = "Damage";
    public const string ViewDistanceVar = "ViewDistance";
    public const string ViewAngleVar = "ViewAngle";
    public const string HideThresholdVar = "HideThreshold";
    public const string SearchRadiusVar = "SearchRadius";
    public const string CoverTagVar = "CoverTag";


    [Header("Stats (ScriptableObject)")]
    [Tooltip("Bộ thông số dùng chung (Assets/Scriptable Objects/NPC). Gán thì đây là NGUỒN CHÍNH: lúc vào màn chép các thông số " +
             "vào NPC rồi ghi lên Blackboard. Trống: dùng giá trị Inspector bên dưới (Blackboard ưu tiên hơn) như cũ.")]
    [SerializeField] private NPCStats _stats;

    [Header("Health (máu tối đa: NPCAgentBase)")]
    [Tooltip("Máu hồi mỗi giây khi không bị bắn trong RegenDelay giây. 0 = không hồi.")]
    [SerializeField] private float _regenPerSecond;
    [SerializeField] private float _regenDelay = 5f;

    [Tooltip("Hệ số nhân sát thương nhận vào (độ khó). 0 = bất tử.")]
    [SerializeField, Min(0f)] private float _damageTakenScale = 1f;
    [Tooltip("Áo giáp: chặn ngần này phần sát thương đạn trúng thân (nổ: một nửa). Đồng đội đặt qua Teammate.")]
    [SerializeField, Range(0f, 1f)] private float _bodyArmor;
    [Tooltip("Mũ: chặn ngần này phần sát thương đạn trúng đầu (trúng đầu x3).")]
    [SerializeField, Range(0f, 1f)] private float _helmet;
    [Tooltip("Chết xong giữ xác ngần này giây rồi mới xóa (SWAT 4: xác nằm lại).")]
    [SerializeField] private float _corpseLifetime = 60f;

    [Header("Target")]
    [Tooltip("Suspect = địch (bắn người chơi và đồng đội). Police = đồng đội (bắn NPC phe Suspect).")]
    [SerializeField] private Team _team = Team.Suspect;
    // _target, _targetTag, _viewDistance, _viewAngle, _wayPoints: NPCAgentBase.
    [Tooltip("Phe Suspect: khi chọn giữa người chơi và đồng đội đang thấy, người chơi được trừ ngần này mét.")]
    [SerializeField] private float _playerPriority = 4f;
    [Tooltip("Đã có mục tiêu thì giữ ít nhất ngần này giây rồi mới đổi (không quay qua quay lại).")]
    [SerializeField] private float _targetHoldTime = 1.5f;

    [Header("Combat (dùng khi Blackboard thiếu biến)")]
    [SerializeField] private float _attackRange = 10f;
    [SerializeField] private float _damage = 10f;

    [Header("Cover (dùng khi Blackboard thiếu biến)")]
    [SerializeField] private float _hideThreshold = 50f;
    [SerializeField] private float _searchRadius = 10f;
    [SerializeField] private string _coverTag = "Cover";

    [Header("Awareness")]
    [Tooltip("Mất dấu Target quá số giây này thì thôi giao chiến, quay về tuần tra.")]
    [SerializeField] private float _alertMemory = 8f;

    [Header("Cover combat")]
    [Tooltip("Số phát mỗi lần đứng dậy bắn từ chỗ nấp (random trong khoảng, gồm cả 2 đầu).")]
    [SerializeField] private Vector2Int _coverShots = new(2, 4);
    [Tooltip("Thời gian ngồi nấp (giây) giữa 2 lần đứng dậy bắn (random trong khoảng).")]
    [SerializeField] private Vector2 _coverHideTime = new(3f, 5f);
    [Tooltip("Thời gian ngồi xuống lúc mới tới chỗ nấp, đủ để anim Crouch chạy hết 1 lần rồi mới đứng dậy bắn.")]
    [SerializeField] private float _crouchSettleTime = 0.6f;
    [Tooltip("Thời gian từ lúc đứng dậy tới phát bắn đầu tiên (chờ anim đứng lên).")]
    [SerializeField] private float _standUpTime = 0.4f;

    [Header("Surrender")]
    [Tooltip("Giây từ lúc bắt đầu anim đầu hàng (đứng, sDropWeapon1) tới lúc súng rời tay.")]
    [SerializeField] private float _dropWeaponTimeStanding = 1.5f;
    [Tooltip("Giây từ lúc bắt đầu anim đầu hàng (đang ngồi, cDropWeapon1) tới lúc súng rời tay.")]
    [SerializeField] private float _dropWeaponTimeCrouching = 1.2f;
    // Chiều cao collider khi quỳ (_kneelColliderHeight), OnDied / OnSurrendered / OnRestrained: NPCAgentBase.

    [Header("Events (NPC)")]
    public UnityEvent<float> OnDamaged;

    private const float PerceptionInterval = 0.1f;
    private const float InCoverDistance = 1f;
    private const float CoverProtectAngle = 110f;
    private static readonly int IsCrouchingHash = Animator.StringToHash("IsCrouching");

    private NPCWeaponHolder _weaponHolder;
    private NPCMorale _morale;
    private bool _wasAlerted;
    private bool _surrenderPending;
    private float _lastHitTime = float.NegativeInfinity;
    private float _lastSeenTime = float.NegativeInfinity;
    private float _nextPerception;
    private CoverSpot _cover;
    private bool _crouching;
    private bool _crouchInPlace;
    private GameObject _player;
    private float _targetChosenTime = float.NegativeInfinity;
    private GameObject _lastAttacker;
    private float _lastAttackedTime = float.NegativeInfinity;

    private const float AttackerMemory = 2f;

    /// <summary>Một NPC bất kỳ vừa đầu hàng / bị còng / chết (SquadController nghe để giao việc canh).</summary>
    public static event System.Action<NPC> AnySurrendered, AnyRestrained, AnyDied;

    /// <summary>(NPC, sát thương thực nhận, thông tin) mỗi lần trúng.</summary>
    public static event System.Action<NPC, float, DamageInfo> AnyDamaged;

    private bool _statsApplied;

    /// <summary>Bộ thông số dùng chung đang gán (null = dùng giá trị Inspector).</summary>
    public NPCStats Stats => _stats;

    /// <summary>
    /// Chép thông số từ Stats vào NPC (một lần). Gọi đầu Awake và trước mọi setter công khai, vì Teammate có thể đặt
    /// máu / giáp trước khi NPC.Awake chạy: chép sau sẽ ghi đè mất giá trị Teammate đặt (vd. bất tử).
    /// Chỉ đọc asset, không bao giờ ghi trạng thái lúc chạy vào asset (mọi NPC dùng chung).
    /// </summary>
    private void ApplyStats()
    {
        if (_statsApplied) return;
        _statsApplied = true;
        if (_stats == null) return;

        ApplyAgentStats(_stats); // máu tối đa, chờ anim trúng đạn, TargetTag, tầm nhìn, chiều cao khi quỳ
        _regenPerSecond = _stats.RegenPerSecond;
        _regenDelay = _stats.RegenDelay;
        _damageTakenScale = _stats.DamageTakenScale;
        _bodyArmor = _stats.BodyArmor;
        _helmet = _stats.Helmet;
        _corpseLifetime = _stats.CorpseLifetime;

        _playerPriority = _stats.PlayerPriority;
        _targetHoldTime = _stats.TargetHoldTime;

        _attackRange = _stats.AttackRange;
        _damage = _stats.Damage;

        _hideThreshold = _stats.HideThreshold;
        _searchRadius = _stats.SearchRadius;
        _coverTag = _stats.CoverTag;

        _alertMemory = _stats.AlertMemory;

        _coverShots = _stats.CoverShots;
        _coverHideTime = _stats.CoverHideTime;
        _crouchSettleTime = _stats.CrouchSettleTime;
        _standUpTime = _stats.StandUpTime;

        _dropWeaponTimeStanding = _stats.DropWeaponTimeStanding;
        _dropWeaponTimeCrouching = _stats.DropWeaponTimeCrouching;
    }

    public float BodyArmor
    {
        get => _bodyArmor;
        set
        {
            ApplyStats();
            _bodyArmor = Mathf.Clamp01(value);
        }
    }

    public float Helmet
    {
        get => _helmet;
        set
        {
            ApplyStats();
            _helmet = Mathf.Clamp01(value);
        }
    }

    /// <summary>
    /// Đặt máu tối đa (và hồi đầy) lúc khởi tạo, vd. Teammate. Gọi được cả trước NPC.Awake (lúc _health còn 0): không
    /// dựa vào IsDead, chỉ bỏ qua khi NPC đã chết thật; không bao giờ ghi Health = 0 lên Blackboard (graph sẽ chạy Die).
    /// </summary>
    /// <summary>Ghi lại máu hiện tại lên Blackboard (sửa lệch, vd. graph đọc Health cũ).</summary>
    public void RefreshHealthVar() => Set(HealthVar, _health);

    public void SetMaxHealth(float max)
    {
        ApplyStats();
        _maxHealth = Mathf.Max(1f, max);
        if (!DeathHandled) _health = _maxHealth;
        if (_health > 0f) Set(HealthVar, _health);
    }

    public Team Team => _team;
    public bool IsPolice => _team == Team.Police;

    /// <summary>Hệ số nhân sát thương nhận vào. 0 = bất tử.</summary>
    public float DamageTakenScale
    {
        get => _damageTakenScale;
        set
        {
            ApplyStats();
            _damageTakenScale = Mathf.Max(0f, value);
        }
    }

    public float Health => _health;
    public float MaxHealth => _maxHealth;
    public bool IsDead => _health <= 0f;
    public GameObject Target => _target;
    public List<GameObject> WayPoints => _wayPoints;

    private bool _hasSpawnRoute;
    public void SetSpawnRoute(IEnumerable<GameObject> route)
    {
        _wayPoints = new List<GameObject>(route);
        _hasSpawnRoute = true;
    }
    public float AttackRange => _attackRange;
    public float Damage => _damage;
    public float HideThreshold => _hideThreshold;
    public float SearchRadius => _searchRadius;
    public string CoverTag => _coverTag;

    /// <summary>
    /// Chỉ số waypoint tuần tra kế tiếp (vòng lặp 0, 1, 2... 0). Chỉ tăng khi đã TỚI waypoint (MoveToWayPoint), nên bị ngắt
    /// giữa đường (giao chiến, đi xem tiếng động) thì xong việc đi tiếp đúng điểm dở, không bỏ điểm, không về chỗ đứng ban đầu.
    /// </summary>
    public int PatrolIndex { get; set; }

    /// <summary>Có tuyến tuần tra (ít nhất 1 waypoint).</summary>
    public bool HasPatrolRoute => _wayPoints.Exists(w => w != null);

    /// <summary>Hướng trúng đòn cuối ("Front"/"Back"/"Left"/"Right"), DieAction dùng để chọn anim chết.</summary>
    public string LastHitSide { get; private set; } = "Front";

    // ---------- Nhận biết Target ----------

    /// <summary>
    /// Đang giao chiến: vừa thấy Target (hoặc vừa bị bắn) trong AlertMemory giây. Mục tiêu đã chết / đầu hàng (người chơi
    /// chết, đồng đội chết hết...) thì không còn giao chiến: graph quay về hành vi mặc định (tuần tra / đứng canh).
    /// </summary>
    public bool IsAlerted => !IsDead && _target != null && Time.time - _lastSeenTime <= _alertMemory && IsValidTarget(_target);

    /// <summary>Có mục tiêu còn sống để tấn công (không xét đang thấy hay không).</summary>
    public bool HasLiveTarget => !IsDead && IsValidTarget(_target);

    /// <summary>Vị trí Target lần cuối nhìn thấy. Khi mất dấu, Chase chạy tới đây.</summary>
    public Vector3 LastKnownTargetPosition { get; private set; }

    /// <summary>Vị trí nên nhắm tới: vị trí thật nếu đang thấy, không thì vị trí lần cuối thấy.</summary>
    public Vector3 ThreatPosition => CanSeeTarget && _target != null ? _target.transform.position : LastKnownTargetPosition;

    /// <summary>Bị đe dọa (bị hô, đạn sượt qua, nổ gần): biết Target đang ở đâu và vào giao chiến.</summary>
    public override void NotifyThreat() => Alert();

    /// <summary>
    /// Như NotifyThreat nhưng biết ai đe dọa (vd. người vừa hô hàng): đang không nhìn thấy mục tiêu nào thì quay sang
    /// đúng cảnh sát đó (Player / Teammate), không mặc định nhắm người chơi.
    /// </summary>
    public void NotifyThreat(GameObject source)
    {
        if (!CanSeeTarget && NPCTags.IsOfficer(source) && IsValidTarget(source))
        {
            if (_target != source) SwitchTarget(source);
            _targetChosenTime = Time.time;
        }
        Alert();
    }

    /// <summary>NPCStun báo vừa bị choáng: kêu lên ("Ahh, my eyes!"), vẫn nhớ hướng mối đe dọa.</summary>
    public override void NotifyStunned()
    {
        if (IsDead || IsSurrendered) return;
        Alert();
        Say(NPCVoiceLine.Stunned);
    }

    // ---------- Morale / đầu hàng ----------

    public NPCMorale MoraleComponent => _morale;

    /// <summary>Đang ngồi (nấp / ngồi thụp).</summary>
    public bool IsCrouching => _crouching;

    /// <summary>Không có NPCMorale thì coi như luôn Aggressive (hành vi cũ).</summary>
    public MoraleState MoraleState => _morale != null ? _morale.State : MoraleState.Aggressive;

    /// <summary>Hệ số độ chính xác theo morale (AttackAction nhân vào Accuracy).</summary>
    public float AccuracyScale => _morale != null ? _morale.AccuracyScale : 1f;

    public void ForgetTarget()
    {
        _lastSeenTime = float.NegativeInfinity;
        CanSeeTarget = false;
    }

    // ---------- Nấp ----------

    public float StandUpTime => _standUpTime;

    /// <summary>Số phát cho một lần đứng dậy bắn từ chỗ nấp. Morale thấp: bắn ít hơn.</summary>
    public int RollCoverShots()
    {
        int shots = Random.Range(Mathf.Max(1, _coverShots.x), Mathf.Max(_coverShots.x, _coverShots.y) + 1);
        return MoraleState switch
        {
            MoraleState.Defensive => Mathf.Max(1, shots - 1),
            MoraleState.Panicked => Random.Range(1, 3),
            _ => shots,
        };
    }

    /// <summary>Thời gian ngồi nấp trước lần đứng dậy kế tiếp. Morale thấp: nấp lâu hơn.</summary>
    public float RollCoverHideTime()
    {
        float time = Random.Range(_coverHideTime.x, Mathf.Max(_coverHideTime.x, _coverHideTime.y));
        return MoraleState switch
        {
            MoraleState.Defensive => time * 1.5f,
            MoraleState.Panicked => time * 2.2f,
            _ => time,
        };
    }

    /// <summary>Thời điểm sớm nhất được đứng dậy bắn khi đang núp.</summary>
    public float CoverReadyTime { get; set; }

    public CoverSpot Cover => _cover;

    /// <summary>Đang đứng ở chỗ nấp và vật che vẫn chắn giữa NPC và Target.</summary>
    public bool IsInCover =>
        _cover.Cover != null && _cover.Cover.enabled && _cover.Cover.gameObject.activeInHierarchy
        && FlatDistance(transform.position, _cover.Point) <= InCoverDistance
        && TakeCoverAction.Protects(_cover.Cover, transform.position, ThreatPosition, CoverProtectAngle);

    /// <summary>Vừa tới chỗ nấp: ngồi xuống (anim Crouch chạy 1 lần), chờ CrouchSettleTime rồi mới được đứng dậy bắn.</summary>
    public void EnterCover(CoverSpot spot)
    {
        _cover = spot;
        _crouchInPlace = false;
        CoverReadyTime = Time.time + _crouchSettleTime;
        SetCrouch(true);
    }

    public void LeaveCover()
    {
        _cover = default;
        _crouchInPlace = false;
        SetCrouch(false);
    }

    /// <summary>Không có chỗ nấp nào (hết đạn, hết bom): ngồi thụp tại chỗ cho tới khi LeaveCover / EnterCover.</summary>
    public void CrouchInPlace()
    {
        _crouchInPlace = true;
        SetCrouch(true);
    }

    /// <summary>Chỉ đổi bool khi giá trị thay đổi, để mỗi lần nấp anim Crouch chỉ vào 1 lần.</summary>
    public void SetCrouch(bool value)
    {
        if (_crouching == value) return;
        _crouching = value;
        if (_animator != null) _animator.SetBool(IsCrouchingHash, value);
    }

    /// <summary>Mọi NPC đang bật trong scene (bom dùng để tránh / gây sát thương cho NPC kể cả khi NPC không có collider).</summary>
    public static readonly List<NPC> Active = new();

    private void OnEnable() => Active.Add(this);
    private void OnDisable() => Active.Remove(this);

    private void Awake()
    {
    	ApplyStats();
        InitAgent(); 
        if (_behaviorAgent == null) _behaviorAgent = GetComponent<BehaviorGraphAgent>();
        if (_hasSpawnRoute) Set(WayPointsVar, new List<GameObject>(_wayPoints));
        _animator = GetComponentInChildren<Animator>();
        _weaponHolder = GetComponentInChildren<NPCWeaponHolder>();
        _morale = GetComponent<NPCMorale>();
        if (_voice == null) _voice = GetComponent<NPCVoice>();
        NPCWorldListener.Ensure(); // tiếng súng người chơi / tiếng cửa -> NPCHearing
        if (!TryGetComponent(out Teammate _)) NPCDoorPassage.Ensure(gameObject); // Teammate tự thêm TeammateDoorPassage
        NPCNoiseAttention.Ensure(gameObject); // nghe tiếng súng: quay về hướng tiếng súng
        NPCIdleVariety.Ensure(gameObject); // đứng im lâu: phát idle ngẫu nhiên (nhìn quanh, kiểm tra súng...)
    }

    private void Start() => SyncWithBlackboard();

    private void Update()
    {
        if (IsDead || IsSurrendered) return;

        // Đang rút / ném bom thì chờ ném xong mới đầu hàng (không để bom kẹt trên tay).
        if (_surrenderPending)
        {
            Surrender();
            if (IsSurrendered) return;
        }

        UpdatePerception();

        // Rời chỗ nấp (bị đẩy đi, Target vòng ra sau vật che...) thì đứng dậy.
        if (_cover.Cover != null && !IsInCover) LeaveCover();
        else if (_crouching && _cover.Cover == null && !_crouchInPlace) SetCrouch(false);

        if (_regenPerSecond <= 0f || _health >= _maxHealth || Time.time - _lastHitTime < _regenDelay)
            return;

        _health = Mathf.Min(_maxHealth, _health + _regenPerSecond * Time.deltaTime);
        Set(HealthVar, _health);
    }

    private void UpdatePerception()
    {
        if (Time.time < _nextPerception) return;
        _nextPerception = Time.time + PerceptionInterval;

        ChooseTarget();
        // Không "thấy" xác / người chơi đã chết: không tự giao chiến lại với mục tiêu đã hết.
        CanSeeTarget = IsValidTarget(_target) && NPCConditionUtils.CanSee(gameObject, _target, _viewDistance, _viewAngle);
        if (CanSeeTarget) Alert();

        // Nghi phạm vừa phát hiện cảnh sát: "Cops!" (đồng đội hô "Contact!" qua Teammate).
        bool alerted = IsAlerted;
        bool wasAlerted = _wasAlerted;
        if (alerted && !_wasAlerted && CanSeeTarget && _team == Team.Suspect) Say(NPCVoiceLine.Spotted);
        _wasAlerted = alerted;
        // Hết giao chiến (mất dấu quá AlertMemory giây / mục tiêu chết hết): đứng dậy khỏi chỗ nấp để đi tuần tra như mặc định.
        if (wasAlerted && !alerted && !IsSurrendered && !IsDead && (_cover.Cover != null || _crouchInPlace)) LeaveCover();
    }

    // ---------- Chọn mục tiêu theo phe ----------

    /// <summary>Kẻ vừa bắn / đang chĩa súng vào NPC này (đồng đội gọi mỗi frame khi ngắm, súng người chơi khi bắn trúng).</summary>
    public void NotifyAttackedBy(GameObject attacker)
    {
        if (attacker == null || IsDead) return;
        _lastAttacker = attacker;
        _lastAttackedTime = Time.time;
    }

    private bool IsValidTarget(GameObject go)
    {
        if (go == null || !go.activeInHierarchy) return false;
        // Nghi phạm nhận biết cảnh sát bằng tag: người chơi (NPCTags.Player) và đồng đội (NPCTags.Teammate).
        if (!go.TryGetComponent(out NPC npc))
            return _team == Team.Suspect && go.CompareTag(NPCTags.Player) && !SwatPlayerHealth.IsPlayerDead(go); // còn sống
        if (npc.IsDead || npc.IsSurrendered) return false;
        return _team == Team.Suspect ? go.CompareTag(NPCTags.Teammate) : npc._team != _team;
    }

    private void ChooseTarget()
    {
        bool currentValid = IsValidTarget(_target);
        // Phe Police không có mục tiêu mặc định: mục tiêu chết / đầu hàng thì bỏ.
        if (!currentValid && _team == Team.Police && _target != null) SwitchTarget(null);
        if (currentValid && Time.time - _targetChosenTime < _targetHoldTime) return;

        GameObject best = null;
        float bestScore = float.PositiveInfinity;
        if (_team == Team.Suspect)
        {
            if (_player == null) _player = FindTargetByTag();
            if (_player != null && IsValidTarget(_player)) Consider(_player, -_playerPriority, ref best, ref bestScore); // người chơi chết thì thôi
        }
        foreach (NPC npc in Active)
        {
            if (npc == this || !IsValidTarget(npc.gameObject)) continue;
            Consider(npc.gameObject, 0f, ref best, ref bestScore);
        }

        if (best != null && best != _target) SwitchTarget(best);
        // Phe Suspect: mục tiêu cũ (đồng đội) đã chết mà không thấy ai thì quay về người chơi như trước.
        // Không nhớ vị trí / không giao chiến tiếp với mục tiêu cũ (vd. xác đồng đội): chưa thấy người chơi thì thôi cảnh giác.
        else if (best == null && !currentValid && _team == Team.Suspect && _player != null && _target != _player && IsValidTarget(_player))
        {
            SwitchTarget(_player);
            ForgetTarget();
        }
    }

    /// <summary>
    /// Mục tiêu go hợp lệ để tấn công: còn bật trong scene, còn sống (NPC / con tin chưa chết, người chơi chưa chết).
    /// Node của graph dùng để không bắn / đuổi / ném bom vào xác.
    /// </summary>
    public static bool IsAliveTarget(GameObject go)
    {
        if (go == null || !go.activeInHierarchy) return false;
        if (go.TryGetComponent(out NPCAgentBase agent)) return !agent.IsDead; // NPC hoặc Hostage
        return !SwatPlayerHealth.IsPlayerDead(go);
    }

    /// <summary>Mục tiêu đang nhắm vừa chết: chọn lại ngay (không chờ lượt quét / TargetHoldTime), không bắn tiếp vào xác.</summary>
    private void OnTargetDied()
    {
        if (IsDead || IsSurrendered) return;
        _targetChosenTime = float.NegativeInfinity;
        ChooseTarget();
        if (_target == null || !IsValidTarget(_target))
        {
            if (_target != null && _team == Team.Police) SwitchTarget(null);
            ForgetTarget();
            return;
        }
        CanSeeTarget = NPCConditionUtils.CanSee(gameObject, _target, _viewDistance, _viewAngle);
        if (CanSeeTarget) Alert();
    }

    /// <summary>
    /// Bị bắn / trúng nổ: nhắm ngay kẻ tấn công (bỏ qua TargetHoldTime, kể cả khi không nhìn thấy: biết hướng đạn tới) để
    /// bắn trả. Kẻ tấn công phải là phe địch còn sống (cùng phe bắn nhầm thì bỏ qua).
    /// </summary>
    private bool ReactToAttacker(GameObject source)
    {
        if (source == null || IsSurrendered) return false;
        NPC shooter = source.GetComponentInParent<NPC>();
        GameObject attacker = shooter != null ? shooter.gameObject : source;
        if (attacker == gameObject) return false;
        if (shooter == null && _team == Team.Suspect)
        {
            if (_player == null) _player = FindTargetByTag();
            if (_player != null && (attacker.transform.IsChildOf(_player.transform) || _player.transform.IsChildOf(attacker.transform)))
                attacker = _player;
        }
        if (!IsValidTarget(attacker)) return false;
        NotifyAttackedBy(attacker);
        if (_target != attacker) SwitchTarget(attacker);
        _targetChosenTime = Time.time;
        CanSeeTarget = NPCConditionUtils.CanSee(gameObject, attacker, _viewDistance, _viewAngle);
        return true;
    }

    private void Consider(GameObject candidate, float bonus, ref GameObject best, ref float bestScore)
    {
        if (!NPCConditionUtils.CanSee(gameObject, candidate, _viewDistance, _viewAngle)) return;
        float score = FlatDistance(transform.position, candidate.transform.position) + bonus;
        if (candidate == _lastAttacker && Time.time - _lastAttackedTime <= AttackerMemory) score -= 1000f;
        if (score < bestScore)
        {
            bestScore = score;
            best = candidate;
        }
    }

    /// <summary>Đổi mục tiêu do tự chọn (khác SetTarget: không quên vị trí đã thấy, mục tiêu mới đang được nhìn thấy).</summary>
    private void SwitchTarget(GameObject target)
    {
        _target = target;
        _targetChosenTime = Time.time;
        if (target == null) ForgetTarget();
        Set(TargetVar, _target);
    }

    private void Alert()
    {
        if (_target == null) return;
        _lastSeenTime = Time.time;
        LastKnownTargetPosition = _target.transform.position;
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = b.y = 0f;
        return Vector3.Distance(a, b);
    }

    /// <summary>Đạn bắn từ hitFrom (vùng trúng random theo thống kê nhắm thân).</summary>
    /// <remarks>Đặt tên khác TakeDamage để SendMessage("TakeDamage") không bị nhầm overload.</remarks>
    public void TakeDamageFrom(float amount, Vector3 hitFrom) => ApplyDamage(DamageInfo.Bullet(amount, hitFrom));

    /// <summary>Súng / lựu đạn của người chơi trúng NPC: người chơi là kẻ tấn công (bắn trả ngay), nguồn sát thương.</summary>
    protected override GameObject OnPlayerWeaponHit()
    {
        if (_player == null) _player = FindTargetByTag();
        NotifyAttackedBy(_player);
        return _player;
    }

    // ---------- Đầu hàng (khuôn chung ở NPCAgentBase.Surrender / Restrain / Flinch; đây là phần riêng của NPC) ----------

    /// <summary>Đang rút / ném bom: hoãn đầu hàng tới khi ném xong (Update gọi lại Surrender).</summary>
    protected override bool DeferSurrender()
    {
        _surrenderPending = _weaponHolder != null && _weaponHolder.IsThrowing;
        return _surrenderPending;
    }

    private bool _surrenderCrouched;

    /// <summary>Tắt graph (từ giờ NPC tự lo anim trúng đạn / chết), rời chỗ nấp, chuẩn bị thả súng.</summary>
    protected override void BeforeSurrender()
    {
        if (_behaviorAgent != null) _behaviorAgent.enabled = false;
        _surrenderCrouched = _crouching; // IsCrouching chọn anim đứng (sDropWeapon1) hay ngồi (cDropWeapon1)
        _cover = default;
        _crouchInPlace = false;
        if (_weaponHolder != null) _weaponHolder.PrepareSurrender();
    }

    protected override void AfterSurrenderAnim() =>
        StartCoroutine(DropWeaponAfter(_surrenderCrouched ? _dropWeaponTimeCrouching : _dropWeaponTimeStanding));

    protected override void AfterSurrender()
    {
        AnySurrendered?.Invoke(this);
        NPCMorale.ReportAllyDown(this, false);
    }

    protected override void AfterRestrained() => AnyRestrained?.Invoke(this);

    private IEnumerator DropWeaponAfter(float delay)
    {
        yield return new WaitForSeconds(delay);
        if (_weaponHolder != null) _weaponHolder.DropWeapon();
    }

    public void SetTarget(GameObject target)
    {
        _target = target;
        ForgetTarget();
        Set(TargetVar, _target);
    }

    // ---------- Sát thương (khuôn chung ở NPCAgentBase.ApplyDamage; đây là phần riêng của NPC) ----------

    /// <summary>Hệ số vùng + giáp (DamageModel.Resolve) -> DamageTakenScale (độ khó / bất tử).</summary>
    protected override float ResolveDamage(DamageInfo info) => DamageModel.Resolve(info, _bodyArmor, _helmet) * _damageTakenScale;

    /// <summary>Bắn trả ngay kẻ vừa bắn mình, kể cả khi giáp / bất tử chặn hết sát thương (vẫn biết mình bị bắn).</summary>
    protected override void OnHit(DamageInfo info)
    {
        if (ReactToAttacker(info.Source)) Alert();
    }

    protected override void HandleDamaged(DamageInfo info, float amount)
    {
        _lastHitTime = Time.time;
        Alert(); // bị bắn thì biết Target ở đâu, kể cả khi đang không nhìn thấy
        LastHitSide = info.HasFrom ? SideOf(info.From) : "Front";
        Set(HealthVar, _health);
        OnDamaged?.Invoke(amount);
        AnyDamaged?.Invoke(this, amount, info);
    }

    protected override void OnHurt(DamageInfo info)
    {
        // Đang thay đạn / rút, ném bom thì không phát anim trúng đạn (cùng layer UpperBody) để anim và model không bị ngắt.
        // Đã đầu hàng: trigger Hit* chạy anim complyHit* / cuffedHit* ở Base Layer (UpperBody bỏ qua khi Surrendered).
        if (_team == Team.Suspect) Say(NPCVoiceLine.Hurt); // đồng đội nói "I'm hit!" qua Teammate
        bool reloading = !IsSurrendered && _weaponHolder != null && (_weaponHolder.IsReloading || _weaponHolder.IsThrowing);
        if (_animator != null && !reloading) _animator.SetTrigger(HitTrigger(LastHitSide));
    }

    /// <summary>
    /// Chết: dừng Behavior Graph ngay (không chờ action đang chạy kết thúc), hạ súng / thả súng, tắt các layer thân trên
    /// (UpperBody không đè lên anim chết), phát anim chết theo hướng trúng đòn (đang quỳ: complyDie*), tắt collider /
    /// agent, giữ xác CorpseLifetime giây. Chỉ chạy một lần.
    /// </summary>
    protected override void Die()
    {
        Say(NPCVoiceLine.Death); // ưu tiên cao nhất, sau đó NPCVoice im hẳn
        Debug.Log($"[NPC] {name} chết ({LastDamage}, hướng {LastHitSide}).", this);

        StopBehaviorGraph(); // node đang chạy dọn dẹp (thả cửa, hạ tay...)
        if (_weaponHolder != null)
        {
            _weaponHolder.StopAiming();
            _weaponHolder.ReleaseLeftHand();
        }
        // Đứng lại ngay: không đi tiếp trong lúc phát anim trúng đạn.
        StopMoving();
        if (_animator != null)
        {
            _animator.SetFloat(MoveXHash, 0f);
            _animator.SetFloat(MoveYHash, 0f);
        }
        _cover = default;
        _crouchInPlace = false;

        OnDied?.Invoke();
        AnyDied?.Invoke(this);
        foreach (NPC other in Active.ToArray())
            if (other != null && other != this && other._target == gameObject) other.OnTargetDied();
        NPCMorale.ReportAllyDown(this, true);

        // Trúng đạn chết: phát anim trúng đạn cho xong (HitX ở UpperBody; đang quỳ: complyHitX / cuffedHitX) rồi mới chết.
        bool bullet = LastDamage.Type == DamageType.Bullet && _animator != null && _hitBeforeDeathMax > 0f;
        if (bullet) _animator.SetTrigger(HitTrigger(LastHitSide));
        BeginDeath(bullet);
    }

    /// <summary>Hết anim trúng đạn: thả súng, tắt layer thân trên, phát anim chết, giữ xác CorpseLifetime giây.</summary>
    protected override void PlayDeath()
    {
        if (_weaponHolder != null && !IsSurrendered) _weaponHolder.DropWeapon(); // súng rơi xuống đất
        if (_animator != null)
            for (int i = 1; i < _animator.layerCount; i++) _animator.SetLayerWeight(i, 0f); // UpperBody không đè anim chết
        // Animator: Surrendered = true thì trigger Die* chuyển sang anim complyDie* (chết khi đang quỳ).
        DieAction.Kill(gameObject, _corpseLifetime);
    }

    // SideOf / HitTrigger (hướng trúng đạn -> trigger Hit*): NPCAgentBase.

    private void SyncWithBlackboard()
    {
        var missing = new List<string>();

        // Thông số: có Stats thì Stats là nguồn chính, ghi đè lên Blackboard. Không có Stats thì lấy từ Blackboard
        // (giá trị <= 0 hoặc chuỗi rỗng coi như chưa gán, giữ giá trị của NPC).
        SyncFloat(AttackRangeVar, ref _attackRange, missing);
        SyncFloat(DamageVar, ref _damage, missing);
        SyncFloat(ViewDistanceVar, ref _viewDistance, missing);
        SyncFloat(ViewAngleVar, ref _viewAngle, missing);
        SyncFloat(HideThresholdVar, ref _hideThreshold, missing);
        SyncFloat(SearchRadiusVar, ref _searchRadius, missing);

        if (!TryGetVariable(CoverTagVar, out BlackboardVariable coverTag)) missing.Add(CoverTagVar);
        else if (_stats == null && coverTag.ObjectValue is string tag && !string.IsNullOrEmpty(tag)) _coverTag = tag;
        else Set(CoverTagVar, _coverTag);

        // WayPoints: Blackboard của prefab không giữ được object trong scene nên thường là list toàn phần tử None.
        // Chỉ lấy list Blackboard khi có ít nhất 1 waypoint thật, không thì dùng list gán trong Inspector.
        // Luôn bỏ phần tử None và ghi lại Blackboard để graph (ô WayPoints có nối biến) đọc đúng list.
        _wayPoints.RemoveAll(w => w == null);
        if (!TryGetVariable(WayPointsVar, out BlackboardVariable wayPoints)) missing.Add(WayPointsVar);
        else
        {
            if (!_hasSpawnRoute && wayPoints.ObjectValue is List<GameObject> list && list.Exists(w => w != null))
                _wayPoints = list.FindAll(w => w != null);
            Set(WayPointsVar, new List<GameObject>(_wayPoints));
        }

        // Target: dùng object trong scene trên Blackboard; trống (hoặc là prefab asset) thì tìm theo tag rồi ghi lại.
        bool hasTargetVar = ReadTargetFromBlackboard();
        if (!hasTargetVar) missing.Add(TargetVar);
        // Phe Police không bắn người chơi: Target chỉ là NPC phe Suspect, tự chọn lúc chạy.
        if (_team == Team.Police && !IsValidTarget(_target)) _target = null;
        if (_target == null && _team == Team.Suspect) _target = FindTargetByTag();
        if (hasTargetVar) Set(TargetVar, _target);

        // Trạng thái lúc chạy: NPC là nguồn.
        if (!Set(HealthVar, _health)) missing.Add(HealthVar);

        if (missing.Count > 0)
            Debug.LogWarning($"[NPC] {name}: Blackboard thiếu biến (hoặc sai kiểu): {string.Join(", ", missing)}", this);
        if (_target == null && _team == Team.Suspect)
            Debug.LogWarning($"[NPC] {name}: chưa có Target (không tìm thấy object tag '{_targetTag}').", this);
        WarnIfOffNavMesh("NPC");
    }

    private void SyncFloat(string variable, ref float field, List<string> missing)
    {
        if (!TryGetVariable(variable, out BlackboardVariable v)) missing.Add(variable);
        else if (_stats == null && v.ObjectValue is float value && value > 0f) field = value;
        else Set(variable, field);
    }

    private void OnDrawGizmosSelected()
    {
        // Ngoài Play: vẽ theo Stats (nếu có), vì bản sao trên NPC chỉ được chép lúc vào màn.
        NPCStats s = !Application.isPlaying ? _stats : null;
        float attackRange = s != null ? s.AttackRange : _attackRange;
        float searchRadius = s != null ? s.SearchRadius : _searchRadius;
        float viewAngle = s != null ? s.ViewAngle : _viewAngle;
        float viewDistance = s != null ? s.ViewDistance : _viewDistance;

        Vector3 pos = transform.position;
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(pos, attackRange);
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(pos, searchRadius);

        DrawViewAndPatrolGizmos(viewDistance, viewAngle);
    }
}
