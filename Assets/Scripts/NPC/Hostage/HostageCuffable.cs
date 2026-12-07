using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using VRSwat.Restraints;

/// <summary>
/// Còng tay con tin đã đầu hàng bằng tay VR (cùng cách với NPCCuffable của NPC).
///
/// - Con tin quỳ giơ tay. Người chơi lại gần (PresentDistance): con tin quay về phía người chơi và đưa 2 tay ra trước
///   (IK đè lên anim Comply, dùng chung NPCHandsIK).
/// - Người chơi đưa tay tới cổ tay con tin, bấm nút còng (chọn ở PlayerCuffInput > Hostage Cuff Button, mặc định Grip)
///   và GIỮ CuffTime giây -> Hostage.Restrain(): anim Cuffed.
/// - Test không cần kính: đứng gần, giữ phím R. Hoặc tick "Test Cuffed Anim" để con tin đầu hàng rồi bị còng ngay.
/// </summary>
[RequireComponent(typeof(Hostage))]
public class HostageCuffable : MonoBehaviour
{
    /// <summary>Cổ tay nào làm cha của cặp còng đã khoá.</summary>
    public enum WristSide { Left, Right }

    [Header("Đưa tay ra")]
    [SerializeField] private float _presentDistance = 2.2f;
    [SerializeField] private float _blendTime = 0.5f;
    [SerializeField] private float _handsForward = 0.36f;
    [SerializeField] private float _handsHeight = 0.8f;
    [SerializeField] private float _wristGap = 0.06f;
    [SerializeField] private float _turnSpeed = 90f;
    [Tooltip("Đầu hàng (kể cả đã bị còng) thì luôn quay mặt về phía người chơi, ở bất kỳ khoảng cách nào (trừ lúc đồng đội AI đang còng).")]
    [SerializeField] private bool _alwaysFacePlayer = true;
    [Tooltip("Lúc người chơi bắt đầu còng (và sau khi đã bị còng) thì con tin quay LƯNG lại phía " +
             "người chơi, cho đúng động tác còng tay ra sau lưng. Tắt thì vẫn quay mặt về người chơi như cũ.")]
    [SerializeField] private bool _turnAwayWhenCuffing = true;

    [Header("Còng")]
    [SerializeField] private float _cuffTime = 1f;
    [Tooltip("Tay người chơi phải gần cổ tay con tin trong khoảng này mới còng được (m).")]
    [SerializeField] private float _maxHandDistance = 0.45f;
    [Tooltip("Model còng gắn vào cổ tay sau khi còng xong (bản HandcuffWorn, không cầm lại được).")]
    [SerializeField] private GameObject _cuffsPrefab;

    [Tooltip("Vị trí cặp còng so với CuffPoint (local, m). Mặc định là tư thế đã căn tay trên " +
             "con tin: còng nằm vắt ngang hai cổ tay chắp sau lưng.")]
    [SerializeField] private Vector3 _cuffsLocalPosition = new Vector3(0.1543f, 0.0081f, -0.0948f);

    [Tooltip("Góc xoay cặp còng so với CuffPoint (local, độ).")]
    [SerializeField] private Vector3 _cuffsLocalEuler = new Vector3(52.909f, 0f, 0f);

    [Tooltip("Scale của cặp còng. Model dựng theo đơn vị mm nên 0.0001 mới ra cỡ thật. Để " +
             "(0,0,0) thì giữ nguyên scale của prefab.")]
    [SerializeField] private Vector3 _cuffsLocalScale = new Vector3(0.0001f, 0.0001f, 0.0001f);

    [Tooltip("Tắt Rigidbody / Collider / XR Grab trên cặp còng vừa gắn. BẮT BUỘC bật khi dùng " +
             "thẳng Prefabs/Handcuff.prefab: còn Rigidbody thì còng rơi khỏi cổ tay ngay, còn XR " +
             "Grab thì người chơi cầm lại được cặp còng đang khoá trên tay con tin.")]
    [SerializeField] private bool _freezeCuffs = true;

    [Tooltip("Căn còng theo CuffPoint xong thì gắn hẳn vào xương cổ tay. Bật: cặp còng dính theo " +
             "cổ tay trong mọi anim sau đó (giật mình, thở, chết). Tắt: còng chỉ bám theo điểm " +
             "giữa hai cổ tay và lệch đi mỗi khi cổ tay xoay.")]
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
    [SerializeField] private AudioClip _cuffClip;
    [SerializeField] private bool _keyboardR = true;

    [Header("Test")]
    [Tooltip("Tick (kể cả lúc đang Play): con tin đầu hàng ngay rồi sau TestRestrainDelay giây bị còng (anim Cuffed).")]
    [SerializeField] private bool _testCuffedAnim;
    [Tooltip("Chờ bao lâu sau khi đầu hàng mới còng (giây), để xem hết anim quỳ giơ tay.")]
    [SerializeField] private float _testRestrainDelay = 2f;

    private Hostage _hostage;
    private Animator _animator;
    private NPCHandsIK _ik;
    private Transform _cuffPoint;
    private Transform _leftHand, _rightHand;

    private float _weight;
    private bool _vrCuffing;
    private XRNode _cuffHand;
    private float _cuffProgress;
    private bool _keyboardCuffing;
    private float _testRestrainAt = -1f;

    public float PresentWeight => _weight;
    public float CuffProgress => _cuffTime <= 0f ? 1f : Mathf.Clamp01(_cuffProgress / _cuffTime);
    public bool CanBeCuffed => _hostage != null && Cuffable && _weight > 0.7f;

    private bool Cuffable => _hostage.IsSurrendered && !_hostage.IsRestrained && !_hostage.IsDead;

    // ---------- Đồng đội AI còng (lệnh Restrain) ----------

    private Object _aiCuffer;
    private float _aiProgress;

    // Tư thế chắp tay sau lưng cho đồng đội còng (local, m): gần đúng cổ tay của anim Cuffed.
    private const float BehindHandsHeight = 0.72f;
    private const float BehindHandsBack = 0.3f;

    private bool _handsBehind;      // đang đưa (và giữ) hai tay sau lưng
    private float _behindWeight;    // 0-1
    private float _holdStillUntil;

    /// <summary>Đồng đội đang vòng ra sau để còng: đứng yên, không xoay theo người chơi. Gọi mỗi frame.</summary>
    public void HoldStillForAICuff() => _holdStillUntil = Time.time + 0.5f;

    /// <summary>Điểm giữa 2 cổ tay (đồng đội đưa tay tới đây khi còng).</summary>
    public Transform CuffPoint => _cuffPoint;

    /// <summary>Đã đầu hàng, chưa bị còng, còn sống.</summary>
    public bool IsCuffable => _hostage != null && Cuffable;

    /// <summary>
    /// Bắn ra khi chuỗi anim bị còng đã chạy xong (Cuffed -> CuffedFlinch -> Cuffed), hoặc khi
    /// hết hạn chờ. Cặp còng cầm tay nghe tín hiệu này để tự xoá khỏi tay người chơi.
    /// </summary>
    public event System.Action<HostageCuffable> CuffAnimFinished;

    /// <summary>Đang bị một đồng đội AI còng.</summary>
    public bool IsAICuffing => _aiCuffer != null;

    /// <summary>Đồng đội bắt đầu còng: người chơi không còng chen được, con tin không đưa tay về phía người chơi.</summary>
    public bool BeginAICuff(Object cuffer)
    {
        if (!IsCuffable || (_aiCuffer != null && _aiCuffer != cuffer)) return false;
        if (_aiCuffer != cuffer) _aiProgress = 0f;
        _aiCuffer = cuffer;
        _handsBehind = true;
        CancelCuffing();
        return true;
    }

    /// <summary>Tiếp tục còng; đủ duration giây thì còng xong (Hostage.Restrain) và trả true.</summary>
    public bool TickAICuff(Object cuffer, float deltaTime, float duration)
    {
        if (_aiCuffer != cuffer || !IsCuffable) return false;
        _aiProgress += deltaTime;
        if (_aiProgress < duration) return false;
        _aiCuffer = null;
        _aiProgress = 0f;
        CompleteCuff(null);
        return _hostage.IsRestrained;
    }

    public void CancelAICuff(Object cuffer)
    {
        if (_aiCuffer != cuffer) return;
        _aiCuffer = null;
        _handsBehind = false;
        _aiProgress = 0f;
    }

    private void Awake()
    {
        _hostage = GetComponent<Hostage>();
        Animator animator = GetComponentInChildren<Animator>();
        _animator = animator;
        if (animator != null && animator.isHuman)
        {
            _leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            _rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            _ik = animator.GetComponent<NPCHandsIK>();
            if (_ik == null) _ik = animator.gameObject.AddComponent<NPCHandsIK>();
        }
        var go = new GameObject("CuffPoint");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0f, _handsHeight, _handsForward);
        _cuffPoint = go.transform;
    }

    private void Start() => _ = PlayerCuffInput.Instance; // tạo sớm để đọc nút từ đầu

    private void Update()
    {
        if (UpdateTest()) return;

        Transform player = PlayerHead();
        bool want = Cuffable && _aiCuffer == null && player != null && FlatDistance(transform.position, player.position) <= _presentDistance;
        if (_vrCuffing || _keyboardCuffing) want |= Cuffable; // đang còng dở thì giữ tay ra

        float step = _blendTime <= 0f ? 1f : Time.deltaTime / _blendTime;
        _weight = Mathf.MoveTowards(_weight, want ? 1f : 0f, step);

        _behindWeight = Mathf.MoveTowards(_behindWeight, _handsBehind && !_hostage.IsDead ? 1f : 0f, step);

        bool away = TurnAwayActive;
        bool face = want || away || (_alwaysFacePlayer && _hostage.IsSurrendered && !_hostage.IsDead && _aiCuffer == null);
        if (_handsBehind || Time.time < _holdStillUntil) face = false; // đồng đội đang ở sau lưng
        if (face && player != null) FacePlayer(player.position, away);
        else _facing = false;
        UpdateIK(player);

        if (!CanBeCuffed || _aiCuffer != null) { CancelCuffing(); return; } // đồng đội đang còng: người chơi không chen

        UpdateVRInput();
        UpdateKeyboard();
        UpdateCuffing();
    }

    private void LateUpdate() => UpdateCuffPoint();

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
        if (!_testCuffedAnim || _hostage.IsDead || _hostage.IsRestrained)
        {
            _testRestrainAt = -1f;
            return false;
        }

        if (!_hostage.IsSurrendered) _hostage.Surrender();
        if (_testRestrainAt < 0f) _testRestrainAt = Time.time + _testRestrainDelay;

        _weight = 0f;
        if (_ik != null) _ik.Weight = 0f;
        CancelCuffing();

        if (_hostage.IsSurrendered && Time.time >= _testRestrainAt) CompleteCuff(null);
        return true;
    }

    [ContextMenu("Test: Surrender + Cuff")]
    private void TestCuffNow() => _testCuffedAnim = true;

    // ---------- Đưa tay ----------

    private void UpdateIK(Transform player)
    {
        if (_ik == null) return;
        _ik.Weight = Mathf.Max(_weight, _behindWeight);
        Transform t = transform;
        // Đang chìa tay ra trước mà đồng đội còng thì chuyển dần ra sau; chưa chìa thì đưa thẳng ra sau.
        float back = _behindWeight <= 0f ? 0f : _weight <= 0f ? 1f : _behindWeight;
        Vector3 center = Vector3.Lerp(t.position + t.up * _handsHeight + t.forward * _handsForward,
            t.position + t.up * BehindHandsHeight - t.forward * BehindHandsBack, back);
        Quaternion pitch = Quaternion.AngleAxis(90f * back, t.right); // sau lưng: ngón tay chỉ xuống
        _ik.LeftHandPosition = center - t.right * _wristGap;
        _ik.RightHandPosition = center + t.right * _wristGap;
        _ik.LeftHandRotation = pitch * Quaternion.LookRotation(t.forward, t.right);
        _ik.RightHandRotation = pitch * Quaternion.LookRotation(t.forward, -t.right);
        // Quay lưng rồi thì thôi ngoái nhìn người chơi: đầu vặn ngược 180° trông như gãy cổ.
        _ik.LookAt = back > 0f ? t.position + t.up * 1.2f + t.forward * 2f
            : player != null && !TurnAwayActive ? player.position : center + t.forward;
    }

    private bool _facing;

    /// <summary>
    /// Đang trong lúc còng (người chơi giữ nút / đang ép đầu hàng để còng), hoặc đã bị còng: quay
    /// lưng lại phía người chơi. Đồng đội AI còng thì không áp dụng — nó vốn đã vòng ra sau lưng,
    /// con tin xoay thêm nữa thì hai bên quay vòng quanh nhau.
    /// </summary>
    private bool TurnAwayActive =>
        _turnAwayWhenCuffing && _aiCuffer == null && !_hostage.IsDead &&
        (_vrCuffing || _keyboardCuffing || _forcedCuffPending || _hostage.IsRestrained);

    private void FacePlayer(Vector3 playerPos, bool away = false)
    {
        if (_turnSpeed <= 0f) return;
        Vector3 dir = playerPos - transform.position;
        dir.y = 0f;
        if (away) dir = -dir; // quay lưng: nhìn ra hướng ngược với người chơi
        if (dir.sqrMagnitude < 0.01f) return;
        Quaternion goal = Quaternion.LookRotation(dir);
        // Lệch quá 20° mới bắt đầu quay, quay tới khi còn dưới 3° (không xoay lắc liên tục theo đầu người chơi).
        float angle = Quaternion.Angle(transform.rotation, goal);
        if (!_facing && angle < 20f) return;
        _facing = angle > 3f;
        transform.rotation = Quaternion.RotateTowards(transform.rotation, goal, _turnSpeed * Time.deltaTime);
    }

    // ---------- Còng ----------

    /// <summary>
    /// Khoảng cách tay - cổ tay còn được tính là "đang giữ nút còng". Lúc con tin quay lưng lại,
    /// hai cổ tay xoay theo người và chạy ra xa tay người chơi cả nửa vòng; không nới khoảng cách
    /// ở đây thì vừa bấm nút là lượt còng tự huỷ ngay giữa chừng. Lúc BẮT ĐẦU bấm vẫn xét
    /// <see cref="_maxHandDistance"/> như cũ, nên vẫn phải đưa tay tới đúng cổ tay mới còng được.
    /// </summary>
    private float HoldDistance =>
        TurnAwayActive ? _maxHandDistance + _handsForward * 2f + 0.2f : _maxHandDistance;

    private void UpdateVRInput()
    {
        PlayerCuffInput input = PlayerCuffInput.Instance;
        if (_vrCuffing)
        {
            if (!input.IsHolding(PlayerCuffInput.Target.Hostage, _cuffHand, _cuffPoint.position, HoldDistance))
            {
                _vrCuffing = false;
                if (!_keyboardCuffing) _cuffProgress = 0f;
            }
        }
        else if (input.TryBeginCuff(PlayerCuffInput.Target.Hostage, _cuffPoint.position, _maxHandDistance, out XRNode hand))
        {
            _vrCuffing = true;
            _cuffHand = hand;
            _cuffProgress = 0f;
        }
    }

    private void UpdateKeyboard()
    {
        if (!_keyboardR || Keyboard.current == null) return;
        bool held = Keyboard.current.rKey.isPressed && IsNearestCuffable();
        if (held && !_keyboardCuffing) { _keyboardCuffing = true; _cuffProgress = 0f; }
        else if (!held && _keyboardCuffing) { _keyboardCuffing = false; if (!_vrCuffing) _cuffProgress = 0f; }
    }

    /// <summary>Giữ R chỉ còng người gần nhất (xét cả con tin lẫn NPC đang đưa tay).</summary>
    private bool IsNearestCuffable()
    {
        Transform player = PlayerHead();
        if (player == null) return false;
        float mine = FlatDistance(transform.position, player.position);
        foreach (Hostage other in Hostage.Active)
        {
            if (other == _hostage || !other.TryGetComponent(out HostageCuffable c) || !c.CanBeCuffed) continue;
            if (FlatDistance(other.transform.position, player.position) < mine) return false;
        }
        foreach (NPC npc in NPC.Active)
        {
            if (!npc.TryGetComponent(out NPCCuffable c) || !c.CanBeCuffed) continue;
            if (FlatDistance(npc.transform.position, player.position) < mine) return false;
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
    /// anim Cuffed, thoại "Cuffed", <c>Hostage.OnRestrained</c>, model còng gắn vào cổ tay.
    /// </summary>
    /// <param name="cuffsPrefab">
    /// Model còng gắn vào cổ tay con tin. Để null thì dùng Cuffs Prefab đặt sẵn trên component này.
    /// </param>
    /// <returns>false khi con tin không còng được nữa (chưa đầu hàng / đã bị còng / đã chết / đồng đội AI đang còng).</returns>
    /// <param name="forceSurrender">
    /// Con tin chưa đầu hàng thì ép nó đầu hàng rồi còng luôn, thay vì từ chối. Người chơi đã đưa
    /// được cặp còng tới sát cổ tay thì coi như con tin đã chịu thua — bắt phải hô hàng trước mới
    /// còng được là chỗ hay làm người chơi tưởng tính năng hỏng (bóp cò mà không có gì xảy ra).
    /// </param>
    /// <param name="surrenderDelay">
    /// Ép đầu hàng thì chờ bấy nhiêu giây rồi mới khoá còng, để kịp thấy nhịp quỳ xuống giơ tay
    /// trước khi sang tư thế bị còng. 0 = còng ngay trong frame đó.
    /// </param>
    public bool CuffNow(GameObject cuffsPrefab = null, bool forceSurrender = false, float surrenderDelay = 0.4f)
    {
        if (_aiCuffer != null) return false;

        if (IsCuffable)
        {
            CancelCuffing();
            CompleteCuff(null, cuffsPrefab);
            return _hostage.IsRestrained;
        }

        if (!forceSurrender || !CanForceSurrender || _forcedCuffPending) return false;

        CancelCuffing();

        // Animator vào state Cuffed qua Any State với điều kiện (trigger Restrain + bool
        // Surrendered), nên phải Surrender() trước, nếu không trigger bắn ra rơi vào hư không.
        if (!_hostage.IsSurrendered && !_hostage.Surrender()) return false;

        StartCoroutine(ForcedCuffRoutine(cuffsPrefab, surrenderDelay));
        return true;
    }

    /// <summary>Còn sống, chưa bị còng: ép đầu hàng rồi còng được, dù hiện chưa giơ tay.</summary>
    public bool CanForceSurrender => _hostage != null && !_hostage.IsDead && !_hostage.IsRestrained;

    private bool _forcedCuffPending;

    private IEnumerator ForcedCuffRoutine(GameObject cuffsPrefab, float delay)
    {
        _forcedCuffPending = true;

        if (delay > 0f) yield return new WaitForSeconds(delay);

        _forcedCuffPending = false;

        // Trong lúc chờ con tin có thể chết, hoặc bị đồng đội AI còng mất.
        if (IsCuffable && _aiCuffer == null) CompleteCuff(null, cuffsPrefab);
    }

    private void CompleteCuff(XRNode? hand, GameObject cuffsPrefabOverride = null)
    {
        if (!_hostage.Restrain()) return;

        GameObject cuffs = cuffsPrefabOverride != null ? cuffsPrefabOverride : _cuffsPrefab;

        if (_cuffClip != null) AudioSource.PlayClipAtPoint(_cuffClip, _cuffPoint.position);
        if (hand.HasValue) PlayerCuffInput.Haptic(hand.Value, 0.6f, 0.15f);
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
    /// <see cref="CuffAnimFinished"/>.
    ///
    /// Cặp còng trên tay người chơi nghe tín hiệu này để biến đi: xoá ngay lúc bóp cò thì cặp
    /// còng bốc hơi trong khi con tin còn đang quỳ xuống, nhìn như lỗi hơn là như một động tác.
    ///
    /// Có hạn chót (<see cref="_cuffAnimTimeout"/>): con tin chết giữa chừng, Animator bị đổi, hay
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
            _handsBehind = false; // anim Cuffed đã giữ tay sau lưng

            // Nhịp giật mình do Hostage hẹn giờ sau khi còng; chờ qua nó rồi mới xét anim.
            float flinchDelay = _hostage != null ? _hostage.CuffFlinchDelay : -1f;
            if (flinchDelay > 0f) yield return new WaitForSeconds(flinchDelay);
            yield return null; // cho trigger Flinch kịp bắn trong frame này

            while (Time.time < deadline &&
                   (_animator.IsInTransition(0) || IsInState("CuffedFlinch")))
                yield return null;
        }

        // Gắn trước rồi mới bắn tín hiệu: cặp còng trên tay người chơi biến đi ở cùng frame mà
        // còng trên cổ tay con tin hiện ra, không có frame nào trống cả hai.
        _handsBehind = false;
        if (cuffsToAttach != null) AttachCuffs(cuffsToAttach);
        if (_animator != null && !_hostage.IsDead) _animator.cullingMode = cullingAfter; // chết: NPCRagdoll tự lo

        CuffAnimFinished?.Invoke(this);
    }

    private bool IsInState(string stateName) =>
        _animator != null && _animator.GetCurrentAnimatorStateInfo(0).IsName(stateName);

    /// <summary>
    /// Gắn model còng vào cổ tay con tin: làm con của <c>CuffPoint</c> (điểm giữa hai cổ tay,
    /// LateUpdate bám theo xương nên còng đi theo mọi anim) rồi đặt đúng local transform đã căn
    /// tay trong Inspector.
    ///
    /// Đặt theo local transform chứ không tự tính từ pivot hay bounds của prefab: pivot của model
    /// còng nằm lệch hẳn khỏi khối lưới, mà "căn cho đẹp" là việc của mắt người - số đã căn một
    /// lần thì cứ dùng lại, máy đoán lại mỗi lần chỉ ra chỗ khác.
    /// </summary>
    private void AttachCuffs(GameObject cuffs)
    {
        if (cuffs == null)
        {
            Debug.LogWarning($"{name}: còng xong nhưng KHÔNG CÓ MODEL CÒNG để gắn. Gán " +
                             "Prefabs/Handcuff.prefab (hoặc HandcuffWorn.prefab) vào ô 'Cuffs " +
                             "Prefab' của HostageCuffable, hoặc của cặp còng (HandcuffTool).", this);
            return;
        }

        UpdateCuffPoint(); // căn theo pose của frame này, không phải frame trước

        Transform parent = _cuffPoint != null ? _cuffPoint : transform;

        GameObject instance = Instantiate(cuffs, parent);
        Transform t = instance.transform;

        t.localPosition = _cuffsLocalPosition;
        t.localRotation = Quaternion.Euler(_cuffsLocalEuler);

        if (_cuffsLocalScale != Vector3.zero)
            t.localScale = _cuffsLocalScale;

        if (_freezeCuffs) FreezeCuffs(instance);

        // Căn xong thì đổi cha sang xương cổ tay, giữ nguyên transform thế giới vừa căn
        // (worldPositionStays = true). CuffPoint chỉ bám vị trí điểm giữa hai cổ tay chứ không lấy
        // hướng xoay của chúng, nên còng để lại dưới CuffPoint sẽ lệch mỗi khi con tin xoay tay;
        // dính vào xương thì đi theo cổ tay cả vị trí lẫn hướng.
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
    /// Cặp còng đã khoá trên tay con tin thì thôi làm vật thể vật lý: tắt Rigidbody (không rơi,
    /// không va), tắt Collider, tắt phần cầm nắm XR và cả HandcuffTool (không ai cầm cặp còng
    /// đang khoá trên cổ tay người khác để đi còng tiếp).
    ///
    /// Tắt chứ không xoá component: xoá Rigidbody lúc XR Grab Interactable còn đó thì Unity chặn,
    /// mà thứ tự xoá đúng lại tuỳ từng prefab.
    /// </summary>
    private static void FreezeCuffs(GameObject instance)
    {
        foreach (Rigidbody body in instance.GetComponentsInChildren<Rigidbody>(true))
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.useGravity = false;
            body.isKinematic = true;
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

    private static Transform PlayerHead() => Camera.main != null ? Camera.main.transform : null;

    private static float FlatDistance(Vector3 a, Vector3 b)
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
