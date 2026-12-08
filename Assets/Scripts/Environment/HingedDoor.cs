using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Cửa bản lề. Chạy hoàn toàn bằng vật lý (HingeJoint) nên:
/// - đẩy bằng physics hands, húc vai, bắn vào đều làm cửa động;
/// - đạp / nổ phá được khoá (<see cref="Breach(float)"/>);
/// - AI hoặc script nhiệm vụ mở được bằng <see cref="Open"/>.
///
/// Phân biệt CHỐT (latch) và KHOÁ (lock):
/// - Chốt: cửa đang cài, nắm tay nắm là nhả chốt ra ngay. Mô phỏng bằng isKinematic = true nên
///   cửa đứng im tuyệt đối: không rung, đụng hay bắn vào không làm nó hé ra.
/// - Khoá: nắm tay nắm cũng không nhả chốt được. Phải Unlock() (có chìa) hoặc phá cửa.
///
/// Yêu cầu khi dựng: object cửa phải được author ở TRẠNG THÁI ĐÓNG, vì mốc 0 độ của HingeJoint
/// chính là pose lúc joint được tạo. Dùng Tools &gt; VR SWAT &gt; Environment Setup để dựng cho nhanh.
/// </summary>
[RequireComponent(typeof(Rigidbody), typeof(HingeJoint))]
public class HingedDoor : MonoBehaviour, IOpenable
{
    [Header("Danh tính")]
    [Tooltip("Tên hiện lên UI gợi ý. Để trống sẽ lấy tên GameObject.")]
    [SerializeField] private string displayName;

    [Header("Chốt / Khoá")]
    [Tooltip("Vào màn là đã cài chốt.")]
    [SerializeField] private bool startLatched = true;
    [Tooltip("Vào màn là đã khoá. Khoá thì nắm tay nắm cũng không nhả chốt được.")]
    [SerializeField] private bool startLocked;
    [Tooltip("Tự cài chốt lại khi về sát vị trí đóng và đã đứng yên.")]
    [SerializeField] private bool autoLatch = true;
    [Tooltip("Tốc độ dưới mức này mới tự cài chốt, để cửa đang đập không bị khựng giữa đà.")]
    [SerializeField] private float autoLatchSpeed = 0.6f;

    [Header("Ngưỡng đóng / mở")]
    [Tooltip("OpenAmount dưới mức này coi như đã đóng.")]
    [Range(0f, 0.5f)] [SerializeField] private float closedThreshold = 0.02f;
    [Tooltip("OpenAmount trên mức này coi như đã mở - dùng để bắn sự kiện và cho AI biết đi qua được.")]
    [Range(0.05f, 1f)] [SerializeField] private float openThreshold = 0.25f;

    [Header("Bản lề")]
    [Tooltip("Góc mở hết (độ). Dấu quyết định chiều mở: +90 mở một chiều, -90 mở chiều ngược lại.")]
    [SerializeField] private float openAngle = 95f;
    [Tooltip("Cửa đẩy được cả hai chiều (cửa thông phòng, cửa quán bar).")]
    [SerializeField] private bool swingBothWays;
    [Tooltip("Khoảng cách góc (độ) mà solver bắt đầu phanh trước giới hạn. Lớn hơn = ít vọt qua giới hạn.")]
    [SerializeField] private float limitContactDistance = 2f;

    [Header("Điểm đẩy / đạp cửa")]
    [Tooltip("Điểm xa bản lề nhất, thường là chỗ tay nắm. Để trống sẽ lấy tâm collider của cửa.")]
    [SerializeField] private Transform pushAnchor;

    [Header("Mở bằng script (AI, nhiệm vụ)")]
    [Tooltip("Sai số OpenAmount để coi như đã tới đích và tắt lực đẩy.")]
    [SerializeField] private float driveTolerance = 0.02f;
    [Tooltip("Tốc độ mở tối đa (độ/giây).")]
    [SerializeField] private float driveSpeed = 140f;
    [Tooltip("Hệ số bám góc đích. Cao = tới đích nhanh nhưng dễ vọt.")]
    [SerializeField] private float driveGain = 4f;
    [Tooltip("Lực motor (N·m). Phải lớn hơn ma sát và trọng lượng cửa.")]
    [SerializeField] private float driveForce = 300f;

    [Header("Tự đóng (door closer)")]
    [Tooltip("Cửa có lò xo tự kéo về vị trí đóng.")]
    [SerializeField] private bool useCloser;
    [SerializeField] private float closerSpring = 10f;
    [SerializeField] private float closerDamper = 3f;

    [Header("Phá cửa (breach)")]
    [Tooltip("Xung lực tối thiểu (kg·m/s) để phá được khoá. Đạp cửa cỡ 8-15, nổ thì lớn hơn nhiều.")]
    [SerializeField] private float breachImpulse = 10f;
    [Tooltip("Vật nặng đập vào cửa cũng phá được khoá (lựu đạn, ghế ném vào, người húc).")]
    [SerializeField] private bool breachOnHeavyImpact = true;
    [SerializeField] private AudioClip breachClip;

    [Header("Đóng sầm")]
    [Tooltip("Tốc độ góc (độ/giây) trở lên khi về tới vị trí đóng thì tính là đóng sầm.")]
    [SerializeField] private float slamSpeed = 170f;
    [Tooltip("Đóng sầm là chốt cài luôn, không nảy ra lại.")]
    [SerializeField] private bool latchOnSlam = true;
    [SerializeField] private AudioClip slamClip;

    [Header("Âm thanh")]
    [SerializeField] private AudioSource audioSource;
    [Tooltip("Tiếng chốt cài vào.")]
    [SerializeField] private AudioClip latchClip;
    [Tooltip("Tiếng nhả chốt.")]
    [SerializeField] private AudioClip unlatchClip;
    [Tooltip("Tiếng lắc ổ khoá khi thử mở cửa đang khoá.")]
    [SerializeField] private AudioClip lockedRattleClip;

    [Header("Rung tay")]
    [SerializeField] private EnvironmentHaptics.Pulse unlatchPulse =
        new EnvironmentHaptics.Pulse { amplitude = 0.45f, duration = 0.04f, frequency = 180f };
    [SerializeField] private EnvironmentHaptics.Pulse lockedPulse =
        new EnvironmentHaptics.Pulse { amplitude = 0.2f, duration = 0.06f, frequency = 70f };

    [Header("Sự kiện")]
    public UnityEvent OnOpened;
    public UnityEvent OnClosed;
    public UnityEvent OnLatched;
    public UnityEvent OnUnlatched;
    public UnityEvent OnLocked;
    public UnityEvent OnUnlocked;
    [Tooltip("Thử mở nhưng đang khoá. Dùng để báo cho AI trong phòng biết có người ngoài cửa.")]
    public UnityEvent OnLockedRattle;
    [Tooltip("Khoá đã bị phá.")]
    public UnityEvent OnBreached;
    public UnityEvent OnSlammed;

    private Rigidbody body;
    private HingeJoint hinge;
    private Collider bodyCollider;
    private Quaternion closedLocalRotation;
    private Vector3 hingeAxisInParent;
    private bool latched;
    private bool locked;
    private int holdCount;
    private bool driving;
    private float driveTarget;
    private bool wasOpen;
    private bool wasClosed;

    public string DisplayName => string.IsNullOrEmpty(displayName) ? name : displayName;
    public bool IsLocked => locked;
    public bool IsLatched => latched;
    public bool CanInteract => !locked;

    /// <summary>Đang có bàn tay nào nắm giữ (DoorHandle báo lên).</summary>
    public bool IsHeld => holdCount > 0;

    /// <summary>Đang được script đẩy về một độ mở đặt trước.</summary>
    public bool IsDriving => driving;

    public Rigidbody Body => body;
    public HingeJoint Hinge => hinge;

    /// <summary>Góc cửa hiện tại so với lúc đóng (độ). Dấu theo chiều quay quanh trục bản lề.</summary>
    public float CurrentAngle
    {
        get
        {
            Quaternion delta = transform.localRotation * Quaternion.Inverse(closedLocalRotation);
            delta.ToAngleAxis(out float angle, out Vector3 axis);

            if (axis.sqrMagnitude < 1e-6f || float.IsNaN(axis.x) || float.IsInfinity(axis.x))
                return 0f;

            if (angle > 180f)
                angle -= 360f;

            return Vector3.Dot(axis.normalized, hingeAxisInParent) < 0f ? -angle : angle;
        }
    }

    public float OpenAmount =>
        Mathf.Clamp01(Mathf.Abs(CurrentAngle) / Mathf.Max(1f, Mathf.Abs(openAngle)));

    public bool IsOpen => OpenAmount >= openThreshold;
    public bool IsClosed => OpenAmount <= closedThreshold;

    /// <summary>Điểm trên cửa dùng để đẩy / đạp, tính theo world space.</summary>
    public Vector3 PushWorldPoint
    {
        get
        {
            if (pushAnchor != null)
                return pushAnchor.position;

            return bodyCollider != null ? bodyCollider.bounds.center : transform.position;
        }
    }

    public Vector3 HingeWorldPoint => transform.TransformPoint(hinge.anchor);

    /// <summary>Hướng world mà <see cref="PushWorldPoint"/> đi khi cửa mở ra.</summary>
    public Vector3 OpenDirection
    {
        get
        {
            Vector3 axisWorld = transform.TransformDirection(hinge.axis).normalized;
            Vector3 arm = PushWorldPoint - HingeWorldPoint;

            // Vận tốc của một điểm khi quay quanh trục: v = omega x r.
            Vector3 tangent = Vector3.Cross(axisWorld, arm);

            if (tangent.sqrMagnitude < 1e-6f)
                return transform.forward;

            return (openAngle >= 0f ? tangent : -tangent).normalized;
        }
    }

    private void Awake()
    {
        body = GetComponent<Rigidbody>();
        hinge = GetComponent<HingeJoint>();
        bodyCollider = GetComponent<Collider>();

        if (audioSource == null)
            audioSource = GetComponent<AudioSource>();

        CacheClosedPose();
        ConfigureJoint();

        locked = startLocked;
        ApplyLatchState(startLatched, false, null);

        wasOpen = IsOpen;
        wasClosed = IsClosed;
    }

    private void FixedUpdate()
    {
        if (driving)
        {
            if (Mathf.Abs(OpenAmount - driveTarget) <= driveTolerance)
                StopDrive();
            else
                DriveTowards(driveTarget);
        }

        UpdateStateEvents();
    }

    private void UpdateStateEvents()
    {
        bool isOpen = IsOpen;
        bool isClosed = IsClosed;

        if (isOpen && !wasOpen)
            OnOpened?.Invoke();

        if (isClosed && !wasClosed)
        {
            OnClosed?.Invoke();
            OnReachedClosed();
        }

        wasOpen = isOpen;
        wasClosed = isClosed;

        if (autoLatch && !latched && isClosed && !IsHeld && !driving && IsSettled)
            Latch();
    }

    private bool IsSettled =>
        body == null ||
        (body.linearVelocity.magnitude <= autoLatchSpeed &&
         body.angularVelocity.magnitude <= autoLatchSpeed * 4f);

    // ------------------------------------------------------------------ Chốt / Khoá

    /// <summary>Cài chốt: cửa đứng im hoàn toàn cho tới khi được nhả chốt.</summary>
    public void Latch()
    {
        if (latched)
            return;

        ApplyLatchState(true, true, null);
    }

    /// <summary>Nhả chốt, bỏ qua trạng thái khoá. Dùng khi có chìa hoặc khi cửa bị phá.</summary>
    public void Unlatch()
    {
        Unlatch(null);
    }

    public void Unlatch(object interactorObject)
    {
        if (!latched)
            return;

        ApplyLatchState(false, true, interactorObject);
    }

    /// <summary>
    /// Thử nhả chốt bằng tay. Đang khoá thì không nhả được, chỉ lắc ổ khoá.
    /// DoorHandle gọi hàm này khi tay nắm quay tới ngưỡng.
    /// </summary>
    public bool TryUnlatch(object interactorObject)
    {
        if (locked)
        {
            Rattle(interactorObject);
            return false;
        }

        if (latched)
            Unlatch(interactorObject);

        return true;
    }

    private void ApplyLatchState(bool value, bool playFeedback, object interactorObject)
    {
        latched = value;

        if (value)
        {
            StopDrive();
            SnapToClosed();
        }

        if (body != null)
            body.isKinematic = value;

        if (!playFeedback)
            return;

        if (value)
        {
            PlayClip(latchClip);
            OnLatched?.Invoke();
        }
        else
        {
            PlayClip(unlatchClip);
            EnvironmentHaptics.Play(interactorObject, unlatchPulse);
            OnUnlatched?.Invoke();
        }
    }

    public void Lock()
    {
        if (locked)
            return;

        locked = true;

        if (IsClosed)
            Latch();

        OnLocked?.Invoke();
    }

    public void Unlock()
    {
        if (!locked)
            return;

        locked = false;
        OnUnlocked?.Invoke();
    }

    /// <summary>Phản hồi khi thử mở cửa đang khoá: lắc ổ khoá, rung tay, bắn sự kiện.</summary>
    public void Rattle(object interactorObject)
    {
        PlayClip(lockedRattleClip);
        EnvironmentHaptics.Play(interactorObject, lockedPulse);
        OnLockedRattle?.Invoke();
    }

    // ------------------------------------------------------- IEnvironmentInteractable

    public bool TryInteract(object interactorObject)
    {
        if (locked)
        {
            Rattle(interactorObject);
            return false;
        }

        if (latched)
        {
            Unlatch(interactorObject);
            Open();
            return true;
        }

        Toggle();
        return true;
    }

    // ------------------------------------------------------- Mở / đóng bằng script

    public void Open()
    {
        OpenTo(1f);
    }

    public void Close()
    {
        OpenTo(0f);
    }

    public void Toggle()
    {
        OpenTo(IsOpen ? 0f : 1f);
    }

    /// <summary>Đẩy cửa về một độ mở cho trước (0 = đóng, 1 = mở hết).</summary>
    public void OpenTo(float openAmount)
    {
        float target = Mathf.Clamp01(openAmount);

        if (locked && target > closedThreshold)
        {
            Rattle(null);
            return;
        }

        if (latched)
            Unlatch(null);

        driveTarget = target;
        driving = true;
    }

    /// <summary>Thôi đẩy, để vật lý tự lo. DoorHandle gọi khi người chơi nắm vào.</summary>
    public void StopDrive()
    {
        if (!driving)
            return;

        driving = false;
        hinge.useMotor = false;
    }

    // ------------------------------------------------------- Người chơi nắm giữ

    /// <summary>DoorHandle báo lên khi bắt đầu nắm: lệnh mở bằng script nhường cho tay người chơi.</summary>
    public void BeginHold()
    {
        holdCount++;
        StopDrive();
    }

    public void EndHold()
    {
        holdCount = Mathf.Max(0, holdCount - 1);
    }

    // ------------------------------------------------------------------ Joint

    /// <summary>Ghi lại pose lúc đóng. Gọi ở Awake, nên phải author cửa ở trạng thái ĐÓNG.</summary>
    private void CacheClosedPose()
    {
        closedLocalRotation = transform.localRotation;
        hingeAxisInParent = (closedLocalRotation * hinge.axis).normalized;
    }

    /// <summary>Đồng bộ joint theo thông số trên inspector (giới hạn góc, lò xo tự đóng).</summary>
    private void ConfigureJoint()
    {
        float span = Mathf.Abs(openAngle);
        JointLimits limits = hinge.limits;

        if (swingBothWays)
        {
            limits.min = -span;
            limits.max = span;
        }
        else if (openAngle >= 0f)
        {
            limits.min = 0f;
            limits.max = span;
        }
        else
        {
            limits.min = -span;
            limits.max = 0f;
        }

        limits.bounciness = 0f;
        limits.bounceMinVelocity = 0f;
        limits.contactDistance = Mathf.Max(0f, limitContactDistance);
        hinge.limits = limits;
        hinge.useLimits = true;

        JointSpring spring = hinge.spring;
        spring.spring = useCloser ? closerSpring : 0f;
        spring.damper = useCloser ? closerDamper : 0f;
        spring.targetPosition = 0f;
        hinge.spring = spring;
        hinge.useSpring = useCloser;

        hinge.useMotor = false;
    }

    /// <summary>Đưa về đúng pose đóng. Gọi khi cài chốt để không bị hở một khe nhỏ.</summary>
    private void SnapToClosed()
    {
        transform.localRotation = closedLocalRotation;
    }

    /// <summary>Đẩy về độ mở <paramref name="target"/>. Gọi mỗi FixedUpdate khi đang drive.</summary>
    private void DriveTowards(float target)
    {
        float targetAngle = openAngle * target;
        float error = targetAngle - CurrentAngle;

        JointMotor motor = hinge.motor;
        motor.targetVelocity = Mathf.Clamp(error * driveGain, -driveSpeed, driveSpeed);
        motor.force = driveForce;
        motor.freeSpin = false;
        hinge.motor = motor;
        hinge.useMotor = true;
    }

    /// <summary>Vừa về tới vị trí đóng: phát hiện đóng sầm.</summary>
    private void OnReachedClosed()
    {
        float speedDegrees = Body != null ? Body.angularVelocity.magnitude * Mathf.Rad2Deg : 0f;

        if (speedDegrees < slamSpeed)
            return;

        PlayClip(slamClip);
        OnSlammed?.Invoke();

        if (latchOnSlam)
            Latch();
    }

    private void PlayClip(AudioClip clip)
    {
        if (audioSource != null && clip != null)
            audioSource.PlayOneShot(clip);
    }

    // ------------------------------------------------------------------ Phá cửa

    /// <summary>Đạp cửa ở <see cref="PushWorldPoint"/> theo chiều mở.</summary>
    /// <param name="impulse">Xung lực (kg·m/s).</param>
    public bool Breach(float impulse)
    {
        return Breach(impulse, PushWorldPoint, OpenDirection);
    }

    /// <summary>
    /// Đạp / nổ / húc cửa. Nếu cửa đang khoá mà xung lực chưa đủ thì chỉ rung ổ khoá và trả về
    /// false. Đủ mạnh thì khoá bật, chốt nhả, và cửa nhận luôn xung lực đó.
    /// </summary>
    public bool Breach(float impulse, Vector3 worldPoint, Vector3 direction)
    {
        if (IsLocked)
        {
            if (impulse < breachImpulse)
            {
                Rattle(null);
                return false;
            }

            Unlock();
            PlayClip(breachClip);
            OnBreached?.Invoke();
        }

        // Unlatch trả isKinematic về false, phải gọi trước khi add lực.
        Unlatch();

        if (Body != null && !Body.isKinematic)
            Body.AddForceAtPosition(direction.normalized * impulse, worldPoint, ForceMode.Impulse);

        return true;
    }

    private void OnCollisionEnter(Collision collision)
    {
        // Chỉ xét khi cửa còn đang cài chốt: cửa đã mở thì vật lý tự lo.
        if (!breachOnHeavyImpact || !IsLatched || collision.contactCount == 0)
            return;

        float impulse = collision.impulse.magnitude;

        if (impulse < breachImpulse)
            return;

        // Đẩy tại điểm va chạm nhưng theo chiều bản lề cho phép, không theo normal va chạm:
        // dấu của normal trong cặp collider không ổn định, còn cửa thì chỉ mở được một chiều.
        Breach(impulse, collision.GetContact(0).point, OpenDirection);
    }
}
