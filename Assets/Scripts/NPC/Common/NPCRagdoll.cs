using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Xác nằm xuống đất: anim chết của bộ SWAT (sDie* / complyDie*) chỉ đưa người quỵ xuống (hông còn ~0.45 m), phần đổ
/// nằm hẳn vốn giao cho ragdoll. Component này (tự gắn khi chết qua <see cref="Begin"/>) chờ anim chết chạy gần hết,
/// dựng ragdoll từ xương humanoid ngay lúc đó (11 xương như Ragdoll Wizard), tắt Animator, giữ vận tốc của xương
/// để thân đổ tiếp tự nhiên, rồi khi nằm yên thì cho ngủ (Rigidbody.Sleep, không tốn physics) nhưng VẪN là vật lý:
/// collider còn bật nên bắn trúng xác thì xác giật theo hướng đạn (<see cref="OnCorpseHit"/>), lựu đạn nổ gần thì
/// AddExplosionForce của quả lựu đạn hất xác đi. Xác bỏ va chạm với người chơi và NPC còn sống (không chặn đường).
/// Khớp được tạo từ tư thế lúc chuyển nên giới hạn khớp đặt đối xứng quanh tư thế đó.
/// </summary>
[DisallowMultipleComponent]
public class NPCRagdoll : MonoBehaviour
{
    [Tooltip("Tổng khối lượng ragdoll (kg).")]
    [SerializeField] private float _totalMass = 75f;
    [Tooltip("Chuyển sang ragdoll khi anim chết chạy tới normalizedTime này.")]
    [SerializeField, Range(0.3f, 1f)] private float _switchAt = 0.9f;
    [Tooltip("Chậm nhất (giây sau khi chết) thì chuyển ragdoll, kể cả khi anim chưa xong / Animator không chạy.")]
    [SerializeField] private float _maxAnimTime = 3.5f;
    [Tooltip("Ragdoll nằm yên (mọi xương chậm hơn ngưỡng) trong ngần này giây thì cho ngủ.")]
    [SerializeField] private float _restTime = 0.6f;
    [Tooltip("Cho ngủ chậm nhất sau ngần này giây chuyển động (lúc đổ hoặc sau mỗi lần bị bắn / nổ).")]
    [SerializeField] private float _maxRagdollTime = 6f;
    [Tooltip("Vận tốc (m/s) một viên đạn bắn trúng xác cộng vào xương trúng đạn (theo hướng đạn trên mặt sàn, hất lên nhẹ).")]
    [SerializeField] private float _corpseBulletPush = 2f;
    [Tooltip("Vận tốc (m/s) đẩy thân trên theo hướng đang nghiêng lúc chuyển ragdoll, để xác ngã hẳn thay vì quỳ gập.")]
    [SerializeField] private float _topplePush = 1.6f;

    [Tooltip("Vận tốc (m/s) đạn đẩy xác theo hướng bay của đạn (xương gần điểm trúng nhận đủ, xương khác nhận ít hơn).")]
    [SerializeField] private float _bulletPush = 1.4f;
    [Tooltip("Vận tốc (m/s) vụ nổ đẩy xác ở sát tâm nổ (giảm dần tới hết ở rìa 6 m), hất lên một chút.")]
    [SerializeField] private float _explosionPush = 6f;
    [SerializeField] private float _explosionRange = 6f;

    private const float MinAnimTime = 0.35f; // trigger Die* đã được Animator nhận + bắt đầu transition
    private const float RestSpeed = 0.08f;
    private const float MaxInheritSpeed = 4f;

    /// <summary>Settled = nằm yên, các xương đang ngủ (vẫn là vật lý, bị bắn / nổ thì quay lại Ragdoll).</summary>
    public enum Phase { None, Animating, Ragdoll, Settled }
    public Phase State { get; private set; }
    public bool IsRagdoll => State == Phase.Ragdoll || State == Phase.Settled;
    public bool IsSettled => State == Phase.Settled;
    /// <summary>Số lần xác (đã ragdoll) bị bắn trúng và nhận xung lực.</summary>
    public int CorpseHits { get; private set; }

    private Animator _animator;
    private float _deathTime, _ragdollTime, _restSince = -1f;
    private readonly List<Rigidbody> _bodies = new();
    private readonly List<Collider> _colliders = new();
    private readonly Dictionary<Transform, Vector3> _prevPos = new();
    private Transform[] _tracked = System.Array.Empty<Transform>();

    /// <summary>Gọi khi NPC chết (DieAction.Kill / Hostage): chờ anim chết rồi chuyển ragdoll. Gọi lại không có tác dụng.</summary>
    public static NPCRagdoll Begin(GameObject npc)
    {
        if (npc == null) return null;
        if (!npc.TryGetComponent(out NPCRagdoll r)) r = npc.AddComponent<NPCRagdoll>();
        r.StartDeath();
        return r;
    }

    private void StartDeath()
    {
        if (State != Phase.None) return;
        _animator = GetComponentInChildren<Animator>();
        if (_animator == null || !_animator.isHuman || _animator.GetBoneTransform(HumanBodyBones.Hips) == null)
        {
            Debug.LogWarning($"[NPCRagdoll] {name}: không có Animator humanoid, bỏ qua ragdoll.", this);
            return;
        }
        // Ngoài camera vẫn phải chạy anim chết (Culling = Cull Completely sẽ đứng hình ở tư thế đứng).
        _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        _deathTime = Time.time;
        _tracked = new[]
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Head,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm,
        }.Select(b => _animator.GetBoneTransform(b)).Where(t => t != null).ToArray();
        // Phát sát thương gây chết (đạn / nổ): ragdoll nhận xung lực từ đó khi được dựng.
        if (TryGetComponent(out NPCAgentBase agent) && agent.LastDamage.HasFrom && agent.LastDamage.Type != DamageType.Flash)
        {
            _hit = agent.LastDamage;
            _hasHit = true;
        }
        State = Phase.Animating;
    }

    private DamageInfo _hit;
    private bool _hasHit;
    /// <summary>Vận tốc lớn nhất (m/s) xung lực sát thương đã cộng vào các xương lúc dựng ragdoll (0 = không có).</summary>
    public float AppliedPush { get; private set; }

    /// <summary>Đạn / vụ nổ gây chết đẩy xác: đạn theo hướng bay, nổ theo hướng từ tâm nổ ra và hất lên.</summary>
    private void ApplyHitPush(Transform hips)
    {
        if (!_hasHit) return;
        Vector3 center = hips.position;
        Vector3 away = center - _hit.From;
        float dist = away.magnitude;
        Vector3 dir = dist > 0.01f ? away / dist : -transform.forward;
        float speed;
        if (_hit.Type == DamageType.Explosion)
        {
            speed = _explosionPush * Mathf.Clamp01(1f - dist / Mathf.Max(0.1f, _explosionRange));
            dir = (Vector3.ProjectOnPlane(dir, Vector3.up).normalized + Vector3.up * 0.5f).normalized;
        }
        else
        {
            speed = _bulletPush;
            dir = Vector3.ProjectOnPlane(dir, Vector3.up).sqrMagnitude > 1e-4f ? Vector3.ProjectOnPlane(dir, Vector3.up).normalized : dir;
        }
        if (speed <= 0f) return;
        Vector3 point = _hit.HasPoint ? _hit.Point : center;
        foreach (Rigidbody rb in _bodies)
        {
            if (rb == null) continue;
            // Bom: cả thân. Đạn: xương càng gần điểm trúng càng nhận nhiều (1 m trở ra còn 30%).
            float k = _hit.Type == DamageType.Explosion ? 1f : Mathf.Lerp(1f, 0.3f, Mathf.Clamp01(Vector3.Distance(rb.position, point)));
            Vector3 dv = dir * (speed * k);
            rb.linearVelocity += dv;
            AppliedPush = Mathf.Max(AppliedPush, dv.magnitude);
        }
    }

    // Sau Animator: xương đã ở tư thế frame này -> đo vận tốc, quyết định chuyển ragdoll.
    private void LateUpdate()
    {
        if (State != Phase.Animating) return;
        float elapsed = Time.time - _deathTime;
        bool animDone = false;
        if (_animator != null && _animator.isActiveAndEnabled && elapsed >= MinAnimTime && !_animator.IsInTransition(0))
            animDone = _animator.GetCurrentAnimatorStateInfo(0).normalizedTime >= _switchAt;

        if (animDone || elapsed >= _maxAnimTime || _animator == null) Activate();
        else foreach (Transform t in _tracked) _prevPos[t] = t.position;
    }

    private void FixedUpdate()
    {
        if (State == Phase.Settled)
        {
            // Bị vật khác đánh thức (lựu đạn AddExplosionForce, vật rơi trúng...): theo dõi lại tới khi nằm yên.
            foreach (Rigidbody rb in _bodies)
                if (rb != null && !rb.IsSleeping()) { WakeUp(); break; }
            return;
        }
        if (State != Phase.Ragdoll) return;
        float maxSpeed = 0f;
        foreach (Rigidbody rb in _bodies)
            if (rb != null) maxSpeed = Mathf.Max(maxSpeed, rb.linearVelocity.magnitude);

        if (maxSpeed < RestSpeed) { if (_restSince < 0f) _restSince = Time.time; }
        else _restSince = -1f;

        if ((_restSince >= 0f && Time.time - _restSince >= _restTime) || Time.time - _ragdollTime >= _maxRagdollTime) Settle();
    }

    private void WakeUp()
    {
        if (State != Phase.Settled) return;
        State = Phase.Ragdoll;
        _ragdollTime = Time.time;
        _restSince = -1f;
    }

    /// <summary>
    /// Xác (đã ragdoll) bị trúng đòn: NPCAgentBase.ApplyDamage chuyển sang đây khi NPC đã chết. Đạn đẩy xương gần điểm
    /// trúng nhất theo hướng bay (có mô-men nên xác giật / lật). Nổ: lựu đạn đã tự AddExplosionForce lên Rigidbody,
    /// ở đây chỉ đánh thức để theo dõi lại. Chưa ragdoll (đang phát anim chết, collider tắt): bỏ qua.
    /// </summary>
    public void OnCorpseHit(DamageInfo info)
    {
        if (!IsRagdoll || _bodies.Count == 0) return;
        if (info.Type == DamageType.Explosion) { WakeUp(); return; }
        if (info.Type != DamageType.Bullet || _corpseBulletPush <= 0f) return;

        Transform hipsT = _animator.GetBoneTransform(HumanBodyBones.Hips);
        Vector3 point = info.HasPoint ? info.Point : hipsT.position;
        Rigidbody nearest = null;
        float best = float.MaxValue;
        foreach (Rigidbody rb in _bodies)
        {
            if (rb == null) continue;
            float d = (rb.worldCenterOfMass - point).sqrMagnitude;
            if (d < best) { best = d; nearest = rb; }
        }
        if (nearest == null) return;
        // Xác nằm trên sàn: đạn bắn chếch xuống chỉ ép vào sàn (không thấy gì) -> lấy hướng đạn trên mặt sàn, hất lên nhẹ.
        Vector3 dir = info.HasFrom ? Vector3.ProjectOnPlane(point - info.From, Vector3.up) : Vector3.zero;
        if (dir.sqrMagnitude < 1e-4f) dir = -transform.forward; // bắn thẳng từ trên xuống
        dir = (dir.normalized + Vector3.up * 0.35f).normalized;
        WakeUp();
        // Xương trúng đạn nhận đủ (đặt tại điểm trúng: có mô-men, xác lật / xoay), xương khác giảm dần theo khoảng cách
        // (0.8 m trở ra còn 25%): đẩy riêng một xương thì lực bị cả thân 75 kg chia mất, chỉ nhúc nhích vài mm.
        foreach (Rigidbody rb in _bodies)
        {
            if (rb == null) continue;
            rb.WakeUp();
            if (rb == nearest) { rb.AddForceAtPosition(dir * _corpseBulletPush, point, ForceMode.VelocityChange); continue; }
            float k = Mathf.Lerp(0.8f, 0.25f, Mathf.Clamp01(Vector3.Distance(rb.worldCenterOfMass, point) / 0.8f));
            rb.linearVelocity += dir * (_corpseBulletPush * k);
        }
        CorpseHits++;
    }

    private void Activate()
    {
        if (State != Phase.Animating) return;
        State = Phase.Ragdoll;
        _ragdollTime = Time.time;

        // Không còn gì được phép đặt xương / dời gốc nữa.
        if (TryGetComponent(out NPCLocomotion loco)) loco.enabled = false;
        if (TryGetComponent(out NavMeshAgent agent)) agent.enabled = false;
        foreach (NPCWeaponHolder h in GetComponentsInChildren<NPCWeaponHolder>()) h.enabled = false;

        Build();
        _animator.enabled = false;
        IgnoreLooseProps();
        IgnoreActors();

        float dt = Mathf.Max(Time.deltaTime, 0.005f);
        foreach (Rigidbody rb in _bodies)
        {
            if (!_prevPos.TryGetValue(rb.transform, out Vector3 prev)) continue;
            rb.linearVelocity = Vector3.ClampMagnitude((rb.position - prev) / dt, MaxInheritSpeed);
        }

        // Cuối anim chết thân gần như đứng yên ở tư thế quỵ: chỉ thả lỏng thì sụp thành quỳ gập người. Đẩy nhẹ phần thân
        // trên theo hướng đang nghiêng để xác ngã hẳn ra (sấp / ngửa / nghiêng) như bị đổ gục.
        Transform hips = _animator.GetBoneTransform(HumanBodyBones.Hips);
        Transform top = _animator.GetBoneTransform(HumanBodyBones.Head) ?? _animator.GetBoneTransform(HumanBodyBones.Spine);
        if (hips != null && top != null && _topplePush > 0f)
        {
            Vector3 lean = Vector3.ProjectOnPlane(top.position - hips.position, Vector3.up);
            Vector3 dir = lean.sqrMagnitude > 0.0025f ? lean.normalized : transform.forward;
            foreach (Rigidbody rb in _bodies)
            {
                float k = rb.transform == hips ? 0.4f : IsUpperBody(rb.transform) ? 1f : 0f;
                if (k > 0f) rb.linearVelocity += dir * (_topplePush * k);
            }
        }
        if (hips != null) ApplyHitPush(hips);
    }

    /// <summary>
    /// Ragdoll chỉ va với môi trường tĩnh: bỏ va chạm với vật động gần đó (súng vừa rơi, vỏ đạn, lựu đạn...), nếu không
    /// xác có thể tựa vào khẩu súng đứng chống mà quỳ mãi.
    /// </summary>
    private void IgnoreLooseProps()
    {
        Transform hips = _animator.GetBoneTransform(HumanBodyBones.Hips);
        foreach (Collider other in Physics.OverlapSphere(hips.position, 2.5f, ~0, QueryTriggerInteraction.Ignore))
        {
            Rigidbody rb = other.attachedRigidbody;
            if (rb == null || rb.isKinematic || _bodies.Contains(rb)) continue;
            foreach (Collider mine in _colliders) Physics.IgnoreCollision(mine, other, true);
        }
    }

    private bool IsUpperBody(Transform t)
    {
        Transform spine = _animator.GetBoneTransform(HumanBodyBones.Spine);
        return spine != null && (t == spine || t.IsChildOf(spine));
    }

    /// <summary>Nằm yên: cho mọi xương ngủ (PhysX không mô phỏng vật ngủ), vẫn dynamic + collider bật để bắn / nổ được.</summary>
    private void Settle()
    {
        State = Phase.Settled;
        foreach (Rigidbody rb in _bodies)
        {
            if (rb == null) continue;
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.Sleep();
        }
    }

    /// <summary>
    /// Xác không chặn / không bị đẩy bởi người chơi (thân, tay VR) và NPC còn sống (đồng đội, nghi phạm, con tin đi
    /// qua): bỏ va chạm giữa collider xác và collider của họ. Xác vẫn va với sàn, tường, đồ vật và xác khác.
    /// </summary>
    private void IgnoreActors()
    {
        var roots = new HashSet<Transform>();
        if (SwatPlayerHealth.Instance != null) roots.Add(SwatPlayerHealth.Instance.transform.root);
        if (Camera.main != null) roots.Add(Camera.main.transform.root); // XR Origin
        foreach (NPC n in NPC.Active) if (n != null && !n.IsDead) roots.Add(n.transform);
        foreach (Hostage h in Hostage.Active) if (h != null && !h.IsDead) roots.Add(h.transform);
        roots.Remove(transform);

        foreach (Transform root in roots)
        foreach (Collider other in root.GetComponentsInChildren<Collider>(true))
        {
            if (other == null || other.isTrigger || _colliders.Contains(other)) continue;
            foreach (Collider mine in _colliders) Physics.IgnoreCollision(mine, other, true);
        }
    }

    // ---------- Dựng ragdoll (theo Ragdoll Wizard của Unity) ----------

    private void Build()
    {
        Transform B(HumanBodyBones b) => _animator.GetBoneTransform(b);
        Transform hips = B(HumanBodyBones.Hips);
        Transform spine = B(HumanBodyBones.Spine) ?? B(HumanBodyBones.Chest);
        Transform head = B(HumanBodyBones.Head);
        Transform neck = B(HumanBodyBones.Neck) ?? head;
        Transform lUL = B(HumanBodyBones.LeftUpperLeg), lLL = B(HumanBodyBones.LeftLowerLeg), lF = B(HumanBodyBones.LeftFoot);
        Transform rUL = B(HumanBodyBones.RightUpperLeg), rLL = B(HumanBodyBones.RightLowerLeg), rF = B(HumanBodyBones.RightFoot);
        Transform lUA = B(HumanBodyBones.LeftUpperArm), lLA = B(HumanBodyBones.LeftLowerArm), lH = B(HumanBodyBones.LeftHand);
        Transform rUA = B(HumanBodyBones.RightUpperArm), rLA = B(HumanBodyBones.RightLowerArm), rH = B(HumanBodyBones.RightHand);

        // Khối lượng tương đối như Ragdoll Wizard (tổng 16 phần).
        float unit = _totalMass / 16f;
        Vector3 right = transform.right;

        Rigidbody pelvisRb = AddBody(hips, 2.5f * unit);
        AddBox(hips, new[] { hips.position, lUL.position, rUL.position, spine != null ? spine.position : hips.position + transform.up * 0.2f }, 0.22f);

        Rigidbody spineRb = pelvisRb;
        if (spine != null)
        {
            spineRb = AddBody(spine, 2.5f * unit);
            var pts = new List<Vector3> { spine.position, neck.position };
            if (lUA != null) pts.Add(lUA.position);
            if (rUA != null) pts.Add(rUA.position);
            AddBox(spine, pts.ToArray(), 0.22f);
            AddJoint(spine, pelvisRb, Dir(spine, neck), right, 25f, 20f, 15f);
        }

        if (head != null)
        {
            Rigidbody headRb = AddBody(head, unit);
            SphereCollider sc = head.gameObject.AddComponent<SphereCollider>();
            float s = Scale(head);
            sc.radius = 0.11f / s;
            Transform below = head != neck ? neck : spine != null ? spine : hips;
            Vector3 up = Dir(below, head);
            sc.center = head.InverseTransformDirection(up) * (0.08f / s);
            _colliders.Add(sc);
            AddJoint(head, spineRb, up, right, 35f, 30f, 30f);
        }

        Limb(lUL, lLL, pelvisRb, 0.085f, 1f, 1.5f * unit, false, right);
        Limb(rUL, rLL, pelvisRb, 0.085f, 1f, 1.5f * unit, false, right);
        Limb(lLL, lF, lUL != null ? lUL.GetComponent<Rigidbody>() : pelvisRb, 0.06f, 1.12f, 1.5f * unit, true, right);
        Limb(rLL, rF, rUL != null ? rUL.GetComponent<Rigidbody>() : pelvisRb, 0.06f, 1.12f, 1.5f * unit, true, right);
        Limb(lUA, lLA, spineRb, 0.05f, 1f, unit, false, right);
        Limb(rUA, rLA, spineRb, 0.05f, 1f, unit, false, right);
        Limb(lLA, lH, lUA != null ? lUA.GetComponent<Rigidbody>() : spineRb, 0.045f, 1.35f, unit, true, right);
        Limb(rLA, rH, rUA != null ? rUA.GetComponent<Rigidbody>() : spineRb, 0.045f, 1.35f, unit, true, right);

        // Các phần không nối khớp trực tiếp vẫn va nhau (tay đè lên thân...), phần nối khớp thì không (CharacterJoint).
    }

    private void Limb(Transform bone, Transform end, Rigidbody parent, float radius, float lengthScale, float mass, bool hinge, Vector3 right)
    {
        if (bone == null || end == null || parent == null) return;
        AddBody(bone, mass);
        Vector3 local = bone.InverseTransformPoint(end.position) * lengthScale;
        int axis = LargestAxis(local);
        float s = Scale(bone);
        CapsuleCollider cc = bone.gameObject.AddComponent<CapsuleCollider>();
        cc.direction = axis;
        cc.radius = radius / s;
        cc.height = local.magnitude + cc.radius; // nắp tròn hai đầu nằm trong đoạn xương
        cc.center = local * 0.5f;
        _colliders.Add(cc);

        Vector3 dir = (end.position - bone.position).normalized;
        if (hinge) AddJoint(bone, parent, right, dir, 70f, 70f, 8f);  // gối / khuỷu: gập quanh trục ngang
        else AddJoint(bone, parent, dir, right, 25f, 55f, 40f);        // hông / vai: khớp cầu
    }

    private Rigidbody AddBody(Transform bone, float mass)
    {
        Rigidbody rb = bone.gameObject.AddComponent<Rigidbody>();
        rb.mass = mass;
        rb.linearDamping = 0.1f;
        rb.angularDamping = 0.8f;
        rb.interpolation = RigidbodyInterpolation.Interpolate; // VR: không giật
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        rb.solverIterations = 12;
        rb.solverVelocityIterations = 4;
        rb.maxDepenetrationVelocity = 1.5f; // tư thế quỵ có thể chạm sàn: đẩy ra nhẹ, không văng
        rb.sleepThreshold = 0.02f; // xác nằm lâu: ngủ dễ hơn mặc định (0.005), không rung lắc nhẹ mãi
        _bodies.Add(rb);
        return rb;
    }

    private void AddBox(Transform bone, Vector3[] worldPoints, float minWorld)
    {
        float s = Scale(bone);
        var b = new Bounds(bone.InverseTransformPoint(worldPoints[0]), Vector3.zero);
        foreach (Vector3 p in worldPoints) b.Encapsulate(bone.InverseTransformPoint(p));
        Vector3 size = b.size;
        float min = minWorld / s, pad = 0.04f / s;
        for (int i = 0; i < 3; i++) size[i] = Mathf.Max(size[i] + pad, min);
        BoxCollider box = bone.gameObject.AddComponent<BoxCollider>();
        box.center = b.center;
        box.size = size;
        _colliders.Add(box);
    }

    private static void AddJoint(Transform bone, Rigidbody parent, Vector3 twistWorld, Vector3 swingWorld, float twist, float swing1, float swing2)
    {
        CharacterJoint j = bone.gameObject.AddComponent<CharacterJoint>();
        j.connectedBody = parent;
        j.axis = bone.InverseTransformDirection(twistWorld).normalized;
        Vector3 swing = Vector3.ProjectOnPlane(swingWorld, twistWorld);
        if (swing.sqrMagnitude < 1e-4f) swing = Vector3.Cross(twistWorld, Vector3.up);
        if (swing.sqrMagnitude < 1e-4f) swing = Vector3.Cross(twistWorld, Vector3.forward);
        j.swingAxis = bone.InverseTransformDirection(swing).normalized;
        j.lowTwistLimit = new SoftJointLimit { limit = -twist };
        j.highTwistLimit = new SoftJointLimit { limit = twist };
        j.swing1Limit = new SoftJointLimit { limit = swing1 };
        j.swing2Limit = new SoftJointLimit { limit = swing2 };
        j.enableProjection = true; // không giãn khớp khi va mạnh
        j.enablePreprocessing = false;
    }

    private Vector3 Dir(Transform from, Transform to)
    {
        Vector3 d = to.position - from.position;
        return d.sqrMagnitude > 1e-6f ? d.normalized : transform.up;
    }

    private static int LargestAxis(Vector3 v)
    {
        Vector3 a = new(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
        return a.x >= a.y && a.x >= a.z ? 0 : a.y >= a.z ? 1 : 2;
    }

    private static float Scale(Transform t) => Mathf.Max(1e-4f, Mathf.Abs(t.lossyScale.x));
}
