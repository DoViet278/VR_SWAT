using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// Dựng các idle ngẫu nhiên (fidget) cho NPC: trích clip từ FBX tham khảo SwatWithGunAnim ra .anim (bake root vào pose
/// để thân không trôi khỏi chỗ đứng), thêm state IdleFidget0..N vào Base Layer của controller Enemy / Teammate / Hostage
/// (hết clip tự về Locomotion). NPCIdleVariety chọn ngẫu nhiên state nào để phát lúc NPC đứng im.
/// Chạy lại được: clip / state đã có thì cập nhật, không nhân đôi.
/// </summary>
public static class NPCIdleSetupTool
{
    private const string SourceFbx = "Assets/Animation Clips/NPC/Reference/SwatWithGunAnim/SwatWithGunAnim.fbx";

    // Cầm súng trường (tư thế low ready như idle gốc sStackUpLowReadyM4A1).
    private static readonly string[] RifleClips = { "sFidgetLookAroundM4", "sFidgetLookLeftM4", "sFidgetLookRightM4", "sFidgetCheckGunMG", "sScratchMG" };
    private static readonly string[] TeammateClips = { "sFidgetLookAroundM4", "sFidgetLookLeftM4", "sFidgetLookRightM4", "sFidgetCheckGunMG" };
    // Không cầm súng.
    private static readonly string[] HostageClips = { "sEnemyFidgetNoGun", "sStand1", "sStand2" };

    [MenuItem("Tools/VR SWAT/NPC/Setup Random Idles")]
    public static void SetupAll()
    {
        Setup("Assets/Animators/NPC/Enemy.controller", "Assets/Animation Clips/NPC/Enemy/Idle", RifleClips);
        Setup("Assets/Animators/NPC/Teammate.controller", "Assets/Animation Clips/NPC/Teammate/Idle", TeammateClips);
        Setup("Assets/Animators/NPC/Hostage.controller", "Assets/Animation Clips/NPC/Hostage/Idle", HostageClips);
        AssetDatabase.SaveAssets();
    }

    private static void Setup(string controllerPath, string folder, string[] clipNames)
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
        if (ctrl == null) { Debug.LogError($"[IdleSetup] Không có {controllerPath}"); return; }
        if (!AssetDatabase.IsValidFolder(folder))
        {
            string parent = Path.GetDirectoryName(folder)!.Replace('\\', '/');
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }
        AnimationClip[] source = AssetDatabase.LoadAllAssetsAtPath(SourceFbx).OfType<AnimationClip>().ToArray();
        AnimatorStateMachine sm = ctrl.layers[0].stateMachine;
        AnimatorState loco = sm.states.First(s => s.state.name == "Locomotion").state;

        for (int i = 0; i < clipNames.Length; i++)
        {
            AnimationClip src = source.FirstOrDefault(c => c.name == clipNames[i]) ?? source.FirstOrDefault(c => c.name.EndsWith("|" + clipNames[i]));
            if (src == null) { Debug.LogError($"[IdleSetup] Không có clip {clipNames[i]} trong {SourceFbx}"); continue; }
            AnimationClip clip = ExtractClip(src, $"{folder}/{clipNames[i]}.anim");

            string stateName = $"IdleFidget{i}";
            AnimatorState st = sm.states.Select(s => s.state).FirstOrDefault(s => s.name == stateName);
            if (st == null)
            {
                st = sm.AddState(stateName, new Vector3(-350f, 60f * i, 0f));
                AnimatorStateTransition back = st.AddTransition(loco);
                back.hasExitTime = true;
                back.exitTime = 0.92f;
                back.duration = 0.3f;
            }
            st.motion = clip;
            st.writeDefaultValues = loco.writeDefaultValues;
        }
        // Bỏ state thừa (danh sách clip ngắn lại).
        foreach (ChildAnimatorState s in sm.states.ToArray())
            if (s.state.name.StartsWith("IdleFidget") && int.TryParse(s.state.name.Substring(10), out int k) && k >= clipNames.Length)
                sm.RemoveState(s.state);
        EditorUtility.SetDirty(ctrl);
        Debug.Log($"[IdleSetup] {ctrl.name}: {clipNames.Length} idle ngẫu nhiên ({string.Join(", ", clipNames)}).");
    }

    /// <summary>Bản .anim của clip FBX, bake xoay / cao / vị trí root vào pose (thân đứng yên tại chỗ).</summary>
    private static AnimationClip ExtractClip(AnimationClip src, string path)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (clip == null)
        {
            clip = Object.Instantiate(src);
            AssetDatabase.CreateAsset(clip, path);
        }
        else
        {
            EditorUtility.CopySerialized(src, clip);
        }
        clip.name = Path.GetFileNameWithoutExtension(path);
        AnimationClipSettings s = AnimationUtility.GetAnimationClipSettings(clip);
        s.loopTime = false;
        s.loopBlendOrientation = true;  // Root Transform Rotation: Bake Into Pose
        s.loopBlendPositionY = true;    // Root Transform Position (Y): Bake Into Pose
        s.loopBlendPositionXZ = true;   // Root Transform Position (XZ): Bake Into Pose
        s.keepOriginalOrientation = true;
        s.keepOriginalPositionY = true;
        s.keepOriginalPositionXZ = true;
        AnimationUtility.SetAnimationClipSettings(clip, s);
        EditorUtility.SetDirty(clip);
        return clip;
    }
}
