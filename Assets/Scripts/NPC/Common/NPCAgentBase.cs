using System.Collections;
using System.Collections.Generic;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Events;
using UnityEngine.Serialization;

/// <summary>
/// Lớp cơ sở MỎNG cho mọi NPC có máu (NPC = nghi phạm / đồng đội, Hostage = con tin): chỉ chứa phần mọi NPC đều có.
/// - Máu: MaxHealth, Health, IsDead.
/// - Nhận sát thương: IDamageable (súng / lựu đạn của người chơi), TakeDamage (SendMessage cũ), ApplyDamage(DamageInfo).
///   ApplyDamage là khuôn chung (template method): xác định vùng trúng -> tính sát thương (ResolveDamage) -> trừ máu ->
///   HandleDamaged -> chết (Die) hoặc phản ứng trúng đạn (OnHurt). Lớp con chỉ viết phần khác nhau.
/// - Chết: chạy một lần, dừng Behavior Graph, đứng lại, chờ anim trúng đạn (IsDying) rồi mới phát anim chết (PlayDeath).
/// - Blackboard: Set / TryGetVariable trên BehaviorGraphAgent; đồng bộ Target / WayPoints (SyncWayPointsWithBlackboard,
///   ReadTargetFromBlackboard).
/// - Mục tiêu / nhìn thấy / đi tuần: Target, TargetTag, ViewDistance, ViewAngle, WayPoints, CurrentWayPoint, CanSeeTarget.
/// - Đầu hàng / còng: Surrender, Restrain, Flinch (khuôn chung + hook cho lớp con), IsSurrendered, IsRestrained.
/// - Giọng nói: Say. Thông số dùng chung: ApplyAgentStats(AgentStats).
///
/// - Trả lời cho các component phản xạ chung (NPCNoiseAttention, NPCIdleVariety, NPCStun, NPCBodies...): MayAttendNoise,
///   IsRelaxed, MayLowerGun, HeldByObject, RunsGraphWhenSurrendered, NotifyStunEnded, Speak. Component chung hỏi qua đây, KHÔNG
///   hỏi "có phải Hostage / Teammate không": lớp cha và phần chung không biết tên lớp con.
/// - All: mọi agent đang bật (NPC.Active / Hostage.Active là danh sách riêng từng loại).
///
/// Mọi hành vi riêng (chọn mục tiêu, nấp, sợ hãi, đầu hàng...) vẫn ở lớp con và ở các component ghép thêm (composition):
/// NPCLocomotion, NPCStun, NPCHearing, NPCMorale, Teammate... Không kế thừa thêm tầng nào nữa.
/// Tên trường serialize giữ nguyên như khi còn nằm ở lớp con (_maxHealth, _hitBeforeDeathMax, _behaviorAgent, _target,
/// _targetTag, _viewDistance, _viewAngle, _wayPoints, _kneelColliderHeight, _voice, OnSurrendered / OnRestrained / OnDied)
/// nên prefab / scene không mất dữ liệu.
/// </summary>
public abstract class NPCAgentBase : MonoBehaviour, IDamageable
{
    [Header("Health")]
    [FormerlySerializedAs("_health")]
    [SerializeField] protected float _maxHealth = 100f;
    [Tooltip("Trúng đạn chết: chờ anim trúng đạn phát xong tối đa ngần này (giây) rồi mới phát anim chết. 0 = chết ngay.")]
    [SerializeField] protected float _hitBeforeDeathMax = 2.6f;

    [SerializeField] protected BehaviorGraphAgent _behaviorAgent;

    [Header("Target")]
    [Tooltip("Để trống: tự tìm object có tag TargetTag (vd. XR Origin của người chơi). NPC phe Police bỏ qua.")]
    [SerializeField] protected GameObject _target;
    [SerializeField] protected string _targetTag = "Player";

    [Header("Nhìn thấy")]
    [Tooltip("Nhìn thấy mục tiêu trong khoảng này (m).")]
    [FormerlySerializedAs("_detectionRange")]
    [SerializeField] protected float _viewDistance = 15f;
    [SerializeField, Range(1f, 360f)] protected float _viewAngle = 120f;

    [Header("Đi tuần (dùng khi WayPoints trên Blackboard rỗng)")]
    [SerializeField] protected List<GameObject> _wayPoints = new();

    [Header("Đầu hàng")]
    [Tooltip("Chiều cao collider thân khi quỳ đầu hàng.")]
    [SerializeField] protected float _kneelColliderHeight = 1.1f;

    [Header("Giọng nói")]
    [Tooltip("Trống: lấy CharacterVoice trên object này.")]
    [SerializeField] protected CharacterVoice _voice;

    [Header("Events")]
    public UnityEvent OnSurrendered;
    public UnityEvent OnRestrained;
    public UnityEvent OnDied;

    public const string TargetVar = "Target";
    public const string WayPointsVar = "WayPoints";

    protected static readonly int SurrenderHash = Animator.StringToHash("Surrender");
    protected static readonly int SurrenderedHash = Animator.StringToHash("Surrendered");
    protected static readonly int RestrainHash = Animator.StringToHash("Restrain");
    protected static readonly int FlinchHash = Animator.StringToHash("Flinch");
    protected static readonly int MoveXHash = Animator.StringToHash("MoveX");
    protected static readonly int MoveYHash = Animator.StringToHash("MoveY");

    protected Animator _animator;
    protected CapsuleCollider _body;
    protected float _health;
    private bool _deathHandled;

    public float Health => _health;
    public float MaxHealth => _maxHealth;
    public bool IsDead => _health <= 0f;

    /// <summary>Lần trúng gần nhất (loại, vùng, hướng).</summary>
    public DamageInfo LastDamage { get; private set; }

    /// <summary>Đang phát anim trúng đạn trước khi chết (đã IsDead nhưng chưa phát anim chết).</summary>
    public bool IsDying { get; private set; }

    /// <summary>Đã chạy Die (chỉ chạy một lần).</summary>
    protected bool DeathHandled => _deathHandled;

    protected virtual void Reset() => _behaviorAgent = GetComponent<BehaviorGraphAgent>();

    /// <summary>Mọi agent (nghi phạm, đồng đội, con tin) đang bật trong scene.</summary>
    public static readonly List<NPCAgentBase> All = new();

    protected virtual void OnEnable() => All.Add(this);
    protected virtual void OnDisable()
    {
        All.Remove(this);
        _complying = false; // coroutine chờ quỳ đã dừng theo object
    }

    /// <summary>
    /// Lấy các tham chiếu chung, hồi đầy máu, ghi tuyến tuần tra đặt lúc sinh (SetSpawnRoute) lên Blackboard. Lớp con gọi
    /// trong Awake (sau khi chép Stats).
    /// </summary>
    protected void InitAgent()
    {
        if (_behaviorAgent == null) _behaviorAgent = GetComponent<BehaviorGraphAgent>();
        _animator = GetComponentInChildren<Animator>();
        _body = GetComponent<CapsuleCollider>();
        if (_voice == null) _voice = GetComponent<CharacterVoice>();
        _health = _maxHealth;
        if (_hasSpawnRoute) Set(WayPointsVar, new List<GameObject>(_wayPoints));
    }

    /// <summary>Gắn các component phản xạ mọi NPC đều có (chưa có thì thêm). Lớp con gọi cuối Awake.</summary>
    protected void EnsureSharedComponents()
    {
        NPCWorldListener.Ensure(); // tiếng súng người chơi / tiếng cửa -> NPCHearing
        NPCFurnitureObstacles.Ensure(); // đồ thấp (bàn trà...): đi vòng, không leo lên
        NPCNoiseAttention.Ensure(gameObject); // nghe tiếng súng: quay về hướng tiếng súng
        NPCGrounding.Ensure(gameObject); // chân, gối đặt đúng trên sàn thật ở mọi tư thế
        NPCFootsteps.Ensure(gameObject); // tiếng bước chân khi đi, chạy
        NPCHitboxes.Ensure(gameObject); // hitbox theo xương: bắn trúng tay chân thò ra ngoài capsule
        NPCIdleVariety.Ensure(gameObject); // đứng im lâu: phát idle ngẫu nhiên (nhìn quanh, đổi chân, kiểm tra súng...)
    }

    /// <summary>Chép phần thông số chung (AgentStats) vào agent. Lớp con gọi trong ApplyStats của nó.</summary>
    protected virtual void ApplyAgentStats(AgentStats stats)
    {
        if (stats == null) return;
        _maxHealth = stats.MaxHealth;
        _hitBeforeDeathMax = stats.HitBeforeDeathMax;
        _targetTag = stats.TargetTag;
        _viewDistance = stats.ViewDistance;
        _viewAngle = stats.ViewAngle;
        _kneelColliderHeight = stats.KneelColliderHeight;
    }

    // ---------- Mục tiêu / nhìn thấy / đi tuần ----------

    public GameObject Target => _target;
    public string TargetTag => _targetTag;
    public float ViewDistance => _viewDistance;
    public float ViewAngle => _viewAngle;
    public List<GameObject> WayPoints => _wayPoints;

    /// <summary>Mỗi lượt quét nhìn thấy / chọn mục tiêu cách nhau ngần này (giây).</summary>
    protected const float PerceptionInterval = 0.1f;

    private bool _hasSpawnRoute;

    /// <summary>Đặt tuyến tuần tra lúc sinh NPC (MainMissionController): được ưu tiên hơn WayPoints trên Blackboard.</summary>
    public void SetSpawnRoute(IEnumerable<GameObject> route)
    {
        _wayPoints = new List<GameObject>(route);
        _hasSpawnRoute = true;
    }

    /// <summary>Waypoint đang đi tới, do NPCHasNextWayPoint ghi và NPCMoveToWayPoint đọc khi ô chưa nối Blackboard.</summary>
    public GameObject CurrentWayPoint { get; set; }

    /// <summary>Đang nhìn thấy Target (cập nhật mỗi lượt quét của lớp con).</summary>
    public bool CanSeeTarget { get; protected set; }

    /// <summary>Object trong scene có tag TargetTag (null nếu không có / tag trống).</summary>
    protected GameObject FindTargetByTag() => string.IsNullOrEmpty(_targetTag) ? null : GameObject.FindWithTag(_targetTag);

    /// <summary>
    /// WayPoints: Blackboard của prefab không giữ được object trong scene nên thường là list toàn phần tử None.
    /// Chỉ lấy list Blackboard khi có ít nhất 1 waypoint thật, không thì dùng list gán trong Inspector.
    /// Đã có tuyến đặt lúc sinh (SetSpawnRoute) thì không lấy list Blackboard.
    /// Luôn bỏ phần tử None và ghi lại Blackboard để graph (ô WayPoints có nối biến) đọc đúng list.
    /// Trả false nếu Blackboard không có biến WayPoints.
    /// </summary>
    protected bool SyncWayPointsWithBlackboard()
    {
        _wayPoints.RemoveAll(w => w == null);
        if (!TryGetVariable(WayPointsVar, out BlackboardVariable wayPoints)) return false;
        if (!_hasSpawnRoute && wayPoints.ObjectValue is List<GameObject> list && list.Exists(w => w != null))
            _wayPoints = list.FindAll(w => w != null);
        Set(WayPointsVar, new List<GameObject>(_wayPoints));
        return true;
    }

    /// <summary>Target trên Blackboard là object trong scene (không phải prefab asset) thì lấy. Trả false nếu Blackboard không có biến Target.</summary>
    protected bool ReadTargetFromBlackboard()
    {
        if (!TryGetVariable(TargetVar, out BlackboardVariable target)) return false;
        if (target.ObjectValue is GameObject go && go != null && go.scene.IsValid()) _target = go;
        return true;
    }

    /// <summary>Cảnh báo khi NavMeshAgent không đứng trên NavMesh (chưa bake NavMesh cho scene).</summary>
    protected void WarnIfOffNavMesh(string logTag)
    {
        if (TryGetComponent(out NavMeshAgent agent) && agent.enabled && !agent.isOnNavMesh)
            Debug.LogWarning($"[{logTag}] {name}: không đứng trên NavMesh nên không di chuyển được. Hãy bake NavMesh cho scene.", this);
    }

    /// <summary>Gizmo: hình quạt tầm nhìn (vàng) và tuyến đi tuần (xanh lá).</summary>
    protected void DrawViewAndPatrolGizmos(float viewDistance, float viewAngle)
    {
        Vector3 pos = transform.position;
        Gizmos.color = Color.yellow;
        Vector3 eye = pos + Vector3.up * NPCConditionUtils.EyeHeight;
        Vector3 left = Quaternion.Euler(0f, -viewAngle * 0.5f, 0f) * transform.forward;
        Vector3 right = Quaternion.Euler(0f, viewAngle * 0.5f, 0f) * transform.forward;
        Gizmos.DrawLine(eye, eye + left * viewDistance);
        Gizmos.DrawLine(eye, eye + right * viewDistance);

        Gizmos.color = Color.green;
        for (int i = 0; i < _wayPoints.Count; i++)
        {
            if (_wayPoints[i] == null) continue;
            GameObject next = _wayPoints[(i + 1) % _wayPoints.Count];
            Gizmos.DrawSphere(_wayPoints[i].transform.position, 0.2f);
            if (next != null) Gizmos.DrawLine(_wayPoints[i].transform.position, next.transform.position);
        }
    }

    // ---------- Nhận sát thương ----------

    // m: capsule theo xương nhỏ hơn model (mũ, giáp, giày rộng hơn tới 8 cm). Đạn người chơi đi sát trong khoảng này vẫn trúng.
    private const float MissMargin = 0.08f;

    /// <summary>Hệ thống cũ: SendMessage("TakeDamage", float) khi không biết hướng bắn (coi như đạn, vùng random).</summary>
    public void TakeDamage(float amount) => ApplyDamage(new DamageInfo { Amount = amount, Type = DamageType.Bullet });

    /// <summary>
    /// Súng / lựu đạn của người chơi (IDamageable, Gun.cs / VRGrenade.cs không sửa). Phân biệt: có quả VRGrenade vừa nổ
    /// gần đó = nổ; không thì đạn, vùng trúng tính từ điểm trúng thật (headshot của người chơi x3).
    /// Đạn chỉ sượt capsule gốc, đường đạn không qua phần thân nào (cách quá MissMargin): không trúng, không tính gì.
    /// </summary>
    void IDamageable.ApplyDamage(float damage, RaycastHit hit)
    {
        if (DamageSources.TryFindExplodingGrenade(hit.point, out Vector3 center))
        {
            ApplyDamage(DamageInfo.Explosion(damage, center, OnPlayerWeaponHit()));
            return;
        }
        bool onRoot = !IsDead && hit.collider is CapsuleCollider && hit.collider.transform == transform;
        Vector3 shot = default;
        bool shotKnown = onRoot && DamageSources.TryFindShotDirection(hit, out shot);
        if (shotKnown && !NPCBullet.BodyHit(this, hit.point - shot * 0.05f, shot, 1.2f, out _, out _, MissMargin)) return;

        GameObject source = OnPlayerWeaponHit();
        Transform head = PlayerRig.Head;
        GameObject fallback = source != null ? source : ShotFallbackOrigin;
        Vector3 from = head != null ? head.position : fallback != null ? fallback.transform.position : hit.point + hit.normal;

        // Máu chảy từ chỗ trúng: capsule của NPC còn sống thì dò theo xương để lấy điểm trúng thật trên người.
        // Trúng thẳng hitbox (tay chân thò ra ngoài capsule): điểm trúng đã đúng, chỉ cần lấy xương.
        Vector3 dir = shotKnown ? shot : (hit.point - from).sqrMagnitude > 1e-6f ? (hit.point - from).normalized : -hit.normal;
        Vector3 point = hit.point;
        Transform bone = hit.collider != null ? NPCHitboxes.BoneOf(hit.collider) : transform;
        if (onRoot &&
            NPCBullet.BodyHit(this, hit.point - dir * 0.05f, dir, 1.2f, out Vector3 bodyPoint, out Transform bodyBone))
        {
            point = bodyPoint;
            bone = bodyBone;
        }
        NPCBlood.OnBulletHit(this, point, dir, bone, 500f);
        ApplyDamage(DamageInfo.Bullet(damage, from, source).WithPoint(point));
    }

    /// <summary>
    /// Nhận sát thương (hệ thống mới): vùng trúng (từ điểm trúng, không có thì random theo thống kê) -> ResolveDamage
    /// (hệ số vùng, giáp...) -> trừ máu. Hết máu: chết NGAY (Die), không chờ Behavior Graph.
    /// </summary>
    public void ApplyDamage(DamageInfo info)
    {
        if (IsDead)
        {
            // Xác: không trừ máu nữa, chỉ đẩy ragdoll (bắn vào xác thì xác giật theo đạn).
            if (TryGetComponent(out NPCRagdoll corpse)) corpse.OnCorpseHit(info);
            return;
        }
        if (info.Amount <= 0f) return;
        if (!info.ZoneKnown)
            info = info.WithZone(info.HasPoint && info.Type == DamageType.Bullet ? DamageModel.ZoneOf(gameObject, info.Point)
                : info.Type == DamageType.Bullet ? DamageModel.RollAimedZone(0.5f) : HitZone.Torso);
        float amount = ResolveDamage(info);
        LastDamage = info;
        OnHit(info); // kể cả khi giáp / bất tử chặn hết sát thương
        if (amount <= 0f) return;

        _health = Mathf.Max(0f, _health - amount);
        HandleDamaged(info, amount);

        if (IsDead)
        {
            if (_deathHandled) return;
            _deathHandled = true;
            Die();
            return;
        }
        OnHurt(info);
    }

    /// <summary>Người chơi vừa bắn trúng (trước khi tính sát thương). Trả kẻ bắn (nguồn sát thương), không biết thì null.</summary>
    protected virtual GameObject OnPlayerWeaponHit() => null;

    /// <summary>Không biết kẻ bắn và không có đầu người chơi: lấy vị trí object này làm hướng bắn.</summary>
    protected virtual GameObject ShotFallbackOrigin => null;

    /// <summary>Sát thương thực nhận sau hệ số vùng trúng (mặc định không giáp).</summary>
    protected virtual float ResolveDamage(DamageInfo info) => DamageModel.Resolve(info, 0f, 0f);

    /// <summary>Vừa trúng đòn (gọi cả khi sát thương bị chặn hết).</summary>
    protected virtual void OnHit(DamageInfo info) { }

    /// <summary>Vừa mất máu (đã trừ, chưa xét chết).</summary>
    protected abstract void HandleDamaged(DamageInfo info, float amount);

    /// <summary>Trúng đòn mà còn sống: anim trúng đạn, kêu đau...</summary>
    protected abstract void OnHurt(DamageInfo info);

    /// <summary>Hết máu (chạy đúng một lần): dọn dẹp riêng rồi gọi BeginDeath.</summary>
    protected abstract void Die();

    /// <summary>Hết thời gian chờ anim trúng đạn: phát anim chết / ragdoll / xác.</summary>
    protected abstract void PlayDeath();

    // ---------- Chết (phần chung) ----------

    /// <summary>Hướng bắn của lần trúng cuối ở sau lưng.</summary>
    protected bool LastHitFromBack => LastDamage.HasFrom && transform.InverseTransformPoint(LastDamage.From).z < 0f;

    // ---------- Anim trúng đạn theo hướng ----------

    protected static readonly int HitFrontHash = Animator.StringToHash("HitFront");
    protected static readonly int HitBackHash = Animator.StringToHash("HitBack");
    protected static readonly int HitLeftHash = Animator.StringToHash("HitLeft");
    protected static readonly int HitRightHash = Animator.StringToHash("HitRight");

    /// <summary>Phía bị bắn tới ("Front" / "Back" / "Left" / "Right") theo vị trí kẻ bắn so với hướng mặt.</summary>
    protected string SideOf(Vector3 hitFrom)
    {
        Vector3 local = transform.InverseTransformPoint(hitFrom);
        if (Mathf.Abs(local.x) > Mathf.Abs(local.z)) return local.x > 0f ? "Right" : "Left";
        return local.z >= 0f ? "Front" : "Back";
    }

    /// <summary>Trigger anim trúng đạn ứng với phía bị bắn (HitFront / HitBack / HitLeft / HitRight).</summary>
    protected static int HitTrigger(string side) => side switch
    {
        "Back" => HitBackHash,
        "Left" => HitLeftHash,
        "Right" => HitRightHash,
        _ => HitFrontHash,
    };

    /// <summary>Animator Controller có parameter này (controller cũ / khác loại có thể thiếu trigger Hit*).</summary>
    protected bool HasAnimatorParameter(int hash)
    {
        if (_animator == null) return false;
        foreach (AnimatorControllerParameter p in _animator.parameters)
            if (p.nameHash == hash) return true;
        return false;
    }

    /// <summary>Dừng Behavior Graph ngay (node đang chạy được End để dọn dẹp: thả cửa, hạ tay...).</summary>
    protected void StopBehaviorGraph()
    {
        if (_behaviorAgent == null) return;
        if (_behaviorAgent.enabled) _behaviorAgent.End();
        _behaviorAgent.enabled = false;
    }

    /// <summary>Đứng lại ngay: tắt NPCLocomotion, dừng NavMeshAgent.</summary>
    protected void StopMoving()
    {
        if (TryGetComponent(out NPCLocomotion locomotion)) locomotion.enabled = false;
        if (NPCActionUtils.TryGetAgent(gameObject, out NavMeshAgent agent))
        {
            agent.ResetPath();
            agent.velocity = Vector3.zero;
            agent.isStopped = true;
        }
    }

    /// <summary>Thu collider thân khi quỳ (đầu hàng).</summary>
    protected void ShrinkBody(float height)
    {
        if (_body == null) return;
        _body.height = Mathf.Min(_body.height, height);
        _body.center = new Vector3(_body.center.x, _body.height * 0.5f, _body.center.z);
    }

    /// <summary>waitHit: chờ anim trúng đạn phát xong (tối đa HitBeforeDeathMax giây, IsDying = true) rồi PlayDeath.</summary>
    protected void BeginDeath(bool waitHit) => StartCoroutine(DieAfterHit(waitHit));

    private IEnumerator DieAfterHit(bool waitHit)
    {
        IsDying = true;
        if (waitHit) yield return NPCHitReaction.WaitForHit(_animator, _hitBeforeDeathMax);
        IsDying = false;
        PlayDeath();
    }

    // ---------- Đầu hàng / còng (phần chung; lớp con thêm phần riêng qua các hook) ----------

    public bool IsSurrendered { get; private set; }
    public bool IsRestrained { get; private set; }

    /// <summary>Time.time lúc đầu hàng (chưa đầu hàng: vô cực).</summary>
    public float SurrenderedAt { get; private set; } = float.PositiveInfinity;

    /// <summary>Giây: chịu hàng rồi thì chờ ngẫu nhiên 0..ngần này mới nói và quỳ (SWAT 4: MaxInitialDelayTime = 1).</summary>
    public const float MaxComplyDelay = 1f;

    private bool _complying;

    /// <summary>Đã quyết định đầu hàng sau khi bị hô, đang chờ tới lúc nói và quỳ (không bắn, không ném bom nữa).</summary>
    public bool IsComplying => _complying && !IsDead && !IsSurrendered;

    /// <summary>Chưa quỳ được dù hết thời gian chờ (con tin còn bị giữ).</summary>
    protected virtual bool ComplyBlocked => false;

    /// <summary>
    /// Bị hô và chịu hàng: quyết định ngay, sau 0..MaxComplyDelay giây mới Surrender (nói câu Comply và quỳ cùng lúc), để
    /// nhiều người không quỳ đồng loạt. Trả false nếu đã chết / đã đầu hàng / đang chờ sẵn.
    /// </summary>
    public bool ComplyAfterDelay()
    {
        if (IsDead || IsSurrendered || _complying) return false;
        _complying = true;
        StartCoroutine(ComplyRoutine());
        return true;
    }

    private IEnumerator ComplyRoutine()
    {
        yield return new WaitForSeconds(Random.Range(0f, MaxComplyDelay));
        while (ComplyBlocked && !IsDead) yield return null;
        if (!_complying) yield break;
        _complying = false;
        Surrender();
    }

    /// <summary>
    /// Đầu hàng: đứng lại, quỳ giơ tay (trigger Surrender, bool Surrendered), thu collider thân, nói câu Comply.
    /// Trả false nếu đã chết / đã đầu hàng. DeferSurrender trả true thì hoãn (vẫn trả true).
    /// </summary>
    public bool Surrender()
    {
        if (IsDead || IsSurrendered) return false;
        if (DeferSurrender()) return true;
        IsSurrendered = true;
        SurrenderedAt = Time.time;

        BeforeSurrender();
        StopMoving();
        if (_animator != null)
        {
            _animator.SetFloat(MoveXHash, 0f);
            _animator.SetFloat(MoveYHash, 0f);
            _animator.SetBool(SurrenderedHash, true);
            _animator.SetTrigger(SurrenderHash);
        }
        AfterSurrenderAnim();
        ShrinkBody(_kneelColliderHeight);

        Say(VoiceLine.Comply);
        OnSurrendered?.Invoke();
        ObserverManager.InvokeEvent(CONST.NPC_SURRENDERED, gameObject);
        AfterSurrender();
        return true;
    }

    /// <summary>Còng tay (đã đầu hàng). Trả false nếu chưa đầu hàng / đã còng / đã chết.</summary>
    public bool Restrain()
    {
        if (IsDead || !IsSurrendered || IsRestrained) return false;
        IsRestrained = true;
        if (_animator != null) _animator.SetTrigger(RestrainHash);
        AfterRestrain();
        OnRestrained?.Invoke();
        ObserverManager.InvokeEvent(CONST.NPC_RESTRAINED, gameObject);
        AfterRestrained();
        return true;
    }

    /// <summary>Giật mình (nổ gần, bị còng) khi đang quỳ đầu hàng.</summary>
    public void Flinch()
    {
        if (IsDead || !IsSurrendered) return;
        if (_animator != null) _animator.SetTrigger(FlinchHash);
        OnFlinch();
    }

    /// <summary>Hoãn đầu hàng (vd. đang ném bom). true = chưa đầu hàng lúc này.</summary>
    protected virtual bool DeferSurrender() => false;

    /// <summary>Vừa đặt IsSurrendered, trước khi dừng di chuyển và phát anim.</summary>
    protected virtual void BeforeSurrender() { }

    /// <summary>Ngay sau khi phát anim đầu hàng (trước khi thu collider, nói Comply).</summary>
    protected virtual void AfterSurrenderAnim() { }

    /// <summary>Cuối Surrender (sau event OnSurrendered).</summary>
    protected virtual void AfterSurrender() { }

    /// <summary>Vừa phát anim bị còng (trước event OnRestrained).</summary>
    protected virtual void AfterRestrain() { }

    /// <summary>Cuối Restrain (sau event OnRestrained).</summary>
    protected virtual void AfterRestrained() { }

    protected virtual void OnFlinch() { }

    // ---------- Nhận biết mối đe dọa ----------

    /// <summary>Bị đe dọa (bị hô, đạn sượt qua, nổ gần).</summary>
    public abstract void NotifyThreat();

    /// <summary>NPCStun báo vừa bị choáng.</summary>
    public abstract void NotifyStunned();

    /// <summary>NPCStun báo hết choáng (kể cả khi hết vì chết / đầu hàng).</summary>
    public virtual void NotifyStunEnded() { }

    // ---------- Trả lời cho các component phản xạ chung (lớp con ghi đè phần khác nhau) ----------

    /// <summary>Được quay mặt về hướng tiếng súng lúc này (NPCNoiseAttention).</summary>
    public virtual bool MayAttendNoise => !IsDead && !IsSurrendered;

    /// <summary>Đang rảnh: được phát idle ngẫu nhiên (NPCIdleVariety).</summary>
    public virtual bool IsRelaxed => !IsDead && !IsDying && !IsSurrendered;

    /// <summary>Đang giơ súng canh nhưng được tạm hạ súng để phát idle (NPCIdleVariety).</summary>
    public virtual bool MayLowerGun => false;

    /// <summary>Nghi phạm nghe bước chân của người này thì đi xem (NPCFootsteps). Đồng bọn và con tin thì không.</summary>
    public virtual bool FootstepsAlertSuspects => false;

    /// <summary>Ai đang giữ sát người này (con tin bị khống chế). Hai bên không chặn nhau, người bị giữ không tự tránh đường.</summary>
    public virtual GameObject HeldByObject => null;

    /// <summary>Đầu hàng rồi Behavior Graph vẫn chạy (con tin chờ còng). false: NPC tự lo, NPCStun không bật lại graph.</summary>
    public virtual bool RunsGraphWhenSurrendered => false;

    // ---------- Giọng nói ----------

    /// <summary>Nói một câu qua CharacterVoice (không có CharacterVoice / chưa có clip thì bỏ qua). CharacterVoice lo ưu tiên, cooldown.</summary>
    public bool Say(VoiceLine line)
    {
        if (_voice == null && !TryGetComponent(out _voice)) return false;
        return _voice.Play(line);
    }

    /// <summary>Nói theo vai trò đang có (VoiceReactions). Mặc định như Say.</summary>
    public virtual void Speak(VoiceLine line) => Say(line);

    // ---------- Blackboard ----------

    protected bool Set<T>(string variable, T value) => _behaviorAgent != null && _behaviorAgent.SetVariableValue(variable, value);

    // Dùng bản không generic: bản generic không hỗ trợ kiểu UnityEngine.Object (theo tài liệu của BehaviorGraphAgent).
    protected bool TryGetVariable(string variable, out BlackboardVariable value)
    {
        value = null;
        return _behaviorAgent != null && _behaviorAgent.GetVariable(variable, out value);
    }
}
