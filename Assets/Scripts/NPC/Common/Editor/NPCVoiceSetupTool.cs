using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Giọng nói (menu Tools/VR SWAT/Voice).
/// - Câu thoại (chữ + clip từng giọng): Assets/Prefabs/Voice Line/Voice *.asset.
/// - Clip: Assets/Audios/Voice/&lt;Vai&gt;/&lt;Giọng&gt;/&lt;key&gt;[_số], rồi chuột phải asset > Find Clips By File Name.
/// - Cách nói (ưu tiên, cooldown, loại câu → sự kiện, danh sách giọng): các bộ giọng NPCVoiceSet trong Assets/Audios/NPC.
/// - Không dùng text-to-speech, không dùng file âm thanh gốc của SWAT 4. Giọng chưa có clip cho câu nào thì im ở câu đó.
/// Menu:
///  1. Setup Voice Sets   : tạo bộ giọng NPC nếu thiếu, bổ sung loại câu mặc định còn thiếu.
///  2. Assign To Prefabs  : gắn CharacterVoice (AudioSource "Voice" ở xương đầu) + NPCStun + NPCHearing vào prefab.
///  Validate Voice Lines  : kiểm map sự kiện và liệt kê câu còn thiếu clip theo từng giọng.
/// </summary>
public static class NPCVoiceSetupTool
{
    private const string Root = "Assets/Audios/NPC";
    private const string LinesRoot = "Assets/Prefabs/Voice Line";
    public const string EnemyVoice = Root + "/Enemy_Voice.asset";
    public const string TeammateVoice = Root + "/Teammate_Voice.asset";
    public const string HostageVoice = Root + "/Hostage_Voice.asset";
    public const string PlayerVoiceSet = Root + "/Resources/Player_Voice.asset";
    private const string TeammatePrefab = "Assets/Prefabs/NPC/Teammate.prefab";
    private const string EnemyPrefab = "Assets/Prefabs/NPC/Enemy.prefab";
    private const string HostagePrefab = "Assets/Prefabs/NPC/Hostage.prefab";

    private static readonly (string path, VoiceRole role, string lines, string[] voices)[] Sets =
    {
        (EnemyVoice, VoiceRole.Suspect, "Voice Suspect", new[] { "SuspectA", "SuspectB", "SuspectC", "SuspectD", "SuspectE" }),
        (TeammateVoice, VoiceRole.Officer, "Voice Officer", new[] { "Alpha", "Bravo" }),
        (HostageVoice, VoiceRole.Civilian, "Voice Hostage", new[] { "HostageA", "HostageB", "HostageC" }),
        (PlayerVoiceSet, VoiceRole.Player, "Voice Player", new[] { "Lead" }),
    };

    [MenuItem("Tools/VR SWAT/Voice/Build All")]
    public static void BuildAll()
    {
        SetupVoiceSets();
        AssignToPrefabs();
    }

    // ---------------- 1. Bộ giọng ----------------

    [MenuItem("Tools/VR SWAT/Voice/1. Setup Voice Sets")]
    public static void SetupVoiceSets()
    {
        foreach (var s in Sets)
        {
            var set = AssetDatabase.LoadAssetAtPath<NPCVoiceSet>(s.path);
            if (set == null)
            {
                EnsureFolder(Path.GetDirectoryName(s.path)!.Replace('\\', '/'));
                set = ScriptableObject.CreateInstance<NPCVoiceSet>();
                set.Setup(s.role, AssetDatabase.LoadAssetAtPath<VRSwat.VoiceLines>($"{LinesRoot}/{s.lines}.asset"), s.voices);
                AssetDatabase.CreateAsset(set, s.path);
                Debug.Log($"[Voice] Tạo {s.path}");
            }
            set.EnsureDefaultEntries();
            EditorUtility.SetDirty(set);
        }
        AssetDatabase.SaveAssets();
    }

    // ---------------- 2. Prefab ----------------

    [MenuItem("Tools/VR SWAT/Voice/2. Assign To Prefabs")]
    public static void AssignToPrefabs()
    {
        EditPrefab(TeammatePrefab, root =>
        {
            CharacterVoice voice = SetupVoice(root, AssetDatabase.LoadAssetAtPath<NPCVoiceSet>(TeammateVoice));
            if (root.TryGetComponent(out Teammate teammate))
            {
                var so = new SerializedObject(teammate);
                so.FindProperty("_npcVoice").objectReferenceValue = voice;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            var stun = new SerializedObject(GetOrAdd<NPCStun>(root));
            stun.FindProperty("_resistance").floatValue = 0.6f;
            stun.ApplyModifiedPropertiesWithoutUndo();
            GetOrAdd<NPCHearing>(root);
        });

        EditPrefab(EnemyPrefab, root =>
        {
            SetupVoice(root, AssetDatabase.LoadAssetAtPath<NPCVoiceSet>(EnemyVoice));
            GetOrAdd<NPCStun>(root);
            GetOrAdd<NPCHearing>(root);
        });

        EditPrefab(HostagePrefab, root =>
        {
            SetupVoice(root, AssetDatabase.LoadAssetAtPath<NPCVoiceSet>(HostageVoice));
            GetOrAdd<NPCStun>(root);
            GetOrAdd<NPCHearing>(root);
        });
    }

    /// <summary>CharacterVoice + AudioSource 3D "Voice" ở xương đầu (âm phát ra từ miệng). Không đổi bộ giọng đã gán.</summary>
    private static CharacterVoice SetupVoice(GameObject root, NPCVoiceSet set)
    {
        CharacterVoice voice = GetOrAdd<CharacterVoice>(root);
        var so = new SerializedObject(voice);
        if (so.FindProperty("_source").objectReferenceValue == null)
        {
            Animator animator = root.GetComponentInChildren<Animator>();
            Transform head = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
            Transform parent = head != null ? head : root.transform;
            Transform existing = parent.Find("Voice");
            GameObject voiceGo = existing != null ? existing.gameObject : new GameObject("Voice");
            voiceGo.transform.SetParent(parent, false);
            AudioSource source = GetOrAdd<AudioSource>(voiceGo);
            source.playOnAwake = false;
            so.FindProperty("_source").objectReferenceValue = source;
        }
        if (so.FindProperty("_voiceSet").objectReferenceValue == null) so.FindProperty("_voiceSet").objectReferenceValue = set;
        so.ApplyModifiedPropertiesWithoutUndo();
        if (set == null) Debug.LogWarning($"[Voice] {root.name}: chưa có bộ giọng, chạy '1. Setup Voice Sets' trước.");
        return voice;
    }

    // ---------------- Tiện ích ----------------

    private static void EditPrefab(string path, System.Action<GameObject> edit)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
        {
            Debug.LogWarning($"[Voice] Không tìm thấy {path}.");
            return;
        }
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            edit(root);
            PrefabUtility.SaveAsPrefabAsset(root, path);
            Debug.Log($"[Voice] Đã setup {path}");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static T GetOrAdd<T>(GameObject go) where T : Component =>
        go.TryGetComponent(out T c) ? c : go.AddComponent<T>();

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
        if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
