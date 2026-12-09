using UnityEngine;
using UnityEngine.Rendering;

namespace VRSwat.Player
{
    /// <summary>
    /// Vệt máu quanh tầm nhìn báo tình trạng máu. Ảnh nằm cố định ở viền, chỉ có độ đậm đổi:
    /// máu đầy thì không thấy gì, càng mất máu càng đậm dần. Vừa trúng đạn thì đậm lên một nhịp
    /// rồi dịu về mức theo máu.
    /// Hình vệt lấy từ texture có alpha, mặc định Assets/Textures/BloodVignette.png.
    ///
    /// Gắn trên camera của người chơi (Main Camera trong XR Origin), không gắn trên object gốc:
    /// lớp phủ là một tấm quad sinh ra lúc chạy, làm con của mắt, nằm ngay sát mặt phẳng near.
    /// Không dùng Canvas Screen Space Overlay vì kiểu đó không hiện trên kính VR, cũng không dùng
    /// post-process vì Volume override cần dựng cả profile mà vẫn không chắc vẽ sau cùng.
    /// Cách làm giống <c>FlashbangReceiver</c>, xem comment ở shader VR SWAT/Damage Vignette.
    ///
    /// Máu đọc từ <see cref="PlayerHealth"/> (để trống ô Health thì tự tìm theo
    /// <see cref="PlayerHealth.Current"/>). Không có PlayerHealth thì component vẫn chạy được,
    /// gọi <see cref="SetHealthFraction"/> để tự điều khiển (dùng khi test hoặc khi máu nằm ở
    /// hệ thống khác).
    /// </summary>
    [AddComponentMenu("VR SWAT/Damage Vignette")]
    [DisallowMultipleComponent]
    public class DamageVignette : MonoBehaviour
    {
        public const string VignetteShaderName = "VR SWAT/Damage Vignette";

        private static readonly int SplatterTexId = Shader.PropertyToID("_SplatterTex");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int IntensityId = Shader.PropertyToID("_Intensity");
        private static readonly int SpreadId = Shader.PropertyToID("_Spread");
        private static readonly int MaskPowerId = Shader.PropertyToID("_MaskPower");

        [Header("Nguồn máu")]
        [Tooltip("Để trống sẽ tự tìm: PlayerHealth trên object cha, rồi PlayerHealth.Current.")]
        [SerializeField] private PlayerHealth health;

        [Header("Mắt")]
        [Tooltip("Mắt người chơi. Để trống thì lấy chính object này (nên gắn script lên camera).")]
        [SerializeField] private Transform eye;

        [Header("Hình thức")]
        [Tooltip("Shader vẽ viền. Để trống sẽ tự tìm theo tên, nhưng nên gán sẵn: shader không " +
                 "được asset nào tham chiếu có thể bị loại khỏi build.")]
        [SerializeField] private Shader vignetteShader;

        [Tooltip("Ảnh vệt máu, alpha quyết định chỗ nào có máu (giữa trong, viền đặc). " +
                 "Mặc định dùng Assets/Textures/BloodVignette.png. Để trống thì không hiện gì.")]
        [SerializeField] private Texture2D splatterTexture;

        [Tooltip("Nhân vào màu của ảnh. Trắng = giữ nguyên màu gốc, chỉnh tối đi cho máu sẫm hơn.")]
        [SerializeField] private Color vignetteColor = Color.white;

        [Tooltip("Độ đục tối đa lúc gần chết. 1 = đỏ kín.")]
        [Range(0f, 1f)]
        [SerializeField] private float maxOpacity = 0.85f;

        [Tooltip("Độ đậm theo máu: trục X là máu còn lại 0..1, trục Y là độ đậm 0..1. " +
                 "Mặc định: đầy máu không thấy gì, nhưng vừa mất một chút (90%) là đã thấy rõ vệt, " +
                 "rồi đậm dần tới lúc gần chết.")]
        [SerializeField]
        private AnimationCurve intensityByHealth = new AnimationCurve(
            new Keyframe(0f, 1f),
            new Keyframe(0.4f, 0.82f),
            new Keyframe(0.7f, 0.6f),
            new Keyframe(0.9f, 0.4f),
            new Keyframe(1f, 0f));

        [Tooltip("Cỡ của vệt, cố định (không đổi theo máu). 0 = ảnh vừa khít tầm nhìn, lớn hơn " +
                 "thì phóng to ra nên viền máu dày hơn và ăn vào trong một chút.")]
        [Range(0f, 1f)]
        [SerializeField] private float spread;

        [Tooltip("Độ gắt của vệt. > 1 = chỉ chỗ máu đặc mới hiện (vệt gọn, viền sạch), " +
                 "< 1 = mấy giọt mờ cũng hiện rõ.")]
        [Range(0.25f, 4f)]
        [SerializeField] private float maskPower = 1f;

        [Header("Chuyển mượt")]
        [Tooltip("Tốc độ viền đuổi theo mức máu (đơn vị độ đậm / giây). Lớn = đổi gắt, nhỏ = mượt.")]
        [SerializeField, Min(0.01f)] private float smoothSpeed = 1.5f;

        [Header("Lóe đỏ khi trúng đạn")]
        [Tooltip("Cộng thêm ngần này độ đậm ngay lúc trúng đạn (ngoài mức theo máu). 0 = tắt.")]
        [Range(0f, 1f)]
        [SerializeField] private float hitFlashStrength = 0.3f;

        [Tooltip("Số giây để cái lóe đó tan hết.")]
        [SerializeField, Min(0.01f)] private float hitFlashDuration = 0.45f;

        [Tooltip("Sát thương lớn thì lóe mạnh hơn: lượng máu mất ứng với lóe tối đa. " +
                 "<= 0 = phát nào cũng lóe như nhau.")]
        [SerializeField] private float hitFlashFullDamage = 25f;

        [Header("Nhịp đập lúc nguy kịch")]
        [Tooltip("Máu dưới ngưỡng này (0..1) thì vệt phập phồng theo nhịp tim. 0 = tắt.")]
        [Range(0f, 1f)]
        [SerializeField] private float pulseBelowFraction = 0.3f;

        [Tooltip("Biên độ phập phồng (độ đậm). Mặc định 0 = tắt, chỉnh lên ~0.12 nếu muốn có.")]
        [Range(0f, 0.5f)]
        [SerializeField] private float pulseAmount;

        [Tooltip("Số nhịp mỗi giây.")]
        [SerializeField, Min(0.1f)] private float pulseSpeed = 1.6f;

        [Header("Test (chỉnh tay mức máu)")]
        [Tooltip("Bật: bỏ qua máu thật của PlayerHealth, dùng Debug Fraction bên dưới. " +
                 "Kéo thanh trượt lúc đang Play để xem vệt ở từng mức máu. Nhớ tắt khi chơi thật.")]
        [SerializeField] private bool debugOverride;

        [Tooltip("Mức máu giả lập (1 = đầy, 0 = chết).")]
        [Range(0f, 1f)]
        [SerializeField] private float debugFraction = 1f;

        private MeshRenderer vignetteRenderer;
        private Material vignetteMaterial;
        private Mesh vignetteMesh;

        private float fraction = 1f;
        private float current;
        private float flash;
        private float flashDecayPerSecond;
        private bool subscribed;

        /// <summary>Mắt dùng để dựng lớp phủ.</summary>
        private Transform Eye => eye != null ? eye : transform;

        /// <summary>Độ đậm đang vẽ (0..1), gồm cả lóe và nhịp đập. Để debug / UI khác đọc.</summary>
        public float CurrentIntensity { get; private set; }

        private void Awake()
        {
            if (health == null) health = GetComponentInParent<PlayerHealth>();
            EnsureOverlay();
        }

        private void OnEnable()
        {
            if (health == null) health = PlayerHealth.Current;
            Subscribe();

            // Vào scene là khớp ngay với mức máu hiện tại, không fade từ 0 lên.
            if (health != null) fraction = health.IsDead ? 0f : health.HealthFraction;
            current = TargetFromHealth();
            flash = 0f;
            Apply();
        }

        private void OnDisable()
        {
            Unsubscribe();
            if (vignetteRenderer != null) vignetteRenderer.enabled = false;
        }

        private void OnDestroy()
        {
            if (vignetteMaterial != null) Destroy(vignetteMaterial);
            if (vignetteMesh != null) Destroy(vignetteMesh);
        }

        private void Subscribe()
        {
            if (subscribed || health == null) return;
            health.OnDamaged?.AddListener(OnPlayerDamaged);
            health.OnRevived?.AddListener(OnPlayerRevived);
            subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!subscribed || health == null) return;
            health.OnDamaged?.RemoveListener(OnPlayerDamaged);
            health.OnRevived?.RemoveListener(OnPlayerRevived);
            subscribed = false;
        }

        private void Update()
        {
            // unscaledDeltaTime: màn hình chết / menu có thể đặt Time.timeScale = 0, viền vẫn phải chuyển.
            float dt = Time.unscaledDeltaTime;

            if (debugOverride) fraction = Mathf.Clamp01(debugFraction);
            else if (health != null) fraction = health.IsDead ? 0f : health.HealthFraction;

            current = Mathf.MoveTowards(current, TargetFromHealth(), smoothSpeed * dt);

            if (flash > 0f) flash = Mathf.Max(0f, flash - flashDecayPerSecond * dt);

            Apply();
        }

        private float TargetFromHealth()
        {
            return Mathf.Clamp01(intensityByHealth.Evaluate(Mathf.Clamp01(fraction))) * maxOpacity;
        }

        private void Apply()
        {
            if (vignetteRenderer == null) return;

            float total = Mathf.Clamp01(current + flash + Pulse());
            CurrentIntensity = total;

            bool visible = total > 0.002f;
            if (vignetteRenderer.enabled != visible) vignetteRenderer.enabled = visible;
            if (!visible) return;

            // Ảnh đứng yên ở viền: chỉ độ đậm đổi theo máu, cỡ vệt giữ nguyên.
            vignetteMaterial.SetColor(ColorId, vignetteColor);
            vignetteMaterial.SetFloat(IntensityId, total);
            vignetteMaterial.SetFloat(SpreadId, spread);
            vignetteMaterial.SetFloat(MaskPowerId, maskPower);
        }

        private float Pulse()
        {
            if (pulseAmount <= 0f || pulseBelowFraction <= 0f || fraction > pulseBelowFraction)
                return 0f;

            // Càng gần chết nhịp càng rõ.
            float weight = 1f - Mathf.Clamp01(fraction / pulseBelowFraction);
            float wave = Mathf.Abs(Mathf.Sin(Time.unscaledTime * Mathf.PI * pulseSpeed));
            return wave * pulseAmount * weight;
        }

        // ---------- API công khai ----------

        /// <summary>
        /// Tự đặt mức máu (0..1) khi không dùng <see cref="PlayerHealth"/>. Có PlayerHealth thì
        /// giá trị này bị ghi lại ở frame sau.
        /// </summary>
        public void SetHealthFraction(float value)
        {
            fraction = Mathf.Clamp01(value);
        }

        /// <summary>Lóe đỏ một nhịp (0..1 độ đậm cộng thêm). Dùng cho cú trúng không qua PlayerHealth.</summary>
        public void Flash(float strength)
        {
            strength = Mathf.Clamp01(strength);
            if (strength <= 0f) return;

            // Lấy cái mạnh hơn thay vì cộng dồn, để một loạt đạn không làm đỏ kín màn.
            flash = Mathf.Max(flash, strength);
            flashDecayPerSecond = flash / Mathf.Max(0.01f, hitFlashDuration);
        }

        /// <summary>Về trạng thái máu đầy ngay lập tức (bắt đầu lại màn).</summary>
        public void ResetVignette()
        {
            fraction = health != null ? health.HealthFraction : 1f;
            flash = 0f;
            current = TargetFromHealth();
            Apply();
        }

        private void OnPlayerDamaged(float amount)
        {
            if (hitFlashStrength <= 0f) return;

            float scale = hitFlashFullDamage > 0f ? Mathf.Clamp01(amount / hitFlashFullDamage) : 1f;
            Flash(hitFlashStrength * Mathf.Max(scale, 0.25f));
        }

        private void OnPlayerRevived() => ResetVignette();

        // ---------- Dựng lớp phủ ----------

        private void EnsureOverlay()
        {
            if (vignetteRenderer != null) return;

            Transform target = Eye;
            if (target == null) return;

            Shader shader = vignetteShader != null ? vignetteShader : Shader.Find(VignetteShaderName);
            if (shader == null)
            {
                Debug.LogError("[DamageVignette] Không tìm thấy shader " + VignetteShaderName +
                               ". Gán tay vào ô Vignette Shader của Damage Vignette.", this);
                return;
            }

            Camera cam = target.GetComponent<Camera>();
            float near = cam != null ? cam.nearClipPlane : 0.05f;
            float distance = Mathf.Max(near * 2f, 0.03f);

            var go = new GameObject("DamageVignetteOverlay");
            go.transform.SetParent(target, false);
            go.transform.SetLocalPositionAndRotation(new Vector3(0f, 0f, distance), Quaternion.identity);

            // Quad rộng gấp 40 lần khoảng cách tới mắt: phủ khoảng 174 độ, kín cả hai mắt kể cả
            // khi mắt lệch sang hai bên so với gốc camera.
            go.transform.localScale = Vector3.one * distance * 40f;

            vignetteMesh = CreateQuad();
            go.AddComponent<MeshFilter>().sharedMesh = vignetteMesh;

            vignetteMaterial = new Material(shader) { name = "DamageVignette (runtime)" };

            if (splatterTexture != null)
                vignetteMaterial.SetTexture(SplatterTexId, splatterTexture);
            else
                Debug.LogWarning("[DamageVignette] Chưa gán ô Splatter Texture, sẽ không thấy gì. " +
                                 "Kéo Assets/Textures/BloodVignette.png vào đó.", this);

            vignetteRenderer = go.AddComponent<MeshRenderer>();
            vignetteRenderer.sharedMaterial = vignetteMaterial;
            vignetteRenderer.shadowCastingMode = ShadowCastingMode.Off;
            vignetteRenderer.receiveShadows = false;
            vignetteRenderer.lightProbeUsage = LightProbeUsage.Off;
            vignetteRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            vignetteRenderer.allowOcclusionWhenDynamic = false;
            vignetteRenderer.enabled = false;
        }

        private static Mesh CreateQuad()
        {
            var mesh = new Mesh { name = "DamageVignetteQuad" };

            mesh.SetVertices(new System.Collections.Generic.List<Vector3>
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
            });

            mesh.SetTriangles(new System.Collections.Generic.List<int> { 0, 2, 1, 2, 3, 1 }, 0);
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(1f, 1f, 0.01f));

            return mesh;
        }

        // ---------- Debug trong Editor ----------

        /// <summary>
        /// Giả lập mức máu để xem vệt, bỏ qua PlayerHealth cho tới khi gọi
        /// <see cref="ClearDebugOverride"/>. Dùng cho các mục Test trong Context Menu.
        /// </summary>
        public void DebugSetFraction(float value)
        {
            debugOverride = true;
            debugFraction = Mathf.Clamp01(value);
            fraction = debugFraction;
        }

        /// <summary>Thôi giả lập, quay về đọc máu thật của PlayerHealth.</summary>
        [ContextMenu("Test: Disable Simulation (use real health)")]
        public void ClearDebugOverride()
        {
            debugOverride = false;
            if (health != null) fraction = health.IsDead ? 0f : health.HealthFraction;
        }

        [ContextMenu("Test: Health 100%")]
        private void DebugFraction100() => DebugSetFraction(1f);

        [ContextMenu("Test: Health 90%")]
        private void DebugFraction90() => DebugSetFraction(0.9f);

        [ContextMenu("Test: Health 80%")]
        private void DebugFraction80() => DebugSetFraction(0.8f);

        [ContextMenu("Test: Health 70%")]
        private void DebugFraction70() => DebugSetFraction(0.7f);

        [ContextMenu("Test: Health 50%")]
        private void DebugFraction50() => DebugSetFraction(0.5f);

        [ContextMenu("Test: Health 30%")]
        private void DebugFraction30() => DebugSetFraction(0.3f);

        [ContextMenu("Test: Health 15%")]
        private void DebugFraction15() => DebugSetFraction(0.15f);

        [ContextMenu("Test: Health 0%")]
        private void DebugFraction0() => DebugSetFraction(0f);

        [ContextMenu("Test: Pulse (took a hit)")]
        private void DebugFlash() => Flash(hitFlashStrength);

        private void OnValidate()
        {
            // Đổi texture / màu lúc đang chạy thì thấy ngay.
            if (Application.isPlaying && vignetteMaterial != null && splatterTexture != null)
                vignetteMaterial.SetTexture(SplatterTexId, splatterTexture);
        }
    }
}
