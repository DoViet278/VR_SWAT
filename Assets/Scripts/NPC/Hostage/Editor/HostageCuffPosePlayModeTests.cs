using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: con tin đầu hàng (quỳ giơ tay) rồi bị còng (Cuffed -> CuffedFlinch -> Cuffed) phải quỳ sát đất,
/// không bay lên. Đo điểm thấp nhất của chân (đầu gối / bàn chân / ngón chân) so với sàn suốt chuỗi anim, và chụp ảnh
/// ra Library/HostageCuffPose_&lt;giai đoạn&gt;.png.
/// Chạy: Tools/VR SWAT/Tests/Phase 2 - Hostage Cuff Pose, hoặc NPCPlayModeTests.Run("Phase2.HostageCuffPose").
/// </summary>
[InitializeOnLoad]
public static class HostageCuffPosePlayModeTests
{
    private const string HostagePrefab = "Assets/Prefabs/NPC/Hostage.prefab";
    private const float MaxGap = 0.12f;   // điểm thấp nhất của chân cách sàn tối đa (m)
    private const float MinGap = -0.12f;  // không lún xuống sàn

    private static readonly HumanBodyBones[] LowBones =
    {
        HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
        HumanBodyBones.LeftToes, HumanBodyBones.RightToes,
    };

    static HostageCuffPosePlayModeTests() => T.Register("Phase2.HostageCuffPose", CuffPoseTest, 60f, true);

    [MenuItem("Tools/VR SWAT/Tests/Phase 2 - Hostage Cuff Pose")]
    private static void RunCuffPose() => T.Run("Phase2.HostageCuffPose");

    private static IEnumerator<float> CuffPoseTest()
    {
        Hostage h = T.FirstHostage();
        if (h == null)
        {
            Camera cam = Camera.main;
            Vector3 near = cam != null ? cam.transform.position : Vector3.zero;
            if (NavMesh.SamplePosition(near + (cam != null ? Flat(cam.transform.forward) * 3f : Vector3.zero), out NavMeshHit hit, 5f, NavMesh.AllAreas))
            {
                GameObject go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(HostagePrefab), hit.position, Quaternion.identity);
                go.name = "NPCTest_Hostage";
                h = go.GetComponent<Hostage>();
                T.Log($"   (scene không có con tin: sinh tạm tại {hit.position})");
            }
        }
        if (!T.Check(h != null, "có con tin (scene / sinh tạm từ prefab)")) yield break;
        var cuff = h.GetComponent<HostageCuffable>();
        Animator anim = h.GetComponentInChildren<Animator>();
        if (!T.Check(cuff != null && anim != null && anim.isHuman, "con tin có HostageCuffable + Animator humanoid")) yield break;
        T.HideTeammates();
        yield return 1.5f;

        float stand = LowestGap(h, anim, out string standBone);
        T.Log($"   (thông tin) đứng: chân thấp nhất cách sàn {stand:0.00} m ({standBone}), transform y - sàn = {RootGap(h):0.00}");
        Snapshot(h, anim, "1_Dung");

        // Đầu hàng: quỳ giơ tay.
        T.Check(h.Surrender(), "đầu hàng");
        float sMax = float.MinValue, sMin = float.MaxValue; string sAt = "";
        for (float t = 0f; t < 2.5f; t += 0.1f)
        {
            yield return 0.1f;
            float g = LowestGap(h, anim, out _);
            if (g > sMax) { sMax = g; sAt = $"{StateName(anim)} t={t:0.0}"; Snapshot(h, anim, "2_DauHang_MaxGap"); }
            T.Log($"      t={t:0.0} {StateName(anim)} hở={g:0.00} hips={Hips(h, anim):0.00}");
            sMin = Mathf.Min(sMin, g);
        }
        Snapshot(h, anim, "2_DauHang");
        T.Log($"   (thông tin) đầu hàng: hở sàn {sMin:0.00}..{sMax:0.00} m (cao nhất lúc {sAt})");
        T.Check(sMax <= MaxGap && sMin >= MinGap, $"đầu hàng (quỳ giơ tay): chân sát sàn ({sMin:0.00}..{sMax:0.00} m, cho phép {MinGap}..{MaxGap})");

        // Bị còng: Cuffed -> CuffedFlinch -> Cuffed.
        T.Check(cuff.CuffNow(), "còng tay");
        float cMax = float.MinValue, cMin = float.MaxValue; string cAt = "";
        bool flinched = false, snapped = false;
        for (float t = 0f; t < 6f; t += 0.1f)
        {
            yield return 0.1f;
            float g = LowestGap(h, anim, out string bone);
            string st = StateName(anim);
            if (st == "CuffedFlinch") flinched = true;
            if (g > cMax) { cMax = g; cAt = $"{st} t={t:0.0} ({bone})"; }
            T.Log($"      t={t:0.0} {st} hở={g:0.00} ({bone}) hips={Hips(h, anim):0.00}");
            cMin = Mathf.Min(cMin, g);
            if (!snapped && st == "Cuffed" && t > 1f) { Snapshot(h, anim, "3_BiCong"); snapped = true; }
        }
        Snapshot(h, anim, "4_BiCongXong");
        T.Log($"   (thông tin) bị còng: hở sàn {cMin:0.00}..{cMax:0.00} m (cao nhất lúc {cAt}), đã giật mình = {flinched}, " +
              $"transform y - sàn = {RootGap(h):0.00}");
        T.Check(h.IsRestrained, "con tin đã bị còng");
        T.Check(cMax <= MaxGap && cMin >= MinGap, $"bị còng: quỳ sát sàn, không bay ({cMin:0.00}..{cMax:0.00} m, cho phép {MinGap}..{MaxGap})");
    }

    // ---------- Tiện ích ----------

    private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z).normalized;

    private static string StateName(Animator a)
    {
        AnimatorStateInfo s = a.GetCurrentAnimatorStateInfo(0);
        foreach (string n in new[] { "Locomotion", "Surrender", "Comply", "ComplyFlinch", "Cuffed", "CuffedFlinch", "Scared", "CallHelp" })
            if (s.IsName(n)) return a.IsInTransition(0) ? n + "*" : n;
        return a.IsInTransition(0) ? "?*" : "?";
    }

    private static float Ground(Hostage h, Vector3 at)
    {
        foreach (RaycastHit hit in Physics.RaycastAll(at + Vector3.up * 1.5f, Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
        {
            if (hit.collider.transform.IsChildOf(h.transform)) continue;
            if (hit.collider.attachedRigidbody != null && !hit.collider.attachedRigidbody.isKinematic) continue;
            return hit.point.y;
        }
        return h.transform.position.y;
    }

    private static float Hips(Hostage h, Animator a) { Transform t = a.GetBoneTransform(HumanBodyBones.Hips); return t.position.y - Ground(h, t.position); }

    private static float RootGap(Hostage h) => h.transform.position.y - Ground(h, h.transform.position);

    /// <summary>Khoảng hở giữa điểm thấp nhất của chân (đầu gối / bàn chân / ngón) và sàn ngay dưới nó.</summary>
    private static float LowestGap(Hostage h, Animator a, out string bone)
    {
        float best = float.MaxValue;
        bone = "-";
        foreach (HumanBodyBones b in LowBones)
        {
            Transform t = a.GetBoneTransform(b);
            if (t == null) continue;
            float g = t.position.y - Ground(h, t.position);
            if (g < best) { best = g; bone = b.ToString(); }
        }
        return best;
    }

    private static void Snapshot(Hostage h, Animator a, string tag)
    {
        var go = new GameObject("CuffPose Snapshot Camera");
        Camera cam = go.AddComponent<Camera>();
        cam.fieldOfView = 45f;
        cam.nearClipPlane = 0.05f;
        var rt = new RenderTexture(640, 480, 24);
        cam.targetTexture = rt;
        Vector3 focus = h.transform.position + Vector3.up * 0.45f;
        cam.transform.position = h.transform.position + h.transform.right * 3f + Vector3.up * 0.04f; // sát sàn: thấy rõ khe hở
        cam.transform.LookAt(focus);
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        string path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath) ?? "", "Library", $"HostageCuffPose_{tag}.png");
        System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.Destroy(tex);
        cam.targetTexture = null;
        Object.Destroy(rt);
        Object.Destroy(go);
    }
}
