using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Transformers;

/// <summary>
/// Chặn vật đang cầm (súng) lại ở tường / bàn trong khi vẫn để Movement Type = Instantaneous.
///
/// Vì sao cần: Instantaneous gán thẳng transform theo tay mỗi frame nên rất mượt, nhưng bỏ qua vật
/// lý hoàn toàn -> súng xuyên tường. Velocity Tracking thì bị chặn nhưng luôn trễ một bước physics
/// so với tay, đi lại là súng giật. Component này giữ cái mượt của Instantaneous và tự làm phần
/// "bị chặn".
///
/// Cách làm: đây là một Grab Transformer chạy SAU XRGeneralGrabTransformer. XRI tính xong tư thế
/// súng cần tới (bám theo tay), rồi tới lượt component này sửa lại tư thế đó trước khi XRI gán vào
/// transform:
/// - Chia quãng từ tư thế hiện tại tới tư thế đích thành nhiều bước nhỏ (cả dịch lẫn xoay), để
///   vung tay nhanh cũng không nhảy vọt qua tường mỏng.
/// - Ở mỗi bước dùng Physics.ComputePenetration giữa collider của súng và collider xung quanh.
///   Lún vào là đẩy súng ra theo hướng ngắn nhất rồi dừng ở đó. Vì đẩy ra theo pháp tuyến nên
///   tì súng vào tường rồi kéo ngang thì súng trượt dọc tường chứ không kẹt cứng.
/// - Súng tách khỏi tay quá <see cref="maxSeparation"/> (người chơi đi vòng qua, teleport) thì nhảy
///   thẳng về tay, kẻo súng kẹt lại sau tường mãi mãi.
///
/// Không chặn bởi: collider của người chơi (mọi thứ dưới XR Origin), collider của chính vật này,
/// trigger, và (tuỳ chọn) Rigidbody động - mấy vật đó để súng đẩy đi như bình thường.
///
/// Gun.cs tự thêm component này nếu prefab chưa có, nên không cần gắn tay từng khẩu. Gắn sẵn trên
/// prefab khi muốn chỉnh thông số riêng cho một khẩu.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(XRGrabInteractable))]
public class HeldItemWallBlocker : XRBaseGrabTransformer
{
    [Tooltip("Layer nào được phép chặn vật đang cầm.")]
    [SerializeField] private LayerMask blockingLayers = ~0;

    [Tooltip("Bật: vật có Rigidbody động (chai, hộp, ghế...) không chặn súng mà bị súng đẩy đi.\n" +
             "Tắt: mọi collider đều chặn súng.")]
    [SerializeField] private bool ignoreDynamicRigidbodies = true;

    [Tooltip("Khe hở giữ lại giữa súng và tường sau khi đẩy ra (m). Lớn hơn 0 một chút để bước " +
             "sau không tính là lún ngay.")]
    [SerializeField] private float skinWidth = 0.002f;

    [Tooltip("Độ dài tối đa của một bước kiểm tra (m). Nhỏ hơn bề dày tường mỏng nhất trong scene.")]
    [SerializeField] private float maxStepDistance = 0.03f;

    [Tooltip("Góc xoay tối đa của một bước kiểm tra (độ).")]
    [SerializeField] private float maxStepAngle = 10f;

    [Tooltip("Số bước tối đa mỗi frame. Vung tay quá nhanh thì bước to hơn thay vì tốn thêm CPU.")]
    [SerializeField] private int maxSteps = 12;

    [Tooltip("Số lần đẩy ra tối đa ở một bước (đẩy ra khỏi một mặt có thể lún vào mặt kế bên, " +
             "ví dụ ở góc tường).")]
    [SerializeField] private int depenetrationIterations = 3;

    [Tooltip("Súng bị giữ lại xa tay hơn mức này (m) thì nhảy thẳng về tay. Phải nhỏ hơn Weld Max " +
             "Distance của PhysicsHands (0.5) để bàn tay vẫn dính theo súng trong lúc bị chặn.")]
    [SerializeField] private float maxSeparation = 0.4f;

    private const int MaxOverlaps = 64;

    private readonly Collider[] overlapBuffer = new Collider[MaxOverlaps];
    private readonly List<Collider> candidates = new List<Collider>();
    private readonly List<Collider> ownColliders = new List<Collider>();
    private readonly List<Pose> ownLocalPoses = new List<Pose>();

    private XRGrabInteractable grabInteractable;
    private Transform playerRoot;

    // Bounds của toàn bộ collider vật này, trong toạ độ local của nó. Dùng cho truy vấn overlap.
    private Vector3 localBoundsCenter;
    private float boundsRadius;

    /// <summary>Frame vừa rồi súng có bị chặn lại không (để chỗ khác đọc, ví dụ haptic).</summary>
    public bool IsBlocked { get; private set; }

    // Tự đăng ký thủ công trong Start để chắc chắn chạy SAU transformer mặc định.
    protected override RegistrationMode registrationMode => RegistrationMode.None;

    private void Awake()
    {
        grabInteractable = GetComponent<XRGrabInteractable>();
    }

    protected override void Start()
    {
        // Không gọi base.Start(): nó đăng ký theo registrationMode (None), còn ở đây cần đặt đúng thứ
        // tự. Nếu chỉ có mỗi transformer này thì XRI sẽ không tự thêm XRGeneralGrabTransformer nữa
        // (danh sách không rỗng) và súng sẽ không bám tay -> phải tự thêm và xếp nó lên đầu.
        if (grabInteractable == null)
            return;

        if (!TryGetComponent(out XRGeneralGrabTransformer general))
            general = gameObject.AddComponent<XRGeneralGrabTransformer>();

        grabInteractable.MoveSingleGrabTransformerTo(general, 0);
        grabInteractable.MoveMultipleGrabTransformerTo(general, 0);
        // Đưa transformer này về cuối danh sách. MoveTo nhận vị trí sau khi đã gỡ khỏi danh sách,
        // nên nếu đã có sẵn trong đó thì vị trí cuối là count - 1.
        var registered = new List<IXRGrabTransformer>();
        grabInteractable.GetSingleGrabTransformers(registered);
        grabInteractable.MoveSingleGrabTransformerTo(this,
            registered.Count - (registered.Contains(this) ? 1 : 0));
        grabInteractable.GetMultipleGrabTransformers(registered);
        grabInteractable.MoveMultipleGrabTransformerTo(this,
            registered.Count - (registered.Contains(this) ? 1 : 0));

        if (grabInteractable.movementType != XRBaseInteractable.MovementType.Instantaneous)
        {
            Debug.LogWarning(
                $"{name}: {nameof(HeldItemWallBlocker)} được thiết kế cho Movement Type = Instantaneous " +
                $"(đang là {grabInteractable.movementType}).", this);
        }
    }

    public override void OnGrab(XRGrabInteractable interactable)
    {
        base.OnGrab(interactable);

        XROrigin origin = FindFirstObjectByType<XROrigin>();
        playerRoot = origin != null
            ? (origin.Origin != null ? origin.Origin.transform : origin.transform)
            : null;

        CacheOwnColliders();
        IsBlocked = false;
    }

    public override void Process(XRGrabInteractable interactable,
        XRInteractionUpdateOrder.UpdatePhase updatePhase, ref Pose targetPose, ref Vector3 localScale)
    {
        if (!interactable.isSelected || ownColliders.Count == 0)
            return;

        if (updatePhase != XRInteractionUpdateOrder.UpdatePhase.Dynamic &&
            updatePhase != XRInteractionUpdateOrder.UpdatePhase.OnBeforeRender)
            return;

        Transform t = interactable.transform;
        Pose from = new Pose(t.position, t.rotation);
        Pose desired = targetPose;

        RefreshLocalPoses(from);

        // Bị kéo quá xa (đi vòng qua tường, teleport): nhảy về tay, chỉ đẩy ra nếu đang lún.
        if ((desired.position - from.position).sqrMagnitude > maxSeparation * maxSeparation)
        {
            GatherCandidates(desired, desired);
            IsBlocked = Depenetrate(ref desired);
            targetPose = desired;
            return;
        }

        GatherCandidates(from, desired);

        if (candidates.Count == 0)
        {
            IsBlocked = false;
            return;
        }

        float distance = Vector3.Distance(from.position, desired.position);
        float angle = Quaternion.Angle(from.rotation, desired.rotation);
        int steps = Mathf.Max(
            Mathf.CeilToInt(distance / Mathf.Max(0.001f, maxStepDistance)),
            Mathf.CeilToInt(angle / Mathf.Max(0.1f, maxStepAngle)));
        steps = Mathf.Clamp(steps, 1, Mathf.Max(1, maxSteps));

        Pose result = from;
        bool blocked = false;

        for (int i = 1; i <= steps; i++)
        {
            float k = (float)i / steps;
            Pose step = new Pose(
                Vector3.Lerp(from.position, desired.position, k),
                Quaternion.Slerp(from.rotation, desired.rotation, k));

            if (Depenetrate(ref step))
            {
                result = step;
                blocked = true;
                break;
            }

            result = step;
        }

        IsBlocked = blocked;
        targetPose = result;
    }

    private void CacheOwnColliders()
    {
        ownColliders.Clear();

        foreach (Collider c in GetComponentsInChildren<Collider>(true))
        {
            if (c.isTrigger || !c.enabled)
                continue;

            // Chỉ collider thuộc Rigidbody của chính vật này. Băng đạn cắm trong súng có Rigidbody
            // riêng thì không tính (nó không đi theo súng qua transform này).
            if (c.attachedRigidbody != null && c.attachedRigidbody.transform != transform)
                continue;

            ownColliders.Add(c);
        }

        // Bounds local: gom bounds thế giới rồi đổi về local, đủ chính xác cho truy vấn overlap.
        bool hasBounds = false;
        Bounds local = default;

        foreach (Collider c in ownColliders)
        {
            Bounds b = c.bounds;
            Vector3 min = b.min, max = b.max;

            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 p = new Vector3(
                    (corner & 1) == 0 ? min.x : max.x,
                    (corner & 2) == 0 ? min.y : max.y,
                    (corner & 4) == 0 ? min.z : max.z);
                Vector3 lp = transform.InverseTransformPoint(p);

                if (!hasBounds)
                {
                    local = new Bounds(lp, Vector3.zero);
                    hasBounds = true;
                }
                else
                {
                    local.Encapsulate(lp);
                }
            }
        }

        localBoundsCenter = local.center;
        // InverseTransformPoint đã chia cho scale, nhân lại để ra bán kính thế giới.
        Vector3 scale = transform.lossyScale;
        float maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
        boundsRadius = local.extents.magnitude * maxScale;
    }

    // Tư thế từng collider so với gốc vật. Tính lại mỗi frame vì có phần động (khoá nòng, bơm).
    private void RefreshLocalPoses(Pose root)
    {
        ownLocalPoses.Clear();
        Quaternion inv = Quaternion.Inverse(root.rotation);

        foreach (Collider c in ownColliders)
        {
            Transform ct = c.transform;
            ownLocalPoses.Add(new Pose(inv * (ct.position - root.position), inv * ct.rotation));
        }
    }

    // Gom collider có thể chặn trong vùng bao cả tư thế đầu và cuối, một lần cho cả frame.
    private void GatherCandidates(Pose a, Pose b)
    {
        candidates.Clear();

        Vector3 ca = a.position + a.rotation * localBoundsCenter;
        Vector3 cb = b.position + b.rotation * localBoundsCenter;
        Vector3 center = (ca + cb) * 0.5f;
        float radius = boundsRadius + Vector3.Distance(ca, cb) * 0.5f + skinWidth;

        int count = Physics.OverlapSphereNonAlloc(center, radius, overlapBuffer, blockingLayers,
            QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            Collider other = overlapBuffer[i];

            if (other == null || other.isTrigger || !other.enabled)
                continue;

            if (other.transform.IsChildOf(transform))
                continue;

            if (playerRoot != null && other.transform.IsChildOf(playerRoot))
                continue;

            if (other is CharacterController)
                continue;

            Rigidbody body = other.attachedRigidbody;

            if (ignoreDynamicRigidbodies && body != null && !body.isKinematic)
                continue;

            // Vật đang được cầm trên tay kia (băng đạn, lựu đạn...) cũng không chặn.
            if (body != null && body.TryGetComponent(out XRGrabInteractable otherGrab) && otherGrab.isSelected)
                continue;

            candidates.Add(other);
        }
    }

    // Đẩy tư thế ra khỏi mọi collider đang lún. Trả về true nếu có lún.
    private bool Depenetrate(ref Pose pose)
    {
        bool penetrated = false;

        for (int iteration = 0; iteration < depenetrationIterations; iteration++)
        {
            bool anyThisPass = false;

            for (int i = 0; i < ownColliders.Count; i++)
            {
                Collider own = ownColliders[i];
                Pose lp = ownLocalPoses[i];
                Vector3 ownPos = pose.position + pose.rotation * lp.position;
                Quaternion ownRot = pose.rotation * lp.rotation;

                foreach (Collider other in candidates)
                {
                    Transform ot = other.transform;

                    if (!Physics.ComputePenetration(own, ownPos, ownRot, other, ot.position, ot.rotation,
                            out Vector3 direction, out float depth))
                        continue;

                    Vector3 push = direction * (depth + skinWidth);
                    pose.position += push;
                    ownPos += push;
                    anyThisPass = true;
                    penetrated = true;
                }
            }

            if (!anyThisPass)
                break;
        }

        return penetrated;
    }
}
