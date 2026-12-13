using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Hiệu ứng máu khi NPC (Enemy, Teammate, Hostage) trúng đạn (đạn NPC hoặc súng người chơi):
/// - Phun máu ở chỗ trúng: giọt máu văng ngược về phía người bắn (lỗ vào) và chùm sương máu theo hướng đạn (lỗ ra).
/// - Máu bắn lên tường / đồ vật / sàn phía sau người bị trúng (trong ~2.5 m theo hướng đạn) và vài giọt rơi xuống sàn.
/// - Vết thương (<see cref="NPCBleeding"/>, gắn vào xương trúng đạn): rỉ máu nhỏ giọt, giọt rơi chạm sàn để lại vệt máu
///   (NPC vừa chạy vừa chảy máu thì để lại vệt dọc đường).
/// - Chết: khi xác nằm yên, máu từ chỗ trúng đạn loang thành vũng trên sàn ngay dưới vết thương, lớn dần.
/// Tài nguyên (material) lấy từ Resources/NPCBulletFX; thiếu material nào thì phần đó bỏ qua.
/// </summary>
public static class NPCBlood
{
    private const int MaxSplats = 220;
    private const float SpatterRange = 2.5f;
    private static readonly Queue<GameObject> s_Splats = new();
    private static readonly RaycastHit[] s_Hits = new RaycastHit[16];
    private static Mesh[] s_QuadMeshes;   // 4 ô atlas (2x2) của texture vết máu
    private static Mesh s_FullQuad;
    private static Transform s_Root;
    private static GameObject s_SprayTemplate;
    private static GameObject s_DripTemplate;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        s_Splats.Clear();
        s_Root = null;
        s_SprayTemplate = null;
        s_DripTemplate = null;
    }

    /// <summary>Số vết máu (bắn tóe / giọt) đang có trong scene (test / debug).</summary>
    public static int SplatCount
    {
        get
        {
            int n = 0;
            foreach (GameObject g in s_Splats) if (g != null) n++;
            return n;
        }
    }

    /// <summary>
    /// Một viên đạn vừa trúng agent tại point (dir: hướng bay của đạn, bone: xương / collider trúng).
    /// speed: vận tốc đạn lúc trúng (m/s), quyết định độ mạnh của tia máu.
    /// </summary>
    public static void OnBulletHit(NPCAgentBase agent, Vector3 point, Vector3 dir, Transform bone, float speed = 600f)
    {
        if (agent == null) return;
        if (dir.sqrMagnitude < 1e-6f) dir = agent.transform.forward;
        dir.Normalize();
        if (bone == null) bone = agent.transform;
        float power = Mathf.Clamp01(speed / 700f);

        SpawnSpray(point, dir, power, agent.IsDead ? 0.5f : 1f);
        Spatter(agent, point, dir, power);
        NPCBleeding.For(agent).AddWound(bone, point, dir);
    }

    // ---------- Phun máu ----------

    private static void SpawnSpray(Vector3 point, Vector3 dir, float power, float amount)
    {
        GameObject template = SprayTemplate();
        if (template == null) return;
        GameObject go = Object.Instantiate(template, point, Quaternion.LookRotation(dir));
        go.SetActive(true);
        foreach (ParticleSystem ps in go.GetComponentsInChildren<ParticleSystem>())
        {
            ParticleSystem.EmissionModule em = ps.emission;
            if (em.burstCount > 0)
            {
                ParticleSystem.Burst burst = em.GetBurst(0);
                burst.count = new ParticleSystem.MinMaxCurve(burst.count.constantMin * amount, burst.count.constantMax * amount);
                em.SetBurst(0, burst);
            }
            ParticleSystem.MainModule main = ps.main;
            main.startSpeedMultiplier *= Mathf.Lerp(0.6f, 1.2f, power);
            ps.Play();
        }
        Object.Destroy(go, 3f);
    }

    /// <summary>Máu văng theo hướng đạn lên vật phía sau + vài giọt rơi xuống sàn quanh chỗ trúng.</summary>
    private static void Spatter(NPCAgentBase agent, Vector3 point, Vector3 dir, float power)
    {
        Material mat = NPCBulletFX.Instance != null ? NPCBulletFX.Instance.BloodSplatMaterial : null;
        if (mat == null) return;

        // Lỗ ra: tia máu bay theo đạn, bám lên tường / đồ vật phía sau.
        Vector3 spread = Vector3.Slerp(dir, Random.onUnitSphere, 0.08f).normalized;
        if (RaycastWorld(point + dir * 0.05f, spread, SpatterRange * Mathf.Lerp(0.6f, 1f, power), agent.transform, out RaycastHit wall))
        {
            float k = 1f - wall.distance / SpatterRange;               // càng gần càng to, càng đặc
            float size = Mathf.Lerp(0.18f, 0.55f, k) * Random.Range(0.85f, 1.15f);
            SpawnDecal(mat, wall.point, wall.normal, size, wall.collider, Random.Range(0, 4), 0.003f);
        }

        // Giọt rơi xuống sàn ngay quanh chỗ trúng, lệch theo hướng đạn.
        int drops = Random.Range(1, 4);
        for (int i = 0; i < drops; i++)
        {
            Vector3 flat = Vector3.ProjectOnPlane(dir, Vector3.up);
            Vector3 from = point + flat * Random.Range(0.1f, 0.9f) + Random.insideUnitSphere * 0.15f;
            if (RaycastWorld(from, Vector3.down, 2.5f, agent.transform, out RaycastHit floor) && floor.normal.y > 0.5f)
                SpawnDecal(mat, floor.point, floor.normal, Random.Range(0.05f, 0.14f), floor.collider, Random.Range(0, 4), 0.002f);
        }
    }

    // ---------- Decal ----------

    /// <summary>
    /// Đặt một vết máu phẳng (quad) lên bề mặt tại point, theo pháp tuyến normal. cell: ô atlas 0..3, -1 = cả texture.
    /// Vật không static (đồ đạc có thể bị đẩy) thì vết máu bám theo vật.
    /// </summary>
    public static GameObject SpawnDecal(Material mat, Vector3 point, Vector3 normal, float size, Collider surface, int cell, float offset,
        bool counted = true)
    {
        if (mat == null) return null;
        EnsureMeshes();
        if (s_Root == null) s_Root = new GameObject("NPCBloodDecals").transform;

        var go = new GameObject("BloodDecal");
        go.layer = 2; // Ignore Raycast: không chặn đạn / tầm nhìn
        Transform t = go.transform;
        t.SetPositionAndRotation(point + normal * offset,
            Quaternion.LookRotation(-normal) * Quaternion.AngleAxis(Random.value * 360f, Vector3.forward));
        t.localScale = Vector3.one * size;
        t.SetParent(surface != null && !surface.gameObject.isStatic && UniformScale(surface.transform) ? surface.transform : s_Root, true);

        go.AddComponent<MeshFilter>().sharedMesh = cell >= 0 && cell < 4 ? s_QuadMeshes[cell] : s_FullQuad;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

        if (counted)
        {
            s_Splats.Enqueue(go);
            while (s_Splats.Count > MaxSplats)
            {
                GameObject old = s_Splats.Dequeue();
                if (old != null) Object.Destroy(old);
            }
        }
        return go;
    }

    /// <summary>Transform có scale gần đều (gắn decal làm con không bị méo).</summary>
    public static bool UniformScale(Transform t)
    {
        Vector3 s = t.lossyScale;
        float min = Mathf.Min(Mathf.Abs(s.x), Mathf.Min(Mathf.Abs(s.y), Mathf.Abs(s.z)));
        float max = Mathf.Max(Mathf.Abs(s.x), Mathf.Max(Mathf.Abs(s.y), Mathf.Abs(s.z)));
        return min > 1e-4f && max / min < 1.05f;
    }

    /// <summary>Raycast tìm bề mặt (tường, sàn, đồ vật), bỏ qua người (NPC, người chơi) và chính ignore.</summary>
    public static bool RaycastWorld(Vector3 from, Vector3 dir, float dist, Transform ignore, out RaycastHit hit)
    {
        hit = default;
        int n = Physics.RaycastNonAlloc(from, dir, s_Hits, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        bool found = false;
        for (int i = 0; i < n; i++)
        {
            RaycastHit h = s_Hits[i];
            if (h.distance >= best || h.collider == null) continue;
            if (ignore != null && h.collider.transform.IsChildOf(ignore)) continue;
            if (h.collider.GetComponentInParent<NPCAgentBase>() != null) continue;
            if (SwatPlayerHealth.Of(h.collider.gameObject) != null) continue;
            if (h.rigidbody != null && !h.rigidbody.isKinematic && h.rigidbody.mass < 0.2f) continue; // vỏ đạn, mảnh nhỏ
            best = h.distance;
            hit = h;
            found = true;
        }
        return found;
    }

    private static void EnsureMeshes()
    {
        if (s_QuadMeshes != null && s_FullQuad != null) return;
        s_QuadMeshes = new Mesh[4];
        for (int i = 0; i < 4; i++)
        {
            float u = (i % 2) * 0.5f, v = (i / 2) * 0.5f;
            s_QuadMeshes[i] = BuildQuad(new Vector2(u, v), new Vector2(u + 0.5f, v + 0.5f));
        }
        s_FullQuad = BuildQuad(Vector2.zero, Vector2.one);
    }

    /// <summary>Quad 1x1 như Quad của Unity: mặt nhìn thấy hướng -Z.</summary>
    private static Mesh BuildQuad(Vector2 uvMin, Vector2 uvMax)
    {
        var m = new Mesh { name = "BloodQuad" };
        m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f) };
        m.uv = new[] { uvMin, new Vector2(uvMax.x, uvMin.y), new Vector2(uvMin.x, uvMax.y), uvMax };
        m.triangles = new[] { 0, 3, 1, 3, 0, 2 };
        m.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
        m.tangents = new[] { new Vector4(1, 0, 0, -1), new Vector4(1, 0, 0, -1), new Vector4(1, 0, 0, -1), new Vector4(1, 0, 0, -1) };
        m.RecalculateBounds();
        return m;
    }

    // ---------- Particle ----------

    private static GameObject SprayTemplate()
    {
        if (s_SprayTemplate != null) return s_SprayTemplate;
        NPCBulletFX fx = NPCBulletFX.Instance;
        if (fx == null || fx.BloodDropletMaterial == null) return null;

        s_SprayTemplate = new GameObject("BloodSprayTemplate");
        s_SprayTemplate.SetActive(false);
        Object.DontDestroyOnLoad(s_SprayTemplate);

        // Lỗ vào: giọt máu bắn ngược về phía người bắn (hình nón quanh -Z).
        ParticleSystem back = NewSystem(s_SprayTemplate.transform, "EntrySpray", fx.BloodDropletMaterial, Quaternion.Euler(0f, 180f, 0f));
        ConfigureDroplets(back, 8, 16, 25f, new Vector2(0.8f, 2.6f), new Vector2(0.008f, 0.022f));
        // Lỗ ra: chùm giọt mạnh hơn theo hướng đạn.
        ParticleSystem exit = NewSystem(s_SprayTemplate.transform, "ExitSpray", fx.BloodDropletMaterial, Quaternion.identity);
        ConfigureDroplets(exit, 14, 26, 18f, new Vector2(1.5f, 4.5f), new Vector2(0.008f, 0.03f));
        // Sương máu mờ, tan nhanh.
        if (fx.BloodMistMaterial != null)
        {
            ParticleSystem mist = NewSystem(s_SprayTemplate.transform, "Mist", fx.BloodMistMaterial, Quaternion.identity);
            ParticleSystem.MainModule main = mist.main;
            main.duration = 0.3f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.18f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.45f, 0.03f, 0.03f, 0.55f), new Color(0.3f, 0.01f, 0.01f, 0.35f));
            main.gravityModifier = 0.15f;
            main.maxParticles = 16;
            ParticleSystem.EmissionModule em = mist.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, new ParticleSystem.MinMaxCurve(5f, 9f)) });
            ParticleSystem.ShapeModule shape = mist.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 30f;
            shape.radius = 0.02f;
            ParticleSystem.SizeOverLifetimeModule sol = mist.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.6f));
            ParticleSystem.ColorOverLifetimeModule col = mist.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
        }
        return s_SprayTemplate;
    }

    private static ParticleSystem NewSystem(Transform parent, string name, Material mat, Quaternion localRot)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localRotation = localRot;
        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = ps.main;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        ParticleSystemRenderer r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return ps;
    }

    /// <summary>Giọt máu: bay theo hình nón, rơi theo trọng lực, chạm vật thì tắt (và để lại giọt máu nếu chạm sàn).</summary>
    private static void ConfigureDroplets(ParticleSystem ps, int min, int max, float angle, Vector2 speed, Vector2 size)
    {
        ParticleSystem.MainModule main = ps.main;
        main.duration = 0.2f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.2f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
        main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.42f, 0.02f, 0.02f), new Color(0.25f, 0.005f, 0.005f));
        main.gravityModifier = 1f;
        main.maxParticles = 64;
        ParticleSystem.EmissionModule em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, new ParticleSystem.MinMaxCurve(min, max)) });
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = angle;
        shape.radius = 0.015f;
        AddFloorCollision(ps);
    }

    /// <summary>Va chạm với thế giới: hạt chạm vật thì chết, NPCBloodDrip để lại giọt máu trên sàn.</summary>
    private static void AddFloorCollision(ParticleSystem ps)
    {
        ParticleSystem.CollisionModule c = ps.collision;
        c.enabled = true;
        c.type = ParticleSystemCollisionType.World;
        c.mode = ParticleSystemCollisionMode.Collision3D;
        c.quality = ParticleSystemCollisionQuality.Medium;
        c.collidesWith = Physics.DefaultRaycastLayers & ~(1 << 2);
        c.lifetimeLoss = 1f;
        c.dampen = 1f;
        c.bounce = 0f;
        c.sendCollisionMessages = true;
        c.maxCollisionShapes = 64;
        ps.gameObject.AddComponent<NPCBloodDrip>();
    }

    /// <summary>Mẫu vết thương rỉ máu (gắn vào xương trúng đạn): nhỏ giọt liên tục, giọt chạm sàn để lại vệt.</summary>
    internal static ParticleSystem NewDrip(Transform bone, Vector3 worldPos, Vector3 outward)
    {
        NPCBulletFX fx = NPCBulletFX.Instance;
        if (fx == null || fx.BloodDropletMaterial == null) return null;
        if (s_DripTemplate == null)
        {
            s_DripTemplate = new GameObject("BloodDripTemplate");
            s_DripTemplate.SetActive(false);
            Object.DontDestroyOnLoad(s_DripTemplate);
            ParticleSystem t = NewSystem(s_DripTemplate.transform, "Drip", fx.BloodDropletMaterial, Quaternion.identity);
            ParticleSystem.MainModule main = t.main;
            main.duration = 1f;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.5f, 2.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.15f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.008f, 0.016f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.38f, 0.015f, 0.015f), new Color(0.22f, 0.005f, 0.005f));
            main.gravityModifier = 1f;
            main.maxParticles = 40;
            ParticleSystem.EmissionModule em = t.emission;
            em.rateOverTime = 4f;
            ParticleSystem.ShapeModule shape = t.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.015f;
            AddFloorCollision(t);
        }
        GameObject go = Object.Instantiate(s_DripTemplate.transform.GetChild(0).gameObject, worldPos,
            Quaternion.LookRotation(outward.sqrMagnitude > 1e-6f ? outward : Vector3.up), bone);
        go.name = "BloodDrip";
        go.SetActive(true);
        ParticleSystem ps = go.GetComponent<ParticleSystem>();
        ps.Play();
        return ps;
    }
}

/// <summary>Hạt máu chạm sàn / vật: để lại giọt máu nhỏ ở đó (giới hạn số giọt mỗi nguồn).</summary>
public class NPCBloodDrip : MonoBehaviour
{
    private const int MaxDropsPerSource = 30;
    private ParticleSystem _ps;
    private readonly List<ParticleCollisionEvent> _events = new();
    private int _drops;

    private void Awake() => _ps = GetComponent<ParticleSystem>();

    private void OnParticleCollision(GameObject other)
    {
        if (_ps == null || _drops >= MaxDropsPerSource) return;
        Material mat = NPCBulletFX.Instance != null ? NPCBulletFX.Instance.BloodSplatMaterial : null;
        if (mat == null) return;
        if (other.GetComponentInParent<NPCAgentBase>() != null || SwatPlayerHealth.Of(other) != null) return;

        int n = _ps.GetCollisionEvents(other, _events);
        for (int i = 0; i < n && _drops < MaxDropsPerSource; i++)
        {
            // Một phần giọt thôi (nhiều giọt rơi chồng một chỗ).
            if (Random.value > 0.45f) continue;
            ParticleCollisionEvent e = _events[i];
            Collider col = e.colliderComponent as Collider;
            NPCBlood.SpawnDecal(mat, e.intersection, e.normal, Random.Range(0.025f, 0.07f), col, Random.Range(0, 4), 0.0015f + _drops * 0.00002f);
            _drops++;
        }
    }
}

/// <summary>
/// Các vết thương do đạn trên một NPC (tự gắn khi trúng đạn lần đầu). Còn sống: vết thương rỉ máu nhỏ giọt, chậm dần.
/// Chết: khi xác nằm yên (NPCRagdoll) hoặc quá vài giây, máu từ mỗi vết thương (tối đa 3 vết gần nhất) loang thành vũng
/// trên sàn ngay dưới vết thương, lớn dần trong ~30 s.
/// </summary>
[DisallowMultipleComponent]
public class NPCBleeding : MonoBehaviour
{
    private const int MaxWounds = 6;
    private const int MaxPools = 3;
    private const float PoolDelayMax = 4f;   // giây sau khi chết: chậm nhất thì bắt đầu loang

    private class Wound
    {
        public Transform Bone;
        public Vector3 LocalPos;
        public float Time;
        public ParticleSystem Drip;
        public bool Pooled;
    }

    private readonly List<Wound> _wounds = new();
    private NPCAgentBase _agent;
    private float _deathTime = -1f;
    private int _pools;

    public int WoundCount => _wounds.Count;
    public int PoolCount => _pools;

    public static NPCBleeding For(NPCAgentBase agent)
    {
        if (!agent.TryGetComponent(out NPCBleeding b)) b = agent.gameObject.AddComponent<NPCBleeding>();
        b._agent = agent;
        return b;
    }

    public void AddWound(Transform bone, Vector3 point, Vector3 dir)
    {
        if (bone == null) bone = transform;
        if (_wounds.Count >= MaxWounds)
        {
            Wound old = _wounds[0];
            if (old.Drip != null) Destroy(old.Drip.gameObject);
            _wounds.RemoveAt(0);
        }
        var w = new Wound { Bone = bone, LocalPos = bone.InverseTransformPoint(point), Time = Time.time };
        // Xác: không nhỏ giọt nữa, chỉ góp vào vũng máu.
        if (_agent == null || !_agent.IsDead) w.Drip = NPCBlood.NewDrip(bone, point, -dir);
        _wounds.Add(w);
    }

    private void Update()
    {
        if (_agent == null) _agent = GetComponent<NPCAgentBase>();
        if (_agent == null) return;

        float now = Time.time;
        bool dead = _agent.IsDead;
        if (dead && _deathTime < 0f) _deathTime = now;

        foreach (Wound w in _wounds)
        {
            if (w.Drip == null) continue;
            ParticleSystem.EmissionModule em = w.Drip.emission;
            float age = now - w.Time;
            // Máu rỉ mạnh lúc đầu rồi chậm dần; chết thì tắt hẳn sau khi vũng máu bắt đầu loang.
            em.rateOverTime = dead && w.Pooled ? 0f : Mathf.Lerp(6f, 1.2f, Mathf.Clamp01(age / 25f));
        }

        if (!dead || _pools >= MaxPools) return;
        bool settled = TryGetComponent(out NPCRagdoll rag) ? rag.IsSettled : now - _deathTime > 2f;
        if (!settled && now - _deathTime < PoolDelayMax) return;

        // Vết thương gần nhất loang trước (và to nhất), các vết sau trễ hơn một chút.
        for (int i = _wounds.Count - 1; i >= 0 && _pools < MaxPools; i--)
        {
            Wound w = _wounds[i];
            if (w.Pooled || w.Bone == null) continue;
            w.Pooled = true;
            Vector3 p = w.Bone.TransformPoint(w.LocalPos);
            if (!NPCBlood.RaycastWorld(p + Vector3.up * 0.3f, Vector3.down, 2f, transform, out RaycastHit floor) || floor.normal.y < 0.6f)
                continue;
            float size = _pools == 0 ? Random.Range(0.8f, 1.15f) : Random.Range(0.4f, 0.65f);
            NPCBloodPool.Spawn(floor.point, floor.normal, floor.collider, size, _pools * 3f, _pools);
            _pools++;
        }
    }

    private void OnDestroy()
    {
        foreach (Wound w in _wounds)
            if (w.Drip != null) Destroy(w.Drip.gameObject);
    }
}

/// <summary>Vũng máu dưới xác: bắt đầu nhỏ ở chỗ máu chảy xuống rồi loang rộng dần (chậm lại khi gần đủ cỡ).</summary>
public class NPCBloodPool : MonoBehaviour
{
    private float _target;
    private float _start;
    private float _duration;
    private float _delay;
    private Renderer _renderer;

    public float CurrentSize => transform.lossyScale.x;
    public float TargetSize => _target;

    public static NPCBloodPool Spawn(Vector3 point, Vector3 normal, Collider floor, float size, float delay, int index)
    {
        Material mat = NPCBulletFX.Instance != null ? NPCBulletFX.Instance.BloodPoolMaterial : null;
        if (mat == null) return null;
        // Vũng sau nằm trên vũng trước một chút (không z-fight).
        GameObject go = NPCBlood.SpawnDecal(mat, point, normal, 0.05f, floor, -1, 0.004f + index * 0.0006f, false);
        if (go == null) return null;
        go.name = "BloodPool";
        NPCBloodPool pool = go.AddComponent<NPCBloodPool>();
        pool._target = size;
        pool._start = Time.time;
        pool._duration = Random.Range(25f, 35f);
        pool._delay = delay;
        pool._renderer = go.GetComponent<Renderer>();
        pool._renderer.enabled = delay <= 0f;
        return pool;
    }

    private void Update()
    {
        float t = Time.time - _start - _delay;
        if (t < 0f) return;
        if (!_renderer.enabled) _renderer.enabled = true;
        float k = Mathf.Clamp01(t / _duration);
        float eased = 1f - Mathf.Pow(1f - k, 2.5f); // loang nhanh lúc đầu, chậm dần
        float s = Mathf.Lerp(0.05f, _target, eased);
        // Gắn trên vật có scale (đều): đổi kích thước thế giới sang local.
        float parentScale = transform.parent != null ? Mathf.Max(1e-4f, Mathf.Abs(transform.parent.lossyScale.x)) : 1f;
        transform.localScale = Vector3.one * (s / parentScale);
        if (k >= 1f) enabled = false;
    }
}
