using UnityEngine;

/// <summary>
/// Tiếng bước chân của người chơi VR: đi được một sải (đo theo đầu, nên tính cả đẩy cần lẫn đi thật trong phòng) là một bước.
/// - Báo cho NPCHearing: nghi phạm đứng gần nghe thấy thì quay lại đi xem. Đi khom hoặc đẩy cần nhẹ thì rất khó nghe.
/// - Nghiêng người, lắc đầu, nhích rất chậm, dịch chuyển tức thời (teleport) không tính là bước.
/// Âm lượng, khoảng nghe: NPCFootstepSet. NPCWorldListener tự gắn component này lên người chơi khi vào màn.
/// </summary>
[DisallowMultipleComponent]
public class PlayerFootsteps : MonoBehaviour
{
    private const float QuietStride = 0.55f, Stride = 0.75f, RunStride = 1.1f; // m
    private const float MaxStepTime = 1.25f;  // giây: chưa đi hết một sải trong ngần này là đang nhích, đo lại từ đầu
    private const float QuietSpeed = 1.2f;    // m/s: chậm hơn là rón rén
    private const float RunSpeed = 3.2f;      // m/s (đi thường của người chơi: 2.5)
    private const float JumpDistance = 0.6f;  // m trong một frame: teleport

    private CrouchDetector _crouch;
    private SwatPlayerHealth _health;
    private AudioSource _source;
    private bool _hasAnchor;
    private Vector3 _anchor, _last;
    private float _anchorTime;

    /// <summary>Số bước đã đi (test / debug).</summary>
    public int StepCount { get; private set; }

    public FootstepGait LastGait { get; private set; }

    /// <summary>Gắn lên người chơi nếu chưa có.</summary>
    public static void Ensure(SwatPlayerHealth player)
    {
        if (player != null && !player.TryGetComponent(out PlayerFootsteps _)) player.gameObject.AddComponent<PlayerFootsteps>();
    }

    private void Awake()
    {
        _crouch = GetComponent<CrouchDetector>();
        _health = GetComponent<SwatPlayerHealth>();
    }

    private void OnDisable() => _hasAnchor = false;

    private void LateUpdate()
    {
        Transform head = PlayerRig.Head;
        if (Time.deltaTime <= 0f || head == null || (_health != null && _health.IsDead))
        {
            _hasAnchor = false;
            return;
        }
        Vector3 now = head.position;
        now.y = transform.position.y; // mặt sàn của rig
        bool jumped = _hasAnchor && Vector3.Distance(now, _last) > JumpDistance;
        _last = now;
        if (!_hasAnchor || jumped || Time.time - _anchorTime > MaxStepTime)
        {
            SetAnchor(now);
            return;
        }

        Vector3 d = now - _anchor;
        d.y = 0f;
        float distance = d.magnitude;
        if (distance < QuietStride) return;
        FootstepGait gait = Gait(distance / Mathf.Max(0.01f, Time.time - _anchorTime));
        if (distance < StrideOf(gait)) return;
        SetAnchor(now);
        Step(now, gait);
    }

    private void SetAnchor(Vector3 point)
    {
        _hasAnchor = true;
        _anchor = point;
        _anchorTime = Time.time;
    }

    private FootstepGait Gait(float speed)
    {
        if (speed < QuietSpeed || (_crouch != null && _crouch.IsCrouching)) return FootstepGait.Quiet;
        return speed > RunSpeed ? FootstepGait.Run : FootstepGait.Walk;
    }

    private static float StrideOf(FootstepGait gait) =>
        gait == FootstepGait.Run ? RunStride : gait == FootstepGait.Quiet ? QuietStride : Stride;

    private void Step(Vector3 point, FootstepGait gait)
    {
        StepCount++;
        LastGait = gait;
        NPCFootstepSet set = NPCFootstepSet.Instance;
        if (_source == null) _source = set.CreateSource(transform);
        set.Play(_source, point, gait, set.PlayerVolume);
        NPCHearing.Report(point, set.Of(gait).HearingRadius, NoiseType.Footstep, gameObject);
    }
}
