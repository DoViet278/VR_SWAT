using System.Linq;
using UnityEngine;

/// <summary>
/// Không cho súng NPC chọc xuyên tường / vật cản khi NPC đứng sát, đồng thời không cho súng xuyên vào chính thân NPC
/// (giống người thật: sát tường thì hạ súng / thu súng về mà súng vẫn nằm ngoài người). Tự gắn bởi NPCWeaponHolder.
///
/// Mỗi frame, sau Animator và TRƯỚC IK tay trái của NPCWeaponHolder:
/// 1. Dò súng ở tư thế anim (SphereCast vai -> nòng và dọc thân súng). Không vướng: súng giữ nguyên anim.
/// 2. Vướng: thử lần lượt các tư thế (góc hạ tăng dần; với mỗi góc: xoay thân trên, kéo súng lùi theo phương ngang,
///    mức thu súng về giữa ngực). Mỗi tư thế được ÁP THẬT lên xương rồi đo:
///    - thân súng không chạm tường / vật cản;
///    - thân súng không xuyên vào thân NPC (thân, đầu, chân xấp xỉ bằng capsule theo xương): phần súng phía trước tay
///      phải không được lấn vào người; báng súng phía sau tay chỉ được tì vai như tư thế anim, không lấn sâu hơn;
///    - tay trái với tới tay cầm.
///    Chọn tư thế đầu tiên đạt cả ba (ít hạ súng nhất); không có thì chọn tư thế ít vi phạm nhất.
/// 3. Thông số tư thế được làm mượt. Sau khi áp, nếu súng vẫn lấn vào thân (đang chuyển tư thế) thì đẩy súng ra theo
///    pháp tuyến chỗ chạm (IK tay phải, giữ hướng cổ tay) — súng không bao giờ nằm trong người.
/// Súng đang hạ / kéo nhiều thì không bắn (<see cref="BlocksFire"/>).
/// Đường bắn bị chắn (NPCWeaponHolder.LowReadyPitch) cũng hạ súng bằng tay ở đây, không gập lưng để chúc nòng.
/// </summary>
[DefaultExecutionOrder(-20)] // trước NPCWeaponHolder.LateUpdate (IK tay trái)
[DisallowMultipleComponent]
public class NPCWeaponWallAvoid : MonoBehaviour
{
    [Tooltip("Bán kính SphereCast (độ dày nòng + khoảng hở).")]
    [SerializeField] private float _radius = 0.04f;
    [Tooltip("Khoảng đệm phía trước đầu nòng (m).")]
    [SerializeField] private float _muzzleMargin = 0.06f;
    [Tooltip("Góc hạ súng tối đa (độ).")]
    [SerializeField, Range(0f, 85f)] private float _maxLowerAngle = 80f;
    [Tooltip("Kéo súng lùi tối đa (m).")]
    [SerializeField] private float _maxPull = 0.35f;
    [Tooltip("Tốc độ hạ / nâng súng (độ/giây).")]
    [SerializeField] private float _angleSpeed = 300f;
    [Tooltip("Tốc độ kéo / đẩy súng (m/giây).")]
    [SerializeField] private float _pullSpeed = 1.5f;
    [Tooltip("Súng hạ quá góc này thì không bắn.")]
    [SerializeField] private float _maxFireAngle = 20f;
    [Tooltip("Xoay thân trên sang phải tối đa (độ) khi súng hạ sâu, để tay trái vẫn với tới súng.")]
    [SerializeField, Range(0f, 70f)] private float _maxTwist = 50f;
    [Tooltip("Góc hạ súng bắt đầu / đạt xoay thân tối đa.")]
    [SerializeField] private Vector2 _twistFromAngle = new Vector2(25f, 60f);
    [Tooltip("Tỉ lệ đầu xoay ngược lại (giữ mắt nhìn về phía trước).")]
    [SerializeField, Range(0f, 1f)] private float _headCounter = 0.7f;
    [Tooltip("Khi kéo lùi, mức thu súng ngang về giữa ngực tối đa (0 = chỉ lùi thẳng).")]
    [SerializeField, Range(0f, 1.5f)] private float _centerPull = 0.7f;
    [Tooltip("Tốc độ xoay thân (độ/giây).")]
    [SerializeField] private float _twistSpeed = 150f;
    [Tooltip("Bán kính thân súng khi xét va chạm với người NPC (m).")]
    [SerializeField] private float _gunRadius = 0.035f;
    [Tooltip("Khoảng thời gian giữa hai lần tìm tư thế (giây).")]
    [SerializeField] private float _searchInterval = 0.1f;
    [Tooltip("Ưu tiên chỉ HẠ súng (low ready): không kéo súng lùi, không xoay thân trên. Chỉ khi hạ hết cỡ vẫn vướng " +
             "mới kéo lùi / xoay thân.")]
    [SerializeField] private bool _lowerOnly = true;
    [Tooltip("Hết vướng thì giữ súng hạ thêm ngần này giây rồi mới nâng (đứng sát ngưỡng không nâng / hạ liên tục).")]
    [SerializeField] private float _releaseDelay = 0.4f;

    private const float AngleStep = 5f;
    private const float FrontTolerance = 0.01f;  // phần súng trước tay phải: lấn vào người tối đa 1 cm
    private const float RearTolerance = 0.02f;   // báng súng: lấn sâu hơn tư thế anim tối đa 2 cm
    private const float ReachTolerance = 0.01f;  // tay trái thiếu tầm với tối đa 1 cm
    private static readonly RaycastHit[] s_Hits = new RaycastHit[16];

    /// <summary>Thân người xấp xỉ bằng capsule theo xương (không gồm hai tay — tay đang cầm súng).</summary>
    private static readonly (HumanBodyBones a, HumanBodyBones b, float r)[] s_Body =
    {
        (HumanBodyBones.Hips, HumanBodyBones.Spine, 0.13f),
        (HumanBodyBones.Spine, HumanBodyBones.Chest, 0.13f),
        (HumanBodyBones.Chest, HumanBodyBones.Neck, 0.14f),
        (HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, 0.075f),
        (HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, 0.055f),
        (HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, 0.075f),
        (HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, 0.055f),
    };
    private const float HeadRadius = 0.1f;

    private struct Pose
    {
        public float Angle, Pull, Twist, Center;
    }

    private NPCWeaponHolder _holder;
    private Animator _animator;
    private NPCAgentBase _agent;
    private Transform _shoulder, _elbow, _hand;
    private Transform _leftUpper;
    private float _leftArmLength;
    private SkinnedMeshRenderer[] _renderers;
    private Transform[] _spine;
    private Transform _neck;
    private Transform[] _chain;
    private Quaternion[] _animPose;

    private NPCWeapon _shapeOf;
    private Vector3 _shapeRear, _shapeFront; // trục thân súng trong local của súng

    private Pose _current;
    private Pose _target;
    private float _nextSearch;
    private float _rearBaseline;
    private const float LowReadyPull = 0.1f; // kéo súng sát ngực tối đa ở tư thế low ready (m)
    private bool _ready;       // súng hạ theo LowReadyPitch của NPCWeaponHolder (giữ tới khi nâng xong)
    private float _readyAngle; // góc hạ tương ứng (độ, 0 = không hạ), chỉ đổi khi lệch hơn ReadyHysteresis
    private const float ReadyHysteresis = 4f;
    private float _blockedUntil; // còn giữ súng hạ tới lúc này (sau lần vướng gần nhất)

    /// <summary>Góc súng đang bị hạ (độ, đã làm mượt).</summary>
    public float LowerAngle => _current.Angle;
    /// <summary>Súng đang bị kéo lùi (m, đã làm mượt).</summary>
    public float Pull => _current.Pull;
    /// <summary>Thân trên đang xoay sang phải (độ, đã làm mượt).</summary>
    public float Twist => _current.Twist;
    /// <summary>Súng (tư thế anim) đang bị vật cản chặn.</summary>
    public bool Blocked { get; private set; }
    /// <summary>
    /// Đang tránh tường (vướng, hoặc súng còn hạ / kéo): NPCWeaponHolder không xoay thân trên để nòng chĩa lại vào mục
    /// tiêu lúc này (xoay vậy là bẻ thân trên ngửa ra sau, giành nhau với tư thế hạ súng, gây giật).
    /// </summary>
    public bool Lowering => Blocked || (!_ready && Lowered);
    /// <summary>
    /// Đang hạ súng vì đường bắn bị chắn (kể cả lúc nâng súng lại sau đó), không vướng tường: góc chúc nòng do tay lo,
    /// NPCWeaponHolder chỉ được xoay ngang thân trên.
    /// </summary>
    public bool LowReady => _ready && !Blocked;
    private bool Lowered => _current.Angle > 0.5f || _current.Pull > 0.005f;
    /// <summary>Súng đang hạ / kéo nhiều, không bắn được.</summary>
    public bool BlocksFire => _current.Angle > _maxFireAngle || _current.Pull > 0.08f;
    /// <summary>(Debug) số lần bước an toàn phải đẩy súng ra khỏi thân.</summary>
    public int BodyPushes { get; private set; }

    private void Awake()
    {
        _holder = GetComponent<NPCWeaponHolder>();
        _animator = GetComponent<Animator>();
        _agent = GetComponentInParent<NPCAgentBase>();
        if (_animator != null && _animator.isHuman)
        {
            _shoulder = _animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            _elbow = _animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            _hand = _animator.GetBoneTransform(HumanBodyBones.RightHand);
            _spine = new[] { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest }
                .Select(_animator.GetBoneTransform).Where(b => b != null).ToArray();
            _neck = _animator.GetBoneTransform(HumanBodyBones.Neck) ?? _animator.GetBoneTransform(HumanBodyBones.Head);
            _leftUpper = _animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform lLow = _animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform lHand = _animator.GetBoneTransform(HumanBodyBones.LeftHand);
            if (_leftUpper != null && lLow != null && lHand != null)
                _leftArmLength = Vector3.Distance(_leftUpper.position, lLow.position) + Vector3.Distance(lLow.position, lHand.position);
        }
        if (_shoulder == null || _elbow == null || _hand == null)
        {
            enabled = false;
            return;
        }
        _chain = _spine.Concat(new[] { _neck, _shoulder, _elbow, _hand }).Where(b => b != null).Distinct().ToArray();
        _animPose = new Quaternion[_chain.Length];
        _nextSearch = Random.value * _searchInterval; // NPC không cùng tìm một frame
    }

    private void LateUpdate()
    {
        // Animator bị cull (không camera nào thấy NPC) thì không ghi lại xương mỗi frame: chỉnh xương lúc đó sẽ cộng dồn.
        // Không đo được thì cũng không được giữ mãi trạng thái "đang vướng" (nghi phạm sau lưng người chơi sẽ không bao giờ bắn).
        if (!AnimatorWritesBones())
        {
            Blocked = false;
            _target = default;
            _readyAngle = 0f;
            Smooth(Time.deltaTime);
            return;
        }
        NPCWeapon weapon = _holder != null ? _holder.Weapon : null;
        bool active = weapon != null && !_holder.IsStowed && weapon.Muzzle != null && weapon.transform.IsChildOf(_hand)
                      && (_agent == null || !_agent.IsDead);
        float dt = Time.deltaTime;
        SaveAnimPose();

        if (!active)
        {
            Blocked = false;
            _target = default;
            _readyAngle = 0f;
            Smooth(dt);
            if (_agent == null || !_agent.IsDead) ApplyTwist(_current.Twist);
            return;
        }

        CacheShape(weapon);
        if (Time.time >= _nextSearch || (!Blocked && _target.Angle == 0f && _target.Pull == 0f && WallBlocked(weapon)))
        {
            _nextSearch = Time.time + _searchInterval;
            Search(weapon);
            RestoreAnimPose();
        }

        Smooth(dt);
        ApplyPose(weapon, _current);
        KeepOutOfBody(weapon);
    }

    // ---------------- Tìm tư thế ----------------

    /// <summary>Thử các tư thế trên xương thật, chọn tư thế ít hạ súng nhất mà không chạm tường, không xuyên người.</summary>
    private void Search(NPCWeapon weapon)
    {
        // Tư thế anim: báng súng tì vai bao nhiêu thì đó là mức cho phép.
        GunBodyPenetration(weapon, out _, out _rearBaseline);
        Blocked = WallBlocked(weapon);
        UpdateReadyAngle(weapon);
        if (!Blocked && _readyAngle <= 0f)
        {
            // Vừa hết vướng: giữ súng hạ thêm một chút rồi mới nâng (tránh nâng / hạ liên tục khi đứng sát ngưỡng).
            if (Time.time >= _blockedUntil) _target = default;
            return;
        }
        if (Blocked) _blockedUntil = Time.time + _releaseDelay;

        // Ưu tiên chỉ hạ súng xuống (low ready): không kéo lùi, không xoay thân trên, thân người giữ nguyên tư thế anim.
        // Không góc nào đạt hẳn: vẫn chỉ hạ, chọn góc ít vi phạm nhất (phần súng còn lấn vào người được KeepOutOfBody
        // đẩy ra); không bao giờ kéo súng lùi / xoay thân trên — đó là thứ làm thân người bị đẩy ra sau và giật.
        if (_lowerOnly || !Blocked)
        {
            // Đường bắn bị chắn: hạ ít nhất bằng góc được yêu cầu. Vướng tường: bắt đầu từ góc đang dùng.
            float from = Mathf.Max(AngleStep, _readyAngle, Blocked ? _target.Angle - AngleStep : 0f);
            float bestLowerCost = float.MaxValue;
            var bestLower = new Pose { Angle = _maxLowerAngle };
            // Hạ súng xoay quanh tay phải nên tay cầm trước văng xa vai trái: nếu tay trái với không tới thì kéo súng sát
            // ngực một chút (tối đa LowReadyPull), vẫn không xoay thân trên.
            for (float pull = 0f; pull <= LowReadyPull + 1e-4f; pull += LowReadyPull * 0.5f)
            for (float a = from; a <= _maxLowerAngle + 0.01f; a += AngleStep)
            {
                var pose = new Pose { Angle = a, Pull = pull };
                RestoreAnimPose();
                ApplyPose(weapon, pose);
                float cost = LowerOnlyCost(weapon);
                if (cost <= 0f)
                {
                    _target = pose;
                    return;
                }
                if (cost < bestLowerCost - 1e-4f) { bestLowerCost = cost; bestLower = pose; }
            }
            _target = bestLower;
            return;
        }

        // Tư thế đang dùng vẫn đạt thì giữ (đỡ tốn tìm lại, súng không nhảy qua lại giữa các tư thế tương đương).
        if (_target.Angle > 0f || _target.Pull > 0f)
        {
            RestoreAnimPose();
            ApplyPose(weapon, _target);
            Violation(weapon, out bool stillOk);
            if (stillOk) return;
        }

        float bestCost = float.MaxValue;
        Pose best = new Pose { Angle = _maxLowerAngle, Pull = _maxPull, Twist = TwistFor(_maxLowerAngle), Center = _centerPull };
        float[] centers = { _centerPull, _centerPull * 0.5f, 0f };
        for (float a = 0f; a <= _maxLowerAngle + 0.01f; a += AngleStep)
        {
            float tw = TwistFor(a);
            // Xoay thân theo góc hạ; không đạt thì thử xoay hết cỡ (tay trái với tới súng hạ sâu bên phải).
            for (int k = 0; k < 2; k++)
            foreach (float c in centers)
            {
                if (k == 1 && (tw >= _maxTwist - 0.01f || a < _twistFromAngle.x)) break;
                var pose = new Pose { Angle = a, Twist = k == 0 ? tw : _maxTwist, Center = c };
                // Lượng kéo cần để thân súng ra khỏi tường ở góc này; thử thêm một nấc nếu kéo kèm thu vào ngực chưa đủ.
                pose.Pull = PullNeeded(weapon, pose);
                for (int step = 0; step < 2; step++)
                {
                    RestoreAnimPose();
                    ApplyPose(weapon, pose);
                    float cost = Violation(weapon, out bool ok);
                    if (ok)
                    {
                        _target = pose;
                        return;
                    }
                    if (cost < bestCost)
                    {
                        bestCost = cost;
                        best = pose;
                    }
                    if (pose.Pull >= _maxPull) break;
                    pose.Pull = Mathf.Min(_maxPull, pose.Pull + 0.08f);
                }
            }
        }
        _target = best;
    }

    /// <summary>
    /// Góc phải hạ từ tư thế anim để nòng chúc xuống LowReadyPitch. Đo trên tư thế anim (gọi trước khi thử tư thế).
    /// </summary>
    private void UpdateReadyAngle(NPCWeapon weapon)
    {
        float pitch = _holder.LowReadyPitch;
        if (pitch <= 0f)
        {
            _readyAngle = 0f;
            return;
        }
        float animPitch = Mathf.Asin(Mathf.Clamp(-weapon.Muzzle.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        float want = Mathf.Clamp(pitch - animPitch, 0f, _maxLowerAngle);
        if (want < AngleStep) want = 0f;
        if (want == 0f || _readyAngle == 0f || Mathf.Abs(want - _readyAngle) > ReadyHysteresis) _readyAngle = want;
        if (_readyAngle > 0f) _ready = true;
    }

    /// <summary>Kéo lùi (m) cần để thân súng hết chạm vật cản ở tư thế (góc, xoay thân) đã cho.</summary>
    private float PullNeeded(NPCWeapon weapon, Pose pose)
    {
        RestoreAnimPose();
        ApplyPose(weapon, new Pose { Angle = pose.Angle, Twist = pose.Twist });
        GunAxis(weapon, out Vector3 rear, out Vector3 front);
        Vector3 tip = front + (front - rear).normalized * _muzzleMargin;
        if (!Cast(rear, (tip - rear).normalized, Vector3.Distance(rear, tip), out float free)) return 0f;
        Vector3 d = (tip - rear).normalized;
        float need = (Vector3.Distance(rear, tip) - free) * new Vector3(d.x, 0f, d.z).magnitude + 0.02f;
        return Mathf.Clamp(need, 0f, _maxPull);
    }

    /// <summary>Mức vi phạm của tư thế đang áp trên xương (0 = đạt). ok = không chạm tường, không xuyên người, tay trái với tới.</summary>
    private float Violation(NPCWeapon weapon, out bool ok)
    {
        float wall = WallBlocked(weapon) ? 1f : 0f;
        GunBodyPenetration(weapon, out float front, out float rear);
        float frontOver = Mathf.Max(0f, front - FrontTolerance);
        float rearOver = Mathf.Max(0f, rear - Mathf.Max(0f, _rearBaseline) - RearTolerance);
        float reachOver = 0f;
        if (!LeftHandBusy && _leftUpper != null && weapon.LeftHandGrip != null && _leftArmLength > 0f)
            reachOver = Mathf.Max(0f, Vector3.Distance(_leftUpper.position, weapon.LeftHandGrip.position) - _leftArmLength - ReachTolerance);
        ok = wall == 0f && frontOver == 0f && rearOver == 0f && reachOver == 0f;
        return wall * 10f + (frontOver + rearOver) * 20f + reachOver * 5f;
    }

    /// <summary>
    /// Mức vi phạm của tư thế chỉ hạ súng đang áp trên xương (0 = đạt): thân súng chạm tường, xuyên người, tay trái với
    /// hụt quá 4 cm (IK tay trái vươn hết cỡ, chấp nhận hơn là bẻ thân người).
    /// </summary>
    private float LowerOnlyCost(NPCWeapon weapon)
    {
        float wall = WallBlocked(weapon) ? 1f : 0f;
        GunBodyPenetration(weapon, out float front, out float rear);
        float body = Mathf.Max(0f, front - FrontTolerance) + Mathf.Max(0f, rear - Mathf.Max(0f, _rearBaseline) - RearTolerance);
        float reach = 0f;
        if (!LeftHandBusy && _leftUpper != null && weapon.LeftHandGrip != null && _leftArmLength > 0f)
            reach = Mathf.Max(0f, Vector3.Distance(_leftUpper.position, weapon.LeftHandGrip.position) - _leftArmLength - 0.04f);
        return wall * 10f + body * 20f + reach * 5f;
    }

    /// <summary>Tay trái đang vươn đi việc khác (mở cửa, phá khóa): không cần với tới súng, khỏi xoay thân cho tay với.</summary>
    private bool LeftHandBusy => _holder != null && _holder.ReachWeight > 0.01f;

    private float TwistFor(float angle) => _maxTwist * Mathf.InverseLerp(_twistFromAngle.x, _twistFromAngle.y, angle);

    private void Smooth(float dt)
    {
        // Nâng súng / đẩy súng ra chậm hơn hạ / thu vào (tránh rung khi đứng ngay ngưỡng). Đường bắn vừa trống lại thì
        // nâng nhanh như lúc hạ để kịp bắn.
        float raise = LowReady ? 1f : 0.5f;
        _current.Angle = Mathf.MoveTowards(_current.Angle, _target.Angle, _angleSpeed * (_target.Angle < _current.Angle ? raise : 1f) * dt);
        _current.Pull = Mathf.MoveTowards(_current.Pull, _target.Pull, _pullSpeed * (_target.Pull < _current.Pull ? raise : 1f) * dt);
        if (_ready && _readyAngle <= 0f && !Lowered) _ready = false;
        _current.Twist = Mathf.MoveTowards(_current.Twist, _target.Twist, _twistSpeed * dt);
        _current.Center = Mathf.MoveTowards(_current.Center, _target.Center, 3f * dt);
    }

    // ---------------- Áp tư thế ----------------

    /// <summary>Áp tư thế lên xương (từ tư thế anim): xoay thân, hạ cánh tay phải quanh vai, kéo cổ tay phải lùi.</summary>
    private void ApplyPose(NPCWeapon weapon, Pose pose)
    {
        ApplyTwist(pose.Twist);
        if (pose.Angle < 0.01f && pose.Pull < 0.001f) return;

        Vector3 shoulder = _shoulder.position;
        Vector3 reach = Tip(weapon) - shoulder;
        if (reach.sqrMagnitude < 0.0025f) return;
        Vector3 dir = reach.normalized;

        // Hạ: xoay cả cánh tay phải quanh vai (súng là con của tay phải nên đi theo).
        if (pose.Angle > 0.01f)
            _shoulder.rotation = Quaternion.AngleAxis(pose.Angle, LowerAxis(dir)) * _shoulder.rotation;

        // Kéo lùi theo phương ngang của hướng ngắm (kéo dọc nòng đã chúc xuống sẽ đẩy súng lên trên), thu một phần về giữa ngực.
        if (pose.Pull > 0.001f)
        {
            Vector3 back = Vector3.ProjectOnPlane(dir, Vector3.up);
            Vector3 barrel = back.sqrMagnitude > 1e-4f ? back.normalized : transform.forward;
            if (_spine.Length > 0 && pose.Center > 0.001f)
            {
                Vector3 outward = Vector3.ProjectOnPlane(_hand.position - _spine[_spine.Length - 1].position, Vector3.up);
                Vector3 side = Vector3.ProjectOnPlane(outward, barrel);
                if (side.sqrMagnitude > 1e-4f) barrel = (barrel + side.normalized * pose.Center).normalized;
            }
            MoveHand(_hand.position - barrel * pose.Pull);
        }
    }

    /// <summary>Dời cổ tay phải (IK 2 xương), giữ nguyên hướng cổ tay: súng tịnh tiến, không xoay.</summary>
    private void MoveHand(Vector3 target)
    {
        Quaternion handRot = _hand.rotation;
        NPCWeaponHolder.SolveTwoBone(_shoulder, _elbow, _hand, target);
        _hand.rotation = handRot;
    }

    /// <summary>Xoay Spine/Chest/UpperChest sang phải quanh trục đứng (chia đều), đầu xoay ngược lại một phần.</summary>
    private void ApplyTwist(float twist)
    {
        if (twist < 0.01f || _spine == null || _spine.Length == 0) return;
        Vector3 up = transform.up;
        float share = twist / _spine.Length;
        foreach (Transform b in _spine) b.rotation = Quaternion.AngleAxis(share, up) * b.rotation;
        if (_neck != null) _neck.rotation = Quaternion.AngleAxis(-twist * _headCounter, up) * _neck.rotation;
    }

    /// <summary>
    /// Bước an toàn sau khi áp tư thế đã làm mượt: phần súng nào còn lấn vào thân (quá mức cho phép) thì đẩy cả khẩu súng
    /// ra theo pháp tuyến chỗ chạm.
    /// </summary>
    private void KeepOutOfBody(NPCWeapon weapon)
    {
        for (int iter = 0; iter < 4; iter++)
        {
            GunAxis(weapon, out Vector3 rear, out Vector3 front);
            Vector3 grip = ClosestOnSegment(rear, front, _hand.position);
            float depthF = DeepestContact(_animator, grip, front, _gunRadius, out Vector3 nF);
            float depthR = DeepestContact(_animator, rear, grip, _gunRadius, out Vector3 nR);
            float overF = depthF - FrontTolerance;
            float overR = depthR - Mathf.Max(0f, _rearBaseline) - RearTolerance;
            if (overF <= 0.001f && overR <= 0.001f) return;
            Vector3 push = overF >= overR ? nF * (overF + 0.005f) : nR * (overR + 0.005f);
            BodyPushes++;
            MoveHand(_hand.position + push);
        }
    }

    private void SaveAnimPose()
    {
        for (int i = 0; i < _chain.Length; i++) _animPose[i] = _chain[i].localRotation;
    }

    private void RestoreAnimPose()
    {
        for (int i = 0; i < _chain.Length; i++) _chain[i].localRotation = _animPose[i];
    }

    // ---------------- Hình học súng / thân ----------------

    private void CacheShape(NPCWeapon weapon)
    {
        if (_shapeOf == weapon) return;
        _shapeOf = weapon;
        GunShape(weapon, out _shapeRear, out _shapeFront);
    }

    /// <summary>Trục thân súng (local của súng): từ đuôi báng tới đầu nòng, đi qua tâm khối hình của súng.</summary>
    private static void GunShape(NPCWeapon weapon, out Vector3 rear, out Vector3 front)
    {
        Transform wt = weapon.transform;
        Vector3 fwd = wt.InverseTransformDirection(weapon.Muzzle.forward).normalized;
        Vector3 muzzle = wt.InverseTransformPoint(weapon.Muzzle.position);
        bool any = false;
        Bounds b = default;
        foreach (MeshFilter mf in weapon.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            Bounds mb = mf.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 p = wt.InverseTransformPoint(mf.transform.TransformPoint(c));
                if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                else b.Encapsulate(p);
            }
        }
        if (!any)
        {
            front = muzzle;
            rear = muzzle - fwd * 0.9f;
            return;
        }
        // Trục song song nòng, đi qua tâm bounds (bỏ phần tâm dọc theo nòng).
        Vector3 center = b.center - fwd * Vector3.Dot(b.center, fwd);
        float zMin = float.MaxValue, zMax = float.MinValue;
        for (int i = 0; i < 8; i++)
        {
            Vector3 c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            float z = Vector3.Dot(c, fwd);
            zMin = Mathf.Min(zMin, z);
            zMax = Mathf.Max(zMax, z);
        }
        zMax = Mathf.Max(zMax, Vector3.Dot(muzzle, fwd));
        rear = center + fwd * zMin;
        front = center + fwd * zMax;
    }

    private void GunAxis(NPCWeapon weapon, out Vector3 rear, out Vector3 front)
    {
        rear = weapon.transform.TransformPoint(_shapeRear);
        front = weapon.transform.TransformPoint(_shapeFront);
    }

    private Vector3 Tip(NPCWeapon weapon) => weapon.Muzzle.position + weapon.Muzzle.forward * _muzzleMargin;

    /// <summary>Thân súng (đuôi báng -> đầu nòng + đệm) hoặc đường vai -> đầu nòng chạm vật cản.</summary>
    private bool WallBlocked(NPCWeapon weapon)
    {
        GunAxis(weapon, out Vector3 rear, out _);
        Vector3 tip = Tip(weapon);
        Vector3 shoulder = _shoulder.position;
        return Cast(rear, (tip - rear).normalized, Vector3.Distance(rear, tip), out _)
               || Cast(shoulder, (tip - shoulder).normalized, Vector3.Distance(shoulder, tip), out _);
    }

    /// <summary>Độ lấn sâu nhất của súng vào thân NPC: phần trước tay phải (front) và phần báng sau tay phải (rear).</summary>
    private void GunBodyPenetration(NPCWeapon weapon, out float front, out float rear)
    {
        GunAxis(weapon, out Vector3 r, out Vector3 f);
        Vector3 grip = ClosestOnSegment(r, f, _hand.position);
        front = DeepestContact(_animator, grip, f, _gunRadius, out _);
        rear = DeepestContact(_animator, r, grip, _gunRadius, out _);
    }

    /// <summary>
    /// (Dùng cho test) đo độ lấn của súng đang cầm vào thân NPC ở tư thế hiện tại: phần trước tay phải / phần báng.
    /// </summary>
    public static void MeasureGunInBody(Animator anim, NPCWeapon weapon, float gunRadius, out float front, out float rear)
    {
        GunShape(weapon, out Vector3 lr, out Vector3 lf);
        Vector3 r = weapon.transform.TransformPoint(lr), f = weapon.transform.TransformPoint(lf);
        Vector3 grip = ClosestOnSegment(r, f, anim.GetBoneTransform(HumanBodyBones.RightHand).position);
        front = DeepestContact(anim, grip, f, gunRadius, out _);
        rear = DeepestContact(anim, r, grip, gunRadius, out _);
    }

    /// <summary>Đoạn [p, q] bán kính r lấn sâu nhất vào phần thân nào (m, âm = còn cách); n = hướng đẩy ra.</summary>
    private static float DeepestContact(Animator anim, Vector3 p, Vector3 q, float r, out Vector3 n)
    {
        float best = float.MinValue;
        n = Vector3.up;
        foreach (var part in s_Body)
        {
            Transform a = anim.GetBoneTransform(part.a), b = anim.GetBoneTransform(part.b);
            if (a == null || b == null) continue;
            Check(a.position, b.position, part.r, ref best, ref n);
        }
        Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
        if (head != null)
        {
            Vector3 c = head.position + head.up * 0.08f;
            Check(c - head.up * 0.05f, c + head.up * 0.04f, HeadRadius, ref best, ref n);
        }
        return best;

        void Check(Vector3 a, Vector3 b, float br, ref float bestDepth, ref Vector3 normal)
        {
            float dist = SegmentSegment(p, q, a, b, out Vector3 onGun, out Vector3 onBody);
            float depth = r + br - dist;
            if (depth <= bestDepth) return;
            bestDepth = depth;
            Vector3 d = onGun - onBody;
            // Trục súng cắt qua trục xương: đẩy theo phương ngang từ xương ra.
            if (d.sqrMagnitude < 1e-6f) d = Vector3.ProjectOnPlane(onGun - (a + b) * 0.5f, b - a);
            if (d.sqrMagnitude < 1e-6f) d = anim.transform.forward;
            normal = d.normalized;
        }
    }

    private static Vector3 ClosestOnSegment(Vector3 a, Vector3 b, Vector3 p)
    {
        Vector3 ab = b - a;
        float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
        return a + ab * t;
    }

    /// <summary>Khoảng cách ngắn nhất giữa hai đoạn thẳng [p1,q1] và [p2,q2] (Ericson, Real-Time Collision Detection).</summary>
    private static float SegmentSegment(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, out Vector3 c1, out Vector3 c2)
    {
        Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
        float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
        float s, t;
        if (a <= 1e-8f && e <= 1e-8f)
        {
            c1 = p1;
            c2 = p2;
            return Vector3.Distance(c1, c2);
        }
        if (a <= 1e-8f)
        {
            s = 0f;
            t = Mathf.Clamp01(f / e);
        }
        else
        {
            float c = Vector3.Dot(d1, r);
            if (e <= 1e-8f)
            {
                t = 0f;
                s = Mathf.Clamp01(-c / a);
            }
            else
            {
                float b = Vector3.Dot(d1, d2);
                float denom = a * e - b * b;
                s = denom > 1e-8f ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
                t = (b * s + f) / e;
                if (t < 0f)
                {
                    t = 0f;
                    s = Mathf.Clamp01(-c / a);
                }
                else if (t > 1f)
                {
                    t = 1f;
                    s = Mathf.Clamp01((b - c) / a);
                }
            }
        }
        c1 = p1 + d1 * s;
        c2 = p2 + d2 * t;
        return Vector3.Distance(c1, c2);
    }

    // ---------------- Tiện ích ----------------

    /// <summary>Frame này Animator có ghi tư thế xương (đang bật, không bị cull vì không ai nhìn thấy).</summary>
    private bool AnimatorWritesBones()
    {
        if (_animator == null || !_animator.enabled || !_animator.isActiveAndEnabled) return false;
        if (_animator.cullingMode == AnimatorCullingMode.AlwaysAnimate) return true;
        _renderers ??= GetComponentsInChildren<SkinnedMeshRenderer>();
        foreach (SkinnedMeshRenderer r in _renderers)
            if (r != null && r.isVisible) return true;
        return false;
    }

    /// <summary>Trục xoay làm nòng chúc xuống (quanh trục ngang vuông góc với nòng).</summary>
    private Vector3 LowerAxis(Vector3 dir)
    {
        Vector3 axis = Vector3.Cross(dir, Vector3.down);
        if (axis.sqrMagnitude < 1e-4f) axis = Vector3.Cross(transform.forward, Vector3.down); // nòng đã chúc thẳng
        return axis.normalized;
    }

    /// <summary>SphereCast; trả true nếu vướng vật cản (free = khoảng thông tới chỗ vướng).</summary>
    private bool Cast(Vector3 from, Vector3 dir, float len, out float free)
    {
        free = len;
        if (len < 1e-3f) return false;
        int n = Physics.SphereCastNonAlloc(from, _radius, dir, s_Hits, len, NPCHitboxes.SolidLayers, QueryTriggerInteraction.Ignore);
        bool blocked = false;
        Transform person = _holder != null ? _holder.HeldAtGunpoint : null;
        for (int i = 0; i < n; i++)
        {
            RaycastHit h = s_Hits[i];
            Collider c = h.collider;
            if (c == null || c.transform.IsChildOf(transform.root)) continue;
            if (person != null && c.transform.IsChildOf(person)) continue; // cố ý kề súng vào người này
            Rigidbody rb = c.attachedRigidbody;
            if (rb != null && !rb.isKinematic && rb.mass < 2f) continue; // vỏ đạn, đồ vật nhỏ: không cản
            float d = h.distance <= 0f && h.point == Vector3.zero ? 0f : h.distance; // bắt đầu đã chồng lấn
            if (d < free) free = d;
            blocked = true;
        }
        return blocked;
    }

    private void OnDrawGizmosSelected()
    {
        NPCWeapon w = _holder != null ? _holder.Weapon : null;
        if (_shoulder == null || w == null || w.Muzzle == null || _shapeOf != w) return;
        GunAxis(w, out Vector3 rear, out Vector3 front);
        Gizmos.color = Blocked ? Color.red : Color.green;
        Gizmos.DrawLine(rear, front);
        Gizmos.DrawWireSphere(front, _gunRadius);
        Gizmos.DrawWireSphere(rear, _gunRadius);
    }
}
