using UnityEngine;

/// <summary>
/// Động tác còng tay của đồng đội (gắn tự động lên object có Animator, chạy đè lên anim ngồi trong LateUpdate):
/// 1. Ngồi xuống, đeo súng ra lưng cho rảnh hai tay.
/// 2. Tay phải đưa ra sau thắt lưng lấy cặp còng (BackHandcuff).
/// 3. Hai tay đưa còng tới hai cổ tay người bị còng (cúi thêm người nếu chưa với tới), giữ ở đó.
/// 4. Release: còng đã khoá, thu tay về rồi lấy lại súng. Abort: trả mọi thứ ngay (có địch, đổi lệnh, chết).
/// </summary>
[DefaultExecutionOrder(200)] // sau NPCWeaponHolder (IK tay trái)
public class TeammateCuffingMotion : MonoBehaviour
{
    public enum Step { None, Kneel, TakeCuffs, ApplyCuffs, Hold, Release }

    private const float KneelTime = 0.5f;  // hết mốc này mới đưa tay ra sau
    private const float SlingAt = 0.45f;   // đã gần ngồi hẳn: đặt súng theo đúng dáng lưng
    private const float GrabAt = 1.1f;     // tay đã tới thắt lưng: cầm lấy còng
    private const float BringAt = 1.25f;   // bắt đầu đưa còng ra trước
    private const float ReleaseTime = 0.4f;
    private const float MaxLean = 35f;

    /// <summary>Tên điểm đeo súng sau lưng (con của xương Chest trong prefab).</summary>
    public const string BackRifleName = "BackRifle";

    /// <summary>Thời gian tối thiểu (giây) từ lúc bắt đầu tới khi còng đã nằm trên cổ tay.</summary>
    public const float ApplyTime = 2.1f;

    private struct Arm
    {
        public Transform Upper, Fore, Hand;
        public float Weight;
        public Vector3 Target, Pole;
    }

    private Animator _animator;
    private NPC _npc;
    private NPCWeaponHolder _holder;
    private Transform _spine, _chest, _hips, _palmTip;
    private Arm _left, _right;

    private CuffableBase _subject;
    private Transform _prop;        // cặp còng ở thắt lưng sau
    private Transform _backRifle;   // chỗ đeo súng sau lưng
    // Các mảnh còng khi đeo: hai vòng gập quanh bản lề cho ôm theo lưng. Duỗi phẳng = về gốc (0, 0, 0) của mỗi mảnh.
    private readonly System.Collections.Generic.List<(Transform part, Vector3 pos, Quaternion rot)> _foldedParts = new();
    private Vector3 _propLocalPos;
    private Quaternion _propLocalRot;
    private float _elapsed;
    private float _releaseElapsed;
    private float _lean;
    private Vector3 _propLong = Vector3.right, _propThin = Vector3.up; // trục dài / trục mỏng (lỗ vòng) của cặp còng, local của _prop
    private float _bringU;          // 0-1: cặp còng đã được đưa tới giữa hai cổ tay tới đâu
    private Vector3 _cuffMid;       // điểm giữa hai cổ tay (nơi tay cầm giữa cặp còng)
    private Quaternion _cuffAimRot; // hướng cặp còng khi đã vào cổ tay
    private bool _releasing;
    private bool _slung;
    private AnimatorCullingMode _culling;

    public bool IsActive { get; private set; }

    public Step CurrentStep =>
        !IsActive ? Step.None :
        _releasing ? Step.Release :
        _elapsed < KneelTime ? Step.Kneel :
        _elapsed < BringAt ? Step.TakeCuffs :
        _elapsed < ApplyTime ? Step.ApplyCuffs : Step.Hold;

    /// <summary>Cặp còng đang ở trên tay phải (đã lấy khỏi thắt lưng).</summary>
    public bool HoldingCuffs => IsActive && !_releasing && _prop != null && _elapsed >= GrabAt;

    public static TeammateCuffingMotion Of(NPCWeaponHolder holder)
    {
        if (holder == null) return null;
        return holder.TryGetComponent(out TeammateCuffingMotion m) ? m : holder.gameObject.AddComponent<TeammateCuffingMotion>();
    }

    private void Awake()
    {
        _animator = GetComponent<Animator>();
        _npc = GetComponent<NPC>();
        _holder = GetComponent<NPCWeaponHolder>();
        if (_animator == null || !_animator.isHuman) return;

        _hips = Bone(HumanBodyBones.Hips);
        _spine = Bone(HumanBodyBones.Spine);
        _chest = Bone(HumanBodyBones.Chest);
        if (_chest == null) _chest = _spine;
        _left = new Arm { Upper = Bone(HumanBodyBones.LeftUpperArm), Fore = Bone(HumanBodyBones.LeftLowerArm), Hand = Bone(HumanBodyBones.LeftHand) };
        _right = new Arm { Upper = Bone(HumanBodyBones.RightUpperArm), Fore = Bone(HumanBodyBones.RightLowerArm), Hand = Bone(HumanBodyBones.RightHand) };
        _palmTip = Bone(HumanBodyBones.RightMiddleProximal);
        _prop = _hips != null ? _hips.Find("BackHandcuff") : null;
        _backRifle = _chest != null ? _chest.Find(BackRifleName) : null;
        if (_prop == null) return;
        foreach (MeshFilter mf in _prop.GetComponentsInChildren<MeshFilter>(true))
            _foldedParts.Add((mf.transform, mf.transform.localPosition, mf.transform.localRotation));
    }

    private Transform Bone(HumanBodyBones bone) => _animator.GetBoneTransform(bone);

    /// <summary>Tìm trục dài và trục mỏng của cặp còng (theo mesh, trong toạ độ local của _prop).</summary>
    private void MeasureProp()
    {
        Bounds b = default;
        bool any = false;
        foreach (MeshFilter mf in _prop.GetComponentsInChildren<MeshFilter>())
        {
            if (mf.sharedMesh == null) continue;
            Bounds mb = mf.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 c = mb.center + Vector3.Scale(mb.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 p = _prop.InverseTransformPoint(mf.transform.TransformPoint(c));
                if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                else b.Encapsulate(p);
            }
        }
        if (!any) return;
        Vector3 size = b.size;
        int longI = 0, thinI = 0;
        for (int i = 1; i < 3; i++)
        {
            if (size[i] > size[longI]) longI = i;
            if (size[i] < size[thinI]) thinI = i;
        }
        if (longI == thinI) thinI = (longI + 1) % 3;
        _propLong = Vector3.zero; _propLong[longI] = 1f;
        _propThin = Vector3.zero; _propThin[thinI] = 1f;
    }

    /// <summary>Hướng cặp còng khi đã vào cổ tay: trục dài theo đường nối hai cổ tay, lỗ vòng dọc theo cẳng tay người bị còng.</summary>
    private Quaternion CuffAim(CuffableBase s, Vector3 leftWrist, Vector3 rightWrist)
    {
        Vector3 line = rightWrist - leftWrist;
        if (line.sqrMagnitude < 1e-6f) line = s.transform.right;
        line.Normalize();

        Vector3 forearm = -s.transform.up;
        Animator sa = s.GetComponentInChildren<Animator>();
        if (sa != null && sa.isHuman)
        {
            Transform lf = sa.GetBoneTransform(HumanBodyBones.LeftLowerArm), rf = sa.GetBoneTransform(HumanBodyBones.RightLowerArm);
            if (lf != null && rf != null) forearm = (s.LeftWrist.position - lf.position) + (s.RightWrist.position - rf.position);
        }
        Vector3 axis = Vector3.ProjectOnPlane(forearm, line);
        if (axis.sqrMagnitude < 1e-6f) axis = Vector3.ProjectOnPlane(-Vector3.up, line);
        axis.Normalize();

        // Dựng cùng một chuẩn (right = trục dài, up = trục mỏng) cho thế giới và cho model còng.
        Quaternion world = Quaternion.LookRotation(Vector3.Cross(line, axis), axis);
        Quaternion model = Quaternion.LookRotation(Vector3.Cross(_propLong, _propThin), _propThin);
        return world * Quaternion.Inverse(model);
    }

    public void Begin(CuffableBase subject)
    {
        if (_animator == null || _spine == null || subject == null) return;
        Abort();
        _subject = subject;
        _elapsed = _releaseElapsed = _lean = 0f;
        _releasing = _slung = false;
        _left.Weight = _right.Weight = 0f;
        if (_prop != null)
        {
            _propLocalPos = _prop.localPosition;
            _propLocalRot = _prop.localRotation;
            Unfold(1f); // đo lúc duỗi phẳng, đúng dáng khi khoá vào cổ tay
            MeasureProp();
            Unfold(0f);
        }
        _bringU = 0f;
        _cuffMid = BeltPoint();
        _cuffAimRot = _prop != null ? _prop.rotation : Quaternion.identity;
        // Không camera nào nhìn thì Animator không ghi xương: góc cúi người sẽ cộng dồn qua từng frame.
        _culling = _animator.cullingMode;
        _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        IsActive = true;
    }

    /// <summary>Còng đã khoá trên tay người kia: thu tay về, xong thì lấy lại súng.</summary>
    public void Release()
    {
        if (!IsActive || _releasing) return;
        _releasing = true;
        _releaseElapsed = 0f;
        ReturnProp();
    }

    public void Abort()
    {
        if (!IsActive) return;
        IsActive = false;
        _subject = null;
        ReturnProp();
        if (_holder != null) _holder.Unstow();
        if (_animator != null && (_npc == null || !_npc.IsDead)) _animator.cullingMode = _culling;
    }

    private void OnDisable() => Abort();

    private void LateUpdate()
    {
        if (!IsActive) return;
        if (_npc != null && _npc.IsDead) { Abort(); return; }

        float dt = Time.deltaTime;
        if (_releasing)
        {
            _releaseElapsed += dt;
            if (_releaseElapsed >= ReleaseTime) { Abort(); return; }
        }
        else _elapsed += dt;

        if (!_slung && _elapsed >= SlingAt) SlingWeapon();
        UpdateTargets(dt);

        _spine.rotation = Quaternion.AngleAxis(_lean, transform.right) * _spine.rotation;
        Solve(_left);
        Solve(_right);

        if (HoldingCuffs)
        {
            Vector3 palm = _palmTip != null ? Vector3.Lerp(_right.Hand.position, _palmTip.position, 0.8f) : _right.Hand.position;
            // Tay phải nắm GIỮA cặp còng; càng gần cổ tay thì tâm cặp còng càng khớp điểm giữa hai cổ tay, nằm ngang hai cổ tay.
            Unfold(_bringU);
            _prop.position = Vector3.Lerp(palm, _cuffMid, _bringU);
            _prop.rotation = Quaternion.Slerp(_prop.parent.rotation * _propLocalRot, _cuffAimRot, _bringU);
        }
    }

    private void UpdateTargets(float dt)
    {
        Transform t = transform;
        float lean = 0f, leftWeight = 0f, rightWeight = 0f;
        CuffableBase s = _subject;

        if (!_releasing && s != null && s.LeftWrist != null && s.RightWrist != null)
        {
            // Hơi lùi về phía mình: bàn tay nắm quanh cổ tay chứ không lún vào trong.
            Vector3 back = -s.transform.forward * 0.04f;
            Vector3 leftWrist = s.LeftWrist.position + back, rightWrist = s.RightWrist.position + back;
            // Tay phải cầm giữa cặp còng: đưa tới điểm giữa hai cổ tay; tay trái đỡ ở cổ tay trái.
            _cuffMid = (leftWrist + rightWrist) * 0.5f;
            _cuffAimRot = CuffAim(s, leftWrist, rightWrist);

            if (_elapsed >= BringAt)
            {
                leftWeight = rightWeight = 1f;
                _left.Target = leftWrist;
                _left.Pole = -t.right - t.up * 0.6f;
                // Tay phải đi vòng qua bên hông, không xuyên qua người.
                float u = Mathf.SmoothStep(0f, 1f, (_elapsed - BringAt) / (ApplyTime - BringAt));
                _bringU = u;
                Vector3 from = BeltPoint();
                Vector3 side = _right.Upper.position + t.right * 0.3f - t.up * 0.3f;
                _right.Target = Vector3.Lerp(Vector3.Lerp(from, side, u), Vector3.Lerp(side, _cuffMid, u), u);
                _right.Pole = Vector3.Slerp((t.right - t.forward).normalized, (t.right - t.up * 0.6f).normalized, u);

                // Chưa với tới thì cúi thêm.
                float reach = Length(_right) * 0.95f;
                float shortBy = Mathf.Max(Vector3.Distance(_right.Upper.position, _cuffMid),
                    Vector3.Distance(_left.Upper.position, leftWrist)) - reach;
                lean = Mathf.Clamp(_lean + shortBy * 150f, 0f, MaxLean);
            }
            else if (_elapsed >= KneelTime)
            {
                rightWeight = 1f;
                _right.Target = BeltPoint();
                _right.Pole = t.right - t.forward;
            }
        }
        else
        {
            lean = 0f;
        }

        float armStep = dt / (_releasing ? ReleaseTime : 0.4f);
        _left.Weight = Mathf.MoveTowards(_left.Weight, leftWeight, armStep);
        _right.Weight = Mathf.MoveTowards(_right.Weight, rightWeight, armStep);
        _lean = Mathf.MoveTowards(_lean, lean, 90f * dt);
    }

    /// <summary>Chỗ cặp còng trên thắt lưng sau (lúc đã cầm lên tay thì vẫn là chỗ đó).</summary>
    private Vector3 BeltPoint()
    {
        if (_prop == null) return _hips.position - transform.forward * 0.18f;
        return _prop.parent.TransformPoint(_propLocalPos);
    }

    private void SlingWeapon()
    {
        _slung = true;
        if (_holder == null || !_holder.HasWeapon) return;

        // Điểm đeo căn sẵn trong prefab: súng nằm chéo, áp sát lưng, nòng chúc xuống bên trái, chừa bên phải cho tay lấy còng.
        if (_backRifle == null)
        {
            Debug.LogWarning($"[{name}] Thiếu điểm {BackRifleName} trên xương ngực: chạy Tools/VR SWAT/NPC/Place Gear.", this);
            return;
        }
        _holder.Stow(_chest, _backRifle.position, _backRifle.rotation);
    }

    private void ReturnProp()
    {
        if (_prop == null) return;
        _prop.localPosition = _propLocalPos;
        _prop.localRotation = _propLocalRot;
        Unfold(0f);
    }

    /// <summary>0 = gập ôm lưng (đang đeo), 1 = duỗi phẳng (khoá vào cổ tay).</summary>
    private void Unfold(float t)
    {
        foreach ((Transform part, Vector3 pos, Quaternion rot) in _foldedParts)
        {
            part.localPosition = Vector3.Lerp(pos, Vector3.zero, t);
            part.localRotation = Quaternion.Slerp(rot, Quaternion.identity, t);
        }
    }

    private static float Length(in Arm a) =>
        Vector3.Distance(a.Upper.position, a.Fore.position) + Vector3.Distance(a.Fore.position, a.Hand.position);

    /// <summary>IK 2 xương, khuỷu tay chĩa theo Pole để không bị bẻ ngược.</summary>
    private static void Solve(in Arm a)
    {
        if (a.Weight <= 0f || a.Upper == null || a.Fore == null || a.Hand == null) return;
        float w = Mathf.SmoothStep(0f, 1f, a.Weight);

        Vector3 shoulder = a.Upper.position;
        float upper = Vector3.Distance(shoulder, a.Fore.position);
        float fore = Vector3.Distance(a.Fore.position, a.Hand.position);
        Vector3 target = Vector3.Lerp(a.Hand.position, a.Target, w);
        Vector3 to = target - shoulder;
        float d = Mathf.Clamp(to.magnitude, Mathf.Abs(upper - fore) + 0.001f, upper + fore - 0.001f);
        Vector3 dir = to.normalized;

        Vector3 animPole = Vector3.ProjectOnPlane(a.Fore.position - shoulder, dir).normalized;
        Vector3 wantPole = Vector3.ProjectOnPlane(a.Pole, dir).normalized;
        Vector3 pole = Vector3.Slerp(animPole, wantPole, w);

        float cos = Mathf.Clamp((upper * upper + d * d - fore * fore) / (2f * upper * d), -1f, 1f);
        Vector3 elbow = shoulder + dir * (upper * cos) + pole * (upper * Mathf.Sqrt(1f - cos * cos));

        a.Upper.rotation = Quaternion.FromToRotation(a.Fore.position - shoulder, elbow - shoulder) * a.Upper.rotation;
        a.Fore.rotation = Quaternion.FromToRotation(a.Hand.position - a.Fore.position, shoulder + dir * d - a.Fore.position) * a.Fore.rotation;
    }
}
