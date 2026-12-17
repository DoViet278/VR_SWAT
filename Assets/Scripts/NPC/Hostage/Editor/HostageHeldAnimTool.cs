using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// Anim con tin bị khống chế (menu Tools/VR SWAT/Hostage/5. Setup Held Anim). Chạy lại được nhiều lần.
/// 1. Clip Animation Clips/NPC/Hostage/Held/HostageHeld.anim (loop 2 s), ghép từ clip có sẵn (không cần clip mới):
///    - thân, chân, gốc: khung đầu của sStand1 (đứng thẳng, để con tin thành "lá chắn người" trước nghi phạm);
///    - hai tay, bàn tay, ngón: khung cuối của sDropWeapon1 (nghi phạm thả súng giơ tay) = đứng giơ hai tay;
///    - thêm: cúi đầu nhẹ, thở (ngực phập phồng 0.5 Hz), tay run (7 Hz) cho thấy đang sợ.
/// 2. Hostage.controller: bool Held, state Held; Any State -> Held khi Held (và chưa Surrendered), Held -> Locomotion
///    khi hết Held. Hostage.cs bật / tắt Held theo IsHeld.
/// BuildAnimator của HostageSetupTool dựng lại controller từ đầu nên Build All gọi lại bước này ở cuối.
/// </summary>
public static class HostageHeldAnimTool
{
    private const string ControllerPath = "Assets/Animators/NPC/Hostage.controller";
    private const string StandPath = "Assets/Animation Clips/NPC/Hostage/Idle/sStand1.anim";
    private const string HandsUpPath = "Assets/Animation Clips/NPC/Enemy/Action/sDropWeapon1.anim";
    private const string Folder = "Assets/Animation Clips/NPC/Hostage/Held";
    private const string ClipPath = Folder + "/HostageHeld.anim";
    private const string Param = "Held";
    private const string StateName = "Held";

    private const float Length = 2f;
    private const float Fps = 30f;
    private const float BreathHz = 0.5f; // 1 nhịp / 2 s: lặp khít
    private const float BreathAmp = 0.025f;
    private const float TrembleHz = 7f; // 14 nhịp / 2 s: lặp khít
    private const float TrembleAmp = 0.012f;
    private const float HeadDown = -0.12f;

    [MenuItem("Tools/VR SWAT/Hostage/5. Setup Held Anim")]
    public static void Setup()
    {
        AnimationClip clip = BuildClip();
        if (clip == null) return;
        SetupController(clip);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Hostage] Held anim: {ClipPath} + state {StateName} trong {ControllerPath}");
    }

    // ---------------- Clip ----------------

    private static bool IsArm(string p) =>
        p.Contains("Arm") || p.Contains("Forearm") || p.Contains("Shoulder") || p.StartsWith("LeftHand") || p.StartsWith("RightHand")
        || p.StartsWith("Left Hand") || p.StartsWith("Right Hand");

    private static AnimationClip BuildClip()
    {
        var stand = AssetDatabase.LoadAssetAtPath<AnimationClip>(StandPath);
        var hands = AssetDatabase.LoadAssetAtPath<AnimationClip>(HandsUpPath);
        if (stand == null || hands == null)
        {
            Debug.LogError($"[Hostage] Thiếu clip nguồn: {StandPath} / {HandsUpPath}");
            return null;
        }

        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Animation Clips/NPC/Hostage", "Held");
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath);
        if (clip == null)
        {
            clip = new AnimationClip { name = "HostageHeld" };
            AssetDatabase.CreateAsset(clip, ClipPath);
        }
        clip.ClearCurves();
        clip.frameRate = Fps;

        float handsEnd = hands.length;
        var handBindings = AnimationUtility.GetCurveBindings(hands).Where(b => b.type == typeof(Animator)).ToDictionary(b => b.propertyName);
        foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(stand))
        {
            if (b.type != typeof(Animator)) continue; // bỏ curve camera (m_FocusDistance...) của file gốc
            string p = b.propertyName;
            bool arm = IsArm(p) && handBindings.ContainsKey(p);
            float baseValue = arm
                ? AnimationUtility.GetEditorCurve(hands, handBindings[p]).Evaluate(handsEnd)
                : AnimationUtility.GetEditorCurve(stand, b).Evaluate(0f);

            float breath = 0f, tremble = 0f, offset = 0f;
            if (p == "Spine Front-Back" || p == "Chest Front-Back" || p == "UpperChest Front-Back") breath = BreathAmp;
            if (p == "Left Shoulder Down-Up" || p == "Right Shoulder Down-Up") breath = BreathAmp * 0.6f;
            if (p == "Left Arm Down-Up" || p == "Right Arm Down-Up" || p == "Left Forearm Stretch" || p == "Right Forearm Stretch"
                || p == "Left Hand Down-Up" || p == "Right Hand Down-Up") tremble = TrembleAmp;
            if (p == "Head Nod Down-Up" || p == "Neck Nod Down-Up") offset = HeadDown * (p.StartsWith("Head") ? 1f : 0.5f);

            AnimationCurve curve;
            if (breath == 0f && tremble == 0f)
            {
                curve = AnimationCurve.Constant(0f, Length, baseValue + offset);
            }
            else
            {
                curve = new AnimationCurve();
                int frames = Mathf.RoundToInt(Length * Fps);
                float phase = p.StartsWith("Right") ? 1.3f : 0f; // hai tay run lệch nhịp
                for (int i = 0; i <= frames; i++)
                {
                    float t = i / Fps;
                    float v = baseValue + offset
                              + breath * Mathf.Sin(2f * Mathf.PI * BreathHz * t)
                              + tremble * Mathf.Sin(2f * Mathf.PI * TrembleHz * t + phase);
                    curve.AddKey(new Keyframe(t, v));
                }
                for (int i = 0; i < curve.length; i++) AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
            }
            AnimationUtility.SetEditorCurve(clip, b, curve);
        }

        AnimationClipSettings s = AnimationUtility.GetAnimationClipSettings(clip);
        s.loopTime = true;
        s.loopBlend = true;
        s.loopBlendOrientation = true;
        s.loopBlendPositionY = true;
        s.loopBlendPositionXZ = true;
        s.keepOriginalOrientation = true;
        s.keepOriginalPositionY = true;
        s.keepOriginalPositionXZ = true;
        AnimationUtility.SetAnimationClipSettings(clip, s);
        EditorUtility.SetDirty(clip);
        return clip;
    }

    // ---------------- Controller ----------------

    private static void SetupController(AnimationClip clip)
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (ctrl == null)
        {
            Debug.LogError($"[Hostage] Không tìm thấy {ControllerPath}");
            return;
        }
        if (ctrl.parameters.All(p => p.name != Param)) ctrl.AddParameter(Param, AnimatorControllerParameterType.Bool);

        AnimatorStateMachine sm = ctrl.layers[0].stateMachine;
        AnimatorState locomotion = sm.states.Select(c => c.state).FirstOrDefault(s => s.name == "Locomotion");
        AnimatorState held = sm.states.Select(c => c.state).FirstOrDefault(s => s.name == StateName)
                             ?? sm.AddState(StateName, new Vector3(600f, -140f, 0f));
        held.motion = clip;
        held.writeDefaultValues = locomotion != null ? locomotion.writeDefaultValues : true;

        foreach (AnimatorStateTransition t in sm.anyStateTransitions.Where(t => t.destinationState == held).ToArray())
            sm.RemoveAnyStateTransition(t);
        AnimatorStateTransition into = sm.AddAnyStateTransition(held);
        into.AddCondition(AnimatorConditionMode.If, 0f, Param);
        into.AddCondition(AnimatorConditionMode.IfNot, 0f, "Surrendered");
        into.hasExitTime = false;
        into.duration = 0.35f;
        into.canTransitionToSelf = false;

        foreach (AnimatorStateTransition t in held.transitions.ToArray()) held.RemoveTransition(t);
        if (locomotion != null)
        {
            AnimatorStateTransition back = held.AddTransition(locomotion);
            back.AddCondition(AnimatorConditionMode.IfNot, 0f, Param);
            back.hasExitTime = false;
            back.duration = 0.4f;
        }

        // Held ưu tiên sau Surrender / Cuffed / chết (Any State xét theo thứ tự danh sách): dời xuống cuối.
        AnimatorStateTransition[] any = sm.anyStateTransitions;
        sm.anyStateTransitions = any.Where(t => t.destinationState != held).Concat(any.Where(t => t.destinationState == held)).ToArray();
        EditorUtility.SetDirty(ctrl);
        EditorUtility.SetDirty(sm);
    }
}
