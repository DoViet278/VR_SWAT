using UnityEngine;

/// <summary>
/// Ghim bàn chân xuống sàn lúc ĐỨNG, QUAY TẠI CHỖ và đoạn cuối trước khi dừng: bàn chân đang chạm đất (theo pose của anim)
/// thì giữ nguyên vị trí và hướng trên sàn bằng IK 2 khúc, dù thân xoay / anim chuyển tiếp kéo nó đi. Anim nhấc chân lên
/// thì nhả ra; lệch quá xa mà anim không nhấc thì tự nhấc chân bước lại chỗ đúng (mỗi lần một chân).
///
/// Đang đi đều thì không ghim: NPCLocomotion đã dời thân theo bàn chân trụ. Đang bước xoay (NPCStepTurn) thì component đó tự
/// đặt chân. Đang ngồi / quỳ / chết cũng không ghim. Chạy sau NPCLocomotion và NPCStepTurn trong LateUpdate.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(60)]
public class NPCFootPin : MonoBehaviour
{
    private const float ContactHeight = 0.036f; // điểm chạm cao hơn mức đất của nó dưới ngần này (m) = đang chạm đất
    private const float ReleaseHeight = 0.045f; // cao hơn ngần này = anim đã nhấc chân
    private const float GroundRise = 0.04f;     // mức đất đo được nâng dần (m/s) để theo kịp khi đổi anim
    private const float MaxOffset = 0.16f;      // chân lệch khỏi pose quá ngần này (m) thì bước lại
    private const float MaxYaw = 30f;           // hoặc xoắn quá ngần này (độ)
    private const float HardLimit = 2.6f;       // lệch quá ngần này lần giới hạn thì bước ngay, không chờ chân kia
    private const float RestOffset = 0.05f;     // đứng yên lâu: lệch hơn mức này thì bước về tư thế chuẩn
    private const float RestYaw = 15f;
    private const float RestDelay = 0.5f;
    private const float StepTime = 0.22f;
    private const float StepLift = 0.06f;
    private const float FreeBlend = 12f;        // chân đang nhấc: về pose gốc nhanh dần (1/giây)
    private const float SnapDistance = 0.05f;   // chân đang hiện nhảy quá ngần này (m, cộng SnapSpeed) trong một frame là pose bị đổi đột ngột
    private const float GroundedSlack = 0.005f; // chân đã chạm đất từ frame trước (vừa dừng chạy để xoay người...): không được trôi
    private const float SnapSpeed = 6f;         // nhanh hơn chân vung bình thường (m/s)
    private const float MaxSnap = 0.45f;        // xa hơn nữa là NPC bị dời chỗ, không phải nhảy chân
    private const float MaxSpeed = 0.75f;       // thân đi nhanh hơn ngần này (m/s) thì không ghim

    private enum State { Free, Pinned, Stepping }

    private class Foot
    {
        public Transform Upper, Lower, Ankle, Toe;
        public State State;
        public bool OnToe;              // điểm chạm đang dùng: mũi chân (true) / cổ chân
        public Vector3 PinPoint;        // điểm chạm giữ ở đây (world, chỉ dùng x z)
        public float PinYaw;
        public Vector3 Offset;          // đang dịch bàn chân khỏi pose bao nhiêu (world, ngang)
        public float Yaw;               // đang xoay bàn chân khỏi pose bao nhiêu (độ)
        public float AnkleGround = float.MaxValue, ToeGround = float.MaxValue;
        public float StepStart, RestSince, Lift;
        public bool HasShown;           // frame trước bàn chân hiện ở đâu
        public bool WasGrounded;        // frame trước đang chạm đất
        public Vector3 ShownAnkle, ShownToe;
        public float ShownYaw;
        public float Height;            // pose gốc đang nhấc bàn chân này cao bao nhiêu so với sàn (m)
    }

    private Animator _animator;
    private NPCLocomotion _locomotion;
    private NPCStepTurn _stepTurn;
    private NPCAgentBase _agent;
    private Renderer[] _renderers;
    private Foot[] _feet;

    /// <summary>Trạng thái một bàn chân (0 = trái, 1 = phải), để chẩn đoán.</summary>
    public string Describe(int foot) => _feet == null ? "-"
        : $"{_feet[foot].State} lệch {_feet[foot].Offset.magnitude * 100f:0} cm, xoắn {_feet[foot].Yaw:0}°, nhấc {_feet[foot].Lift * 100f:0.0} cm, pose cao {_feet[foot].Height * 100f:0.0} cm";

    /// <summary>Bàn chân (0 = trái, 1 = phải) đang được nhấc lên để bước lại.</summary>
    public bool IsLifted(int foot) => _feet != null && _feet[foot].Lift > 0.01f;

    /// <summary>Số lần đã giữ lại một cú nhảy chân (test / debug).</summary>
    public int SnapCount { get; private set; }

    /// <summary>Số lần tự nhấc chân bước lại (test / debug).</summary>
    public int StepCount { get; private set; }

    public static NPCFootPin Of(GameObject go) => go.TryGetComponent(out NPCFootPin p) ? p : go.AddComponent<NPCFootPin>();

    private void Awake()
    {
        _animator = GetComponentInChildren<Animator>();
        _locomotion = GetComponent<NPCLocomotion>();
        _agent = GetComponent<NPCAgentBase>();
        _renderers = GetComponentsInChildren<SkinnedMeshRenderer>();
        if (_animator == null || !_animator.isHuman) return;
        _feet = new[]
        {
            MakeFoot(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes),
            MakeFoot(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes),
        };
        foreach (Foot f in _feet)
            if (f.Upper == null || f.Lower == null || f.Ankle == null || f.Toe == null) _feet = null;
    }

    private Foot MakeFoot(HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones ankle, HumanBodyBones toe) => new()
    {
        Upper = _animator.GetBoneTransform(upper),
        Lower = _animator.GetBoneTransform(lower),
        Ankle = _animator.GetBoneTransform(ankle),
        Toe = _animator.GetBoneTransform(toe),
    };

    private void OnDisable() => ResetFeet();

    private void ResetFeet()
    {
        if (_feet == null) return;
        foreach (Foot f in _feet)
        {
            f.State = State.Free;
            f.Offset = Vector3.zero;
            f.Yaw = f.Lift = 0f;
            f.HasShown = f.WasGrounded = false;
        }
    }

    private void LateUpdate()
    {
        // Không ai nhìn thấy thì Animator không ghi lại xương: bỏ qua, kẻo đọc lại pose đã chỉnh của frame trước.
        if (_feet == null || Time.deltaTime <= 0f) return;
        if (!PoseIsWritten())
        {
            foreach (Foot f in _feet) f.HasShown = f.WasGrounded = false;
            return;
        }
        if (_agent != null && _agent.IsDead)
        {
            ResetFeet();
            return;
        }
        if (_stepTurn == null) TryGetComponent(out _stepTurn);
        bool standing = Standing();
        // Đang đi đều (thân được dời theo bàn chân trụ) / đang bước xoay: chân đã đứng yên sẵn, không ghim thêm.
        bool mayPin = standing && !_locomotion.FootLocked && _locomotion.CurrentSpeed < MaxSpeed
                      && !(_stepTurn != null && _stepTurn.IsStepping);
        for (int i = 0; i < 2; i++) Solve(_feet[i], _feet[1 - i], mayPin, standing);
        foreach (Foot f in _feet)
        {
            f.ShownAnkle = f.Ankle.position;
            f.ShownToe = f.Toe.position;
            f.ShownYaw = YawOf(f.ShownToe - f.ShownAnkle);
            f.HasShown = true;
            f.WasGrounded = f.Height < ContactHeight && f.Lift < 0.01f;
        }
    }

    private bool Standing() =>
        _locomotion != null && _locomotion.isActiveAndEnabled && !_locomotion.IsCrouched
        && (_agent == null || (!_agent.IsDead && !_agent.IsSurrendered));

    private void Solve(Foot f, Foot other, bool mayPin, bool standing)
    {
        float dt = Time.deltaTime, rootY = transform.position.y;
        Vector3 ankle = f.Ankle.position, toe = f.Toe.position;
        float ankleY = ankle.y - rootY, toeY = toe.y - rootY;
        f.AnkleGround = Mathf.Max(NPCGrounding.AnkleOnFloor, Mathf.Min(f.AnkleGround + GroundRise * dt, ankleY));
        f.ToeGround = Mathf.Max(NPCGrounding.ToeOnFloor, Mathf.Min(f.ToeGround + GroundRise * dt, toeY));
        float ankleHeight = Mathf.Max(0f, ankleY - f.AnkleGround), toeHeight = Mathf.Max(0f, toeY - f.ToeGround);
        bool onToe = toeHeight < ankleHeight - 0.005f;
        float height = f.Height = Mathf.Min(ankleHeight, toeHeight);
        float poseYaw = YawOf(toe - ankle);

        if (!mayPin && f.State != State.Free) Release(f);

        // Gót nhấc, dồn lên mũi chân (hoặc ngược lại): đổi điểm chạm mà bàn chân đang hiện không nhúc nhích.
        // Đang bước lại thì giữ nguyên điểm chạm tới hết bước.
        if (onToe != f.OnToe && f.State != State.Stepping) SwitchContact(f, onToe, ankle, toe);
        Vector3 contact = f.OnToe ? toe : ankle;
        if (f.State == State.Free && standing) AbsorbSnap(f, contact, poseYaw, mayPin && f.WasGrounded ? GroundedSlack : SnapDistance + SnapSpeed * dt);

        switch (f.State)
        {
            case State.Pinned:
                if (height > ReleaseHeight) { Release(f); break; }
                f.Offset = Flat(f.PinPoint - contact);
                f.Yaw = Mathf.DeltaAngle(poseYaw, f.PinYaw);
                f.Lift = Mathf.Max(0f, f.Lift - StepLift * 4f / StepTime * dt); // vừa bước xong: hạ nốt xuống sàn

                float strain = Mathf.Max(f.Offset.magnitude / MaxOffset, Mathf.Abs(f.Yaw) / MaxYaw);
                bool resting = f.Offset.magnitude > RestOffset || Mathf.Abs(f.Yaw) > RestYaw;
                if (!resting || _locomotion.IsTurning || _animator.IsInTransition(0)) f.RestSince = Time.time;
                bool wantsStep = strain > 1f || Time.time - f.RestSince > RestDelay;
                if (wantsStep && (other.State != State.Stepping || strain > HardLimit)) StartStep(f);
                break;

            case State.Stepping:
                // Nhấc tại chỗ -> đưa sang chỗ của pose -> giữ chỗ mới trên sàn rồi mới hạ xuống: lúc sát đất chân không trôi.
                float t = (Time.time - f.StepStart) / StepTime;
                float move = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.2f, 0.8f, t));
                f.Offset = Flat(f.PinPoint - contact) * (1f - move);
                f.Yaw = Mathf.DeltaAngle(poseYaw, f.PinYaw) * (1f - move);
                f.Lift = Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI) * StepLift;
                if (t >= 0.8f) Pin(f, contact, poseYaw);
                break;
        }

        if (f.State == State.Free)
        {
            // Chân còn chạm đất thì giữ nguyên độ lệch (kéo về lúc này là trượt), nhấc lên rồi mới đưa dần về pose gốc.
            if (height > ContactHeight || !standing)
            {
                float keep = Mathf.Exp(-FreeBlend * dt);
                f.Offset *= keep;
                f.Yaw *= keep;
            }
            f.Lift = 0f;
            if (mayPin && height < ContactHeight) Pin(f, contact, poseYaw);
        }

        if (f.Offset.sqrMagnitude < 1e-8f && Mathf.Abs(f.Yaw) < 0.05f && f.Lift < 1e-4f) return;
        Vector3 pivot = f.OnToe ? toe : ankle;
        Quaternion turn = Quaternion.AngleAxis(f.Yaw, Vector3.up);
        Vector3 target = pivot + turn * (ankle - pivot) + f.Offset + Vector3.up * f.Lift;
        SolveLeg(f, target, turn * f.Ankle.rotation);
    }

    /// <summary>
    /// Pose đổi đột ngột (bước xoay bị huỷ giữa chừng, anim bị ngắt) làm bàn chân nhảy sang chỗ khác trong một frame: giữ nó ở
    /// chỗ đang hiện, rồi nhấc lên bước về pose như lúc bị lệch.
    /// </summary>
    private void AbsorbSnap(Foot f, Vector3 contact, float poseYaw, float allowed)
    {
        if (!f.HasShown || _locomotion.CurrentSpeed >= MaxSpeed) return;
        Vector3 jump = Flat((f.OnToe ? f.ShownToe : f.ShownAnkle) - (contact + f.Offset));
        float far = jump.magnitude;
        if (far <= allowed || far > MaxSnap) return;
        f.Offset += jump;
        f.Yaw = Mathf.DeltaAngle(poseYaw, f.ShownYaw);
        SnapCount++;
    }

    /// <summary>Đổi điểm chạm (gót / mũi): tính lại độ dịch quanh điểm mới sao cho bàn chân vẫn hiện đúng chỗ cũ.</summary>
    private static void SwitchContact(Foot f, bool onToe, Vector3 ankle, Vector3 toe)
    {
        Vector3 oldPoint = f.OnToe ? toe : ankle, newPoint = onToe ? toe : ankle;
        Vector3 Move(Vector3 pin, float yaw) => Flat(pin + Quaternion.AngleAxis(yaw, Vector3.up) * (newPoint - oldPoint));
        // PinPoint: chỗ điểm cũ đang được giữ -> chỗ của điểm mới trên cùng bàn chân đó.
        f.PinPoint = Move(f.PinPoint, f.Yaw);
        f.Offset = Move(oldPoint + f.Offset, f.Yaw) - Flat(newPoint);
        f.OnToe = onToe;
    }

    private static void Pin(Foot f, Vector3 contact, float poseYaw)
    {
        f.State = State.Pinned;
        f.PinPoint = contact + f.Offset;
        f.PinYaw = poseYaw + f.Yaw;
        f.RestSince = Time.time;
    }

    private static void Release(Foot f) => f.State = State.Free;

    private void StartStep(Foot f)
    {
        f.State = State.Stepping;
        f.StepStart = Time.time;
        StepCount++;
    }

    /// <summary>IK 2 khúc: đưa cổ chân tới target, gối vẫn gập theo hướng của pose.</summary>
    private static void SolveLeg(Foot f, Vector3 target, Quaternion footRotation)
    {
        Vector3 hip = f.Upper.position, knee = f.Lower.position, ankle = f.Ankle.position;
        float a = Vector3.Distance(hip, knee), b = Vector3.Distance(knee, ankle);
        Vector3 toTarget = target - hip;
        float d = Mathf.Clamp(toTarget.magnitude, Mathf.Abs(a - b) + 0.001f, a + b - 0.001f);

        // Gập / duỗi gối cho đủ dài, quay quanh trục gập hiện tại.
        Vector3 axis = Vector3.Cross(hip - knee, ankle - knee);
        if (axis.sqrMagnitude < 1e-8f) axis = f.Lower.right;
        float now = Vector3.Angle(hip - knee, ankle - knee);
        float want = Mathf.Acos(Mathf.Clamp((a * a + b * b - d * d) / (2f * a * b), -1f, 1f)) * Mathf.Rad2Deg;
        f.Lower.rotation = Quaternion.AngleAxis(want - now, axis.normalized) * f.Lower.rotation;

        // Quay cả chân quanh hông cho cổ chân chỉ về target.
        f.Upper.rotation = Quaternion.FromToRotation(f.Ankle.position - hip, toTarget) * f.Upper.rotation;
        f.Ankle.rotation = footRotation;
    }

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
    private static float YawOf(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;

    private bool PoseIsWritten()
    {
        if (_animator.cullingMode == AnimatorCullingMode.AlwaysAnimate) return true;
        foreach (Renderer r in _renderers)
            if (r != null && r.isVisible) return true;
        return false;
    }
}
