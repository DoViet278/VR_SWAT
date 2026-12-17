using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode Anim.RootHeight: phát từng clip humanoid của NPC (Animation Clips/NPC/Enemy | Teammate | Hostage) trên đúng
/// model, root motion TẮT như lúc chạy (NPCLocomotion._disableRootMotion), đo điểm thấp nhất của thân (bàn chân / ngón chân /
/// gối / hông / tay) so với gốc ở mỗi frame:
/// - lơ lửng: điểm thấp nhất cao hơn sàn (> FloatLimit) ở frame nào đó;
/// - lún: điểm thấp nhất thấp hơn sàn (< -SinkLimit).
/// Clip anim chết bỏ qua (ragdoll / tư thế nằm lo phần đó). Kết quả chi tiết ghi Library/AnimRootHeight.txt.
/// Có Library/AnimRootHeight_variants.txt thì đo thêm 2 phương án: bake Y gốc (Original) và bake Y theo bàn chân (Feet).
/// </summary>
[InitializeOnLoad]
public static class AnimRootHeightPlayModeTests
{
    static AnimRootHeightPlayModeTests() => T.Register("Anim.RootHeight", Run, 120f, true);

    [MenuItem("Tools/VR SWAT/Tests/Anim - Root Height")]
    private static void RunMenu() => T.Run("Anim.RootHeight");

    public const float FloatLimit = 0.12f;
    public const float SinkLimit = 0.06f;
    public const float RunFloatLimit = 0.18f;
    public const float Target = -0.035f; // điểm chạm thấp nhất của clip đứng chuẩn (idle) theo cách đo này

    private static string Lib(string f) => Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? "", "Library", f);

    private static readonly HumanBodyBones[] Contacts =
    {
        HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightToes,
        HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.Hips,
        HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
    };

    // Độ dày phần thịt / đế giày dưới xương (m): mắt cá ~0.08, ngón ~0.03, gối ~0.06, hông (ngồi bệt) ~0.10, tay ~0.03.
    private static float Pad(HumanBodyBones b) => b switch
    {
        HumanBodyBones.LeftFoot or HumanBodyBones.RightFoot => 0.08f,
        HumanBodyBones.LeftToes or HumanBodyBones.RightToes => 0.03f,
        HumanBodyBones.LeftLowerLeg or HumanBodyBones.RightLowerLeg => 0.06f,
        HumanBodyBones.Hips => 0.1f,
        _ => 0.03f,
    };

    public struct Result
    {
        public float MaxLow, MinLow; // điểm thấp nhất (đã trừ độ dày) theo frame: lớn nhất / nhỏ nhất
    }

    /// <summary>Đo clip trên animator (gốc đặt ở y = 0 cục bộ của root).</summary>
    public static Result Measure(Animator anim, AnimationClip clip)
    {
        var graph = PlayableGraph.Create("RootHeight");
        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        var output = AnimationPlayableOutput.Create(graph, "out", anim);
        var play = AnimationClipPlayable.Create(graph, clip);
        play.SetApplyFootIK(true);
        output.SetSourcePlayable(play);
        graph.Play();
        Transform root = anim.transform;
        var bones = Contacts.Select(b => (b, t: anim.GetBoneTransform(b))).Where(x => x.t != null).ToArray();
        var r = new Result { MaxLow = float.MinValue, MinLow = float.MaxValue };
        int steps = Mathf.Max(8, Mathf.CeilToInt(clip.length * 30f));
        for (int i = 0; i <= steps; i++)
        {
            play.SetTime(clip.length * i / steps);
            graph.Evaluate(0f);
            float low = bones.Min(x => x.t.position.y - root.position.y - Pad(x.b));
            r.MaxLow = Mathf.Max(r.MaxLow, low);
            r.MinLow = Mathf.Min(r.MinLow, low);
        }
        graph.Destroy();
        return r;
    }

    private static IEnumerator<float> Run()
    {
        Vector3 o = new Vector3(0f, -300f, 0f);
        var models = new Dictionary<string, Animator>();
        var spawned = new List<GameObject>();
        foreach (string who in new[] { "Enemy", "Teammate", "Hostage" })
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/NPC/{who}.prefab");
            GameObject go = Object.Instantiate(prefab, o + Vector3.right * 10f * models.Count, Quaternion.identity);
            go.SetActive(false);
            foreach (MonoBehaviour mb in go.GetComponentsInChildren<MonoBehaviour>(true)) mb.enabled = false;
            if (go.TryGetComponent(out UnityEngine.AI.NavMeshAgent ag)) ag.enabled = false;
            foreach (Rigidbody rb in go.GetComponentsInChildren<Rigidbody>(true)) rb.isKinematic = true;
            go.SetActive(true);
            Animator a = go.GetComponentInChildren<Animator>();
            a.applyRootMotion = false;
            a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            models[who] = a;
            spawned.Add(go);
        }
        yield return 0.3f;

        bool variants = File.Exists(Lib("AnimRootHeight_variants.txt"));
        bool fix = File.Exists(Lib("AnimRootHeight_fix.txt")); // có file này: ghi thiết lập đã sửa vào clip
        int fixedCount = 0;
        var sb = new System.Text.StringBuilder();
        int bad = 0, total = 0;
        foreach (string g in AssetDatabase.FindAssets("t:AnimationClip", new[] { "Assets/Animation Clips/NPC" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(g);
            if (!path.EndsWith(".anim")) continue;
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (clip == null || !clip.humanMotion) continue;
            string rel = path.Replace("Assets/Animation Clips/NPC/", "");
            string who = rel.Split('/')[0];
            if (!models.TryGetValue(who, out Animator anim)) continue;
            if (Path.GetFileName(rel).ToLowerInvariant().Contains("die")) continue; // anim chết: nằm xuống, ragdoll lo
            total++;
            var s0 = AnimationUtility.GetAnimationClipSettings(clip);
            Result cur = Measure(anim, clip);
            // Clip chạy: có pha hai chân cùng rời đất nên cho nổi cao hơn.
            float floatLimit = rel.Contains("Run") ? RunFloatLimit : FloatLimit;
            bool isBad = cur.MaxLow > floatLimit || cur.MinLow < -SinkLimit;
            if (isBad) bad++;
            string line = $"{rel}\tbake {(s0.loopBlendPositionY ? 1 : 0)} orig {(s0.keepOriginalPositionY ? 1 : 0)} feet {(s0.heightFromFeet ? 1 : 0)} off {s0.level:0.00}\tcur {cur.MinLow:0.00}..{cur.MaxLow:0.00}";
            if ((variants || fix) && isBad)
            {
                // Phương án: bake Y (Original / Feet) → chọn phương án ít nhấp nhô nhất, rồi đặt Offset để điểm chạm thấp nhất nằm trên sàn.
                var best = s0;
                float bestRange = float.MaxValue;
                // Clip đã bake Y sẵn: giữ nguyên cách tính (chuyển động lết / quỳ đã khớp với code bám gối), chỉ thêm Offset.
                bool[] modes = s0.loopBlendPositionY ? new[] { s0.heightFromFeet } : new[] { false, true };
                foreach (bool byFeet in modes)
                {
                    var sv = s0;
                    sv.loopBlendPositionY = true;
                    sv.keepOriginalPositionY = !byFeet;
                    sv.heightFromFeet = byFeet;
                    sv.level = 0f;
                    AnimationUtility.SetAnimationClipSettings(clip, sv);
                    Result r = Measure(anim, clip);
                    line += $"\tbake{(byFeet ? "Feet" : "Orig")} {r.MinLow:0.00}..{r.MaxLow:0.00}";
                    if (r.MaxLow - r.MinLow < bestRange - 0.005f) { bestRange = r.MaxLow - r.MinLow; best = sv; }
                }
                // Offset: đo độ dốc (dấu của Offset) rồi nội suy, lặp 2 lần cho chắc.
                AnimationUtility.SetAnimationClipSettings(clip, best);
                float m0 = Measure(anim, clip).MinLow;
                var probe = best;
                probe.level = 0.1f;
                AnimationUtility.SetAnimationClipSettings(clip, probe);
                float slope = (Measure(anim, clip).MinLow - m0) / 0.1f;
                if (Mathf.Abs(slope) < 0.2f) slope = 1f;
                best.level = (Target - m0) / slope;
                for (int k = 0; k < 2; k++)
                {
                    AnimationUtility.SetAnimationClipSettings(clip, best);
                    best.level += (Target - Measure(anim, clip).MinLow) / slope;
                }
                best.level = Mathf.Round(best.level * 1000f) / 1000f;
                AnimationUtility.SetAnimationClipSettings(clip, best);
                Result after = Measure(anim, clip);
                line += $"\t=> {(best.heightFromFeet ? "Feet" : "Orig")} off {best.level:0.000}: {after.MinLow:0.00}..{after.MaxLow:0.00}";
                if (fix)
                {
                    EditorUtility.SetDirty(clip);
                    fixedCount++;
                    if (after.MinLow >= -SinkLimit && after.MaxLow <= floatLimit) { isBad = false; bad--; }
                }
                else AnimationUtility.SetAnimationClipSettings(clip, s0); // chỉ thử: trả lại như cũ
            }
            sb.AppendLine((isBad ? "BAD  " : "ok   ") + line);
            if (isBad || fix && line.Contains("=>")) T.Log($"   {(isBad ? "lỗi" : "đã sửa")}: {line}");
        }
        if (fixedCount > 0) AssetDatabase.SaveAssets();
        File.WriteAllText(Lib("AnimRootHeight.txt"), sb.ToString());

        // Ảnh chụp ngang ở frame thấp nhất cho các clip liệt kê trong Library/AnimRootHeight_capture.txt (đường dẫn tương đối).
        string capList = Lib("AnimRootHeight_capture.txt");
        if (File.Exists(capList))
        {
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.localScale = new Vector3(4f, 0.02f, 4f);
            var camGo = new GameObject("NPCTest_AnimCam");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.55f, 0.65f, 0.8f);
            cam.fieldOfView = 30f;
            var rt = new RenderTexture(480, 480, 24);
            cam.targetTexture = rt;
            foreach (string rel in File.ReadAllLines(capList).Select(l => l.Trim()).Where(l => l.Length > 0))
            {
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animation Clips/NPC/" + rel);
                if (clip == null || !models.TryGetValue(rel.Split('/')[0], out Animator anim)) continue;
                Transform root = anim.transform;
                floor.transform.position = root.position - Vector3.up * 0.01f;
                // Frame thấp nhất
                var graph = PlayableGraph.Create("Cap");
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var output = AnimationPlayableOutput.Create(graph, "out", anim);
                var play = AnimationClipPlayable.Create(graph, clip);
                play.SetApplyFootIK(true);
                output.SetSourcePlayable(play);
                graph.Play();
                var bones = Contacts.Select(b => (b, t: anim.GetBoneTransform(b))).Where(x => x.t != null).ToArray();
                float best = float.MaxValue, bestT = 0f;
                int steps = Mathf.Max(8, Mathf.CeilToInt(clip.length * 30f));
                for (int i = 0; i <= steps; i++)
                {
                    play.SetTime(clip.length * i / steps);
                    graph.Evaluate(0f);
                    float low = bones.Min(x => x.t.position.y - root.position.y - Pad(x.b));
                    if (low < best) { best = low; bestT = clip.length * i / steps; }
                }
                play.SetTime(bestT);
                graph.Evaluate(0f);
                cam.transform.position = root.position + root.right * 3.2f + Vector3.up * 0.45f;
                cam.transform.LookAt(root.position + Vector3.up * 0.45f);
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(480, 480, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 480, 480), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                File.WriteAllBytes(Lib("AnimH_" + rel.Replace('/', '_').Replace(".anim", "") + ".png"), tex.EncodeToPNG());
                Object.Destroy(tex);
                graph.Destroy();
                T.Log($"   chụp {rel} tại {bestT:0.00}s (thấp nhất {best:0.00} m)");
            }
            Object.Destroy(camGo);
            Object.Destroy(floor);
            rt.Release();
        }
        T.Check(total > 50, $"đo được clip ({total})");
        T.Check(bad == 0, $"không clip nào lơ lửng / lún (lỗi {bad}/{total}; chi tiết Library/AnimRootHeight.txt)");
        foreach (GameObject go in spawned) Object.Destroy(go);
    }
}
