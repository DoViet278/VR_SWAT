using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// Chỉnh Animator Controller cho khớp NPCLocomotion để bàn chân không trượt. Các bước nhỏ dùng chung cho mọi loại NPC
/// (TeammateSetupTool gọi cho Teammate.controller, menu dưới đây cho Enemy và Hostage). Chạy lại nhiều lần được.
/// </summary>
public static class NPCLocomotionSetupTool
{
    private const string EnemyController = "Assets/Animators/NPC/Enemy.controller";
    private const string HostageController = "Assets/Animators/NPC/Hostage.controller";
    private const string EnemyMask = "Assets/Animators/NPC/Enemy_UpperBody.mask";

    private const string LocoSpeedParam = "LocoSpeed"; // NPCLocomotion.UpdateLocoSpeed đặt mỗi frame
    private static readonly string[] LocoSpeedStates = { "Locomotion", "Crouch" };

    [MenuItem("Tools/VR SWAT/NPC/Fix Locomotion (Enemy, Hostage)")]
    public static void FixEnemyAndHostage()
    {
        var enemy = AssetDatabase.LoadAssetAtPath<AnimatorController>(EnemyController);
        var hostage = AssetDatabase.LoadAssetAtPath<AnimatorController>(HostageController);
        if (enemy == null || hostage == null) { Debug.LogError("[Locomotion] Thiếu Enemy.controller / Hostage.controller"); return; }

        MaskUpperBody(enemy, EnemyMask);
        AddLocoSpeed(enemy);
        BakeWalkRotation(enemy);

        AddLocoSpeed(hostage);
        BakeWalkRotation(hostage);

        EditorUtility.SetDirty(enemy);
        EditorUtility.SetDirty(hostage);
        AssetDatabase.SaveAssets();
        Debug.Log("[Locomotion] Đã chỉnh Enemy.controller (mask thân trên, LocoSpeed, clip đi) và Hostage.controller (LocoSpeed, clip đi).");
    }

    /// <summary>
    /// Layer UpperBody (Override, weight 1) không có Avatar Mask thì lúc giơ súng / bắn / thay đạn nó đè cả CHÂN: chân đứng
    /// cứng trong tư thế ngắm trong khi thân vẫn đi. Gán mask chỉ thân trên (thân, đầu, tay, ngón, IK tay).
    /// </summary>
    public static void MaskUpperBody(AnimatorController ctrl, string maskPath)
    {
        var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(maskPath);
        if (mask == null)
        {
            mask = new AvatarMask();
            AssetDatabase.CreateAsset(mask, maskPath);
        }
        for (var p = AvatarMaskBodyPart.Root; p < AvatarMaskBodyPart.LastBodyPart; p++)
        {
            bool upper = p is AvatarMaskBodyPart.Body or AvatarMaskBodyPart.Head or AvatarMaskBodyPart.LeftArm
                or AvatarMaskBodyPart.RightArm or AvatarMaskBodyPart.LeftFingers or AvatarMaskBodyPart.RightFingers
                or AvatarMaskBodyPart.LeftHandIK or AvatarMaskBodyPart.RightHandIK;
            mask.SetHumanoidBodyPartActive(p, upper);
        }
        EditorUtility.SetDirty(mask);

        AnimatorControllerLayer[] layers = ctrl.layers;
        foreach (AnimatorControllerLayer layer in layers)
            if (layer.name == "UpperBody") layer.avatarMask = mask;
        ctrl.layers = layers; // layers trả về bản sao: phải gán lại mới lưu
    }

    /// <summary>
    /// Blend tree Locomotion / Crouch trộn clip đứng (7.5 s) với clip đi (0.8 - 1.6 s): Unity chạy cả tree theo độ dài trung
    /// bình có trọng số nên lúc đi chậm / tăng / giảm tốc clip đi chậm hẳn lại so với thân. Thêm tham số LocoSpeed làm hệ
    /// số tốc độ của 2 state đó để NPCLocomotion bù.
    /// </summary>
    public static void AddLocoSpeed(AnimatorController ctrl)
    {
        if (!ctrl.parameters.Any(p => p.name == LocoSpeedParam))
            ctrl.AddParameter(new AnimatorControllerParameter { name = LocoSpeedParam, type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
        foreach (ChildAnimatorState cs in ctrl.layers[0].stateMachine.states)
        {
            if (Array.IndexOf(LocoSpeedStates, cs.state.name) < 0) continue;
            cs.state.speedParameterActive = true;
            cs.state.speedParameter = LocoSpeedParam;
            EditorUtility.SetDirty(cs.state);
        }
    }

    private static BlendTree LocomotionTree(AnimatorController ctrl) =>
        ctrl.layers[0].stateMachine.states.Select(s => s.state).FirstOrDefault(s => s.name == "Locomotion")?.motion as BlendTree;

    /// <summary>
    /// Clip đi (ô (0, 1) của Locomotion) có hướng thân gốc (RootQ) lệch mà không bake: root motion tắt nên cả người bị xoay
    /// chéo, bước chân đi lệch so với GameObject; NPCLocomotion quay thân bù (TravelYaw) rồi tới nơi phải xoay lại tại chỗ ->
    /// chân trượt. Bake Into Pose, Based Upon Original: chân bước thẳng, hông vẫn giữ tư thế gốc.
    /// </summary>
    public static void BakeWalkRotation(AnimatorController ctrl)
    {
        BlendTree tree = LocomotionTree(ctrl);
        if (tree == null) return;
        foreach (ChildMotion c in tree.children)
        {
            if (c.position != Vector2.up || c.motion is not AnimationClip walk) continue;
            AnimationClipSettings s = AnimationUtility.GetAnimationClipSettings(walk);
            s.loopBlendOrientation = true;
            s.keepOriginalOrientation = true;
            s.orientationOffsetY = 0f;
            AnimationUtility.SetAnimationClipSettings(walk, s);
            EditorUtility.SetDirty(walk);
        }
    }

    /// <summary>
    /// Tâm (0, 0) của Locomotion là clip đứng dài 7.5 s. Blend tree đồng bộ thời gian mọi clip con nên trộn với clip đi thì
    /// clip đứng bị tua nhanh nhiều lần (lắc chân). Thay bằng tư thế đứng TĨNH (frame đầu của clip đứng) dài đúng bằng clip đi.
    /// </summary>
    public static void UseStaticLocoIdle(AnimatorController ctrl)
    {
        BlendTree tree = LocomotionTree(ctrl);
        if (tree == null) return;
        ChildMotion[] children = tree.children;
        int centre = Array.FindIndex(children, c => c.position == Vector2.zero);
        AnimationClip walk = children.Select(c => c.motion).OfType<AnimationClip>().FirstOrDefault(m => children.Any(c => c.motion == m && c.position == Vector2.up));
        if (centre < 0 || walk == null || children[centre].motion is not AnimationClip idle) return;
        if (idle.name.EndsWith("_LocoIdle")) return; // đã thay
        string path = $"{Path.GetDirectoryName(AssetDatabase.GetAssetPath(idle))?.Replace('\\', '/')}/{idle.name}_LocoIdle.anim";
        AnimationClip still = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        bool created = still == null;
        if (created) still = new AnimationClip();
        still.ClearCurves();
        still.frameRate = idle.frameRate;
        float len = walk.length;
        foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(idle))
        {
            float v = AnimationUtility.GetEditorCurve(idle, b).Evaluate(0f);
            AnimationUtility.SetEditorCurve(still, b, new AnimationCurve(new Keyframe(0f, v), new Keyframe(len, v)));
        }
        AnimationClipSettings s = AnimationUtility.GetAnimationClipSettings(idle);
        s.startTime = 0f;
        s.stopTime = len;
        s.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(still, s);
        if (created) AssetDatabase.CreateAsset(still, path);
        EditorUtility.SetDirty(still);
        children[centre].motion = still;
        tree.children = children;
        EditorUtility.SetDirty(tree);
    }
}
