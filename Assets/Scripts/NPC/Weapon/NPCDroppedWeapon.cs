using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Súng NPC vừa thả xuống (đầu hàng / chết): bảo đảm súng rơi tới mặt đỡ (sàn, bàn...) chứ không mắc trên tường.
///
/// Nguyên nhân súng mắc tường: NPC đứng sát tường thì súng trong tay thường đã cắm một phần vào tường lúc thả; tường là
/// mesh collider mỏng nên PhysX không đẩy ra được, súng kẹt lơ lửng. Ngoài ra ragdoll tạo collider xương SAU lúc thả nên
/// súng có thể gác lên xác.
/// Cách xử lý:
/// 1. Lúc thả: lấy các góc collider súng, dò từ ngực NPC tới từng góc; góc nào nằm sau tường thì dời cả khẩu súng về phía
///    NPC (theo pháp tuyến tường) cho ra hẳn; sau đó gỡ các chồng lấn còn lại (ComputePenetration).
/// 2. Lực văng lúc thả hướng ra xa tường (không đẩy súng vào tường khi NPC quay mặt vào tường).
/// 3. Trong lúc rơi: liên tục bỏ va chạm với collider của chính NPC (kể cả collider ragdoll tạo sau).
/// 4. Súng đứng yên mà không tựa trên mặt đỡ nào (chỉ chạm tường): gỡ chồng lấn, hất ra khỏi tường; vẫn kẹt thì tạm bỏ va
///    chạm với bức tường đó cho súng trượt xuống sàn, chạm sàn rồi bật lại.
/// </summary>
[DisallowMultipleComponent]
public class NPCDroppedWeapon : MonoBehaviour
{
    private const float WatchTime = 20f;        // giây theo dõi tối đa
    private const float StuckTime = 0.35f;      // đứng yên ngần này giây mà không có mặt đỡ = kẹt
    private const float GroundNormal = 0.6f;    // pháp tuyến tiếp xúc có y >= ngưỡng = mặt đỡ
    private const float Skin = 0.015f;

    private Rigidbody _body;
    private Collider[] _cols;
    private Transform _owner;
    private int _ownerColCount = -1;
    private float _start;
    private float _nextOwnerCheck;
    private float _lastGrounded = -1f;
    private float _stillTime;
    private float _groundedStill;
    private Vector3 _samplePos;
    private float _sampleTime = float.NegativeInfinity;
    private const float JitterWindow = 0.5f;
    private const float JitterDistance = 0.04f;
    private Collider _wall;
    private Vector3 _wallNormal;
    private readonly List<Collider> _ignoredWalls = new();
    private static readonly Collider[] s_Overlap = new Collider[32];
    private static readonly RaycastHit[] s_Hits = new RaycastHit[16];

    /// <summary>Số lần đã phải gỡ kẹt (test / debug).</summary>
    public int UnstuckCount { get; private set; }
    /// <summary>Tình trạng lúc gỡ kẹt gần nhất (test / debug).</summary>
    public string LastUnstick { get; private set; } = "";
    /// <summary>Đã nằm yên trên mặt đỡ.</summary>
    public bool Settled { get; private set; }

    /// <summary>
    /// Gắn vào súng vừa tách khỏi tay (đã có collider + Rigidbody, chưa văng). Dời súng ra khỏi tường về phía NPC và
    /// trả hướng văng an toàn (đơn vị, ra xa tường).
    /// </summary>
    public static NPCDroppedWeapon Attach(NPCWeapon weapon, Rigidbody body, Transform owner, Vector3 chest, Vector3 preferredPush, out Vector3 push)
    {
        NPCDroppedWeapon d = weapon.GetComponent<NPCDroppedWeapon>();
        if (d == null) d = weapon.gameObject.AddComponent<NPCDroppedWeapon>();
        d._body = body;
        d._owner = owner;
        d._cols = weapon.GetComponentsInChildren<Collider>();
        d._start = Time.time;
        d.IgnoreOwner(true);
        d.PushOutOfWalls(chest);
        d.ResolveOverlaps();
        push = d.SafePush(chest, preferredPush);
        return d;
    }

    /// <summary>Theo dõi lại từ đầu (súng bị dời / va chạm mạnh sau khi đã nằm yên; test).</summary>
    public void Rearm()
    {
        _start = Time.time;
        _stillTime = _groundedStill = 0f;
        _lastGrounded = -1f;
        _sampleTime = float.NegativeInfinity;
        Settled = false;
        enabled = true;
        if (_body != null) _body.WakeUp();
    }

    // ---------- Lúc thả ----------

    /// <summary>Góc nào của súng nằm sau tường (nhìn từ ngực NPC) thì dời cả súng về phía NPC.</summary>
    private void PushOutOfWalls(Vector3 chest)
    {
        for (int iter = 0; iter < 3; iter++)
        {
            float maxDepth = 0f;
            Vector3 normal = Vector3.zero;
            foreach (Vector3 p in SamplePoints())
            {
                Vector3 to = p - chest;
                float dist = to.magnitude;
                if (dist < 1e-3f) continue;
                if (!RaycastWorld(chest, to / dist, dist, out RaycastHit hit)) continue;
                float depth = Vector3.Dot(hit.point - p, hit.normal); // > 0: điểm nằm sau mặt tường
                if (depth > maxDepth)
                {
                    maxDepth = depth;
                    normal = hit.normal;
                }
            }
            if (maxDepth <= 0f) return;
            Move(normal * (maxDepth + Skin));
        }
    }

    /// <summary>Gỡ chồng lấn còn lại với vật tĩnh (sàn, tường dày, đồ đạc) bằng ComputePenetration.</summary>
    private bool ResolveOverlaps()
    {
        bool moved = false;
        for (int iter = 0; iter < 4; iter++)
        {
            Vector3 total = Vector3.zero;
            foreach (Collider c in _cols)
            {
                if (c == null || !c.enabled || c.isTrigger) continue;
                Bounds b = c.bounds;
                int n = Physics.OverlapBoxNonAlloc(b.center, b.extents + Vector3.one * 0.01f, s_Overlap, Quaternion.identity,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    Collider other = s_Overlap[i];
                    if (!IsObstacle(other)) continue;
                    if (Physics.ComputePenetration(c, c.transform.position, c.transform.rotation,
                            other, other.transform.position, other.transform.rotation, out Vector3 dir, out float dist) && dist > 0.001f)
                    {
                        Vector3 step = dir * dist;
                        if (Mathf.Abs(step.x) > Mathf.Abs(total.x)) total.x = step.x;
                        if (Mathf.Abs(step.y) > Mathf.Abs(total.y)) total.y = step.y;
                        if (Mathf.Abs(step.z) > Mathf.Abs(total.z)) total.z = step.z;
                    }
                }
            }
            if (total.sqrMagnitude < 1e-6f) break;
            Move(total + total.normalized * 0.002f);
            moved = true;
        }
        return moved;
    }

    /// <summary>Hướng văng: hướng mong muốn, nhưng có tường chắn trong 0.8 m thì đổi sang hướng ra xa tường.</summary>
    private Vector3 SafePush(Vector3 chest, Vector3 preferred)
    {
        Vector3 flat = Vector3.ProjectOnPlane(preferred, Vector3.up);
        if (flat.sqrMagnitude < 1e-4f) return Vector3.zero;
        flat.Normalize();
        Vector3 from = Bounds().center;
        if (RaycastWorld(from, flat, 0.8f, out RaycastHit hit) && Mathf.Abs(hit.normal.y) < 0.5f)
        {
            Vector3 away = Vector3.ProjectOnPlane(hit.normal, Vector3.up).normalized;
            return (away + Vector3.ProjectOnPlane(flat, away).normalized * 0.3f).normalized;
        }
        // Ngực NPC tới súng có tường (súng ở mé tường): văng về phía NPC.
        if (RaycastWorld(chest, (from - chest).normalized, Vector3.Distance(chest, from) + 0.3f, out RaycastHit h2) && Mathf.Abs(h2.normal.y) < 0.5f)
            return Vector3.ProjectOnPlane(h2.normal, Vector3.up).normalized;
        return flat;
    }

    // ---------- Trong lúc rơi ----------

    private void FixedUpdate()
    {
        if (_body == null) { Destroy(this); return; }
        float now = Time.time;
        if (now - _start > WatchTime) { RestoreWalls(); enabled = false; return; }
        if (now >= _nextOwnerCheck) { IgnoreOwner(false); _nextOwnerCheck = now + 0.25f; }

        bool still = _body.IsSleeping() || (_body.linearVelocity.sqrMagnitude < 0.05f * 0.05f && _body.angularVelocity.sqrMagnitude < 0.3f * 0.3f);
        // Rigidbody ngủ thì không có OnCollisionStay: đứng yên thì dò thêm mặt đỡ ngay dưới súng.
        bool grounded = now - _lastGrounded < 0.15f || (still && HasSupportBelow());

        if (grounded)
        {
            _stillTime = 0f;
            _groundedStill = still ? _groundedStill + Time.fixedDeltaTime : 0f;
            if (_groundedStill > 0.5f)
            {
                RestoreWalls();
                Settled = true;
                if (_ignoredWalls.Count == 0 && now - _start > 3f) enabled = false;
            }
            return;
        }
        _groundedStill = 0f;
        Settled = false;
        _stillTime = still ? _stillTime + Time.fixedDeltaTime : 0f;
        if (_stillTime > StuckTime) { Unstick(); return; }

        // Kẹt kiểu rung: cắm trong tường, vật lý đẩy qua đẩy lại (vận tốc lớn) nhưng súng không dời chỗ.
        if (now - _sampleTime >= JitterWindow)
        {
            bool notMoving = Vector3.Distance(_body.position, _samplePos) < JitterDistance;
            _samplePos = _body.position;
            _sampleTime = now;
            if (notMoving && now - _start > JitterWindow && !HasSupportBelow()) Unstick();
        }
    }

    private void OnCollisionStay(Collision c) => Track(c);
    private void OnCollisionEnter(Collision c) => Track(c);

    private void Track(Collision c)
    {
        int n = c.contactCount;
        for (int i = 0; i < n; i++)
        {
            ContactPoint cp = c.GetContact(i);
            // normal hướng từ vật kia sang súng: y lớn = súng tựa lên trên vật đó.
            if (cp.normal.y >= GroundNormal) _lastGrounded = Time.time;
            else if (Mathf.Abs(cp.normal.y) < 0.5f && IsObstacle(c.collider))
            {
                _wall = c.collider;
                _wallNormal = Vector3.ProjectOnPlane(cp.normal, Vector3.up).normalized;
            }
        }
    }

    /// <summary>Súng đứng yên mà không có mặt đỡ: gỡ chồng lấn + hất ra khỏi tường; lần 3 trở đi bỏ va chạm với tường đó.</summary>
    private void Unstick()
    {
        _stillTime = 0f;
        UnstuckCount++;
        Bounds b = Bounds();
        LastUnstick = $"t {Time.time - _start:0.00}s, đáy y {b.min.y:0.00}, tường {(_wall != null ? _wall.name : "-")}, " +
                      $"ngủ {_body.IsSleeping()}, v {_body.linearVelocity.magnitude:0.00}, đỡ dưới {HasSupportBelow()}";
        ResolveOverlaps();
        Vector3 away = _wallNormal.sqrMagnitude > 0.1f ? _wallNormal : Vector3.zero;
        if (away == Vector3.zero && _owner != null)
        {
            Vector3 toOwner = Vector3.ProjectOnPlane(_owner.position - transform.position, Vector3.up);
            if (toOwner.sqrMagnitude > 1e-4f) away = toOwner.normalized;
        }
        if (UnstuckCount >= 3 && _wall != null && !_ignoredWalls.Contains(_wall))
        {
            foreach (Collider c in _cols) if (c != null) Physics.IgnoreCollision(c, _wall, true);
            _ignoredWalls.Add(_wall);
        }
        _body.WakeUp();
        _body.linearVelocity = away * 0.5f + Vector3.down * 0.3f;
        _body.angularVelocity += Random.insideUnitSphere * 2f;
    }

    /// <summary>Đã nằm trên sàn: bật lại va chạm với tường đã tạm bỏ (gỡ chồng lấn trước để không bị bật văng).</summary>
    private void RestoreWalls()
    {
        if (_ignoredWalls.Count == 0) return;
        foreach (Collider w in _ignoredWalls)
        {
            if (w == null) continue;
            foreach (Collider c in _cols) if (c != null) Physics.IgnoreCollision(c, w, false);
        }
        _ignoredWalls.Clear();
        ResolveOverlaps();
    }

    /// <summary>Bỏ va chạm với mọi collider của NPC thả súng (ragdoll tạo collider xương sau lúc thả).</summary>
    private void IgnoreOwner(bool force)
    {
        if (_owner == null) return;
        Collider[] owner = _owner.GetComponentsInChildren<Collider>(true);
        if (!force && owner.Length == _ownerColCount) return;
        _ownerColCount = owner.Length;
        foreach (Collider o in owner)
            foreach (Collider c in _cols)
                if (o != null && c != null) Physics.IgnoreCollision(o, c, true);
    }

    // ---------- Tiện ích ----------

    /// <summary>Ngay dưới đáy súng (≤ 4 cm) có mặt đỡ (sàn, bàn, bậc...), không tính tường chồng lấn sẵn.</summary>
    public bool HasSupportBelow()
    {
        // Raycast xuống từ các góc thấp nhất của súng (chỗ súng tì lên vật đỡ).
        float minY = Bounds().min.y;
        foreach (Vector3 p in SamplePoints())
        {
            if (p.y > minY + 0.06f) continue;
            int n = Physics.RaycastNonAlloc(p + Vector3.up * 0.05f, Vector3.down, s_Hits, 0.12f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = s_Hits[i];
                if (h.normal.y >= GroundNormal && IsObstacle(h.collider)) return true;
            }
        }
        return false;
    }

    private void Move(Vector3 delta)
    {
        transform.position += delta;
        if (_body != null) _body.position = transform.position;
        Physics.SyncTransforms();
    }

    private Bounds Bounds()
    {
        Bounds b = new(transform.position, Vector3.zero);
        bool first = true;
        foreach (Collider c in _cols)
        {
            if (c == null) continue;
            if (first) { b = c.bounds; first = false; }
            else b.Encapsulate(c.bounds);
        }
        return b;
    }

    /// <summary>Tâm + 8 góc của từng BoxCollider (collider khác: tâm + 8 góc bounds).</summary>
    private IEnumerable<Vector3> SamplePoints()
    {
        foreach (Collider c in _cols)
        {
            if (c == null || c.isTrigger) continue;
            if (c is BoxCollider box)
            {
                Transform t = box.transform;
                Vector3 e = box.size * 0.5f;
                yield return t.TransformPoint(box.center);
                for (int i = 0; i < 8; i++)
                    yield return t.TransformPoint(box.center + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z));
            }
            else
            {
                Bounds b = c.bounds;
                yield return b.center;
                for (int i = 0; i < 8; i++)
                    yield return b.center + new Vector3((i & 1) == 0 ? -b.extents.x : b.extents.x, (i & 2) == 0 ? -b.extents.y : b.extents.y, (i & 4) == 0 ? -b.extents.z : b.extents.z);
            }
        }
    }

    /// <summary>Vật cản cứng: không phải chính súng, NPC thả súng, người, trigger, vật nhỏ đang bay (vỏ đạn...).</summary>
    private bool IsObstacle(Collider other)
    {
        if (other == null || other.isTrigger) return false;
        if (other.transform.IsChildOf(transform)) return false;
        if (_owner != null && other.transform.IsChildOf(_owner)) return false;
        if (other.GetComponentInParent<NPCAgentBase>() != null) return false;
        if (SwatPlayerHealth.Of(other.gameObject) != null) return false;
        Rigidbody rb = other.attachedRigidbody;
        if (rb != null && !rb.isKinematic && rb.mass < 1f) return false;
        return true;
    }

    private bool RaycastWorld(Vector3 from, Vector3 dir, float dist, out RaycastHit hit)
    {
        hit = default;
        int n = Physics.RaycastNonAlloc(from, dir, s_Hits, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        bool found = false;
        for (int i = 0; i < n; i++)
        {
            RaycastHit h = s_Hits[i];
            if (h.distance >= best || !IsObstacle(h.collider)) continue;
            best = h.distance;
            hit = h;
            found = true;
        }
        return found;
    }
}
