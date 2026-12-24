using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Hitbox nhận đạn theo từng xương (đầu, thân, tay, bàn tay, chân, bàn chân) của NPC còn sống.
///
/// Capsule gốc của NPC (bán kính 0.3 m) vẫn lo di chuyển và giữ chỗ. Tay chân, đầu thò ra ngoài nó thì đạn bay xuyên qua,
/// nên mỗi đoạn xương có thêm một capsule nhỏ là con của xương đó (tự đi theo anim). Kích thước lấy từ NPCBullet.BodyParts,
/// cộng Padding cho quần áo, giáp.
///
/// Hitbox chỉ để tia đạn chạm vào, không được ảnh hưởng thứ khác:
/// - Layer NPCHitbox, va chạm với mọi layer đều tắt (Physics Settings + excludeLayers).
/// - Các tia dò của NPC (tầm nhìn, đường bắn, tránh tường, sàn...) dùng <see cref="SolidLayers"/> nên không thấy hitbox.
/// - Rigidbody KHÔNG kinematic nhưng khoá cứng: PlayerBodyCollision và HeldItemWallBlocker quét mọi layer, chỉ bỏ qua vật có
///   Rigidbody động. Đổi sang kinematic là tay NPC đẩy người chơi và chặn súng người chơi đang cầm.
/// Chết thì xoá (NPCRagdoll.Begin): ragdoll tự dựng collider của nó trên xương.
/// NPCAgentBase tự gắn component này.
/// </summary>
[DisallowMultipleComponent]
public class NPCHitboxes : MonoBehaviour
{
    public const string LayerName = "NPCHitbox";

    private const float Padding = 0.02f; // m, cộng vào bán kính (quần áo, giáp)

    private static int s_Layer = -2; // -2 = chưa tra, -1 = project không có layer này

    /// <summary>Tắt để so sánh trong test (mặc định bật): NPC sinh sau đó chỉ nhận đạn qua capsule gốc.</summary>
    public static bool Enabled = true;

    private const float FitInterval = 1f; // giây

    private readonly List<CapsuleCollider> _boxes = new();
    private readonly List<int> _segments = new(); // _boxes[k] là phần thân thứ mấy
    private Animator _anim;
    private float _nextFit;

    /// <summary>Các hitbox đang có (rỗng khi đã chết / rig không phải humanoid).</summary>
    public IReadOnlyList<CapsuleCollider> Boxes => _boxes;

    /// <summary>Layer của hitbox, -1 nếu project chưa có.</summary>
    public static int Layer
    {
        get
        {
            if (s_Layer == -2) s_Layer = LayerMask.NameToLayer(LayerName);
            return s_Layer;
        }
    }

    /// <summary>Mask chỉ gồm layer hitbox (0 nếu chưa có layer).</summary>
    public static int LayerBit => Layer >= 0 ? 1 << Layer : 0;

    /// <summary>Physics.DefaultRaycastLayers trừ hitbox: dùng cho mọi tia dò không phải đạn.</summary>
    public static int SolidLayers => Physics.DefaultRaycastLayers & ~LayerBit;

    // Tắt domain reload khi vào Play: tra lại layer mỗi lần chạy.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => s_Layer = -2;

    public static void Ensure(GameObject go)
    {
        if (go != null && !go.TryGetComponent(out NPCHitboxes _)) go.AddComponent<NPCHitboxes>();
    }

    /// <summary>NPC chết: bỏ hết hitbox.</summary>
    public static void Remove(GameObject go)
    {
        if (go != null && go.TryGetComponent(out NPCHitboxes h)) h.Clear();
    }

    public static bool IsHitbox(Collider c) => c != null && Layer >= 0 && c.gameObject.layer == Layer;

    /// <summary>Xương mà collider thuộc về: hitbox thì là xương cha của nó, còn lại là chính nó.</summary>
    public static Transform BoneOf(Collider c) => IsHitbox(c) ? c.transform.parent : c.transform;

    private void Awake()
    {
        if (!Enabled) return;
        if (Layer < 0)
        {
            Debug.LogWarning($"[NPCHitboxes] Project chưa có layer '{LayerName}': NPC chỉ nhận đạn qua capsule gốc.", this);
            return;
        }
        Animator anim = GetComponentInChildren<Animator>();
        if (anim == null || !anim.isHuman) return;

        _anim = anim;
        for (int i = 0; i <= NPCBullet.BodyParts.Length; i++)
            if (TryGetSegment(i, out Transform bone, out Vector3 a, out Vector3 b, out float r)) Add(i, bone, a, b, r);
        _nextFit = Time.time + Random.value * FitInterval; // các NPC không canh cùng một frame
    }

    /// <summary>Phần thân thứ i trong NPCBullet.BodyParts, phần cuối cùng là đầu.</summary>
    private bool TryGetSegment(int i, out Transform bone, out Vector3 a, out Vector3 b, out float radius)
    {
        if (i == NPCBullet.BodyParts.Length)
        {
            radius = NPCBullet.HeadRadius;
            return NPCBullet.TryGetHead(_anim, out bone, out a, out b);
        }
        radius = NPCBullet.BodyParts[i].r;
        return NPCBullet.TryGetPart(_anim, NPCBullet.BodyParts[i], out bone, out a, out b);
    }

    /// <summary>
    /// Canh lại hitbox theo xương mỗi giây: vật lý ghi ngược vị trí Rigidbody vào transform nên sai số cộng dồn, và anim có
    /// thể kéo giãn xương vài phần trăm so với lúc dựng.
    /// </summary>
    private void LateUpdate()
    {
        if (_boxes.Count == 0 || Time.time < _nextFit) return;
        _nextFit = Time.time + FitInterval;
        for (int k = 0; k < _boxes.Count; k++)
            if (_boxes[k] != null && TryGetSegment(_segments[k], out _, out Vector3 a, out Vector3 b, out float r)) Fit(_boxes[k], a, b, r);
    }

    private static void Fit(CapsuleCollider c, Vector3 a, Vector3 b, float radius)
    {
        Transform t = c.transform;
        Vector3 along = b - a;
        t.SetPositionAndRotation((a + b) * 0.5f, along.sqrMagnitude > 1e-8f ? Quaternion.LookRotation(along) : t.parent.rotation);
        float s = Mathf.Max(1e-4f, t.lossyScale.x); // bù scale của model
        float r = (radius + Padding) / s, h = (along.magnitude + (radius + Padding) * 2f) / s; // cộng hai đầu tròn
        // Gán lại là PhysX dựng lại hình: chỉ gán khi đổi đáng kể.
        if (Mathf.Abs(c.radius - r) * s > 0.001f) c.radius = r;
        if (Mathf.Abs(c.height - h) * s > 0.001f) c.height = h;
    }

    private void Add(int segment, Transform bone, Vector3 a, Vector3 b, float radius)
    {
        var go = new GameObject("Hitbox_" + bone.name) { layer = Layer };
        go.transform.SetParent(bone, false);

        var rb = go.AddComponent<Rigidbody>();
        rb.useGravity = false;
        rb.constraints = RigidbodyConstraints.FreezeAll;
        rb.sleepThreshold = 1000f; // không bao giờ cần mô phỏng

        var c = go.AddComponent<CapsuleCollider>();
        c.direction = 2; // trục Z, dọc theo xương
        c.excludeLayers = ~0;
        Fit(c, a, b, radius);
        _boxes.Add(c);
        _segments.Add(segment);
    }

    private void Clear()
    {
        foreach (CapsuleCollider c in _boxes)
        {
            if (c == null) continue;
            c.enabled = false; // Destroy chỉ chạy cuối frame
            Destroy(c.gameObject);
        }
        _boxes.Clear();
        _segments.Clear();
    }
}
