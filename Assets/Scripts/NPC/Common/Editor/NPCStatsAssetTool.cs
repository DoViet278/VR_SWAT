using System.Collections.Generic;
using System.IO;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tạo các asset thông số NPC (ScriptableObject) trong Assets/Scriptable Objects/NPC từ giá trị đang có trên prefab,
/// rồi gán vào prefab. Giá trị chép theo TÊN TRƯỜNG (trường trong Stats trùng tên trường trên component).
///
/// NPC: các biến Blackboard đang ghi đè trên prefab (AttackRange, Damage, ViewDistance...) là giá trị đang có hiệu lực
/// (cách cũ: Blackboard ưu tiên hơn Inspector), nên được chép vào Stats thay cho giá trị Inspector.
/// Đồng đội: máu / giáp / hệ số sát thương của NPC lấy từ Teammate (Teammate vẫn ghi đè lúc vào màn), để hai asset khớp nhau.
/// Asset đã có thì giữ nguyên (không ghi đè chỉnh sửa của người dùng), chỉ gán lại.
/// </summary>
public static class NPCStatsAssetTool
{
    public const string Folder = "Assets/Scriptable Objects/NPC";

    private static readonly string[] Prefabs =
    {
        "Assets/Prefabs/NPC/Enemy.prefab",
        "Assets/Prefabs/NPC/Teammate.prefab",
        "Assets/Prefabs/NPC/Hostage.prefab",
    };

    // Biến Blackboard (float) -> trường của NPC / NPCStats.
    private static readonly (string variable, string field)[] BlackboardFloats =
    {
        (NPC.AttackRangeVar, "_attackRange"),
        (NPC.DamageVar, "_damage"),
        (NPC.ViewDistanceVar, "_viewDistance"),
        (NPC.ViewAngleVar, "_viewAngle"),
        (NPC.HideThresholdVar, "_hideThreshold"),
        (NPC.SearchRadiusVar, "_searchRadius"),
    };

    [MenuItem("Tools/VR SWAT/NPC/Create Stats Assets (ScriptableObject)")]
    public static void CreateAll()
    {
        foreach (string path in Prefabs)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
            {
                Debug.LogWarning($"[NPCStats] Không tìm thấy {path}.");
                continue;
            }
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                EnsureStats(root, Path.GetFileNameWithoutExtension(path));
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"[NPCStats] Xong: asset trong {Folder}, đã gán vào prefab NPC.");
    }

    /// <summary>Tạo (nếu chưa có) và gán Stats cho mọi component có Stats trên root. prefix: tên asset, vd. "Enemy".</summary>
    public static void EnsureStats(GameObject root, string prefix)
    {
        if (root.TryGetComponent(out NPC npc))
            Ensure<NPCStats>(npc, $"{prefix}_NPCStats", stats => FillNpcStats(stats, npc));
        if (root.TryGetComponent(out NPCMorale morale))
            Ensure<NPCMoraleStats>(morale, $"{prefix}_MoraleStats", null);
        if (root.TryGetComponent(out Teammate teammate))
            Ensure<TeammateStats>(teammate, $"{prefix}_TeammateStats", null);
        if (root.TryGetComponent(out Hostage hostage))
            Ensure<HostageStats>(hostage, $"{prefix}_HostageStats", null);
    }

    private static void Ensure<T>(Component component, string assetName, System.Action<SerializedObject> fill) where T : ScriptableObject
    {
        var so = new SerializedObject(component);
        SerializedProperty prop = so.FindProperty("_stats");
        if (prop.objectReferenceValue != null) return;

        string path = $"{Folder}/{assetName}.asset";
        var stats = AssetDatabase.LoadAssetAtPath<T>(path);
        if (stats == null)
        {
            stats = CreateFromComponent<T>(component, assetName);
            if (fill != null)
            {
                var sso = new SerializedObject(stats);
                fill(sso);
                sso.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(stats);
            }
            Debug.Log($"[NPCStats] Tạo {AssetDatabase.GetAssetPath(stats)} từ {component.GetType().Name} của '{component.gameObject.name}'.");
        }
        prop.objectReferenceValue = stats;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>Tạo asset T mới trong Folder, chép mọi trường trùng tên từ component.</summary>
    public static T CreateFromComponent<T>(Component component, string assetName) where T : ScriptableObject
    {
        EnsureFolder();
        T stats = ScriptableObject.CreateInstance<T>();
        var dst = new SerializedObject(stats);
        var src = new SerializedObject(component);
        foreach (string field in FieldNames(stats))
        {
            SerializedProperty from = src.FindProperty(field);
            SerializedProperty to = dst.FindProperty(field);
            if (from != null && to != null && from.propertyType == to.propertyType) dst.CopyFromSerializedProperty(from);
        }
        dst.ApplyModifiedPropertiesWithoutUndo();
        string path = AssetDatabase.GenerateUniqueAssetPath($"{Folder}/{assetName}.asset");
        AssetDatabase.CreateAsset(stats, path);
        AssetDatabase.SaveAssets();
        return stats;
    }

    /// <summary>Tên các trường (cấp ngoài cùng) của một Stats asset.</summary>
    public static HashSet<string> FieldNames(ScriptableObject stats)
    {
        var names = new HashSet<string>();
        SerializedProperty it = new SerializedObject(stats).GetIterator();
        for (bool enter = true; it.NextVisible(enter); enter = false)
            if (it.propertyPath != "m_Script") names.Add(it.name);
        return names;
    }

    private static void FillNpcStats(SerializedObject stats, NPC npc)
    {
        // Blackboard đang ghi đè (> 0 / chuỗi khác rỗng) là giá trị NPC thực sự dùng theo cách cũ.
        // Ngoài Play, agent chưa khởi tạo nên GetVariable không dùng được: đọc thẳng dữ liệu serialize của agent.
        if (npc.TryGetComponent(out BehaviorGraphAgent agent))
        {
            Dictionary<string, SerializedProperty> vars = SerializedBlackboard(agent);
            foreach ((string variable, string field) in BlackboardFloats)
                if (vars.TryGetValue(variable, out SerializedProperty v) && v.propertyType == SerializedPropertyType.Float && v.floatValue > 0f)
                    stats.FindProperty(field).floatValue = v.floatValue;
            if (vars.TryGetValue(NPC.CoverTagVar, out SerializedProperty tag) && tag.propertyType == SerializedPropertyType.String
                && !string.IsNullOrEmpty(tag.stringValue))
                stats.FindProperty("_coverTag").stringValue = tag.stringValue;
        }

        // Đồng đội: Teammate đặt máu / giáp / hệ số sát thương cho NPC lúc vào màn.
        if (npc.TryGetComponent(out Teammate teammate))
        {
            var t = new SerializedObject(teammate);
            stats.FindProperty("_maxHealth").floatValue = t.FindProperty("_maxHealth").floatValue;
            stats.FindProperty("_bodyArmor").floatValue = t.FindProperty("_bodyArmor").floatValue;
            stats.FindProperty("_helmet").floatValue = t.FindProperty("_helmet").floatValue;
            stats.FindProperty("_damageTakenScale").floatValue = t.FindProperty("_damageScale").floatValue;
        }
    }

    /// <summary>Biến Blackboard đã lưu trên agent (tên -> thuộc tính m_Value), đọc từ managed reference đã serialize.</summary>
    private static Dictionary<string, SerializedProperty> SerializedBlackboard(BehaviorGraphAgent agent)
    {
        var vars = new Dictionary<string, SerializedProperty>();
        var so = new SerializedObject(agent);
        SerializedProperty it = so.GetIterator();
        while (it.Next(true))
        {
            if (it.name != "Name" || it.propertyType != SerializedPropertyType.String) continue;
            string valuePath = it.propertyPath.Substring(0, it.propertyPath.Length - "Name".Length) + "m_Value";
            SerializedProperty value = so.FindProperty(valuePath);
            if (value != null && !vars.ContainsKey(it.stringValue)) vars[it.stringValue] = value;
        }
        return vars;
    }

    private static void EnsureFolder()
    {
        if (AssetDatabase.IsValidFolder(Folder)) return;
        string parent = Path.GetDirectoryName(Folder).Replace('\\', '/');
        if (!AssetDatabase.IsValidFolder(parent)) AssetDatabase.CreateFolder("Assets", Path.GetFileName(parent));
        AssetDatabase.CreateFolder(parent, Path.GetFileName(Folder));
    }
}
