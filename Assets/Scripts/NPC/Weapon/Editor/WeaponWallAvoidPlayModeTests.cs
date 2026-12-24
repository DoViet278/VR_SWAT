using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode Weapon.WallAvoid: NPC đứng sát tường giơ súng ngắm (NPCWeaponWallAvoid):
/// - Mặt vào tường / chéo: nòng không xuyên tường (vai -> đầu nòng thông), súng được hạ / kéo lại, tay trái vẫn ôm súng,
///   không bắn được khi súng đang hạ.
/// - Lưng vào tường: súng giữ nguyên (không hạ), bắn được.
/// Weapon.CulledAim: vướng tường rồi đi ra chỗ trống lúc không camera nào nhìn thấy (sau lưng người chơi) thì vẫn bắn lại được.
/// </summary>
[InitializeOnLoad]
public static class WeaponWallAvoidPlayModeTests
{
    private const string EnemyPrefab = "Assets/Prefabs/NPC/Enemy.prefab";
    private const float GunRadius = 0.035f;

    static WeaponWallAvoidPlayModeTests()
    {
        T.Register("Weapon.WallAvoid", WallAvoid, 90f, true);
        T.Register("Weapon.CulledAim", CulledAim, 60f, true);
    }

    [MenuItem("Tools/VR SWAT/Tests/Weapon - Culled Aim")]
    private static void RunCulledAim() => T.Run("Weapon.CulledAim");

    private static IEnumerator<float> CulledAim()
    {
        List<Teammate> mates = T.ShowTeammates();
        Vector3 anchor = mates.Count > 0 ? mates[0].transform.position : Camera.main.transform.position;
        foreach (Teammate m in mates) m.gameObject.SetActive(false);
        T.MovePlayerAway(anchor, 40f);
        if (!T.Check(FindWallSpot(anchor, out Vector3 spot, out Vector3 normal, out _), "tìm được chỗ đứng sát tường")) yield break;

        GameObject go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(EnemyPrefab), spot, Quaternion.identity);
        go.name = "NPCTest_Enemy";
        NPC e = go.GetComponent<NPC>();
        yield return 1.2f;
        if (e.TryGetComponent(out Unity.Behavior.BehaviorGraphAgent g)) g.enabled = false;
        if (NPCMorale.Of(e) != null) NPCMorale.Of(e).enabled = false;
        if (e.TryGetComponent(out NavMeshAgent agent) && agent.enabled) { agent.Warp(spot); agent.isStopped = true; agent.updateRotation = false; }
        NPCWeaponHolder holder = e.GetComponentInChildren<NPCWeaponHolder>();
        NPCWeaponWallAvoid avoid = e.GetComponentInChildren<NPCWeaponWallAvoid>();
        Animator[] anims = e.GetComponentsInChildren<Animator>();
        AnimatorCullingMode culling = anims[0].cullingMode;

        // 1. Có người nhìn thấy, mặt vào tường: súng hạ, không bắn được.
        foreach (Animator a in anims) a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        e.transform.rotation = Quaternion.LookRotation(-normal);
        for (float t = 0f; t < 1.5f; t += 0.05f) { holder.KeepAiming(); yield return 0.05f; }
        T.Check(avoid.BlocksFire, $"mặt vào tường: súng hạ ({avoid.LowerAngle:0}°)");

        // 2. Không camera nào thấy nữa, quay lưng vào tường: phía trước trống.
        foreach (Animator a in anims) a.cullingMode = culling;
        foreach (SkinnedMeshRenderer r in e.GetComponentsInChildren<SkinnedMeshRenderer>()) r.enabled = false;
        yield return 0.2f;
        e.transform.rotation = Quaternion.LookRotation(normal);
        float freeAt = -1f;
        for (float t = 0f; t < 3f && freeAt < 0f; t += 0.05f)
        {
            holder.KeepAiming();
            yield return 0.05f;
            if (!avoid.BlocksFire) freeAt = t;
        }
        T.Check(freeAt >= 0f, $"không ai nhìn thấy, quay ra chỗ trống: bắn lại được (sau {freeAt:0.0} s, hạ {avoid.LowerAngle:0}°)");
        // 3. Một lượt giơ / hạ súng sạch (ở trên test tự đổi cullingMode).
        holder.StopAiming();
        yield return 1f;
        foreach (Animator a in anims) a.cullingMode = culling;
        holder.KeepAiming();
        yield return 0.3f;
        AnimatorCullingMode whileAiming = anims[0].cullingMode;
        holder.StopAiming();
        yield return 1f;
        T.Check(whileAiming == AnimatorCullingMode.AlwaysAnimate && anims[0].cullingMode != AnimatorCullingMode.AlwaysAnimate,
            $"giơ súng thì anim chạy dù khuất camera, hạ súng thì trả lại ({whileAiming} -> {anims[0].cullingMode})");
        Object.Destroy(go);
    }

    [MenuItem("Tools/VR SWAT/Tests/Weapon - Wall Avoid")]
    private static void Run() => T.Run("Weapon.WallAvoid");

    private static IEnumerator<float> WallAvoid()
    {
        List<Teammate> mates = T.ShowTeammates();
        Vector3 anchor = mates.Count > 0 ? mates[0].transform.position : Camera.main.transform.position;
        foreach (Teammate m in mates) m.gameObject.SetActive(false);
        T.MovePlayerAway(anchor, 40f);
        if (!T.Check(FindWallSpot(anchor, out Vector3 spot, out Vector3 normal, out Collider wall), "tìm được chỗ đứng sát tường")) yield break;
        T.Log($"   (thông tin) tường {wall.name}, chỗ đứng cách tường {DistToWall(spot, normal, wall):0.00} m");

        var cases = new (string name, float yaw, bool expectBlocked)[]
        {
            ("mặt vào tường", 180f, true), ("chéo 45°", 135f, true), ("lưng vào tường", 0f, false),
        };
        foreach (var c in cases)
        {
            GameObject go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(EnemyPrefab), spot, Quaternion.identity);
            go.name = "NPCTest_Enemy";
            NPC e = go.GetComponent<NPC>();
            yield return 1.2f;
            if (e.TryGetComponent(out Unity.Behavior.BehaviorGraphAgent g)) g.enabled = false;
            if (NPCMorale.Of(e) != null) NPCMorale.Of(e).enabled = false;
            if (e.TryGetComponent(out NavMeshAgent agent) && agent.enabled) { agent.Warp(spot); agent.isStopped = true; agent.updateRotation = false; }
            e.transform.rotation = Quaternion.AngleAxis(c.yaw, Vector3.up) * Quaternion.LookRotation(normal);

            // Người chơi đã bị dời xa: không camera nào thấy NPC, Animator mặc định bị cull (không ghi xương).
            foreach (Animator a in e.GetComponentsInChildren<Animator>()) a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            NPCWeaponHolder holder = e.GetComponentInChildren<NPCWeaponHolder>();
            NPCWeaponWallAvoid avoid = e.GetComponentInChildren<NPCWeaponWallAvoid>();
            if (!T.Check(holder != null && holder.HasWeapon && avoid != null, $"{c.name}: có súng + NPCWeaponWallAvoid")) { Object.Destroy(go); continue; }
            Animator anim = e.GetComponentInChildren<Animator>();
            // Tư thế ngắm gốc của anim (tắt NPCWeaponWallAvoid): báng súng tì vai bao nhiêu thì đó là mức chuẩn.
            avoid.enabled = false;
            for (float t = 0f; t < 0.6f; t += 0.05f)
            {
                holder.KeepAiming();
                yield return 0.05f;
            }
            NPCWeaponWallAvoid.MeasureGunInBody(anim, holder.Weapon, GunRadius, out float baseFront, out float baseRear);
            avoid.enabled = true;

            // Giơ súng ngắm 1.5 s; đo độ lấn của súng vào thân suốt quá trình chuyển tư thế.
            float maxFront = float.MinValue, maxRear = float.MinValue;
            for (float t = 0f; t < 1.5f; t += 0.05f)
            {
                holder.KeepAiming();
                yield return 0.05f;
                NPCWeaponWallAvoid.MeasureGunInBody(anim, holder.Weapon, GunRadius, out float fr, out float rr);
                maxFront = Mathf.Max(maxFront, fr);
                maxRear = Mathf.Max(maxRear, rr);
            }
            holder.KeepAiming();
            NPCWeaponWallAvoid.MeasureGunInBody(anim, holder.Weapon, GunRadius, out float endFront, out float endRear);
            T.Log($"   {c.name}: súng lấn vào thân — anim gốc: trước tay {baseFront:0.000} / báng {baseRear:0.000} m; " +
                  $"cuối: {endFront:0.000} / {endRear:0.000} m; lớn nhất khi chuyển: {maxFront:0.000} / {maxRear:0.000} m (âm = còn cách)");
            float rearAllowed = Mathf.Max(0f, baseRear) + 0.025f;
            T.Check(maxFront <= 0.015f, $"{c.name}: thân súng phía trước tay không xuyên vào người ({maxFront:0.000} m)");
            T.Check(maxRear <= rearAllowed, $"{c.name}: báng súng không lấn vào người sâu hơn tư thế anim ({maxRear:0.000} ≤ {rearAllowed:0.000} m)");
            Transform shoulder = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform leftHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            NPCWeapon w = holder.Weapon;
            Vector3 muzzle = w.Muzzle.position;
            bool through = Physics.RaycastAll(shoulder.position, muzzle - shoulder.position, Vector3.Distance(shoulder.position, muzzle),
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                .Any(h => !h.collider.transform.IsChildOf(e.transform));
            float handGap = w.LeftHandGrip != null ? Vector3.Distance(leftHand.position, w.LeftHandGrip.position) : 0f;
            float pitch = Vector3.SignedAngle(Vector3.ProjectOnPlane(w.Muzzle.forward, Vector3.up), w.Muzzle.forward, Vector3.Cross(Vector3.up, w.Muzzle.forward));
            T.Log($"   {c.name}: vướng {avoid.Blocked}, hạ {avoid.LowerAngle:0}°, kéo {avoid.Pull:0.00} m, xoay thân {avoid.Twist:0}°, nòng xuyên vật cản {through}, " +
                  $"tay trái cách tay cầm {handGap:0.000} m, cấm bắn {avoid.BlocksFire}");

            float muzzleToWall = wall.Raycast(new Ray(muzzle + normal * 1f, -normal), out RaycastHit mw, 3f) ? mw.distance - 1f : 99f;
            T.Log($"   {c.name}: nòng cách tường {muzzleToWall:0.00} m (âm = sau tường), nòng chúc {pitch:0}°, đang ngắm {holder.IsAiming}, " +
                  $"vai cách tường {DistToWall(shoulder.position - Vector3.up, normal, wall):0.00} m, state {anim.GetCurrentAnimatorStateInfo(anim.layerCount > 1 ? 1 : 0).shortNameHash}");
            Vector3 wallPt = spot - normal * DistToWall(spot, normal, wall);
            string P(Vector3 p) => $"({Vector3.Dot(p - wallPt, normal):0.00} m trước tường, cao {p.y - spot.y:0.00})";
            T.Log($"   {c.name}: vai {P(shoulder.position)}, tay phải {P(anim.GetBoneTransform(HumanBodyBones.RightHand).position)}, " +
                  $"súng {P(w.transform.position)}, đầu nòng {P(muzzle)}, nòng hướng {w.Muzzle.forward.ToString("F2")}, súng cha {w.transform.parent?.name}, ngủ anim {anim.enabled}/{anim.cullingMode}");
            Transform lu = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm), ll = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            float armLen = Vector3.Distance(lu.position, ll.position) + Vector3.Distance(ll.position, leftHand.position);
            Transform chest = anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest);
            T.Log($"   {c.name}: ngực lệch thân {Vector3.SignedAngle(Vector3.ProjectOnPlane(e.transform.forward, Vector3.up), Vector3.ProjectOnPlane(chest.forward, Vector3.up), Vector3.up):0}°, " +
                  $"vai trái -> tay cầm {(w.LeftHandGrip != null ? Vector3.Distance(lu.position, w.LeftHandGrip.position) : 0f):0.00} m, tay trái dài {armLen:0.00} m");
            Capture(spot + normal * 1.2f + Vector3.Cross(Vector3.up, normal) * 1.2f + Vector3.up * 1.6f, shoulder.position,
                $"Library/WallAvoid_{c.yaw:0}.png");
            // Góc nhìn ngang từ bên phải NPC (thấy rõ súng có cắm vào người không).
            Vector3 right = e.transform.right;
            Capture(shoulder.position + right * 1.3f + e.transform.forward * 0.2f + Vector3.down * 0.25f, shoulder.position + Vector3.down * 0.3f,
                $"Library/WallAvoid_{c.yaw:0}_side.png");
            T.Check(!through, $"{c.name}: nòng súng không xuyên tường");
            T.Check(handGap < 0.06f, $"{c.name}: tay trái vẫn ôm súng ({handGap:0.000} m)");
            if (c.expectBlocked)
            {
                T.Check(avoid.LowerAngle > 1f || avoid.Pull > 0.01f, $"{c.name}: súng được hạ / kéo lại");
                bool fired = holder.Fire(go, true);
                T.Check(!avoid.BlocksFire || !fired, $"{c.name}: súng đang hạ thì không bắn");
            }
            else
            {
                T.Check(avoid.LowerAngle < 1f && avoid.Pull < 0.01f, $"{c.name}: không vướng thì súng giữ nguyên ({avoid.LowerAngle:0}°)");
            }
            Object.Destroy(go);
            yield return 0.3f;
        }
    }

    private static void Capture(Vector3 eye, Vector3 look, string path)
    {
        var go = new GameObject("NPCTest_Cam");
        Camera cam = go.AddComponent<Camera>();
        cam.fieldOfView = 55f;
        cam.nearClipPlane = 0.05f;
        cam.stereoTargetEye = StereoTargetEyeMask.None;
        go.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(look - eye));
        var rt = new RenderTexture(800, 600, 24);
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture prev = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;
        System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
        cam.targetTexture = null;
        Object.Destroy(tex);
        Object.Destroy(rt);
        Object.Destroy(go);
    }

    private static float DistToWall(Vector3 spot, Vector3 normal, Collider wall) =>
        wall.Raycast(new Ray(spot + Vector3.up, -normal), out RaycastHit h, 5f) ? h.distance : -1f;

    /// <summary>Điểm NavMesh sát một bức tường thẳng đứng liền (không phải mép cửa) gần anchor.</summary>
    private static bool FindWallSpot(Vector3 anchor, out Vector3 spot, out Vector3 normal, out Collider wall)
    {
        spot = normal = default;
        wall = null;
        float best = float.MaxValue;
        for (int r = 0; r < 4; r++)
        {
            Vector3 from = anchor + Quaternion.Euler(0f, r * 90f, 0f) * Vector3.forward * r * 1.5f + Vector3.up;
            for (int i = 0; i < 16; i++)
            {
                Vector3 d = Quaternion.Euler(0f, i * 22.5f, 0f) * Vector3.forward;
                if (!Physics.Raycast(from, d, out RaycastHit h, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                if (h.rigidbody != null || Mathf.Abs(h.normal.y) > 0.2f || h.collider.GetComponentInParent<NPCAgentBase>() != null) continue;
                if (!NavMesh.SamplePosition(h.point + h.normal * 0.3f - Vector3.up, out NavMeshHit nh, 0.6f, NavMesh.AllAreas)) continue;
                Vector3 n = Vector3.ProjectOnPlane(h.normal, Vector3.up).normalized;
                Vector3 side = Vector3.Cross(Vector3.up, n);
                // Tường liền rộng và cao tới tầm súng (1.0 - 1.6 m).
                bool solid = true;
                foreach (float s in new[] { -0.6f, 0f, 0.6f })
                    foreach (float y in new[] { 1.0f, 1.5f })
                        if (!Physics.Raycast(nh.position + Vector3.up * y + side * s, -n, 1.2f)) solid = false;
                if (!solid) continue;
                float dist = Vector3.Distance(nh.position, anchor);
                if (dist < best) { best = dist; spot = nh.position; normal = n; wall = h.collider; }
            }
        }
        return wall != null;
    }
}
