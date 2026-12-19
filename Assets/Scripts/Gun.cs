using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

public class Gun : MonoBehaviour
{
    public enum FireMode
    {
        Single,
        Auto
    }

    [Header("Weapon")]
    [Tooltip("Loại súng, gửi kèm sự kiện PLAYER_SHOOT_TARGET để target biết bị bắn bằng súng gì.")]
    [SerializeField] private WeaponType weaponType = WeaponType.Pistol;
    public WeaponType Type => weaponType;

    [Header("Fire Mode")]
    [Tooltip("Single: mỗi lần kéo cò bắn 1 viên. Auto: giữ cò bắn liên tục đến khi hết đạn.")]
    [SerializeField] private FireMode fireMode = FireMode.Single;
    [Tooltip("Tốc độ bắn ở chế độ Auto (viên/phút).")]
    [SerializeField] private float roundsPerMinute = 700f;
    public FireMode Mode => fireMode;

    [Header("Gun Shot Effect")]
    [Tooltip("Object hiệu ứng đang tắt sẵn trong súng (được nhân bản tại chỗ mỗi phát), hoặc một " +
             "prefab trong Project (được sinh ra tại Muzzle Point, +Z là hướng nòng).")]
    [SerializeField] private GameObject gunShotEffect;
    [Tooltip("Các hiệu ứng phát kèm Gun Shot Effect mỗi phát, cùng cách dùng (VD: chớp lửa + khói).")]
    [SerializeField] private GameObject[] additionalGunShotEffects;
    [SerializeField] private float gunShotLiveTime = 0.1f;

    [Header("Muzzle Sparks (tia lửa đầu nòng)")]
    [Tooltip("Material cho hạt tia lửa (URP Particles, additive). Để trống = tắt tia lửa.")]
    [SerializeField] private Material muzzleSparkMaterial;
    [Tooltip("Số tia lửa mỗi phát, chọn ngẫu nhiên trong khoảng [x, y].")]
    [SerializeField] private Vector2Int sparksPerShot = new Vector2Int(8, 14);
    [Tooltip("Tốc độ bay ra (m/s), ngẫu nhiên trong khoảng [x, y].")]
    [SerializeField] private Vector2 sparkSpeed = new Vector2(3f, 9f);
    [Tooltip("Thời gian sống của 1 tia (giây), ngẫu nhiên trong khoảng [x, y].")]
    [SerializeField] private Vector2 sparkLifetime = new Vector2(0.06f, 0.22f);
    [Tooltip("Độ dày tia (m), ngẫu nhiên trong khoảng [x, y].")]
    [SerializeField] private Vector2 sparkSize = new Vector2(0.003f, 0.008f);
    [Tooltip("Nửa góc nón tản của chùm tia lửa (độ).")]
    [SerializeField] [Range(0f, 90f)] private float sparkConeAngle = 18f;
    [Tooltip("Độ kéo dài vệt theo vận tốc. Cao hơn = vệt dài hơn.")]
    [SerializeField] private float sparkStretch = 0.012f;
    [Tooltip("Hệ số trọng lực lên tia lửa.")]
    [SerializeField] private float sparkGravity = 0.6f;
    [SerializeField] [ColorUsage(true, true)] private Color sparkColorHot = new Color(1f, 0.9f, 0.55f, 1f);
    [SerializeField] [ColorUsage(true, true)] private Color sparkColorCool = new Color(1f, 0.45f, 0.08f, 1f);
    [Tooltip("Đẩy điểm phát tia lửa ra trước Muzzle Point (m), cho tia không mọc từ trong nòng.")]
    [SerializeField] private float sparkForwardOffset = 0.01f;

    private ParticleSystem muzzleSparks;

    [Header("Aim")]
    [Tooltip("Gốc tia bắn. +Z chỉ ra hướng nòng.")]
    [SerializeField] private Transform muzzlePoint;

    [Header("Shell")]
    [Tooltip("Bộ nhả vỏ đạn trên súng, nhả ngay tại phát bắn. Để trống = súng không nhả vỏ ở đây. " +
             "Nếu muốn vỏ ra theo nhịp pump thì để trống và nối ShellEjector.EjectSpent vào " +
             "GunAmmoManager.OnSpentCaseEjected, ĐỮNG làm cả hai: vỏ sẽ ra hai lần.")]
    [SerializeField] private ShellEjector shellEjector;

    [Header("Ammo")]
    [SerializeField] private GunAmmoManager ammoManager;
    [SerializeField] private AudioSource dryFireAudioSource;

    [Header("Gun Shot Sound")]
    [SerializeField] private AudioSource gunShotAudioSource;
    [SerializeField] private AudioClip gunShotClip;

    [Header("Charging Handle")]
    [Tooltip("Tay cò tự giật về PositionRefill mỗi phát. Để trống sẽ tự tìm trong children.")]
    [SerializeField] private ChargingHandle chargingHandle;
    [Tooltip("Bật cho súng pump: không tự giật tay cò, người chơi phải tự kéo pump để lên nòng.")]
    [SerializeField] private bool manualCycleOnly;

    [Header("Physics (chống rung khi súng rơi / đặt xuống)")]
    [Tooltip("Tự chỉnh Rigidbody của súng lúc Awake cho tiếp đất êm, không nảy lập bập.")]
    [SerializeField] private bool stabilizeBodyPhysics = true;
    [Tooltip("Khối lượng súng (kg). 0 = giữ nguyên giá trị đang set trên Rigidbody.")]
    [SerializeField] private float bodyMass;
    [Tooltip("Số vòng giải va chạm. Cao hơn = nằm yên chắc hơn trên mặt bàn.")]
    [SerializeField] private int solverIterations = 16;
    [SerializeField] private int solverVelocityIterations = 4;
    [Tooltip("Giới hạn tốc độ đẩy ra khi bị lún vào vật khác (m/s). Thấp = không bị bật nảy sau khi " +
             "rơi, nhưng ĐỪNG hạ xuống quá thấp: mỗi lần lún sâu (lòng bàn tay lúc thả, băng đạn " +
             "trong khoang) sẽ bị kéo thành một đợt rung dài nhiều bước physics thay vì một cú bật " +
             "nhanh. Mặc định Unity là 10; 3 vừa đủ êm mà vẫn thoát overlap gọn.")]
    [SerializeField] private float maxDepenetrationVelocity = 3f;
    [Tooltip("Cản tịnh tiến / cản quay tối thiểu, giúp súng tắt dao động thừa và ngủ được.")]
    [SerializeField] private float minLinearDamping = 0.05f;
    [SerializeField] private float minAngularDamping = 0.5f;

    [Header("Physics (chống súng xuyên bàn / tường khi đang cầm)")]
    [Tooltip("Giới hạn mức tăng vận tốc mỗi bước physics lúc đang cầm. Tay là kinematic nên chui " +
             "thẳng vào bàn được; không có giới hạn này thì XRI set vận tốc súng = quãng cách / " +
             "dt, vọt lên vài chục m/s và xuyên qua mặt bàn trong đúng 1 bước physics.")]
    [SerializeField] private bool limitHeldVelocity = true;
    [Tooltip("m/s mỗi bước physics. 10 ~ 11 cm/bước ở 90 Hz, mỏng hơn mọi vật trong scene.")]
    [SerializeField] private float maxLinearVelocityDelta = 10f;
    [Tooltip("rad/s mỗi bước physics.")]
    [SerializeField] private float maxAngularVelocityDelta = 20f;
    [Tooltip("Tự thêm HeldItemWallBlocker nếu prefab chưa có: giữ Movement Type = Instantaneous " +
             "(bám tay mượt) mà súng vẫn bị tường / bàn chặn lại.")]
    [SerializeField] private bool blockHeldGunAtWalls = true;

    [Header("Ballistics")]
    [SerializeField] private float maxRange = 100f;
    [Tooltip("Sát thương MỖI tia bắn ra. Với đạn ghém (Pellets Per Shot > 1) đây là sát thương " +
             "của 1 hạt ghém, nên muốn giữ nguyên tổng sát thương một phát thì chia cho số hạt.")]
    [SerializeField] private float damage = 25f;
    [SerializeField] private LayerMask hittableLayers = ~0;
    [SerializeField] private GameObject impactEffect;
    [SerializeField] private float impactEffectLiveTime = 2f;

    [Header("Buckshot (đạn ghém)")]
    [Tooltip("Số hạt ghém mỗi phát. 1 = súng bắn 1 viên (rifle, pistol). Shotgun thường 8 - 9 hạt.")]
    [SerializeField] [Min(1)] private int pelletsPerShot = 1;
    [Tooltip("Nửa góc nón tản của chùm ghém (độ) - độ lệch tối đa của 1 hạt so với trục nòng. " +
             "3 - 5 độ là chùm shotgun điển hình. Chỉ dùng khi Pellets Per Shot > 1.")]
    [SerializeField] private float pelletSpreadDegrees = 4f;
    [Tooltip("Độ dồn ghém về tâm chùm. 1 = rải đều trên mặt đĩa; > 1 = dày ở tâm, thưa ở rìa " +
             "(giống chùm đạn thật hơn).")]
    [SerializeField] [Min(0.1f)] private float pelletCenterBias = 1.5f;
    [Tooltip("Chỉ phát tiếng va chạm cho hạt ghém đầu tiên trúng đích. Tắt đi thì cả chùm cùng " +
             "kêu, tranh nhau pool AudioSource và nghe thành tiếng rè ngắt quãng.")]
    [SerializeField] private bool singleImpactSoundPerShot = true;

    private XRGrabInteractable grabInteractable;
    private GunRecoilController recoilController;
    private GunHapticFeedback hapticFeedback;

    private bool triggerHeld;
    private object activeInteractor;
    private float nextFireTime;

    private float FireInterval => 60f / Mathf.Max(1f, roundsPerMinute);

    private void Awake()
    {
        grabInteractable = GetComponent<XRGrabInteractable>();
        recoilController = GetComponent<GunRecoilController>();
        hapticFeedback = GetComponent<GunHapticFeedback>();

        if (ammoManager == null)
            ammoManager = GetComponent<GunAmmoManager>();

        if (chargingHandle == null)
            chargingHandle = GetComponentInChildren<ChargingHandle>(true);

        if (stabilizeBodyPhysics)
            StabilizeBodyPhysics();

        if (blockHeldGunAtWalls && GetComponent<HeldItemWallBlocker>() == null)
            gameObject.AddComponent<HeldItemWallBlocker>();

        if (limitHeldVelocity)
            LimitHeldVelocity();

        BuildMuzzleSparks();
    }

    // Đặt bằng code chứ không chỉ tick trong Inspector: cả 3 khẩu dùng chung Gun.cs nên khỏi phải
    // nhớ tick từng khẩu, và không mất khi scene bị ghi đè.
    private void LimitHeldVelocity()
    {
        if (grabInteractable == null)
            return;

        // Chỉ Velocity Tracking mới chạy qua solver vật lý. Kinematic / Instantaneous là dịch
        // thẳng transform nên không gì chặn được, có set gì cũng vẫn xuyên.
        // Instantaneous + HeldItemWallBlocker: chặn tường đã do blocker lo, không có gì để giới hạn.
        if (grabInteractable.movementType == XRBaseInteractable.MovementType.Instantaneous &&
            GetComponent<HeldItemWallBlocker>() != null)
            return;

        if (grabInteractable.movementType !=
            XRBaseInteractable.MovementType.VelocityTracking)
        {
            Debug.LogWarning(
                $"{name}: Movement Type đang là {grabInteractable.movementType}, súng sẽ xuyên qua " +
                "bàn/tường khi cầm. Đổi sang Velocity Tracking trên XR Grab Interactable.", this);
            return;
        }

        grabInteractable.limitLinearVelocity = true;
        grabInteractable.limitAngularVelocity = true;
        grabInteractable.maxLinearVelocityDelta = Mathf.Max(0.1f, maxLinearVelocityDelta);
        grabInteractable.maxAngularVelocityDelta = Mathf.Max(0.1f, maxAngularVelocityDelta);
    }

    // Mặc định của Unity (Discrete + Interpolate None + mass 1 + maxDepenetrationVelocity 10) làm
    // súng rơi từ cao xuống lún sâu vào mặt bàn trong 1 bước physics, rồi bị đẩy ngược lên rất
    // mạnh -> nảy lại nhiều lần. Siết mấy thông số này lại thì súng chạm bàn là nằm yên.
    private void StabilizeBodyPhysics()
    {
        Rigidbody body = GetComponent<Rigidbody>();

        if (body == null)
            return;

        if (bodyMass > 0f)
            body.mass = bodyMass;

        body.linearDamping = Mathf.Max(body.linearDamping, minLinearDamping);
        body.angularDamping = Mathf.Max(body.angularDamping, minAngularDamping);
        body.solverIterations = Mathf.Max(body.solverIterations, solverIterations);
        body.solverVelocityIterations = Mathf.Max(body.solverVelocityIterations, solverVelocityIterations);
        body.maxDepenetrationVelocity = Mathf.Max(0.1f, maxDepenetrationVelocity);
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
    }

    void Start()
    {
        grabInteractable.activated.AddListener(OnTriggerPressed);
        grabInteractable.deactivated.AddListener(OnTriggerReleased);
        grabInteractable.selectExited.AddListener(OnSelectExited);
        grabInteractable.selectEntered.AddListener(OnSelectEntered);
    }

    private void Update()
    {
        if (fireMode != FireMode.Auto || !triggerHeld)
            return;

        if (grabInteractable == null || !grabInteractable.isSelected)
        {
            triggerHeld = false;
            return;
        }

        while (Time.time >= nextFireTime)
        {
            if (!TryShoot(activeInteractor))
            {
                triggerHeld = false;
                return;
            }

            nextFireTime += FireInterval;
        }
    }

    private void OnTriggerPressed(ActivateEventArgs args)
    {
        activeInteractor = args.interactorObject;
        triggerHeld = true;
        nextFireTime = Time.time + FireInterval;

        if (!TryShoot(activeInteractor))
            triggerHeld = false;
    }

    private void OnTriggerReleased(DeactivateEventArgs args)
    {
        triggerHeld = false;
    }

    /// <summary>Đang nằm trong tay người chơi (không tính socket/giá súng).</summary>
    public bool IsHeldByHand { get; private set; }

    // Tính lại trạng thái "đang cầm trên tay", chỉ phát tín hiệu khi trạng thái đổi (cầm lên / thả hẳn).
    // excluded: interactor vừa rời đi, phòng trường hợp XRI chưa gỡ nó khỏi danh sách trước khi báo sự kiện.
    private void RefreshHeld(UnityEngine.XR.Interaction.Toolkit.Interactors.IXRSelectInteractor excluded = null)
    {
        bool held = false;
        foreach (var it in grabInteractable.interactorsSelecting)
        {
            if (it == excluded || it is UnityEngine.XR.Interaction.Toolkit.Interactors.XRSocketInteractor) continue;
            held = true;
            break;
        }
        if (held == IsHeldByHand) return;
        IsHeldByHand = held;
        ObserverManager.InvokeEvent(held ? CONST.WEAPON_GRABBED : CONST.WEAPON_RELEASED, this);
    }

    private void OnSelectEntered(SelectEnterEventArgs args) => RefreshHeld();

    private void OnSelectExited(SelectExitEventArgs args)
    {
        triggerHeld = false;
        RefreshHeld(args.interactorObject);
    }

    /// <summary>Bắn 1 viên. Trả về false khi không còn đạn (đã phát dry fire).</summary>
    private bool TryShoot(object interactorObject)
    {
        if (ammoManager != null && !ammoManager.TryFireRound())
        {
            PlayDryFireEffect();
            hapticFeedback?.PlayDryFire(interactorObject);
            return false;
        }

        FireRaycast();
        PlayGunShotSound();
        PlayGunShotEffect();
        PlayMuzzleSparks();
        recoilController?.RegisterShot();
        hapticFeedback?.PlayShot(interactorObject);
        if (!manualCycleOnly)
        {
            bool emptyAfterShot = ammoManager != null && !ammoManager.IsChambered && !ammoManager.HasAmmo;
            float cycleBudget = fireMode == FireMode.Auto && !emptyAfterShot ? FireInterval : 0f;
            chargingHandle?.PlayCycle(emptyAfterShot, cycleBudget);
        }

        // Nhả vỏ ngay tại phát bắn, kể cả súng pump. Khẩu nào muốn vỏ ra theo nhịp pump thì
        // để trống field này và nối qua event OnSpentCaseEjected của GunAmmoManager.
        shellEjector?.EjectSpent();

        return true;
    }

    /// <summary>
    /// Bắn ra Pellets Per Shot tia trong 1 phát. Trục chùm đã gồm độ lệch do recoil/heat,
    /// mỗi hạt ghém lệch thêm trong hình nón Pellet Spread Degrees quanh trục đó.
    /// </summary>
    private void FireRaycast()
    {
        Transform origin = muzzlePoint != null ? muzzlePoint : transform;
        Vector3 axis = ApplySpread(origin.forward);
        int pellets = Mathf.Max(1, pelletsPerShot);
        bool impactSoundPlayed = false;

        for (int i = 0; i < pellets; i++)
        {
            Vector3 direction = pellets > 1 ? ApplyPelletSpread(axis) : axis;

            if (!Physics.Raycast(origin.position, direction, out RaycastHit hit, maxRange, hittableLayers, QueryTriggerInteraction.Ignore))
                continue;

            IDamageable damageable = hit.collider.GetComponentInParent<IDamageable>();
            damageable?.ApplyDamage(damage, hit);

            // Báo cho LightTarget / PopUpTarget biết bia nào bị trúng, bởi súng nào
            ObserverManager.InvokeEvent(CONST.PLAYER_SHOOT_TARGET, this, hit.collider.gameObject, hit);
            Debug.Log(this.weaponType + " " + hit.collider.gameObject.name);
            PlayImpactEffect(hit, !singleImpactSoundPerShot || !impactSoundPlayed);
            impactSoundPlayed = true;
        }
    }

    /// <summary>Độ lệch của cả chùm theo độ nóng nòng (recoil), áp 1 lần cho mỗi phát bắn.</summary>
    private Vector3 ApplySpread(Vector3 forward)
    {
        float spreadDegrees = recoilController != null ? recoilController.CurrentSpreadDegrees : 0f;

        if (spreadDegrees <= 0f)
            return forward;

        return Deflect(forward, Random.Range(0f, spreadDegrees));
    }

    /// <summary>Lệch 1 hạt ghém ra khỏi trục chùm, rải trong hình nón Pellet Spread Degrees.</summary>
    private Vector3 ApplyPelletSpread(Vector3 axis)
    {
        if (pelletSpreadDegrees <= 0f)
            return axis;

        // Lấy mẫu trên mặt đĩa: số mũ 0.5 cho phân bố đều theo diện tích (Random.value thẳng sẽ
        // dồn cục ở tâm), số mũ cao hơn thì kéo dần chùm về tâm.
        float unit = Mathf.Pow(Random.value, 0.5f * Mathf.Max(0.1f, pelletCenterBias));
        return Deflect(axis, unit * pelletSpreadDegrees);
    }

    /// <summary>
    /// Nghiêng axis đi angle độ theo một hướng ngẫu nhiên quanh nó. Trục nghiêng lấy vuông góc
    /// với axis chứ không dùng Vector3.up: bắn thẳng lên/xuống thì world up suy biến, mất tản.
    /// </summary>
    private static Vector3 Deflect(Vector3 axis, float angle)
    {
        if (angle <= 0f)
            return axis;

        Vector3 reference = Mathf.Abs(axis.y) < 0.99f ? Vector3.up : Vector3.right;
        Vector3 tiltAxis = Vector3.Cross(axis, reference).normalized;

        if (tiltAxis.sqrMagnitude < 0.0001f)
            return axis;

        return Quaternion.AngleAxis(Random.Range(0f, 360f), axis)
               * Quaternion.AngleAxis(angle, tiltAxis)
               * axis;
    }

    private void PlayImpactEffect(RaycastHit hit, bool playImpactSound)
    {
        // Lỗ đạn + tiếng va chạm: tự bỏ qua nếu scene không có BulletDecalManager.
        BulletDecalManager.SpawnImpact(hit, playImpactSound);

        if (impactEffect == null)
            return;

        GameObject instance = Instantiate(impactEffect, hit.point, Quaternion.LookRotation(hit.normal));
        Destroy(instance, impactEffectLiveTime);
    }

    private void PlayDryFireEffect()
    {
        if (dryFireAudioSource != null)
            dryFireAudioSource.Play();
    }

    private void PlayGunShotSound()
    {
        if (gunShotAudioSource != null && gunShotClip != null)
            gunShotAudioSource.PlayOneShot(gunShotClip);
    }

    private void PlayGunShotEffect()
    {
        SpawnGunShotEffect(gunShotEffect);

        if (additionalGunShotEffects == null)
            return;

        foreach (GameObject effect in additionalGunShotEffects)
            SpawnGunShotEffect(effect);
    }

    private void SpawnGunShotEffect(GameObject effect)
    {
        if (effect == null)
            return;

        // Object nằm sẵn trong súng: nhân bản ngay tại chỗ, cùng cha.
        if (effect.scene.IsValid())
        {
            GameObject instance = Instantiate(effect, effect.transform.position, effect.transform.rotation, effect.transform.parent);
            instance.SetActive(true);
            Destroy(instance, gunShotLiveTime);
            return;
        }

        // Prefab trong Project: sinh ở Muzzle Point, xoay ngẫu nhiên quanh trục nòng. Sinh không có
        // cha rồi mới gắn vào để giữ đúng kích thước gốc của prefab (súng thường bị scale > 1).
        Transform origin = muzzlePoint != null ? muzzlePoint : transform;
        GameObject flash = Instantiate(effect, origin.position,
            origin.rotation * Quaternion.AngleAxis(Random.value * 360f, Vector3.forward));
        flash.transform.SetParent(origin, true);
        flash.SetActive(true);

        // Khói sống lâu hơn chớp lửa: tách ra khỏi súng rồi tự huỷ khi hết hạt.
        foreach (ParticleSystem ps in flash.GetComponentsInChildren<ParticleSystem>())
        {
            ps.transform.SetParent(null, true);
            ParticleSystem.MainModule main = ps.main;
            Destroy(ps.gameObject, main.duration + main.startLifetime.constantMax);
        }

        Destroy(flash, gunShotLiveTime);
    }

    /// <summary>
    /// Dựng 1 hệ hạt tia lửa dùng chung cho mọi phát bắn của khẩu này, gắn ở Muzzle Point. Mô phỏng
    /// trong world space nên tia lửa bay tiếp theo quán tính chứ không dính theo nòng khi vung súng.
    /// </summary>
    private void BuildMuzzleSparks()
    {
        if (muzzleSparkMaterial == null)
            return;

        Transform origin = muzzlePoint != null ? muzzlePoint : transform;

        GameObject go = new GameObject("MuzzleSparks (runtime)");
        go.transform.SetParent(origin, false);
        go.transform.localPosition = new Vector3(0f, 0f, sparkForwardOffset);
        go.transform.localRotation = Quaternion.identity;

        muzzleSparks = go.AddComponent<ParticleSystem>();
        muzzleSparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = muzzleSparks.main;
        main.playOnAwake = false;
        main.loop = true;
        main.duration = 1f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        // Local: kích thước / tốc độ tính bằng mét thật, không bị phóng theo scale của súng.
        main.scalingMode = ParticleSystemScalingMode.Local;
        main.startLifetime = new ParticleSystem.MinMaxCurve(sparkLifetime.x, sparkLifetime.y);
        main.startSpeed = new ParticleSystem.MinMaxCurve(sparkSpeed.x, sparkSpeed.y);
        main.startSize = new ParticleSystem.MinMaxCurve(sparkSize.x, sparkSize.y);
        main.startColor = new ParticleSystem.MinMaxGradient(sparkColorHot, sparkColorCool);
        main.gravityModifier = sparkGravity;
        main.maxParticles = 256;

        ParticleSystem.EmissionModule emission = muzzleSparks.emission;
        emission.enabled = true;
        emission.rateOverTime = 0f;

        ParticleSystem.ShapeModule shape = muzzleSparks.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = sparkConeAngle;
        shape.radius = 0.004f;

        // Hãm dần cho tia lửa chậm lại như hạt kim loại nóng thật.
        ParticleSystem.LimitVelocityOverLifetimeModule limit = muzzleSparks.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.limit = 100f;
        limit.drag = 4f;

        ParticleSystem.ColorOverLifetimeModule color = muzzleSparks.colorOverLifetime;
        color.enabled = true;
        Gradient fade = new Gradient();
        fade.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.35f, 0.1f), 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.6f), new GradientAlphaKey(0f, 1f) });
        color.color = fade;

        ParticleSystem.SizeOverLifetimeModule size = muzzleSparks.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.3f));

        ParticleSystemRenderer psRenderer = go.GetComponent<ParticleSystemRenderer>();
        psRenderer.renderMode = ParticleSystemRenderMode.Stretch;
        psRenderer.velocityScale = sparkStretch;
        psRenderer.lengthScale = 2f;
        psRenderer.sharedMaterial = muzzleSparkMaterial;
        psRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        psRenderer.receiveShadows = false;
        psRenderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        psRenderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

        // Chạy liên tục với rate 0, mỗi phát bắn chỉ Emit một chùm.
        muzzleSparks.Play();
    }

    private void PlayMuzzleSparks()
    {
        if (muzzleSparks == null)
            return;

        int min = Mathf.Max(0, sparksPerShot.x);
        int max = Mathf.Max(min, sparksPerShot.y);
        int count = Random.Range(min, max + 1);

        if (count > 0)
            muzzleSparks.Emit(count);
    }

    private void OnDestroy()
    {
        if (grabInteractable != null)
        {
            grabInteractable.activated.RemoveListener(OnTriggerPressed);
            grabInteractable.deactivated.RemoveListener(OnTriggerReleased);
            grabInteractable.selectExited.RemoveListener(OnSelectExited);
            grabInteractable.selectEntered.RemoveListener(OnSelectEntered);
        }
    }
}
