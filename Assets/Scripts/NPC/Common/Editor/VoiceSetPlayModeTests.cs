using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRSwat;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: Voice.Sets — 4 bộ giọng map được mọi loại câu vào Voice Lines, prefab dùng đúng bộ giọng, mỗi NPC
/// một giọng riêng, giọng thiếu clip thì im (không mượn giọng khác).
/// </summary>
[InitializeOnLoad]
public static class VoiceSetPlayModeTests
{
    static VoiceSetPlayModeTests() => T.Register("Voice.Sets", Test, 60f, true);

    [MenuItem("Tools/VR SWAT/Tests/Voice - Voice Sets")]
    private static void Run() => T.Run("Voice.Sets");

    private static IEnumerator<float> Test()
    {
        foreach (string path in new[]
                 {
                     NPCVoiceSetupTool.TeammateVoice, NPCVoiceSetupTool.EnemyVoice,
                     NPCVoiceSetupTool.HostageVoice, NPCVoiceSetupTool.PlayerVoiceSet,
                 })
        {
            var set = AssetDatabase.LoadAssetAtPath<NPCVoiceSet>(path);
            if (!T.Check(set != null && set.Lines != null, $"{path}: có bộ giọng + Voice Lines")) continue;
            List<string> problems = VoiceLinesValidator.Problems(set).ToList();
            T.Check(problems.Count == 0, $"{set.name}: cấu hình đúng {string.Join(" | ", problems)}");
        }

        foreach ((string prefab, string set) in new[]
                 {
                     ("Assets/Prefabs/NPC/Teammate.prefab", NPCVoiceSetupTool.TeammateVoice),
                     ("Assets/Prefabs/NPC/Enemy.prefab", NPCVoiceSetupTool.EnemyVoice),
                     ("Assets/Prefabs/NPC/Hostage.prefab", NPCVoiceSetupTool.HostageVoice),
                 })
        {
            CharacterVoice voice = AssetDatabase.LoadAssetAtPath<GameObject>(prefab).GetComponent<CharacterVoice>();
            T.Check(voice != null && AssetDatabase.GetAssetPath(voice.VoiceSet) == set, $"{prefab}: dùng {set}");
        }

        // Dữ liệu giả: một sự kiện có 2 câu; giọng A thu cả hai, giọng B chỉ thu câu thứ hai, giọng C chưa thu.
        AudioClip[] clips = AssetDatabase.FindAssets("t:AudioClip", new[] { VoiceLines.VoiceRoot })
            .Take(3).Select(g => AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(g))).ToArray();
        if (!T.Check(clips.Length == 3, "Có ít nhất 3 clip trong Audios/Voice để test")) yield break;
        var lines = ScriptableObject.CreateInstance<VoiceLines>();
        lines.name = "TestLines";
        lines.lines = new[]
        {
            Line("t1_AnnouncedFlee", ("A", clips[0])),
            Line("t2_AnnouncedFlee", ("A", clips[1]), ("B", clips[2])),
        };
        var testSet = ScriptableObject.CreateInstance<NPCVoiceSet>();
        testSet.Setup(VoiceRole.Suspect, lines, "A", "B");

        CharacterVoice first = Spawn(testSet), second = Spawn(testSet);
        yield return 0.2f;
        T.Check(first.Voice != second.Voice, $"2 NPC cùng vai nhận 2 giọng khác nhau ({first.Voice}, {second.Voice})");

        first.Voice = "A";
        second.Voice = "B";
        T.Check(first.Play(VoiceLine.Flee) && (first.Source.clip == clips[0] || first.Source.clip == clips[1]), "Giọng A phát clip của A");
        T.Check(second.Play(VoiceLine.Flee) && second.Source.clip == clips[2], "Giọng B chỉ phát câu B có clip");

        CharacterVoice silent = Spawn(testSet);
        silent.Voice = "C";
        T.Check(!silent.Play(VoiceLine.Flee) && !silent.IsSpeaking, "Giọng chưa có clip thì im, không mượn giọng khác");

        T.Check(!first.Play(VoiceLine.Death), "Chưa có clip chết: không phát");
        T.Check(!first.IsSpeaking && !first.Play(VoiceLine.Flee), "Chết rồi thì im hẳn");

        foreach (CharacterVoice v in new[] { first, second, silent }) Object.Destroy(v.gameObject);

        // Phản ứng theo sự kiện: 2 nghi phạm gần nhau, cảnh sát gục thì chỉ MỘT người nói.
        var reactLines = ScriptableObject.CreateInstance<VoiceLines>();
        reactLines.lines = new[] { Line("t_ReactedDownOfficer", ("A", clips[0])) };
        var reactSet = ScriptableObject.CreateInstance<NPCVoiceSet>();
        reactSet.Setup(VoiceRole.Suspect, reactLines, "A");
        var prefabEnemy = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NPC/Enemy.prefab");
        Vector3 anchor = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
        T.ShowTeammates();
        UnityEngine.AI.NavMesh.SamplePosition(anchor, out UnityEngine.AI.NavMeshHit spot, 20f, UnityEngine.AI.NavMesh.AllAreas);
        GameObject e1 = Object.Instantiate(prefabEnemy, spot.position, Quaternion.identity);
        GameObject e2 = Object.Instantiate(prefabEnemy, spot.position + Vector3.right, Quaternion.identity);
        yield return 0.5f;
        foreach (GameObject e in new[] { e1, e2 })
        {
            CharacterVoice v = e.GetComponent<CharacterVoice>();
            v.Stop();
            v.VoiceSet = reactSet;
        }
        VoiceReactions.Chance = 1f;
        VoiceReactions.ResetCooldowns();
        VoiceReactions.CopDown(spot.position);
        int speaking = new[] { e1, e2 }.Count(e => e.GetComponent<CharacterVoice>().IsSpeaking);
        T.Check(speaking == 1, $"Cảnh sát gục: đúng 1 nghi phạm nói ({speaking})");
        VoiceReactions.Chance = 0.5f;
        Object.Destroy(e1);
        Object.Destroy(e2);

        PlayerVoice.Say(VoiceLine.ShoutCompliance);
        CharacterVoice player = PlayerVoice.Current;
        T.Check(player != null && player.Voice == "Lead" && Mathf.Approximately(player.Source.spatialBlend, 0f), "Người chơi: giọng Lead, âm 2D");
    }

    private static CharacterVoice Spawn(NPCVoiceSet set)
    {
        var go = new GameObject("NPCTest_Voice");
        var voice = go.AddComponent<CharacterVoice>();
        voice.VoiceSet = set;
        return voice;
    }

    private static VoiceLines.Line Line(string key, params (string voice, AudioClip clip)[] voices) => new()
    {
        key = key,
        voices = voices.Select(v => new VoiceLines.VoiceClips { voice = v.voice, clips = new[] { v.clip } }).ToArray(),
    };
}
