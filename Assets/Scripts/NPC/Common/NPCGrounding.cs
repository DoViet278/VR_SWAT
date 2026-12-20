using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Đặt thân và bàn chân NPC đúng trên SÀN THẬT (collider), ở mọi tư thế: đứng, đi, chạy, khom, quỳ, lết gối, bị còng.
///
/// 1. Cả thân: NavMesh chỉ xấp xỉ sàn (chỗ cao hơn 3 cm, chỗ bằng sàn) nên đứng theo NavMesh thì chỗ lún chỗ hở. Đứng / đi: gốc
///    đặt cao hơn sàn đúng phần đế giày thấp hơn gốc của clip đứng (StandOffset). Quỳ: đầu gối vừa chạm sàn, bàn chân theo sau;
///    ngồi xổm: bàn chân vừa chạm sàn. Đo theo pose đang hiện vì mỗi clip quỳ lại cao thấp khác nhau.
/// 2. Từng bàn chân: clip không gập ngón chân, lúc nhón gót / quỳ thì mũi giày cứng đơ cắm xuống sàn. Mũi giày thấp hơn sàn thì
///    gập ngón lên cho nằm trên sàn; gập hết cỡ vẫn lún thì nhấc cổ chân (quỳ: xoay cẳng chân quanh gối, đứng: IK 2 khúc).
///    Quỳ / ngồi yên mà bàn chân hở sàn vài cm thì hạ xuống.
///
/// Chạy sau NPCLocomotion / NPCFootPin / NPCCuffedMakeWay,
/// trước động tác tay (TeammateCuffingMotion). Chết thì thôi (NPCRagdoll lo). NPCAgentBase tự gắn component này.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(70)]
public class NPCGrounding : MonoBehaviour
{
    private const float StandOffset = 0.029f;  // clip đứng để đế giày thấp hơn gốc ngần này (m)
    private const float RiseFactor = 4f;
    private const float SoleUnderToe = 0.016f; // đế giày dưới gốc ngón chân
    private const float ToeLength = 0.087f;    // gốc ngón chân -> mũi giày
    private const float HeelBack = 0.08f;      // gót sau cổ chân
    private const float InstepRadius = 0.045f; // cổ chân (quỳ duỗi bàn chân, mu bàn chân áp sàn)
    private const float ToeBoxHeight = 0.035f; // mũi giày dày ngần này: lúc bàn chân dựng đứng thì mặt trên mũi giày mới là chỗ chạm sàn
    private const float BallHeight = 0.04f;    // mu giày trên gốc ngón chân
    private const float HalfWidth = 0.045f;    // nửa bề ngang đế giày: bàn chân nghiêng sang bên thì mép đế chạm sàn trước
    private const float KneeRadius = 0.055f;   // khớp gối -> mặt da trước gối
    private const float MaxToeBend = 75f;
    private const float MaxFootLift = 0.14f;
    private const float MaxFootDrop = 0.04f;   // quỳ / ngồi yên mà bàn chân hở sàn thì hạ xuống tối đa ngần này
    private const float KneelGap = 0.12f, SquatGap = 0.15f; // gối cao hơn bàn chân dưới / trên ngần này: quỳ tì gối / ngồi xổm
    private const float StillSpeed = 0.05f;    // m/s
    private const float FloorSearch = 0.3f;    // tìm sàn trong khoảng này trên / dưới gốc
    private const float FootStep = 0.07f;      // ngưỡng cửa, thảm dưới từng bàn chân: chênh với sàn dưới thân tối đa
    private const float LowHips = 0.65f, HighHips = 0.85f; // hông thấp hơn / cao hơn ngần này lần chiều dài chân: quỳ / đứng
    private const float Follow = 12f;          // 1/giây
    private const float Snap = 0.3f;           // đổi nhiều hơn ngần này là bị dời chỗ: đặt ngay

    /// <summary>
    /// Gốc ngón chân / cổ chân cao hơn gốc NPC bao nhiêu khi bàn chân đặt phẳng trên sàn (đang đứng). Clip có lúc để chúng thấp hơn mức
    /// này (lún xuống sàn): đã được nhấc lên lại, nên code đo chân chạm đất không được lấy chỗ lún đó làm mặt sàn.
    /// </summary>
    public const float ToeOnFloor = SoleUnderToe - StandOffset, AnkleOnFloor = 0.088f;

    private class Foot
    {
        public Transform Upper, Knee, Ankle, Toe;
        public Vector3 Up, Forward;      // pháp tuyến đế / hướng mũi giày, trong hệ trục cổ chân
        public Vector3 Ball, Heel;       // điểm trên đế, tính từ cổ chân, trong hệ trục cổ chân
        public Vector3 Tip, TipTop;      // mũi giày (mặt đế, mặt trên) tính từ gốc ngón, trong hệ trục ngón chân
    }

    private Animator _animator;
    private NPCAgentBase _agent;
    private NavMeshAgent _nav;
    private Renderer[] _renderers;
    private Transform _hips;
    private Foot[] _feet;
    private float _legLength;
    private float _scale = 1f;

    private bool _placed;
    private float _floor, _offset;
    private float _low;              // 0 = đứng, 1 = quỳ / ngồi
    private Vector3 _lastRoot;
    private bool _still;
    private NPCStepTurn _stepTurn;
    private static readonly RaycastHit[] s_Hits = new RaycastHit[16];

    /// <summary>Sàn thật dưới chân (world y) đang dùng.</summary>
    public float FloorY => _floor;

    /// <summary>Gốc NPC đang đặt cao hơn sàn bao nhiêu (m).</summary>
    public float Offset => _offset;

    public static void Ensure(GameObject npc)
    {
        if (npc != null && !npc.TryGetComponent(out NPCGrounding _)) npc.AddComponent<NPCGrounding>();
    }

    private void Awake()
    {
        _animator = GetComponentInChildren<Animator>();
        _agent = GetComponent<NPCAgentBase>();
        _nav = GetComponent<NavMeshAgent>();
        _renderers = GetComponentsInChildren<SkinnedMeshRenderer>();
        if (_animator == null || !_animator.isHuman) { enabled = false; return; }
        _hips = _animator.GetBoneTransform(HumanBodyBones.Hips);
        _scale = _animator.transform.lossyScale.y;
        var rest = new RestPose(_animator);
        Foot left = MakeFoot(rest, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes);
        Foot right = MakeFoot(rest, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes);
        if (_hips == null || left == null || right == null) { enabled = false; return; }
        _feet = new[] { left, right };
        _legLength = Vector3.Distance(left.Upper.position, left.Knee.position) + Vector3.Distance(left.Knee.position, left.Ankle.position);
    }

    private void OnDisable() => _placed = false;

    private void LateUpdate()
    {
        if (_agent != null && _agent.IsDead) return;
        if (_nav != null && _nav.enabled && _nav.updatePosition) return; // agent tự đặt vị trí
        Vector3 moved = transform.position - _lastRoot;
        moved.y = 0f;
        _still = moved.magnitude <= StillSpeed * Time.deltaTime;
        _lastRoot = transform.position;
        if (_stepTurn == null) TryGetComponent(out _stepTurn);
        if (_stepTurn != null && _stepTurn.IsStepping) _still = false; // đang nhấc chân bước xoay
        bool posed = PoseIsWritten();
        PlaceBody(posed);
        if (!posed) return; // không ai nhìn thấy
        foreach (Foot f in _feet) PlaceFoot(f);
    }

    // ---------- Cả thân ----------

    private void PlaceBody(bool posed)
    {
        Vector3 root = transform.position;
        if (!TryFloor(root, root.y, FloorSearch, out float floor)) floor = root.y - StandOffset * _scale;
        float offset = posed ? WantedOffset(root.y) : _placed ? _offset : StandOffset * _scale;

        float k = 1f - Mathf.Exp(-Follow * Time.deltaTime);
        bool jump = !_placed || Mathf.Abs(floor - _floor) > Snap;
        _floor = jump ? floor : Mathf.Lerp(_floor, floor, k);
        // Đang lún (cần cao hơn) thì nâng nhanh, hở thì hạ từ từ: lết gối nhịp nhanh không bị lún theo từng nhịp.
        _offset = jump ? offset : Mathf.Lerp(_offset, offset, offset > _offset ? 1f - Mathf.Exp(-Follow * RiseFactor * Time.deltaTime) : k);
        _placed = true;

        float y = _floor + _offset;
        if (Mathf.Abs(y - root.y) > 1e-5f) transform.position = new Vector3(root.x, y, root.z);
    }

    /// <summary>Gốc phải cao hơn sàn bao nhiêu để pose đang hiện vừa chạm sàn.</summary>
    private float WantedOffset(float rootY)
    {
        float stand = StandOffset * _scale;
        _low = Mathf.InverseLerp(HighHips, LowHips, (_hips.position.y - rootY) / Mathf.Max(0.1f, _legLength));
        if (_low <= 0f) return stand;
        float knee = float.MaxValue, foot = float.MaxValue;
        foreach (Foot f in _feet)
        {
            knee = Mathf.Min(knee, f.Knee.position.y - KneeRadius * _scale);
            foot = Mathf.Min(foot, LowestOfFoot(f, false));
        }
        // Quỳ: đầu gối chịu sức nặng, đặt gối chạm sàn rồi bàn chân nhấc theo. Ngồi xổm (gối cao hơn bàn chân nhiều): bàn chân chịu.
        float kneel = knee <= foot ? 1f : Mathf.InverseLerp(SquatGap * _scale, KneelGap * _scale, knee - foot);
        return Mathf.Lerp(stand, rootY - Mathf.Lerp(foot, knee, kneel), _low);
    }

    // ---------- Từng bàn chân ----------

    private void PlaceFoot(Foot f)
    {
        float floor = TryFloor(f.Ankle.position, _floor, FootStep * 2f, out float y) && Mathf.Abs(y - _floor) <= FootStep ? Mathf.Max(y, _floor) : _floor;

        // Nhấc phần cứng của bàn chân khỏi sàn trước, rồi gập ngón, còn lún (ngón đã gập hết cỡ) thì nhấc nốt.
        float lift = floor - LowestOfFoot(f, false);
        if (lift > 0.001f) LiftAnkle(f, Mathf.Min(MaxFootLift * _scale, lift), floor);
        BendToes(f, floor);
        lift = floor - LowestOfFoot(f, true);
        if (lift < 0f) lift = _still && _low > 0.5f ? Mathf.Max(-MaxFootDrop * _scale, lift) * Mathf.InverseLerp(0.5f, 1f, _low) : 0f;
        if (Mathf.Abs(lift) > 0.001f) LiftAnkle(f, Mathf.Min(MaxFootLift * _scale, lift), floor);
    }

    /// <summary>Mũi giày thấp hơn sàn: gập ngón chân lên vừa đủ để mũi giày nằm trên sàn.</summary>
    private void BendToes(Foot f, float floor)
    {
        Vector3 tip = f.Toe.rotation * f.Tip * _scale, top = f.Toe.rotation * f.TipTop * _scale;
        Vector3 right = f.Ankle.rotation * Vector3.Cross(f.Up, f.Forward);
        float need = floor - f.Toe.position.y + Mathf.Abs(right.y) * HalfWidth * 0.7f * _scale; // mũi giày phải cao hơn gốc ngón ít nhất ngần này
        float Low(float angle)
        {
            Quaternion bend = Quaternion.AngleAxis(-angle, right);
            return Mathf.Min((bend * tip).y, (bend * top).y);
        }
        if (Low(0f) >= need - 0.0005f) return;
        float low = 0f, high = MaxToeBend;
        // Gập lên mà mũi giày càng thấp (mu bàn chân áp sàn): không phải việc của ngón chân.
        if (Low(high) <= Low(0f)) return;
        for (int i = 0; i < 8; i++)
        {
            float mid = (low + high) * 0.5f;
            if (Low(mid) < need) low = mid; else high = mid;
        }
        f.Toe.rotation = Quaternion.AngleAxis(-high, right) * f.Toe.rotation;
    }

    /// <summary>Điểm thấp nhất của bàn chân (world y): gót, ức bàn chân, cổ chân, và mũi giày nếu withTip.</summary>
    private float LowestOfFoot(Foot f, bool withTip)
    {
        Vector3 ankle = f.Ankle.position;
        Quaternion rot = f.Ankle.rotation;
        float edge = Mathf.Abs((rot * Vector3.Cross(f.Up, f.Forward)).y) * HalfWidth * _scale;
        float y = ankle.y - InstepRadius * _scale;
        y = Mathf.Min(y, ankle.y + (rot * f.Heel).y * _scale - edge * 0.7f); // gót hẹp hơn
        y = Mathf.Min(y, ankle.y + (rot * f.Ball).y * _scale - edge);
        y = Mathf.Min(y, f.Toe.position.y + (rot * f.Up).y * BallHeight * _scale); // mu bàn chân áp sàn
        if (withTip) y = Mathf.Min(y, f.Toe.position.y + Mathf.Min((f.Toe.rotation * f.Tip).y, (f.Toe.rotation * f.TipTop).y) * _scale - edge * 0.7f);
        return y;
    }

    /// <summary>Nhấc cổ chân lên lift m (âm = hạ xuống), bàn chân giữ nguyên hướng.</summary>
    private void LiftAnkle(Foot f, float lift, float floor)
    {
        Quaternion foot = f.Ankle.rotation;
        Vector3 knee = f.Knee.position, ankle = f.Ankle.position, target = ankle + Vector3.up * lift;
        if (knee.y - floor < 0.25f * _scale)
        {
            // Đầu gối đang tì sàn: chỉ xoay cẳng chân quanh gối.
            f.Knee.rotation = Quaternion.FromToRotation(ankle - knee, target - knee) * f.Knee.rotation;
        }
        else
        {
            Vector3 hip = f.Upper.position;
            float a = Vector3.Distance(hip, knee), b = Vector3.Distance(knee, ankle);
            float d = Mathf.Clamp((target - hip).magnitude, Mathf.Abs(a - b) + 0.001f, a + b - 0.001f);
            Vector3 axis = Vector3.Cross(hip - knee, ankle - knee);
            if (axis.sqrMagnitude < 1e-8f) axis = f.Knee.right;
            float now = Vector3.Angle(hip - knee, ankle - knee);
            float want = Mathf.Acos(Mathf.Clamp((a * a + b * b - d * d) / (2f * a * b), -1f, 1f)) * Mathf.Rad2Deg;
            f.Knee.rotation = Quaternion.AngleAxis(want - now, axis.normalized) * f.Knee.rotation;
            f.Upper.rotation = Quaternion.FromToRotation(f.Ankle.position - hip, target - hip) * f.Upper.rotation;
        }
        f.Ankle.rotation = foot;
    }

    // ---------- Dò sàn ----------

    /// <summary>Mặt sàn (collider nằm ngang; không phải người, cửa, vật rời) cao nhất trong khoảng near ± range dưới p.</summary>
    private static bool TryFloor(Vector3 p, float near, float range, out float y)
    {
        y = float.MinValue;
        int n = Physics.RaycastNonAlloc(new Vector3(p.x, near + range, p.z), Vector3.down, s_Hits, range * 2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            RaycastHit h = s_Hits[i];
            if (h.normal.y < 0.6f || h.point.y <= y || h.collider.attachedRigidbody != null || h.collider is CharacterController) continue;
            if (h.collider.GetComponentInParent<NPCAgentBase>() != null) continue;
            y = h.point.y;
        }
        return y > float.MinValue;
    }

    private bool PoseIsWritten()
    {
        if (!_animator.isActiveAndEnabled) return false;
        if (_animator.cullingMode == AnimatorCullingMode.AlwaysAnimate) return true;
        foreach (Renderer r in _renderers)
            if (r != null && r.isVisible) return true;
        return false;
    }

    // ---------- Hình dạng bàn chân ----------

    private Foot MakeFoot(RestPose rest, HumanBodyBones upper, HumanBodyBones knee, HumanBodyBones ankle, HumanBodyBones toe)
    {
        var f = new Foot
        {
            Upper = _animator.GetBoneTransform(upper), Knee = _animator.GetBoneTransform(knee),
            Ankle = _animator.GetBoneTransform(ankle), Toe = _animator.GetBoneTransform(toe),
        };
        if (f.Upper == null || f.Knee == null || f.Ankle == null || f.Toe == null) return null;
        // Tư thế chữ T của avatar: bàn chân đặt phẳng trên sàn, nên "lên" của nhân vật chính là pháp tuyến đế giày.
        f.Up = Quaternion.Inverse(rest.RotationOf(f.Ankle)) * Vector3.up;
        Vector3 toToe = Quaternion.Inverse(f.Ankle.rotation) * (f.Toe.position - f.Ankle.position) / _scale; // xương cứng: pose nào cũng thế
        float drop = Vector3.Dot(toToe, f.Up);
        f.Forward = (toToe - f.Up * drop).normalized;
        f.Ball = toToe - f.Up * SoleUnderToe;
        f.Heel = f.Up * (drop - SoleUnderToe) - f.Forward * HeelBack;
        Vector3 tip = f.Forward * ToeLength - f.Up * SoleUnderToe;
        Quaternion toToeFrame = Quaternion.Inverse(rest.RotationOf(f.Toe)) * rest.RotationOf(f.Ankle);
        f.Tip = toToeFrame * tip;
        f.TipTop = toToeFrame * (tip + f.Up * ToeBoxHeight - f.Forward * 0.01f);
        return f;
    }

    /// <summary>Hướng các xương ở tư thế chữ T của avatar, so với gốc Animator.</summary>
    private class RestPose
    {
        private readonly Transform _root;
        private readonly Dictionary<string, Quaternion> _local = new();

        public RestPose(Animator animator)
        {
            _root = animator.transform;
            foreach (SkeletonBone b in animator.avatar.humanDescription.skeleton) _local[b.name] = b.rotation;
        }

        public Quaternion RotationOf(Transform bone)
        {
            Quaternion q = Quaternion.identity;
            for (Transform t = bone; t != null && t != _root; t = t.parent)
                q = (_local.TryGetValue(t.name, out Quaternion r) ? r : t.localRotation) * q;
            return q;
        }
    }
}
