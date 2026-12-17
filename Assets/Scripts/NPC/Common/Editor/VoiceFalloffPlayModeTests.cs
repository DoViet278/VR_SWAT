using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: giọng NPC (Enemy / Teammate / Hostage) là âm 3D, càng lại gần càng to, ngoài Max Distance im hẳn.
/// Kiểm AudioSource của CharacterVoice: spatialBlend = 1, rolloff Custom, đường âm
/// lượng = 1 trong Min Distance, giảm dần, = 0 tại Max Distance. Con tin trong scene (bản đã chỉnh Max Distance) cũng kiểm.
/// Chạy: Tools/VR SWAT/Tests/Voice - Falloff, hoặc NPCPlayModeTests.Run("Voice.Falloff").
/// </summary>
[InitializeOnLoad]
public static class VoiceFalloffPlayModeTests
{
    static VoiceFalloffPlayModeTests() => T.Register("Voice.Falloff", Test, 30f, true);

    [MenuItem("Tools/VR SWAT/Tests/Voice - Falloff")]
    private static void Run() => T.Run("Voice.Falloff");

    private static IEnumerator<float> Test()
    {
        var subjects = new List<(string label, GameObject go)>();
        List<Teammate> mates = T.ShowTeammates();
        Vector3 anchor = mates.Count > 0 ? mates[0].transform.position : Camera.main != null ? Camera.main.transform.position : Vector3.zero;
        if (mates.Count > 0) subjects.Add(("Teammate (scene)", mates[0].gameObject));
        Hostage sceneHostage = T.FirstHostage();
        if (sceneHostage != null) subjects.Add(("Hostage (scene)", sceneHostage.gameObject));
        foreach ((string label, string prefab) in new[]
                 {
                     ("Enemy (prefab)", "Assets/Prefabs/NPC/Enemy.prefab"),
                     ("Hostage (prefab)", "Assets/Prefabs/NPC/Hostage.prefab"),
                     ("Teammate (prefab)", "Assets/Prefabs/NPC/Teammate.prefab"),
                 })
        {
            NavMesh.SamplePosition(anchor + Random.insideUnitSphere * 8f, out NavMeshHit hit, 10f, NavMesh.AllAreas);
            GameObject go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(prefab), hit.position, Quaternion.identity);
            go.name = "NPCTest_" + label;
            subjects.Add((label, go));
        }
        yield return 0.5f;

        foreach ((string label, GameObject go) in subjects)
        {
            CharacterVoice voice = go.GetComponent<CharacterVoice>();
            if (!T.Check(voice != null && voice.Source != null, $"{label}: có CharacterVoice + AudioSource")) continue;
            CheckSource($"{label} CharacterVoice", voice.Source, voice.MinDistance, voice.MaxDistance);
        }

        var player = new GameObject("NPCTest_PlayerVoice");
        CharacterVoice own = player.AddComponent<CharacterVoice>();
        own.Spatial = false;
        T.Check(Mathf.Approximately(own.Source.spatialBlend, 0f), "Người chơi (Spatial tắt): âm 2D");
        Object.Destroy(player);
    }

    private static void CheckSource(string label, AudioSource s, float min, float max)
    {
        T.Check(Mathf.Approximately(s.spatialBlend, 1f), $"{label}: âm 3D (spatialBlend {s.spatialBlend:0.##})");
        T.Check(s.rolloffMode == AudioRolloffMode.Custom && Mathf.Approximately(s.maxDistance, max),
            $"{label}: rolloff {s.rolloffMode}, Max Distance {s.maxDistance:0.#} (CharacterVoice {max:0.#})");
        AnimationCurve c = s.GetCustomCurve(AudioSourceCurveType.CustomRolloff);
        float Vol(float d) => c.Evaluate(Mathf.Clamp01(d / s.maxDistance));
        float atMin = Vol(min), mid = Vol((min + max) * 0.5f), nearMax = Vol(max * 0.95f), atMax = Vol(max), beyond = Vol(max * 3f);
        bool monotone = true;
        for (float d = min; d <= max; d += (max - min) / 40f)
            if (Vol(d + (max - min) / 40f) > Vol(d) + 1e-3f) monotone = false;
        T.Log($"   (thông tin) {label}: âm lượng @min {min:0.#} m = {atMin:0.00}, @giữa = {mid:0.00}, @95% max = {nearMax:0.00}, @max {max:0.#} m = {atMax:0.00}, @3x max = {beyond:0.00}");
        T.Check(atMin > 0.98f, $"{label}: trong Min Distance nghe to nhất ({atMin:0.00})");
        T.Check(monotone && mid < atMin && mid > atMax, $"{label}: càng xa càng nhỏ (giữa {mid:0.00})");
        T.Check(atMax < 0.01f && beyond < 0.01f, $"{label}: tại / ngoài Max Distance im hẳn ({atMax:0.000}, {beyond:0.000})");
    }
}
