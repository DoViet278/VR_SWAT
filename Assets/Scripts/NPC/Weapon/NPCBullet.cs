using System.Collections.Generic;
using UnityEngine;

/// <summary>Sát thương / người bắn mà một viên đạn NPC mang theo.</summary>
public struct BulletPayload
{
    /// <summary>Sát thương gốc của vũ khí (chưa nhân vùng trúng / giáp). 0 = đạn chỉ có hiệu ứng.</summary>
    public float Damage;
    /// <summary>Độ chính xác 0..1 của người bắn (chọn chỗ nhắm: đầu / thân / tay chân).</summary>
    public float Accuracy;
    /// <summary>Người bắn (nguồn sát thương, bỏ qua collider của chính người này).</summary>
    public GameObject Shooter;
    /// <summary>Gọi khi đạn trúng một người (NPC / con tin / người chơi), tham số là object bị trúng.</summary>
    public System.Action<GameObject> OnHitPerson;
}

/// <summary>
/// Đạn thật của súng NPC (Enemy, Teammate): một viên đạn bay theo đạn đạo, không phải raycast tức thời.
///
/// Vật lý: vận tốc đầu nòng (mặc định 880 m/s, đạn 5.56 mm), trọng lực, lực cản không khí tỉ lệ v² (mất ~25% vận tốc
/// sau 200 m). Mỗi frame đạn đi một đoạn, raycast đúng đoạn đó (không xuyên qua tường dù bay nhanh). Đạn có thể bị vật
/// cản (tường, cửa, đồ đạc, người khác) chặn trên đường bay: trúng gì thì gây sát thương / để lại vết trên thứ đó.
///
/// Trúng người: NPC còn sống có capsule gốc và hitbox theo xương (NPCHitboxes). Chạm hitbox là trúng ngay chỗ đó; chạm
/// capsule gốc trước thì đạn dò tiếp theo xương humanoid (đầu, thân, tay,
/// chân xấp xỉ bằng capsule). Đi qua khe giữa các xương (sát mép capsule) thì đạn bay tiếp, trúng xương thì điểm trúng
/// là bề mặt xương đó: vùng trúng (đầu / thân / tay chân) theo điểm trúng thật. Người chơi VR: thân ảo (capsule từ đầu
/// xuống ~1.35 m) cộng mọi collider thuộc rig của người chơi.
/// Trúng vật: lỗ đạn (BulletDecalManager nếu scene có, không thì prefab Hit Effect của súng), đẩy Rigidbody theo động
/// lượng viên đạn, IDamageable / SendMessage("TakeDamage") cho đồ vật có máu.
/// </summary>
public class NPCBullet : MonoBehaviour
{
    public const float DefaultSpeed = 880f;
    public const float DefaultMass = 0.004f;      // kg
    public const float DefaultDrag = 0.0014f;     // 1/m: dv/dx = -k·v
    private const float MaxLifeTime = 2f;
    private const float MaxDistance = 400f;
    private const float TracerLength = 3f;
    public const float PlayerBodyHeight = 1.35f;
    public const float PlayerBodyRadius = 0.2f;

    private static readonly Stack<NPCBullet> s_Pool = new();
    private static readonly RaycastHit[] s_Hits = new RaycastHit[24];
    private static readonly List<RaycastHit> s_Sorted = new(24);
    private static Transform s_Root;
    private static BulletDecalManager s_DecalManager;
    private static bool s_DecalManagerSearched;

    private Vector3 _pos;
    private Vector3 _vel;
    private float _speed0;
    private float _mass;
    private float _drag;
    private float _life;
    private float _travelled;
    private float _fadeOut;
    private Vector3 _origin;
    private Transform _ignoreRoot;
    private BulletPayload _payload;
    private GameObject _impactPrefab;
    private float _impactLife;
    private float _maxDistance;
    private int _mask;
    private LineRenderer _line;
    private bool _hasTracer;

    /// <summary>Số viên đang bay (test / debug).</summary>
    public static int ActiveCount { get; private set; }

    /// <summary>Viên vừa trúng gần nhất (test / debug): điểm trúng và collider.</summary>
    public static Vector3 LastHitPoint { get; private set; }
    public static Collider LastHitCollider { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        s_Pool.Clear();
        s_Root = null;
        s_DecalManager = null;
        s_DecalManagerSearched = false;
        ActiveCount = 0;
        LastHitCollider = null;
    }

    /// <summary>
    /// Bắn 1 viên từ origin theo hướng dir. ignoreRoot: gốc người bắn (đạn bỏ qua collider của nó).
    /// impactPrefab: lỗ đạn dự phòng khi scene không có BulletDecalManager.
    /// </summary>
    public static NPCBullet Fire(Vector3 origin, Vector3 dir, float speed, float mass, float drag, int mask,
        Transform ignoreRoot, in BulletPayload payload, GameObject impactPrefab = null, float impactLife = 20f, float maxDistance = MaxDistance)
    {
        NPCBullet b = s_Pool.Count > 0 ? s_Pool.Pop() : null;
        if (b == null)
        {
            if (s_Root == null)
            {
                s_Root = new GameObject("NPCBullets").transform;
            }
            b = new GameObject("NPCBullet").AddComponent<NPCBullet>();
            b.transform.SetParent(s_Root, false);
        }
        b.gameObject.SetActive(true);
        b._pos = b._origin = origin;
        b._vel = dir.normalized * Mathf.Max(1f, speed);
        b._speed0 = b._vel.magnitude;
        b._mass = mass;
        b._drag = Mathf.Max(0f, drag);
        b._life = 0f;
        b._travelled = 0f;
        b._fadeOut = -1f;
        b._mask = mask;
        b._ignoreRoot = ignoreRoot;
        b._payload = payload;
        b._impactPrefab = impactPrefab;
        b._impactLife = impactLife;
        b._maxDistance = maxDistance > 0f ? maxDistance : MaxDistance;
        b.SetupTracer();
        ActiveCount++;
        return b;
    }

    /// <summary>
    /// Hướng bắn từ origin tới aimPoint, đã bù độ rơi do trọng lực (ngắm cao hơn một chút theo thời gian bay).
    /// </summary>
    public static Vector3 BallisticDirection(Vector3 origin, Vector3 aimPoint, float speed)
    {
        Vector3 to = aimPoint - origin;
        float dist = to.magnitude;
        if (dist < 0.001f) return Vector3.forward;
        float t = dist / Mathf.Max(1f, speed);
        Vector3 drop = -Physics.gravity * (0.5f * t * t);
        return (to + drop).normalized;
    }

    /// <summary>
    /// Chỗ nhắm trên mục tiêu theo vùng: đầu / giữa ngực / tay chân (xương humanoid). Người chơi VR: theo đầu camera.
    /// Không có xương: tâm collider.
    /// </summary>
    public static Vector3 AimPointOn(GameObject target, HitZone zone)
    {
        if (target == null) return Vector3.zero;
        Vector3 jitter = Random.insideUnitSphere * 0.03f;
        SwatPlayerHealth player = SwatPlayerHealth.Of(target);
        Transform head = player != null ? PlayerRig.Head : null;
        if (head != null)
        {
            Vector3 h = head.position;
            return zone switch
            {
                HitZone.Head => h - Vector3.up * 0.06f,
                HitZone.Limb => h - Vector3.up * Random.Range(0.9f, 1.25f) + Random.insideUnitSphere * 0.15f,
                _ => h - Vector3.up * Random.Range(0.35f, 0.6f) + jitter,
            };
        }
        Animator anim = target.GetComponentInChildren<Animator>();
        if (anim != null && anim.isHuman)
        {
            Transform bone = zone switch
            {
                HitZone.Head => anim.GetBoneTransform(HumanBodyBones.Head),
                HitZone.Limb => anim.GetBoneTransform(Random.value < 0.5f
                    ? (Random.value < 0.5f ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm)
                    : (Random.value < 0.5f ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg)),
                _ => anim.GetBoneTransform(HumanBodyBones.Chest) ?? anim.GetBoneTransform(HumanBodyBones.Spine),
            };
            if (bone != null)
            {
                Vector3 p = bone.position;
                if (zone == HitZone.Head) p += Vector3.up * 0.06f;
                else if (zone == HitZone.Limb)
                {
                    Transform child = bone.childCount > 0 ? bone.GetChild(0) : null;
                    if (child != null) p = Vector3.Lerp(bone.position, child.position, Random.Range(0.25f, 0.7f));
                }
                return p + jitter;
            }
        }
        return NPCConditionUtils.CenterOf(target) + jitter;
    }

    private void SetupTracer()
    {
        NPCBulletFX fx = NPCBulletFX.Instance;
        _hasTracer = fx != null && fx.TracerMaterial != null && Random.value < fx.TracerChance;
        if (!_hasTracer)
        {
            if (_line != null) _line.enabled = false;
            return;
        }
        if (_line == null)
        {
            _line = gameObject.AddComponent<LineRenderer>();
            _line.positionCount = 2;
            _line.useWorldSpace = true;
            _line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _line.receiveShadows = false;
            _line.numCapVertices = 0;
            _line.widthCurve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(1f, 1f));
        }
        _line.sharedMaterial = fx.TracerMaterial;
        _line.widthMultiplier = 0.012f;
        _line.startColor = new Color(1f, 0.85f, 0.55f, 0f);
        _line.endColor = new Color(1f, 0.9f, 0.6f, 0.8f);
        _line.enabled = true;
        _line.SetPosition(0, _pos);
        _line.SetPosition(1, _pos);
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        if (_fadeOut >= 0f)
        {
            // Đã trúng: giữ vệt tới điểm trúng thêm một chút cho mắt kịp thấy rồi thu hồi.
            _fadeOut -= dt;
            if (_fadeOut < 0f) Despawn();
            return;
        }
        if (dt <= 0f) return;

        _life += dt;
        // Semi-implicit Euler: trọng lực + lực cản ∝ v² (dv/dt = -k·|v|·v).
        float speed = _vel.magnitude;
        _vel += Physics.gravity * dt;
        _vel -= _vel * Mathf.Min(1f, _drag * speed * dt);
        Vector3 step = _vel * dt;
        float len = step.magnitude;

        if (len > 0f && Trace(_pos, step / len, len, out Vector3 end))
        {
            UpdateTracer(end);
            _fadeOut = _hasTracer ? 0.03f : 0f;
            if (!_hasTracer) Despawn();
            return;
        }
        _pos += step;
        _travelled += len;
        UpdateTracer(_pos);
        if (_life > MaxLifeTime || _travelled > _maxDistance) Despawn();
    }

    private void UpdateTracer(Vector3 head)
    {
        if (!_hasTracer || _line == null) return;
        Vector3 back = _vel.sqrMagnitude > 0.01f ? -_vel.normalized : Vector3.zero;
        float tail = Mathf.Min(TracerLength, Vector3.Distance(head, _origin));
        _line.SetPosition(0, head + back * tail);
        _line.SetPosition(1, head);
    }

    private void Despawn()
    {
        if (!gameObject.activeSelf) return;
        ActiveCount = Mathf.Max(0, ActiveCount - 1);
        _payload = default;
        _ignoreRoot = null;
        if (_line != null) _line.enabled = false;
        gameObject.SetActive(false);
        s_Pool.Push(this);
    }

    // ---------- Va chạm ----------

    /// <summary>Raycast đoạn [from, from + dir·len]. Trúng gì thì xử lý và trả true (end = điểm trúng).</summary>
    private bool Trace(Vector3 from, Vector3 dir, float len, out Vector3 end)
    {
        end = from + dir * len;
        int count = Physics.RaycastNonAlloc(from, dir, s_Hits, len, _mask, QueryTriggerInteraction.Ignore);
        s_Sorted.Clear();
        for (int i = 0; i < count; i++) s_Sorted.Add(s_Hits[i]);
        s_Sorted.Sort((a, b) => a.distance.CompareTo(b.distance));

        // Thân ảo của người chơi VR (rig thường không có collider ở thân).
        SwatPlayerHealth player = SwatPlayerHealth.Instance;
        float playerDist = float.MaxValue;
        Vector3 playerPoint = default;
        Transform head = PlayerRig.Head;
        bool shooterIsPlayer = player != null && _ignoreRoot != null && _ignoreRoot.root == player.transform.root;
        if (player != null && !player.IsDead && head != null && !shooterIsPlayer)
        {
            Vector3 top = head.position - Vector3.up * 0.02f;
            Vector3 bottom = top - Vector3.up * PlayerBodyHeight;
            if (RayCapsule(from, dir, len, top, bottom, PlayerBodyRadius, out float d))
            {
                playerDist = d;
                playerPoint = from + dir * d;
            }
        }

        foreach (RaycastHit h in s_Sorted)
        {
            if (h.distance > playerDist) break;
            Collider col = h.collider;
            if (col == null) continue;
            if (_ignoreRoot != null && col.transform.IsChildOf(_ignoreRoot)) continue;

            // Collider thuộc rig người chơi (tay cầm, CharacterController...): trúng người chơi.
            SwatPlayerHealth hitPlayer = SwatPlayerHealth.Of(col.gameObject);
            if (hitPlayer != null)
            {
                if (shooterIsPlayer) continue;
                HitPlayer(hitPlayer, h.point, dir);
                end = h.point;
                return true;
            }

            NPCAgentBase agent = col.GetComponentInParent<NPCAgentBase>();
            if (agent != null)
            {
                Vector3 point = h.point;
                Transform bone = NPCHitboxes.BoneOf(col); // trúng thẳng hitbox (tay chân thò ra ngoài capsule): đúng điểm rồi
                // Capsule của NPC còn sống: dò theo xương, đi qua khe thì bay tiếp.
                if (!agent.IsDead && col is CapsuleCollider && col.transform == agent.transform)
                {
                    float remain = len - h.distance + 0.8f;
                    if (!BodyHit(agent, h.point - dir * 0.05f, dir, remain + 0.05f, out point, out bone)) continue;
                }
                HitAgent(agent, point, dir, bone);
                end = point;
                return true;
            }

            HitSurface(h, dir);
            end = h.point;
            return true;
        }

        if (playerDist < float.MaxValue)
        {
            HitPlayer(player, playerPoint, dir);
            end = playerPoint;
            return true;
        }
        return false;
    }

    private float Speed => _vel.magnitude;

    private void HitPlayer(SwatPlayerHealth player, Vector3 point, Vector3 dir)
    {
        LastHitPoint = point;
        LastHitCollider = null;
        if (_payload.Damage > 0f)
        {
            Transform head = PlayerRig.Head;
            HitZone zone = HitZone.Torso;
            if (head != null)
            {
                float below = head.position.y - point.y;
                zone = below < 0.2f ? HitZone.Head : below > 0.85f ? HitZone.Limb : HitZone.Torso;
            }
            DamageInfo info = DamageInfo.Bullet(EnergyScaled(_payload.Damage), _origin, _payload.Shooter).WithPoint(point).WithZone(zone);
            player.ApplyDamage(info);
        }
        _payload.OnHitPerson?.Invoke(player.gameObject);
    }

    private void HitAgent(NPCAgentBase agent, Vector3 point, Vector3 dir, Transform bone)
    {
        LastHitPoint = point;
        // TryGetComponent: xương không có collider thì null thật (GetComponent trả "null giả", đọc .name là ném lỗi).
        LastHitCollider = bone != null && bone.TryGetComponent(out Collider boneCollider) ? boneCollider : null;
        bool alive = !agent.IsDead;
        NPCBlood.OnBulletHit(agent, point, dir, bone, Speed);
        // Xác: luôn gọi (không trừ máu, chỉ đẩy ragdoll). Còn sống: chỉ khi đạn có sát thương.
        if (_payload.Damage > 0f || !alive)
        {
            // Cùng phe (Enemy bắn trúng Enemy...): vẫn mất máu nhưng không coi người bắn là kẻ thù.
            GameObject source = _payload.Shooter;
            if (source != null && agent is NPC victim && source.TryGetComponent(out NPC shooter) && shooter.Team == victim.Team)
                source = null;
            agent.ApplyDamage(DamageInfo.Bullet(EnergyScaled(Mathf.Max(0f, _payload.Damage)), _origin, source).WithPoint(point));
        }
        if (alive) _payload.OnHitPerson?.Invoke(agent.gameObject);
    }

    private void HitSurface(RaycastHit h, Vector3 dir)
    {
        LastHitPoint = h.point;
        LastHitCollider = h.collider;
        SpawnImpact(h);

        // Động lượng viên đạn đẩy vật (đồ đạc, chai lọ, vỏ hộp...).
        Rigidbody body = h.rigidbody;
        if (body != null && !body.isKinematic)
            body.AddForceAtPosition(dir * (_mass * Speed), h.point, ForceMode.Impulse);

        if (_payload.Damage > 0f)
        {
            IDamageable damageable = h.collider.GetComponentInParent<IDamageable>();
            if (damageable != null) damageable.ApplyDamage(EnergyScaled(_payload.Damage), h);
            else h.collider.SendMessageUpwards("TakeDamage", EnergyScaled(_payload.Damage), SendMessageOptions.DontRequireReceiver);
        }
    }

    /// <summary>Sát thương giảm theo động năng còn lại (đạn bay xa chậm đi): ~1 ở cự ly trong nhà.</summary>
    private float EnergyScaled(float damage)
    {
        float ratio = Mathf.Clamp01(Speed / Mathf.Max(1f, _speed0));
        return damage * Mathf.Lerp(0.6f, 1f, ratio * ratio);
    }

    private void SpawnImpact(RaycastHit h)
    {
        if (!s_DecalManagerSearched || (s_DecalManagerSearched && s_DecalManager == null && Time.frameCount % 120 == 0))
        {
            s_DecalManager = FindAnyObjectByType<BulletDecalManager>();
            s_DecalManagerSearched = true;
        }
        if (s_DecalManager != null)
        {
            BulletDecalManager.SpawnImpact(h, true);
            return;
        }

        GameObject prefab = _impactPrefab != null ? _impactPrefab : NPCBulletFX.Instance != null ? NPCBulletFX.Instance.FallbackImpactPrefab : null;
        if (prefab == null) return;
        // HitEffect của Knife: decal nằm theo trục Z của prefab, nên quay Z ngược hướng pháp tuyến.
        GameObject fx = Instantiate(prefab, h.point + h.normal * 0.004f,
            Quaternion.LookRotation(-h.normal) * Quaternion.AngleAxis(Random.value * 360f, Vector3.forward));
        if (!h.collider.gameObject.isStatic && NPCBlood.UniformScale(h.collider.transform))
            fx.transform.SetParent(h.collider.transform, true);
        Destroy(fx, _impactLife);
    }

    // ---------- Hình học ----------

    /// <summary>
    /// Xấp xỉ thân người bằng các capsule theo xương humanoid: từ xương a tới xương b, bán kính r (m), kéo dài stretch lần
    /// (bàn tay, bàn chân: xương cuối chưa tới đầu ngón). NPCHitboxes dựng hitbox thật từ chính bảng này.
    /// </summary>
    public static readonly (HumanBodyBones a, HumanBodyBones b, float r, float stretch)[] BodyParts =
    {
        (HumanBodyBones.Hips, HumanBodyBones.Spine, 0.15f, 1f),
        (HumanBodyBones.Spine, HumanBodyBones.Chest, 0.15f, 1f),
        (HumanBodyBones.Chest, HumanBodyBones.UpperChest, 0.16f, 1f), // rig không có UpperChest: tới Neck
        (HumanBodyBones.UpperChest, HumanBodyBones.Neck, 0.16f, 1f),
        (HumanBodyBones.Neck, HumanBodyBones.Head, 0.06f, 1f),
        (HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, 0.055f, 1f),
        (HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, 0.045f, 1f),
        (HumanBodyBones.LeftHand, HumanBodyBones.LeftMiddleProximal, 0.045f, 1.4f),
        (HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, 0.055f, 1f),
        (HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, 0.045f, 1f),
        (HumanBodyBones.RightHand, HumanBodyBones.RightMiddleProximal, 0.045f, 1.4f),
        (HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, 0.085f, 1f),
        (HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, 0.065f, 1f),
        (HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes, 0.05f, 1.3f),
        (HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, 0.085f, 1f),
        (HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, 0.065f, 1f),
        (HumanBodyBones.RightFoot, HumanBodyBones.RightToes, 0.05f, 1.3f),
    };
    public const float HeadRadius = 0.1f;

    /// <summary>Đoạn [from, to] (world) của một phần thân ở tư thế hiện tại. false = rig thiếu xương.</summary>
    public static bool TryGetPart(Animator anim, (HumanBodyBones a, HumanBodyBones b, float r, float stretch) part,
        out Transform bone, out Vector3 from, out Vector3 to)
    {
        bone = anim.GetBoneTransform(part.a);
        Transform end = anim.GetBoneTransform(part.b);
        if (end == null && part.b == HumanBodyBones.UpperChest) end = anim.GetBoneTransform(HumanBodyBones.Neck);
        from = to = default;
        if (bone == null || end == null) return false;
        from = bone.position;
        to = from + (end.position - from) * part.stretch;
        return true;
    }

    /// <summary>Đoạn [low, high] (world) của đầu, bán kính HeadRadius.</summary>
    public static bool TryGetHead(Animator anim, out Transform bone, out Vector3 low, out Vector3 high)
    {
        bone = anim.GetBoneTransform(HumanBodyBones.Head);
        low = high = default;
        if (bone == null) return false;
        low = bone.position + bone.up * 0.03f;
        high = bone.position + bone.up * 0.12f;
        return true;
    }

    /// <summary>
    /// Đạn đi qua capsule của NPC: tìm phần thân (xương) đầu tiên nằm trên đường đạn. Trả điểm trúng trên bề mặt phần
    /// thân đó và xương gần nhất. Không có Animator humanoid: trúng ngay ở bề mặt capsule. pad: nới bán kính mọi phần (m).
    /// </summary>
    public static bool BodyHit(NPCAgentBase agent, Vector3 from, Vector3 dir, float len, out Vector3 point, out Transform bone, float pad = 0f)
    {
        point = from;
        bone = agent.transform;
        Animator anim = agent.GetComponentInChildren<Animator>();
        if (anim == null || !anim.isHuman) return true;

        float best = float.MaxValue;
        foreach (var part in BodyParts)
        {
            if (!TryGetPart(anim, part, out Transform a, out Vector3 p, out Vector3 q)) continue;
            if (RayCapsule(from, dir, len, p, q, part.r + pad, out float d) && d < best)
            {
                best = d;
                bone = a;
            }
        }
        if (TryGetHead(anim, out Transform headBone, out Vector3 low, out Vector3 high)
            && RayCapsule(from, dir, len, low, high, HeadRadius + pad, out float dh) && dh < best)
        {
            best = dh;
            bone = headBone;
        }
        if (best == float.MaxValue) return false;
        point = from + dir * best;
        return true;
    }

    /// <summary>Tia (from, dir, dài len) giao capsule [a, b] bán kính r: khoảng cách tới điểm vào gần nhất.</summary>
    public static bool RayCapsule(Vector3 from, Vector3 dir, float len, Vector3 a, Vector3 b, float r, out float dist)
    {
        dist = 0f;
        // Lấy mẫu dày dọc tia và tìm điểm đầu tiên nằm trong capsule (đủ chính xác ở cỡ người, rẻ, không lỗi biên).
        ClosestSegmentParams(from, from + dir * len, a, b, out float s, out _);
        Vector3 closest = from + dir * (len * s);
        float dMin = DistancePointSegment(closest, a, b);
        if (dMin > r) return false;
        // Lùi từ điểm gần nhất về phía đầu tia tới khi ra khỏi capsule (chia đôi).
        float lo = 0f, hi = len * s;
        if (DistancePointSegment(from, a, b) <= r) { dist = 0f; return true; }
        for (int i = 0; i < 16; i++)
        {
            float mid = (lo + hi) * 0.5f;
            if (DistancePointSegment(from + dir * mid, a, b) <= r) hi = mid; else lo = mid;
        }
        dist = hi;
        return true;
    }

    private static float DistancePointSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-8f));
        return Vector3.Distance(p, a + ab * t);
    }

    /// <summary>Tham số s (trên p1-q1) và t (trên p2-q2) của cặp điểm gần nhau nhất giữa hai đoạn thẳng.</summary>
    private static void ClosestSegmentParams(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, out float s, out float t)
    {
        Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
        float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
        if (a <= 1e-8f && e <= 1e-8f) { s = t = 0f; return; }
        if (a <= 1e-8f) { s = 0f; t = Mathf.Clamp01(f / e); return; }
        float c = Vector3.Dot(d1, r);
        if (e <= 1e-8f) { t = 0f; s = Mathf.Clamp01(-c / a); return; }
        float b = Vector3.Dot(d1, d2);
        float denom = a * e - b * b;
        s = denom != 0f ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
        t = (b * s + f) / e;
        if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
        else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
    }
}
