using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using VRSwat.Restraints;

/// <summary>
/// Còng tay NPC đã đầu hàng bằng tay VR.
///
/// - NPC quỳ giơ tay (Comply). Người chơi lại gần (PresentDistance): NPC quay về phía người chơi và
///   đưa 2 tay ra trước ngực, cổ tay sát nhau (IK đè lên anim Comply), đầu nhìn người chơi.
/// - Người chơi đưa tay tới cổ tay NPC, bấm nút còng (chọn ở PlayerCuffInput > Enemy Cuff Button, mặc định Grip)
///   và GIỮ CuffTime giây (giống giữ phím trong SWAT 4)
///   -> NPC.Restrain(): anim Cuffed (tay ra sau lưng), hiện còng (nếu có prefab). Buông sớm thì hủy.
/// - Hoặc cầm cặp còng (Prefabs/Handcuff.prefab, có HandcuffTool), chĩa vào NPC rồi bóp cò:
///   HandcuffTool gọi <see cref="CuffNow"/>. Đường này không cần giữ nút, và bật Force Surrender thì
///   NPC chưa quỳ cũng bị ép đầu hàng rồi còng luôn. Hai đường còng cùng hạ cánh ở CompleteCuff nên
///   kết quả giống nhau: anim Cuffed, thoại Cuffed, nhịp giật mình, model còng gắn vào cổ tay.
/// - Người chơi lùi xa thì NPC rút tay về tư thế giơ tay.
///
/// Gắn lên object gốc của NPC (cùng NPC). Script tự tạo điểm còng ở giữa 2 cổ tay và gắn NPCHandsIK
/// lên object có Animator (Animator Controller cần bật IK Pass ở Base Layer).
/// Test không cần kính: đứng gần NPC, giữ phím R. Hoặc tick "Test Cuffed Anim" để NPC đầu hàng rồi bị còng ngay.
/// </summary>
[RequireComponent(typeof(NPC))]
public class NPCCuffable : MonoBehaviour
{
    /// <summary>Cổ tay nào làm cha của cặp còng đã khoá.</summary>
    public enum WristSide { Left, Right }

    [Header("Đưa tay ra")]
    [Tooltip("Người chơi (đầu) trong khoảng này thì NPC đưa tay ra cho còng.")]
    [SerializeField] private float _presentDistance = 2.2f;
    [Tooltip("Thời gian blend tay ra / về (giây).")]
    [SerializeField] private float _blendTime = 0.5f;
    [Tooltip("Khoảng cách 2 cổ tay ra trước so với gốc NPC (m).")]
    [SerializeField] private float _handsForward = 0.36f;
    [Tooltip("Độ cao 2 cổ tay so với gốc NPC khi quỳ (m).")]
    [SerializeField] private float _handsHeight = 0.8f;
    [Tooltip("Nửa khoảng cách giữa 2 cổ tay (m).")]
    [SerializeField] private float _wristGap = 0.06f;
    [Tooltip("Quay mặt về người chơi khi đưa tay (độ/giây). 0 = không quay.")]
    [SerializeField] private float _turnSpeed = 90f;
    [Tooltip("Đầu hàng (kể cả đã bị còng) thì luôn quay mặt về phía người chơi, ở bất kỳ khoảng cách nào (trừ lúc đồng đội AI đang còng).")]
    [SerializeField] private bool _alwaysFacePlayer = true;
    [Tooltip("Lúc người chơi bắt đầu còng (và sau khi đã bị còng) thì NPC quay LƯNG lại phía người " +
             "chơi, cho đúng động tác còng tay ra sau lưng. Tắt thì vẫn quay mặt về người chơi như cũ.")]
    [SerializeField] private bool _turnAwayWhenCuffing = true;

    [Header("Còng")]
    [Tooltip("Giữ nút còng trên cổ tay NPC bao lâu thì còng xong (giây).")]
    [SerializeField] private float _cuffTime = 1f;
    [Tooltip("Tay người chơi phải gần cổ tay NPC trong khoảng này mới còng được (m).")]
    [SerializeField] private float _maxHandDistance = 0.45f;
    [Tooltip("Model còng gắn vào cổ tay sau khi còng xong (bản HandcuffWorn, không cầm lại được).")]
    [SerializeField] private GameObject _cuffsPrefab;
    [SerializeField] private AudioClip _cuffClip;
    [Tooltip("Còng xong thì NPC hô một câu (NPCVoiceLine.Cuffed), giống con tin.")]
    [SerializeField] private bool _sayWhenCuffed = true;
    [Tooltip("Còng xong bao lâu thì giật mình một nhịp (state CuffedFlinch, qua trigger Flinch). " +
             "0 = giật ngay trong frame còng; số âm = không giật, chỉ giữ tư thế Cuffed.")]
    [SerializeField] private float _cuffFlinchDelay = 0.6f;

    [Header("Model còng gắn vào cổ tay")]
    [Tooltip("Tự khớp cặp còng vào hai cổ tay theo tư thế thật của rig: tâm mỗi vòng còng đặt lên " +
             "đúng xương cổ tay (trái / phải), trục vòng dọc theo cẳng tay. Không phụ thuộc rig, nên " +
             "không cần căn tay Cuffs Local Position / Euler. Tắt thì dùng offset tay như cũ.")]
    [SerializeField] private bool _fitCuffsToWrists = true;

    [Tooltip("Tâm vòng còng thứ nhất (gắn cổ tay TRÁI) trong toạ độ local của model còng " +
             "(trước scale). Mặc định đo từ Prefabs/Handcuff.prefab.")]
    [SerializeField] private Vector3 _cuffRingLeft = new Vector3(-916.5f, 768.9f, 673.1f);

    [Tooltip("Tâm vòng còng thứ hai (gắn cổ tay PHẢI) trong toạ độ local của model còng.")]
    [SerializeField] private Vector3 _cuffRingRight = new Vector3(-2300.5f, 681f, 673.1f);

    [Tooltip("Trục xuyên qua lỗ vòng còng (local của model còng). Được đặt dọc theo cẳng tay.")]
    [SerializeField] private Vector3 _cuffRingAxis = Vector3.up;

    [Tooltip("Dời vòng còng từ khớp cổ tay lùi về phía khuỷu tay bấy nhiêu mét (vòng còng ôm " +
             "cổ tay chứ không ôm bàn tay).")]
    [SerializeField] private float _cuffRingBackOffset = 0.03f;

    [Tooltip("Vị trí cặp còng so với CuffPoint (local, m). Chỉ dùng khi TẮT Fit Cuffs To Wrists. Mặc định lấy đúng số đã căn tay trên " +
             "con tin: còng nằm vắt ngang hai cổ tay chắp sau lưng. Rig NPC khác rig con tin thì " +
             "căn lại bằng 'Test: Gắn model còng ngay'.")]
    [SerializeField] private Vector3 _cuffsLocalPosition = new Vector3(0.1543f, 0.0081f, -0.0948f);

    [Tooltip("Góc xoay cặp còng so với CuffPoint (local, độ).")]
    [SerializeField] private Vector3 _cuffsLocalEuler = new Vector3(52.909f, 0f, 0f);

    [Tooltip("Scale của cặp còng. Model dựng theo đơn vị mm nên 0.0001 mới ra cỡ thật. Để " +
             "(0,0,0) thì giữ nguyên scale của prefab.")]
    [SerializeField] private Vector3 _cuffsLocalScale = new Vector3(0.0001f, 0.0001f, 0.0001f);

    [Tooltip("Tắt Rigidbody / Collider / XR Grab trên cặp còng vừa gắn. BẮT BUỘC bật khi dùng " +
             "thẳng Prefabs/Handcuff.prefab: còn Rigidbody thì còng rơi khỏi cổ tay ngay, còn XR " +
             "Grab thì người chơi cầm lại được cặp còng đang khoá trên tay NPC.")]
    [SerializeField] private bool _freezeCuffs = true;

    [Tooltip("Căn còng theo CuffPoint xong thì gắn hẳn vào xương cổ tay: cặp còng dính theo cổ " +
             "tay trong mọi anim sau đó (giật mình, trúng đạn, chết).")]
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
    [Tooltip("Phím test trong Editor: giữ để còng NPC gần nhất đang đưa tay.")]
    [SerializeField] private bool _keyboardR = true;

    [Header("Test")]
    [Tooltip("Tick (kể cả lúc đang Play): NPC đầu hàng ngay rồi sau TestRestrainDelay giây bị còng (anim Cuffed).")]
    [SerializeField] private bool _testCuffedAnim;
    [Tooltip("Chờ bao lâu sau khi đầu hàng mới còng (giây), để xem hết anim quỳ giơ tay.")]
    [SerializeField] private float _testRestrainDelay = 2f;

    private NPC _npc;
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

    /// <summary>0-1: NPC đang đưa tay ra tới đâu.</summary>
    public float PresentWeight => _weight;

    /// <summary>0-1: tiến độ còng (đang giữ nút).</summary>
    public float CuffProgress => _cuffTime <= 0f ? 1f : Mathf.Clamp01(_cuffProgress / _cuffTime);

    /// <summary>Đang đưa tay ra đủ để còng.</summary>
    public bool CanBeCuffed => _npc != null && Cuffable && _weight > 0.7f;

    private bool Cuffable => _npc.IsSurrendered && !_npc.IsRestrained && !_npc.IsDead;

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
    public bool IsCuffable => _npc != null && Cuffable;

    /// <summary>Còn sống, chưa bị còng: ép đầu hàng rồi còng được, dù hiện chưa giơ tay.</summary>
    public bool CanForceSurrender => _npc != null && !_npc.IsDead && !_npc.IsRestrained;

    /// <summary>
    /// Bắn ra khi chuỗi anim bị còng đã chạy xong (Cuffed -> CuffedFlinch -> Cuffed), hoặc khi
    /// hết hạn chờ. Cặp còng cầm tay (HandcuffTool) nghe tín hiệu này để tự xoá khỏi tay người chơi.
    /// </summary>
    public event System.Action<NPCCuffable> CuffAnimFinished;

    /// <summary>Đang bị một đồng đội AI còng.</summary>
    public bool IsAICuffing => _aiCuffer != null;

    /// <summary>Đồng đội bắt đầu còng: người chơi không còng chen được, NPC không đưa tay về phía người chơi.</summary>
    public bool BeginAICuff(Object cuffer)
    {
        if (!IsCuffable || (_aiCuffer != null && _aiCuffer != cuffer)) return false;
        if (_aiCuffer != cuffer) _aiProgress = 0f;
        _aiCuffer = cuffer;
        _handsBehind = true;
        CancelCuffing();
        return true;
    }

    /// <summary>Tiếp tục còng; đủ duration giây thì còng xong (NPC.Restrain) và trả true.</summary>
    public bool TickAICuff(Object cuffer, float deltaTime, float duration)
    {
        if (_aiCuffer != cuffer || !IsCuffable) return false;
        _aiProgress += deltaTime;
        if (_aiProgress < duration) return false;
        _aiCuffer = null;
        _aiProgress = 0f;
        CompleteCuff(null);
        return _npc.IsRestrained;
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
        _npc = GetComponent<NPC>();
        _animator = GetComponentInChildren<Animator>();
        if (_animator != null && _animator.isHuman)
        {
            _leftHand = _animator.GetBoneTransform(HumanBodyBones.LeftHand);
            _rightHand = _animator.GetBoneTransform(HumanBodyBones.RightHand);
            _ik = _animator.GetComponent<NPCHandsIK>();
            if (_ik == null) _ik = _animator.gameObject.AddComponent<NPCHandsIK>();
        }
        CreateCuffPoint();
    }

    private void Start() => _ = PlayerCuffInput.Instance; // tạo sớm để đọc nút từ đầu

    private void CreateCuffPoint()
    {
        var go = new GameObject("CuffPoint");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0f, _handsHeight, _handsForward);
        _cuffPoint = go.transform;
    }

    private void Update()
    {
        if (UpdateTest()) return;

        Transform player = PlayerHead();
        bool want = Cuffable && _aiCuffer == null && player != null && FlatDistance(transform.position, player.position) <= _presentDistance;

        // Đang còng dở thì giữ tay ra dù người chơi hơi lùi.
        if (_vrCuffing || _keyboardCuffing) want |= Cuffable;

        float step = _blendTime <= 0f ? 1f : Time.deltaTime / _blendTime;
        _weight = Mathf.MoveTowards(_weight, want ? 1f : 0f, step);

        _behindWeight = Mathf.MoveTowards(_behindWeight, _handsBehind && !_npc.IsDead ? 1f : 0f, step);

        bool away = TurnAwayActive;
        bool face = want || away || (_alwaysFacePlayer && _npc.IsSurrendered && !_npc.IsDead && _aiCuffer == null);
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
        if (!_testCuffedAnim || _npc.IsDead || _npc.IsRestrained)
        {
            _testRestrainAt = -1f;
            return false;
        }

        if (!_npc.IsSurrendered)
        {
            _npc.Surrender();
            _testRestrainAt = Time.time + _testRestrainDelay;
        }
        else if (_testRestrainAt < 0f)
        {
            _testRestrainAt = Time.time + _testRestrainDelay;
        }

        _weight = 0f;
        if (_ik != null) _ik.Weight = 0f;
        CancelCuffing();

        if (_npc.IsSurrendered && Time.time >= _testRestrainAt) CompleteCuff(null);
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
        // Lòng bàn tay úp vào nhau, ngón tay chỉ ra trước.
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
    /// NPC xoay thêm nữa thì hai bên quay vòng quanh nhau.
    /// </summary>
    private bool TurnAwayActive =>
        _turnAwayWhenCuffing && _aiCuffer == null && !_npc.IsDead &&
        (_vrCuffing || _keyboardCuffing || _forcedCuffPending || _npc.IsRestrained);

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
    /// Khoảng cách tay - cổ tay còn được tính là "đang giữ nút còng". Lúc NPC quay lưng lại, hai
    /// cổ tay xoay theo người và chạy ra xa tay người chơi cả nửa vòng; không nới khoảng cách ở đây
    /// thì vừa bấm nút là lượt còng tự huỷ ngay giữa chừng. Lúc BẮT ĐẦU bấm vẫn xét
    /// <see cref="_maxHandDistance"/> như cũ, nên vẫn phải đưa tay tới đúng cổ tay mới còng được.
    /// </summary>
    private float HoldDistance =>
        TurnAwayActive ? _maxHandDistance + _handsForward * 2f + 0.2f : _maxHandDistance;

    private void UpdateVRInput()
    {
        PlayerCuffInput input = PlayerCuffInput.Instance;
        if (_vrCuffing)
        {
            if (!input.IsHolding(PlayerCuffInput.Target.Enemy, _cuffHand, _cuffPoint.position, HoldDistance))
            {
                _vrCuffing = false;
                if (!_keyboardCuffing) _cuffProgress = 0f;
            }
        }
        else if (input.TryBeginCuff(PlayerCuffInput.Target.Enemy, _cuffPoint.position, _maxHandDistance, out XRNode hand))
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

    private bool IsNearestCuffable()
    {
        Transform player = PlayerHead();
        if (player == null) return false;
        float mine = FlatDistance(transform.position, player.position);
        foreach (NPC other in NPC.Active)
        {
            if (other == _npc || !other.TryGetComponent(out NPCCuffable c) || !c.CanBeCuffed) continue;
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
    /// anim Cuffed, thoại "Cuffed", <c>NPC.OnRestrained</c>, model còng gắn vào cổ tay.
    /// </summary>
    /// <param name="cuffsPrefab">
    /// Model còng gắn vào cổ tay NPC. Để null thì dùng Cuffs Prefab đặt sẵn trên component này.
    /// </param>
    /// <param name="forceSurrender">
    /// NPC chưa đầu hàng thì ép nó đầu hàng rồi còng luôn, thay vì từ chối. Người chơi đã đưa được
    /// cặp còng tới sát cổ tay thì coi như nó đã chịu thua — bắt phải hô hàng trước mới còng được
    /// là chỗ hay làm người chơi tưởng tính năng hỏng (bóp cò mà không có gì xảy ra).
    /// </param>
    /// <param name="surrenderDelay">
    /// Ép đầu hàng thì chờ bấy nhiêu giây rồi mới khoá còng, để kịp thấy nhịp quỳ xuống giơ tay
    /// trước khi sang tư thế bị còng. 0 = còng ngay trong frame đó.
    /// </param>
    /// <returns>false khi NPC không còng được nữa (đã bị còng / đã chết / đồng đội AI đang còng).</returns>
    public bool CuffNow(GameObject cuffsPrefab = null, bool forceSurrender = false, float surrenderDelay = 0.4f)
    {
        if (_aiCuffer != null) return false;

        if (IsCuffable)
        {
            CancelCuffing();
            CompleteCuff(null, cuffsPrefab);
            return _npc.IsRestrained;
        }

        if (!forceSurrender || !CanForceSurrender || _forcedCuffPending) return false;

        CancelCuffing();

        // Animator vào state Cuffed qua Any State với điều kiện (trigger Restrain + bool
        // Surrendered), nên phải Surrender() trước, nếu không trigger bắn ra rơi vào hư không.
        if (!_npc.IsSurrendered && !_npc.Surrender()) return false;

        StartCoroutine(ForcedCuffRoutine(cuffsPrefab, surrenderDelay));
        return true;
    }

    private bool _forcedCuffPending;

    /// <summary>
    /// Ép đầu hàng rồi còng. Khác con tin một chỗ: <c>NPC.Surrender()</c> có thể hoãn việc quỳ
    /// (đang ném lựu đạn thì chờ ném xong mới đầu hàng), nên phải chờ tới lúc IsSurrendered thật
    /// chứ không chỉ chờ đủ surrenderDelay giây — còng khi chưa quỳ thì trigger Restrain rơi vào
    /// hư không và NPC đứng nguyên như không có gì xảy ra.
    /// </summary>
    private IEnumerator ForcedCuffRoutine(GameObject cuffsPrefab, float delay)
    {
        _forcedCuffPending = true;

        float surrenderDeadline = Time.time + Mathf.Max(delay, 0f) + 3f;
        while (Time.time < surrenderDeadline && !_npc.IsDead && !_npc.IsSurrendered)
            yield return null;

        if (delay > 0f) yield return new WaitForSeconds(delay);

        _forcedCuffPending = false;

        // Trong lúc chờ NPC có thể chết, hoặc bị đồng đội AI còng mất.
        if (IsCuffable && _aiCuffer == null)
        {
            CompleteCuff(null, cuffsPrefab);
            yield break;
        }

        // Ép đầu hàng không thành (NPC chết / bị còng tranh / không chịu quỳ): vẫn phải bắn tín
        // hiệu, vì cặp còng cầm tay đã khoá cò và đang chờ đúng tín hiệu này — không bắn thì nó
        // kẹt trên tay người chơi vĩnh viễn.
        Debug.LogWarning($"{name}: ép đầu hàng để còng không thành (dead={_npc.IsDead}, " +
                         $"surrendered={_npc.IsSurrendered}, restrained={_npc.IsRestrained}).", this);
        CuffAnimFinished?.Invoke(this);
    }

    private void CompleteCuff(XRNode? hand, GameObject cuffsPrefabOverride = null)
    {
        if (!_npc.Restrain()) return;

        GameObject cuffs = cuffsPrefabOverride != null ? cuffsPrefabOverride : _cuffsPrefab;

        if (_cuffClip != null) AudioSource.PlayClipAtPoint(_cuffClip, _cuffPoint.position);
        if (hand.HasValue) PlayerCuffInput.Haptic(hand.Value, 0.6f, 0.15f);
        if (_sayWhenCuffed) _npc.Say(NPCVoiceLine.Cuffed);

        // Nhịp giật mình sau khi còng: hẹn giờ thay vì set cả 2 trigger trong cùng frame, vì
        // trigger Flinch đặt cùng lúc với Restrain sẽ bị tiêu ngay khi vừa vào Cuffed và cắt mất
        // tư thế Cuffed mà người chơi cần thấy.
        if (_cuffFlinchDelay >= 0f) StartCoroutine(FlinchAfter(_cuffFlinchDelay));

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

    private IEnumerator FlinchAfter(float delay)
    {
        if (delay > 0f) yield return new WaitForSeconds(delay);
        if (!_npc.IsDead && _npc.IsRestrained) _npc.Flinch();
    }

    /// <summary>
    /// Chờ chuỗi anim bị còng chạy hết (Cuffed -> CuffedFlinch -> về lại Cuffed) rồi bắn
    /// <see cref="CuffAnimFinished"/>.
    ///
    /// Cặp còng trên tay người chơi nghe tín hiệu này để biến đi: xoá ngay lúc bóp cò thì cặp
    /// còng bốc hơi trong khi NPC còn đang quỳ xuống, nhìn như lỗi hơn là như một động tác.
    ///
    /// Có hạn chót (<see cref="_cuffAnimTimeout"/>): NPC chết giữa chừng, Animator bị đổi, hay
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

            // Nhịp giật mình hẹn ở CompleteCuff; chờ qua nó rồi mới xét anim.
            if (_cuffFlinchDelay > 0f) yield return new WaitForSeconds(_cuffFlinchDelay);
            yield return null; // cho trigger Flinch kịp bắn trong frame này

            while (Time.time < deadline &&
                   (_animator.IsInTransition(0) || IsInState("CuffedFlinch")))
                yield return null;
        }

        // Gắn trước rồi mới bắn tín hiệu: cặp còng trên tay người chơi biến đi ở cùng frame mà
        // còng trên cổ tay NPC hiện ra, không có frame nào trống cả hai.
        _handsBehind = false;
        if (cuffsToAttach != null) AttachCuffs(cuffsToAttach);
        if (_animator != null && !_npc.IsDead) _animator.cullingMode = cullingAfter; // chết: NPCRagdoll tự lo

        CuffAnimFinished?.Invoke(this);
    }

    private bool IsInState(string stateName) =>
        _animator != null && _animator.GetCurrentAnimatorStateInfo(0).IsName(stateName);

    /// <summary>
    /// Gắn model còng vào cổ tay NPC: làm con của <c>CuffPoint</c> (điểm giữa hai cổ tay,
    /// LateUpdate bám theo xương nên còng đi theo mọi anim) rồi đặt đúng local transform đã căn
    /// tay trong Inspector, sau đó đổi cha sang xương cổ tay để còng đi theo cả hướng xoay.
    /// </summary>
    private void AttachCuffs(GameObject cuffs)
    {
        if (cuffs == null)
        {
            Debug.LogWarning($"{name}: còng xong nhưng KHÔNG CÓ MODEL CÒNG để gắn. Gán " +
                             "Prefabs/Handcuff.prefab (hoặc HandcuffWorn.prefab) vào ô 'Cuffs " +
                             "Prefab' của NPCCuffable, hoặc của cặp còng (HandcuffTool).", this);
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

        if (_fitCuffsToWrists) FitCuffsToWrists(t);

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
    /// Đặt cặp còng theo đúng hai cổ tay của pose hiện tại: vòng trái nằm trên xương cổ tay trái,
    /// vòng phải trên cổ tay phải, lỗ vòng dọc theo cẳng tay. Offset tay cố định (căn trên rig con
    /// tin) đặt lên rig Enemy thì lệch hẳn khỏi cổ tay, vì tỉ lệ tay và tư thế Cuffed khác nhau.
    /// </summary>
    private void FitCuffsToWrists(Transform cuffs)
    {
        if (_leftHand == null || _rightHand == null || _animator == null) return;

        Vector3 lw = _leftHand.position, rw = _rightHand.position;
        Transform lf = _animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        Transform rf = _animator.GetBoneTransform(HumanBodyBones.RightLowerArm);

        // Hướng cẳng tay (khuỷu -> cổ tay), lấy trung bình hai tay.
        Vector3 lDir = lf != null ? (lw - lf.position).normalized : Vector3.zero;
        Vector3 rDir = rf != null ? (rw - rf.position).normalized : Vector3.zero;
        lw -= lDir * _cuffRingBackOffset;
        rw -= rDir * _cuffRingBackOffset;

        Vector3 worldRight = rw - lw;
        if (worldRight.sqrMagnitude < 1e-6f) worldRight = transform.right;
        worldRight.Normalize();
        Vector3 worldAxis = Vector3.ProjectOnPlane(lDir + rDir, worldRight);
        if (worldAxis.sqrMagnitude < 1e-6f) worldAxis = Vector3.ProjectOnPlane(-transform.up, worldRight);
        worldAxis.Normalize();

        Vector3 modelRight = (_cuffRingRight - _cuffRingLeft).normalized;
        Vector3 modelAxis = Vector3.ProjectOnPlane(_cuffRingAxis, modelRight).normalized;

        Quaternion world = Quaternion.LookRotation(Vector3.Cross(worldRight, worldAxis), worldAxis);
        Quaternion model = Quaternion.LookRotation(Vector3.Cross(modelRight, modelAxis), modelAxis);
        Quaternion worldRot = world * Quaternion.Inverse(model);

        cuffs.rotation = worldRot;
        // Tâm giữa hai vòng còng trùng tâm giữa hai cổ tay.
        Vector3 midLocal = (_cuffRingLeft + _cuffRingRight) * 0.5f;
        cuffs.position = (lw + rw) * 0.5f - cuffs.TransformVector(midLocal);
    }

    /// <summary>
    /// Cặp còng đã khoá trên tay NPC thì thôi làm vật thể vật lý: tắt Rigidbody (không rơi, không
    /// va), tắt Collider, tắt phần cầm nắm XR và cả HandcuffTool (không ai cầm cặp còng đang khoá
    /// trên cổ tay người khác để đi còng tiếp).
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
        Gizmos.DrawWireSphere(transform.position + transform.up * _handsHeight + transform.forward * _handsForward, _maxHandDistance);
    }
}
