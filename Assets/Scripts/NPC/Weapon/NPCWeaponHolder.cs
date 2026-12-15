using UnityEngine;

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
    private Transform _upperArm, _foreArm, _hand;
    private float _ikWeight = 1f;
    private float _aimUntil;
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
    public bool CanFire => _weapon != null && !IsStowed && !_reloading && !IsThrowing && !IsReaching && !_weapon.IsEmpty && (_npc == null || !_npc.IsDead);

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
        }
        if (_weapon != null) _weapon.SetOwner(transform);
        foreach (AnimatorControllerParameter p in _animator.parameters)
            if (p.nameHash == AimingHash && p.type == AnimatorControllerParameterType.Bool) _hasAimingParam = true;
    }

    /// <summary>
    /// Giữ súng ở tư thế ngắm (state Aim trên layer UpperBody = khung đầu của anim bắn).
    /// Gọi mỗi frame khi NPC đứng yên chuẩn bị / đang bắn. Không gọi nữa thì sau _aimHoldTime súng tự hạ xuống.
    /// </summary>
    public void KeepAiming() => _aimUntil = Time.time + _aimHoldTime;

    /// <summary>Hạ súng ngay (ngồi nấp, di chuyển...).</summary>
    public void StopAiming() => _aimUntil = 0f;

    /// <summary>Đang giơ súng ngắm (KeepAiming còn hiệu lực). Đồng đội dùng để đánh giá mức đe dọa.</summary>
    public bool IsAiming => _weapon != null && Time.time < _aimUntil;

    /// <summary>Lúc bắn phát gần nhất (Time.time). Chưa bắn thì âm vô cùng.</summary>
    public float LastFireTime { get; private set; } = float.NegativeInfinity;

    private bool ShouldAim(bool dead) =>
        !dead && _weapon != null && !IsStowed && !_reloading && !IsThrowing && !IsReaching && Time.time < _aimUntil;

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
        KeepAiming();
        Vector3 muzzle = _weapon.Muzzle != null ? _weapon.Muzzle.position : transform.position;
        NPCHearing.Report(muzzle, NPCWorldListener.GunshotRadius, NoiseType.Gunshot, transform.root.gameObject);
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
        if (_npc != null && !tactical) _npc.Say(NPCVoiceLine.Reloading); // hết băng giữa giao chiến: "Reloading!"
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

        float targetIk = !dead && _leftHandIK && WantsLeftHandIK() ? 1f : 0f;
        _ikWeight = Mathf.MoveTowards(_ikWeight, targetIk, Time.deltaTime / Mathf.Max(0.01f, _ikBlendTime));
    }

    // Chạy sau Animator: tay phải (và súng) đã ở tư thế của frame này.
    private void LateUpdate()
    {
        if (_hand == null) return;
        if (_ikWeight > 0f && _weapon != null && _weapon.LeftHandGrip != null)
        {
            Transform grip = _weapon.LeftHandGrip;
            Vector3 targetPos = Vector3.Lerp(_hand.position, grip.position, _ikWeight * _ikPositionWeight);
            Quaternion targetRot = Quaternion.Slerp(_hand.rotation, grip.rotation, _ikWeight * _ikRotationWeight);
            SolveTwoBone(_upperArm, _foreArm, _hand, targetPos);
            _hand.rotation = targetRot;
        }
        if (_reachWeight > 0f)
        {
            // Vươn tay (mở cửa): chỉ đặt vị trí, giữ hướng cổ tay của anim (không phụ thuộc trục xương của rig).
            float w = Mathf.SmoothStep(0f, 1f, _reachWeight);
            SolveTwoBone(_upperArm, _foreArm, _hand, Vector3.Lerp(_hand.position, _reachPos, w));
        }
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
