using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// Dựng chuỗi anim đầu hàng thật và anim lết gối khi đã bị còng cho Enemy và Hostage (thêm vào controller có sẵn, chạy
/// lại không tạo trùng).
///
/// Đầu hàng (trước đây: thả súng xong thì blend 0.6 s thẳng sang tư thế quỳ, người tụt xuống như trượt):
///   Enemy đứng : SurrenderStand (sDropWeapon1: thả súng, giơ tay)  -> SurrenderKneel (sComplyIncapacitated: quỳ xuống)
///                -> SurrenderHandsUp (complyRecoveryFB: thẳng người, giơ hai tay lên đầu) -> Comply.
///   Hostage    : Surrender (sComplyIncapacitated) -> SurrenderHandsUp -> Comply.
///   Pose cuối của mỗi clip trùng pose đầu của clip sau (đã đo từ xương), nên chỉ cần blend rất ngắn.
///
/// Đã bị còng, né đường (NPCCuffedMakeWay): Cuffed &lt;-&gt; CuffedMove (blend tree lết gối, tay sau lưng: cuffsMoveFWD /
///   BWD / LEFT / RIGHT) theo bool KneelMoving, hướng lết theo KneelX / KneelY (hệ trục của chính người bị còng).
///
/// Menu: Tools/VR SWAT/NPC/Setup Surrender + Kneel Move Anims. HostageSetupTool.BuildAnimator tự gọi lại phần Hostage.
/// </summary>
public static class NPCSurrenderAnimSetupTool
{
    private const string RefRoot = "Assets/Animation Clips/NPC/Reference/";
    private const string Injuries = RefRoot + "InjuriesAnim/SwatInjuries.fbx";
    private const string Kneel = RefRoot + "MovementAnimation/Female.fbx";

    private const string EnemyController = "Assets/Animators/NPC/Enemy.controller";
    private const string HostageController = "Assets/Animators/NPC/Hostage.controller";
    private const string EnemyClips = "Assets/Animation Clips/NPC/Enemy";
    private const string HostageClips = "Assets/Animation Clips/NPC/Hostage";

    public const string KneelMovingParam = "KneelMoving";
    public const string KneelXParam = "KneelX";
    public const string KneelYParam = "KneelY";
    public const string KneelSpeedParam = "KneelSpeed";

    private static readonly string[] KneelMoves = { "cuffsMoveFWD", "cuffsMoveBWD", "cuffsMoveLEFT", "cuffsMoveRIGHT" };
    private static readonly string[] HitSides = { "Front", "Back", "Left", "Right" };

    [MenuItem("Tools/VR SWAT/NPC/Setup Surrender + Kneel Move Anims")]
    public static void SetupAll()
    {
        SetupEnemy();
        SetupHostage();
    }

    public static void SetupEnemy()
    {
        AnimationClip kneelDown = Extract(Injuries, "sComplyIncapacitated", EnemyClips + "/Injuries", false);
        AnimationClip handsUp = Extract(Injuries, "complyRecoveryFB", EnemyClips + "/Injuries", false);
        AnimationClip[] moves = KneelMoves.Select(n => Extract(Kneel, n, EnemyClips + "/Movement", true)).ToArray();

        var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(EnemyController);
        if (ac == null) { Debug.LogError($"[SurrenderAnim] Không tìm thấy {EnemyController}"); return; }
        AnimatorStateMachine sm = ac.layers[0].stateMachine;
        AnimatorState stand = Find(sm, "SurrenderStand"), comply = Find(sm, "Comply");
        if (stand == null || comply == null) { Debug.LogError("[SurrenderAnim] Enemy thiếu state SurrenderStand / Comply"); return; }

        AnimatorState kneel = GetOrAdd(sm, "SurrenderKneel", kneelDown, new Vector2(620, -470));
        AnimatorState raise = GetOrAdd(sm, "SurrenderHandsUp", handsUp, new Vector2(620, -540));
        Chain(stand, kneel, 0.2f);
        Chain(kneel, raise, 0.15f);
        Chain(raise, comply, 0.25f, 0.8f);
        foreach (AnimatorState s in new[] { kneel, raise })
        {
            foreach (string side in HitSides) Trigger(s, Find(sm, "ComplyHit" + side), "Hit" + side, 0.15f);
            Trigger(s, Find(sm, "ComplyFlinch"), "Flinch", 0.15f);
        }

        AnimatorState move = SetupKneelMove(ac, sm, moves, new Vector2(760, 170));
        SetupComplyMove(ac, sm);
        foreach (string side in HitSides) Trigger(move, Find(sm, "CuffedHit" + side), "Hit" + side, 0.1f);

        EditorUtility.SetDirty(ac);
        AssetDatabase.SaveAssets();
        Debug.Log($"[SurrenderAnim] Enemy: SurrenderStand -> SurrenderKneel -> SurrenderHandsUp -> Comply, Cuffed <-> CuffedMove ({EnemyController}).");
    }

    public static void SetupHostage()
    {
        AnimationClip handsUp = Extract(Injuries, "complyRecoveryFB", HostageClips + "/Surrender", false);
        AnimationClip[] moves = KneelMoves.Select(n => Extract(Kneel, n, HostageClips + "/Cuffed", true)).ToArray();

        var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(HostageController);
        if (ac == null) { Debug.LogError($"[SurrenderAnim] Không tìm thấy {HostageController}"); return; }
        AnimatorStateMachine sm = ac.layers[0].stateMachine;
        AnimatorState surrender = Find(sm, "Surrender"), comply = Find(sm, "Comply");
        if (surrender == null || comply == null) { Debug.LogError("[SurrenderAnim] Hostage thiếu state Surrender / Comply"); return; }

        AnimatorState raise = GetOrAdd(sm, "SurrenderHandsUp", handsUp, new Vector2(300, 270));
        Chain(surrender, raise, 0.15f);
        Chain(raise, comply, 0.25f, 0.8f);
        Trigger(raise, Find(sm, "ComplyFlinch"), "Flinch", 0.15f);

        SetupKneelMove(ac, sm, moves, new Vector2(300, 520));
        SetupComplyMove(ac, sm);

        EditorUtility.SetDirty(ac);
        AssetDatabase.SaveAssets();
        Debug.Log($"[SurrenderAnim] Hostage: Surrender -> SurrenderHandsUp -> Comply, Cuffed <-> CuffedMove ({HostageController}).");
    }

    // ---------- Lết gối khi bị còng ----------

    private static AnimatorState SetupKneelMove(AnimatorController ac, AnimatorStateMachine sm, AnimationClip[] moves, Vector2 pos)
    {
        AddParam(ac, KneelMovingParam, AnimatorControllerParameterType.Bool);
        AddParam(ac, KneelXParam, AnimatorControllerParameterType.Float);
        AddParam(ac, KneelYParam, AnimatorControllerParameterType.Float);
        AddParam(ac, KneelSpeedParam, AnimatorControllerParameterType.Float, 1f);

        AnimatorState cuffed = Find(sm, "Cuffed");
        AnimatorState move = Find(sm, "CuffedMove");
        if (move == null)
        {
            move = sm.AddState("CuffedMove", pos);
            move.writeDefaultValues = true;
        }
        // Nhịp lết (NPCCuffedMakeWay đặt): thân dời theo gối trụ nên lết nhanh / chậm chân vẫn không trượt.
        move.speed = 1f;
        move.speedParameterActive = true;
        move.speedParameter = KneelSpeedParam;
        var tree = move.motion as BlendTree;
        if (tree == null)
        {
            tree = new BlendTree { name = "CuffedMove", hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(tree, ac);
            move.motion = tree;
        }
        tree.blendType = BlendTreeType.FreeformDirectional2D;
        tree.blendParameter = KneelXParam;
        tree.blendParameterY = KneelYParam;
        tree.children = new ChildMotion[0];
        tree.AddChild(moves[0], Vector2.up);
        tree.AddChild(moves[1], Vector2.down);
        tree.AddChild(moves[2], Vector2.left);
        tree.AddChild(moves[3], Vector2.right);

        Condition(cuffed, move, KneelMovingParam, true, 0.2f);
        Condition(move, cuffed, KneelMovingParam, false, 0.25f);
        Trigger(move, Find(sm, "CuffedFlinch"), "Flinch", 0.1f);
        return move;
    }


    // ---------- Lết gối khi đầu hàng (chưa còng) ----------

    /// <summary>
    /// Đầu hàng (quỳ giơ tay, chưa còng) cũng lết gối tránh đường: Comply &lt;-&gt; ComplyMove theo KneelMoving, dùng chung
    /// blend tree lết gối của CuffedMove (chân); hai tay giơ giữ theo dáng Comply (NPCCuffedMakeWay chép lại sau Animator).
    /// Chỉ thêm state / transition, không tách lại clip (không đụng thiết lập độ cao của các clip đã chỉnh).
    /// </summary>
    [MenuItem("Tools/VR SWAT/NPC/Setup Surrender Kneel Move (ComplyMove)")]
    public static void SetupComplyMoveAll()
    {
        foreach (string path in new[] { EnemyController, HostageController })
        {
            var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (ac == null) { Debug.LogError($"[SurrenderAnim] Không tìm thấy {path}"); continue; }
            if (SetupComplyMove(ac, ac.layers[0].stateMachine) == null) continue;
            EditorUtility.SetDirty(ac);
            AssetDatabase.SaveAssets();
            Debug.Log($"[SurrenderAnim] Comply <-> ComplyMove ({path}).");
        }
    }

    private static AnimatorState SetupComplyMove(AnimatorController ac, AnimatorStateMachine sm)
    {
        AnimatorState comply = Find(sm, "Comply"), cuffedMove = Find(sm, "CuffedMove");
        if (comply == null || cuffedMove == null || cuffedMove.motion == null)
        {
            Debug.LogError($"[SurrenderAnim] {ac.name} thiếu state Comply / CuffedMove (chạy Setup Surrender + Kneel Move Anims trước).");
            return null;
        }
        AnimatorState move = Find(sm, "ComplyMove");
        if (move == null)
        {
            Vector3 at = sm.states.First(s => s.state == comply).position;
            move = sm.AddState("ComplyMove", at + new Vector3(0f, 70f, 0f));
            move.writeDefaultValues = true;
        }
        move.motion = cuffedMove.motion;
        move.speed = 1f;
        move.speedParameterActive = true;
        move.speedParameter = KneelSpeedParam;
        Condition(comply, move, KneelMovingParam, true, 0.2f);
        Condition(move, comply, KneelMovingParam, false, 0.25f);
        Trigger(move, Find(sm, "ComplyFlinch"), "Flinch", 0.1f);
        foreach (string side in HitSides) Trigger(move, Find(sm, "ComplyHit" + side), "Hit" + side, 0.1f);
        return move;
    }
    // ---------- Tiện ích ----------

    /// <summary>
    /// Tách clip khỏi FBX thành .anim. Bake Root Y (Original): runtime tắt root motion, không bake thì phần hạ người
    /// (quỳ xuống) bị bỏ, hông giữ độ cao lúc đứng. Clip lết gối bake cả XZ và hướng xoay (đứng tại chỗ, script dời thân).
    /// </summary>
    private static AnimationClip Extract(string fbx, string name, string folder, bool loop)
    {
        string path = folder + "/" + name + ".anim";
        AnimationClip src = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<AnimationClip>().FirstOrDefault(c => c.name == name);
        AnimationClip dst = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (src == null)
        {
            if (dst == null) Debug.LogError($"[SurrenderAnim] Không tìm thấy clip {name} trong {fbx}");
            return dst;
        }
        EnsureFolder(folder);
        bool create = dst == null;
        // Clip đã có: giữ cách tính / Offset độ cao gốc Y đã chỉnh cho chạm sàn đúng (test Anim.RootHeight), không ghi đè lại.
        AnimationClipSettings keep = create ? null : AnimationUtility.GetAnimationClipSettings(dst);
        if (create) dst = new AnimationClip();
        EditorUtility.CopySerialized(src, dst);
        dst.name = name;

        AnimationClipSettings s = AnimationUtility.GetAnimationClipSettings(dst);
        s.loopTime = loop;
        s.loopBlendPositionY = true;
        s.keepOriginalPositionY = true;
        if (keep != null && keep.loopBlendPositionY)
        {
            s.keepOriginalPositionY = keep.keepOriginalPositionY;
            s.heightFromFeet = keep.heightFromFeet;
            s.level = keep.level;
        }
        if (loop)
        {
            s.loopBlend = true;
            s.loopBlendPositionXZ = true;
            s.keepOriginalPositionXZ = true;
            s.loopBlendOrientation = true;
            s.keepOriginalOrientation = true;
        }
        AnimationUtility.SetAnimationClipSettings(dst, s);
        if (create) AssetDatabase.CreateAsset(dst, path);
        else EditorUtility.SetDirty(dst);
        return dst;
    }

    private static AnimatorState Find(AnimatorStateMachine sm, string name) =>
        sm.states.Select(s => s.state).FirstOrDefault(s => s.name == name);

    private static AnimatorState GetOrAdd(AnimatorStateMachine sm, string name, Motion motion, Vector2 pos)
    {
        AnimatorState s = Find(sm, name) ?? sm.AddState(name, pos);
        s.motion = motion;
        s.speed = 1f;
        s.writeDefaultValues = true;
        return s;
    }

    /// <summary>from chạy hết clip rồi sang to (bỏ transition exit-time cũ của from). exitTime null = vừa hết clip.</summary>
    private static void Chain(AnimatorState from, AnimatorState to, float duration, float? exitTime = null)
    {
        foreach (AnimatorStateTransition old in from.transitions.Where(t => t.hasExitTime && t.conditions.Length == 0).ToArray())
            from.RemoveTransition(old);
        float len = from.motion is AnimationClip c && c.length > 0f ? c.length : 1f;
        AnimatorStateTransition t = from.AddTransition(to);
        t.hasExitTime = true;
        t.exitTime = exitTime ?? Mathf.Clamp01(1f - duration / len);
        t.hasFixedDuration = true;
        t.duration = duration;
        // Trúng đạn / giật mình giữa lúc đang chuyển vẫn ngắt được.
        t.interruptionSource = TransitionInterruptionSource.SourceThenDestination;
    }

    private static void Trigger(AnimatorState from, AnimatorState to, string trigger, float duration)
    {
        if (from == null || to == null) return;
        if (from.transitions.Any(t => t.destinationState == to && t.conditions.Any(c => c.parameter == trigger))) return;
        AnimatorStateTransition tr = from.AddTransition(to);
        tr.AddCondition(AnimatorConditionMode.If, 0f, trigger);
        tr.hasExitTime = false;
        tr.hasFixedDuration = true;
        tr.duration = duration;
    }

    private static void Condition(AnimatorState from, AnimatorState to, string param, bool value, float duration)
    {
        if (from == null || to == null) return;
        if (from.transitions.Any(t => t.destinationState == to && t.conditions.Any(c => c.parameter == param))) return;
        AnimatorStateTransition tr = from.AddTransition(to);
        tr.AddCondition(value ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0f, param);
        tr.hasExitTime = false;
        tr.hasFixedDuration = true;
        tr.duration = duration;
    }

    private static void AddParam(AnimatorController ac, string name, AnimatorControllerParameterType type, float defaultFloat = 0f)
    {
        if (ac.parameters.Any(p => p.name == name)) return;
        ac.AddParameter(new AnimatorControllerParameter { name = name, type = type, defaultFloat = defaultFloat });
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
    }
}
