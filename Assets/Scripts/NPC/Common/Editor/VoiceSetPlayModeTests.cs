using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: Voice.Sets — Enemy / Teammate / Hostage dùng đúng bộ giọng (Enemy_Voice / Teammate_Voice /
/// Hostage_Voice), mọi clip nằm trong thư mục chung Audios/NPC/Clips, câu có clip thì phát được, câu trống thì im.
/// </summary>
[InitializeOnLoad]
public static class VoiceSetPlayModeTests
{
    static VoiceSetPlayModeTests() => T.Register("Voice.Sets", Test, 60f, true);

    [MenuItem("Tools/VR SWAT/Tests/Voice - Voice Sets")]
    private static void Run() => T.Run("Voice.Sets");

    private static IEnumerator<float> Test()
    {
        List<Teammate> mates = T.ShowTeammates();
        Vector3 anchor = mates.Count > 0 ? mates[0].transform.position : Camera.main.transform.position;
        T.MovePlayerAway(anchor, 45f);
        var subjects = new List<(string label, GameObject go, string set)>();
        if (mates.Count > 0) subjects.Add(("Teammate", mates[0].gameObject, NPCVoiceSetupTool.TeammateVoice));
        foreach ((string label, string prefab, string set) in new[]
                 {
                     ("Enemy", "Assets/Prefabs/NPC/Enemy.prefab", NPCVoiceSetupTool.EnemyVoice),
                     ("Hostage", "Assets/Prefabs/NPC/Hostage.prefab", NPCVoiceSetupTool.HostageVoice),
                 })
        {
            NavMesh.SamplePosition(anchor + Random.insideUnitSphere * 10f, out NavMeshHit hit, 10f, NavMesh.AllAreas);
            GameObject go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(prefab), hit.position, Quaternion.identity);
            subjects.Add((label, go, set));
        }
        yield return 1f;

        foreach ((string label, GameObject go, string setPath) in subjects)
        {
            NPCVoice voice = go.GetComponent<NPCVoice>();
            if (!T.Check(voice != null && voice.VoiceSet != null, $"{label}: có NPCVoice + bộ giọng")) continue;
            T.Check(AssetDatabase.GetAssetPath(voice.VoiceSet) == setPath, $"{label}: dùng {System.IO.Path.GetFileName(setPath)} ({AssetDatabase.GetAssetPath(voice.VoiceSet)})");
            foreach (NPCVoiceSet.Entry e in voice.VoiceSet.Entries)
                foreach (AudioClip c in e.Clips.Where(c => c != null))
                    T.Check(AssetDatabase.GetAssetPath(c).StartsWith(NPCVoiceSetupTool.ClipsFolder + "/"), $"{label}.{e.Line}: clip {c.name} trong thư mục Clips");
            NPCVoiceSet.Entry withClip = voice.VoiceSet.Entries.FirstOrDefault(e => e.Clips.Any(c => c != null) && e.Line != NPCVoiceLine.Death);
            NPCVoiceSet.Entry empty = voice.VoiceSet.Entries.FirstOrDefault(e => !e.Clips.Any(c => c != null));
            if (withClip != null) T.Check(voice.Play(withClip.Line) && voice.IsSpeaking, $"{label}: câu {withClip.Line} (có clip) phát được");
            else T.Log($"   ({label}: chưa gán clip câu nào)");
            yield return 0.1f;
            if (empty != null) T.Check(!voice.Play(empty.Line), $"{label}: câu {empty.Line} (chưa có clip) thì im");
        }
        var names = voice_labels(subjects.Select(s => s.go.GetComponent<NPCVoice>()?.VoiceSet).Where(s => s != null));
        T.Log($"   (thông tin) {names}");
    }

    private static string voice_labels(IEnumerable<NPCVoiceSet> sets) =>
        string.Join(" | ", sets.Select(s => $"{s.name}: {s.Entries.Count(e => e.Clips.Any(c => c != null))}/{s.Entries.Count} câu có clip"));
}
