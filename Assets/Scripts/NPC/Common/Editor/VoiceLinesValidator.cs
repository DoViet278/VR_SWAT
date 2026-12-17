using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using VRSwat;

/// <summary>
/// Tools/VR SWAT/Voice/Validate Voice Lines: sự kiện gõ sai, loại câu chưa map key, key trùng, giọng khai báo lệch
/// thư mục, clip nằm sai chỗ, và danh sách câu mỗi giọng còn thiếu clip (việc cần thu âm).
/// </summary>
public static class VoiceLinesValidator
{
    [MenuItem("Tools/VR SWAT/Voice/Validate Voice Lines")]
    public static void Validate()
    {
        foreach (string path in new[]
                 {
                     NPCVoiceSetupTool.TeammateVoice, NPCVoiceSetupTool.EnemyVoice,
                     NPCVoiceSetupTool.HostageVoice, NPCVoiceSetupTool.PlayerVoiceSet,
                 })
        {
            var set = AssetDatabase.LoadAssetAtPath<NPCVoiceSet>(path);
            if (set == null || set.Lines == null)
            {
                Debug.LogError($"[Voice] {path}: thiếu bộ giọng hoặc Voice Lines.");
                continue;
            }
            var problems = new StringBuilder();
            foreach (string problem in Problems(set)) problems.AppendLine(problem);
            if (problems.Length > 0) Debug.LogWarning($"[Voice] {set.name}:\n{problems}", set);
            Debug.Log($"[Voice] {set.name} — phủ clip theo giọng:\n{Coverage(set)}", set);
        }
    }

    /// <summary>Lỗi cấu hình (không tính việc thiếu clip).</summary>
    public static IEnumerable<string> Problems(NPCVoiceSet set)
    {
        VoiceLines lines = set.Lines;
        var found = new List<VoiceLines.Line>();
        foreach (NPCVoiceSet.Entry entry in set.Entries)
        {
            bool any = false;
            foreach (string evt in entry.Events)
            {
                found.Clear();
                lines.FindEvent(evt, found);
                any |= found.Count > 0;
            }
            if (!any) yield return $"Câu {entry.Line}: không sự kiện nào ({string.Join(", ", entry.Events)}) khớp key trong {lines.name}.";
        }

        foreach (var group in lines.lines.GroupBy(l => l.key).Where(g => g.Count() > 1))
            yield return $"Key trùng: {group.Key}";

        string root = $"{VoiceLines.VoiceRoot}/{NPCVoiceSet.RoleFolder(set.Role)}";
        if (AssetDatabase.IsValidFolder(root))
            foreach (string folder in AssetDatabase.GetSubFolders(root))
                if (set.Voices.All(v => v.Name != System.IO.Path.GetFileName(folder)))
                    yield return $"Thư mục {folder} chưa khai báo trong danh sách giọng.";

        foreach (VoiceLines.Line l in lines.lines)
        foreach (VoiceLines.VoiceClips v in l.voices ?? new VoiceLines.VoiceClips[0])
        {
            if (set.Voices.All(p => p.Name != v.voice)) yield return $"{l.key}: giọng {v.voice} chưa khai báo.";
            foreach (AudioClip clip in v.clips.Where(c => c != null))
                if (!AssetDatabase.GetAssetPath(clip).StartsWith($"{root}/{v.voice}/"))
                    yield return $"{l.key}: clip {clip.name} không nằm trong {root}/{v.voice}/";
        }
    }

    private static string Coverage(NPCVoiceSet set)
    {
        var text = new StringBuilder();
        var found = new List<VoiceLines.Line>();
        foreach (NPCVoiceSet.VoiceProfile voice in set.Voices)
        {
            var missing = new List<string>();
            foreach (NPCVoiceSet.Entry entry in set.Entries)
            {
                found.Clear();
                foreach (string evt in entry.Events) set.Lines.FindEvent(evt, found);
                if (!found.Any(l => l.HasClip(voice.Name))) missing.Add(entry.Line.ToString());
            }
            text.AppendLine($"  {voice.Name}: {set.Entries.Count - missing.Count}/{set.Entries.Count} loại câu có clip. " +
                            $"Thiếu: {(missing.Count > 0 ? string.Join(", ", missing) : "không")}");
        }
        return text.ToString();
    }
}
