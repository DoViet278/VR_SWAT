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
    [SerializeField] private float _footPlantMinBlend = 0.5f;
    [Tooltip("Còn cách đích (agent) dưới ngần này (m) thì thôi khoá chân, đi theo tốc độ blend để dừng đúng chỗ " +
             "(tay nắm cửa, chỗ stack...). Đoạn cuối ngắn và chậm nên trượt khó thấy.")]
    [SerializeField] private float _footPlantArriveDistance = 0.75f;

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
    private float _travelYaw;          // clip bước lệch khỏi trục +z bao nhiêu độ (đo từ chân trụ)
    private float _travelYawVelocity;
    private const float MaxTravelYaw = 40f;
    private bool _pendingMove;
    private float _pendingFallback;
    private float _pendingBlend;

    public bool IsTurning => _turning;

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

    public void SetMoveInput(Vector2 worldMove)
    {
        _animator.SetFloat(MoveXHash, worldMove.x);
        _animator.SetFloat(MoveYHash, worldMove.y);
    }

    /// <summary>Đổi độ lớn blend (1 = đi bộ, 2 = chạy) sang m/s khớp bước chân. Action dùng để đặt agent.speed.</summary>
    public float SpeedForBlend(float blend) => BlendToSpeed(blend, false);

    private bool AgentReady => _agent != null && _agent.enabled && _agent.isOnNavMesh;
    private bool UsingAgent => _driveFromAgent && AgentReady;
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
    }

    /// <summary>Đang dùng tốc độ đo từ chân (có đủ xương chân humanoid).</summary>
    public bool UsesFootPlant => _footPlantSpeed && _feet != null;

    private void OnEnable()
    {
        // Agent chỉ tìm đường, script này quyết định vị trí để chân khớp anim.
        if (_agent != null) _agent.updatePosition = false;
    }

    private void OnDisable()
    {
        if (_turning) EndTurn();
        CurrentSpeed = 0f;
        _pendingMove = false;
        _hasPrevFoot = false;
        _hasPrevWorld = false;
        _footSpeed = 0f;
        // Trả quyền điều khiển vị trí cho agent (đầu hàng, chết...). Đồng bộ trước để NPC không bị giật về chỗ cũ.
        if (_agent != null)
        {
            if (AgentReady) _agent.nextPosition = transform.position;
            _agent.updatePosition = true;
        }
    }

    private void Update()
    {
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
        else if (_lookTarget != null) faceDir = _lookTarget.position - transform.position;
        faceDir.y = 0f;

        if (faceDir.sqrMagnitude > 0.0001f)
        {
            float angle = Vector3.SignedAngle(transform.forward, faceDir, Vector3.up);
            if (Mathf.Abs(angle) >= _turnAngleThreshold)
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
            float speed = desired.magnitude;
            move = speed > 0.0001f ? desired / speed * SpeedToBlend(speed, Crouching) : Vector3.zero;
        }
        else
        {
            move = new Vector3(_animator.GetFloat(MoveXHash), 0f, _animator.GetFloat(MoveYHash));
        }
        move.y = 0f;
        return Vector3.ClampMagnitude(move, MaxMoveMagnitude);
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

        // Clip đang phát trong blend tree là clip đi tới: chỉ tiến khi đang ở state đi (Locomotion / Crouch).
        bool translate = canTranslate && IsInMovableState();
        float speed = translate ? BlendToSpeed(blend, crouching) : 0f;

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
            || (UsingAgent && !_agent.pathPending && _agent.hasPath && _agent.remainingDistance < _footPlantArriveDistance));
        if (precise)
        {
            FootLocked = false;
            _movingTime = 0f;
            _progressAvg = 0f;
            CurrentSpeed = _pendingFallback;
            Vector3 dir = measured
                ? transform.rotation * (Quaternion.Euler(0f, _travelYaw, 0f) * Vector3.forward)
                : transform.forward;
            if (_pendingFallback > 0f) MoveBody(dir * (_pendingFallback * Time.deltaTime));
            LastMoveError = 0f;
            StoreWorldPoints();
            return;
        }

        CurrentSpeed = speed;
        FootLocked = false;
        if (!moving || speed <= 0f)
        {
            _movingTime = 0f;
            _progressAvg = 0f;
            StoreWorldPoints();
            return;
        }

        float dt = Time.deltaTime;
        float maxStep = speed * dt;
        Vector3 delta = Vector3.zero;
        bool locked = false;
        if (measured && _hasFrameStep && _hasPrevWorld)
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
        _movingTime += dt;
        _progressAvg = Mathf.Lerp(_progressAvg, progress, Mathf.Clamp01(dt / 0.5f));
        bool stalled = _movingTime > 0.6f && _progressAvg < 0.3f * _pendingFallback;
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
        Vector3 before = transform.position;
        MoveBody(delta);
        Vector3 applied = transform.position - before;
        applied.y = 0f;
        LastMoveError = (applied - new Vector3(delta.x, 0f, delta.z)).magnitude;
        StoreWorldPoints();
    }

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
        for (int i = 0; i < 4; i++)
            _pointGround[i] = resetGround ? _curPoint[i].y : Mathf.Min(_pointGround[i] + 0.01f * dt, _curPoint[i].y);

        // Mỗi bàn chân: điểm (gót / mũi) đang sát đất nhất của nó.
        int PointOf(int side) =>
            _curPoint[side].y - _pointGround[side] <= _curPoint[side + 2].y - _pointGround[side + 2] ? side : side + 2;
        float HeightOf(int p) => _curPoint[p].y - _pointGround[p];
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

    /// <summary>Di chuyển thân và giữ agent đồng bộ (vị trí bị giới hạn trên NavMesh).</summary>
    private void MoveBody(Vector3 delta)
    {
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
