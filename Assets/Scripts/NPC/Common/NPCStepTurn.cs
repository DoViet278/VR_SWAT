using UnityEngine;

/// <summary>
/// Xoay người tại chỗ bằng BƯỚC CHÂN, cho những tư thế không có clip quay (quỳ giơ tay, quỳ bị còng, co người sợ,
/// đứng chỉnh góc nhỏ): thân xoay theo từng nhịp, hai chân lần lượt nhấc lên đặt sang hướng mới, chân kia giữ nguyên
/// trên sàn, nên không bị xoay trượt.
///
/// Gọi <see cref="Face"/> mỗi frame khi muốn quay; component tự gắn khi cần (<see cref="Of"/>). Chân được chỉnh trong
/// LateUpdate, đè lên pose của anim đang phát.
/// </summary>
[DisallowMultipleComponent]
public class NPCStepTurn : MonoBehaviour
{
    private const float MaxStep = 60f;       // độ mỗi nhịp
    private const float MinDuration = 0.35f; // giây mỗi nhịp
    private const float Lift = 0.06f;        // chân bước nhấc cao (m)
    private const float Rest = 0.08f;        // nghỉ giữa hai nhịp (giây)

    private Animator _animator;
    private NPCAgentBase _agent;
    private Renderer[] _renderers;
    private Transform[][] _legs; // [trái, phải][đùi, cẳng chân, bàn chân]

    private float _startYaw, _delta, _time, _duration, _nextStepAt;
    private int _firstLeg;

    /// <summary>Đang bước dở một nhịp.</summary>
    public bool IsStepping { get; private set; }

    /// <summary>Số nhịp đã bắt đầu (test / debug).</summary>
    public int StepCount { get; private set; }

    public static NPCStepTurn Of(GameObject go) =>
        go.TryGetComponent(out NPCStepTurn turn) ? turn : go.AddComponent<NPCStepTurn>();

    private void Awake()
    {
        _agent = GetComponent<NPCAgentBase>();
        _animator = GetComponentInChildren<Animator>();
        _renderers = GetComponentsInChildren<SkinnedMeshRenderer>();
        if (_animator == null || !_animator.isHuman) return;
        _legs = new[]
        {
            Leg(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot),
            Leg(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot),
        };
    }

    private Transform[] Leg(HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones foot) =>
        new[] { _animator.GetBoneTransform(upper), _animator.GetBoneTransform(lower), _animator.GetBoneTransform(foot) };

    /// <summary>
    /// Quay mặt về hướng direction (world) bằng bước chân. Lệch dưới deadZone độ thì đứng yên. Nhịp đang bước dở không
    /// đổi hướng; hết nhịp mới tính nhịp tiếp theo.
    /// </summary>
    public void Face(Vector3 direction, float degreesPerSecond, float deadZone)
    {
        if (IsStepping || Time.time < _nextStepAt || degreesPerSecond <= 0f) return;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.01f) return;
        float angle = Vector3.SignedAngle(Vector3.ProjectOnPlane(transform.forward, Vector3.up), direction, Vector3.up);
        if (Mathf.Abs(angle) <= deadZone) return;

        _delta = Mathf.Clamp(angle, -MaxStep, MaxStep);
        _startYaw = transform.eulerAngles.y;
        _duration = Mathf.Max(MinDuration, Mathf.Abs(_delta) / degreesPerSecond);
        _firstLeg = _delta > 0f ? 1 : 0; // quay phải: bước chân phải trước
        _time = 0f;
        IsStepping = true;
        StepCount++;
    }

    /// <summary>Bỏ nhịp đang bước (bắt đầu đi, phát clip quay...).</summary>
    public void Cancel() => IsStepping = false;

    private void OnDisable() => IsStepping = false;

    private void Update()
    {
        if (!IsStepping) return;
        if (_agent != null && _agent.IsDead)
        {
            IsStepping = false;
            return;
        }
        _time += Time.deltaTime / _duration;
        Vector3 euler = transform.eulerAngles;
        euler.y = _startYaw + _delta * Mathf.SmoothStep(0f, 1f, _time);
        transform.eulerAngles = euler;
        if (_time < 1f) return;
        IsStepping = false;
        _nextStepAt = Time.time + Rest;
    }

    private void LateUpdate()
    {
        // Không ai nhìn thấy thì Animator không ghi lại xương: đừng chỉnh, kẻo cộng dồn qua từng frame.
        if (!IsStepping || _legs == null || !PoseIsWritten()) return;

        float bodyYaw = _delta * Mathf.SmoothStep(0f, 1f, _time);
        for (int i = 0; i < 2; i++)
        {
            // Chân đầu bước trong nửa đầu, chân sau trong nửa sau (gối lên nhau một chút cho liền).
            float swing = i == _firstLeg ? Mathf.InverseLerp(0f, 0.55f, _time) : Mathf.InverseLerp(0.45f, 1f, _time);
            // Nhấc lên trước rồi mới đưa đi, tới chỗ mới đặt xuống: lúc sát đất không quét ngang.
            float legYaw = _delta * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.88f, swing));
            PlaceLeg(_legs[i], Quaternion.AngleAxis(legYaw - bodyYaw, Vector3.up), Mathf.Sin(swing * Mathf.PI) * Lift);
        }
    }

    /// <summary>Đặt chân về chỗ nó sẽ đứng nếu thân đang quay theo hướng của riêng chân đó (offset so với thân).</summary>
    private void PlaceLeg(Transform[] leg, Quaternion offset, float lift)
    {
        Transform upper = leg[0], lower = leg[1], foot = leg[2];
        if (upper == null || lower == null || foot == null) return;

        Vector3 pivot = transform.position;
        Vector3 up = Vector3.up * lift;
        Vector3 knee = pivot + offset * (lower.position - pivot) + up;
        Vector3 ankle = pivot + offset * (foot.position - pivot) + up;
        Quaternion footRotation = offset * foot.rotation;

        upper.rotation = Quaternion.FromToRotation(lower.position - upper.position, knee - upper.position) * upper.rotation;
        lower.rotation = Quaternion.FromToRotation(foot.position - lower.position, ankle - lower.position) * lower.rotation;
        foot.rotation = footRotation;
    }

    private bool PoseIsWritten()
    {
        if (_animator.cullingMode == AnimatorCullingMode.AlwaysAnimate) return true;
        foreach (Renderer r in _renderers)
            if (r != null && r.isVisible) return true;
        return false;
    }
}
