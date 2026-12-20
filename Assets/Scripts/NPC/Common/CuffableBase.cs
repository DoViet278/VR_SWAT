using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using VRSwat.Restraints;

/// <summary>
/// Phần chung của việc còng tay một người đã đầu hàng (nghi phạm: NPCCuffable, con tin: HostageCuffable).
///
/// - Người bị còng quỳ giơ tay (Comply) và GIỮ NGUYÊN tư thế đó kể cả khi người chơi lại gần: không bao giờ chìa tay
///   ra trước. Chỉ khi thật sự bị còng (người chơi bắt đầu còng / đồng đội AI ra sau lưng còng) mới đưa 2 tay ra sau,
///   bằng chính tư thế của anim Cuffed (khuỷu tay đúng giải phẫu, không dùng IK).
/// - Người chơi đưa tay tới cổ tay, bấm nút còng (PlayerCuffInput > Enemy / Hostage Cuff Button, mặc định Grip)
///   và GIỮ CuffTime giây (giống giữ phím trong SWAT 4): người bị còng quay lưng, chuyển sang tư thế tay sau lưng
///   rồi NPCAgentBase.Restrain(): giữ anim Cuffed, hiện còng (nếu có prefab). Buông sớm thì giơ tay lại.
/// - Hoặc cầm cặp còng (Prefabs/Handcuff.prefab, có HandcuffTool), chĩa vào rồi bóp cò: HandcuffTool gọi
///   <see cref="CuffNow"/>. Đường này không cần giữ nút, và bật Force Surrender thì người chưa quỳ cũng bị ép đầu hàng
///   rồi còng luôn. Bật Turn Away When Cuffing và người chơi đứng gần thì quay lưng xong mới khoá còng.
///   Hai đường còng cùng hạ cánh ở CompleteCuff nên kết quả giống nhau.
/// - Đồng đội AI còng qua BeginAICuff / TickAICuff / CancelAICuff (tay chắp sau lưng).
///
/// Gắn lên object gốc (cùng NPC / Hostage). Script tự tạo điểm còng ở giữa 2 cổ tay. Animator Controller cần có state
/// Comply và Cuffed ở Base Layer.
/// Test không cần kính: đứng gần, giữ phím R. Hoặc tick "Test Cuffed Anim" để đầu hàng rồi bị còng ngay.
///
/// Lớp con chỉ khai báo phần khác nhau: nút còng (InputTarget), nhịp giật mình sau khi còng, việc làm thêm khi còng
/// xong (OnCuffed), cách khớp còng vào cổ tay (FitCuffs), và event CuffAnimFinished đúng kiểu (HandcuffTool nghe).
/// </summary>
public abstract class CuffableBase : MonoBehaviour
{
    /// <summary>Cổ tay nào làm cha của cặp còng đã khoá.</summary>
    public enum WristSide { Left, Right }

    [Header("Đưa tay ra sau")]
    [Tooltip("Người chơi (đầu) trong khoảng này mới còng được.")]
    [SerializeField] private float _presentDistance = 2.2f;
    [Tooltip("Thời gian chuyển giữa tư thế giơ tay và tay sau lưng (giây).")]
    [SerializeField] private float _blendTime = 0.5f;
    [Tooltip("Tốc độ quay người (độ/giây). 0 = không quay.")]
    [SerializeField] private float _turnSpeed = 90f;
    [Tooltip("Đầu hàng (kể cả đã bị còng) thì luôn quay mặt về phía người chơi, ở bất kỳ khoảng cách nào (trừ lúc đồng đội AI đang còng).")]
    [SerializeField] private bool _alwaysFacePlayer = true;
    [Tooltip("Trong lúc người chơi đang còng thì quay LƯNG lại phía người chơi, cho đúng " +
             "động tác còng tay ra sau lưng; còng xong thì quay mặt lại. Tắt thì luôn quay mặt về người chơi.")]
    [SerializeField] private bool _turnAwayWhenCuffing = true;
    [Tooltip("Còng bằng cặp còng cầm tay (bóp cò, CuffNow) khi người chơi đứng gần: chờ quay lưng xong rồi mới khoá " +
             "còng, nhưng chờ tối đa bấy nhiêu giây (người chơi đi vòng quanh liên tục thì vẫn còng).")]
    [SerializeField] private float _turnAwayTimeout = 4f;

    [Header("Còng")]
    [Tooltip("Giữ nút còng trên cổ tay bao lâu thì còng xong (giây).")]
    [SerializeField] private float _cuffTime = 1f;
    [Tooltip("Tay người chơi phải gần cổ tay trong khoảng này mới còng được (m).")]
    [SerializeField] private float _maxHandDistance = 0.45f;
    [Tooltip("Model còng gắn vào cổ tay sau khi còng xong (bản HandcuffWorn, không cầm lại được).")]
    [SerializeField] private GameObject _cuffsPrefab;
    [SerializeField] private AudioClip _cuffClip;

    [Header("Model còng gắn vào cổ tay")]
    [Tooltip("Vị trí cặp còng so với CuffPoint (local, m). Mặc định là tư thế đã căn tay trên con tin: còng nằm " +
             "vắt ngang hai cổ tay chắp sau lưng. Căn lại bằng 'Test: Gắn model còng ngay'.")]
    [SerializeField] private Vector3 _cuffsLocalPosition = new Vector3(0.1543f, 0.0081f, -0.0948f);

    [Tooltip("Góc xoay cặp còng so với CuffPoint (local, độ).")]
    [SerializeField] private Vector3 _cuffsLocalEuler = new Vector3(52.909f, 0f, 0f);

    [Tooltip("Scale của cặp còng. Model dựng theo đơn vị mm nên 0.0001 mới ra cỡ thật. Để " +
             "(0,0,0) thì giữ nguyên scale của prefab.")]
    [SerializeField] private Vector3 _cuffsLocalScale = new Vector3(0.0001f, 0.0001f, 0.0001f);

    [Tooltip("Tắt Rigidbody / Collider / XR Grab trên cặp còng vừa gắn. BẮT BUỘC bật khi dùng " +
             "thẳng Prefabs/Handcuff.prefab: còn Rigidbody thì còng rơi khỏi cổ tay ngay, còn XR " +
             "Grab thì người chơi cầm lại được cặp còng đang khoá trên tay người bị còng.")]
    [SerializeField] private bool _freezeCuffs = true;

    [Tooltip("Căn còng theo CuffPoint xong thì gắn hẳn vào xương cổ tay: cặp còng dính theo cổ tay trong mọi " +
             "anim sau đó (giật mình, trúng đạn, chết). Tắt: còng chỉ bám theo điểm giữa hai cổ tay và lệch đi " +
             "mỗi khi cổ tay xoay.")]
    [SerializeField] private bool _parentCuffsToWrist = true;

    [Tooltip("Xương cổ tay làm cha của cặp còng (chỉ dùng khi bật Parent Cuffs To Wrist).")]
    [SerializeField] private WristSide _cuffsWrist = WristSide.Left;

    [Tooltip("Chỉ hiện cặp còng trên cổ tay sau khi chuỗi anim bị còng đã chạy xong. Tắt thì " +
             "còng hiện ngay lúc bóp cò, lúc hai cổ tay còn chưa vào tư thế bị còng.")]
    [SerializeField] private bool _attachCuffsAfterAnim = true;

    [Tooltip("Chờ tối đa bấy nhiêu giây cho chuỗi anim bị còng chạy xong rồi mới báo " +
             "CuffAnimFinished (cặp còng trên tay người chơi chờ tín hiệu này để biến đi).")]
    [SerializeField] private float _cuffAnimTimeout = 6f;

    [Tooltip("In ra Console chỗ gắn còng lúc còng xong. Tắt khi build thật.")]
    [SerializeField] private bool _logCuffAttach = true;
    [Tooltip("Phím test trong Editor: giữ R để còng người gần nhất đã đầu hàng.")]
    [SerializeField] private bool _keyboardR = true;

    [Header("Test")]
    [Tooltip("Tick (kể cả lúc đang Play): đầu hàng ngay rồi sau TestRestrainDelay giây bị còng (anim Cuffed).")]
    [SerializeField] private bool _testCuffedAnim;
    [Tooltip("Chờ bao lâu sau khi đầu hàng mới còng (giây), để xem hết anim quỳ giơ tay.")]
    [SerializeField] private float _testRestrainDelay = 2f;

    /// <summary>Mọi người còng được đang bật trong scene (giữ R chỉ còng người gần nhất).</summary>
    private static readonly List<CuffableBase> s_Active = new();

    /// <summary>Người bị còng (NPC hoặc Hostage).</summary>
    protected NPCAgentBase _agent;
    protected Animator _animator;
    private Transform _cuffPoint;
    protected Transform _leftHand, _rightHand;

    private bool _vrCuffing;
    private Vector3 _pressPoint; // chỗ cổ tay lúc bấm nút còng
    private XRNode _cuffHand;
    private float _cuffProgress;
    private bool _keyboardCuffing;
    private float _testRestrainAt = -1f;

    // ---------- Phần riêng của lớp con ----------

    /// <summary>Nút còng nào trên tay cầm (PlayerCuffInput > Enemy / Hostage Cuff Button).</summary>
    protected abstract PlayerCuffInput.Target InputTarget { get; }

    /// <summary>Còng xong bao lâu thì giật mình một nhịp (WatchCuffAnim chờ qua nhịp này). Âm = không giật.</summary>
    protected abstract float CuffFlinchDelay { get; }

    /// <summary>Vừa còng xong (đã Restrain, đã phát tiếng còng): thoại, hẹn nhịp giật mình...</summary>
    protected virtual void OnCuffed() { }

    /// <summary>Khớp cặp còng vào hai cổ tay theo pose thật (sau khi đặt theo local offset). Mặc định giữ offset.</summary>
    protected virtual void FitCuffs(Transform cuffs) { }

    /// <summary>
    /// Tâm hai vòng còng (local của model còng), trục lỗ vòng và độ lùi từ khớp cổ tay, khi lớp con khớp còng theo cổ
    /// tay thật. Có thì còng được giữ trên cổ tay mỗi frame (<see cref="KeepCuffsOnWrists"/>).
    /// </summary>
    protected virtual bool CuffRings(out Vector3 ringLeft, out Vector3 ringRight, out Vector3 ringAxis, out float backOffset)
    {
        ringLeft = ringRight = ringAxis = Vector3.zero;
        backOffset = 0f;
        return false;
    }

    private Transform _wornCuffs;

    /// <summary>Model còng đang đeo trên cổ tay (null = chưa còng / không có model).</summary>
    public Transform WornCuffs => _wornCuffs;

    /// <summary>Frame vừa rồi phải kéo cổ tay xa nhất bao nhiêu (m) để khớp khoảng cách hai vòng còng (test / debug).</summary>
    public float WristCorrection { get; private set; }

    /// <summary>
    /// Đo độ lệch (m) của tâm mỗi vòng còng so với chỗ vòng phải ôm trên cổ tay (khớp cổ tay lùi backOffset về phía
    /// khuỷu), theo pose hiện tại. Test / debug.
    /// </summary>
    public bool TryGetCuffRingError(out float left, out float right)
    {
        left = right = 0f;
        if (_wornCuffs == null || !CuffRings(out Vector3 ringL, out Vector3 ringR, out _, out float back)) return false;
        WristRingPoints(back, out Vector3 pl, out Vector3 pr, out _, out _);
        left = Vector3.Distance(_wornCuffs.TransformPoint(ringL), pl);
        right = Vector3.Distance(_wornCuffs.TransformPoint(ringR), pr);
        return true;
    }

    /// <summary>Chỗ vòng còng ôm trên mỗi cổ tay: khớp cổ tay lùi back mét về phía khuỷu (theo cẳng tay).</summary>
    private void WristRingPoints(float back, out Vector3 left, out Vector3 right, out Vector3 leftDir, out Vector3 rightDir)
    {
        Transform lf = _animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        Transform rf = _animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
        leftDir = lf != null ? (_leftHand.position - lf.position).normalized : Vector3.zero;
        rightDir = rf != null ? (_rightHand.position - rf.position).normalized : Vector3.zero;
        left = _leftHand.position - leftDir * back;
        right = _rightHand.position - rightDir * back;
    }

    /// <summary>
    /// Còng là một khối cứng (hai vòng cách nhau cố định), còn anim lết gối / giật mình / bước gối quay người thì hai cổ
    /// tay xê dịch so với nhau: mỗi frame (sau khi Animator ghi pose) kéo hai cổ tay về đúng khoảng cách hai vòng còng
    /// (IK hai khớp vai - khuỷu, giữ nguyên mặt phẳng gập tay), rồi khớp lại cả cặp còng theo cổ tay. Vòng còng không
    /// bao giờ tuột khỏi cổ tay.
    /// </summary>
    private void KeepCuffsOnWrists()
    {
        if (_wornCuffs == null || _animator == null || _leftHand == null || _rightHand == null) return;
        if (!_wornCuffs.gameObject.activeInHierarchy) return;
        if (!CuffRings(out Vector3 ringL, out Vector3 ringR, out _, out float back)) return;

        float gap = _wornCuffs.TransformVector(ringR - ringL).magnitude; // khoảng cách hai tâm vòng (world)
        WristRingPoints(back, out Vector3 pl, out Vector3 pr, out _, out _);
        Vector3 mid = (pl + pr) * 0.5f;
        Vector3 across = pr - pl;
        if (across.sqrMagnitude < 1e-6f) across = transform.right;
        across.Normalize();
        Vector3 ql = mid - across * (gap * 0.5f), qr = mid + across * (gap * 0.5f);
        WristCorrection = Mathf.Max((ql - pl).magnitude, (qr - pr).magnitude);
        if ((ql - pl).sqrMagnitude > 1e-6f) ReachArm(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, _leftHand, _leftHand.position + (ql - pl));
        if ((qr - pr).sqrMagnitude > 1e-6f) ReachArm(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, _rightHand, _rightHand.position + (qr - pr));
        FitCuffs(_wornCuffs);
    }

    /// <summary>IK hai khớp: đưa bàn tay tới target, khuỷu gập trong mặt phẳng tay đang gập, giữ hướng xoay bàn tay.</summary>
    private void ReachArm(HumanBodyBones upperBone, HumanBodyBones lowerBone, Transform hand, Vector3 target)
    {
        Transform upper = _animator.GetBoneTransform(upperBone), lower = _animator.GetBoneTransform(lowerBone);
        if (upper == null || lower == null) return;
        Quaternion handRot = hand.rotation;
        Vector3 a = upper.position, b = lower.position, c = hand.position;
        float ab = (b - a).magnitude, bc = (c - b).magnitude;
        float at = Mathf.Clamp((target - a).magnitude, Mathf.Abs(ab - bc) + 1e-3f, ab + bc - 1e-3f);

        // 1. Gập khuỷu cho khoảng cách vai - bàn tay bằng khoảng cách vai - target.
        Vector3 bend = Vector3.Cross(b - a, c - b);
        if (bend.sqrMagnitude < 1e-8f) bend = Vector3.Cross(b - a, transform.forward);
        bend.Normalize();
        float cur = Vector3.Angle(a - b, c - b);
        float want = Mathf.Acos(Mathf.Clamp((ab * ab + bc * bc - at * at) / (2f * ab * bc), -1f, 1f)) * Mathf.Rad2Deg;
        lower.rotation = Quaternion.AngleAxis(cur - want, bend) * lower.rotation;

        // 2. Xoay vai cho bàn tay nằm đúng hướng target.
        upper.rotation = Quaternion.FromToRotation(hand.position - a, target - a) * upper.rotation;
        hand.rotation = handRot;
    }

    /// <summary>
    /// Đặt NGUYÊN CẢ CẶP còng (một khối, hai vòng luôn nối liền) theo hai cổ tay của pose hiện tại: tâm giữa hai vòng
    /// trùng tâm giữa hai cổ tay, đường nối hai vòng theo đường nối hai cổ tay, lỗ vòng dọc theo cẳng tay.
    /// </summary>
    /// <param name="ringLeft">Tâm vòng còng gắn cổ tay trái (local của model còng, trước scale).</param>
    /// <param name="ringRight">Tâm vòng còng gắn cổ tay phải.</param>
    /// <param name="ringAxis">Trục xuyên qua lỗ vòng (local của model còng).</param>
    /// <param name="backOffset">Dời vòng còng từ khớp cổ tay lùi về phía khuỷu tay (m).</param>
    protected void FitCuffPairToWrists(Transform cuffs, Vector3 ringLeft, Vector3 ringRight, Vector3 ringAxis, float backOffset)
    {
        if (_leftHand == null || _rightHand == null || _animator == null) return;

        Vector3 lw = _leftHand.position, rw = _rightHand.position;
        Transform lf = _animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        Transform rf = _animator.GetBoneTransform(HumanBodyBones.RightLowerArm);

        // Hướng cẳng tay (khuỷu -> cổ tay), lấy trung bình hai tay.
        Vector3 lDir = lf != null ? (lw - lf.position).normalized : Vector3.zero;
        Vector3 rDir = rf != null ? (rw - rf.position).normalized : Vector3.zero;
        lw -= lDir * backOffset;
        rw -= rDir * backOffset;

        Vector3 worldRight = rw - lw;
        if (worldRight.sqrMagnitude < 1e-6f) worldRight = transform.right;
        worldRight.Normalize();
        Vector3 worldAxis = Vector3.ProjectOnPlane(lDir + rDir, worldRight);
        if (worldAxis.sqrMagnitude < 1e-6f) worldAxis = Vector3.ProjectOnPlane(-transform.up, worldRight);
        worldAxis.Normalize();

        Vector3 modelRight = (ringRight - ringLeft).normalized;
        Vector3 modelAxis = Vector3.ProjectOnPlane(ringAxis, modelRight).normalized;

        Quaternion world = Quaternion.LookRotation(Vector3.Cross(worldRight, worldAxis), worldAxis);
        Quaternion model = Quaternion.LookRotation(Vector3.Cross(modelRight, modelAxis), modelAxis);
        cuffs.rotation = world * Quaternion.Inverse(model);
        cuffs.position = (lw + rw) * 0.5f - cuffs.TransformVector((ringLeft + ringRight) * 0.5f);
    }

    /// <summary>Bắn event CuffAnimFinished đúng kiểu của lớp con (HandcuffTool nghe).</summary>
    protected abstract void RaiseCuffAnimFinished();

    /// <summary>Như CuffAnimFinished nhưng không phân biệt loại người bị còng (CuffTargetMarker nghe).</summary>
    public event System.Action AnyCuffAnimFinished;

    private void NotifyCuffAnimFinished()
    {
        RaiseCuffAnimFinished();
        AnyCuffAnimFinished?.Invoke();
    }

    // ---------- Trạng thái công khai ----------

    /// <summary>0-1: hai tay đang được đưa ra sau tới đâu (0 = tư thế giơ tay của anim).</summary>
    public float HandsBehindWeight => _behindWeight;

    /// <summary>0-1: tiến độ còng (đang giữ nút).</summary>
    public float CuffProgress => _cuffTime <= 0f ? 1f : Mathf.Clamp01(_cuffProgress / _cuffTime);

    /// <summary>Đã đầu hàng và người chơi đứng đủ gần để còng.</summary>
    public bool CanBeCuffed => _agent != null && Cuffable && PlayerInRange(PlayerHead());

    private bool PlayerInRange(Transform player) =>
        player != null && FlatDistance(transform.position, player.position) <= _presentDistance;

    private bool Cuffable => _agent.IsSurrendered && !_agent.IsRestrained && !_agent.IsDead;

    /// <summary>Điểm giữa 2 cổ tay (đồng đội đưa tay tới đây khi còng).</summary>
    public Transform CuffPoint => _cuffPoint;

    /// <summary>Đã đầu hàng, chưa bị còng, còn sống.</summary>
    public bool IsCuffable => _agent != null && Cuffable;

    /// <summary>Còn sống, chưa bị còng: ép đầu hàng rồi còng được, dù hiện chưa giơ tay.</summary>
    public bool CanForceSurrender => _agent != null && !_agent.IsDead && !_agent.IsRestrained;


    // ---------- Đang trong quá trình còng ----------

    [Tooltip("Người chơi thôi giữ nút còng / thôi chĩa còng vào mình chừng này giây vẫn coi là đang còng (tránh vừa buông " +
             "tay một chút là lết đi mất).")]
    [SerializeField] private float _cuffProcessGrace = 1f;
    private float _playerCuffSeen = float.NegativeInfinity;
    private static readonly List<HandcuffTool> s_Tools = new();
    private static float s_ToolsRefresh = float.NegativeInfinity;

    /// <summary>
    /// Đang trong quá trình bị còng: người chơi đang còng (giữ nút ở cổ tay / cầm còng chĩa vào mình / ép đầu hàng chờ
    /// còng), đồng đội AI đã nhận lệnh còng mình (đang tới, vòng ra sau, nhờ quay lưng, đang còng), hoặc vừa khoá còng
    /// xong đang chờ gắn còng. Lúc này đứng yên, không lết tránh đường cho ai.
    /// </summary>
    public bool IsInCuffProcess
    {
        get
        {
            if (_agent == null || _agent.IsDead) return false;
            if (IsHeldForAICuff || _finishingCuff || IsCuffSettling || Time.time < _turnBackUntil) return true;
            if (Cuffable && (_vrCuffing || _keyboardCuffing || _toolCuffPending || PlayerAimsCuffsAtMe() || PlayerReachesForWrists()))
                _playerCuffSeen = Time.time;
            return Time.time < _playerCuffSeen + _cuffProcessGrace;
        }
    }


    /// <summary>Người chơi đứng đủ gần để còng và đang đưa tay tới cổ tay mình (sắp bấm nút còng).</summary>
    private bool PlayerReachesForWrists()
    {
        if (!PlayerInRange(PlayerHead())) return false;
        PlayerCuffInput input = PlayerCuffInput.Instance;
        float d = _maxHandDistance + 0.15f;
        return Near(input, _cuffPoint, d) || Near(input, _leftHand, d) || Near(input, _rightHand, d);
    }

    private static bool Near(PlayerCuffInput input, Transform p, float d) => p != null && input.IsAnyHandNear(p.position, d);

    /// <summary>Người chơi đang cầm cặp còng (HandcuffTool) chĩa vào đúng mình.</summary>
    private bool PlayerAimsCuffsAtMe()
    {
        if (Time.time >= s_ToolsRefresh)
        {
            s_ToolsRefresh = Time.time + 1f;
            s_Tools.Clear();
            s_Tools.AddRange(FindObjectsByType<HandcuffTool>(FindObjectsSortMode.None));
        }
        foreach (HandcuffTool tool in s_Tools)
        {
            if (tool == null || !tool.Held) continue;
            if ((CuffableBase)tool.CurrentTarget == this || (CuffableBase)tool.CurrentEnemyTarget == this) return true;
        }
        return false;
    }
    // ---------- Đồng đội AI còng (lệnh Restrain) ----------

    private Object _aiCuffer;
    private float _aiProgress;

    // Chỗ đặt CuffPoint ban đầu (local, m): gần đúng cổ tay của anim Cuffed.
    private const float BehindHandsHeight = 0.72f;
    private const float BehindHandsBack = 0.3f;

    private bool _handsBehind;      // đồng đội AI đang còng: giữ hai tay sau lưng
    private bool _finishingCuff;    // vừa khoá còng: giữ tay sau lưng tới khi vào anim Cuffed
    private float _behindWeight;    // 0-1
    private float _holdStillUntil;
    private bool _posedBehind;      // đã tự chuyển sang tư thế Cuffed trong lúc đang còng (chưa còng xong)

    private static readonly int ComplyStateHash = Animator.StringToHash("Comply");
    private static readonly int CuffedStateHash = Animator.StringToHash("Cuffed");
    private static readonly int RestrainHash = Animator.StringToHash("Restrain");

    /// <summary>Vừa còng xong, đang chờ gắn model còng lên cổ tay (đồng đội AI chờ xong mới đứng dậy).</summary>
    public bool IsCuffSettling { get; private set; }

    public Transform LeftWrist => _leftHand;
    public Transform RightWrist => _rightHand;

    /// <summary>Đồng đội đang vòng ra sau để còng: đứng yên, không xoay theo người chơi. Gọi mỗi frame.</summary>
    public void HoldStillForAICuff() => _holdStillUntil = Time.time + 0.5f;

    /// <summary>Đã quỳ yên hẳn (không còn đang quỳ xuống, lết, trúng đòn): còng được ngay.</summary>
    public bool IsSettledForCuff
    {
        get
        {
            if (!IsCuffable) return false;
            if (_animator == null || !_animator.HasState(0, ComplyStateHash)) return true;
            if (_animator.IsInTransition(0)) return false;
            int state = _animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            return state == ComplyStateHash || state == CuffedStateHash;
        }
    }

    private float _turnBackUntil;
    private Vector3 _turnBackFrom;

    /// <summary>
    /// Đồng đội không vòng ra sau lưng được (chỗ chật): bước gối quay lưng về phía cufferPos để nó còng từ phía sau.
    /// Gọi mỗi frame trong lúc chờ quay.
    /// </summary>
    public void TurnBackToAICuffer(Vector3 cufferPos)
    {
        _turnBackFrom = cufferPos;
        _turnBackUntil = Time.time + 0.3f;
        HoldStillForAICuff();
    }

    /// <summary>Đang quay lưng về phía đồng đội sắp còng (bước gối dở hoặc còn lệch).</summary>
    public bool IsTurningForAICuff => Time.time < _turnBackUntil &&
                                      (_stepTurn != null && _stepTurn.IsStepping);

    /// <summary>
    /// Đồng đội đã nhận lệnh còng mình và đang tới / đang còng: không tự xoay, không lết tránh đường tới khi còng xong
    /// (trừ khi chính đồng đội yêu cầu quay lưng lại, <see cref="TurnBackToAICuffer"/>).
    /// </summary>
    public bool IsHeldForAICuff => _aiCuffer != null || _handsBehind || Time.time < _holdStillUntil;

    /// <summary>Đang bị một đồng đội AI còng.</summary>
    public bool IsAICuffing => _aiCuffer != null;

    /// <summary>Đồng đội bắt đầu còng: người chơi không còng chen được, đưa hai tay ra sau lưng.</summary>
    public bool BeginAICuff(Object cuffer)
    {
        if (!IsCuffable || (_aiCuffer != null && _aiCuffer != cuffer)) return false;
        if (_aiCuffer != cuffer) _aiProgress = 0f;
        _aiCuffer = cuffer;
        _handsBehind = true;
        CancelCuffing();
        return true;
    }

    /// <summary>Tiếp tục còng; đủ duration giây thì còng xong (Restrain) và trả true.</summary>
    public bool TickAICuff(Object cuffer, float deltaTime, float duration)
    {
        if (_aiCuffer != cuffer || !IsCuffable) return false;
        _aiProgress += deltaTime;
        if (_aiProgress < duration) return false;
        _aiCuffer = null;
        _aiProgress = 0f;
        CompleteCuff(null);
        return _agent.IsRestrained;
    }

    public void CancelAICuff(Object cuffer)
    {
        if (_aiCuffer != cuffer) return;
        _aiCuffer = null;
        _handsBehind = false;
        _aiProgress = 0f;
    }

    // ---------- Vòng đời ----------

    protected virtual void Awake()
    {
        _agent = GetComponent<NPCAgentBase>();
        _animator = GetComponentInChildren<Animator>();
        if (_animator != null && _animator.isHuman)
        {
            _leftHand = _animator.GetBoneTransform(HumanBodyBones.LeftHand);
            _rightHand = _animator.GetBoneTransform(HumanBodyBones.RightHand);
        }
        CreateCuffPoint();
        // Đã bị còng: lết gối tránh đường cho người chơi / đồng đội.
        if (!TryGetComponent(out NPCCuffedMakeWay _)) gameObject.AddComponent<NPCCuffedMakeWay>();
        // Dấu "đang được người chơi chọn để còng" (vòng dưới chân + icon trên đầu).
        if (!TryGetComponent(out CuffTargetMarker _)) gameObject.AddComponent<CuffTargetMarker>();
    }

    private void OnEnable() => s_Active.Add(this);
    private void OnDisable() => s_Active.Remove(this);

    private void Start() => _ = PlayerCuffInput.Instance; // tạo sớm để đọc nút từ đầu

    private void CreateCuffPoint()
    {
        var go = new GameObject("CuffPoint");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0f, BehindHandsHeight, -BehindHandsBack);
        _cuffPoint = go.transform;
    }

    private void Update()
    {
        if (UpdateTest()) return;

        Transform player = PlayerHead();
        bool near = Cuffable && _aiCuffer == null && PlayerInRange(player);

        // Chỉ đưa tay ra sau khi đang thật sự bị còng; chỉ đứng gần thì vẫn giơ tay.
        bool behind = !_agent.IsDead && (_handsBehind || _finishingCuff ||
            (Cuffable && (_vrCuffing || _keyboardCuffing || _toolCuffPending)));
        float step = _blendTime <= 0f ? 1f : Time.deltaTime / _blendTime;
        _behindWeight = Mathf.MoveTowards(_behindWeight, behind ? 1f : 0f, step);
        UpdateBehindPose(behind);

        bool away = TurnAwayActive;
        bool face = near || away || (_alwaysFacePlayer && _agent.IsSurrendered && !_agent.IsDead && _aiCuffer == null);
        if (_handsBehind || Time.time < _holdStillUntil) face = false; // đồng đội đang tới / ở sau lưng: đứng yên
        if (Time.time < _turnBackUntil && !_agent.IsDead) FacePlayer(_turnBackFrom, true); // đồng đội nhờ quay lưng
        else if (face && player != null) FacePlayer(player.position, away);

        // Đang còng dở thì người chơi hơi lùi cũng không huỷ. Đồng đội đang còng: người chơi không chen.
        bool cuffing = _vrCuffing || _keyboardCuffing;
        if (_aiCuffer != null || !(cuffing ? Cuffable : CanBeCuffed)) { CancelCuffing(); return; }

        UpdateVRInput();
        UpdateKeyboard();
        UpdateCuffing();
    }

    private void LateUpdate()
    {
        KeepCuffsOnWrists();
        UpdateCuffPoint();
    }

    /// <summary>
    /// Đưa CuffPoint về đúng điểm giữa hai cổ tay của frame hiện tại. Gọi trong LateUpdate (sau
    /// khi Animator đã ghi pose) và gọi lại ngay trước lúc gắn còng, để cặp còng được căn theo tư
    /// thế thật chứ không theo pose của frame trước.
    /// </summary>
    private void UpdateCuffPoint()
    {
        if (_cuffPoint != null && _leftHand != null && _rightHand != null)
            _cuffPoint.position = (_leftHand.position + _rightHand.position) * 0.5f;
    }

    /// <summary>Xương cổ tay làm cha của cặp còng đã khoá.</summary>
    private Transform CuffWristBone() => _cuffsWrist == WristSide.Right ? _rightHand : _leftHand;

    // ---------- Test ----------

    /// <summary>Tick Test Cuffed Anim: đầu hàng rồi còng. Trả true khi đang chạy test (bỏ qua IK / input).</summary>
    private bool UpdateTest()
    {
        if (!_testCuffedAnim || _agent.IsDead || _agent.IsRestrained)
        {
            _testRestrainAt = -1f;
            return false;
        }

        if (!_agent.IsSurrendered)
        {
            _agent.Surrender();
            _testRestrainAt = Time.time + _testRestrainDelay;
        }
        else if (_testRestrainAt < 0f)
        {
            _testRestrainAt = Time.time + _testRestrainDelay;
        }

        _behindWeight = 0f;
        CancelCuffing();

        if (_agent.IsSurrendered && Time.time >= _testRestrainAt) CompleteCuff(null);
        return true;
    }

    [ContextMenu("Test: Surrender + Cuff")]
    private void TestCuffNow() => _testCuffedAnim = true;

    // ---------- Đưa tay ra sau ----------

    /// <summary>
    /// Đang bị còng: chuyển mượt từ Comply sang chính tư thế Cuffed (tay sau lưng, khuỷu đúng như lúc đã còng xong);
    /// buông / huỷ thì chuyển về Comply. Còng xong thì Restrain() giữ nguyên state này.
    /// </summary>
    private void UpdateBehindPose(bool behind)
    {
        if (_animator == null || _agent.IsRestrained || _agent.IsDead)
        {
            _posedBehind = false;
            return;
        }
        if (_animator.IsInTransition(0)) return;

        int state = _animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
        if (behind && state == ComplyStateHash)
        {
            _animator.CrossFadeInFixedTime(CuffedStateHash, _blendTime, 0);
            _posedBehind = true;
        }
        else if (!behind && _posedBehind && state == CuffedStateHash)
        {
            _animator.CrossFadeInFixedTime(ComplyStateHash, _blendTime, 0);
            _posedBehind = false;
        }
    }

    private NPCStepTurn _stepTurn;

    /// <summary>
    /// Đang trong lúc còng (người chơi giữ nút / đang ép đầu hàng để còng): quay
    /// lưng lại phía người chơi (còng xong thì quay mặt lại). Đồng đội AI còng thì không áp dụng — nó vốn đã vòng ra sau lưng,
    /// xoay thêm nữa thì hai bên quay vòng quanh nhau.
    /// </summary>
    private bool TurnAwayActive =>
        _turnAwayWhenCuffing && _aiCuffer == null && !_agent.IsDead &&
        (_vrCuffing || _keyboardCuffing || _toolCuffPending);

    private void FacePlayer(Vector3 playerPos, bool away = false)
    {
        // Chỉ xoay khi đã quỳ hẳn (đang quỳ xuống / giật mình / trúng đạn thì để anim chạy hết).
        if (_animator != null && (_animator.IsInTransition(0) || !(IsInState("Comply") || IsInState("Cuffed")))) return;
        Vector3 dir = playerPos - transform.position;
        if (away) dir = -dir; // quay lưng: nhìn ra hướng ngược với người chơi
        // Quay bằng cách bước gối từng nhịp, không xoay trượt. Lệch quá 35° mới quay (quay lưng để còng thì chỉnh sát hơn).
        if (_stepTurn == null) _stepTurn = NPCStepTurn.Of(gameObject);
        _stepTurn.Face(dir, _turnSpeed, away ? 10f : 35f);
    }

    // ---------- Còng ----------

    /// <summary>
    /// Khoảng cách còn được tính là "đang giữ nút còng". Bắt đầu còng thì hai cổ tay chuyển từ chỗ giơ lên ra sau
    /// lưng (và người quay 180°), nên nới rộng hơn lúc bắt đầu bấm (<see cref="_maxHandDistance"/>), và tính cả
    /// quanh chỗ đã bấm lẫn quanh cổ tay hiện tại.
    /// </summary>
    private float HoldDistance => _maxHandDistance + 0.5f;

    private void UpdateVRInput()
    {
        PlayerCuffInput input = PlayerCuffInput.Instance;
        if (_vrCuffing)
        {
            if (!input.IsHolding(InputTarget, _cuffHand, _pressPoint, HoldDistance) &&
                !input.IsHolding(InputTarget, _cuffHand, _cuffPoint.position, HoldDistance))
            {
                _vrCuffing = false;
                if (!_keyboardCuffing) _cuffProgress = 0f;
            }
        }
        else if (TryBeginAt(input, _cuffPoint) || TryBeginAt(input, _leftHand) || TryBeginAt(input, _rightHand))
        {
            _vrCuffing = true;
            _cuffProgress = 0f;
        }
    }

    /// <summary>Hai tay đang giơ cách xa nhau: đưa tay tới cổ tay nào (hoặc giữa hai cổ tay) cũng được.</summary>
    private bool TryBeginAt(PlayerCuffInput input, Transform point)
    {
        if (point == null || !input.TryBeginCuff(InputTarget, point.position, _maxHandDistance, out XRNode hand))
            return false;
        _cuffHand = hand;
        _pressPoint = point.position;
        return true;
    }

    private void UpdateKeyboard()
    {
        if (!_keyboardR || Keyboard.current == null) return;
        bool held = Keyboard.current.rKey.isPressed && IsNearestCuffable();
        if (held && !_keyboardCuffing) { _keyboardCuffing = true; _cuffProgress = 0f; }
        else if (!held && _keyboardCuffing) { _keyboardCuffing = false; if (!_vrCuffing) _cuffProgress = 0f; }
    }

    /// <summary>Giữ R chỉ còng người gần nhất đã đầu hàng (xét cả nghi phạm lẫn con tin).</summary>
    private bool IsNearestCuffable()
    {
        Transform player = PlayerHead();
        if (player == null) return false;
        float mine = FlatDistance(transform.position, player.position);
        foreach (CuffableBase other in s_Active)
        {
            if (other == this || other == null || !other.CanBeCuffed) continue;
            if (FlatDistance(other.transform.position, player.position) < mine) return false;
        }
        return true;
    }

    private void UpdateCuffing()
    {
        if (!_vrCuffing && !_keyboardCuffing) return;

        _cuffProgress += Time.deltaTime;
        if (_cuffProgress < _cuffTime) return;

        XRNode? hand = _vrCuffing ? _cuffHand : null;
        CancelCuffing();
        CompleteCuff(hand);
    }

    /// <summary>
    /// Còng ngay lập tức, không cần giữ nút: dành cho cặp còng cầm tay (<c>HandcuffTool</c>) đã tự
    /// kiểm tra khoảng cách và hướng chĩa của chính nó rồi. Hai đường còng (tay không giữ Grip,
    /// hay bóp cò cặp còng) cùng hạ cánh ở <see cref="CompleteCuff"/> nên kết quả không lệch nhau:
    /// anim Cuffed, thoại "Cuffed", <c>OnRestrained</c>, model còng gắn vào cổ tay.
    /// </summary>
    /// <param name="cuffsPrefab">
    /// Model còng gắn vào cổ tay. Để null thì dùng Cuffs Prefab đặt sẵn trên component này.
    /// </param>
    /// <param name="forceSurrender">
    /// Chưa đầu hàng thì ép đầu hàng rồi còng luôn, thay vì từ chối. Người chơi đã đưa được
    /// cặp còng tới sát cổ tay thì coi như đã chịu thua — bắt phải hô hàng trước mới còng được
    /// là chỗ hay làm người chơi tưởng tính năng hỏng (bóp cò mà không có gì xảy ra).
    /// </param>
    /// <param name="surrenderDelay">
    /// Ép đầu hàng thì chờ bấy nhiêu giây rồi mới khoá còng, để kịp thấy nhịp quỳ xuống giơ tay
    /// trước khi sang tư thế bị còng. 0 = còng ngay trong frame đó.
    /// </param>
    /// <returns>false khi không còng được nữa (đã bị còng / đã chết / đồng đội AI đang còng).</returns>
    public bool CuffNow(GameObject cuffsPrefab = null, bool forceSurrender = false, float surrenderDelay = 0.4f)
    {
        if (_aiCuffer != null || _toolCuffPending) return false;

        // Turn Away When Cuffing + người chơi đứng gần: quay lưng xong rồi mới khoá còng (xem ToolCuffRoutine).
        bool turnAway = _turnAwayWhenCuffing && PlayerInRange(PlayerHead());

        if (IsCuffable)
        {
            CancelCuffing();
            if (!turnAway)
            {
                CompleteCuff(null, cuffsPrefab);
                return _agent.IsRestrained;
            }
            StartCoroutine(ToolCuffRoutine(cuffsPrefab, 0f, true));
            return true;
        }

        if (!forceSurrender || !CanForceSurrender) return false;

        CancelCuffing();

        // Animator vào state Cuffed qua Any State với điều kiện (trigger Restrain + bool
        // Surrendered), nên phải Surrender() trước, nếu không trigger bắn ra rơi vào hư không.
        if (!_agent.IsSurrendered && !_agent.Surrender()) return false;

        StartCoroutine(ToolCuffRoutine(cuffsPrefab, surrenderDelay, turnAway));
        return true;
    }

    /// <summary>
    /// Đang còng bằng cặp còng cầm tay (CuffNow): đang chờ ép đầu hàng và/hoặc chờ quay lưng lại người chơi. Lúc này
    /// tay đưa ra sau lưng và (Turn Away When Cuffing) quay lưng như khi người chơi giữ nút còng.
    /// </summary>
    private bool _toolCuffPending;

    /// <summary>Đã quay lưng về phía người chơi (lệch nhỏ, không còn bước dở), hoặc không còn người chơi để quay.</summary>
    private bool FacingAwayFromPlayer()
    {
        Transform player = PlayerHead();
        if (player == null) return true;
        if (_stepTurn != null && _stepTurn.IsStepping) return false;
        Vector3 away = Vector3.ProjectOnPlane(transform.position - player.position, Vector3.up);
        return away.sqrMagnitude < 0.01f ||
               Vector3.Angle(Vector3.ProjectOnPlane(transform.forward, Vector3.up), away) <= 15f;
    }

    /// <summary>
    /// Còng bằng cặp còng cầm tay. Ép đầu hàng: <c>NPC.Surrender()</c> có thể hoãn việc quỳ (đang ném lựu đạn thì chờ
    /// ném xong mới đầu hàng), nên phải chờ tới lúc IsSurrendered thật chứ không chỉ chờ đủ surrenderDelay giây — còng
    /// khi chưa quỳ thì trigger Restrain rơi vào hư không và người bị còng đứng nguyên như không có gì xảy ra.
    /// turnAway: trong lúc _toolCuffPending, Update đưa tay ra sau và bước gối quay lưng lại người chơi; chờ quay xong
    /// (tối đa _turnAwayTimeout giây) rồi mới khoá còng, giống còng bằng tay giữ nút.
    /// </summary>
    private IEnumerator ToolCuffRoutine(GameObject cuffsPrefab, float delay, bool turnAway)
    {
        _toolCuffPending = true;

        float surrenderDeadline = Time.time + Mathf.Max(delay, 0f) + 3f;
        while (Time.time < surrenderDeadline && !_agent.IsDead && !_agent.IsSurrendered)
            yield return null;

        if (delay > 0f) yield return new WaitForSeconds(delay);

        if (turnAway)
        {
            float turnDeadline = Time.time + Mathf.Max(0f, _turnAwayTimeout);
            yield return null; // cho Update kịp bắt đầu chuyển tư thế / bước quay
            while (Time.time < turnDeadline && IsCuffable && _aiCuffer == null && !FacingAwayFromPlayer())
                yield return null;
        }

        _toolCuffPending = false;

        // Trong lúc chờ có thể chết, hoặc bị đồng đội AI còng mất.
        if (IsCuffable && _aiCuffer == null)
        {
            CompleteCuff(null, cuffsPrefab);
            yield break;
        }

        // Không còng được nữa (chết / bị còng tranh / không chịu quỳ): vẫn phải bắn tín
        // hiệu, vì cặp còng cầm tay đã khoá cò và đang chờ đúng tín hiệu này — không bắn thì nó
        // kẹt trên tay người chơi vĩnh viễn.
        Debug.LogWarning($"{name}: còng bằng cặp còng không thành (dead={_agent.IsDead}, " +
                         $"surrendered={_agent.IsSurrendered}, restrained={_agent.IsRestrained}).", this);
        NotifyCuffAnimFinished();
    }

    private void CompleteCuff(XRNode? hand, GameObject cuffsPrefabOverride = null)
    {
        if (!_agent.Restrain()) return;
        _finishingCuff = true;
        IsCuffSettling = true;

        GameObject cuffs = cuffsPrefabOverride != null ? cuffsPrefabOverride : _cuffsPrefab;

        if (_cuffClip != null) AudioSource.PlayClipAtPoint(_cuffClip, _cuffPoint.position);
        if (hand.HasValue) PlayerCuffInput.Haptic(hand.Value, 0.6f, 0.15f);
        OnCuffed();

        // Gắn còng ngay, hay chờ hết anim rồi mới gắn: chờ thì cặp còng chỉ hiện khi hai cổ tay đã
        // nằm đúng tư thế bị còng, nên offset đã căn trong Inspector mới khớp với cổ tay thật.
        // Không camera nào nhìn thấy thì Animator không ghi xương (CullUpdateTransforms), còng sẽ gắn theo tư thế cũ
        // (đồng đội còng lúc người chơi nhìn chỗ khác): cho chạy đủ tới khi gắn xong.
        AnimatorCullingMode culling = default;
        if (_animator != null)
        {
            culling = _animator.cullingMode;
            _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        }

        if (!_attachCuffsAfterAnim) AttachCuffs(cuffs);
        StartCoroutine(WatchCuffAnim(_attachCuffsAfterAnim ? cuffs : null, culling));
    }

    /// <summary>
    /// Chờ chuỗi anim bị còng chạy hết (Cuffed -> CuffedFlinch -> về lại Cuffed) rồi bắn
    /// CuffAnimFinished.
    ///
    /// Cặp còng trên tay người chơi nghe tín hiệu này để biến đi: xoá ngay lúc bóp cò thì cặp
    /// còng bốc hơi trong khi người bị còng còn đang quỳ xuống, nhìn như lỗi hơn là như một động tác.
    ///
    /// Có hạn chót (<see cref="_cuffAnimTimeout"/>): chết giữa chừng, Animator bị đổi, hay
    /// state đặt tên khác thì vẫn phải bắn tín hiệu, nếu không cặp còng kẹt lại trên tay vĩnh viễn.
    /// </summary>
    private IEnumerator WatchCuffAnim(GameObject cuffsToAttach, AnimatorCullingMode cullingAfter)
    {
        float deadline = Time.time + Mathf.Max(0.1f, _cuffAnimTimeout);

        if (_animator != null)
        {
            // Vào hẳn state Cuffed trước đã: trước lúc đó hai cổ tay còn ở tư thế quỳ giơ tay, căn
            // còng vào đó thì còng nằm lệch khỏi cổ tay. Cửa sổ chờ riêng và ngắn, để trường hợp
            // state bị đổi tên không ăn trọn cả _cuffAnimTimeout ở đây.
            float enterDeadline = Mathf.Min(deadline, Time.time + 1.5f);
            while (Time.time < enterDeadline &&
                   (_animator.IsInTransition(0) || !IsInState("Cuffed")))
                yield return null;
            // Đã ở sẵn state Cuffed (chuyển từ lúc đang còng) thì trigger Restrain không được tiêu: xoá để khỏi bắn muộn.
            if (IsInState("Cuffed")) _animator.ResetTrigger(RestrainHash);
            _handsBehind = false; // anim Cuffed đã giữ tay sau lưng
            _finishingCuff = false;

            // Nhịp giật mình hẹn lúc còng xong; chờ qua nó rồi mới xét anim.
            float flinchDelay = CuffFlinchDelay;
            if (flinchDelay > 0f) yield return new WaitForSeconds(flinchDelay);
            yield return null; // cho trigger Flinch kịp bắn trong frame này

            while (Time.time < deadline &&
                   (_animator.IsInTransition(0) || IsInState("CuffedFlinch")))
                yield return null;
        }

        // Gắn trước rồi mới bắn tín hiệu: cặp còng trên tay người chơi biến đi ở cùng frame mà
        // còng trên cổ tay hiện ra, không có frame nào trống cả hai.
        _handsBehind = false;
        _finishingCuff = false;
        if (cuffsToAttach != null)
        {
            yield return null;
            AttachCuffs(cuffsToAttach);
        }
        if (_animator != null && !_agent.IsDead) _animator.cullingMode = cullingAfter; // chết: NPCRagdoll tự lo

        IsCuffSettling = false;
        NotifyCuffAnimFinished();
    }

    private bool IsInState(string stateName) =>
        _animator != null && _animator.GetCurrentAnimatorStateInfo(0).IsName(stateName);

    /// <summary>
    /// Gắn model còng vào cổ tay: làm con của <c>CuffPoint</c> (điểm giữa hai cổ tay, LateUpdate bám theo xương nên
    /// còng đi theo mọi anim) rồi đặt đúng local transform đã căn tay trong Inspector (lớp con có thể khớp lại theo
    /// cổ tay thật qua FitCuffs), sau đó đổi cha sang xương cổ tay để còng đi theo cả hướng xoay.
    /// </summary>
    private void AttachCuffs(GameObject cuffs)
    {
        if (cuffs == null)
        {
            Debug.LogWarning($"{name}: còng xong nhưng KHÔNG CÓ MODEL CÒNG để gắn. Gán " +
                             "Prefabs/Handcuff.prefab (hoặc HandcuffWorn.prefab) vào ô 'Cuffs " +
                             $"Prefab' của {GetType().Name}, hoặc của cặp còng (HandcuffTool).", this);
            return;
        }

        UpdateCuffPoint(); // căn theo pose của frame này, không phải frame trước

        Transform parent = _cuffPoint != null ? _cuffPoint : transform;

        GameObject instance = Instantiate(cuffs, parent);
        Transform t = instance.transform;
        _wornCuffs = t;

        t.localPosition = _cuffsLocalPosition;
        t.localRotation = Quaternion.Euler(_cuffsLocalEuler);

        if (_cuffsLocalScale != Vector3.zero)
            t.localScale = _cuffsLocalScale;

        FitCuffs(t);

        if (_freezeCuffs) FreezeCuffs(instance);

        // Căn xong thì đổi cha sang xương cổ tay, giữ nguyên transform thế giới vừa căn
        // (worldPositionStays = true): CuffPoint chỉ bám vị trí điểm giữa hai cổ tay chứ không lấy
        // hướng xoay của chúng.
        Transform bone = CuffWristBone();
        if (_parentCuffsToWrist && bone != null)
        {
            t.SetParent(bone, true);
            parent = bone;
        }

        if (instance.GetComponentInChildren<Renderer>(true) == null)
            Debug.LogWarning($"{name}: model còng '{cuffs.name}' KHÔNG CÓ Renderer nào -> gắn vào " +
                             "cổ tay rồi nhưng không nhìn thấy gì.", instance);
        else if (_logCuffAttach)
            Debug.Log($"{name}: đã gắn còng '{cuffs.name}' vào '{parent.name}' " +
                      $"(local {t.localPosition}, euler {t.localEulerAngles}, scale {t.localScale}).",
                      instance);
    }

    /// <summary>
    /// Cặp còng đã khoá trên tay thì thôi làm vật thể vật lý: tắt Rigidbody (không rơi, không
    /// va), tắt Collider, tắt phần cầm nắm XR và cả HandcuffTool (không ai cầm cặp còng đang khoá
    /// trên cổ tay người khác để đi còng tiếp). Tắt chứ không xoá component: xoá Rigidbody lúc XR Grab
    /// Interactable còn đó thì Unity chặn.
    /// </summary>
    private static void FreezeCuffs(GameObject instance)
    {
        foreach (Rigidbody body in instance.GetComponentsInChildren<Rigidbody>(true))
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.useGravity = false;
            body.isKinematic = true;
            // Prefab cầm tay bật Interpolate: còn bật thì vật lý ghi đè vị trí, còng trôi khỏi cổ tay.
            body.interpolation = RigidbodyInterpolation.None;
            body.detectCollisions = false;
        }

        foreach (Collider collider in instance.GetComponentsInChildren<Collider>(true))
            collider.enabled = false;

        foreach (XRBaseInteractable interactable in
                 instance.GetComponentsInChildren<XRBaseInteractable>(true))
            interactable.enabled = false;

        foreach (HandcuffTool tool in instance.GetComponentsInChildren<HandcuffTool>(true))
            tool.enabled = false;
    }

    /// <summary>Gắn thử model còng ngay lúc đang Play, không cần còng lại từ đầu.</summary>
    [ContextMenu("Test: Attach Cuff Model Now")]
    private void TestAttachCuffs() => AttachCuffs(_cuffsPrefab);

    private void CancelCuffing()
    {
        _vrCuffing = false;
        _keyboardCuffing = false;
        _cuffProgress = 0f;
    }

    private static Transform PlayerHead() => PlayerRig.Head;

    protected static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = b.y = 0f;
        return Vector3.Distance(a, b);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.blue;
        Gizmos.DrawWireSphere(transform.position, _presentDistance);
    }
}
