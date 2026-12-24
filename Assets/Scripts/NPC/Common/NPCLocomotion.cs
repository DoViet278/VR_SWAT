using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Di chuyển NPC_M4A1 kiểu "quay rồi đi thẳng", chỉ dùng clip đi tới.
///
/// MoveX/MoveY là hướng đi theo WORLD (Y của tham số = trục Z của scene). Độ lớn 1 = đi bộ, 2 = chạy.
/// Blend tree Locomotion/Crouch đặt clip đi tới ở mọi hướng nên hướng nào cũng phát clip đi tới.
///
/// Chống trượt chân:
/// - Clip đi/chạy là in-place (không có root motion), nên tốc độ di chuyển phải khớp với bước chân của clip.
///   WalkSpeed / RunSpeed / CrouchWalkSpeed là tốc độ đo từ bước chân của từng clip.
/// - Foot plant (mặc định): thân NPC tiến theo hướng đang quay mặt với tốc độ ĐO TỪ BÀN CHÂN ĐANG CHẠM ĐẤT trong pose
///   Animator vừa tính (LateUpdate): chân trụ lùi về sau bao nhiêu thì thân tiến bấy nhiêu, nên chân trụ đứng yên trên
///   sàn với mọi clip, mọi rig (chân dài / ngắn), mọi mức blend idle-walk-run và lúc ngồi. Không cần chỉnh tay tốc độ.
/// - Cơ chế lai: chỉ khoá chân khi đang đi đều (blend ≥ FootPlantMinBlend) và còn xa đích (≥ FootPlantArriveDistance).
///   Nhích chậm / đoạn cuối trước khi dừng thì đi theo tốc độ của blend để tới ĐÚNG chỗ (tay nắm cửa, điểm stack...).
/// - Dự phòng (tắt foot plant, đoạn cuối, hoặc Animator bị cull nên xương không cập nhật): tốc độ suy ra từ MoveX/MoveY
///   ĐANG PHÁT trong Animator (đã làm mượt) qua Walk/Run/Crouch Speed.
/// - Clip bước chéo (TravelYaw đo từ chân trụ): thân quay mặt bù ngược lại để hướng đi thực tế vẫn trùng đường agent.
/// - Không bao giờ đi giật lùi: nửa giây khoá chân mà thân không tiến đủ thì chuyển sang tốc độ theo blend.
/// - NavMeshAgent chỉ tìm đường (updatePosition = false): agent không tự đẩy NPC đi ngang ở khúc cua.
///   Vị trí vẫn bị giới hạn trên NavMesh qua agent.nextPosition.
/// - Blend tree trộn clip đứng (dài, vd. 7.5 s) với clip đi (0.83 s): Unity chạy cả tree theo độ dài trung bình có trọng số
///   nên clip đi bị chậm hẳn lại lúc tăng / giảm tốc (blend 0.6 chỉ còn 24 % tốc độ thật) -> bước chân không khớp tốc độ, trượt.
///   Controller có tham số float LocoSpeed (hệ số tốc độ của state Locomotion / Crouch) thì mỗi frame đặt hệ số bù để
///   phần clip đi luôn chạy đúng tốc độ thật (UpdateLocoSpeed). Không có tham số thì bỏ qua.
/// - Đang ngồi (Crouch) thì tốc độ tối đa là CrouchWalkSpeed, dù agent muốn đi nhanh hơn.
/// - Lệch hướng nhỏ: vừa xoay vừa đi chậm lại theo góc lệch. Lệch lớn: dừng lại, phát TurnLeft / TurnRight / Turn180.
/// </summary>
[RequireComponent(typeof(Animator))]
public class NPCLocomotion : MonoBehaviour
{
    private const float MaxMoveMagnitude = 2f;
    private const float TurnEnterTimeout = 0.5f;

    private static readonly int MoveXHash = Animator.StringToHash("MoveX");
    private static readonly int MoveYHash = Animator.StringToHash("MoveY");
    private static readonly int IsCrouchingHash = Animator.StringToHash("IsCrouching");
    private static readonly int TurnLeftHash = Animator.StringToHash("TurnLeft");
    private static readonly int TurnRightHash = Animator.StringToHash("TurnRight");
    private static readonly int Turn180Hash = Animator.StringToHash("Turn180");
    private static readonly int LocomotionStateHash = Animator.StringToHash("Locomotion");
    private static readonly int CrouchStateHash = Animator.StringToHash("Crouch");
    private static readonly int LocoSpeedHash = Animator.StringToHash("LocoSpeed");

    [Header("Input")]
    [Tooltip("Bật: lấy hướng đi từ NavMeshAgent và tự ghi vào MoveX/MoveY. Tắt: chỉnh MoveX/MoveY trong Animator.")]
    [SerializeField] private bool _driveFromAgent;
    [Tooltip("Khi dùng MoveX/MoveY: di chuyển NPC thật (root motion tắt nên nếu không bật NPC sẽ đi tại chỗ).")]
    [SerializeField] private bool _moveTransform = true;

    [Header("Speed (m/s) khớp bước chân của clip")]
    [Tooltip("Tốc độ bước chân của clip đi bộ (sWalkFWD_dynamic), ứng với độ lớn 1.")]
    [SerializeField] private float _walkSpeed = 1.4f;
    [Tooltip("Tốc độ bước chân của clip chạy (sGangRunFWD), ứng với độ lớn 2.")]
    [SerializeField] private float _runSpeed = 2.7f;
    [Tooltip("Tốc độ bước chân của clip đi khom (cWalkFWD_stealth). Đang ngồi thì không đi nhanh hơn mức này.")]
    [SerializeField] private float _crouchWalkSpeed = 0.45f;
    [Tooltip("Lệch hướng lúc đang đi thì đi chậm lại theo cos(góc lệch), để không đi chéo khỏi đường.")]
    [SerializeField] private bool _slowDownWhenTurning = true;

    [Header("Rotation")]
    [Tooltip("Hướng quay mặt khi ĐỨNG YÊN. Khi đang đi, NPC luôn quay theo hướng đi.")]
    [SerializeField] private Transform _lookTarget;
    [Tooltip("Tốc độ xoay tối đa (độ/giây) khi lệch hướng nhỏ.")]
    [SerializeField] private float _turnSpeed = 360f;
    [Tooltip("Thời gian làm mượt khi lệch hướng nhỏ.")]
    [SerializeField] private float _turnSmoothTime = 0.12f;
    [Tooltip("Độ lớn input để BẮT ĐẦU coi là đang đi.")]
    [SerializeField] private float _moveStartThreshold = 0.2f;
    [Tooltip("Độ lớn input để coi là ĐÃ DỪNG. Nhỏ hơn ngưỡng bắt đầu để tránh nhấp nháy.")]
    [SerializeField] private float _moveDeadZone = 0.1f;

    [Header("Turn clips")]
    [SerializeField] private bool _useTurnClips = true;
    [Tooltip("Góc lệch (độ) tối thiểu để phát clip quay. Nhỏ hơn thì xoay mượt.")]
    [SerializeField] private float _turnAngleThreshold = 60f;
    [Tooltip("Góc lệch (độ) từ mức này trở lên dùng Turn180.")]
    [SerializeField] private float _turn180Threshold = 135f;
    [Tooltip("Thời gian chờ giữa 2 lần quay để tránh lặp.")]
    [SerializeField] private float _turnCooldown = 0.2f;
    [Tooltip("normalizedTime mà clip quay kết thúc (khớp exit time 0.9 trong controller).")]
    [SerializeField, Range(0.1f, 1f)] private float _turnEndTime = 0.9f;
    [Tooltip("Tắt Root Motion của Animator để chỉ script này xoay thân.")]
    [SerializeField] private bool _disableRootMotion = true;

    [Header("Smoothing")]
    [Tooltip("Thời gian làm mượt MoveX/MoveY (tăng / giảm tốc). Tốc độ di chuyển đi theo giá trị đã làm mượt.")]
    [SerializeField] private float _dampTime = 0.1f;

    [Header("Khớp chân (foot plant)")]
    [Tooltip("Bật: tốc độ thân lấy từ bàn chân đang chạm đất trong pose Animator vừa tính (chân trụ lùi bao nhiêu thì " +
             "thân tiến bấy nhiêu), nên chân không trượt với mọi clip / rig / mức blend. Tắt: dùng Walk/Run/Crouch Speed.")]
    [SerializeField] private bool _footPlantSpeed = true;
    [Tooltip("Thời gian làm mượt tốc độ đo từ chân (giây). Nhỏ = khớp chân hơn, lớn = thân đi đều hơn.")]
    [SerializeField] private float _footPlantSmoothTime = 0.06f;
    [Tooltip("Điểm chạm (cổ chân / mũi chân) cao hơn mức chạm đất của chính nó quá ngần này (m) thì coi là đang nhấc lên, không dùng để đo.")]
    [SerializeField] private float _plantHeight = 0.02f;
    [Tooltip("Chỉ khoá chân khi đang đi đều: blend (1 = đi bộ, 2 = chạy) từ mức này trở lên. Nhích chậm / tăng tốc từ " +
             "đứng yên thì dùng tốc độ theo blend như cũ.")]
    [SerializeField] private float _footPlantMinBlend = 0.15f;
    [Tooltip("Còn cách đích (agent) dưới ngần này (m) thì thôi khoá chân, đi theo tốc độ blend để dừng đúng chỗ " +
             "(tay nắm cửa, chỗ stack...). Đoạn cuối ngắn và chậm nên trượt khó thấy. Khoá chân hay không thì mỗi frame " +
             "cũng không đi quá quãng còn lại tới đích (không lố đích rồi quay lại).")]
    [SerializeField] private float _footPlantArriveDistance = 0.3f;

    [Header("Giảm tốc khi tới đích")]
    [Tooltip("Gia tốc phanh (m/s²) khi sắp tới đích của agent: tốc độ tối đa √(2·a·quãng còn lại). Đi bộ 1.4 m/s bắt đầu " +
             "chậm lại từ ~1 m, chạy 2.7 m/s từ ~3.6 m. 0 = tắt (chỉ phanh theo NavMeshAgent, tới nơi đột ngột).")]
    [SerializeField] private float _arriveDeceleration = 1f;
    [Tooltip("Lúc giảm tốc không chậm hơn ngần này (m/s), để đoạn cuối không bò mãi.")]
    [SerializeField] private float _arriveMinSpeed = 0.12f;
    [Tooltip("Đi chậm hơn đi bộ: phát clip đi chậm lại tới tỉ lệ này của nhịp gốc (bước thưa, vẫn nhấc chân đủ cao) trước " +
             "khi trộn sang tư thế đứng. Cần tham số LocoSpeed trong controller; không có thì trộn như cũ.")]
    [SerializeField, Range(0.2f, 1f)] private float _minPlayRate = 0.4f;

    private Animator _animator;
    private NavMeshAgent _agent;

    private float _speed;
    private float _speedVelocity;
    private float _yawVelocity;
    private bool _isMoving;

    private bool _turning;
    private bool _turnEntered;
    private bool _stoppedAgentForTurn;
    private int _turnTrigger;
    private int _turnStateHash;
    private float _turnTotal;
    private float _turnApplied;
    private float _turnWait;
    private float _nextTurnTime;

    // Foot plant: Update quyết định có được tiến không + tốc độ dự phòng, LateUpdate (sau khi Animator tính pose) đo chân rồi mới di chuyển.
    private Transform[] _feet;
    private Transform[] _toes;
    private readonly Vector3[] _prevPoint = new Vector3[4];
    private readonly Vector3[] _curPoint = new Vector3[4];
    private readonly float[] _pointGround = new float[4];
    private bool _groundCrouching;
    private float _movingTime;   // đã đi liền bao lâu (giây)
    private float _progressAvg;  // tốc độ tiến theo hướng đi, trung bình ~0.5 s (m/s)
    private readonly Vector3[] _prevWorld = new Vector3[4];
    private bool _hasPrevWorld;
    private bool _hasPrevFoot;
    private int _prevPlanted = -1;
    private float _footSpeed;
    private float _footSpeedVelocity;
    private Vector2 _footVel;          // vận tốc thân suy ra từ chân trụ, toạ độ local (x, z), đã làm mượt
    private Vector2 _footVelSmooth;
    private Vector2 _frameStep;        // quãng chân trụ lùi trong frame này (local x, z); dùng thẳng để khoá chân
    private bool _hasFrameStep;
    private bool _plantedLow;          // chân trụ frame này đang sát đất (cùng chân hay vừa đổi chân)
    private float _travelYaw;          // clip bước lệch khỏi trục +z bao nhiêu độ (đo từ chân trụ)
    private float _travelYawVelocity;
    private const float MaxTravelYaw = 40f;
    // Mức đất đo được nâng dần (m/s) để theo kịp khi đổi anim. Clip chạy đặt mũi chân cao hơn clip đi vài cm: nâng chậm thì
    // mấy bước đầu cứ tưởng đang bay, thân đi theo tốc độ ước lượng -> trượt. Đi bộ thì phải nâng chậm, không thì nhầm chân lăng.
    private const float GroundRiseWalk = 0.01f;
    private const float GroundRiseRun = 0.05f;
    private bool _pendingMove;
    private float _pendingFallback;
    private float _pendingBlend;

    // Bù chuẩn hoá thời gian của blend tree (tham số LocoSpeed): xem UpdateLocoSpeed.
    private bool _hasLocoSpeed;
    private float _wantedPlayRate = 1f; // tốc độ phát clip đi bộ muốn đặt (đi chậm bằng nhịp bước)
    private float _playRate = 1f;       // đã làm mượt
    /// <summary>Tốc độ phát clip đi bộ hiện tại (1 = nhịp gốc). Chỉ khác 1 khi controller có tham số LocoSpeed.</summary>
    private float PlayRate => _hasLocoSpeed ? _playRate : 1f;
    private readonly List<AnimatorClipInfo> _clipInfos = new();
    private readonly Dictionary<int, AnimationClip> _idleClips = new(); // state -> clip đứng yên của blend tree

    public bool IsTurning => _turning;

    /// <summary>Đang ở tư thế ngồi (tham số IsCrouching của Animator).</summary>
    public bool IsCrouched => Crouching;

    /// <summary>Tốc độ (m/s) ứng với clip đi bộ.</summary>
    public float WalkSpeed => _walkSpeed;
    public float RunSpeed => _runSpeed;
    public float CrouchWalkSpeed => _crouchWalkSpeed;

    /// <summary>Tốc độ thật (m/s) NPC đang di chuyển trong frame vừa rồi.</summary>
    public float CurrentSpeed { get; private set; }

    public bool DriveFromAgent
    {
        get => _driveFromAgent;
        set => _driveFromAgent = value;
    }

    public Transform LookTarget
    {
        get => _lookTarget;
        set => _lookTarget = value;
    }

    private Vector3 _attentionPoint;
    private float _attentionUntil = float.NegativeInfinity;

    /// <summary>Đang chú ý một điểm (tiếng súng): đứng yên thì quay mặt về đó, ưu tiên hơn LookTarget.</summary>
    public bool HasAttention => Time.time < _attentionUntil;
    public Vector3 AttentionPoint => _attentionPoint;

    /// <summary>Quay mặt về point trong duration giây (chỉ khi đứng yên; đang đi vẫn quay theo hướng đi). NPCNoiseAttention gọi.</summary>
    public void Attend(Vector3 point, float duration)
    {
        _attentionPoint = point;
        _attentionUntil = Time.time + Mathf.Max(0f, duration);
    }

    public void ClearAttention() => _attentionUntil = float.NegativeInfinity;

    // ---------- Nhường đường (TeammateMakeWay) ----------

    private Vector3? _yieldPoint;
    private const float YieldArriveDistance = 0.1f;

    /// <summary>Đang tạm bước sang YieldPoint nhường đường (bỏ qua hướng đi của agent, agent vẫn giữ đích cũ).</summary>
    public bool IsYielding => _yieldPoint.HasValue;
    public Vector3? YieldPoint => _yieldPoint;

    /// <summary>Đã tới chỗ nhường đường (hoặc không nhường).</summary>
    public bool YieldArrived => !_yieldPoint.HasValue || YieldRemaining <= YieldArriveDistance;

    /// <summary>
    /// Tạm đi tới point (đi bộ) rồi đứng đó, bất kể lệnh / đường của agent: tránh khỏi đường đi của người chơi.
    /// ClearYieldPoint thì đi tiếp theo agent như cũ (quay về việc đang làm).
    /// quickTurn: né gấp, xoay người nhanh tại chỗ (không phát clip quay ~1 s) để kịp bước khỏi đường người chơi.
    /// </summary>
    public void SetYieldPoint(Vector3 point, bool quickTurn = false)
    {
        _yieldPoint = point;
        _yieldQuickTurn = quickTurn;
        _detourPath.Clear();
        _blockedFor = 0f;
        _blockedIdleUntil = 0f;
    }

    public void ClearYieldPoint()
    {
        _yieldPoint = null;
        _yieldQuickTurn = false;
    }

    private bool _yieldQuickTurn;

    private float YieldRemaining
    {
        get
        {
            if (!_yieldPoint.HasValue) return 0f;
            Vector3 d = _yieldPoint.Value - transform.position;
            return new Vector2(d.x, d.z).magnitude;
        }
    }

    public void SetMoveInput(Vector2 worldMove)
    {
        _animator.SetFloat(MoveXHash, worldMove.x);
        _animator.SetFloat(MoveYHash, worldMove.y);
    }

    /// <summary>Đổi độ lớn blend (1 = đi bộ, 2 = chạy) sang m/s khớp bước chân. Action dùng để đặt agent.speed.</summary>
    public float SpeedForBlend(float blend) => BlendToSpeed(blend, false);

    private bool AgentReady => _agent != null && _agent.enabled && _agent.isOnNavMesh;
    private bool UsingAgent => (_driveFromAgent || _yieldPoint.HasValue) && AgentReady;
    private bool Crouching => _animator.GetBool(IsCrouchingHash);

    private void Awake()
    {
        _animator = GetComponent<Animator>();
        _agent = GetComponent<NavMeshAgent>();
        if (_disableRootMotion) _animator.applyRootMotion = false;
        if (_agent != null) _agent.updateRotation = false; // script này là nơi duy nhất xoay thân
        if (_animator.isHuman)
        {
            _feet = new[] { _animator.GetBoneTransform(HumanBodyBones.LeftFoot), _animator.GetBoneTransform(HumanBodyBones.RightFoot) };
            _toes = new[] { _animator.GetBoneTransform(HumanBodyBones.LeftToes), _animator.GetBoneTransform(HumanBodyBones.RightToes) };
            if (_feet[0] == null || _feet[1] == null) _feet = null;
        }
        foreach (AnimatorControllerParameter p in _animator.parameters)
            if (p.nameHash == LocoSpeedHash && p.type == AnimatorControllerParameterType.Float) _hasLocoSpeed = true;
        _capsule = GetComponent<CapsuleCollider>();
        _self = GetComponent<NPCAgentBase>();
        _lastPos = transform.position;
        // Vẫn là "thân" khi component bị tắt (đầu hàng, bị còng): người khác không đi xuyên qua.
        NPCBodies.Register(this);
    }

    private void OnDestroy() => NPCBodies.Unregister(this);

    private NPCAgentBase _self;
    private NPCStepTurn _stepTurn;

    /// <summary>Đứng yên mà lệch góc nhỏ thì xoay bằng bước chân (NPCStepTurn). Đồng đội tắt (giữ cách xoay cũ).</summary>
    public bool UseStepTurn { get; set; } = true;

    /// <summary>
    /// Được nghiêng vai lách sát người chơi thêm một chút (NPCBodies.Limit): hành lang hẹp mà người chơi đứng giữa thì giữ đủ
    /// khoảng cách bình thường là không ai qua được. Đồng đội bật khi đang làm lệnh.
    /// </summary>
    public bool SqueezePastPlayer { get; set; }

    /// <summary>Lúc đứng / quay tại chỗ / dừng lại thì ghim bàn chân đang chạm đất (NPCFootPin). Đồng đội tắt (giữ cách cũ).</summary>
    public bool UseFootPin { get; set; } = true;
    private NPCFootPin _footPin;

    private const float _idleStepSpeed = 150f;
    private const float IdleStepDeadZone = 12f; // nhỏ hơn dung sai ngắm bắn của nghi phạm (15°)

    /// <summary>Còn chiếm chỗ (GameObject bật, chưa chết).</summary>
    public bool IsBody => gameObject.activeInHierarchy && !(_self != null && _self.IsDead);

    /// <summary>Đang dùng tốc độ đo từ chân (có đủ xương chân humanoid).</summary>
    public bool UsesFootPlant => _footPlantSpeed && _feet != null;

    private void OnEnable()
    {
        // Agent chỉ tìm đường, script này quyết định vị trí để chân khớp anim.
        if (_agent != null)
        {
            _agent.updatePosition = false;
            if (_avoidanceSaved)
            {
                _agent.obstacleAvoidanceType = _savedAvoidance;
                _avoidanceSaved = false;
            }
            if (AgentReady) _agent.nextPosition = transform.position;
        }
    }

    private bool _avoidanceSaved;
    private ObstacleAvoidanceType _savedAvoidance;

    private void OnDisable()
    {
        if (_turning) EndTurn();
        CurrentSpeed = 0f;
        _pendingMove = false;
        _hasPrevFoot = false;
        _hasPrevWorld = false;
        _footSpeed = 0f;
        ClearYieldPoint();
        // Bị tắt (đầu hàng, bị còng, chết...): NPC đứng yên tại chỗ. KHÔNG trả vị trí cho agent (updatePosition = true):
        // agent đứng yên vẫn bị RVO của agent khác (đồng đội ưu tiên cao hơn) đẩy, làm nghi phạm / con tin trượt đi khi
        // đồng đội đi sát. Agent chỉ còn là chướng ngại: tắt né tránh của chính nó để vị trí trong agent cũng không trôi.
        if (_agent != null)
        {
            if (AgentReady)
            {
                _agent.nextPosition = transform.position;
                _agent.velocity = Vector3.zero;
            }
            _agent.updatePosition = false;
            if (!_avoidanceSaved)
            {
                _savedAvoidance = _agent.obstacleAvoidanceType;
                _avoidanceSaved = true;
            }
            _agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
        }
    }

    private void Update()
    {
        SettleAgainstSolids();
        UpdateBlocking();
        if (_turning)
        {
            TickTurn();
            UpdateMovement(Vector3.zero, false);
            return;
        }

        if (!IsInMovableState())
        {
            _isMoving = false;
            _yawVelocity = 0f;
            UpdateMovement(Vector3.zero, false);
            return;
        }

        Vector3 worldMove = GetWorldMove();
        _isMoving = worldMove.magnitude > (_isMoving ? _moveDeadZone : _moveStartThreshold);
        if (!_isMoving) worldMove = Vector3.zero;

        Vector3 faceDir = Vector3.zero;
        // Clip bước chéo (TravelYaw): quay mặt lệch ngược lại để hướng ĐI thực tế trùng hướng agent muốn.
        if (_isMoving) faceDir = Quaternion.Euler(0f, -TravelYaw, 0f) * worldMove;
        // Đứng lại chờ người chặn đường: giữ nguyên hướng mặt (quay sang hướng nhìn rồi lại quay về hướng đi là thừa).
        else if (HasAttention && Blocking == BlockState.Free) faceDir = _attentionPoint - transform.position;
        else if (_lookTarget != null && Blocking == BlockState.Free) faceDir = _lookTarget.position - transform.position;
        faceDir.y = 0f;

        // Nghi phạm / con tin đứng yên: góc clip quay không lo (góc nhỏ, đang khom) thì bước chân, không xoay trượt.
        if (UseStepTurn && _stepTurn == null) _stepTurn = NPCStepTurn.Of(gameObject);
        if (UseFootPin && _footPin == null) _footPin = NPCFootPin.Of(gameObject);
        if (_isMoving && UseStepTurn) _stepTurn.Cancel();
        if (UseStepTurn && _stepTurn.IsStepping)
        {
            _yawVelocity = 0f;
            UpdateMovement(Vector3.zero, false);
            return;
        }

        if (faceDir.sqrMagnitude > 0.0001f)
        {
            float angle = Vector3.SignedAngle(transform.forward, faceDir, Vector3.up);
            if (!_isMoving && UseStepTurn && (Crouching || Mathf.Abs(angle) < _turnAngleThreshold))
            {
                _yawVelocity = 0f;
                _stepTurn.Face(faceDir, _idleStepSpeed, IdleStepDeadZone);
                UpdateMovement(Vector3.zero, true);
                return;
            }
            if (Mathf.Abs(angle) >= _turnAngleThreshold && !(_yieldQuickTurn && _yieldPoint.HasValue))
            {
                if (CanStartTurnClip())
                {
                    StartTurn(angle);
                    UpdateMovement(Vector3.zero, false);
                    return;
                }

                // Chờ clip quay (cooldown/transition): không đi lệch khỏi hướng đang quay mặt.
                if (_useTurnClips && !Crouching)
                {
                    UpdateMovement(Vector3.zero, true);
                    return;
                }
            }
            RotateSmooth(angle);

            // Đi chậm lại khi thân chưa quay kịp hướng đi, để không đi chéo / trượt ngang ở khúc cua.
            if (_isMoving && _slowDownWhenTurning)
            {
                float remaining = Vector3.Angle(transform.forward, faceDir);
                worldMove *= Mathf.Clamp01(Mathf.Cos(remaining * Mathf.Deg2Rad));
            }
        }
        else
        {
            _yawVelocity = 0f;
        }

        UpdateMovement(worldMove, true);
    }

    /// <summary>Hướng đi (world) với độ lớn theo blend: 1 = đi bộ, 2 = chạy.</summary>
    private Vector3 GetWorldMove()
    {
        Vector3 move;
        if (UsingAgent)
        {
            Vector3 desired = _agent.desiredVelocity;
            desired.y = 0f;
            float yieldLimit = float.PositiveInfinity;
            // Nhường đường người chơi: đi thẳng tới chỗ tránh (đi bộ, phanh dần khi tới), không theo agent.
            if (_yieldPoint.HasValue)
            {
                Vector3 to = _yieldPoint.Value - transform.position;
                to.y = 0f;
                float d = to.magnitude;
                desired = d > YieldArriveDistance ? to / d * _walkSpeed : Vector3.zero;
                if (_arriveDeceleration > 0f)
                    yieldLimit = Mathf.Max(_arriveMinSpeed, Mathf.Sqrt(2f * _arriveDeceleration * Mathf.Max(0f, d - YieldArriveDistance)));
            }
            // Có người sát phía trước (đang chờ họ đi qua / sắp đi vòng) hoặc không còn đường: đứng lại, không bước ép vào.
            else if (Time.time < _blockedIdleUntil || Blocking == BlockState.Waiting) desired = Vector3.zero;
            // Đang đi vòng qua người chặn đường: đi về điểm vòng (tốc độ đi bộ), agent vẫn giữ đích cũ.
            else if (_detour.HasValue)
            {
                Vector3 to = _detour.Value - transform.position;
                to.y = 0f;
                desired = to.sqrMagnitude > 0.0001f ? to.normalized * Mathf.Min(_walkSpeed, Mathf.Max(desired.magnitude, _walkSpeed * 0.6f)) : Vector3.zero;
            }
            float speed = desired.magnitude;
            if (speed > 0.0001f) speed = Mathf.Min(speed, _yieldPoint.HasValue ? yieldLimit : ArrivalSpeedLimit());
            // Chậm hơn đi bộ: giữ trọn dáng đi, phát clip chậm lại (bước thưa hơn) thay vì trộn với tư thế đứng (bước
            // ngắn, chân không nhấc lên mà lê trên sàn). Chỉ dưới MinPlayRate * WalkSpeed mới trộn dần sang đứng.
            _wantedPlayRate = 1f;
            if (_hasLocoSpeed && !Crouching && speed < _walkSpeed && _walkSpeed > 0.01f)
            {
                _wantedPlayRate = Mathf.Clamp(speed / _walkSpeed, _minPlayRate, 1f);
                speed /= _wantedPlayRate;
            }
            move = speed > 0.0001f ? desired.normalized * SpeedToBlend(speed, Crouching) : Vector3.zero;
        }
        else
        {
            move = new Vector3(_animator.GetFloat(MoveXHash), 0f, _animator.GetFloat(MoveYHash));
        }
        move.y = 0f;
        return Vector3.ClampMagnitude(move, MaxMoveMagnitude);
    }

    /// <summary>
    /// Giảm tốc trước khi tới đích như người thật: tốc độ tối đa √(2·a·d) với d = quãng còn lại tới chỗ dừng của agent,
    /// a = ArriveDeceleration. NavMeshAgent chỉ phanh trong v²/(2·acceleration) (~0.1 m với acceleration 8) nên NPC tới
    /// nơi lúc blend còn ~0.8 và phải "phanh" bằng pose (blend tụt về 0 sau khi đã dừng): đoạn đó bàn chân trượt.
    /// Giảm dần từ xa thì chân vẫn khoá theo bước, tới nơi blend đã nhỏ. Không thấp hơn ArriveMinSpeed (không bò mãi).
    /// </summary>
    private float ArrivalSpeedLimit()
    {
        if (_arriveDeceleration <= 0f || !AgentReady || _agent.pathPending || !_agent.hasPath) return float.PositiveInfinity;
        float remaining = _agent.remainingDistance;
        if (float.IsInfinity(remaining) || float.IsNaN(remaining)) return float.PositiveInfinity;
        // Phanh tới đúng chỗ node coi là đã tới (stoppingDistance + ArriveTolerance), không thì tới nơi khi còn nhanh.
        float d = Mathf.Max(0f, remaining - _agent.stoppingDistance - NPCActionUtils.ArriveTolerance);
        return Mathf.Max(_arriveMinSpeed, Mathf.Sqrt(2f * _arriveDeceleration * d));
    }

    // ---------- Bị chặn đường bởi người khác ----------

    /// <summary>Bán kính thân (CapsuleCollider, không có thì 0.3 m) để giữ khoảng cách với người khác.</summary>
    public float BodyRadius => _capsule != null ? _capsule.radius * Mathf.Max(transform.lossyScale.x, transform.lossyScale.z) : NPCBodies.DefaultRadius;

    /// <summary>Vận tốc thân frame vừa rồi (m/s, mặt phẳng ngang).</summary>
    public Vector3 Velocity { get; private set; }

    /// <summary>Trạng thái gần nhất khi bị người khác chặn đường (để xem / test).</summary>
    public enum BlockState { Free, Waiting, Detouring, NoRoute }
    public BlockState Blocking { get; private set; }

    private const float BlockedBeforeDetour = 0.35f; // bị chặn liền ngần này (s) thì tìm đường vòng
    private const float WaitForMoving = 1.2f;        // người chặn đang đi: chờ tối đa ngần này (s) rồi mới vòng
    private const float DetourTimeout = 3f;
    private const float NoRouteRetry = 1f;           // không còn đường: đứng yên ngần này (s) rồi thử lại

    private CapsuleCollider _capsule;
    private bool _blockedThisFrame;
    private NPCBodies.Body _lastBlocker;
    private float _blockedFor;
    private readonly List<Vector3> _detourPath = new(); // các điểm đi vòng / đường khác, đi lần lượt
    private float _detourUntil;
    private float _blockedIdleUntil;
    private Vector3 _lastPos;

    /// <summary>Điểm đi vòng đang hướng tới (null = không đi vòng).</summary>
    private Vector3? _detour => _detourPath.Count > 0 ? _detourPath[0] : null;

    /// <summary>
    /// Người khác chặn đường (Constrain trong MoveBody cắt hơn nửa bước đi):
    /// - người chặn đang đi (> 0.25 m/s): chờ họ đi qua (tối đa WaitForMoving giây);
    /// - đứng yên / chờ lâu: né sang trái / phải người đó (NPCBodies.TryFindDetour);
    /// - không né được: đi đường khác qua một điểm trung gian quanh người chặn (NPCBodies.TryFindReroute);
    /// - không còn đường: đứng yên (idle) NoRouteRetry giây rồi thử lại. Lệnh của graph tự hết giờ nếu mãi không tới.
    /// Người chặn đứng ngay trên đích thì không vòng (không có chỗ), chỉ đứng chờ.
    /// </summary>
    private void UpdateBlocking()
    {
        float dt = Time.deltaTime;
        if (dt > 0f)
        {
            Vector3 v = transform.position - _lastPos;
            v.y = 0f;
            Velocity = v.magnitude / dt > 10f ? Vector3.zero : v / dt;
        }
        _lastPos = transform.position;

        bool blocked = _blockedThisFrame;
        _blockedThisFrame = false;
        // Đang nhường đường người chơi: không xét bị chặn / đi vòng (đi thẳng tới chỗ tránh, Constrain vẫn giữ khoảng cách).
        if (_yieldPoint.HasValue)
        {
            _blockedFor = 0f;
            _detourPath.Clear();
            _blockedIdleUntil = 0f;
            Blocking = BlockState.Free;
            return;
        }
        if (!UsingAgent || _agent.pathPending || !_agent.hasPath)
        {
            _blockedFor = 0f;
            _detourPath.Clear();
            _blockedIdleUntil = 0f;
            Blocking = BlockState.Free;
            return;
        }
        // Có người ngay trên hướng đi, sát hơn 0.15 m: coi như bị chặn (đứng lại chờ) dù chưa chạm.
        Vector3 want = _agent.desiredVelocity;
        want.y = 0f;
        // Người phía trước đang đi xa dần cùng chiều (đi hàng một): không chặn, chỉ giữ khoảng cách (Constrain).
        if (_detourPath.Count == 0 && want.sqrMagnitude > 0.01f
            && NPCBodies.IsBodyAhead(this, transform.position, want, 0.15f, out NPCBodies.Body ahead)
            && Vector3.Dot(ahead.Velocity, want.normalized) < 0.3f)
        {
            blocked = true;
            _lastBlocker = ahead;
        }
        _blockedFor = blocked ? _blockedFor + dt : Mathf.Max(0f, _blockedFor - dt * 2f);

        if (_detourPath.Count > 0)
        {
            Vector3 to = _detourPath[0] - transform.position;
            to.y = 0f;
            if (to.magnitude < 0.25f) _detourPath.RemoveAt(0);
            if (Time.time > _detourUntil) _detourPath.Clear();
            if (_detourPath.Count > 0)
            {
                Blocking = BlockState.Detouring;
                return;
            }
        }
        if (Time.time < _blockedIdleUntil)
        {
            Blocking = BlockState.NoRoute;
            return;
        }
        // Hai NPC chặn nhau (cả hai cùng đứng chờ người kia): người kém ưu tiên hơn né ngay, người kia chờ. Không thì cả
        // hai đứng mãi.
        bool mutual = blocked && _lastBlocker.Npc != null && _lastBlocker.Npc.Blocking != BlockState.Free
                      && _lastBlocker.Npc.IsBlockedBy(this);
        bool yieldNow = mutual && YieldsTo(_lastBlocker.Npc);
        // Người kia nhường mà không né được (NoRoute): mình tự đi vòng, không chờ.
        if (mutual && !yieldNow && _lastBlocker.Npc.Blocking != BlockState.NoRoute)
        {
            Blocking = BlockState.Waiting;
            return;
        }
        if (_blockedFor < BlockedBeforeDetour && !yieldNow)
        {
            Blocking = _blockedFor > 0f ? BlockState.Waiting : BlockState.Free;
            return;
        }

        bool blockerMoving = _lastBlocker.Velocity.magnitude > 0.25f;
        if (blockerMoving && _blockedFor < WaitForMoving)
        {
            Blocking = BlockState.Waiting;
            return;
        }

        Vector3 dest = _agent.destination;
        float onDest = new Vector2(_lastBlocker.Position.x - dest.x, _lastBlocker.Position.z - dest.z).magnitude;
        // Lách sát người chơi được (SqueezePastPlayer) thì đích cạnh người chơi vẫn là chỗ trống, đi vòng tới được.
        if (onDest > Mathf.Min(BodyRadius + _lastBlocker.Radius, NPCBodies.Limit(this, _lastBlocker)))
        {
            if (NPCBodies.TryFindDetour(this, _lastBlocker, _agent.steeringTarget, out Vector3 detour))
            {
                _detourPath.Clear();
                _detourPath.Add(detour);
                StartDetour();
                return;
            }
            if (NPCBodies.TryFindReroute(this, _lastBlocker, dest, _detourPath))
            {
                StartDetour();
                return;
            }
        }
        // Không còn đường: đứng yên, lát nữa thử lại (người chặn có thể đã đi chỗ khác).
        _blockedIdleUntil = Time.time + NoRouteRetry;
        _blockedFor = 0f;
        if (Blocking != BlockState.NoRoute)
            Debug.Log($"[{name}] Bị {(_lastBlocker.IsPlayer ? "người chơi" : _lastBlocker.Npc.name)} chặn đường, không còn đường: đứng chờ " +
                      $"(cách người chặn {new Vector2(_lastBlocker.Position.x - transform.position.x, _lastBlocker.Position.z - transform.position.z).magnitude:0.00} m, " +
                      $"người chặn cách đích {onDest:0.00} m).", this);
        Blocking = BlockState.NoRoute;
    }

    /// <summary>Đang bị other chặn đường (lần bị chặn gần nhất là other).</summary>
    public bool IsBlockedBy(NPCLocomotion other) => Blocking != BlockState.Free && _lastBlocker.Npc == other;

    /// <summary>
    /// Mình nhường đường cho other: ưu tiên thấp hơn (NavMeshAgent.avoidancePriority số lớn hơn = kém quan trọng hơn),
    /// bằng nhau thì người có InstanceID lớn hơn nhường.
    /// </summary>
    private bool YieldsTo(NPCLocomotion other)
    {
        int mine = _agent != null ? _agent.avoidancePriority : 50;
        int theirs = other._agent != null ? other._agent.avoidancePriority : 50;
        if (mine != theirs) return mine > theirs;
        return GetInstanceID() > other.GetInstanceID();
    }

    private void StartDetour()
    {
        float len = 0f;
        Vector3 p = transform.position;
        foreach (Vector3 c in _detourPath) { len += Vector3.Distance(p, c); p = c; }
        _detourUntil = Time.time + DetourTimeout + len / Mathf.Max(0.5f, _walkSpeed);
        _blockedFor = 0f;
        Blocking = BlockState.Detouring;
    }

    private bool IsInMovableState()
    {
        int state = _animator.IsInTransition(0)
            ? _animator.GetNextAnimatorStateInfo(0).shortNameHash
            : _animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
        return state == LocomotionStateHash || state == CrouchStateHash;
    }

    private void RotateSmooth(float signedAngle)
    {
        float newOffset = Mathf.SmoothDampAngle(signedAngle, 0f, ref _yawVelocity, _turnSmoothTime, _turnSpeed);
        transform.Rotate(0f, signedAngle - newOffset, 0f, Space.World);
    }

    /// <summary>
    /// Ghi MoveX/MoveY (khi dùng agent) rồi tiến theo hướng thân với tốc độ của blend đang phát.
    /// canTranslate = false: đang quay / ở state không phải đi (bắn, trúng đạn...) thì đứng yên, không trượt.
    /// </summary>
    private void UpdateMovement(Vector3 worldMove, bool canTranslate)
    {
        bool crouching = Crouching;
        float blend;

        if (UsingAgent)
        {
            _animator.SetFloat(MoveXHash, worldMove.x, _dampTime, Time.deltaTime);
            _animator.SetFloat(MoveYHash, worldMove.z, _dampTime, Time.deltaTime);
            // Tốc độ lấy từ giá trị Animator đang phát (đã làm mượt) để bước chân và quãng đường luôn khớp.
            blend = new Vector2(_animator.GetFloat(MoveXHash), _animator.GetFloat(MoveYHash)).magnitude;
            _speed = blend;
            _speedVelocity = 0f;
        }
        else
        {
            _speed = Mathf.SmoothDamp(_speed, worldMove.magnitude, ref _speedVelocity, _dampTime);
            blend = _speed;
            if (!_moveTransform) canTranslate = false;
        }
        // Tốc độ phát clip đi bộ làm mượt cùng nhịp với blend (MoveX / MoveY).
        float rateTarget = UsingAgent ? _wantedPlayRate : 1f;
        _playRate = Mathf.Lerp(_playRate, rateTarget, 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(0.01f, _dampTime)));
        UpdateLocoSpeed(blend);

        // Clip đang phát trong blend tree là clip đi tới: chỉ tiến khi đang ở state đi (Locomotion / Crouch).
        bool translate = canTranslate && IsInMovableState();
        float speed = translate ? BlendToSpeed(blend, crouching) * (crouching ? 1f : PlayRate) : 0f;

        if (UsesFootPlant)
        {
            // Đi tiếp ở LateUpdate, khi Animator đã tính xong pose của frame này.
            _pendingMove = translate;
            _pendingFallback = speed;
            _pendingBlend = blend;
            return;
        }

        CurrentSpeed = speed;
        MoveBody(transform.forward * (speed * Time.deltaTime));
    }

    private void LateUpdate()
    {
        KeepAgentOnBody();
        if (!UsesFootPlant) return;

        bool measured = MeasureFootSpeed(out float footSpeed);
        float speed = 0f;
        if (_pendingMove)
        {
            // Animator không cập nhật xương (bị cull vì ngoài camera...) thì chẳng ai thấy chân: dùng tốc độ theo blend.
            speed = measured ? footSpeed : _pendingFallback;
            // Chặn số đo lố (đổi chân / blend giật) vượt xa tốc độ của blend đang phát.
            speed = Mathf.Min(speed, Mathf.Max(_pendingFallback * 1.5f, 0.2f), _runSpeed * 1.5f);
            if (_pendingBlend < 0.02f) speed = 0f;
        }
        else
        {
            _footSpeed = 0f;
            _footSpeedVelocity = 0f;
            _footVel = Vector2.zero;
            _footVelSmooth = Vector2.zero;
            // Đứng yên lâu thì bỏ dần góc bù (lần đi sau đo lại).
            _travelYaw = Mathf.MoveTowards(_travelYaw, 0f, 60f * Time.deltaTime);
        }
        bool moving = _pendingMove;
        _pendingMove = false;

        // Cơ chế lai: đi đều, còn xa đích -> khoá chân (chân không trượt). Nhích chậm / sắp tới đích -> tốc độ theo blend
        // như cũ, để NPC dừng đúng chỗ thay vì bò mãi vì bước chân ngắn lại khi agent giảm tốc.
        bool precise = moving && (_pendingBlend < _footPlantMinBlend
            || (_yieldPoint.HasValue
                ? YieldRemaining < _footPlantArriveDistance
                : UsingAgent && !_agent.pathPending && _agent.hasPath && _agent.remainingDistance < _footPlantArriveDistance));
        if (precise)
        {
            FootLocked = false;
            LastMoveMode = MoveMode.Precise;
            _movingTime = 0f;
            _progressAvg = 0f;
            CurrentSpeed = _pendingFallback;
            Vector3 dir = measured
                ? transform.rotation * (Quaternion.Euler(0f, _travelYaw, 0f) * Vector3.forward)
                : transform.forward;
            // Agent đã tới nơi (node gọi ResetPath) mà blend còn đang giảm dần về 0: pose đang chuyển từ dáng đi sang dáng
            // đứng. Không trôi thân theo tốc độ blend nữa mà khoá chân: thân dời đúng theo bàn chân trụ (kể cả lùi lại vài
            // cm) để bàn chân trụ đứng yên trên sàn trong lúc đổi dáng.
            bool arrived = _yieldPoint.HasValue ? YieldRemaining <= YieldArriveDistance : UsingAgent && !_agent.pathPending && !_agent.hasPath;
            if (arrived)
            {
                CurrentSpeed = 0f;
                // Chỉ lúc còn đang đổi dáng (blend > 0.02): đứng yên hẳn mà xoay mặt thì không kéo thân quanh bàn chân.
                if (_pendingBlend > 0.02f && measured && (_hasFrameStep || _plantedLow) && _hasPrevWorld && _prevPlanted >= 0)
                {
                    Vector3 settle = _prevWorld[_prevPlanted] - PointTransform(_prevPlanted).position;
                    settle.y = 0f;
                    if (settle.magnitude <= Mathf.Max(_walkSpeed * Time.deltaTime, 0.02f))
                    {
                        MoveBody(settle);
                        FootLocked = true;
                        LastMoveMode = MoveMode.Locked;
                        CurrentSpeed = Time.deltaTime > 0f ? settle.magnitude / Time.deltaTime : 0f;
                    }
                }
            }
            else if (_pendingFallback > 0f) MoveBody(ClampToDestination(dir * (_pendingFallback * Time.deltaTime)));
            LastMoveError = 0f;
            StoreWorldPoints();
            return;
        }

        CurrentSpeed = speed;
        FootLocked = false;
        if (!moving || speed <= 0f)
        {
            LastMoveMode = MoveMode.Idle;
            _movingTime = 0f;
            _progressAvg = 0f;
            StoreWorldPoints();
            return;
        }

        float dt = Time.deltaTime;
        float maxStep = speed * dt;
        Vector3 delta = Vector3.zero;
        bool locked = false;
        if (measured && (_hasFrameStep || _plantedLow) && _hasPrevWorld && _prevPlanted >= 0)
        {
            // Khoá chân trong toạ độ WORLD: điểm chân trụ đã ở đâu trên sàn sau frame trước thì kéo thân sao cho nó vẫn ở
            // đó. Bù luôn cả phần thân xoay (chân cách tâm NPC vài chục cm nên xoay thân là quét chân theo cung).
            Vector3 world = PointTransform(_prevPlanted).position;
            delta = _prevWorld[_prevPlanted] - world;
            delta.y = 0f;
            // Bị dời đi đột ngột (Warp, va chạm...) thì số đo vô nghĩa: bỏ frame này.
            locked = delta.magnitude <= Mathf.Max(_runSpeed * 2f * dt, 0.05f);
            // Chân trụ trôi tới trước (clip có chỗ chân trượt) thì thân lùi theo một chút: chân vẫn đứng yên trên sàn.
            // Chỉ ghi lại để chẩn đoán.
            float back = Vector3.Dot(delta, transform.forward);
            LastBackClamp = back < 0f ? -back : 0f;
        }
        Vector3 travelDir = measured
            ? transform.rotation * (Quaternion.Euler(0f, _travelYaw, 0f) * Vector3.forward)
            : transform.forward;

        // An toàn: nửa giây gần nhất khoá chân không đưa thân tiến lên đủ (clip / rig làm chân trôi tới trước) thì thôi
        // bám chân, đi theo tốc độ của blend, để NPC không bao giờ đi giật lùi / đứng ì.
        float progress = locked && dt > 0f ? Vector3.Dot(delta, travelDir) / dt : speed;
        // Mới bắt đầu khoá chân: coi như đang tiến đủ, chỉ báo kẹt khi nửa giây liền tiến chậm thật (không phải vì
        // trung bình còn đang tăng dần từ 0).
        // Đang bị người khác chặn: không phải chân trôi trong clip, không được tính là "kẹt" (đẩy thân theo blend = bước
        // ép vào người kia, chân trượt).
        if (Blocking != BlockState.Free) _movingTime = 0f;
        if (_movingTime <= 0f) _progressAvg = _pendingFallback;
        _movingTime += dt;
        _progressAvg = Mathf.Lerp(_progressAvg, progress, Mathf.Clamp01(dt / 0.5f));
        bool stalled = _movingTime > 0.6f && _progressAvg < 0.3f * _pendingFallback;
        LastMoveMode = !measured ? MoveMode.Unmeasured
            : stalled ? MoveMode.Stalled
            : locked ? MoveMode.Locked
            : (_hasFrameStep || _plantedLow) ? MoveMode.Jump
            : MoveMode.Airborne;
        if (stalled) locked = false;

        if (locked)
        {
            FootLocked = true;
            CurrentSpeed = dt > 0f ? delta.magnitude / dt : 0f;
        }
        else
        {
            // Đang bay / vừa đổi chân / Animator bị cull / bị kẹt: đi tiếp theo hướng bước đã đo.
            delta = travelDir * (stalled ? Mathf.Max(maxStep, _pendingFallback * dt) : maxStep);
        }
        // Hướng mặt đã được bù TravelYaw trong Update nên hướng đi thực tế vẫn trùng hướng agent muốn.
        delta = ClampToDestination(delta);
        Vector3 before = transform.position;
        MoveBody(delta);
        Vector3 applied = transform.position - before;
        applied.y = 0f;
        LastMoveError = (applied - new Vector3(delta.x, 0f, delta.z)).magnitude;
        StoreWorldPoints();
    }

    /// <summary>Frame vừa rồi bị tường / cửa đẩy ngang bao nhiêu (m, để chẩn đoán).</summary>
    public Vector3 LastSolidPush { get; private set; }

    /// <summary>Frame vừa rồi thân đi lệch quãng yêu cầu bao nhiêu (m) vì bị kẹp vào NavMesh (để chẩn đoán).</summary>
    public float LastMoveError { get; private set; }

    /// <summary>Frame vừa rồi bỏ bao nhiêu (m) phần khoá chân muốn kéo thân lùi lại (để chẩn đoán).</summary>
    public float LastBackClamp { get; private set; }

    private Transform PointTransform(int i) => i < 2 ? _feet[i] : (_toes[i - 2] != null ? _toes[i - 2] : _feet[i - 2]);

    /// <summary>Vị trí world của 4 điểm chạm SAU khi đã dịch thân frame này, làm mốc khoá chân cho frame sau.</summary>
    private void StoreWorldPoints()
    {
        for (int i = 0; i < 4; i++) _prevWorld[i] = PointTransform(i).position;
        _hasPrevWorld = true;
    }

    /// <summary>Frame vừa rồi thân đi theo đúng quãng chân trụ lùi (khoá chân), không phải tốc độ ước lượng.</summary>
    public bool FootLocked { get; private set; }

    /// <summary>Cách thân được dời frame vừa rồi (để chẩn đoán trượt chân).</summary>
    public enum MoveMode { Idle, Precise, Locked, Unmeasured, Airborne, Jump, Stalled }

    /// <summary>Frame vừa rồi thân được dời theo cách nào (foot plant).</summary>
    public MoveMode LastMoveMode { get; private set; }

    /// <summary>Điểm chạm đang dùng: 0/1 = cổ chân trái/phải, 2/3 = mũi chân trái/phải, -1 = chưa có.</summary>
    public int PlantedPoint => _prevPlanted;

    /// <summary>Clip đang phát bước lệch khỏi hướng mặt của NPC bao nhiêu độ (đo từ chân trụ, foot plant).</summary>
    public float TravelYaw => UsesFootPlant ? _travelYaw : 0f;

    /// <summary>
    /// Tốc độ tiến (m/s) suy ra từ bàn chân đang chạm đất: trong pose (toạ độ local của NPC), chân trụ lùi về sau bao
    /// nhiêu thì thân phải tiến bấy nhiêu để chân đứng yên trên sàn. Đang bay (cả hai chân nhấc) / vừa đổi chân thì giữ
    /// số đo trước. Trả false nếu xương không chuyển động (Animator bị cull) để dùng tốc độ dự phòng.
    /// </summary>
    private bool MeasureFootSpeed(out float speed)
    {
        // 4 điểm: cổ chân trái / phải, mũi chân trái / phải (toạ độ local của NPC). Mỗi điểm so với CHÍNH NÓ ở frame
        // trước, nên lúc gót nhấc lên và mũi chân thành điểm chạm thì số đo không nhảy cóc.
        for (int i = 0; i < 4; i++)
        {
            Transform bone = i < 2 ? _feet[i] : _toes[i - 2];
            _curPoint[i] = bone != null ? transform.InverseTransformPoint(bone.position) : _curPoint[i - 2];
        }

        float dt = Time.deltaTime;
        _hasFrameStep = false;
        bool animating = !_hasPrevFoot;
        for (int i = 0; i < 4 && !animating; i++) animating = (_curPoint[i] - _prevPoint[i]).sqrMagnitude > 1e-10f;

        // Mỗi điểm có mức "chạm đất" riêng (cổ chân luôn cao hơn mũi chân vài cm dù bàn chân đặt phẳng): thấp nhất từng
        // thấy của chính điểm đó, nâng dần lên để theo kịp khi đổi đứng / ngồi.
        bool crouching = Crouching;
        bool resetGround = !_hasPrevFoot || crouching != _groundCrouching; // đổi đứng / ngồi: đo lại mức đất
        _groundCrouching = crouching;
        float rise = Mathf.Lerp(GroundRiseWalk, GroundRiseRun, Mathf.InverseLerp(1.1f, 1.7f, _pendingBlend));
        for (int i = 0; i < 4; i++)
        {
            _pointGround[i] = resetGround ? _curPoint[i].y : Mathf.Min(_pointGround[i] + rise * dt, _curPoint[i].y);
            if (UseFootPin && !crouching) _pointGround[i] = Mathf.Max(_pointGround[i], i < 2 ? NPCGrounding.AnkleOnFloor : NPCGrounding.ToeOnFloor);
        }

        // Mỗi bàn chân: điểm (gót / mũi) đang sát đất nhất của nó.
        int PointOf(int side) =>
            _curPoint[side].y - _pointGround[side] <= _curPoint[side + 2].y - _pointGround[side + 2] ? side : side + 2;
        float HeightOf(int p) => Mathf.Max(0f, _curPoint[p].y - _pointGround[p]);
        float BackOf(int p) => _prevPoint[p].z - _curPoint[p].z; // > 0: đang lùi về sau so với thân

        // Chân trụ: trong các bàn chân đang sát đất, chân đang LÙI về sau so với thân. Chân đang bước tới (chân lăng)
        // có lướt sát đất (đi khom) cũng không được chọn, không thì thân bị kéo lùi.
        int pl = PointOf(0), pr = PointOf(1);
        bool lowL = HeightOf(pl) <= _plantHeight, lowR = HeightOf(pr) <= _plantHeight;
        int prevSide = _prevPlanted >= 0 ? _prevPlanted % 2 : -1;
        int planted;
        if (lowL && lowR && _hasPrevFoot)
        {
            // Cả hai chân sát đất (lúc đổi chân): giữ chân trụ cũ chừng nào nó còn lùi về sau, để điểm khoá không nhảy
            // qua lại giữa hai chân; nó bắt đầu tiến tới (sắp nhấc lên) thì chuyển sang chân kia.
            int keep = prevSide == 0 ? pl : prevSide == 1 ? pr : -1;
            int other = keep == pl ? pr : pl;
            planted = keep >= 0 && BackOf(keep) >= 0f ? keep
                : keep >= 0 && BackOf(other) >= 0f ? other
                : BackOf(pl) >= BackOf(pr) ? pl : pr;
        }
        else if (lowL != lowR) planted = lowL ? pl : pr;
        else planted = HeightOf(pl) <= HeightOf(pr) ? pl : pr;
        float best = HeightOf(planted);

        // Cùng bàn chân với frame trước (gót -> mũi của một chân thì vẫn tính) và đang sát đất.
        bool sameFoot = _prevPlanted >= 0 && planted % 2 == _prevPlanted % 2;
        // Chân trụ (kể cả vừa đổi sang chân kia) đang sát đất: khoá chân theo toạ độ WORLD của chính điểm đó vẫn được,
        // vì vị trí world của cả 4 điểm đã lưu từ frame trước.
        _plantedLow = animating && _hasPrevFoot && dt > 0f && best <= _plantHeight;
        if (animating && _hasPrevFoot && dt > 0f && sameFoot && best <= _plantHeight)
        {
            // Chân trụ lùi bao nhiêu (cả dọc lẫn ngang) thì thân đi ngược lại bấy nhiêu.
            Vector3 d = (_prevPoint[planted] - _curPoint[planted]) / dt;
            Vector2 v = d.z > 0f ? new Vector2(d.x, d.z) : Vector2.zero; // chân không lùi (đang nhấc / trượt tới) thì không tính
            _footVel = Vector2.SmoothDamp(_footVel, v, ref _footVelSmooth, _footPlantSmoothTime, Mathf.Infinity, dt);
            _footSpeed = _footVel.magnitude;
            // Khoá chân: frame này thân đi đúng quãng chân trụ lùi (không làm mượt, nên chân trụ đứng yên trên sàn).
            _frameStep = v * dt;
            _hasFrameStep = true;

            // Hướng bước của clip so với trục +z: chỉ cập nhật khi đi đủ nhanh để góc đo được tin cậy.
            if (_footSpeed > 0.3f)
            {
                float yaw = Mathf.Clamp(Mathf.Atan2(_footVel.x, _footVel.y) * Mathf.Rad2Deg, -MaxTravelYaw, MaxTravelYaw);
                _travelYaw = Mathf.SmoothDampAngle(_travelYaw, yaw, ref _travelYawVelocity, 0.25f, Mathf.Infinity, dt);
            }
        }

        for (int i = 0; i < 4; i++) _prevPoint[i] = _curPoint[i];
        _prevPlanted = planted;
        _hasPrevFoot = true;
        speed = _footSpeed;
        return animating;
    }

    /// <summary>
    /// Không đi quá quãng đường còn lại tới đích của agent trong một frame: bước chân dài (chạy) không làm NPC lố đích
    /// rồi phải quay 180° đi lại.
    /// </summary>
    private Vector3 ClampToDestination(Vector3 delta)
    {
        float remaining;
        if (_yieldPoint.HasValue) remaining = YieldRemaining;
        else if (!UsingAgent || _agent.pathPending || !_agent.hasPath) return delta;
        else remaining = _agent.remainingDistance;
        if (float.IsInfinity(remaining) || float.IsNaN(remaining)) return delta;
        Vector3 flat = new(delta.x, 0f, delta.z);
        float len = flat.magnitude;
        return len > remaining && len > 0f ? delta * (remaining / len) : delta;
    }

    private const float SolidFootClearance = 0.35f;  // bỏ qua vật thấp hơn mức này (sàn, bậc cửa)
    private const float SolidMaxPushSpeed = 3f;      // đẩy ra nhanh nhất (m/s): lún sâu thì trồi ra từ từ, không hất cả người đi
    private const float DoorMaxPushSpeed = 12f;      // đứng yên mà cánh cửa ĐANG QUAY quét vào: phải né kịp tốc độ cánh cửa
    private const float OpenLeafAngle = 60f;         // cửa mở từ góc này trở lên thì cánh là vật chắn, không còn là cửa đóng
    private const float DoorLeafRadius = 0.26f;      // đang đi qua cửa thì tính thân hẹp hơn (nghiêng vai lách qua khe cửa mở)
    // Capsule phần thân trên SolidFootClearance, chỉ để đo độ lún: [0] tường / đồ vật, [1] cánh cửa, [2] đang gỡ kẹt.
    private static readonly CapsuleCollider[] s_solidCapsules = new CapsuleCollider[3];
    private static readonly Collider[] s_solidBuffer = new Collider[16];

    /// <summary>Tắt để so sánh trong test (mặc định bật).</summary>
    public static bool SolidPushEnabled = true;

    /// <summary>
    /// NPC di chuyển bằng transform nên không tự va chạm với vật lý như người chơi (CharacterController): NavMesh bỏ qua
    /// cánh cửa và chỉ cách tường ~0.3 m nên vai / súng cắt vào. Sau bước đi, nếu thân (capsule) lấn vào cánh cửa hoặc
    /// vật tĩnh (tường, vách, bao cát) thì đẩy ngang ra ngoài, giữ phần trượt dọc bề mặt. Không xét người / NPC khác
    /// (NPCBodies lo), vật cầm được, vật rơi, và phần thấp hơn SolidFootClearance.
    /// </summary>
    private Vector3 PushOutOfSolids(Vector3 from, Vector3 delta, bool standing = false)
    {
        if (!SolidPushEnabled || _capsule == null || !_capsule.enabled) return delta;
        Vector3 pos = from + delta;
        float scaleY = transform.lossyScale.y;
        float radius = BodyRadius;
        float top = Mathf.Max(_capsule.height * scaleY, radius * 2f + SolidFootClearance + 0.1f) - radius;
        // Đo độ lún bằng đúng phần thân đã quét (từ SolidFootClearance trở lên). Dùng cả capsule thì vật chỉ nhỉnh hơn mức
        // đó (bàn trà 42 cm) vừa chạm mép đã bị tính lún cả vật, hất thân ra 20 cm.
        float height = top + radius - SolidFootClearance;
        Vector3 bodyCenter = Vector3.up * (SolidFootClearance + height * 0.5f);
        Vector3 start = pos;
        bool sweptByDoor = false;
        Collider openLeaf = null;
        VRSwat.Doors.DoorController openDoor = null;

        for (int iter = 0; iter < 3; iter++)
        {
            Vector3 p0 = pos + Vector3.up * (SolidFootClearance + radius);
            Vector3 p1 = pos + Vector3.up * top;
            int n = Physics.OverlapCapsuleNonAlloc(p0, p1, radius, s_solidBuffer, ~NPCHitboxes.LayerBit, QueryTriggerInteraction.Ignore);
            Vector3 push = Vector3.zero;
            for (int i = 0; i < n; i++)
            {
                Collider col = s_solidBuffer[i];
                if (col == null || col == _capsule || !IsSolidObstacle(col)) continue;
                var door = col.GetComponentInParent<VRSwat.Doors.DoorController>();
                bool leaf = door != null;
                bool wideOpen = leaf && !door.IsMoving && Mathf.Abs(door.Angle) >= OpenLeafAngle;
                if (wideOpen && IsUnsticking) continue; // cánh đang mở bịt hết lối: cắt qua mép cánh còn hơn đứng mãi
                bool sweeping = leaf && standing && (door.IsMoving || door.IsGrabbed);
                sweptByDoor |= sweeping;
                CapsuleCollider body = IsUnsticking ? SolidCapsule(2, UnstickRadius, height)
                    : leaf && !sweeping ? SolidCapsule(1, Mathf.Min(radius, DoorLeafRadius), height)
                    : SolidCapsule(0, radius, height);
                if (!Physics.ComputePenetration(body, pos + bodyCenter, Quaternion.identity, col, col.transform.position, col.transform.rotation,
                        out Vector3 dir, out float dist)) continue;
                if (Mathf.Abs(dir.y) > 0.5f) continue; // đỡ từ dưới lên (sàn, mép bậc): không phải tường
                dir.y = 0f;
                if (dir.sqrMagnitude < 1e-6f) continue;
                push += dir.normalized * dist;
                if (wideOpen) { openLeaf = col; openDoor = door; }
            }
            if (push.sqrMagnitude < 1e-8f) break;
            pos += push;
        }

        Vector3 total = pos - start;
        total.y = 0f;
        if (openLeaf != null && !standing) delta += SlideAlongLeaf(delta, total, openLeaf, openDoor);
        return delta + Vector3.ClampMagnitude(total, (sweptByDoor ? DoorMaxPushSpeed : SolidMaxPushSpeed) * Time.deltaTime + 0.005f);
    }

    /// <summary>
    /// Cánh cửa mở chắn ngang lối: lực đẩy vuông góc với cánh nên đi thẳng vào là đứng im. Phần bước đi bị cánh chặn lại
    /// thì đổi thành trượt dọc cánh ra phía mép ngoài, để lách qua khe giữa mép cánh và tường.
    /// </summary>
    private static Vector3 SlideAlongLeaf(Vector3 step, Vector3 push, Collider leaf, VRSwat.Doors.DoorController door)
    {
        step.y = 0f;
        if (push.sqrMagnitude < 1e-8f) return Vector3.zero;
        float blocked = -Vector3.Dot(step, push.normalized);
        if (blocked <= 0f) return Vector3.zero;
        Vector3 outward = leaf.bounds.center - door.transform.TransformPoint(door.HingeLocalPosition);
        outward.y = 0f;
        return outward.normalized * blocked;
    }

    /// <summary>ComputePenetration cần một collider đang bật: dùng chung vài trigger đặt xa dưới sàn.</summary>
    private static CapsuleCollider SolidCapsule(int index, float radius, float height)
    {
        CapsuleCollider capsule = s_solidCapsules[index];
        if (capsule == null)
        {
            var go = new GameObject("NPC Solid Probe") { hideFlags = HideFlags.HideInHierarchy, layer = 2 }; // Ignore Raycast
            go.transform.position = Vector3.down * 5000f;
            capsule = s_solidCapsules[index] = go.AddComponent<CapsuleCollider>();
            capsule.isTrigger = true;
        }
        // Gán lại là PhysX dựng lại hình: chỉ gán khi đổi.
        if (!Mathf.Approximately(capsule.radius, radius)) capsule.radius = radius;
        if (!Mathf.Approximately(capsule.height, height)) capsule.height = height;
        return capsule;
    }

    // ---------- Gỡ kẹt ----------
    // Đường NavMesh sát mép cửa / đồ vật: mỗi frame bước tới bao nhiêu bị đẩy lùi bấy nhiêu, đứng mãi một chỗ.
    // Muốn đi mà UnstickAfter giây chưa xê dịch nổi UnstickProgress thì tính thân hẹp lại một lúc để lách qua.
    private const float UnstickAfter = 0.6f;
    private const float UnstickProgress = 0.15f;
    private const float UnstickTime = 1.2f;
    private const float UnstickRadius = 0.12f;
    private Vector3 _stuckAt;
    private float _stuckSince = -1f;
    private float _lastPushedBack = float.NegativeInfinity;
    private float _unstickUntil = float.NegativeInfinity;

    /// <summary>Đang thu hẹp thân để lách khỏi chỗ bị đẩy ngược (test / debug).</summary>
    public bool IsUnsticking => Time.time < _unstickUntil;

    private void WatchStuck(bool wantsToMove, bool pushedBack)
    {
        if (!wantsToMove) { _stuckSince = -1f; return; }
        if (pushedBack) _lastPushedBack = Time.time;
        Vector3 moved = transform.position - _stuckAt;
        moved.y = 0f;
        if (_stuckSince < 0f || moved.sqrMagnitude > UnstickProgress * UnstickProgress)
        {
            _stuckSince = Time.time;
            _stuckAt = transform.position;
            return;
        }
        if (Time.time - _stuckSince < UnstickAfter || Time.time - _lastPushedBack > 0.2f) return;
        _unstickUntil = Time.time + UnstickTime;
        _stuckSince = -1f;
    }

    private int _lastBodyMoveFrame = -10;

    /// <summary>
    /// Agent tự mô phỏng (updatePosition = false) nên lúc thân đứng yên (đang xoay người trước khi bước, chờ clip...) nó vẫn
    /// trượt trước tới đích: node tưởng đã tới nơi (HasArrived) trong khi thân còn cách cả mét. Thân không đi thì kéo agent
    /// về lại chỗ thân. Lúc đang đi MoveBody đã đồng bộ mỗi frame. Gọi đầu LateUpdate, ngay sau khi agent mô phỏng: node chạy
    /// ở Update frame sau không bao giờ đọc phải khoảng cách đã trượt (frame khựng 0.1 s là trượt hơn 20 cm).
    /// </summary>
    private void KeepAgentOnBody()
    {
        if (!UsingAgent || _agent.updatePosition) return;
        Vector3 drift = _agent.nextPosition - transform.position;
        if (new Vector2(drift.x, drift.z).sqrMagnitude > 0.0001f) _agent.nextPosition = transform.position;
    }

    /// <summary>
    /// NPC đứng yên (chờ mở cửa, canh gác...) mà cánh cửa quét vào người: MoveBody không chạy nên không ai đẩy ra.
    /// Frame trước không di chuyển thì kiểm tra lấn vào vật rắn và đẩy ngang ra ngoài.
    /// </summary>
    private void SettleAgainstSolids()
    {
        if (!SolidPushEnabled || _lastBodyMoveFrame >= Time.frameCount - 1 || !IsBody) return;
        Vector3 fix = PushOutOfSolids(transform.position, Vector3.zero, true);
        if (new Vector2(fix.x, fix.z).sqrMagnitude < 1e-8f) return;
        if (AgentReady && !_agent.updatePosition)
        {
            _agent.nextPosition = transform.position + fix;
            transform.position = _agent.nextPosition;
        }
        else if (!AgentReady) transform.position += fix;
    }

    /// <summary>Collider tĩnh (tường, vật cản đã đánh dấu static) hoặc phần của cánh cửa; loại thân NPC / người chơi / vật động.</summary>
    private bool IsSolidObstacle(Collider col)
    {
        if (col.transform.IsChildOf(transform)) return false;
        if (col is CharacterController || col.GetComponentInParent<CharacterController>() != null) return false;
        if (col.GetComponentInParent<NPCLocomotion>() != null) return false;
        if (col.GetComponentInParent<VRSwat.Doors.DoorController>() != null) return true;
        Rigidbody rb = col.attachedRigidbody;
        return rb == null && col.gameObject.isStatic;
    }

    /// <summary>Di chuyển thân và giữ agent đồng bộ (vị trí bị giới hạn trên NavMesh).</summary>
    private void MoveBody(Vector3 delta)
    {
        // Không lấn vào thân người khác (NPC / người chơi): không đẩy ai, không chồng lên nhau.
        Vector3 wanted = delta;
        delta = NPCBodies.Constrain(this, transform.position, delta, out NPCBodies.Body blocker, out bool blocked);
        float want = new Vector2(wanted.x, wanted.z).magnitude;
        if (blocked && want > 0.0005f && new Vector2(delta.x, delta.z).magnitude < want * 0.5f)
        {
            _blockedThisFrame = true;
            _lastBlocker = blocker;
        }

        if (new Vector2(wanted.x, wanted.z).sqrMagnitude > 1e-10f) _lastBodyMoveFrame = Time.frameCount;
        Vector3 constrained = delta;
        delta = PushOutOfSolids(transform.position, delta);
        LastSolidPush = delta - constrained;
        WatchStuck(want > 0.0005f && !blocked, Vector3.Dot(LastSolidPush, wanted) < 0f);

        if (AgentReady && !_agent.updatePosition)
        {
            // nextPosition tự kẹp vào NavMesh, nên NPC không đi xuyên tường / ra ngoài NavMesh.
            _agent.nextPosition = transform.position + delta;
            transform.position = _agent.nextPosition;
        }
        else if (AgentReady)
        {
            _agent.Move(delta);
        }
        else
        {
            transform.position += delta;
        }
    }

    /// <summary>
    /// Bù chuẩn hoá thời gian của blend tree Locomotion / Crouch qua tham số LocoSpeed (hệ số tốc độ của state).
    /// Unity chạy cả blend tree theo độ dài trung bình có trọng số Σ w·len của các clip con. Clip đứng (sStackUpLowReady
    /// 7.5 s) trộn với clip đi (0.83 s) làm clip đi chậm hẳn lúc tăng / giảm tốc (blend 0.88: 51 %, 0.6: 24 % tốc độ thật),
    /// nên bước chân không còn khớp tốc độ thân -> trượt, nhất là đoạn giảm tốc trước khi tới đích.
    /// Hệ số = Σ w·len / (độ dài trung bình của riêng các clip di chuyển): phần clip đi luôn chạy đúng tốc độ của nó.
    /// Clip đứng của mỗi state được học lúc đứng yên (clip trọng số lớn nhất khi blend ≈ 0). Đứng yên hẳn: hệ số 1.
    /// </summary>
    private void UpdateLocoSpeed(float blend)
    {
        if (!_hasLocoSpeed) return;
        float k = 1f;
        bool inTransition = _animator.IsInTransition(0);
        AnimatorStateInfo state = inTransition ? _animator.GetNextAnimatorStateInfo(0) : _animator.GetCurrentAnimatorStateInfo(0);
        int hash = state.shortNameHash;
        if (hash == LocomotionStateHash || hash == CrouchStateHash)
        {
            if (inTransition) _animator.GetNextAnimatorClipInfo(0, _clipInfos);
            else _animator.GetCurrentAnimatorClipInfo(0, _clipInfos);

            if (!inTransition && blend < 0.02f && _clipInfos.Count > 0)
            {
                AnimatorClipInfo top = _clipInfos[0];
                foreach (AnimatorClipInfo ci in _clipInfos) if (ci.weight > top.weight) top = ci;
                if (top.weight > 0.9f) _idleClips[hash] = top.clip;
            }

            if (_idleClips.TryGetValue(hash, out AnimationClip idle))
            {
                float total = 0f, moveWeight = 0f, moveLength = 0f;
                foreach (AnimatorClipInfo ci in _clipInfos)
                {
                    if (ci.clip == null) continue;
                    total += ci.weight * ci.clip.length;
                    if (ci.clip == idle) continue;
                    moveWeight += ci.weight;
                    moveLength += ci.weight * ci.clip.length;
                }
                if (moveWeight > 0.001f && moveLength > 0.0001f)
                {
                    float target = total / (moveLength / moveWeight);
                    // Trọng số clip đi rất nhỏ (sắp đứng hẳn) thì về dần hệ số 1 để clip đứng không chạy nhanh.
                    k = Mathf.Clamp(Mathf.Lerp(1f, target, Mathf.Clamp01(moveWeight / 0.1f)), 0.1f, 20f);
                }
            }
        }
        // Đi chậm bằng nhịp bước (state Locomotion, không áp cho Crouch).
        if (hash == LocomotionStateHash) k *= PlayRate;
        _animator.SetFloat(LocoSpeedHash, k);
    }

    /// <summary>Độ lớn blend -> m/s. Đứng: 0..1 = 0..Walk, 1..2 = Walk..Run. Ngồi: chỉ có clip đi khom.</summary>
    private float BlendToSpeed(float blend, bool crouching)
    {
        blend = Mathf.Clamp(blend, 0f, MaxMoveMagnitude);
        if (crouching) return Mathf.Min(blend, 1f) * _crouchWalkSpeed;
        return blend <= 1f ? blend * _walkSpeed : Mathf.Lerp(_walkSpeed, _runSpeed, blend - 1f);
    }

    /// <summary>m/s -> độ lớn blend (nghịch đảo BlendToSpeed).</summary>
    private float SpeedToBlend(float speed, bool crouching)
    {
        if (speed <= 0f) return 0f;
        if (crouching) return Mathf.Clamp01(speed / Mathf.Max(0.01f, _crouchWalkSpeed));
        if (speed <= _walkSpeed) return speed / Mathf.Max(0.01f, _walkSpeed);
        return 1f + Mathf.Clamp01((speed - _walkSpeed) / Mathf.Max(0.01f, _runSpeed - _walkSpeed));
    }

    private bool CanStartTurnClip()
    {
        if (!_useTurnClips || Time.time < _nextTurnTime) return false;
        if (Crouching || _animator.IsInTransition(0)) return false;
        return _animator.GetCurrentAnimatorStateInfo(0).shortNameHash == LocomotionStateHash;
    }

    private void StartTurn(float signedAngle)
    {
        string stateName;
        if (Mathf.Abs(signedAngle) >= _turn180Threshold) { _turnTrigger = Turn180Hash; stateName = "Turn180"; }
        else if (signedAngle > 0f) { _turnTrigger = TurnRightHash; stateName = "TurnRight"; }
        else { _turnTrigger = TurnLeftHash; stateName = "TurnLeft"; }

        _animator.SetTrigger(_turnTrigger);

        _turning = true;
        _turnEntered = false;
        _turnStateHash = Animator.StringToHash(stateName);
        _turnTotal = signedAngle;
        _turnApplied = 0f;
        _turnWait = 0f;
        _yawVelocity = 0f;

        // Chỉ dừng agent nếu nó đang chạy, và chỉ bật lại đúng phần mình đã dừng.
        if (AgentReady && !_agent.isStopped)
        {
            _agent.isStopped = true;
            _stoppedAgentForTurn = true;
        }
    }

    private void TickTurn()
    {
        bool inTransition = _animator.IsInTransition(0);
        AnimatorStateInfo current = _animator.GetCurrentAnimatorStateInfo(0);
        AnimatorStateInfo next = _animator.GetNextAnimatorStateInfo(0);
        bool enteringTurn = inTransition && next.shortNameHash == _turnStateHash;
        bool inTurn = !inTransition && current.shortNameHash == _turnStateHash;

        if (enteringTurn || inTurn)
        {
            _turnEntered = true;
            // Lúc đang blend vào, thời gian của clip nằm ở "next" nên đọc từ đó để không bị giật góc.
            float time = enteringTurn ? next.normalizedTime : current.normalizedTime;
            ApplyTurnProgress(Mathf.Clamp01(time / _turnEndTime));
            if (_turnApplied == _turnTotal) EndTurn();
            return;
        }

        if (!_turnEntered)
        {
            _turnWait += Time.deltaTime;
            if (_turnWait > TurnEnterTimeout)
            {
                _animator.ResetTrigger(_turnTrigger);
                EndTurn();
            }
            return;
        }

        // Đã rời state quay: về Locomotion thì hoàn tất góc còn lại, bị ngắt (vd. chết) thì bỏ.
        int destination = inTransition ? next.shortNameHash : current.shortNameHash;
        if (destination == LocomotionStateHash) ApplyTurnProgress(1f);
        EndTurn();
    }

    private void ApplyTurnProgress(float progress)
    {
        float target = progress >= 1f ? _turnTotal : _turnTotal * progress;
        transform.Rotate(0f, target - _turnApplied, 0f, Space.World);
        _turnApplied = target;
    }

    private void EndTurn()
    {
        _turning = false;
        _nextTurnTime = Time.time + _turnCooldown;
        if (_stoppedAgentForTurn && AgentReady) _agent.isStopped = false;
        _stoppedAgentForTurn = false;
    }
}
