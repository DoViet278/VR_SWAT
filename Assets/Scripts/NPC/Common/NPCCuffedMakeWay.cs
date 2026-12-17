using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Nghi phạm / con tin ĐANG ĐẦU HÀNG (quỳ giơ tay) hoặc ĐÃ BỊ CÒNG tránh đường cho người chơi và đồng đội: ai đó đang đi tới mà mình nằm trên đường đi
/// (trong "ống" rộng CorridorHalfWidth phía trước, xa tới LookAhead m; với đồng đội xét cả các góc đường đi của agent)
/// thì lết gối sang chỗ trống bên cạnh đường đi, rồi quỳ yên ở đó (không quay về chỗ cũ).
///
/// Chống trượt: lết bằng anim quỳ tay sau lưng (state CuffedMove, blend tree cuffsMove FWD/BWD/LEFT/RIGHT theo
/// KneelX / KneelY trong hệ trục của chính mình). Clip lết tại chỗ, nên thân được dời đúng bằng quãng đầu gối TRỤ lùi về
/// trong pose Animator vừa tính (LateUpdate): gối trụ đứng yên trên sàn, không trượt. Animator bị cull (không ai thấy,
/// xương không cập nhật) thì dời theo tốc độ dự phòng.
///
/// - Hoạt động khi đã còng (Cuffed &lt;-&gt; CuffedMove) hoặc đang đầu hàng (Comply &lt;-&gt; ComplyMove: chân lết như khi bị
///   còng, hai tay giữ dáng giơ của Comply), đã quỳ yên SettleTime giây. KHÔNG tránh khi đang trong quá trình còng
///   (CuffableBase.IsInCuffProcess: người chơi đang còng / cầm còng chĩa vào, đồng đội đã nhận lệnh còng mình, vừa khoá
///   còng xong) và khi con tin đang bị nghi phạm giữ.
/// - Chỗ tránh: trên NavMesh, lết thẳng tới được, không ai đứng, không nằm trên đường của ai khác, cách chỗ cũ tối đa
///   MaxShift m, đường lết không đi lại gần người đang tới.
/// - Vị trí kẹp trên NavMesh qua NavMeshAgent.nextPosition (agent chỉ còn là chướng ngại, updatePosition = false).
/// - Controller thiếu tham số KneelMoving / KneelX / KneelY (chưa chạy Tools/VR SWAT/NPC/Setup Surrender + Kneel Move
///   Anims) thì không làm gì.
/// CuffableBase.Awake tự gắn component này.
/// </summary>
[DisallowMultipleComponent]
public class NPCCuffedMakeWay : MonoBehaviour
{
    private static readonly int KneelMovingHash = Animator.StringToHash("KneelMoving");
    private static readonly int KneelXHash = Animator.StringToHash("KneelX");
    private static readonly int KneelYHash = Animator.StringToHash("KneelY");
    private static readonly int KneelSpeedHash = Animator.StringToHash("KneelSpeed");
    private static readonly int CuffedMoveHash = Animator.StringToHash("CuffedMove");
    private static readonly int ComplyMoveHash = Animator.StringToHash("ComplyMove");
    private static readonly int CuffedHash = Animator.StringToHash("Cuffed");
    private static readonly int ComplyHash = Animator.StringToHash("Comply");

    private const float ArriveDistance = 0.06f;

    [Tooltip("Bật / tắt việc lết tránh đường khi đã bị còng.")]
    [SerializeField] private bool _enabled = true;
    [Tooltip("Người chơi / đồng đội đi nhanh hơn ngần này (m/s) mới xét là đang đi tới.")]
    [SerializeField] private float _minMoverSpeed = 0.3f;
    [Tooltip("Xét đường đi của người đang tới xa tới ngần này phía trước (m).")]
    [SerializeField] private float _lookAhead = 4.5f;
    [Tooltip("Nửa bề rộng đường đi (m, tính từ tâm người đang tới tới tâm mình, chưa cộng bán kính thân mình).")]
    [SerializeField] private float _corridorHalfWidth = 0.6f;
    [Tooltip("Chỗ tránh cách đường đi ít nhất ngần này (m).")]
    [SerializeField] private float _clearance = 1.0f;
    [Tooltip("Lết xa nhất ngần này (m) so với chỗ đang quỳ.")]
    [SerializeField] private float _maxShift = 1.8f;
    [Tooltip("Còng xong phải quỳ yên ngần này (s) mới bắt đầu tránh đường.")]
    [SerializeField] private float _settleTime = 1f;
    [Tooltip("Lết tối đa ngần này (s) rồi thôi (bị kẹt).")]
    [SerializeField] private float _maxMoveTime = 8f;
    [Tooltip("Tốc độ lết dự phòng khi Animator bị cull (m/s).")]
    [SerializeField] private float _fallbackSpeed = 0.35f;
    [Tooltip("Tốc độ lết tối đa (m/s) dù gối trụ đo được nhanh hơn (chặn số liệu xấu).")]
    [SerializeField] private float _maxSpeed = 1.5f;
    [Tooltip("Nhịp phát anim lết (KneelSpeed). Lết ngang của clip gốc chỉ ~0.2 m/s; nhịp nhanh hơn thì né kịp, chân " +
             "vẫn không trượt vì thân dời theo gối trụ.")]
    [SerializeField, Range(0.5f, 2.5f)] private float _animSpeed = 1.25f;
    [Tooltip("Log mỗi lần lết tránh.")]
    [SerializeField] private bool _log;

    private NPCAgentBase _agent;
    private CuffableBase _cuff;
    private Animator _animator;
    private NavMeshAgent _nav;
    private NPCLocomotion _loco;
    private Renderer[] _renderers;
    private Transform _leftKnee, _rightKnee;
    private Transform[] _contacts; // gối + cổ chân + mũi chân: các điểm có thể chạm sàn khi quỳ
    private bool _ready;
    private bool _hasSpeedParam;

    private Vector3? _target;
    private float _moveStart;
    private float _nextCheck;
    private float _kneelSince = -1f;
    private bool _hasComplyMove;
    private Hostage _hostage;
    private Vector2 _blend;     // hướng lết muốn (một trong 4 hướng của clip)
    private Vector2 _animBlend; // KneelX / KneelY đang đặt (đổi hướng mượt)
    private Vector3[] _prevLocal;
    private bool _hasPrev;

    /// <summary>Đang lết tránh đường.</summary>
    public bool IsMoving => _target.HasValue;

    /// <summary>Chỗ đang lết tới.</summary>
    public Vector3? Target => _target;

    /// <summary>Số lần đã lết tránh (test).</summary>
    public int MoveCount { get; private set; }

    /// <summary>Tổng quãng thân đã dời theo gối trụ (m, test).</summary>
    public float PlantedTravel { get; private set; }

    /// <summary>Tổng quãng thân đã dời theo tốc độ dự phòng (Animator bị cull, m, test).</summary>
    public float FallbackTravel { get; private set; }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            if (!value) Stop();
        }
    }

    private void Awake()
    {
        _agent = GetComponent<NPCAgentBase>();
        _cuff = GetComponent<CuffableBase>();
        _animator = GetComponentInChildren<Animator>();
        _nav = GetComponent<NavMeshAgent>();
        _loco = GetComponent<NPCLocomotion>();
        _renderers = GetComponentsInChildren<SkinnedMeshRenderer>();
        if (_animator == null || !_animator.isHuman) return;
        _leftKnee = _animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        _rightKnee = _animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        _ready = _leftKnee != null && _rightKnee != null && _agent != null
                 && HasParam(KneelMovingHash) && HasParam(KneelXHash) && HasParam(KneelYHash);
        _hasSpeedParam = HasParam(KneelSpeedHash);
        var list = new System.Collections.Generic.List<Transform>();
        foreach (var b in new[] { HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.LeftFoot,
                     HumanBodyBones.RightFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightToes })
        {
            Transform t = _animator != null ? _animator.GetBoneTransform(b) : null;
            if (t != null) list.Add(t);
        }
        _contacts = list.ToArray();
        _prevLocal = new Vector3[_contacts.Length];
        _prevWorld = new Vector3[_contacts.Length];
        _hostage = GetComponent<Hostage>();
        _hasComplyMove = _animator.HasState(0, ComplyMoveHash);
        SetupArms();
    }

    private bool HasParam(int hash)
    {
        foreach (AnimatorControllerParameter p in _animator.parameters)
            if (p.nameHash == hash) return true;
        return false;
    }

    private void OnDisable() => Stop();

    private void Update()
    {
        if (!_enabled || !_ready) return;
        // Tránh đường khi đã còng hoặc đang đầu hàng (quỳ giơ tay); KHÔNG tránh khi đang trong quá trình còng
        // (người chơi đang còng / chĩa còng vào, đồng đội đã nhận lệnh còng mình, vừa khoá còng xong).
        if (!MayMakeWay())
        {
            Stop();
            _kneelSince = -1f;
            return;
        }
        // Vận tốc người chơi trong NPCBodies đo giữa hai lần đọc liên tiếp: đọc mỗi frame (cache theo frame, rẻ) để
        // không bị coi là dịch chuyển tức thời khi chỉ mình đọc (vd. không còn đồng đội nào đang đi).
        _ = NPCBodies.All;
        // Bắt đầu đếm khi đã quỳ yên hẳn (xong anim quỳ xuống / giơ tay / khoá còng), quỳ đủ SettleTime mới tránh.
        if (_kneelSince < 0f)
        {
            if (!InIdleKneel()) return;
            _kneelSince = Time.time;
        }
        if (Time.time - _kneelSince < _settleTime) return;

        Vector3 me = transform.position;
        if (_target.HasValue)
        {
            Vector3 to = Flat(_target.Value - me);
            if (to.magnitude <= ArriveDistance || Time.time - _moveStart > _maxMoveTime)
            {
                if (_log) Debug.Log($"[CuffedMakeWay] {name} {(to.magnitude <= ArriveDistance ? "đã tới chỗ tránh" : "lết quá lâu, dừng")} (còn {to.magnitude:0.00} m).", this);
                Stop();
                _nextCheck = Time.time + 0.5f;
                return;
            }
            // Chỗ đang tới lại nằm trên đường đi của người khác (người đó đổi hướng): chọn chỗ khác.
            if (Time.time >= _nextCheck)
            {
                _nextCheck = Time.time + 0.4f;
                if (FindMoverInWay(_target.Value, out NPCBodies.Body m2, out Vector3 d2) && TryFindSpot(me, m2, d2, out Vector3 again))
                    _target = again;
            }
            _blend = Cardinal(_target.Value - me, _blend);
            SetAnimator(true);
            return;
        }

        if (Time.time < _nextCheck) return;
        _nextCheck = Time.time + 0.25f;
        if (!InIdleKneel()) return; // đang trúng đạn / giật mình / chưa quỳ xong: để anim chạy hết
        if (!FindMoverInWay(me, out NPCBodies.Body mover, out Vector3 dir)) return;
        if (!TryFindSpot(me, mover, dir, out Vector3 spot)) return;
        Begin(spot, mover);
    }

    private void Begin(Vector3 spot, NPCBodies.Body mover)
    {
        _target = spot;
        _moveStart = Time.time;
        _hasPrev = false;
        _blend = Cardinal(spot - transform.position, Vector2.zero);
        _animBlend = _blend;
        if (TryGetComponent(out NPCStepTurn turn)) turn.Cancel(); // đang bước gối quay mặt thì thôi
        SetAnimator(true);
        MoveCount++;
        if (_log)
            Debug.Log($"[CuffedMakeWay] {name} lết tránh đường cho {(mover.IsPlayer ? "người chơi" : mover.Npc.name)} " +
                      $"({Flat(mover.Position - transform.position).magnitude:0.00} m, {Flat(mover.Velocity).magnitude:0.0} m/s) -> {spot}.", this);
    }

    private void Stop()
    {
        _target = null;
        _hasPrev = false;
        if (_ready && _animator != null) _animator.SetBool(KneelMovingHash, false);
    }

    private void SetAnimator(bool moving)
    {
        _animator.SetBool(KneelMovingHash, moving);
        // Đổi hướng lết (chữ L): blend tree trộn hai clip lệch pha nên gối "nhảy" trong pose; trộn CHẬM (~0.45 s cho 90°) để
        // tốc độ gối đó dưới MaxSpeed, thân theo kịp gối trụ (trộn nhanh thì thân bị cắt tốc độ, gối trượt).
        _animBlend = Vector2.MoveTowards(_animBlend, _blend, Time.deltaTime * 3f);
        _animator.SetFloat(KneelXHash, _animBlend.x);
        _animator.SetFloat(KneelYHash, _animBlend.y);
        if (_hasSpeedParam) _animator.SetFloat(KneelSpeedHash, _animSpeed);
    }

    /// <summary>
    /// Một trong 4 hướng lết của clip (tới / lùi / trái / phải, hệ trục của mình) gần hướng tới đích nhất. Không trộn hai
    /// hướng: trộn hai dáng lết thì không gối nào đứng yên hẳn (trượt). Có trễ: chỉ đổi trục khi trục kia lớn hơn rõ
    /// (đi chữ L tới đích thay vì đổi qua đổi lại).
    /// </summary>
    private Vector2 Cardinal(Vector3 toWorld, Vector2 current)
    {
        Vector3 l = transform.InverseTransformDirection(Flat(toWorld));
        // Đi hết một trục rồi mới đổi (đường chữ L, đổi hướng tối đa một lần): mỗi lần đổi hướng blend tree lẫn hai clip,
        // chân dễ trượt.
        bool keepX = current.x != 0f && l.x * current.x > 0.05f;
        bool keepZ = current.y != 0f && l.z * current.y > 0.05f;
        bool useX = keepX || (!keepZ && Mathf.Abs(l.x) > Mathf.Abs(l.z));
        return useX ? new Vector2(Mathf.Sign(l.x), 0f) : new Vector2(0f, Mathf.Sign(l.z));
    }


    /// <summary>
    /// Được lết tránh đường: còn sống, đã còng (Cuffed) hoặc đang đầu hàng quỳ giơ tay (controller có ComplyMove), không
    /// trong quá trình còng (CuffableBase.IsInCuffProcess), con tin không bị nghi phạm giữ làm lá chắn.
    /// </summary>
    private bool MayMakeWay()
    {
        if (_agent.IsDead) return false;
        if (!_agent.IsRestrained && !(_agent.IsSurrendered && _hasComplyMove)) return false;
        if (_cuff != null && _cuff.IsInCuffProcess) return false;
        if (_hostage != null && _hostage.IsHeld) return false;
        return true;
    }

    // ---------- Giữ hai tay giơ khi lết lúc đầu hàng ----------

    // ComplyMove dùng chung blend tree lết của CuffedMove (tay sau lưng): chép lại tay giơ của dáng Comply lên tay.
    private Transform[] _armBones;
    private Quaternion[] _armPose;
    private bool _hasArmPose;
    private Transform _spine;
    private Quaternion _spinePose;

    private void SetupArms()
    {
        var list = new System.Collections.Generic.List<Transform>();
        // Cả cột sống lên tới đầu: clip lết (tay sau lưng) gập thân về trước, chỉ chép tay thì tay giơ cũng chúi xuống theo.
        foreach (var b in new[] { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck, HumanBodyBones.Head,
                                  HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder })
        {
            Transform t = _animator.GetBoneTransform(b);
            if (t != null) list.Add(t);
        }
        foreach (var b in new[] { HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm })
        {
            Transform t = _animator.GetBoneTransform(b);
            if (t != null) list.AddRange(t.GetComponentsInChildren<Transform>(true)); // cánh tay, cẳng tay, bàn tay, ngón
        }
        _armBones = list.ToArray();
        _spine = _animator.GetBoneTransform(HumanBodyBones.Spine);
        _armPose = new Quaternion[_armBones.Length];
    }

    /// <summary>Sau Animator: quỳ yên Comply thì nhớ dáng tay; đang lết ComplyMove thì đặt lại tay giơ như lúc quỳ yên.</summary>
    private void HoldComplyArms()
    {
        if (_armBones == null || !_hasComplyMove) return;
        bool trans = _animator.IsInTransition(0);
        int cur = _animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
        if (cur == ComplyHash && !trans)
        {
            for (int i = 0; i < _armBones.Length; i++) _armPose[i] = _armBones[i].localRotation;
            if (_spine != null) _spinePose = Quaternion.Inverse(transform.rotation) * _spine.rotation;
            _hasArmPose = true;
            return;
        }
        if (!_hasArmPose) return;
        bool moving = cur == ComplyMoveHash || (trans && cur == ComplyHash && _animator.GetNextAnimatorStateInfo(0).shortNameHash == ComplyMoveHash);
        if (!moving) return;
        for (int i = 0; i < _armBones.Length; i++) _armBones[i].localRotation = _armPose[i];
        // Hông lắc / gập theo nhịp lết: giữ hướng cột sống theo gốc nhân vật (không theo hông), thân trên thẳng như lúc quỳ yên.
        if (_spine != null) _spine.rotation = transform.rotation * _spinePose;
    }
    // ---------- Dời thân theo gối trụ ----------

    private void LateUpdate()
    {
        if (_ready) HoldComplyArms();
        MoveAlongPlantedKnee();
    }

    private void MoveAlongPlantedKnee()
    {
        if (!_target.HasValue || !_ready || !InMoveState())
        {
            _hasPrev = false;
            _hasPrevWorld = false;
            return;
        }
        Vector3 pos = transform.position;
        Vector3 to = Flat(_target.Value - pos);
        // Hướng anim đang lết (theo blend thật), không phải hướng tới đích: thân đi đúng hướng chân đi.
        Vector3 dirLocal = new Vector3(_animBlend.x, 0f, _animBlend.y);
        if (dirLocal.sqrMagnitude < 0.0001f) return;
        dirLocal.Normalize();
        Vector3 dirWorld = Flat(transform.TransformDirection(dirLocal)).normalized;
        float cap = Mathf.Min(Mathf.Max(0f, Vector3.Dot(to, dirWorld)) + 0.02f, _maxSpeed * Time.deltaTime);

        Vector3 step = Vector3.zero; // world
        if (PoseIsWritten())
        {
            // Gối trụ = gối đang lùi về (ngược hướng lết) nhiều hơn trong hệ trục của mình. Thân dời đúng bằng quãng gối đó
            // lùi (cả thành phần ngang), nên gối trụ đứng yên trên sàn.
            float lowest = float.MaxValue;
            for (int i = 0; i < _contacts.Length; i++)
                lowest = Mathf.Min(lowest, transform.InverseTransformPoint(_contacts[i].position).y);
            float best = 0f;
            // Lúc blend đang đổi hướng lết (vd. TRÁI -> LÙI), gối trụ lùi theo hướng pha giữa hai clip, lệch khỏi hướng blend:
            // xét cả hướng tới đích, không thì gối trụ bị bỏ qua (thân đứng im) mà gối vẫn trượt trên sàn.
            Vector3 toLocal = Flat(transform.InverseTransformDirection(to));
            toLocal = toLocal.sqrMagnitude > 0.0001f ? toLocal.normalized : dirLocal;
            for (int i = 0; i < _contacts.Length; i++)
            {
                Vector3 p = transform.InverseTransformPoint(_contacts[i].position);
                if (_hasPrev && p.y < lowest + GroundBand)
                {
                    Vector3 d = Flat(p - _prevLocal[i]);
                    float back = Mathf.Max(-Vector3.Dot(d, dirLocal), -Vector3.Dot(d, toLocal));
                    if (back > best)
                    {
                        best = back;
                        step = Flat(transform.TransformVector(-d));
                    }
                }
                _prevLocal[i] = p;
            }
            _hasPrev = true;
            float raw = step.magnitude;
            // Giới hạn theo quãng còn lại tới đích đo theo chính hướng thân sắp dời (lúc đổi hướng nó lệch hướng blend).
            if (raw > 0.0001f) cap = Mathf.Min(Mathf.Max(0f, Vector3.Dot(to, step / raw)) + 0.02f, _maxSpeed * Time.deltaTime);
            if (raw > cap) step = step.normalized * cap;
            PlantedTravel += step.magnitude;
            if (InSteadyMove()) CappedTravel += raw - step.magnitude;
        }
        else
        {
            _hasPrev = false;
            step = dirWorld * Mathf.Min(_fallbackSpeed * Time.deltaTime, cap);
            FallbackTravel += step.magnitude;
        }
        if (step.sqrMagnitude > 0f) MoveBy(step);
        MeasureSlide();
    }

    private const float GroundBand = 0.12f;
    private Vector3[] _prevWorld;
    private bool _hasPrevWorld;

    /// <summary>Quãng bị cắt do chạm đích / tốc độ tối đa (m, test).</summary>
    public float CappedTravel { get; private set; }

    private bool InSteadyMove() =>
        !_animator.IsInTransition(0) && IsMoveHash(_animator.GetCurrentAnimatorStateInfo(0).shortNameHash);

    private static bool IsMoveHash(int h) => h == CuffedMoveHash || h == ComplyMoveHash;

    /// <summary>Đang quỳ yên (Comply: đầu hàng giơ tay / Cuffed: đã còng), không giữa transition: mới được bắt đầu lết.</summary>
    private bool InIdleKneel()
    {
        if (_animator.IsInTransition(0)) return false;
        int h = _animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
        return h == CuffedHash || (h == ComplyHash && _hasComplyMove);
    }

    /// <summary>Tổng quãng gối trụ (gối đứng yên nhất) trượt trên sàn trong lúc lết (m, test).</summary>
    public float SlideTravel { get; private set; }

    /// <summary>Tổng thời gian đã lết trong state CuffedMove (s, test).</summary>
    public float MoveTime { get; private set; }

    /// <summary>Đo trượt: frame này gối đứng yên nhất dời bao nhiêu trên sàn (chỉ khi đã vào hẳn CuffedMove).</summary>
    private void MeasureSlide()
    {
        bool steady = InSteadyMove();
        float lowest = float.MaxValue;
        for (int i = 0; i < _contacts.Length; i++) lowest = Mathf.Min(lowest, _contacts[i].position.y);
        float min = float.MaxValue;
        for (int i = 0; i < _contacts.Length; i++)
        {
            Vector3 p = _contacts[i].position;
            if (_hasPrevWorld && p.y < lowest + GroundBand) min = Mathf.Min(min, Flat(p - _prevWorld[i]).magnitude);
            _prevWorld[i] = p;
        }
        // Frame giật (dt lớn): anim nhảy cả đoạn trong một frame, không đo được trượt thật, bỏ qua.
        if (_hasPrevWorld && steady && min < float.MaxValue && Time.deltaTime <= 0.1f)
        {
            SlideTravel += min;
            MoveTime += Time.deltaTime;
        }
        _hasPrevWorld = true;
    }

    private bool InMoveState()
    {
        if (IsMoveHash(_animator.GetCurrentAnimatorStateInfo(0).shortNameHash)) return true;
        return _animator.IsInTransition(0) && IsMoveHash(_animator.GetNextAnimatorStateInfo(0).shortNameHash);
    }

    private void MoveBy(Vector3 delta)
    {
        Vector3 next = transform.position + delta;
        if (_nav != null && _nav.enabled && _nav.isOnNavMesh)
        {
            // nextPosition tự kẹp vào NavMesh: không lết xuyên tường / ra ngoài NavMesh.
            _nav.nextPosition = next;
            transform.position = _nav.nextPosition;
        }
        else if (!NavMesh.Raycast(transform.position, next, out _, NavMesh.AllAreas)) transform.position = next;
    }

    private bool PoseIsWritten()
    {
        if (_animator.cullingMode == AnimatorCullingMode.AlwaysAnimate) return true;
        foreach (Renderer r in _renderers)
            if (r != null && r.isVisible) return true;
        return false;
    }

    // ---------- Ai đang đi tới ----------

    private float MyRadius => _loco != null ? _loco.BodyRadius : NPCBodies.DefaultRadius;

    /// <summary>point nằm trên đường sắp đi của người chơi / một đồng đội đang đi. dir = hướng đi của người đó.</summary>
    private bool FindMoverInWay(Vector3 point, out NPCBodies.Body mover, out Vector3 dir)
    {
        float half = _corridorHalfWidth + MyRadius;
        foreach (NPCBodies.Body b in NPCBodies.All)
        {
            if (b.Npc == _loco) continue;
            if (!b.IsPlayer && !b.Npc.TryGetComponent(out Teammate _)) continue;
            if (Mathf.Abs(b.Position.y - point.y) > 2.2f) continue; // Position của người chơi là đầu (camera)
            Vector3 v = Flat(b.Velocity);
            float speed = v.magnitude;
            if (speed < _minMoverSpeed) continue;
            dir = v / speed;
            Vector3 rel = Flat(point - b.Position);
            float along = Vector3.Dot(rel, dir);
            if (along > -0.2f && along < _lookAhead && (rel - dir * along).magnitude < half)
            {
                mover = b;
                return true;
            }
            // Đồng đội: đường đi của agent (đi vòng qua góc) đi qua chỗ mình.
            if (!b.IsPlayer && OnAgentPath(b.Npc, point, half, out Vector3 segDir))
            {
                mover = b;
                dir = segDir;
                return true;
            }
        }
        mover = default;
        dir = Vector3.forward;
        return false;
    }

    private bool OnAgentPath(NPCLocomotion npc, Vector3 point, float half, out Vector3 segDir)
    {
        segDir = Vector3.forward;
        if (!npc.TryGetComponent(out NavMeshAgent a) || !a.enabled || !a.hasPath || a.pathPending) return false;
        Vector3[] corners = a.path.corners;
        Vector3 prev = npc.transform.position;
        float walked = 0f;
        for (int i = 1; i < corners.Length && walked < _lookAhead; i++)
        {
            Vector3 seg = Flat(corners[i] - prev);
            float len = seg.magnitude;
            if (len > 0.01f)
            {
                Vector3 d = seg / len;
                float t = Mathf.Clamp(Vector3.Dot(Flat(point - prev), d), 0f, Mathf.Min(len, _lookAhead - walked));
                if (Flat(point - (prev + d * t)).magnitude < half && Mathf.Abs(corners[i].y - point.y) < 1.5f)
                {
                    segDir = d;
                    return true;
                }
            }
            walked += len;
            prev = corners[i];
        }
        return false;
    }

    // ---------- Chọn chỗ tránh ----------

    private bool TryFindSpot(Vector3 me, NPCBodies.Body mover, Vector3 dir, out Vector3 best)
    {
        best = default;
        float bestCost = float.PositiveInfinity;
        Vector3 right = Vector3.Cross(Vector3.up, dir);
        Vector3 rel = Flat(me - mover.Position);
        float lateral = Vector3.Dot(rel, right);
        float side = lateral >= 0f ? 1f : -1f;
        float along = Vector3.Dot(rel, dir);
        Vector3 line = new Vector3(mover.Position.x, me.y, mover.Position.z) + dir * along;
        float off = _clearance + MyRadius;

        // Lết ngang ra khỏi đường đi (ưu tiên phía đang lệch sẵn, nhích trước / sau một chút).
        foreach (float s in new[] { side, -side })
        foreach (float f in new[] { 0f, 0.3f, -0.3f, 0.6f })
            Consider(me, mover, line + right * (s * off) + dir * f, s == side ? 0f : 0.6f, ref best, ref bestCost);
        // Hẹp (hành lang): tìm quanh mình.
        if (float.IsPositiveInfinity(bestCost))
            foreach (float r in new[] { 0.8f, 1.3f })
            for (int i = 0; i < 12; i++)
                Consider(me, mover, me + Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward * r, 0.3f, ref best, ref bestCost);
        return !float.IsPositiveInfinity(bestCost);
    }

    private void Consider(Vector3 me, NPCBodies.Body mover, Vector3 wanted, float penalty, ref Vector3 best, ref float bestCost)
    {
        if (!NavMesh.SamplePosition(wanted, out NavMeshHit hit, 0.3f, NavMesh.AllAreas)) return;
        Vector3 c = hit.position;
        if (Mathf.Abs(c.y - me.y) > 0.4f) return;
        float dist = Flat(c - me).magnitude;
        if (dist < 0.25f || dist > _maxShift) return;
        if (NavMesh.Raycast(me, c, out _, NavMesh.AllAreas)) return;
        if (FindMoverInWay(c, out _, out _)) return;
        if (Flat(c - mover.Position).magnitude < MyRadius + NPCBodies.PlayerRadius + 0.5f) return;
        if (!NPCBodies.IsSpotFree(_loco, c)) return;
        if (!AwayFrom(me, c, mover.Position)) return;
        float cost = dist + penalty;
        if (cost >= bestCost) return;
        bestCost = cost;
        best = c;
    }

    /// <summary>Đường lết me -> c không đi lại gần người đang tới hơn bây giờ (không lết cắt ngang trước mặt họ).</summary>
    private static bool AwayFrom(Vector3 me, Vector3 c, Vector3 other)
    {
        Vector3 ab = Flat(c - me);
        Vector3 ap = Flat(other - me);
        float len2 = ab.sqrMagnitude;
        float t = len2 > 0.0001f ? Mathf.Clamp01(Vector3.Dot(ap, ab) / len2) : 0f;
        return (ap - ab * t).magnitude >= Mathf.Min(ap.magnitude, 0.6f) - 0.01f;
    }

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
}
