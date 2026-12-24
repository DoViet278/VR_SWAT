using UnityEngine;

/// <summary>
/// Tiếng bước chân của NPC (nghi phạm, đồng đội, con tin).
/// - Đang được camera thấy: mỗi lần chân trụ đổi trái / phải (NPCLocomotion.PlantedPoint) là một bước, khớp với hoạt ảnh.
/// - Không ai thấy (Animator không cập nhật xương): đếm theo quãng đường đã đi.
/// - Đứng yên, đã chết, đầu hàng: không có tiếng. Bị dời chỗ đột ngột cũng không tính là bước.
/// - Ai làm nghi phạm cảnh giác (NPCAgentBase.FootstepsAlertSuspects: đồng đội) thì báo thêm cho NPCHearing. Nghi phạm và con
///   tin chỉ có tiếng, không báo, để nghi phạm khỏi đi xem bước chân của chính đồng bọn.
/// Âm lượng, khoảng nghe: NPCFootstepSet. NPCAgentBase tự gắn component này.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(70)] // sau NPCLocomotion, NPCFootPin: chân trụ và vị trí thân của frame này đã xong
public class NPCFootsteps : MonoBehaviour
{
    private const float MinSpeed = 0.25f;       // m/s: chậm hơn là đang nhích / dừng lại
    private const float MinTravel = 0.5f;       // phần sải: chân trụ nhấp nháy hai bên thì không tính thêm bước
    private const float JumpDistance = 0.8f;    // m trong một frame: bị dời chỗ
    private const float QuietStride = 0.5f, WalkStride = 0.56f, RunStride = 0.8f; // m mỗi bước (đo từ clip đi, chạy)
    private const float FeetMemory = 1f;        // giây: chân vừa đổi trong khoảng này thì tin theo chân

    private NPCAgentBase _agent;
    private NPCLocomotion _locomotion;
    private Animator _animator;
    private Renderer[] _renderers;
    private AudioSource _source;
    private Vector3 _lastPosition;
    private float _travel;
    private int _side = -1;
    private float _lastSideChange = float.NegativeInfinity;

    /// <summary>Số bước đã phát (test / debug).</summary>
    public int StepCount { get; private set; }

    /// <summary>Số bước bắt được từ chân trụ của hoạt ảnh, còn lại là đếm theo quãng đường (test / debug).</summary>
    public int FootStepCount { get; private set; }

    public FootstepGait LastGait { get; private set; }

    public static void Ensure(GameObject go)
    {
        if (go != null && !go.TryGetComponent(out NPCFootsteps _)) go.AddComponent<NPCFootsteps>();
    }

    private void Awake()
    {
        _agent = GetComponent<NPCAgentBase>();
        _locomotion = GetComponent<NPCLocomotion>();
        _animator = GetComponentInChildren<Animator>();
        _renderers = GetComponentsInChildren<SkinnedMeshRenderer>();
    }

    private void OnEnable() => Restart();

    private void Restart()
    {
        _lastPosition = transform.position;
        _travel = 0f;
        _side = -1;
    }

    private void LateUpdate()
    {
        if (Time.deltaTime <= 0f || _locomotion == null) return;
        Vector3 d = transform.position - _lastPosition;
        _lastPosition = transform.position;
        d.y = 0f;
        float moved = d.magnitude;
        if (moved > JumpDistance || !_locomotion.isActiveAndEnabled || _locomotion.CurrentSpeed < MinSpeed
            || (_agent != null && (_agent.IsDead || _agent.IsSurrendered)))
        {
            Restart();
            return;
        }
        _travel += moved;

        // Không ai thấy thì xương không theo hoạt ảnh nữa, chân trụ đo được là sai.
        int planted = PoseIsWritten() ? _locomotion.PlantedPoint : -1;
        int side = planted < 0 ? -1 : planted % 2;
        bool swapped = side >= 0 && _side >= 0 && side != _side;
        if (swapped) _lastSideChange = Time.time;
        _side = side;

        FootstepGait gait = Gait();
        bool feetKnown = Time.time - _lastSideChange < FeetMemory;
        bool byFoot = swapped && _travel >= StrideOf(gait) * MinTravel;
        // Đang đo được chân thì quãng đường chỉ là chốt chặn khi lỡ một lần đổi chân.
        if (!byFoot && _travel < StrideOf(gait) * (feetKnown ? 1.6f : 1f)) return;
        if (byFoot) FootStepCount++;
        Step(gait);
    }

    private bool PoseIsWritten()
    {
        if (_animator == null) return false;
        if (_animator.cullingMode == AnimatorCullingMode.AlwaysAnimate) return true;
        foreach (Renderer r in _renderers)
            if (r != null && r.isVisible) return true;
        return false;
    }

    private FootstepGait Gait()
    {
        if (_locomotion.IsCrouched) return FootstepGait.Quiet;
        return _locomotion.CurrentSpeed > (_locomotion.WalkSpeed + _locomotion.RunSpeed) * 0.5f ? FootstepGait.Run : FootstepGait.Walk;
    }

    private static float StrideOf(FootstepGait gait) =>
        gait == FootstepGait.Run ? RunStride : gait == FootstepGait.Quiet ? QuietStride : WalkStride;

    private void Step(FootstepGait gait)
    {
        _travel = 0f;
        StepCount++;
        LastGait = gait;
        NPCFootstepSet set = NPCFootstepSet.Instance;
        if (_source == null) _source = set.CreateSource(transform);
        set.Play(_source, transform.position, gait);
        if (_agent != null && _agent.FootstepsAlertSuspects)
            NPCHearing.Report(transform.position, set.Of(gait).HearingRadius, NoiseType.Footstep, gameObject);
    }
}
