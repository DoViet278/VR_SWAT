using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: xác Enemy / Hostage / Teammate phải nằm hẳn xuống đất. Clip chết bake Root Y vào pose (runtime tắt
/// applyRootMotion), anim chết chỉ quỵ xuống rồi NPCRagdoll đổ nằm. Đo độ cao Hips / Head so với sàn khi xác đã nằm yên.
/// Chạy: Tools/VR SWAT/Tests/Phase 4 - Death Pose, hoặc NPCPlayModeTests.Run("Phase4.DeathPose").
/// </summary>
[InitializeOnLoad]
public static class DeathPosePlayModeTests
{
    private const float MaxHipsHeight = 0.4f;  // đứng ~1.0 m, nằm ~0.1-0.25 m
    private const float MaxHeadHeight = 0.5f;

    static DeathPosePlayModeTests()
    {
        T.Register("Phase4.DeathPose", DeathPoseTest, 60f, true);
        T.Register("Phase4.RagdollPush", RagdollPushTest, 60f, true);
    }

    // Đạn / nổ gây chết phải đẩy xác (xung lực theo hướng đạn / tâm nổ) cho cả 3 loại NPC.


    private static IEnumerator<float> RagdollPushTest()
    {
        NPC enemy = T.EnsureSuspect();
        Hostage hostage = T.EnsureHostage();
        Teammate mate = T.ShowTeammates().FirstOrDefault();
        if (!T.Check(enemy != null && hostage != null && mate != null, "scene có nghi phạm + con tin + đồng đội")) yield break;
        T.MovePlayerAway(enemy.transform.position);

        // (nhãn, đối tượng, sát thương, hướng đẩy mong đợi)
        var cases = new List<(string label, GameObject go, DamageInfo dmg, Vector3 dir)>();
        Vector3 e = enemy.transform.position, h = hostage.transform.position, m = mate.transform.position;
        cases.Add(("Enemy (đạn)", enemy.gameObject, DamageInfo.Bullet(1000f, e - enemy.transform.forward * 5f).WithZone(HitZone.Torso), enemy.transform.forward));
        cases.Add(("Hostage (đạn)", hostage.gameObject, DamageInfo.Bullet(1000f, h + hostage.transform.forward * 5f).WithZone(HitZone.Torso), -hostage.transform.forward)); // con tin chỉ có anim chết trước / sau
        cases.Add(("Teammate (nổ)", mate.gameObject, DamageInfo.Explosion(1000f, m - mate.transform.right * 1.5f), mate.transform.right));

        var start = new Dictionary<GameObject, Vector3>();
        foreach (var c in cases)
        {
            Animator a = c.go.GetComponentInChildren<Animator>();
            start[c.go] = a.GetBoneTransform(HumanBodyBones.Hips).position;
            Damage.Apply(c.go, c.dmg);
            T.Check(IsDead(c.go), $"{c.label}: chết");
        }
        yield return 10f;
        foreach (var c in cases)
        {
            NPCRagdoll r = c.go.GetComponent<NPCRagdoll>();
            if (!T.Check(r != null && r.IsRagdoll, $"{c.label}: ragdoll đã dựng")) continue;
            T.Check(r.AppliedPush > 0.5f, $"{c.label}: nhận xung lực {r.AppliedPush:0.0} m/s");
            Vector3 d = c.go.GetComponentInChildren<Animator>().GetBoneTransform(HumanBodyBones.Hips).position - start[c.go];
            d.y = 0f;
            float along = Vector3.Dot(d, c.dir);
            T.Log($"   (thông tin) {c.label}: dịch {d.x:0.00},{d.z:0.00}; hướng đẩy {c.dir.x:0.00},{c.dir.z:0.00}; hips y {c.go.GetComponentInChildren<Animator>().GetBoneTransform(HumanBodyBones.Hips).position.y:0.00}");
            if (c.label.StartsWith("Hostage")) continue; // anim HostageDeath tự dời hông ~0.6 m theo trục trước, che phần lực đẩy
            T.Check(along > 0.1f, $"{c.label}: xác trôi theo hướng đẩy {along:0.00} m (> 0.1)");
        }
    }

    [MenuItem("Tools/VR SWAT/Tests/Phase 4 - Death Pose")]
    private static void RunDeathPose() => T.Run("Phase4.DeathPose");

    private static IEnumerator<float> DeathPoseTest()
    {
        NPC enemy = T.EnsureSuspect();
        Hostage hostage = T.EnsureHostage();
        List<Teammate> mates = T.ShowTeammates();
        Teammate mate = mates.FirstOrDefault();
        if (!T.Check(enemy != null && hostage != null && mate != null, "scene có nghi phạm + con tin + đồng đội")) yield break;
        T.MovePlayerAway(enemy.transform.position);

        var victims = new List<(string label, GameObject go, Vector3 from)>
        {
            ("Enemy (trúng trước)", enemy.gameObject, enemy.transform.position + enemy.transform.forward * 5f),
            ("Hostage (trúng sau)", hostage.gameObject, hostage.transform.position - hostage.transform.forward * 5f),
            ("Teammate (trúng trái)", mate.gameObject, mate.transform.position - mate.transform.right * 5f),
        };
        var standHips = new Dictionary<GameObject, float>();
        foreach (var v in victims)
        {
            float h = HeightAboveGround(v.go, HumanBodyBones.Hips);
            standHips[v.go] = h;
            T.Log($"   (thông tin) {v.label}: Hips lúc sống cao {h:0.00} m");
            Damage.Apply(v.go, DamageInfo.Bullet(1000f, v.from).WithZone(HitZone.Torso));
            T.Check(IsDead(v.go), $"{v.label}: chết");
        }

        yield return 1.2f;
        foreach (var v in victims)
            T.Check(v.go.TryGetComponent(out NPCRagdoll r) && r.State == NPCRagdoll.Phase.Animating,
                $"{v.label}: 1.2 s sau khi chết vẫn đang chạy anim chết (chưa ragdoll)");

        yield return 8f; // anim chết (<= 3.5 s) rồi ragdoll đổ + nằm yên
        foreach (var v in victims)
        {
            NPCRagdoll r = v.go != null ? v.go.GetComponent<NPCRagdoll>() : null;
            T.Check(r != null && r.IsFrozen, $"{v.label}: ragdoll đã nằm yên và đóng băng ({(r != null ? r.State.ToString() : "-")})");
            T.Check(r == null || r.GetComponentsInChildren<Collider>().All(c => !c.enabled), $"{v.label}: xác không còn collider chặn đường");
        }

        foreach (var v in victims)
        {
            if (!T.Check(v.go != null, $"{v.label}: xác còn đó")) continue;
            Animator a = v.go.GetComponentInChildren<Animator>();
            string state = a != null ? ClipName(a) : "-";
            float hips = HeightAboveGround(v.go, HumanBodyBones.Hips);
            float head = HeightAboveGround(v.go, HumanBodyBones.Head);
            if (a != null && a.isHuman)
            {
                Transform hb = a.GetBoneTransform(HumanBodyBones.Hips), nb = a.GetBoneTransform(HumanBodyBones.Head);
                float tilt = Vector3.Angle(nb.position - hb.position, Vector3.up);
                string near = string.Join(", ", Physics.OverlapSphere(nb.position, 0.35f, ~0, QueryTriggerInteraction.Ignore)
                    .Where(c => !c.transform.IsChildOf(v.go.transform)).Select(c => c.name).Distinct().Take(5));
                T.Log($"   (thông tin) {v.label}: thân nghiêng {tilt:0}° so với phương đứng, vật gần đầu: [{near}]");
                Snapshot(v.go, hb.position, v.label.Split(' ')[0]);
            }
            T.Check(hips < MaxHipsHeight, $"{v.label}: Hips nằm sát đất {hips:0.00} m (< {MaxHipsHeight}, lúc sống {standHips[v.go]:0.00}) [{state}]");
            T.Check(head < MaxHeadHeight, $"{v.label}: Head nằm sát đất {head:0.00} m (< {MaxHeadHeight})");
            T.Check(hips > -0.15f && head > -0.25f, $"{v.label}: không lún xuống sàn (Hips {hips:0.00}, Head {head:0.00})");
        }
    }

    /// <summary>Chụp xác (2 góc: ngang + chéo trên) ra Library/DeathPose_&lt;tên&gt;_&lt;góc&gt;.png để xem bằng mắt.</summary>
    private static void Snapshot(GameObject npc, Vector3 focus, string tag)
    {
        var go = new GameObject("DeathPose Snapshot Camera");
        Camera cam = go.AddComponent<Camera>();
        cam.fieldOfView = 50f;
        cam.nearClipPlane = 0.05f;
        var rt = new RenderTexture(640, 480, 24);
        cam.targetTexture = rt;
        Vector3 side = npc.transform.right, fwd = npc.transform.forward;
        var views = new[] { ("ngang", focus + side * 2.2f + Vector3.up * 0.5f), ("tren", focus - fwd * 0.5f + Vector3.up * 2.6f) };
        foreach (var (name, pos) in views)
        {
            cam.transform.position = pos;
            cam.transform.LookAt(focus);
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            string path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath) ?? "", "Library", $"DeathPose_{tag}_{name}.png");
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.Destroy(tex);
        }
        cam.targetTexture = null;
        Object.Destroy(rt);
        Object.Destroy(go);
    }

    private static bool IsDead(GameObject go) =>
        go.TryGetComponent(out NPC n) ? n.IsDead : go.TryGetComponent(out Hostage h) && h.IsDead;

    private static string ClipName(Animator a)
    {
        AnimatorClipInfo[] c = a.GetCurrentAnimatorClipInfo(0);
        return c.Length > 0 ? c[0].clip.name : "-";
    }

    /// <summary>Độ cao xương so với sàn (raycast xuống, bỏ qua collider của chính NPC; không trúng thì so với chân transform).</summary>
    private static float HeightAboveGround(GameObject npc, HumanBodyBones bone)
    {
        Animator a = npc.GetComponentInChildren<Animator>();
        Transform t = a != null && a.isHuman ? a.GetBoneTransform(bone) : null;
        if (t == null) return float.NaN;
        Vector3 p = t.position;
        float ground = npc.transform.position.y;
        RaycastHit[] hits = Physics.RaycastAll(p + Vector3.up * 0.5f, Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore);
        foreach (RaycastHit h in hits.OrderBy(h => h.distance))
        {
            if (h.collider.transform.IsChildOf(npc.transform)) continue;
            if (h.collider.attachedRigidbody != null && !h.collider.attachedRigidbody.isKinematic) continue; // súng rơi...
            ground = h.point.y;
            break;
        }
        return p.y - ground;
    }
}
