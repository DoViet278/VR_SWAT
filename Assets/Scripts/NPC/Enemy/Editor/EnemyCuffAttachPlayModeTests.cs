using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: còng Enemy xong thì model còng phải nằm đúng ở hai cổ tay (tâm mỗi vòng còng sát
/// xương cổ tay trái / phải) và bám theo cổ tay suốt anim Cuffed sau đó. Chụp ảnh ra
/// Library/EnemyCuffAttach_&lt;giai đoạn&gt;.png.
/// Chạy: Tools/VR SWAT/Tests/Enemy Cuff Attach, hoặc NPCPlayModeTests.Run("Enemy.CuffAttach").
/// </summary>
[InitializeOnLoad]
public static class EnemyCuffAttachPlayModeTests
{
    private const string EnemyPrefab = "Assets/Prefabs/NPC/Enemy.prefab";
    private const float MaxRingGap = 0.06f; // tâm vòng còng cách khớp cổ tay tối đa (m)

    // Tâm hai vòng còng trong toạ độ local của Prefabs/Handcuff.prefab (khớp mặc định NPCCuffable).
    private static readonly Vector3 RingLeft = new Vector3(-916.5f, 768.9f, 673.1f);
    private static readonly Vector3 RingRight = new Vector3(-2300.5f, 681f, 673.1f);

    static EnemyCuffAttachPlayModeTests() => T.Register("Enemy.CuffAttach", Test, 60f, true);

    [MenuItem("Tools/VR SWAT/Tests/Enemy Cuff Attach")]
    private static void Run() => T.Run("Enemy.CuffAttach");

    private static IEnumerator<float> Test()
    {
        Camera main = Camera.main;
        Vector3 near = main != null ? main.transform.position + Flat(main.transform.forward) * 3f : Vector3.zero;
        if (!T.Check(NavMesh.SamplePosition(near, out NavMeshHit hit, 6f, NavMesh.AllAreas), "tìm được chỗ đặt Enemy")) yield break;
        GameObject go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(EnemyPrefab), hit.position, Quaternion.identity);
        go.name = "NPCTest_EnemyCuff";
        NPC npc = go.GetComponent<NPC>();
        var cuff = go.GetComponent<NPCCuffable>();
        Animator anim = go.GetComponentInChildren<Animator>();
        if (!T.Check(npc != null && cuff != null && anim != null && anim.isHuman, "Enemy có NPC + NPCCuffable + Animator humanoid")) yield break;
        npc.SetMaxHealth(100000f);
        T.HideTeammates();
        yield return 1f;

        bool finished = false;
        cuff.CuffAnimFinished += _ => finished = true;
        T.Check(cuff.CuffNow(null, true, 0.4f), "ép đầu hàng + còng");
        for (float t = 0f; t < 10f && !finished; t += 0.1f) yield return 0.1f;
        T.Check(finished, "chuỗi anim bị còng chạy xong (CuffAnimFinished)");
        T.Check(npc.IsRestrained, "Enemy đã bị còng");

        Transform lh = anim.GetBoneTransform(HumanBodyBones.LeftHand);
        Transform rh = anim.GetBoneTransform(HumanBodyBones.RightHand);
        Transform cuffs = null;
        foreach (Transform c in lh.GetComponentsInChildren<Transform>(true))
            if (c.name.StartsWith("Handcuff")) { cuffs = c; break; }
        if (!T.Check(cuffs != null, "model còng là con của xương cổ tay trái")) yield break;

        float worst = 0f;
        for (int i = 0; i < 20; i++)
        {
            float gl = Vector3.Distance(cuffs.TransformPoint(RingLeft), lh.position);
            float gr = Vector3.Distance(cuffs.TransformPoint(RingRight), rh.position);
            worst = Mathf.Max(worst, gl, gr);
            if (i % 5 == 0)
                T.Log($"      t={i * 0.1f:0.0} vòng trái-cổ tay trái={gl:0.000} m, vòng phải-cổ tay phải={gr:0.000} m, " +
                      $"2 cổ tay cách nhau {Vector3.Distance(lh.position, rh.position):0.000} m");
            if (i == 0) { Snapshot(go.transform, -1f, "Sau"); Snapshot(go.transform, 1f, "Ben"); }
            yield return 0.1f;
        }
        T.Check(worst <= MaxRingGap, $"tâm vòng còng nằm ở cổ tay suốt anim Cuffed (lệch lớn nhất {worst:0.000} m, cho phép {MaxRingGap})");
        Object.Destroy(go);
    }

    private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z).normalized;

    /// <summary>side = -1: nhìn từ sau lưng; 1: nhìn chéo từ bên phải-sau.</summary>
    internal static void Snapshot(Transform npc, float side, string tag, string prefix = "EnemyCuffAttach")
    {
        var go = new GameObject("CuffAttach Snapshot Camera");
        Camera cam = go.AddComponent<Camera>();
        cam.fieldOfView = 30f;
        cam.nearClipPlane = 0.02f;
        var rt = new RenderTexture(640, 480, 24);
        cam.targetTexture = rt;
        Vector3 focus = npc.position + Vector3.up * 0.7f - npc.forward * 0.25f;
        Vector3 dir = side < 0f ? -npc.forward : (-npc.forward + npc.right).normalized;
        cam.transform.position = focus + dir * 1.0f + Vector3.up * 0.3f;
        cam.transform.LookAt(focus);
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        string path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath) ?? "", "Library", $"{prefix}_{tag}.png");
        System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.Destroy(tex);
        cam.targetTexture = null;
        Object.Destroy(rt);
        Object.Destroy(go);
    }
}
