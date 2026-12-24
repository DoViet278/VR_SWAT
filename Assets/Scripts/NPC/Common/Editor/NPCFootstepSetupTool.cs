using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tạo tiếng bước chân tạm (tổng hợp bằng code, không lấy từ nguồn ngoài) và asset NPCFootstepSet trong Resources.
/// Không ghi đè file .wav đã có và không đổi thông số của asset đã có; Clips chỉ được điền khi đang trống.
/// </summary>
public static class NPCFootstepSetupTool
{
    private const string ClipFolder = "Assets/Audios/SFX/Footsteps";
    private const string AssetPath = "Assets/Audios/NPC/Resources/" + NPCFootstepSet.ResourcePath + ".asset";
    private const int Count = 6;
    private const int Rate = 44100;

    [MenuItem("Tools/VR SWAT/NPC/Setup Footsteps")]
    public static void Setup()
    {
        Directory.CreateDirectory(ClipFolder);
        for (int i = 0; i < Count; i++)
        {
            string path = $"{ClipFolder}/footstep_{i + 1:00}.wav";
            if (!File.Exists(path)) WriteWav(path, Synthesize(i));
        }
        AssetDatabase.Refresh();

        var set = AssetDatabase.LoadAssetAtPath<NPCFootstepSet>(AssetPath);
        if (set == null)
        {
            set = ScriptableObject.CreateInstance<NPCFootstepSet>();
            AssetDatabase.CreateAsset(set, AssetPath);
        }
        var so = new SerializedObject(set);
        SerializedProperty clips = so.FindProperty("_clips");
        if (clips.arraySize == 0)
        {
            AudioClip[] found = AssetDatabase.FindAssets("t:AudioClip", new[] { ClipFolder })
                .Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p).Select(AssetDatabase.LoadAssetAtPath<AudioClip>).ToArray();
            clips.arraySize = found.Length;
            for (int i = 0; i < found.Length; i++) clips.GetArrayElementAtIndex(i).objectReferenceValue = found[i];
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        AssetDatabase.SaveAssetIfDirty(set);
        Debug.Log($"[Footsteps] {AssetPath}: {set.ClipCount} clip.");
    }

    /// <summary>Một bước giày trên sàn: gót chạm (tiếng trầm tụt dần + tiếng cộp) rồi mũi chân chạm nhẹ sau đó.</summary>
    private static float[] Synthesize(int index)
    {
        var rng = new System.Random(1000 + index);
        float Rand(float a, float b) => Mathf.Lerp(a, b, (float)rng.NextDouble());
        var data = new float[(int)(Rate * 0.28f)];
        AddHit(data, rng, 0f, 1f, Rand(85f, 110f), Rand(900f, 1500f));
        AddHit(data, rng, Rand(0.065f, 0.09f), Rand(0.3f, 0.45f), Rand(110f, 140f), Rand(1600f, 2400f));
        float peak = data.Max(Mathf.Abs);
        int fade = Rate / 50;
        for (int i = 0; i < data.Length; i++)
            data[i] *= 0.9f / peak * Mathf.Clamp01((data.Length - i) / (float)fade);
        return data;
    }

    private static void AddHit(float[] data, System.Random rng, float at, float gain, float bodyHz, float cutoffHz)
    {
        float low = 0f, low2 = 0f, phase = 0f;
        float k = 1f - Mathf.Exp(-2f * Mathf.PI * cutoffHz / Rate);
        for (int i = (int)(at * Rate); i < data.Length; i++)
        {
            float t = i / (float)Rate - at;
            float attack = Mathf.Clamp01(t / 0.002f);
            phase += 2f * Mathf.PI * bodyHz * (0.55f + 0.45f * Mathf.Exp(-t * 40f)) / Rate;
            low += k * ((float)rng.NextDouble() * 2f - 1f - low);
            low2 += k * (low - low2);
            float thump = Mathf.Sin(phase) * Mathf.Exp(-t * 32f) * 0.55f;
            float knock = low2 * Mathf.Exp(-t * 70f) * 2.2f;
            float scuff = low * Mathf.Exp(-t * 22f) * 0.25f;
            data[i] += gain * attack * (thump + knock + scuff);
        }
    }

    private static void WriteWav(string path, float[] data)
    {
        using var w = new BinaryWriter(File.Create(path));
        void Tag(string s) => w.Write(System.Text.Encoding.ASCII.GetBytes(s));
        Tag("RIFF"); w.Write(36 + data.Length * 2); Tag("WAVE");
        Tag("fmt "); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        Tag("data"); w.Write(data.Length * 2);
        foreach (float f in data) w.Write((short)Mathf.Round(Mathf.Clamp(f, -1f, 1f) * short.MaxValue));
    }
}
