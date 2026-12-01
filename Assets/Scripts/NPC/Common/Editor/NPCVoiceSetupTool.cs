using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Giọng nói NPC (menu Tools/VR SWAT/Voice). Cách dùng: GÁN TAY.
/// - Mọi file âm thanh của NPC nằm chung MỘT thư mục: Assets/Audios/NPC/Clips (thả file mới vào đây).
/// - Mỗi loại NPC một bộ giọng (ScriptableObject NPCVoiceSet), mở asset rồi kéo clip vào ô Clips của từng câu (Lines):
///       Assets/Audios/NPC/Enemy_Voice.asset     (Suspect: Spotted, Taunt, Hurt, Death...)
///       Assets/Audios/NPC/Teammate_Voice.asset  (Officer: Ack, Moving, Room Clear, Contact...)
///       Assets/Audios/NPC/Hostage_Voice.asset   (Civilian: Help, Scared, Comply, Cuffed...)
///   Câu nào để trống thì NPC im lặng ở câu đó (đồng đội vẫn hiện phụ đề).
/// Menu:
///  1. Setup Voice Sets   : tạo 3 bộ giọng nếu thiếu, bổ sung câu mặc định còn thiếu của từng vai (giữ clip đã gán).
///     Lần đầu: chuyển bộ giọng cũ (Enemy_Male_A / Teammate_Alpha / Hostage_Male) thành 3 bộ trên (giữ clip, giữ liên kết
///     prefab), xóa bộ giọng cũ trống không ai dùng, dồn mọi clip về thư mục Clips, xóa thư mục rỗng.
///  2. Assign To Prefabs  : gắn NPCVoice (AudioSource "Voice" ở xương đầu) + NPCStun + NPCHearing vào prefab, gán bộ giọng.
/// Chạy lại được nhiều lần: không ghi đè clip đã gán.
/// Clip giọng nói: file thu âm thật (không dùng text-to-speech), không dùng file âm thanh gốc của SWAT 4.
/// </summary>
public static class NPCVoiceSetupTool
{
    private const string Root = "Assets/Audios/NPC";
    public const string ClipsFolder = Root + "/Clips";
    public const string EnemyVoice = Root + "/Enemy_Voice.asset";
    public const string TeammateVoice = Root + "/Teammate_Voice.asset";
    public const string HostageVoice = Root + "/Hostage_Voice.asset";
    private const string TeammatePrefab = "Assets/Prefabs/NPC/Teammate.prefab";
    private const string EnemyPrefab = "Assets/Prefabs/NPC/Enemy.prefab";
    private const string HostagePrefab = "Assets/Prefabs/NPC/Hostage.prefab";

    private static readonly (string path, VoiceRole role, VoiceGender gender, string legacy)[] Sets =
    {
        (EnemyVoice, VoiceRole.Suspect, VoiceGender.Male, Root + "/Enemy/Enemy_Male_A_Voice.asset"),
        (TeammateVoice, VoiceRole.Officer, VoiceGender.Male, Root + "/Teammate/Teammate_Alpha_Voice.asset"),
        (HostageVoice, VoiceRole.Civilian, VoiceGender.Male, Root + "/Hostage/Hostage_Male_Voice.asset"),
    };

    /// <summary>Bộ giọng cũ không ai dùng (trống): xóa khi chuyển sang 3 bộ giọng.</summary>
    private static readonly string[] UnusedLegacy =
    {
        Root + "/Enemy/Enemy_Male_B_Voice.asset",
        Root + "/Teammate/Teammate_Bravo_Voice.asset",
        Root + "/Hostage/Hostage_Female_Voice.asset",
    };

    [MenuItem("Tools/VR SWAT/Voice/Build All")]
    public static void BuildAll()
    {
        SetupVoiceSets();
        AssignToPrefabs();
    }

    // ---------------- 1. Bộ giọng + thư mục clip ----------------

    [MenuItem("Tools/VR SWAT/Voice/1. Setup Voice Sets")]
    public static void SetupVoiceSets()
    {
        EnsureFolder(ClipsFolder);
        foreach (var s in Sets)
        {
            var set = AssetDatabase.LoadAssetAtPath<NPCVoiceSet>(s.path);
            if (set == null && AssetDatabase.LoadAssetAtPath<NPCVoiceSet>(s.legacy) != null)
            {
                string err = AssetDatabase.MoveAsset(s.legacy, s.path); // giữ GUID: prefab vẫn trỏ đúng, clip giữ nguyên
                if (!string.IsNullOrEmpty(err)) Debug.LogError($"[Voice] Không chuyển được {s.legacy}: {err}");
                else Debug.Log($"[Voice] {s.legacy} -> {s.path}");
                set = AssetDatabase.LoadAssetAtPath<NPCVoiceSet>(s.path);
            }
            if (set == null)
            {
                set = ScriptableObject.CreateInstance<NPCVoiceSet>();
                set.Setup(s.role, s.gender, 1f);
                AssetDatabase.CreateAsset(set, s.path);
                Debug.Log($"[Voice] Tạo {s.path}");
            }
            set.EnsureDefaultEntries();
            EditorUtility.SetDirty(set);
        }
        foreach (string path in UnusedLegacy)
        {
            var old = AssetDatabase.LoadAssetAtPath<NPCVoiceSet>(path);
            if (old == null) continue;
            if (old.HasAnyClip) { Debug.LogWarning($"[Voice] Giữ {path}: đã có clip được gán."); continue; }
            AssetDatabase.DeleteAsset(path);
            Debug.Log($"[Voice] Xóa bộ giọng trống không dùng {path}");
        }
        MoveClipsToOneFolder();
        DeleteEmptyFolders(Root);
        AssetDatabase.SaveAssets();
    }

    /// <summary>Dồn mọi AudioClip dưới Assets/Audios/NPC về thư mục Clips (giữ GUID: các ô đã gán vẫn đúng).</summary>
    private static void MoveClipsToOneFolder()
    {
        int moved = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:AudioClip", new[] { Root }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetDirectoryName(path)!.Replace('\\', '/') == ClipsFolder) continue;
            string target = AssetDatabase.GenerateUniqueAssetPath($"{ClipsFolder}/{Path.GetFileName(path)}");
            string err = AssetDatabase.MoveAsset(path, target);
            if (string.IsNullOrEmpty(err)) moved++;
            else Debug.LogError($"[Voice] Không chuyển được {path}: {err}");
        }
        if (moved > 0) Debug.Log($"[Voice] Dồn {moved} clip về {ClipsFolder}.");
    }

    /// <summary>Xóa thư mục rỗng (không còn asset nào) dưới folder, trừ thư mục Clips.</summary>
    private static void DeleteEmptyFolders(string folder)
    {
        foreach (string sub in AssetDatabase.GetSubFolders(folder)) DeleteEmptyFolders(sub);
        if (folder == Root || folder == ClipsFolder) return;
        if (AssetDatabase.FindAssets("", new[] { folder }).Length == 0 && AssetDatabase.GetSubFolders(folder).Length == 0)
            AssetDatabase.DeleteAsset(folder);
    }

    // ---------------- 2. Prefab ----------------

    [MenuItem("Tools/VR SWAT/Voice/2. Assign To Prefabs")]
    public static void AssignToPrefabs()
    {
        EditPrefab(TeammatePrefab, root =>
        {
            NPCVoice voice = SetupVoice(root, AssetDatabase.LoadAssetAtPath<NPCVoiceSet>(TeammateVoice));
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

    /// <summary>NPCVoice + AudioSource 3D "Voice" ở xương đầu (âm phát ra từ miệng). Không đổi bộ giọng đã gán.</summary>
    private static NPCVoice SetupVoice(GameObject root, NPCVoiceSet set)
    {
        NPCVoice voice = GetOrAdd<NPCVoice>(root);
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
