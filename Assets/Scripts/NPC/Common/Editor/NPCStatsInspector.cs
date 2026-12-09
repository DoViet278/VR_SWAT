using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Inspector chung cho component có trường "_stats" (ScriptableObject): NPC, NPCMorale, Teammate, Hostage.
/// - Ngoài Play, đã gán Stats: ẩn các trường trùng tên với Stats (giá trị thật lấy từ asset) và vẽ thông số của asset
///   ngay dưới ô Stats. Sửa ở đây là sửa asset, áp dụng cho MỌI NPC dùng asset đó.
/// - Chưa gán Stats: hiện đủ trường như cũ, kèm nút tạo asset từ giá trị hiện tại.
/// - Đang Play: hiện đủ trường (bản sao lúc chạy, có thể chỉnh thử riêng NPC này).
/// </summary>
public abstract class NPCStatsInspector<TStats> : Editor where TStats : ScriptableObject
{
    private const string StatsField = "_stats";

    private Editor _statsEditor;
    private bool _foldout = true;

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        SerializedProperty statsProp = serializedObject.FindProperty(StatsField);
        var stats = statsProp != null && !statsProp.hasMultipleDifferentValues ? statsProp.objectReferenceValue as TStats : null;
        HashSet<string> hidden = stats != null && !Application.isPlaying ? NPCStatsAssetTool.FieldNames(stats) : null;

        SerializedProperty it = serializedObject.GetIterator();
        for (bool enter = true; it.NextVisible(enter); enter = false)
        {
            if (it.propertyPath == "m_Script")
            {
                using (new EditorGUI.DisabledScope(true)) EditorGUILayout.PropertyField(it);
                continue;
            }
            if (hidden != null && hidden.Contains(it.name)) continue;
            EditorGUILayout.PropertyField(it, true);
            if (it.name == StatsField) DrawStatsBlock(statsProp, stats);
        }
        serializedObject.ApplyModifiedProperties();
    }

    private void DrawStatsBlock(SerializedProperty statsProp, TStats stats)
    {
        if (Application.isPlaying)
        {
            if (stats != null)
                EditorGUILayout.HelpBox($"Đang Play: các giá trị bên dưới là bản sao chép từ '{stats.name}' lúc vào màn. " +
                                        "Sửa ở đây chỉ đổi NPC này; sửa asset không đổi NPC đang chạy.", MessageType.None);
            return;
        }

        if (stats == null)
        {
            if (statsProp.hasMultipleDifferentValues || targets.Length != 1) return;
            EditorGUILayout.HelpBox("Chưa gán Stats: dùng giá trị Inspector bên dưới.", MessageType.Info);
            if (GUILayout.Button("Tạo Stats từ giá trị hiện tại"))
            {
                var component = (Component)target;
                TStats created = NPCStatsAssetTool.CreateFromComponent<TStats>(component, $"{component.gameObject.name}_{typeof(TStats).Name}");
                statsProp.objectReferenceValue = created;
                EditorGUIUtility.PingObject(created);
            }
            return;
        }

        _foldout = EditorGUILayout.Foldout(_foldout, $"Thông số trong '{stats.name}' (dùng chung, sửa = sửa cho mọi NPC dùng asset này)", true);
        if (!_foldout) return;
        CreateCachedEditor(stats, null, ref _statsEditor);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUI.indentLevel++;
        _statsEditor.OnInspectorGUI();
        EditorGUI.indentLevel--;
        EditorGUILayout.EndVertical();
        EditorGUILayout.Space();
    }

    private void OnDisable()
    {
        if (_statsEditor != null) DestroyImmediate(_statsEditor);
    }
}

[CustomEditor(typeof(NPC)), CanEditMultipleObjects]
public class NPCInspector : NPCStatsInspector<NPCStats> { }

[CustomEditor(typeof(NPCMorale)), CanEditMultipleObjects]
public class NPCMoraleInspector : NPCStatsInspector<NPCMoraleStats> { }

[CustomEditor(typeof(Teammate)), CanEditMultipleObjects]
public class TeammateInspector : NPCStatsInspector<TeammateStats> { }

[CustomEditor(typeof(Hostage)), CanEditMultipleObjects]
public class HostageInspector : NPCStatsInspector<HostageStats> { }
