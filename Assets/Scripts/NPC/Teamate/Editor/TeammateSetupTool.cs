using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Behavior;
using Unity.Behavior.GraphFramework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Dựng đồng đội AI (menu Tools/VR SWAT/Teammate), mọi thứ nằm trong các folder Teammate:
///  1. Copy Animation Clips   : clip của Animators/NPC/Enemy.controller -> Animation Clips/NPC/Teammate (giữ thư mục con).
///  2. Build Animator         : Animators/NPC/Teammate.controller = bản sao Enemy.controller dùng clip trong folder Teammate.
///  3. Build Behavior Graph   : Behaviour Graphs/NPC/Teammate.asset (TeammateGraph: Selector ưu tiên).
///  4. Setup Prefab           : Prefabs/NPC/Teammate.prefab (phe Police, 300 máu, Teammate, vô hạn băng, flashbang, graph).
/// "Build All" chạy cả 4 bước. Chạy lại được nhiều lần (ghi đè kết quả cũ, giữ GUID của asset).
/// "Add SquadController To Scene": thêm object Squad vào scene đang mở (chạy tay khi cần).
/// </summary>
public static class TeammateSetupTool
{
    private const string EnemyController = "Assets/Animators/NPC/Enemy.controller";
    private const string EnemyClipRoot = "Assets/Animation Clips/NPC/Enemy";
    private const string ClipRoot = "Assets/Animation Clips/NPC/Teammate";
    private const string ControllerPath = "Assets/Animators/NPC/Teammate.controller";
    private const string GraphPath = "Assets/Behaviour Graphs/NPC/Teammate.asset";
    private const string PrefabPath = "Assets/Prefabs/NPC/Teammate.prefab";
    private const string FlashbangPrefabPath = "Assets/Prefabs/FlashGrenade.prefab";

    [MenuItem("Tools/VR SWAT/Teammate/Build All")]
    public static void BuildAll()
    {
        BuildAnimator();
        BuildGraph();
        SetupPrefab();
        Debug.Log("[Teammate] Build All xong.");
    }

    // ---------------- 1 + 2. Clips + Animator ----------------

    /// <summary>Copy mọi clip Enemy.controller dùng sang folder Teammate. Trả map GUID cũ -> GUID mới.</summary>
    [MenuItem("Tools/VR SWAT/Teammate/1. Copy Animation Clips")]
    public static Dictionary<string, string> CopyClips()
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(EnemyController);
        if (ctrl == null) throw new Exception($"[Teammate] Không tìm thấy {EnemyController}");

        var map = new Dictionary<string, string>();
        foreach (AnimationClip clip in ctrl.animationClips.Distinct())
        {
            string src = AssetDatabase.GetAssetPath(clip);
            if (string.IsNullOrEmpty(src) || !src.EndsWith(".anim")) continue; // clip nằm trong FBX: giữ nguyên tham chiếu
            string rel = src.StartsWith(EnemyClipRoot + "/") ? src.Substring(EnemyClipRoot.Length + 1) : Path.GetFileName(src);
            string dst = ClipRoot + "/" + rel;
            EnsureFolder(Path.GetDirectoryName(dst).Replace('\\', '/'));
            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(dst) == null && !AssetDatabase.CopyAsset(src, dst))
            {
                Debug.LogError($"[Teammate] Không copy được {src} -> {dst}");
                continue;
            }
            map[AssetDatabase.AssetPathToGUID(src)] = AssetDatabase.AssetPathToGUID(dst);
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"[Teammate] {map.Count} clip trong {ClipRoot}");
        return map;
    }

    /// <summary>Teammate.controller = Enemy.controller (cùng state, layer, transition) nhưng trỏ tới clip trong folder Teammate.</summary>
    [MenuItem("Tools/VR SWAT/Teammate/2. Build Animator Controller")]
    public static void BuildAnimator()
    {
        Dictionary<string, string> map = CopyClips();
        if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath) == null)
            AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);

        // Chép YAML của Enemy.controller (file .meta của Teammate.controller giữ nguyên nên prefab vẫn trỏ đúng).
        string yaml = File.ReadAllText(EnemyController);
        foreach (var kv in map) yaml = yaml.Replace("guid: " + kv.Key, "guid: " + kv.Value);
        yaml = yaml.Replace("m_Name: Enemy\n", "m_Name: Teammate\n");
        File.WriteAllText(ControllerPath, yaml);
        AssetDatabase.ImportAsset(ControllerPath, ImportAssetOptions.ForceUpdate);
        Debug.Log($"[Teammate] Đã dựng {ControllerPath} từ {EnemyController}");
        FixLocomotion();
    }

    private const string UpperBodyMaskPath = "Assets/Animators/NPC/Teammate_UpperBody.mask";
    private const string LocoSpeedParam = "LocoSpeed";
    private static readonly string[] LocoSpeedStates = { "Locomotion", "Crouch" };

    /// <summary>
    /// Chống trượt chân cho Teammate.controller (bản chép của Enemy.controller):
    /// - Layer UpperBody (Override, weight 1) chưa có Avatar Mask nên lúc giơ súng (Aiming: Move To còn cách đích dưới
    ///   3 m, Hold Aim...) / bắn / thay đạn nó đè cả CHÂN: chân đứng cứng trong tư thế ngắm trong khi thân vẫn đi.
    ///   Gán mask chỉ thân trên (thân, đầu, tay, ngón, IK tay; không Root, không chân, không Foot IK).
    /// - Blend tree Locomotion / Crouch trộn clip đứng 7.5 s với clip đi 0.83 s: Unity chạy cả tree theo độ dài trung bình
    ///   có trọng số nên lúc tăng / giảm tốc clip đi chậm hẳn (blend 0.6: 24 % tốc độ thật). Thêm tham số float LocoSpeed làm
    ///   hệ số tốc độ của 2 state đó; NPCLocomotion.UpdateLocoSpeed đặt hệ số bù mỗi frame.
    /// </summary>
    [MenuItem("Tools/VR SWAT/Teammate/2b. Fix Locomotion (Upper Body Mask + LocoSpeed)")]
    public static void FixLocomotion()
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (ctrl == null) { Debug.LogError($"[Teammate] Không tìm thấy {ControllerPath}"); return; }

        var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(UpperBodyMaskPath);
        if (mask == null)
        {
            mask = new AvatarMask();
            AssetDatabase.CreateAsset(mask, UpperBodyMaskPath);
        }
        for (var p = AvatarMaskBodyPart.Root; p < AvatarMaskBodyPart.LastBodyPart; p++)
        {
            bool upper = p is AvatarMaskBodyPart.Body or AvatarMaskBodyPart.Head or AvatarMaskBodyPart.LeftArm
                or AvatarMaskBodyPart.RightArm or AvatarMaskBodyPart.LeftFingers or AvatarMaskBodyPart.RightFingers
                or AvatarMaskBodyPart.LeftHandIK or AvatarMaskBodyPart.RightHandIK;
            mask.SetHumanoidBodyPartActive(p, upper);
        }
        EditorUtility.SetDirty(mask);

        if (!ctrl.parameters.Any(p => p.name == LocoSpeedParam))
            ctrl.AddParameter(new AnimatorControllerParameter { name = LocoSpeedParam, type = AnimatorControllerParameterType.Float, defaultFloat = 1f });

        AnimatorControllerLayer[] layers = ctrl.layers;
        for (int i = 0; i < layers.Length; i++)
        {
            if (layers[i].name == "UpperBody") layers[i].avatarMask = mask;
            if (i != 0) continue;
            foreach (ChildAnimatorState cs in layers[i].stateMachine.states)
            {
                if (Array.IndexOf(LocoSpeedStates, cs.state.name) < 0) continue;
                cs.state.speedParameterActive = true;
                cs.state.speedParameter = LocoSpeedParam;
                EditorUtility.SetDirty(cs.state);
            }
        }
        ctrl.layers = layers; // layers trả về bản sao: phải gán lại mới lưu
        FixWalkRootRotation(ctrl);
        UseStaticLocoIdle(ctrl);
        FixCrouchHeight(ctrl);
        EditorUtility.SetDirty(ctrl);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Teammate] {ControllerPath}: UpperBody dùng {UpperBodyMaskPath}, {LocoSpeedParam} cho {string.Join(", ", LocoSpeedStates)}, " +
                  "clip đi bake hướng gốc, tâm Locomotion = tư thế đứng tĩnh");
    }

    /// <summary>
    /// Clip của state Crouch (sCrouch.001, cWalkFWD_stealth) để Root Transform Position (Y) "Based Upon: Original", không
    /// bake: root motion tắt nên hông đặt theo độ cao gốc của clip, ngồi xuống (vd. lúc còng tay) cả người lơ lửng ~0.37 m.
    /// Bake Into Pose, Based Upon: Feet -> bàn chân luôn chạm mặt gốc GameObject.
    /// </summary>
    private static void FixCrouchHeight(AnimatorController ctrl)
    {
        AnimatorState crouch = ctrl.layers[0].stateMachine.states.Select(s => s.state).FirstOrDefault(s => s.name == "Crouch");
        if (crouch?.motion is not BlendTree tree) return;
        foreach (AnimationClip clip in tree.children.Select(c => c.motion).OfType<AnimationClip>().Distinct())
        {
            AnimationClipSettings s = AnimationUtility.GetAnimationClipSettings(clip);
            s.loopBlendPositionY = true;
            s.keepOriginalPositionY = false;
            s.heightFromFeet = true;
            s.level = 0f;
            AnimationUtility.SetAnimationClipSettings(clip, s);
            EditorUtility.SetDirty(clip);
        }
    }

    private static BlendTree LocomotionTree(AnimatorController ctrl) =>
        ctrl.layers[0].stateMachine.states.Select(s => s.state).FirstOrDefault(s => s.name == "Locomotion")?.motion as BlendTree;

    /// <summary>
    /// Clip đi (ô (0, 1) của Locomotion) có hướng thân gốc (RootQ) lệch ~29° mà không bake: root motion tắt nên cả người
    /// bị xoay chéo, bước chân đi lệch 27° so với GameObject; NPCLocomotion quay thân bù (TravelYaw) rồi tới nơi phải xoay
    /// lại tại chỗ -> chân trượt. Bake Into Pose, Based Upon Original: chân bước thẳng, hông vẫn giữ tư thế cầm súng.
    /// </summary>
    private static void FixWalkRootRotation(AnimatorController ctrl)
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
    /// Tâm (0, 0) của Locomotion là clip đứng sStackUpLowReadyM4A1 dài 7.5 s. Blend tree đồng bộ thời gian mọi clip con
    /// nên trộn với clip đi 0.83 s thì clip đứng bị tua nhanh nhiều lần (lắc chân) còn clip đi bị chậm lại: lúc giảm tốc /
    /// dừng bàn chân trượt. Thay bằng tư thế đứng TĨNH (frame đầu của clip đứng) dài đúng bằng clip đi.
    /// </summary>
    private static void UseStaticLocoIdle(AnimatorController ctrl)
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

    // ---------------- 3. Behavior Graph ----------------

    [MenuItem("Tools/VR SWAT/Teammate/3. Build Behavior Graph")]
    public static void BuildGraph()
    {
        var graph = AssetDatabase.LoadAssetAtPath<BehaviorAuthoringGraph>(GraphPath);
        if (graph == null) { Debug.LogError($"[Teammate] Không tìm thấy {GraphPath}"); return; }

        foreach (NodeModel n in graph.Nodes.ToList())
            if (!(n is StartNodeModel) && graph.Nodes.Contains(n)) graph.DeleteNode(n);
        StartNodeModel start = graph.Nodes.OfType<StartNodeModel>().FirstOrDefault()
                               ?? (StartNodeModel)CreateNode(graph, typeof(Start), Vector2.zero);
        start.Position = Vector2.zero;
        start.Repeat = true;

        // Biến NPC đọc / ghi (NPC.SyncWithBlackboard) + biến lệnh của Teammate.
        Var<GameObject>(graph, "Self");
        Var<GameObject>(graph, NPC.TargetVar);
        // Health > 0 ngay từ đầu: graph có thể chạy trước NPC.Start (lúc NPC ghi máu thật), Health = 0 thì IsDead -> Die.
        ((TypedVariableModel<float>)Var<float>(graph, NPC.HealthVar)).m_Value = 300f;
        Var<List<GameObject>>(graph, NPC.WayPointsVar);
        foreach (string f in new[] { NPC.AttackRangeVar, NPC.DamageVar, NPC.ViewDistanceVar, NPC.ViewAngleVar, NPC.HideThresholdVar, NPC.SearchRadiusVar })
            Var<float>(graph, f);
        Var<string>(graph, NPC.CoverTagVar);
        Var<TeammateOrder>(graph, Teammate.OrderTypeVar);
        Var<Vector3>(graph, Teammate.OrderPosVar);
        Var<Vector3>(graph, Teammate.OrderLookVar);
        Var<GameObject>(graph, Teammate.OrderDoorVar);
        Var<int>(graph, Teammate.OrderIdVar);
        Var<GameObject>(graph, Teammate.GuardTargetVar);
        Var<GameObject>(graph, Teammate.OrderTargetVar);

        NodeModel selector = CreateNode(graph, typeof(SelectorComposite), new Vector2(0, 140));
        Connect(graph, start, selector);

        // Thứ tự ưu tiên trái -> phải (Selector thử theo vị trí X).
        var branches = new (Type condition, Type[] actions)[]
        {
            (typeof(IsDeadCondition), new[] { typeof(DieAction) }),
            (typeof(TeammateHasEnemyTargetCondition), new[] { typeof(TeammateEngageAction) }),
            (typeof(TeammateHasGuardTargetCondition), new[] { typeof(TeammateGuardSuspectAction) }),
            (typeof(OrderIsFollowCondition), new[] { typeof(TeammateFollowPlayerAction) }),
            (typeof(OrderIsMoveToCondition), new[] { typeof(TeammateMoveToOrderAction), typeof(TeammateReportDoneAction) }),
            (typeof(OrderIsHoldAimCondition), new[] { typeof(TeammateHoldAimAction) }),
            (typeof(OrderIsOpenDoorCondition), new[] { typeof(TeammateOpenDoorAction), typeof(TeammateReportDoneAction) }),
            (typeof(OrderIsBreachDoorCondition), new[] { typeof(TeammateBreachDoorAction), typeof(TeammateReportDoneAction) }),
            (typeof(OrderIsThrowFlashCondition), new[] { typeof(TeammateThrowFlashAction), typeof(TeammateReportDoneAction) }),
            (typeof(OrderIsClearRoomCondition), new[] { typeof(TeammateClearRoomAction), typeof(TeammateReportDoneAction) }),
            (typeof(OrderIsRestrainCondition), new[] { typeof(TeammateRestrainAction), typeof(TeammateReportDoneAction) }),
        };

        const float spacing = 420f;
        float x0 = -spacing * (branches.Length - 1) * 0.5f;
        for (int i = 0; i < branches.Length; i++)
        {
            float x = x0 + i * spacing;
            var guard = (ConditionalGuardNodeModel)CreateNode(graph, typeof(ConditionalGuardModifier), new Vector2(x, 300));
            AddCondition(graph, guard, branches[i].condition);
            Connect(graph, selector, guard);

            Type[] actions = branches[i].actions;
            NodeModel parent = guard;
            if (actions.Length > 1)
            {
                parent = CreateNode(graph, typeof(SequenceComposite), new Vector2(x, 460));
                Connect(graph, guard, parent);
            }
            float y = actions.Length > 1 ? 620 : 460;
            for (int k = 0; k < actions.Length; k++)
            {
                float ax = x + (k - (actions.Length - 1) * 0.5f) * 200f;
                NodeModel action = CreateNode(graph, actions[k], new Vector2(ax, y));
                LinkFields(graph, (BehaviorGraphNodeModel)action);
                Connect(graph, parent, action);
            }
        }

        graph.Blackboard.SetAssetDirty();
        EditorUtility.SetDirty(graph.Blackboard);
        EditorUtility.SetDirty(graph);
        graph.BuildRuntimeGraph(true);
        graph.SaveAsset();
        AssetDatabase.SaveAssets();
        Debug.Log($"[Teammate] Đã dựng Behavior Graph {GraphPath} ({graph.Nodes.Count} node)");
    }

    /// <summary>
    /// Xóa nhánh Mirror (Pass If "order is Mirror" + mọi node con) khỏi graph đang có, giữ nguyên các nhánh / bố cục
    /// đã chỉnh tay (không dựng lại cả graph).
    /// </summary>
    [MenuItem("Tools/VR SWAT/Teammate/Remove Mirror Branch")]
    public static void RemoveMirrorBranch()
    {
        var graph = AssetDatabase.LoadAssetAtPath<BehaviorAuthoringGraph>(GraphPath);
        if (graph == null) { Debug.LogError($"[Teammate] Không tìm thấy {GraphPath}"); return; }

        var guards = graph.Nodes.OfType<ConditionalGuardNodeModel>()
            .Where(g => g.ConditionModels.Any(c => (Type)c.ConditionType == typeof(OrderIsMirrorCondition))).ToList();
        var doomed = new HashSet<NodeModel>();
        var open = new Queue<NodeModel>(guards);
        while (open.Count > 0)
        {
            NodeModel n = open.Dequeue();
            if (!doomed.Add(n)) continue;
            foreach (PortModel p in n.OutgoingConnections)
                if (p.NodeModel != null) open.Enqueue(p.NodeModel);
        }
        // Node Mirror lạc (không nằm dưới guard) cũng xóa.
        foreach (NodeModel n in graph.Nodes)
            if (n is BehaviorGraphNodeModel b && (Type)b.NodeType == typeof(TeammateMirrorAction)) doomed.Add(n);

        int before = graph.Nodes.Count;
        foreach (NodeModel n in doomed)
            if (graph.Nodes.Contains(n)) graph.DeleteNode(n);

        EditorUtility.SetDirty(graph);
        graph.BuildRuntimeGraph(true);
        graph.SaveAsset();
        AssetDatabase.SaveAssets();
        Debug.Log($"[Teammate] Đã xóa nhánh Mirror: {guards.Count} guard, {before - graph.Nodes.Count} node ({graph.Nodes.Count} node còn lại).");
        string NameOf(NodeModel n) => n is BehaviorGraphNodeModel b ? (((Type)b.NodeType)?.Name ?? $"(type?) {b.NodeTypeID}") : n.GetType().Name;
        Debug.Log("[Teammate] Node còn lại: " + string.Join(", ", graph.Nodes.Select(NameOf).GroupBy(s => s).Select(g => $"{g.Key}×{g.Count()}")));
        foreach (NodeModel n in graph.Nodes)
            if (!(n is StartNodeModel) && !n.IncomingConnections.Any())
                Debug.LogWarning($"[Teammate] Node không có cha: {NameOf(n)}");
    }

    private static VariableModel Var<T>(BehaviorAuthoringGraph graph, string name)
    {
        VariableModel v = graph.Blackboard.Variables.FirstOrDefault(x => x.Name == name && x.Type == typeof(T));
        if (v != null) return v;
        v = new TypedVariableModel<T> { Name = name };
        graph.Blackboard.Variables.Add(v);
        return v;
    }

    private static NodeModel CreateNode(BehaviorAuthoringGraph graph, Type runtimeType, Vector2 position)
    {
        NodeInfo info = Unity.Behavior.NodeRegistry.GetInfo(runtimeType);
        if (info == null) throw new Exception($"[Teammate] NodeRegistry không có {runtimeType.Name}");
        return graph.CreateNode(info.ModelType, position, null, new object[] { info });
    }

    private static void Connect(BehaviorAuthoringGraph graph, NodeModel parent, NodeModel child)
    {
        // Node nạp từ asset (On Start) có thể chưa dựng lại cache port mặc định: lấy port đầu tiên.
        if (!parent.TryDefaultOutputPortModel(out PortModel output)) output = parent.OutputPortModels.FirstOrDefault();
        if (!child.TryDefaultInputPortModel(out PortModel input)) input = child.InputPortModels.FirstOrDefault();
        if (output == null || input == null)
            throw new Exception($"[Teammate] Không nối được {parent} -> {child}");
        graph.ConnectEdge(output, input);
    }

    private static void LinkFields(BehaviorAuthoringGraph graph, BehaviorGraphNodeModel node)
    {
        NodeInfo info = Unity.Behavior.NodeRegistry.GetInfoFromTypeID(node.NodeTypeID);
        foreach (VariableInfo v in info.Variables)
        {
            VariableModel bb = FindVariable(graph, v);
            if (bb != null) node.SetField(v.Name, bb, bb.Type);
        }
    }

    /// <summary>Biến Blackboard cùng tên và cùng kiểu giá trị với ô của node.</summary>
    private static VariableModel FindVariable(BehaviorAuthoringGraph graph, VariableInfo v)
    {
        Type t = v.Type;
        while (t != null && typeof(BlackboardVariable).IsAssignableFrom(t) && !(t.IsGenericType && t.GetGenericTypeDefinition() == typeof(BlackboardVariable<>)))
            t = t.BaseType;
        if (t != null && t.IsGenericType && t.GetGenericTypeDefinition() == typeof(BlackboardVariable<>))
            t = t.GetGenericArguments()[0];
        return graph.Blackboard.Variables.FirstOrDefault(x => x.Name == v.Name && x.Type == t);
    }

    private static void AddCondition(BehaviorAuthoringGraph graph, ConditionalGuardNodeModel guard, Type conditionType)
    {
        ConditionInfo info = ConditionUtility.GetInfoForConditionType(conditionType);
        var model = new ConditionModel(guard, (Condition)Activator.CreateInstance(conditionType), info);
        guard.ConditionModels.Add(model);
        foreach (VariableInfo v in info.Variables)
        {
            VariableModel bb = FindVariable(graph, v);
            if (bb != null) model.SetField(v.Name, bb, bb.Type);
        }
    }

    // ---------------- 4. Prefab ----------------

    [MenuItem("Tools/VR SWAT/Teammate/4. Setup Prefab")]
    public static void SetupPrefab()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            root.tag = NPCTags.Teammate; // nghi phạm nhận biết đồng đội bằng tag

            // Đồng đội không đầu hàng, không bị còng.
            foreach (var c in root.GetComponents<NPCCuffable>()) UnityEngine.Object.DestroyImmediate(c);
            foreach (var c in root.GetComponents<NPCMorale>()) UnityEngine.Object.DestroyImmediate(c);

            var animator = root.GetComponent<Animator>();
            animator.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            animator.applyRootMotion = false;

            var npc = new SerializedObject(root.GetComponent<NPC>());
            npc.FindProperty("_team").enumValueIndex = (int)Team.Police;
            npc.FindProperty("_maxHealth").floatValue = 300f;
            npc.FindProperty("_regenPerSecond").floatValue = 0f;
            npc.FindProperty("_damageTakenScale").floatValue = 0.5f;
            npc.FindProperty("_alertMemory").floatValue = 2f; // mất dấu nghi phạm 2 s thì thôi giao chiến
            npc.FindProperty("_target").objectReferenceValue = null;
            npc.ApplyModifiedPropertiesWithoutUndo();

            var voice = GetOrAdd<AudioSource>(root);
            voice.playOnAwake = false;
            voice.spatialBlend = 1f;
            voice.rolloffMode = AudioRolloffMode.Linear;
            voice.minDistance = 1f;
            voice.maxDistance = 25f;

            GetOrAdd<Teammate>(root);

            // Vô hạn băng đạn.
            NPCWeapon weapon = root.GetComponentInChildren<NPCWeapon>(true);
            if (weapon != null)
            {
                var w = new SerializedObject(weapon);
                w.FindProperty("_spareMagazines").intValue = -1;
                w.ApplyModifiedPropertiesWithoutUndo();
            }

            // Không ném bom, chỉ ném flashbang của người chơi (VRGrenade + Flashbang).
            NPCGrenadeThrower thrower = root.GetComponentInChildren<NPCGrenadeThrower>(true);
            if (thrower != null)
            {
                var g = new SerializedObject(thrower);
                g.FindProperty("_grenades").intValue = 0;
                var flash = AssetDatabase.LoadAssetAtPath<GameObject>(FlashbangPrefabPath);
                g.FindProperty("_flashbangPrefab").objectReferenceValue = flash != null ? flash.GetComponent<VRGrenade>() : null;
                g.FindProperty("_flashbangs").intValue = -1;
                g.ApplyModifiedPropertiesWithoutUndo();
                if (flash == null) Debug.LogWarning($"[Teammate] Không tìm thấy {FlashbangPrefabPath}, hãy gán Flashbang Prefab tay.");
            }

            var behavior = GetOrAdd<BehaviorGraphAgent>(root);
            var graph = AssetDatabase.LoadAssetAtPath<BehaviorAuthoringGraph>(GraphPath);
            if (graph != null) behavior.Graph = graph.BuildRuntimeGraph(false);

            var agent = GetOrAdd<NavMeshAgent>(root);
            agent.avoidancePriority = 40; // nhường đường cho nhau ít hơn địch (50)

            NPCStatsAssetTool.EnsureStats(root, "Teammate"); // thông số dùng chung (ScriptableObject)
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            EditorApplication.delayCall += AddBackHandcuff; // sau khi unload bản đang sửa
            Debug.Log($"[Teammate] Đã setup {PrefabPath}");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // ---------------- Còng dự phòng sau lưng ----------------

    private const string HandcuffWornPath = "Assets/Prefabs/HandcuffWorn.prefab";
    public const string BackHandcuffName = "BackHandcuff";

    /// <summary>
    /// Gắn model còng (HandcuffWorn: chỉ có mesh, không vật lý / không cầm được) áp vào thắt lưng sau của đồng đội,
    /// làm con của xương Hips nên đi theo mọi anim. Chạy lại thì đặt lại, không nhân đôi.
    /// </summary>
    [MenuItem("Tools/VR SWAT/Teammate/4b. Add Back Handcuff")]
    public static void AddBackHandcuff()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            Animator animator = root.GetComponentInChildren<Animator>();
            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Transform old = hips.Find(BackHandcuffName);
            if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);

            float height = hips.position.y + 0.07f; // ngang thắt lưng
            float backZ = BackSurface(root, height);

            var holder = new GameObject(BackHandcuffName) { layer = root.layer }.transform;
            var cuffs = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(HandcuffWornPath));
            // Mesh lệch khỏi gốc prefab: dời để tâm mesh nằm đúng holder.
            cuffs.transform.position = Vector3.zero;
            cuffs.transform.rotation = Quaternion.identity;
            Renderer[] renderers = cuffs.GetComponentsInChildren<Renderer>();
            Bounds b = renderers[0].bounds;
            foreach (Renderer r in renderers) b.Encapsulate(r.bounds);
            cuffs.transform.SetParent(holder, false);
            cuffs.transform.localPosition = -b.center;

            // Còng nằm ngang (mặt phẳng XZ, dày theo Y): dựng đứng áp vào lưng, nhìn ra phía sau.
            Vector3 local = new(0f, height - root.transform.position.y, backZ - b.size.y * 0.5f);
            holder.SetPositionAndRotation(root.transform.TransformPoint(local),
                root.transform.rotation * Quaternion.Euler(90f, 0f, 0f));
            holder.SetParent(hips, true);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Debug.Log($"[Teammate] Đã gắn còng sau lưng (cao {height:0.00} m, mặt lưng z = {backZ:0.00}).");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    /// <summary>z (local của gốc) của mặt lưng ở độ cao height, đo trên mesh thân quanh cột sống.</summary>
    private static float BackSurface(GameObject root, float height)
    {
        float back = float.PositiveInfinity;
        var mesh = new Mesh();
        foreach (SkinnedMeshRenderer body in root.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            body.BakeMesh(mesh, true);
            Matrix4x4 toWorld = Matrix4x4.TRS(body.transform.position, body.transform.rotation, Vector3.one);
            foreach (Vector3 vertex in mesh.vertices)
            {
                Vector3 p = root.transform.InverseTransformPoint(toWorld.MultiplyPoint3x4(vertex));
                if (Mathf.Abs(p.x) < 0.14f && Mathf.Abs(p.y - (height - root.transform.position.y)) < 0.07f) back = Mathf.Min(back, p.z);
            }
        }
        UnityEngine.Object.DestroyImmediate(mesh);
        return float.IsPositiveInfinity(back) ? -0.15f : back;
    }

    // ---------------- Kiểm tra ----------------

    /// <summary>In ra Console tình trạng controller / graph / prefab của đồng đội.</summary>
    [MenuItem("Tools/VR SWAT/Teammate/Check Setup")]
    public static string CheckSetup()
    {
        var sb = new System.Text.StringBuilder("[Teammate] Check Setup\n");
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        string[] clips = ctrl != null ? ctrl.animationClips.Select(AssetDatabase.GetAssetPath).Distinct().ToArray() : new string[0];
        sb.AppendLine($"Animator: {(ctrl != null ? $"{ctrl.layers.Length} layer, {ctrl.parameters.Length} tham số, {clips.Length} clip ({clips.Count(p => !p.StartsWith(ClipRoot))} clip ngoài folder Teammate)" : "THIẾU")}");

        var graph = AssetDatabase.LoadAssetAtPath<BehaviorAuthoringGraph>(GraphPath);
        if (graph != null)
        {
            var names = graph.Nodes.OfType<BehaviorGraphNodeModel>()
                .Select(n => Unity.Behavior.NodeRegistry.GetInfoFromTypeID(n.NodeTypeID)?.Name ?? n.GetType().Name);
            var conditions = graph.Nodes.OfType<ConditionalGuardNodeModel>().SelectMany(g => g.ConditionModels).Select(c => c.ConditionType?.Type?.Name);
            sb.AppendLine($"Graph: {graph.Nodes.Count} node: {string.Join(", ", names)}");
            sb.AppendLine($"Conditions: {string.Join(", ", conditions)}");
            sb.AppendLine($"Blackboard: {string.Join(", ", graph.Blackboard.Variables.Select(v => v.Name + ":" + v.Type.Name))}");
        }
        else sb.AppendLine("Graph: THIẾU");

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab != null)
        {
            sb.AppendLine($"Prefab: {string.Join(", ", prefab.GetComponents<Component>().Select(c => c.GetType().Name))}");
            var agent = prefab.GetComponent<BehaviorGraphAgent>();
            sb.AppendLine($"Prefab graph: {(agent != null && agent.Graph != null ? AssetDatabase.GetAssetPath(agent.Graph) : "chưa gán")}");
            var npc = prefab.GetComponent<NPC>();
            sb.AppendLine($"NPC: phe {npc.Team}, {npc.MaxHealth} máu, nhận {npc.DamageTakenScale:P0} sát thương");
        }
        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    // ---------------- Scene ----------------

    [MenuItem("Tools/VR SWAT/Teammate/Add SquadController To Scene")]
    public static void AddSquadToScene()
    {
        SquadController squad = UnityEngine.Object.FindAnyObjectByType<SquadController>();
        if (squad == null)
        {
            squad = new GameObject("Squad").AddComponent<SquadController>();
            Undo.RegisterCreatedObjectUndo(squad.gameObject, "Add SquadController");
        }
        // Menu lệnh VR (giữ X / A) nằm trên XR Origin: dựng bằng Tools > VR SWAT > Teammate > Create Squad Command Menu.
        Selection.activeObject = squad.gameObject;
    }

    private static T GetOrAdd<T>(GameObject go) where T : Component =>
        go.TryGetComponent(out T c) ? c : go.AddComponent<T>();

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
