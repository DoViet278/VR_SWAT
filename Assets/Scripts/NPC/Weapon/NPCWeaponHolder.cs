using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Cầm súng cho NPC (đặt cùng GameObject với Animator).
/// - Súng là con của xương tay phải (đã căn sẵn trong prefab) nên luôn đi theo tay phải.
/// - Tay trái dùng IK 2 xương (chạy trong LateUpdate, sau Animator) bám vào NPCWeapon.LeftHandGrip,
///   nên ở mọi anim (đứng, đi, chạy, ngồi, quay, bắn) hai tay luôn khớp với súng.
///   Khi thay đạn, IK tay trái tắt dần để anim reload điều khiển tay trái, gần cuối anim thì bật lại.
/// - Thay đạn: bật trigger Reload / ReloadTactical trên layer UpperBody, phát âm thanh reload và
///   di chuyển model băng đạn (rút ra -> thả / cất -> lấy băng mới -> lắp vào) theo tiến độ của anim.
/// </summary>
[RequireComponent(typeof(Animator))]
public class NPCWeaponHolder : MonoBehaviour
{
    private static readonly int FireHash = Animator.StringToHash("Fire");
    private static readonly int AimStateHash = Animator.StringToHash("Aim");
    private static readonly int FireStateHash = Animator.StringToHash("Fire");
    private static readonly int AimingHash = Animator.StringToHash("Aiming");
    private static readonly int ReloadHash = Animator.StringToHash("Reload");
    private static readonly int ReloadTacticalHash = Animator.StringToHash("ReloadTactical");
    private static readonly int ReloadStateHash = Animator.StringToHash("Reload");
    private static readonly int ReloadTacticalStateHash = Animator.StringToHash("ReloadTactical");
    private static readonly int ThrowStateHash = Animator.StringToHash("Throw");
    private static readonly int DrawGrenadeStateHash = Animator.StringToHash("DrawGrenade");

    /// <summary>Một đoạn của clip âm thanh reload, phát khi anim reload tới normalizedTime At.</summary>
    [System.Serializable]
    public struct SoundCue
    {
        [Range(0f, 1f)] public float At;
        [Tooltip("Giây bắt đầu trong clip âm thanh.")] public float ClipStart;
        [Tooltip("Giây kết thúc trong clip âm thanh.")] public float ClipEnd;

        public SoundCue(float at, float clipStart, float clipEnd)
        {
            At = at;
            ClipStart = clipStart;
            ClipEnd = clipEnd;
        }
    }

    [System.Serializable]
    public struct ReloadTiming
    {
        [Tooltip("Độ dài clip (giây), dùng khi Animator chưa vào state.")]
        public float Duration;
        [Tooltip("normalizedTime tay trái rút băng khỏi súng.")]
        [Range(0f, 1f)] public float MagOut;
        [Tooltip("normalizedTime thả băng cũ xuống đất (reload rỗng) / cất băng cũ vào túi (reload chiến thuật).")]
        [Range(0f, 1f)] public float MagDrop;
        [Tooltip("normalizedTime băng mới xuất hiện trên tay trái (lấy từ túi).")]
        [Range(0f, 1f)] public float MagNew;
        [Tooltip("normalizedTime băng mới được lắp vào súng (nạp đầy đạn).")]
        [Range(0f, 1f)] public float MagIn;
        [Tooltip("normalizedTime bắt đầu bật lại IK tay trái.")]
        [Range(0f, 1f)] public float IkBack;
        [Tooltip("Các đoạn âm thanh reload, sắp theo At tăng dần.")]
        public SoundCue[] Sounds;
    }

    [SerializeField] private NPCWeapon _weapon;
    [SerializeField] private int _upperBodyLayer = 1;

    [Header("Left hand IK")]
    [SerializeField] private bool _leftHandIK = true;
    [SerializeField, Range(0f, 1f)] private float _ikPositionWeight = 1f;
    [SerializeField, Range(0f, 1f)] private float _ikRotationWeight = 1f;
    [Tooltip("Thời gian (giây) bật/tắt IK tay trái.")]
    [SerializeField] private float _ikBlendTime = 0.2f;

    [Header("Vươn tay trái (mở cửa...)")]
    [Tooltip("Thời gian (giây) đưa tay trái từ súng tới điểm vươn và ngược lại.")]
    [SerializeField] private float _reachBlendTime = 0.3f;

    [Header("Aim")]
    [Tooltip("Ngừng gọi KeepAiming() quá thời gian này (giây) thì hạ súng về tư thế thường. " +
             "Giữ súng ngắm giữa các phát bắn để chỉ còn độ giật gốc của anim sFire_M4A1auto.")]
    [SerializeField] private float _aimHoldTime = 0.6f;
    [Tooltip("Xoay thân trên (cột sống / ngực) sau Animator để nòng súng chĩa đúng vào mục tiêu đang ngắm. " +
             "Anim ngắm / bắn tự nó để nòng lệch so với hướng thân (~30°), không chỉnh thì đạn bay chéo so với nòng.")]
    [SerializeField] private bool _aimAtTarget = true;
    [Tooltip("Giơ súng mà không có mục tiêu (KeepAiming() không tham số: đi cảnh giác, xông phòng...): nòng chĩa thẳng theo hướng thân, ngang tầm ngực, thay vì lệch theo anim.")]
    [SerializeField] private bool _aimAheadWhenNoTarget = true;
    [Tooltip("Khoảng cách (m) điểm ngắm phía trước khi không có mục tiêu.")]
    [SerializeField] private float _aimAheadDistance = 10f;
    [Tooltip("AI chỉ bóp cò khi nòng đã chĩa vào mục tiêu, lệch không quá bấy nhiêu độ (IsAimSettledOn).")]
    [SerializeField] private float _readyAimError = 3f;
    [Tooltip("Chờ nòng vào hẳn mục tiêu tối đa bấy nhiêu giây kể từ lúc giơ súng, quá thì cho bắn khi lệch không quá Max Fire Aim Error.")]
    [SerializeField] private float _maxAimSettleTime = 0.8f;
    [Tooltip("Nòng còn lệch mục tiêu quá bấy nhiêu độ thì không bao giờ bắn (địch sát quá nòng, súng đang hạ dở...): AI tự đổi chỗ.")]
    [SerializeField] private float _maxFireAimError = 10f;
    [Tooltip("Góc (độ) tối đa thân trên và tay được xoay thêm để nòng chĩa vào mục tiêu.")]
    [SerializeField, Range(0f, 120f)] private float _maxAimCorrection = 80f;
    [Tooltip("Trong giới hạn trên, phần xoay NGANG (quanh trục đứng) của thân trên tối đa bấy nhiêu độ so với anim. " +
             "Mục tiêu lệch xa hơn thì cả người (chân) quay theo (LookAt), thân trên không vặn lệch khỏi thân dưới.")]
    [SerializeField, Range(0f, 90f)] private float _maxAimYaw = 60f;
    [Tooltip("Cột sống chỉ cúi / ngả thêm tối đa bấy nhiêu độ so với anim để đưa nòng lên xuống; phần còn lại do tay phải xoay " +
             "quanh vai, để không gập lưng khi mục tiêu ở sát hoặc ở thấp.")]
    [SerializeField, Range(0f, 45f)] private float _maxSpinePitch = 15f;
    [Tooltip("Lưng (hông -> cổ) đã cúi / ngả tới bấy nhiêu độ, tính cả độ nghiêng sẵn có của anim, thì cột sống không cúi / ngả thêm.")]
    [SerializeField, Range(0f, 60f)] private float _maxLean = 20f;
    [Tooltip("Thời gian (giây) đưa nòng từ tư thế anim sang chĩa vào mục tiêu và ngược lại.")]
    [SerializeField] private float _aimCorrectionBlend = 0.2f;
    [Tooltip("Tỉ lệ giữ nguyên hướng đầu của anim khi xoay thân trên (1 = đầu không bị kéo theo).")]
    [SerializeField, Range(0f, 1f)] private float _keepHead = 0.7f;

    [Header("Reload")]
    [Tooltip("Đang nấp mà số đạn còn dưới tỉ lệ này thì thay đạn sớm (reload chiến thuật).")]
    [SerializeField, Range(0f, 1f)] private float _tacticalReloadRatio = 0.4f;
    // Mốc đo từ quỹ đạo tay trái của clip reloadM4A1empty / reloadM4A1full so với ổ băng đạn trên súng.
    // Đoạn âm thanh lấy từ "reload empty.wav" / "reload basic.wav" (Knife.PlayerController):
    // tiếng rút băng ~0.62s, lắp băng ~1.85s, gạt khóa nòng ~2.27s (reload empty) / vỗ băng ~2.4s (reload basic).
    [SerializeField] private ReloadTiming _emptyReload = new()
    {
        Duration = 4.083f, MagOut = 0.2f, MagDrop = 0.27f, MagNew = 0.4f, MagIn = 0.72f, IkBack = 0.92f,
        Sounds = new[] { new SoundCue(0.118f, 0.28f, 1.05f), new SoundCue(0.61f, 1.4f, 2.05f), new SoundCue(0.79f, 2.1f, 2.7f) },
    };
    [SerializeField] private ReloadTiming _tacticalReload = new()
    {
        Duration = 3.542f, MagOut = 0.25f, MagDrop = 0.44f, MagNew = 0.5f, MagIn = 0.81f, IkBack = 0.91f,
        Sounds = new[] { new SoundCue(0.155f, 0.28f, 1.15f), new SoundCue(0.683f, 1.4f, 2.15f), new SoundCue(0.82f, 2.25f, 2.8f) },
    };

    private Animator _animator;
    private NPC _npc;
    private NPCWeaponWallAvoid _wallAvoid;
    private NPCGrenadeThrower _thrower;
    private Transform _clavicle, _upperArm, _foreArm, _hand;
    private Transform[] _leftFingers;
    private float _ikWeight = 1f;
    private float _aimUntil;
    private GameObject _aimTarget;
    private Vector3 _aimPoint;
    private bool _hasAimPoint;
    private float _aimWeight;
    private float _wallSuppress; // 1 = đang tránh tường: không chỉnh nòng bằng thân trên
    private float _pitchWeight = 1f; // 0 = súng đang hạ bằng tay (đường bắn bị chắn): thân trên chỉ xoay ngang, không gập lưng
    private float AimCorrectionWeightNow => _aimWeight * (1f - _wallSuppress);
    private bool _wasAiming;
    private float _aimStart;
    private int _aimErrorFrame = -10;
    private Transform _hips, _spine, _chest, _upperChest, _neck, _head, _gunArm;
    private Renderer[] _renderers;
    private bool _hasAimingParam;

    private bool _reloading;
    private bool _tactical;
    private float _reloadStart;
    private int _step;
    private int _soundIndex;
    private bool _enteredState;
    private Vector3 _magInHandPos;
    private Quaternion _magInHandRot;
    private bool _hasMagInHandPose;

    private Vector3 _reachPos;
    private float _reachWeight;
    private bool _reachWanted;

    public NPCWeapon Weapon => _weapon;

    private Transform _stowedFrom;
    private Vector3 _stowedLocalPos;
    private Quaternion _stowedLocalRot;

    /// <summary>Súng đang đeo trên người (rảnh hai tay, vd. còng tay): không bắn, không thay đạn, tay trái không bám súng.</summary>
    public bool IsStowed { get; private set; }

    /// <summary>Đeo súng vào xương bone, đặt theo pose thế giới cho trước.</summary>
    public void Stow(Transform bone, Vector3 position, Quaternion rotation)
    {
        if (_weapon == null || bone == null || IsStowed) return;
        if (_reloading) CancelReload();
        StopAiming();
        Transform w = _weapon.transform;
        _stowedFrom = w.parent;
        _stowedLocalPos = w.localPosition;
        _stowedLocalRot = w.localRotation;
        w.SetParent(bone, true);
        w.SetPositionAndRotation(position, rotation);
        _ikWeight = 0f;
        IsStowed = true;
    }

    /// <summary>Lấy súng về lại tay phải.</summary>
    public void Unstow()
    {
        if (!IsStowed) return;
        IsStowed = false;
        if (_weapon == null || _stowedFrom == null) return;
        Transform w = _weapon.transform;
        w.SetParent(_stowedFrom, true);
        w.localPosition = _stowedLocalPos;
        w.localRotation = _stowedLocalRot;
    }

    /// <summary>Xương vai trái (gốc IK tay trái), không phải rig người thì null.</summary>
    public Transform LeftShoulder => _upperArm;

    /// <summary>Chiều dài tay trái (vai - khuỷu - cổ tay), mét.</summary>
    public float LeftArmLength => _upperArm != null && _foreArm != null && _hand != null
        ? Vector3.Distance(_upperArm.position, _foreArm.position) + Vector3.Distance(_foreArm.position, _hand.position)
        : 0.6f;

    [Header("Ngón tay trái ôm súng")]
    [Tooltip("Góc xoay (độ, local) của 15 đốt ngón tay trái khi đỡ dưới ốp súng: cái, trỏ, giữa, áp út, út; mỗi ngón 3 đốt từ gốc ra ngọn. " +
             "Khớp với điểm LeftHandGrip của NPC_Rifle.")]
    [SerializeField] private Vector3[] _leftGripFingers =
    {
        new(25f, 353f, 340f), new(14f, 0f, 0f), new(10f, 0f, 0f),
        new(3f, 0f, 3f), new(53f, 0f, 0f), new(29f, 0f, 0f),
        new(38f, 0f, 3f), new(42f, 0f, 0f), new(23f, 0f, 0f),
        new(42f, 0f, 4f), new(47f, 0f, 0f), new(25f, 0f, 0f),
        new(41f, 0f, 6f), new(45f, 0f, 0f), new(25f, 0f, 0f),
    };
    [Tooltip("Tay trái chưa với tới súng thì đưa vai trái ra trước tối đa bấy nhiêu độ.")]
    [SerializeField, Range(0f, 30f)] private float _maxShoulderReach = 25f;

    // Hướng bàn tay (so với súng) lúc rời súng để vươn tới điểm khác: úp xuống, không ngửa như lúc đỡ súng.
    private static readonly Quaternion ReachHandRotation = Quaternion.Euler(81.3f, 76.3f, 34.5f);

    /// <summary>Tay trái đang rời súng để vươn tới điểm khác (hoặc đang quay về súng).</summary>
    public bool IsReaching => _reachWanted || _reachWeight > 0f;

    /// <summary>Mức tay trái đã tới điểm vươn (0 = ở súng, 1 = tới nơi).</summary>
    public float ReachWeight => _reachWeight;

    /// <summary>
    /// Đưa tay trái tới worldPos (gọi mỗi frame để bám điểm đang chuyển động, vd. tay nắm cửa đang quay).
    /// Trong lúc vươn: súng hạ, không bắn, tay trái thôi bám súng.
    /// </summary>
    public void ReachLeftHand(Vector3 worldPos)
    {
        _reachPos = worldPos;
        _reachWanted = true;
    }

    /// <summary>Thu tay trái về súng.</summary>
    public void ReleaseLeftHand() => _reachWanted = false;
    public bool HasWeapon => _weapon != null;
    public bool IsReloading => _reloading;
    /// <summary>Đang rút / ném bom: không bắn, không thay đạn, tay trái không bám súng.</summary>
    public bool IsThrowing => _thrower != null && _thrower.IsBusy;

    /// <summary>Hết sạch đạn: băng trên súng rỗng và túi trên hông hết băng.</summary>
    public bool IsOutOfAmmo => _weapon == null || _weapon.IsOutOfAmmo;

    public bool NeedsReload =>_weapon != null && _weapon.IsEmpty && _weapon.CanReload;

    /// <summary>Băng còn ít đạn, nên thay sớm khi đang an toàn (ngồi nấp).</summary>
    public bool WantsTacticalReload => _weapon != null && !_reloading && !_weapon.IsEmpty && _weapon.CanReload
                                       && _weapon.Ammo < _weapon.MagazineSize * _tacticalReloadRatio;

    /// <summary>Còn đạn và không đang thay đạn.</summary>
    public bool CanFire => _weapon != null && !IsStowed && !_reloading && !IsThrowing && !IsReaching && !_weapon.IsEmpty && (_npc == null || !_npc.IsDead && !_npc.IsComplying);

    private void Awake()
    {
        _animator = GetComponent<Animator>();
        _npc = GetComponent<NPC>();
        _thrower = GetComponent<NPCGrenadeThrower>();
        // Sát tường: hạ / kéo súng lại để nòng không chọc xuyên tường (chỉ rig humanoid).
        if (_animator.isHuman && !TryGetComponent(out _wallAvoid)) _wallAvoid = gameObject.AddComponent<NPCWeaponWallAvoid>();
        if (_weapon == null) _weapon = GetComponentInChildren<NPCWeapon>(true);
        if (_animator.isHuman)
        {
            _upperArm = _animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            _foreArm = _animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            _hand = _animator.GetBoneTransform(HumanBodyBones.LeftHand);
            _clavicle = _animator.GetBoneTransform(HumanBodyBones.LeftShoulder);
            _leftFingers = new Transform[15];
            for (int i = 0; i < _leftFingers.Length; i++)
                _leftFingers[i] = _animator.GetBoneTransform(HumanBodyBones.LeftThumbProximal + i);
            _hips = _animator.GetBoneTransform(HumanBodyBones.Hips);
            _spine = _animator.GetBoneTransform(HumanBodyBones.Spine);
            _chest = _animator.GetBoneTransform(HumanBodyBones.Chest);
            _upperChest = _animator.GetBoneTransform(HumanBodyBones.UpperChest);
            _neck = _animator.GetBoneTransform(HumanBodyBones.Neck);
            _head = _animator.GetBoneTransform(HumanBodyBones.Head);
            _gunArm = _animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        }
        _renderers = GetComponentsInChildren<SkinnedMeshRenderer>(true);
        if (_weapon != null) _weapon.SetOwner(transform);
        foreach (AnimatorControllerParameter p in _animator.parameters)
            if (p.nameHash == AimingHash && p.type == AnimatorControllerParameterType.Bool) _hasAimingParam = true;
    }

    /// <summary>
    /// Giữ súng ở tư thế ngắm (state Aim trên layer UpperBody = khung đầu của anim bắn), nòng chĩa thẳng theo hướng thân
    /// (không có mục tiêu cụ thể; có thì dùng KeepAiming(target) / KeepAiming(point)).
    /// Gọi mỗi frame khi NPC đứng yên chuẩn bị / đang bắn. Không gọi nữa thì sau _aimHoldTime súng tự hạ xuống.
    /// </summary>
    public void KeepAiming()
    {
        _aimUntil = Time.time + _aimHoldTime;
        _aimTarget = null;
        _hasAimPoint = false;
    }

    /// <summary>Như KeepAiming(), và chĩa nòng súng vào target (ngực / thân), bám theo khi target di chuyển.</summary>
    public void KeepAiming(GameObject target)
    {
        _aimUntil = Time.time + _aimHoldTime;
        _aimTarget = target;
        _hasAimPoint = false; // bám theo target; target mất (chết, bị hủy) thì chĩa thẳng phía trước, không về điểm cũ
        _aimThrough = false;
    }

    /// <summary>Như KeepAiming(), và chĩa nòng súng vào điểm point (cửa, chỗ thấy địch lần cuối...).</summary>
    public void KeepAiming(Vector3 point)
    {
        _aimUntil = Time.time + _aimHoldTime;
        _aimTarget = null;
        _aimPoint = point;
        _hasAimPoint = true;
        _aimThrough = false;
    }

    /// <summary>
    /// Như KeepAiming(point) nhưng cố ý chĩa qua người / vật đứng giữa, không xét đường bắn (nghi phạm kề nòng vào đầu con
    /// tin làm lá chắn). Chỉ để giữ tư thế, không dùng để bắn.
    /// </summary>
    public void KeepAimingThrough(Vector3 point)
    {
        KeepAiming(point);
        _aimThrough = true;
        _heldAtGunpoint = null;
    }

    private bool _aimThrough;

    // Vai phải (chỗ tì báng súng) tính từ chân, và điểm ngắm xa phía sau đầu (điểm sát nòng quá thì bị bỏ qua).
    private const float ShoulderHeight = 1.45f, ShoulderSide = 0.18f, BeyondHead = 3f;

    /// <summary>
    /// Kề nòng vào đầu người đứng / quỳ ngay trước mặt (nghi phạm khống chế con tin, đồng đội chờ còng): ngắm điểm xa trên đường
    /// vai -> đầu. Gốc tính từ chân chứ không từ đầu nòng: đầu nòng chạy theo hướng ngắm, lấy nó làm gốc thì nòng xoay dần đi.
    /// </summary>
    /// <param name="person">Người đang bị kề súng: tay giơ / vai họ ngay trước nòng không tính là vật cản phải hạ súng.</param>
    public void KeepAimingAtHead(Vector3 head, Transform person)
    {
        Transform self = _npc != null ? _npc.transform : transform;
        Vector3 dir = head - (self.position + Vector3.up * ShoulderHeight + self.right * ShoulderSide);
        KeepAimingThrough(head + (dir.sqrMagnitude > 0.0025f ? dir.normalized : self.forward) * BeyondHead);
        _heldAtGunpoint = person;
    }

    private Transform _heldAtGunpoint;

    /// <summary>Người đang bị kề súng vào đầu (KeepAimingAtHead), null nếu không.</summary>
    public Transform HeldAtGunpoint => _aimThrough && Time.time < _aimUntil ? _heldAtGunpoint : null;

    /// <summary>
    /// Địch gần hơn ngần này (m, ngang, tâm tới tâm) thì phải lùi / lách ra: súng giơ lên thì đầu nòng cách mình gần 1 m, đã
    /// chạm hoặc vượt qua người đứng sát, không chĩa vào ngực nó được.
    /// </summary>
    public const float MinEngageDistance = 1.4f;

    /// <summary>Hạ súng ngay (ngồi nấp, di chuyển...).</summary>
    public void StopAiming()
    {
        _aimUntil = 0f;
        _aimTarget = null;
        _hasAimPoint = false;
    }

    /// <summary>Mức nòng súng đang được chỉnh để chĩa vào mục tiêu (0 = theo anim, 1 = chĩa thẳng vào mục tiêu).</summary>
    public float AimCorrectionWeight => _aimWeight;

    /// <summary>Góc (độ) còn lệch giữa nòng và điểm ngắm sau lần chỉnh gần nhất (chẩn đoán / test).</summary>
    public float AimError { get; private set; }
    public float AimTotal { get; private set; }

    /// <summary>Góc (độ) cột sống đang cúi (+) / ngả (-) thêm so với anim để đưa nòng lên xuống (chẩn đoán / test).</summary>
    public float AimSpinePitch { get; private set; }

    /// <summary>Đang giơ súng ngắm (KeepAiming còn hiệu lực). Đồng đội dùng để đánh giá mức đe dọa.</summary>
    public bool IsAiming => _weapon != null && Time.time < _aimUntil;

    /// <summary>Lúc bắn phát gần nhất (Time.time). Chưa bắn thì âm vô cùng.</summary>
    public float LastFireTime { get; private set; } = float.NegativeInfinity;

    /// <summary>
    /// Súng đã giơ hẳn (state Aim / Fire trên thân trên) và nòng đã chĩa vào target (lệch <= _readyAimError) — AI gọi
    /// KeepAiming(target) mỗi frame và chỉ bóp cò khi hàm này true, để phát đầu không bay lệch lúc súng còn đang giơ lên.
    /// Quá _maxAimSettleTime kể từ lúc giơ súng thì chấp nhận lệch tới _maxFireAimError; lệch hơn nữa thì không bắn.
    /// </summary>
    public bool IsAimSettledOn(GameObject target)
    {
        if (_weapon == null || target == null || !_wasAiming || !ShouldAim(_npc != null && _npc.IsDead)) return false;
        // Đường bắn tới target đang bị tường / đồ vật / người chắn: không bắn (nòng đang chĩa góc khuất hoặc hạ xuống).
        if (_aimTarget == target && IsLineOfFireBlocked) return false;
        float since = Time.time - _aimStart;
        bool waited = since >= _maxAimSettleTime;
        if (!waited && !IsUpperAimPose()) return false;
        if (!_aimAtTarget || _spine == null || !AnimatorWritesBones()) return waited || since >= 0.25f; // không chỉnh nòng / không ai thấy
        if (_aimTarget != target || _aimErrorFrame < Time.frameCount - 1) return false;
        // Đo lại nòng thật với người thật ngay lúc này: AimError là của cuối frame trước và theo điểm ngắm đã làm mượt, từ đó
        // tới giờ người bắn có thể đã xoay thân, mục tiêu có thể đã đi chỗ khác.
        if (BarrelErrorTo(RawAimPoint()) > _maxFireAimError) return false;
        return waited ? AimError <= _maxFireAimError : _aimWeight >= 0.999f && AimError <= _readyAimError;
    }

    /// <summary>Thân trên đang ở tư thế ngắm / bắn (không còn đang chuyển từ tư thế hạ súng).</summary>
    private bool IsUpperAimPose()
    {
        if (_upperBodyLayer >= _animator.layerCount) return true;
        AnimatorStateInfo cur = _animator.GetCurrentAnimatorStateInfo(_upperBodyLayer);
        bool curAim = cur.shortNameHash == AimStateHash || cur.shortNameHash == FireStateHash;
        if (!_animator.IsInTransition(_upperBodyLayer)) return curAim;
        int next = _animator.GetNextAnimatorStateInfo(_upperBodyLayer).shortNameHash;
        return curAim && (next == AimStateHash || next == FireStateHash);
    }

    private bool ShouldAim(bool dead) =>
        !dead && _weapon != null && !IsStowed && !_reloading && !IsThrowing && !IsReaching && Time.time < _aimUntil;

    /// <summary>(người bắn, mục tiêu) mỗi phát NPC bắn ra.</summary>
    public static event System.Action<NPC, GameObject> AnyFired;

    /// <summary>
    /// Bắn 1 phát vào target. Anim Fire, chớp lửa, tiếng súng, vỏ đạn chạy cùng một frame.
    /// Trả false nếu đang thay đạn / hết đạn.
    /// </summary>
    public bool Fire(GameObject target, bool hit) => Fire(target, hit, new BulletPayload { Accuracy = 0.5f });

    /// <summary>
    /// Bắn 1 viên đạn thật vào target: hit = true thì ngắm vào một chỗ trên người (đầu / ngực / tay chân theo độ chính xác),
    /// false thì lệch đi. Sát thương do viên đạn gây ra khi trúng thật (payload.Damage), không trừ máu tức thời.
    /// </summary>
    public bool Fire(GameObject target, bool hit, BulletPayload payload)
    {
        if (!CanFire || target == null) return false;
        if (_wallAvoid != null && _wallAvoid.BlocksFire) return false; // súng đang hạ vì vướng tường: không bắn xuống sàn
        if (payload.Shooter == null) payload.Shooter = gameObject;
        Vector3 aim = hit ? NPCBullet.AimPointOn(target, DamageModel.RollAimedZone(payload.Accuracy)) : NPCConditionUtils.CenterOf(target);
        if (!_weapon.Fire(aim, hit, payload)) return false;
        _animator.SetTrigger(FireHash);
        LastFireTime = Time.time;
        KeepAiming(target);
        Vector3 muzzle = _weapon.Muzzle != null ? _weapon.Muzzle.position : transform.position;
        // Nguồn là chính NPC này (không dùng transform.root: trong scene các NPC nằm chung dưới một object cha).
        GameObject shooter = _npc != null ? _npc.gameObject : gameObject;
        NPCHearing.Report(muzzle, NPCWorldListener.GunshotRadius, NoiseType.Gunshot, shooter);
        if (_npc != null) AnyFired?.Invoke(_npc, target);
        return true;
    }

    /// <summary>
    /// Thay đạn. tactical = true: băng còn đạn, cất băng cũ vào túi (anim reloadM4A1full).
    /// false: băng rỗng, thả băng xuống đất (anim reloadM4A1empty).
    /// </summary>
    public bool Reload(bool tactical = false)
    {
        if (_weapon == null || IsStowed || _reloading || IsThrowing || IsReaching || !_weapon.CanReload || (_npc != null && _npc.IsDead)) return false;
        tactical &= !_weapon.IsEmpty;

        _reloading = true;
        _tactical = tactical;
        _reloadStart = Time.time;
        _step = 0;
        _soundIndex = 0;
        _enteredState = false;
        _hasMagInHandPose = false;

        _animator.ResetTrigger(FireHash);
        _animator.SetTrigger(tactical ? ReloadTacticalHash : ReloadHash);
        if (_npc != null && !tactical) _npc.Say(VoiceLine.Reloading); // hết băng giữa giao chiến: "Reloading!"
        return true;
    }

    /// <summary>Sắp đầu hàng: hủy thay đạn, bỏ lệnh bắn đang chờ.</summary>
    public void PrepareSurrender()
    {
        if (_reloading) CancelReload();
        _animator.ResetTrigger(FireHash);
        StopAiming();
        if (_hasAimingParam) _animator.SetBool(AimingHash, false);
        _ikWeight = 0f;
    }

    /// <summary>
    /// Thả súng xuống đất (đầu hàng): tách khỏi tay, thêm Rigidbody + collider để rơi.
    /// Sau đó NPC không còn súng (HasWeapon = false, IsOutOfAmmo = true).
    /// </summary>
    public void DropWeapon()
    {
        if (_weapon == null) return;
        if (_reloading) CancelReload();

        NPCWeapon weapon = _weapon;
        _weapon = null;
        IsStowed = false;
        weapon.StopReloadSound();
        weapon.transform.SetParent(null, true);

        if (!HasSolidCollider(weapon)) AddFittedColliders(weapon);

        if (!weapon.TryGetComponent(out Rigidbody body)) body = weapon.gameObject.AddComponent<Rigidbody>();
        body.isKinematic = true; // tạm: dời súng ra khỏi tường trước khi bật vật lý
        Physics.SyncTransforms();

        // Súng cắm vào tường (NPC đứng sát tường) thì dời ra phía NPC; bỏ va chạm với thân NPC (kể cả ragdoll tạo sau);
        // hướng văng ra xa tường; súng kẹt trên tường thì tự gỡ (NPCDroppedWeapon).
        Transform chestBone = _animator != null && _animator.isHuman ? _animator.GetBoneTransform(HumanBodyBones.Chest) : null;
        Vector3 chest = chestBone != null ? chestBone.position : transform.position + Vector3.up * 1.2f;
        NPCDroppedWeapon.Attach(weapon, body, transform, chest, transform.forward, out Vector3 push);

        body.isKinematic = false;
        body.mass = 3.5f;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        body.constraints = RigidbodyConstraints.None;
        body.useGravity = true;
        body.linearDamping = 0.05f;
        body.angularDamping = 0.3f;
        body.maxAngularVelocity = 20f;
        body.ResetCenterOfMass();
        body.ResetInertiaTensor();
        // Văng nhẹ ra trước + xoay ngẫu nhiên để súng đổ nghiêng / nằm ngang khi chạm đất, không đứng thẳng.
        body.AddForce(push * 0.6f + Vector3.up * 0.3f, ForceMode.VelocityChange);
        Vector3 spin = weapon.transform.right * Random.Range(-1f, 1f) + weapon.transform.forward * Random.Range(-1f, 1f);
        body.AddTorque(spin.normalized * Random.Range(2f, 4f) + transform.right * 1.5f, ForceMode.VelocityChange);
        weapon.enabled = false;
    }

    private static bool HasSolidCollider(NPCWeapon weapon)
    {
        foreach (Collider c in weapon.GetComponentsInChildren<Collider>())
            if (c.enabled && !c.isTrigger) return true;
        return false;
    }

    /// <summary>
    /// Collider ghép: mỗi mesh của súng (thân, báng, băng đạn...) một BoxCollider ôm sát theo bounds cục bộ của mesh,
    /// nên hình dạng collider dài-dẹt giống khẩu súng thật, không bị phình thành khối lập phương như khi dùng AABB thế giới.
    /// </summary>
    private static void AddFittedColliders(NPCWeapon weapon)
    {
        bool added = false;
        foreach (MeshFilter mf in weapon.GetComponentsInChildren<MeshFilter>())
        {
            if (mf.sharedMesh == null || !mf.TryGetComponent(out Renderer r) || !r.enabled) continue;
            Bounds b = mf.sharedMesh.bounds;
            BoxCollider box = mf.gameObject.AddComponent<BoxCollider>();
            box.center = b.center;
            box.size = Vector3.Max(b.size, Vector3.one * 0.01f);
            added = true;
        }
        foreach (SkinnedMeshRenderer smr in weapon.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            Bounds b = smr.localBounds;
            BoxCollider box = smr.gameObject.AddComponent<BoxCollider>();
            box.center = b.center;
            box.size = Vector3.Max(b.size, Vector3.one * 0.01f);
            added = true;
        }
        if (!added)
        {
            BoxCollider box = weapon.gameObject.AddComponent<BoxCollider>();
            box.size = new Vector3(0.06f, 0.2f, 0.8f);
        }
    }

    private void Update()
    {
        bool dead = _npc != null && _npc.IsDead;
        if (dead && _reloading) CancelReload();
        if (_reloading) TickReload();
        if (_hasAimingParam) _animator.SetBool(AimingHash, ShouldAim(dead));

        if (dead || _reloading || IsThrowing) _reachWanted = false;
        _reachWeight = Mathf.MoveTowards(_reachWeight, _reachWanted ? 1f : 0f, Time.deltaTime / Mathf.Max(0.01f, _reachBlendTime));

        bool aimingNow = ShouldAim(dead);
        if (aimingNow && !_wasAiming) _aimStart = Time.time;
        _wasAiming = aimingNow;
        bool aimAt = _aimAtTarget && _spine != null && aimingNow && HasAimPoint();
        _aimWeight = Mathf.MoveTowards(_aimWeight, aimAt ? 1f : 0f, Time.deltaTime / Mathf.Max(0.01f, _aimCorrectionBlend));
        // Sát tường (NPCWeaponWallAvoid đang hạ súng): thôi xoay thân trên đưa nòng về mục tiêu, để súng hạ yên.
        bool wall = _wallAvoid != null && _wallAvoid.isActiveAndEnabled && _wallAvoid.Lowering;
        _wallSuppress = Mathf.MoveTowards(_wallSuppress, wall ? 1f : 0f, Time.deltaTime / 0.15f);
        // Đạn bay theo nòng: đang giơ súng thì xương phải chạy tiếp cả khi khuất camera (nghi phạm sau lưng người chơi).
        // Hạ súng xong hẳn mới thả, để pose đứng yên lúc khuất không phải pose đang chỉnh dở.
        if (aimingNow) NPCAnimatorAwake.Hold(_animator, this);
        else if (_aimWeight <= 0f) NPCAnimatorAwake.Release(_animator, this);
        UpdateLineOfFire(aimingNow);
        // Đường bắn bị chắn: tay hạ súng (NPCWeaponWallAvoid), góc chúc nòng không lấy từ cột sống. Hạ là thôi ngay, nâng xong
        // mới chỉnh dần lại.
        bool armsLower = ArmsCanLower && (LowReadyPitch > 0f || _wallAvoid.LowReady);
        _pitchWeight = armsLower ? 0f : Mathf.MoveTowards(_pitchWeight, 1f, Time.deltaTime / 0.15f);

        float targetIk = !dead && _leftHandIK && WantsLeftHandIK() ? 1f : 0f;
        _ikWeight = Mathf.MoveTowards(_ikWeight, targetIk, Time.deltaTime / Mathf.Max(0.01f, _ikBlendTime));
    }

    private void OnDisable() => NPCAnimatorAwake.Release(_animator, this);

    // Chạy sau Animator: tay phải (và súng) đã ở tư thế của frame này.
    private void LateUpdate()
    {
        if (_hand == null) return;
        if (AimCorrectionWeightNow > 0f) AimBarrelAtTarget();
        else if (_wasAiming) MeasureAimError(); // súng đang hạ vì vướng tường: vẫn phải biết nòng lệch bao nhiêu
        if (_ikWeight > 0f && _weapon != null && _weapon.LeftHandGrip != null)
        {
            Transform grip = _weapon.LeftHandGrip;
            float onGun = 1f - Mathf.SmoothStep(0f, 1f, _reachWeight); // vươn tay đi việc khác: thôi ôm súng
            ExtendShoulder(grip.position, _ikWeight * _ikPositionWeight * onGun);
            Vector3 hold = SlideToReach(grip.position);
            Vector3 targetPos = Vector3.Lerp(_hand.position, hold, _ikWeight * _ikPositionWeight);
            Quaternion gripRot = Quaternion.Slerp(_weapon.transform.rotation * ReachHandRotation, grip.rotation, onGun);
            Quaternion targetRot = Quaternion.Slerp(_hand.rotation, gripRot, _ikWeight * _ikRotationWeight);
            SolveTwoBone(_upperArm, _foreArm, _hand, targetPos);
            _hand.rotation = targetRot;
            WrapFingers(_ikWeight * _ikRotationWeight * onGun);
        }
        if (_reachWeight > 0f)
        {
            // Vươn tay (mở cửa): chỉ đặt vị trí, giữ hướng cổ tay của anim (không phụ thuộc trục xương của rig).
            float w = Mathf.SmoothStep(0f, 1f, _reachWeight);
            SolveTwoBone(_upperArm, _foreArm, _hand, Vector3.Lerp(_hand.position, _reachPos, w));
        }
    }

    /// <summary>Điểm cầm xa hơn tầm tay: xoay xương đòn trái đưa vai ra trước vừa đủ để với tới (tối đa _maxShoulderReach độ).</summary>
    private void ExtendShoulder(Vector3 target, float weight)
    {
        if (_clavicle == null || weight <= 0f || !AnimatorWritesBones()) return;
        float reach = LeftArmLength * 0.99f;
        if (Vector3.Distance(_upperArm.position, target) <= reach) return;
        Vector3 pivot = _clavicle.position, arm = _upperArm.position - pivot;
        Vector3 axis = Vector3.Cross(arm, target - pivot);
        if (axis.sqrMagnitude < 1e-8f) return;
        axis.Normalize();
        float low = 0f, high = Mathf.Min(_maxShoulderReach, Vector3.Angle(arm, target - pivot));
        for (int i = 0; i < 8; i++)
        {
            float mid = (low + high) * 0.5f;
            if (Vector3.Distance(pivot + Quaternion.AngleAxis(mid, axis) * arm, target) > reach) low = mid;
            else high = mid;
        }
        _clavicle.rotation = Quaternion.AngleAxis(high * weight, axis) * _clavicle.rotation;
    }

    /// <summary>
    /// Đã đưa vai hết cỡ mà vẫn hụt (súng hạ / kéo lại vì sát tường): trượt tay lùi dọc ốp súng vừa đủ để vẫn nắm được,
    /// tối đa MaxGripSlide mét.
    /// </summary>
    private Vector3 SlideToReach(Vector3 grip)
    {
        float reach = LeftArmLength;
        Vector3 shoulder = _upperArm.position, back = -_weapon.transform.forward;
        if (Vector3.Distance(shoulder, grip) <= reach) return grip;
        // Điểm trên đoạn [0, MaxGripSlide] gần vai nhất; với tới trước đó thì dừng ở chỗ vừa với tới.
        float nearest = Mathf.Clamp(Vector3.Dot(shoulder - grip, back), 0f, MaxGripSlide);
        if (Vector3.Distance(shoulder, grip + back * nearest) > reach) return grip + back * nearest;
        float low = 0f, high = nearest;
        for (int i = 0; i < 8; i++)
        {
            float mid = (low + high) * 0.5f;
            if (Vector3.Distance(shoulder, grip + back * mid) > reach) low = mid;
            else high = mid;
        }
        return grip + back * high;
    }

    /// <summary>Tay trái được trượt lùi tối đa bấy nhiêu mét khỏi LeftHandGrip dọc theo nòng.</summary>
    public const float MaxGripSlide = 0.05f;

    /// <summary>Gập các ngón tay trái ôm lấy ốp súng (đè lên anim).</summary>
    private void WrapFingers(float weight)
    {
        if (weight <= 0f || _leftFingers == null || _leftGripFingers == null) return;
        int count = Mathf.Min(_leftFingers.Length, _leftGripFingers.Length);
        for (int i = 0; i < count; i++)
            if (_leftFingers[i] != null)
                _leftFingers[i].localRotation = Quaternion.Slerp(_leftFingers[i].localRotation, Quaternion.Euler(_leftGripFingers[i]), weight);
    }

    private bool HasAimPoint() => _aimTarget != null ? _aimTarget.activeInHierarchy : _hasAimPoint || _aimAheadWhenNoTarget;

    /// <summary>Không có mục tiêu: điểm thẳng phía trước thân, ngang tầm ngực (nòng song song mặt sàn theo hướng NPC quay mặt).</summary>
    private Vector3 AheadPoint()
    {
        Transform chest = _upperChest != null ? _upperChest : _chest != null ? _chest : _spine;
        Vector3 from = chest != null ? chest.position : transform.position + Vector3.up * 1.4f;
        Vector3 f = transform.forward;
        f.y = 0f;
        if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
        return from + f.normalized * _aimAheadDistance;
    }

    /// <summary>Điểm mục tiêu (ổn định giữa các frame, không ngẫu nhiên): ngực người chơi / xương ngực NPC / tâm collider.</summary>
    private Vector3 RawAimPoint()
    {
        if (_aimTarget == null) return _hasAimPoint ? _aimPoint : AheadPoint();
        if (SwatPlayerHealth.Of(_aimTarget) != null && PlayerRig.Head != null)
            return PlayerRig.Head.position - Vector3.up * 0.45f;
        Animator anim = _aimTarget.GetComponentInChildren<Animator>();
        if (anim != null && anim.isHuman)
        {
            Transform chest = anim.GetBoneTransform(HumanBodyBones.Chest);
            if (chest == null) chest = anim.GetBoneTransform(HumanBodyBones.Spine);
            if (chest != null) return chest.position;
        }
        return NPCConditionUtils.CenterOf(_aimTarget);
    }

    // ---------- Đường bắn bị che (tường, đồ vật, người) ----------

    /// <summary>Đường thẳng từ súng tới điểm ngắm bị gì chắn.</summary>
    public enum AimBlock { None, Geometry, Person }

    [Header("Đường bắn bị che")]
    [Tooltip("Đường thẳng từ ngực tới mục tiêu bị chắn thì không chĩa nòng xuyên qua vật chắn: tường / đồ vật -> chĩa vào góc " +
             "khuất gần mục tiêu nhất còn nhìn thấy (theo đường NavMesh tới mục tiêu, chỗ nó sẽ ló ra); người (đồng đội, " +
             "người chơi, con tin...) -> hạ nòng xuống sàn phía trước. Không bóp cò khi đường bắn bị chắn.")]
    [SerializeField] private bool _respectLineOfFire = true;
    [Tooltip("Kiểm tra lại đường bắn mỗi bấy nhiêu giây.")]
    [SerializeField] private float _lineOfFireInterval = 0.1f;
    [Tooltip("Tốc độ (độ/giây) nòng chuyển giữa mục tiêu / góc khuất / hạ nòng.")]
    [SerializeField] private float _aimRetargetSpeed = 360f;
    [Tooltip("Hạ nòng: chĩa xuống sàn cách mình bấy nhiêu mét theo hướng mục tiêu.")]
    [SerializeField] private float _lowReadyDistance = 1.6f;
    [Tooltip("Vật nhỏ hơn cỡ này (m, đường chéo bounds) không tính là vật chắn (cốc, chai...).")]
    [SerializeField] private float _minBlockerSize = 0.3f;

    /// <summary>Đường bắn tới điểm ngắm đang bị gì chắn (None = trống).</summary>
    public AimBlock LineOfFireBlock { get; private set; }

    /// <summary>Đường bắn tới điểm ngắm đang bị tường / đồ vật / người chắn.</summary>
    public bool IsLineOfFireBlocked => LineOfFireBlock != AimBlock.None;

    /// <summary>Đang giơ súng mà không bắn được: đường đạn bị chắn, hoặc nòng vướng tường / đồ / người nên phải hạ súng.</summary>
    public bool IsFireObstructed => IsAiming && (IsLineOfFireBlocked || (_wallAvoid != null && _wallAvoid.BlocksFire));

    /// <summary>
    /// Chỗ nên quay mặt về khi muốn ngắm wanted: đường bắn bị chắn và nòng đang chĩa góc khuất thì quay về góc đó (hạ nòng
    /// thì vẫn hướng mục tiêu), để thân trên không phải vặn quá giới hạn mà nòng chọc vào tường.
    /// </summary>
    public Vector3 LookPointFor(Vector3 wanted) => IsAiming && IsLineOfFireBlocked && _losCorner ? ResolvedAimPoint : wanted;

    /// <summary>
    /// Nòng cần chúc xuống bấy nhiêu độ so với phương ngang vì đường bắn bị chắn và không có góc khuất nào để chĩa; 0 = không
    /// cần hạ. NPCWeaponWallAvoid đọc số này rồi hạ súng bằng cánh tay phải.
    /// </summary>
    public float LowReadyPitch
    {
        get
        {
            if (!_aimAtTarget || !IsLineOfFireBlocked || !_losLow) return 0f;
            Vector3 d = _losGoal - LineOfFireOrigin();
            return Mathf.Clamp(Mathf.Atan2(-d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg, 0f, MaxLowReadyPitch);
        }
    }
    private const float MaxLowReadyPitch = 70f;

    /// <summary>NPCWeaponWallAvoid đang chạy nên hạ súng bằng tay được (không có thì thân trên phải tự cúi).</summary>
    private bool ArmsCanLower => _wallAvoid != null && _wallAvoid.isActiveAndEnabled;

    /// <summary>Tên vật chắn đường bắn gần nhất (chẩn đoán / test).</summary>
    public string LineOfFireBlocker { get; private set; }

    /// <summary>Điểm nòng thực sự chĩa vào sau khi xét đường bắn (chẩn đoán / test).</summary>
    public Vector3 ResolvedAimPoint { get; private set; }

    private float _nextLineOfFire;
    private Vector3 _losGoal;
    private Vector3 _losDir;
    private bool _hasLosDir;
    private int _losFrame = -1;
    private Vector3 _losAim;
    private NavMeshPath _losPath;
    private static readonly RaycastHit[] s_FireHits = new RaycastHit[32];

    /// <summary>Có xét đường bắn: đang ngắm một mục tiêu / điểm cụ thể (ngắm thẳng phía trước thì không).</summary>
    private bool ResolvesLineOfFire => _respectLineOfFire && !_aimThrough && (_aimTarget != null ? _aimTarget.activeInHierarchy : _hasAimPoint);

    private Vector3 LineOfFireOrigin()
    {
        Transform chest = _upperChest != null ? _upperChest : _chest != null ? _chest : _spine;
        return chest != null ? chest.position : transform.position + Vector3.up * 1.4f;
    }

    /// <summary>Mỗi _lineOfFireInterval: đường bắn tới điểm ngắm có bị chắn không, bị chắn thì chĩa vào đâu.</summary>
    private void UpdateLineOfFire(bool aiming)
    {
        if (!aiming || !ResolvesLineOfFire)
        {
            LineOfFireBlock = AimBlock.None;
            LineOfFireBlocker = null;
            _hasLosDir = false;
            return;
        }
        if (Time.time < _nextLineOfFire) return;
        _nextLineOfFire = Time.time + _lineOfFireInterval;
        Vector3 origin = LineOfFireOrigin(), raw = RawAimPoint();
        _losGoal = LineOfFireGoal(origin, raw);
    }

    /// <summary>Điểm nòng chĩa vào frame này: mục tiêu nếu đường bắn trống, không thì góc khuất / hạ nòng; chuyển mượt.</summary>
    private Vector3 AimPointNow()
    {
        Vector3 raw = RawAimPoint();
        if (!ResolvesLineOfFire)
        {
            _hasLosDir = false;
            ResolvedAimPoint = raw;
            return raw;
        }
        if (_losFrame == Time.frameCount) return _losAim;
        _losFrame = Time.frameCount;
        Vector3 origin = LineOfFireOrigin();
        Vector3 goal = LineOfFireBlock == AimBlock.None ? raw : _losGoal;
        Vector3 want = goal - origin;
        float dist = want.magnitude;
        if (dist < 0.05f) return _losAim = ResolvedAimPoint = goal;
        Vector3 wantDir = want / dist;
        _losDir = _hasLosDir ? Vector3.RotateTowards(_losDir, wantDir, _aimRetargetSpeed * Mathf.Deg2Rad * Time.deltaTime, 0f) : wantDir;
        _hasLosDir = true;
        _losAim = origin + _losDir * dist;
        ResolvedAimPoint = _losAim;
        return _losAim;
    }

    private Vector3 LineOfFireGoal(Vector3 origin, Vector3 raw)
    {
        if (!FirstBlocker(origin, raw, _aimTarget, 0.3f, out string blocker, out bool person))
        {
            LineOfFireBlock = AimBlock.None;
            LineOfFireBlocker = null;
            return raw;
        }
        AimBlock kind = person ? AimBlock.Person : AimBlock.Geometry;
        // Vẫn bị chắn như lần trước và chỗ đang chĩa (góc khuất / hạ nòng) vẫn trống: giữ nguyên tối đa 1 s, không nhảy
        // qua lại giữa các lựa chọn (mỗi lần đổi, nòng quét ngang qua vật chắn).
        bool keep = kind == LineOfFireBlock && Time.time - _losGoalAt < 1f && ClearFromGun(origin, _losGoal);
        LineOfFireBlocker = blocker;
        LineOfFireBlock = kind;
        if (keep) return _losGoal;
        _losCorner = false;
        _losLow = true;
        _losGoalAt = Time.time;
        if (person) return LowReady(origin, raw);
        if (TryCornerAim(origin, raw, out Vector3 corner))
        {
            _losCorner = true;
            _losLow = false;
            return corner;
        }
        return LowReady(origin, raw);
    }

    private float _losGoalAt = float.NegativeInfinity;
    private bool _losLow; // đang hạ nòng xuống sàn (không phải chĩa góc khuất)
    private bool _losCorner; // điểm đang chĩa lệch xa hướng mục tiêu (góc khuất / hạ nòng dọc tường): quay cả người theo

    /// <summary>
    /// Vật chắn gần nhất trên đoạn from -> to (bỏ đoạn stopShort cuối: điểm ngắm có thể nằm ngay trên mặt tường / cửa).
    /// Bỏ qua: chính mình, target (kể cả rig người chơi), trigger, vật rời có vật lý (súng rơi, xác ragdoll), vật quá nhỏ.
    /// person = vật chắn là người (NPC / người chơi).
    /// </summary>
    private bool FirstBlocker(Vector3 from, Vector3 to, GameObject target, float stopShort, out string blocker, out bool person)
    {
        blocker = null;
        person = false;
        Vector3 d = to - from;
        float len = d.magnitude - stopShort;
        if (len <= 0.05f) return false;
        SwatPlayerHealth targetPlayer = target != null ? SwatPlayerHealth.Of(target) : null;
        int n = Physics.RaycastNonAlloc(from, d.normalized, s_FireHits, len, NPCHitboxes.SolidLayers, QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            RaycastHit h = s_FireHits[i];
            Collider c = h.collider;
            if (c == null || h.distance >= nearest) continue;
            Transform t = c.transform;
            if (t.IsChildOf(transform)) continue;
            if (target != null && t.IsChildOf(target.transform)) continue;
            Rigidbody rb = c.attachedRigidbody;
            if (rb != null && !rb.isKinematic) continue;
            bool isPerson = c.GetComponentInParent<NPCAgentBase>() != null;
            SwatPlayerHealth player = isPerson ? null : SwatPlayerHealth.Of(c.gameObject);
            if (player != null)
            {
                if (player == targetPlayer) continue;
                isPerson = true;
            }
            if (!isPerson && c.bounds.size.magnitude < _minBlockerSize) continue;
            nearest = h.distance;
            blocker = c.name;
            person = isPerson;
        }
        // Thân người chơi VR không có collider (đạn dùng capsule ảo quanh đầu): người chơi đứng giữa cũng là người chắn.
        SwatPlayerHealth me = SwatPlayerHealth.Instance;
        Transform head = PlayerRig.Head;
        if (me != null && !me.IsDead && head != null && me != targetPlayer && SwatPlayerHealth.Of(gameObject) == null)
        {
            Vector3 top = head.position - Vector3.up * 0.02f;
            if (NPCBullet.RayCapsule(from, d.normalized, len, top, top - Vector3.up * NPCBullet.PlayerBodyHeight, NPCBullet.PlayerBodyRadius + 0.05f, out float pd)
                && pd < nearest + 0.5f) // vật người chơi đang cầm (súng, khiên...) chắn ngay trước thân: vẫn là người chơi chắn
            {
                nearest = pd;
                blocker = "Player";
                person = true;
            }
        }
        return blocker != null;
    }

    /// <summary>
    /// Hạ nòng: chĩa xuống sàn trước mặt theo hướng mục tiêu (không chĩa súng vào người / vật đứng giữa). Điểm trên sàn phải
    /// ở phía bên này vật chắn (tường / cửa gần hơn _lowReadyDistance thì lấy điểm gần hơn, chĩa dốc hơn).
    /// </summary>
    private Vector3 LowReady(Vector3 origin, Vector3 raw)
    {
        Vector3 flat = raw - origin;
        flat.y = 0f;
        flat = flat.sqrMagnitude > 1e-4f ? flat.normalized : FlatForward();
        float floorY = transform.position.y + 0.1f;
        // Hướng mục tiêu trước; sát tường / cửa thì lệch dần sang hai bên (chĩa xuống sàn dọc theo tường). Lệch quá 45° thì
        // thân trên không vặn tới: quay cả người theo (LookPointFor), như người thật đứng sát tường xoay súng dọc tường.
        foreach (float yaw in new[] { 0f, 25f, -25f, 45f, -45f, 70f, -70f, 95f, -95f })
        {
            Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * flat;
            // Nòng sẽ nằm dọc đoạn ngực -> điểm, lệch sang vai phải vài tấc: xét cả hai đường (không dùng vị trí nòng hiện tại,
            // nó đang chĩa hướng khác).
            Vector3 shoulder = origin + Vector3.Cross(Vector3.up, dir) * 0.15f;
            foreach (float k in new[] { 1f, 0.65f, 0.4f })
            {
                Vector3 p = origin + dir * (_lowReadyDistance * k);
                p.y = floorY;
                if (FirstBlocker(origin, p, null, 0.05f, out _, out _) || FirstBlocker(shoulder, p, null, 0.05f, out _, out _)) continue;
                _losCorner = Mathf.Abs(yaw) > 45f;
                return p;
            }
        }
        // Kẹt giữa các vật: chĩa thẳng xuống sàn ngay dưới đầu nòng.
        Vector3 under = _weapon != null && _weapon.Muzzle != null ? _weapon.Muzzle.position : origin + flat * 0.4f;
        under.y = floorY;
        return under;
    }

    /// <summary>Đoạn tới p trống cả từ ngực lẫn từ đầu nòng (nòng lệch khỏi trục thân, dễ sượt mép tường / khung cửa).</summary>
    private bool ClearFromGun(Vector3 origin, Vector3 p)
    {
        if (FirstBlocker(origin, p, null, 0.05f, out _, out _)) return false;
        if (_weapon == null || _weapon.Muzzle == null) return true;
        return !FirstBlocker(_weapon.Muzzle.position, p, null, 0.05f, out _, out _);
    }

    private Vector3 FlatForward()
    {
        Vector3 f = transform.forward;
        f.y = 0f;
        return f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
    }

    /// <summary>
    /// Mục tiêu khuất sau tường / đồ vật: theo đường NavMesh từ mình tới mục tiêu, lấy góc rẽ gần mục tiêu nhất mà đường
    /// bắn tới đó còn trống (chỗ mục tiêu sẽ ló ra), ở độ cao ngang điểm ngắm; nhích qua góc một chút nếu vẫn thấy.
    /// </summary>
    private const float MaxCornerAngle = 60f;

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    private bool TryCornerAim(Vector3 origin, Vector3 raw, out Vector3 corner)
    {
        corner = default;
        Vector3 goalFloor = _aimTarget != null ? _aimTarget.transform.position : raw;
        if (!NavMesh.SamplePosition(transform.position, out NavMeshHit me, 1f, NavMesh.AllAreas)) return false;
        if (!NavMesh.SamplePosition(goalFloor, out NavMeshHit there, 2f, NavMesh.AllAreas)) return false;
        _losPath ??= new NavMeshPath();
        if (!NavMesh.CalculatePath(me.position, there.position, NavMesh.AllAreas, _losPath) || _losPath.status == NavMeshPathStatus.PathInvalid)
            return false;
        Vector3[] corners = _losPath.corners;
        float height = Mathf.Clamp(raw.y - there.position.y, 0.8f, 1.6f);
        for (int i = corners.Length - 2; i >= 1; i--)
        {
            Vector3 p = corners[i] + Vector3.up * height;
            Vector3 flat = p - origin;
            flat.y = 0f;
            if (flat.magnitude < 1f) continue; // ngay sát mình: không có ý nghĩa
            // Góc khuất phải ở phía mục tiêu (lệch             if (flat.magnitude < 1f) continue; // ngay sát mình: không có ý nghĩalt;= 60° ngang): đường đi vòng ra sau lưng / sang cửa khác thì không quay theo.
            if (Vector3.Angle(flat, Flat(raw - origin)) > MaxCornerAngle) continue;
            if (!ClearFromGun(origin, p)) continue;
            Vector3 next = corners[i + 1] - corners[i];
            next.y = 0f;
            Vector3 past = next.sqrMagnitude > 1e-4f ? p + next.normalized * Mathf.Min(0.4f, next.magnitude) : p;
            corner = ClearFromGun(origin, past) ? past : p;
            return true;
        }
        return false;
    }

    /// <summary>
    /// Animator vừa ghi lại pose xương frame này (không bị cull). Nếu không, xương còn giữ pose đã chỉnh của frame trước,
    /// chỉnh tiếp sẽ cộng dồn.
    /// </summary>
    private bool AnimatorWritesBones()
    {
        if (!_animator.isActiveAndEnabled) return false;
        if (_animator.cullingMode == AnimatorCullingMode.AlwaysAnimate) return true;
        foreach (Renderer r in _renderers)
            if (r != null && r.isVisible) return true;
        return false;
    }

    /// <summary>
    /// Đưa trục nòng vào điểm ngắm. Ngang: xoay thân trên (Spine, Chest, UpperChest chia nhau). Dọc: thân trên cúi / ngả tối đa
    /// _maxSpinePitch, phần còn lại tay phải xoay quanh vai. Chạy sau Animator, trước IK tay trái (tay trái bám lại súng ở vị
    /// trí mới). Đầu giữ gần như hướng của anim (_keepHead).
    /// </summary>
    private void AimBarrelAtTarget()
    {
        if (_weapon == null || _weapon.Muzzle == null || IsStowed || !AnimatorWritesBones()) return;
        Transform muzzle = _weapon.Muzzle;
        Vector3 aim = AimPointNow();
        Quaternion headRot = _head != null ? _head.rotation : Quaternion.identity;
        Vector3 animForward = muzzle.forward;
        // Luôn giải trọn tư thế từ anim rồi mới trộn theo mức đang giơ súng: giơ / hạ dở thì tư thế vẫn nằm giữa anim và ngắm.
        SaveAimPose(s_AnimPose);
        if (_pitchWeight < 1f)
        {
            // Súng hạ bằng tay: thân trên chỉ xoay ngang. Hướng lấy từ ngực vì điểm trên sàn có thể nằm lùi sau đầu nòng.
            Vector3 flatAim = Flat(aim - LineOfFireOrigin()), flatGun = Flat(muzzle.forward);
            if (flatAim.sqrMagnitude > 1e-4f && flatGun.sqrMagnitude > 1e-4f)
                ApplySpineRotation(Mathf.Clamp(Vector3.SignedAngle(flatGun, flatAim, Vector3.up), -_maxAimYaw, _maxAimYaw), Vector3.up);
            if (_pitchWeight > 0f)
            {
                SaveAimPose(s_YawPose);
                BlendAimPose(s_AnimPose, 0f);
                SolveAim(aim);
                BlendAimPose(s_YawPose, _pitchWeight);
            }
        }
        else SolveAim(aim);
        BlendAimPose(s_AnimPose, AimCorrectionWeightNow);
        if (_head != null) _head.rotation = Quaternion.Slerp(_head.rotation, headRot, _keepHead);
        MeasureAimError();
        AimTotal = Vector3.Angle(animForward, muzzle.forward);
    }

    /// <summary>
    /// Xoay thân trên và tay phải từ tư thế anim cho tới khi đường thẳng qua vai và nòng đi qua điểm ngắm. Tính từ vai chứ không
    /// từ đầu nòng: nòng dài gần 1 m, mục tiêu đứng sát thì đầu nòng đã ngang hoặc vượt qua nó, hướng tính từ đó quay ngược lại
    /// và cả thân trên cúi gập theo. Lặp vì xoay thân thì vai cũng dời; lần nào sai số không giảm thì giảm bước.
    /// </summary>
    private void SolveAim(Vector3 aim)
    {
        Transform muzzle = _weapon.Muzzle;
        float yaw = 0f, spinePitch = 0f, armPitch = 0f, gain = 1f, lastError = float.MaxValue;
        float spineLimit = _gunArm != null ? _maxSpinePitch : _maxAimCorrection;
        Vector3 back = _hips != null && _neck != null ? _neck.position - _hips.position : Vector3.up; // độ nghiêng sẵn có của anim
        for (int iter = 0; iter < 12; iter++)
        {
            Vector3 want = aim - BarrelRear();
            if (want.sqrMagnitude < MinAimReach * MinAimReach) break; // điểm ngắm ngay sát vai: hướng không xác định
            float error = Vector3.Angle(muzzle.forward, want);
            if (error < 0.05f) break;
            if (error > lastError * 0.95f) gain *= 0.5f;
            lastError = error;

            // Thân trên không vặn ngang quá _maxAimYaw so với anim (thân dưới): phần lệch còn lại để cả người quay theo.
            Vector3 flatGun = Flat(muzzle.forward), flatWant = Flat(want);
            if (flatGun.sqrMagnitude > 1e-4f && flatWant.sqrMagnitude > 1e-4f)
            {
                float next = Mathf.Clamp(yaw + Vector3.SignedAngle(flatGun, flatWant, Vector3.up) * gain, -_maxAimYaw, _maxAimYaw);
                ApplySpineRotation(next - yaw, Vector3.up);
                yaw = next;
            }

            Vector3 side = Vector3.Cross(Vector3.up, Flat(muzzle.forward));
            if (side.sqrMagnitude < 1e-4f) continue;
            side.Normalize();
            float total = Mathf.Clamp(spinePitch + armPitch + (DownAngle(want) - DownAngle(muzzle.forward)) * gain, -_maxAimCorrection, _maxAimCorrection);
            // Anim đã nghiêng sẵn về phía nào thì cột sống chỉ được thêm phần còn lại tới _maxLean.
            float lean = Vector3.SignedAngle(Vector3.up, Vector3.ProjectOnPlane(Quaternion.AngleAxis(yaw, Vector3.up) * back, side), side);
            float spine = Mathf.Clamp(total, Mathf.Min(0f, Mathf.Max(-spineLimit, -_maxLean - lean)), Mathf.Max(0f, Mathf.Min(spineLimit, _maxLean - lean)));
            float arm = total - spine;
            ApplySpineRotation(spine - spinePitch, side);
            RotateBone(_gunArm, arm - armPitch, side, 1f);
            AimSpinePitch = spinePitch = spine;
            armPitch = arm;
        }
    }

    private const float MinAimReach = 0.2f;

    /// <summary>Điểm trên trục nòng ngang vai phải (chỗ báng súng tì vào).</summary>
    private Vector3 BarrelRear()
    {
        Transform muzzle = _weapon.Muzzle;
        Vector3 shoulder = _gunArm != null ? _gunArm.position : LineOfFireOrigin();
        return muzzle.position - muzzle.forward * Mathf.Clamp(Vector3.Dot(muzzle.position - shoulder, muzzle.forward), 0.3f, 1f);
    }

    /// <summary>Góc chúc xuống của hướng d so với phương ngang (độ, âm = ngẩng lên).</summary>
    private static float DownAngle(Vector3 d) => Mathf.Atan2(-d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg;

    /// <summary>
    /// Nòng (tính từ đầu nòng) còn lệch điểm ngắm bao nhiêu độ; đầu nòng đã vượt qua người thì lệch hơn 90°. Đầu nòng gần như
    /// chạm điểm ngắm (đã nằm trong người mục tiêu) thì góc không còn nghĩa, đạn cũng xuyên ra sau: coi như lệch hẳn.
    /// </summary>
    private void MeasureAimError()
    {
        if (_weapon == null || _weapon.Muzzle == null || IsStowed) return;
        AimError = BarrelErrorTo(AimPointNow());
        _aimErrorFrame = Time.frameCount;
    }

    private float BarrelErrorTo(Vector3 point)
    {
        Transform muzzle = _weapon.Muzzle;
        Vector3 to = point - muzzle.position;
        return to.sqrMagnitude < MinAimReach * MinAimReach ? 180f : Vector3.Angle(muzzle.forward, to);
    }

    private static readonly Quaternion[] s_AnimPose = new Quaternion[4], s_YawPose = new Quaternion[4];

    private Transform AimBone(int i) => i == 0 ? _spine : i == 1 ? _chest : i == 2 ? _upperChest : _gunArm;

    private void SaveAimPose(Quaternion[] pose)
    {
        for (int i = 0; i < pose.Length; i++)
            if (AimBone(i) != null) pose[i] = AimBone(i).localRotation;
    }

    /// <summary>Trộn từ tư thế đã lưu sang tư thế đang có trên xương (0 = tư thế đã lưu, 1 = giữ nguyên).</summary>
    private void BlendAimPose(Quaternion[] from, float weight)
    {
        if (weight >= 1f) return;
        for (int i = 0; i < from.Length; i++)
            if (AimBone(i) != null) AimBone(i).localRotation = Quaternion.Slerp(from[i], AimBone(i).localRotation, weight);
    }

    /// <summary>Xoay thân trên một góc quanh trục (thế giới), chia cho Spine / Chest / UpperChest.</summary>
    private void ApplySpineRotation(float angle, Vector3 axis)
    {
        RotateBone(_spine, angle, axis, _upperChest != null ? 0.25f : _chest != null ? 0.4f : 1f);
        RotateBone(_chest, angle, axis, _upperChest != null ? 0.35f : 0.6f);
        RotateBone(_upperChest, angle, axis, 0.4f);
    }

    private static void RotateBone(Transform bone, float angle, Vector3 axis, float share)
    {
        if (bone == null || share <= 0f) return;
        bone.rotation = Quaternion.AngleAxis(angle * share, axis) * bone.rotation;
    }

    private bool WantsLeftHandIK()
    {
        if (_weapon == null || IsStowed || _weapon.LeftHandGrip == null) return false;
        if (_reloading)
        {
            ReloadTiming timing = _tactical ? _tacticalReload : _emptyReload;
            return ReloadProgress() >= timing.IkBack;
        }
        return !IsThrowing && !IsInUpperState(ThrowStateHash) && !IsInUpperState(DrawGrenadeStateHash);
    }

    private void TickReload()
    {
        ReloadTiming timing = _tactical ? _tacticalReload : _emptyReload;
        float t = ReloadProgress();

        // Âm thanh: mỗi đoạn phát đúng lúc tay làm động tác tương ứng.
        while (timing.Sounds != null && _soundIndex < timing.Sounds.Length && t >= timing.Sounds[_soundIndex].At)
        {
            SoundCue cue = timing.Sounds[_soundIndex++];
            _weapon.PlayReloadSegment(_tactical, cue.ClipStart, cue.ClipEnd);
        }

        if (_step == 0 && t >= timing.MagOut)
        {
            _weapon.TakeMagazineToHand(_hand);
            if (_weapon.Magazine != null && _hand != null)
            {
                // Ghi lại tư thế băng trên tay để băng mới được cầm giống hệt.
                _magInHandPos = _weapon.Magazine.localPosition;
                _magInHandRot = _weapon.Magazine.localRotation;
                _hasMagInHandPose = true;
            }
            _step = 1;
        }
        if (_step == 1 && t >= timing.MagDrop)
        {
            if (_tactical) _weapon.StashMagazine(); // cất băng cũ (còn đạn) vào túi trên hông
            else _weapon.DropMagazine(); // băng rỗng rơi xuống đất
            _step = 2;
        }
        if (_step == 2 && t >= timing.MagNew)
        {
            if (!_hasMagInHandPose && _hand != null)
                _weapon.GetSocketPoseIn(_hand, out _magInHandPos, out _magInHandRot);
            _weapon.SpawnMagazineInHand(_hand, _magInHandPos, _magInHandRot);
            _step = 3;
        }
        if (_step == 3 && t >= timing.MagIn)
        {
            _weapon.InsertMagazine();
            _step = 4;
        }

        if (t >= 1f || Time.time - _reloadStart > timing.Duration + 1f)
            FinishReload();
    }

    private void FinishReload()
    {
        if (_step < 4) _weapon.InsertMagazine();
        _reloading = false;
    }

    private void CancelReload()
    {
        _reloading = false;
        _weapon.StopReloadSound();
        if (_step >= 1 && _step < 4) _weapon.ResetMagazine();
        _animator.ResetTrigger(ReloadHash);
        _animator.ResetTrigger(ReloadTacticalHash);
    }

    /// <summary>Tiến độ 0-1 của anim reload: đọc từ Animator khi đã vào state, không thì tính theo thời gian.</summary>
    private float ReloadProgress()
    {
        ReloadTiming timing = _tactical ? _tacticalReload : _emptyReload;
        int stateHash = _tactical ? ReloadTacticalStateHash : ReloadStateHash;

        if (_upperBodyLayer < _animator.layerCount)
        {
            if (_animator.IsInTransition(_upperBodyLayer))
            {
                AnimatorStateInfo next = _animator.GetNextAnimatorStateInfo(_upperBodyLayer);
                if (next.shortNameHash == stateHash)
                {
                    _enteredState = true;
                    return Mathf.Clamp01(next.normalizedTime);
                }
            }
            AnimatorStateInfo current = _animator.GetCurrentAnimatorStateInfo(_upperBodyLayer);
            if (current.shortNameHash == stateHash)
            {
                _enteredState = true;
                return Mathf.Clamp01(current.normalizedTime);
            }
            if (_enteredState) return 1f; // đã rời state reload
        }
        return Mathf.Clamp01((Time.time - _reloadStart) / Mathf.Max(0.1f, timing.Duration));
    }

    private bool IsInUpperState(int hash)
    {
        if (_upperBodyLayer >= _animator.layerCount) return false;
        if (_animator.IsInTransition(_upperBodyLayer) && _animator.GetNextAnimatorStateInfo(_upperBodyLayer).shortNameHash == hash) return true;
        return _animator.GetCurrentAnimatorStateInfo(_upperBodyLayer).shortNameHash == hash;
    }

    /// <summary>IK giải tích 2 xương (vai - khuỷu - cổ tay), giữ nguyên mặt phẳng khuỷu tay của anim.</summary>
    internal static void SolveTwoBone(Transform a, Transform b, Transform c, Vector3 target)
    {
        if (a == null || b == null || c == null) return;
        Vector3 pa = a.position, pb = b.position, pc = c.position;
        float lab = Vector3.Distance(pa, pb);
        float lcb = Vector3.Distance(pb, pc);
        float lat = Mathf.Clamp(Vector3.Distance(pa, target), 0.001f, lab + lcb - 0.001f);

        float acAb0 = Angle(pc - pa, pb - pa);
        float baBc0 = Angle(pa - pb, pc - pb);
        float acAt0 = Angle(pc - pa, target - pa);

        float acAb1 = Mathf.Acos(Mathf.Clamp((lcb * lcb - lab * lab - lat * lat) / (-2f * lab * lat), -1f, 1f));
        float baBc1 = Mathf.Acos(Mathf.Clamp((lat * lat - lab * lab - lcb * lcb) / (-2f * lab * lcb), -1f, 1f));

        Vector3 axis0 = Vector3.Cross(pc - pa, pb - pa);
        if (axis0.sqrMagnitude < 1e-8f) axis0 = Vector3.Cross(pc - pa, a.up);
        axis0.Normalize();
        Vector3 axis1 = Vector3.Cross(pc - pa, target - pa);
        bool swing = axis1.sqrMagnitude > 1e-8f;
        if (swing) axis1.Normalize();

        Quaternion aRot = a.rotation, bRot = b.rotation;
        Quaternion bend = Quaternion.AngleAxis((acAb1 - acAb0) * Mathf.Rad2Deg, axis0);
        Quaternion turn = swing ? Quaternion.AngleAxis(acAt0 * Mathf.Rad2Deg, axis1) : Quaternion.identity;
        a.rotation = turn * bend * aRot;
        // Khuỷu: xoay quanh cùng trục bend, tính từ rotation gốc rồi áp lại cho xương con của a đã xoay.
        Quaternion bLocalBend = Quaternion.AngleAxis((baBc1 - baBc0) * Mathf.Rad2Deg, Quaternion.Inverse(bRot) * axis0);
        b.localRotation = b.localRotation * bLocalBend;
    }

    private static float Angle(Vector3 x, Vector3 y)
    {
        float d = x.magnitude * y.magnitude;
        return d < 1e-8f ? 0f : Mathf.Acos(Mathf.Clamp(Vector3.Dot(x, y) / d, -1f, 1f));
    }
}
