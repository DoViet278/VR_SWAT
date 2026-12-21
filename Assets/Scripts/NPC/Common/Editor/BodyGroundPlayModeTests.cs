using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using K = SurrenderKneelPlayModeTests;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode NPC.BodyGround: Enemy / Hostage ở từng tầng của scene: đứng, đi, chạy, xoay, khom / sợ, quỳ đầu hàng, lết gối,
/// bị còng, trúng đòn lúc quỳ: điểm thấp nhất của lưới da (<see cref="BodyGroundProbe"/>) phải chạm sàn thật, không lún, không lơ lửng.
/// </summary>
[InitializeOnLoad]
public static class BodyGroundPlayModeTests
{
    private const string TeammatePrefabPath = "Assets/Prefabs/NPC/Teammate.prefab";
    private const float MaxSink = 0.015f;  // lún sâu nhất cho phép (m)
    private const float MaxFloat = 0.02f;  // pha thấp nhất (chân chạm đất) hở sàn tối đa (m)

    static BodyGroundPlayModeTests() => T.Register("NPC.BodyGround", Test, 400f, true);

    [MenuItem("Tools/VR SWAT/Tests/NPC - Body On Ground (Enemy, Hostage)")]
    private static void Run() => T.Run("NPC.BodyGround");

    private static IEnumerator<float> Test()
    {
        K.HideSceneNpcs();
        var lanes = new List<(string floor, Vector3 a, Vector3 b)>();
        foreach (var (name, low, high) in new[] { ("tầng trệt", -0.3f, 1f), ("tầng 2", 3f, 4f) })
            if (TryFindLane(low, high, 3.5f, out Vector3 a, out Vector3 b)) lanes.Add((name, a, b));
            else T.Log($"   (bỏ qua {name}: không có đường thẳng 3.5 m)");
        if (!T.Check(lanes.Count > 0, "có chỗ đo")) yield break;

        foreach (var (floor, a, b) in lanes)
            foreach (string path in new[] { T.EnemyPrefabPath, T.HostagePrefabPath, TeammatePrefabPath })
            {
                GameObject go = K.Spawn(path, a);
                NPCAgentBase who = go.GetComponent<NPCAgentBase>();
                string label = $"{(who is Hostage ? "Hostage" : go.TryGetComponent(out Teammate _) ? "Teammate" : "Enemy")} {floor}";
                T.MovePlayerAway(a, 40f);
                yield return 0.5f;
                if (go.TryGetComponent(out BehaviorGraphAgent graph)) { graph.End(); graph.enabled = false; }
                if (go.TryGetComponent(out NPCIdleVariety idle)) idle.enabled = false;
                foreach (NPCWeaponHolder w in go.GetComponentsInChildren<NPCWeaponHolder>()) w.StopAiming();
                if (go.TryGetComponent(out NPCMorale morale)) morale.enabled = false;
                Animator anim = go.GetComponentInChildren<Animator>();
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                NavMeshAgent agent = go.GetComponent<NavMeshAgent>();
                var probe = new BodyGroundProbe(who);
                yield return 1f;
                BodyGroundProbe.TryFloor(who.transform.position, who.transform.position.y, out float y);
                NavMesh.SamplePosition(who.transform.position, out NavMeshHit nav, 0.5f, NavMesh.AllAreas);
                T.Log($"   ({label}: sàn {y:0.000}, NavMesh {nav.position.y:0.000}, gốc {who.transform.position.y:0.000})");
                T.Log($"   ({label}: {probe.FootShape()})");

                // Đứng.
                for (float t = 0f; t < 1.5f; t += 0.1f) { yield return 0.1f; probe.Sample(); }
                Judge(probe, $"{label} đứng");
                foreach (float w in Compare(who, $"{label}_dung")) yield return w;

                // Đi chậm / đi / chạy dọc đường thẳng.
                bool atA = true;
                foreach (var (how, blend) in new[] { ("đi chậm", 0.5f), ("đi bộ", 1f), ("chạy", 2f) })
                {
                    Vector3 to = atA ? b : a;
                    atA = !atA;
                    NPCActionUtils.SetupLocomotion(go, null);
                    NPCActionUtils.MoveTo(agent, to, NPCActionUtils.SpeedFor(go, blend), 0.05f);
                    float end = Time.time + 12f;
                    yield return 0.2f;
                    while (Time.time < end && !NPCActionUtils.HasArrived(agent)) { yield return 0.04f; probe.Sample(); }
                    Judge(probe, $"{label} {how}", how == "chạy");
                }
                NPCActionUtils.Stop(agent);
                yield return 0.6f;

                // Xoay tại chỗ.
                var look = new GameObject("look").transform;
                foreach (float yaw in new[] { 90f, 180f })
                {
                    look.position = who.transform.position + Quaternion.Euler(0f, yaw, 0f) * who.transform.forward * 4f;
                    NPCActionUtils.SetupLocomotion(go, look);
                    for (float t = 0f; t < 2f; t += 0.06f) { yield return 0.06f; probe.Sample(); }
                }
                Judge(probe, $"{label} xoay");
                NPCActionUtils.SetupLocomotion(go, null);
                Object.Destroy(look.gameObject);

                if (who is NPC npc)
                {
                    npc.CrouchInPlace();
                    yield return 0.8f;
                    for (float t = 0f; t < 1f; t += 0.1f) { yield return 0.1f; npc.CrouchInPlace(); probe.Sample(); }
                    Judge(probe, $"{label} khom");
                    foreach (float w in Compare(who, $"{label}_khom")) { npc.CrouchInPlace(); yield return w; }
                    npc.StandUp();
                    yield return 0.8f;
                }
                else if (who is Hostage h)
                {
                    h.SetScared(true, false);
                    yield return 0.8f;
                    for (float t = 0f; t < 1.5f; t += 0.1f) { yield return 0.1f; probe.Sample(); }
                    Judge(probe, $"{label} sợ ôm đầu");
                    foreach (float w in Compare(who, $"{label}_so")) yield return w;
                    h.SetScared(false);
                    yield return 0.8f;
                    h.CallForHelp();
                    for (float t = 0f; t < 3f; t += 0.08f) { yield return 0.08f; probe.Sample(); }
                    Judge(probe, $"{label} quỳ kêu cứu");
                    foreach (float w in Compare(who, $"{label}_keucuu")) yield return w;
                    h.StopCallForHelp();
                    yield return 0.8f;
                }

                if (go.TryGetComponent(out Teammate _)) { Object.Destroy(go); yield return 0.2f; continue; }

                // Đầu hàng: quỳ xuống rồi quỳ yên.
                T.Check(who.Surrender(), $"{label}: đầu hàng");
                for (float t = 0f; t < 10f && !(anim.GetCurrentAnimatorStateInfo(0).IsName("Comply") && !anim.IsInTransition(0)); t += 0.06f) { yield return 0.06f; probe.Sample(); }
                Judge(probe, $"{label} đang quỳ xuống");
                for (float t = 0f; t < 2f; t += 0.1f) { yield return 0.1f; probe.Sample(); }
                T.Log($"   ({label} quỳ: {probe.KneeShape()})");
                Judge(probe, $"{label} quỳ giơ tay");
                foreach (float w in Compare(who, $"{label}_quy")) yield return w;
                foreach (float w in Moves(anim, probe, "ComplyMove", $"{label} lết giơ tay")) yield return w;
                foreach (string hit in new[] { "ComplyHitFront", "ComplyHitBack", "ComplyHitLeft", "ComplyHitRight", "ComplyFlinch" })
                    foreach (float w in Once(anim, probe, hit, "Comply", $"{label} {hit}")) yield return w;

                T.Check(who.GetComponent<CuffableBase>().CuffNow(), $"{label}: còng");
                for (float t = 0f; t < 6f && !(who.IsRestrained && !who.GetComponent<CuffableBase>().IsCuffSettling); t += 0.2f) yield return 0.2f;
                yield return 1f;
                for (float t = 0f; t < 2f; t += 0.1f) { yield return 0.1f; probe.Sample(); }
                Judge(probe, $"{label} quỳ bị còng");
                foreach (float w in Compare(who, $"{label}_cong")) yield return w;
                foreach (float w in Moves(anim, probe, "CuffedMove", $"{label} lết bị còng")) yield return w;
                foreach (string hit in new[] { "CuffedHitFront", "CuffedHitBack", "CuffedHitLeft", "CuffedHitRight", "CuffedFlinch" })
                    foreach (float w in Once(anim, probe, hit, "Cuffed", $"{label} {hit}")) yield return w;
                Object.Destroy(go);
                yield return 0.2f;
            }
    }

    /// <summary>Phát dáng lết 4 hướng tại chỗ (chỉ xét độ cao của dáng).</summary>
    private static IEnumerable<float> Moves(Animator anim, BodyGroundProbe probe, string state, string label)
    {
        if (!anim.HasState(0, Animator.StringToHash(state))) yield break;
        string back = state == "ComplyMove" ? "Comply" : "Cuffed";
        foreach (var (name, x, y) in new[] { ("tới", 0f, 1f), ("lùi", 0f, -1f), ("trái", -1f, 0f), ("phải", 1f, 0f) })
        {
            anim.SetBool("KneelMoving", true);
            anim.SetFloat("KneelX", x);
            anim.SetFloat("KneelY", y);
            anim.CrossFadeInFixedTime(state, 0.2f, 0);
            yield return 0.4f;
            for (float t = 0f; t < 1.6f; t += 0.06f) { yield return 0.06f; probe.Sample(); }
            Judge(probe, $"{label} {name}");
        }
        anim.SetBool("KneelMoving", false);
        anim.CrossFadeInFixedTime(back, 0.2f, 0);
        yield return 0.6f;
    }

    private static IEnumerable<float> Once(Animator anim, BodyGroundProbe probe, string state, string back, string label)
    {
        int hash = Animator.StringToHash(state);
        if (!anim.HasState(0, hash)) yield break;
        anim.CrossFadeInFixedTime(hash, 0.1f, 0);
        yield return 0.15f;
        for (float t = 0f; t < 3f && (anim.GetCurrentAnimatorStateInfo(0).shortNameHash == hash || anim.IsInTransition(0)); t += 0.06f) { yield return 0.06f; probe.Sample(); }
        Judge(probe, label);
        if (!anim.GetCurrentAnimatorStateInfo(0).IsName(back)) anim.CrossFadeInFixedTime(back, 0.1f, 0);
        yield return 0.4f;
    }

    // ---------- Ảnh so sánh: trái = tắt NPCGrounding, phải = bật ----------

    private const int ShotWidth = 420, ShotHeight = 420;

    private static IEnumerable<float> Compare(NPCAgentBase who, string tag)
    {
        NPCGrounding grounding = who.GetComponent<NPCGrounding>();
        var sheet = new Texture2D(ShotWidth * 2, ShotHeight, TextureFormat.RGB24, false);
        NavMeshAgent agent = who.GetComponent<NavMeshAgent>();
        for (int k = 0; k < 2; k++)
        {
            grounding.enabled = k == 1;
            if (k == 0) who.transform.position = new Vector3(who.transform.position.x, agent.nextPosition.y, who.transform.position.z); // như trước khi có NPCGrounding
            yield return k == 0 ? 0.15f : 0.8f;
            Shoot(who.transform, sheet, k * ShotWidth);
        }
        sheet.Apply();
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath) ?? "", "Library", $"BodyGround_{tag}.png"), sheet.EncodeToPNG());
        Object.Destroy(sheet);
    }

    private static void Shoot(Transform who, Texture2D sheet, int x)
    {
        var go = new GameObject("BodyGround Camera");
        Camera cam = go.AddComponent<Camera>();
        Light light = go.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.2f;
        cam.fieldOfView = 32f;
        cam.nearClipPlane = 0.05f;
        Vector3 focus = who.position + Vector3.up * 0.45f, best = who.right;
        foreach (Vector3 side in new[] { who.right, -who.right, (who.right + who.forward).normalized, (who.forward - who.right).normalized })
            if (!Physics.Linecast(focus, focus + side * 2.4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) { best = side; break; }
        cam.transform.position = focus + best * 2.3f + Vector3.up * 0.1f;
        cam.transform.LookAt(focus);
        var rt = new RenderTexture(ShotWidth, ShotHeight, 24);
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        sheet.ReadPixels(new Rect(0, 0, ShotWidth, ShotHeight), x, 0);
        RenderTexture.active = null;
        cam.targetTexture = null;
        Object.Destroy(rt);
        Object.Destroy(go);
    }

    private static void Judge(BodyGroundProbe probe, string label, bool flight = false)
    {
        if (!T.Check(probe.Count > 0, $"{label}: đo được")) return;
        // Lún: xét 5 % frame thấp nhất (bỏ một frame chuyển dáng lẻ). Lơ lửng: frame giữa không được hở sàn (chạy có pha bay thì xét frame thấp).
        float sink = -probe.Percentile(0.05f), air = probe.Percentile(flight ? 0.1f : 0.5f);
        T.Log($"   [{label}] {probe.Report()}");
        T.Check(sink <= MaxSink && air <= MaxFloat, $"{label}: chạm sàn (lún {Mathf.Max(0f, sink) * 100f:0.0} cm, hở {Mathf.Max(0f, air) * 100f:0.0} cm)");
        probe.Reset();
    }

    private static bool TryFindLane(float low, float high, float length, out Vector3 from, out Vector3 to)
    {
        NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
        var random = new System.Random(5);
        for (int i = 0; i < 3000 && tri.indices.Length > 0; i++)
        {
            int t = random.Next(tri.indices.Length / 3) * 3;
            Vector3 p = (tri.vertices[tri.indices[t]] + tri.vertices[tri.indices[t + 1]] + tri.vertices[tri.indices[t + 2]]) / 3f;
            p += new Vector3((float)random.NextDouble() * 2f - 1f, 0f, (float)random.NextDouble() * 2f - 1f);
            if (!NavMesh.SamplePosition(p, out NavMeshHit s, 0.3f, NavMesh.AllAreas) || s.position.y < low || s.position.y > high) continue;
            if (!BodyGroundProbe.TryFloor(s.position, s.position.y, out float fy) || Mathf.Abs(s.position.y - fy) > 0.12f || fy < low || fy > high) continue;
            Vector3 dir = Quaternion.Euler(0f, random.Next(24) * 15f, 0f) * Vector3.forward;
            if (!NavMesh.SamplePosition(s.position + dir * length, out NavMeshHit e, 0.3f, NavMesh.AllAreas)) continue;
            if (Mathf.Abs(e.position.y - s.position.y) > 0.2f || NavMesh.Raycast(s.position, e.position, out _, NavMesh.AllAreas) || Blocked(s.position, e.position)) continue;
            from = s.position;
            to = e.position;
            return true;
        }
        from = to = default;
        return false;
    }

    private static bool Blocked(Vector3 from, Vector3 to)
    {
        for (float d = 0f; d <= Vector3.Distance(from, to); d += 0.3f)
        {
            Vector3 p = Vector3.MoveTowards(from, to, d);
            if (Physics.OverlapCapsule(p + Vector3.up * 0.6f, p + Vector3.up * 1.4f, 0.5f, ~0, QueryTriggerInteraction.Ignore)
                .Any(c => c.GetComponentInParent<NPCAgentBase>() == null && c.GetComponentInParent<CharacterController>() == null)) return true;
        }
        return false;
    }
}
