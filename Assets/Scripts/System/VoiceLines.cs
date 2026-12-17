using System.Collections.Generic;
using UnityEngine;

namespace VRSwat
{
    // Create > VRSwat > Voice Lines. Mỗi asset = bộ câu thoại chung của một vai (đồng đội, nghi phạm, con tin, người chơi).
    // Code không gọi key trực tiếp: gọi theo VoiceLine, bộ giọng (NPCVoiceSet) map sang tên sự kiện, rồi tìm key
    // <tiền tố>_<Sự kiện> ở đây. Chữ và file giọng sửa trong Inspector. Mỗi câu có clip riêng cho từng giọng.
    [CreateAssetMenu(menuName = "VRSwat/Voice Lines")]
    public class VoiceLines : ScriptableObject
    {
        /// <summary>Các clip của một giọng cho một câu.</summary>
        [System.Serializable]
        public class VoiceClips
        {
            public string voice;                // tên giọng = tên thư mục chứa clip: Alpha, SuspectA, HostageA, Lead
            public AudioClip[] clips;           // nhiều biến thể cùng một câu
        }

        [System.Serializable]
        public class Line
        {
            public string key;                  // <tiền tố>_<Sự kiện>[_mNN], vd. ms1_AnnouncedFlee_m07
            public string category;
            [TextArea(2, 4)] public string text;
            public VoiceClips[] voices;

            /// <summary>Clip của giọng voice (null nếu giọng này chưa có clip cho câu).</summary>
            public AudioClip[] ClipsOf(string voice)
            {
                if (voices == null) return null;
                foreach (var v in voices)
                    if (v != null && v.voice == voice && v.clips != null && System.Array.Exists(v.clips, c => c != null))
                        return v.clips;
                return null;
            }

            public bool HasClip(string voice) => ClipsOf(voice) != null;
        }

        [Tooltip("Vai dùng bộ thoại này: Player, Officer, Suspect, Hostage.")]
        public string speaker;
        public Line[] lines;

        // Key có dạng <tiền tố>_<Sự kiện>[_mNN], ví dụ ak_AnnouncedFlee, ms1_AnnouncedFlee_m07.
        // Tìm theo phần <Sự kiện>, nên mọi tiền tố và đuôi _mNN của cùng sự kiện đều là biến thể của nhau.
        public void FindEvent(string evt, List<Line> result)
        {
            if (lines == null || string.IsNullOrEmpty(evt)) return;
            foreach (var l in lines)
                if (l != null && MatchesEvent(l.key, evt)) result.Add(l);
        }

        public static bool MatchesEvent(string key, string evt)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(evt)) return false;
            int start = key.IndexOf('_') + 1;
            if (start <= 0 || string.Compare(key, start, evt, 0, evt.Length, System.StringComparison.OrdinalIgnoreCase) != 0) return false;
            var rest = key.Substring(start + evt.Length);
            if (rest.Length == 0) return true;
            if (!rest.StartsWith("_m") || rest.Length == 2) return false;
            for (int i = 2; i < rest.Length; i++) if (!char.IsDigit(rest[i])) return false;
            return true;
        }

#if UNITY_EDITOR
        public const string VoiceRoot = "Assets/Audios/Voice";

        // Chuột phải > Find Clips By File Name. Clip đặt tại Assets/Audios/Voice/<Vai>/<Giọng>/<key>[_số].
        // <Vai> = speaker của asset, tên thư mục <Giọng> = tên giọng. Giọng đã có clip thì giữ nguyên.
        [ContextMenu("Find Clips By File Name")]
        public void FindClips()
        {
            string root = $"{VoiceRoot}/{speaker}";
            if (lines == null || !UnityEditor.AssetDatabase.IsValidFolder(root))
            {
                Debug.LogWarning($"[VoiceLines] {name}: không có thư mục {root}", this);
                return;
            }
            int found = 0;
            foreach (var folder in UnityEditor.AssetDatabase.GetSubFolders(root))
            {
                string voice = System.IO.Path.GetFileName(folder);
                var clips = new List<AudioClip>();
                foreach (var guid in UnityEditor.AssetDatabase.FindAssets("t:AudioClip", new[] { folder }))
                    clips.Add(UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid)));
                clips.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
                foreach (var l in lines)
                {
                    if (l == null || string.IsNullOrEmpty(l.key) || l.HasClip(voice)) continue;
                    var mine = clips.FindAll(c => IsVariantOf(c.name, l.key));
                    if (mine.Count == 0) continue;
                    var list = new List<VoiceClips>(l.voices ?? new VoiceClips[0]);
                    list.RemoveAll(v => v == null || v.voice == voice);
                    list.Add(new VoiceClips { voice = voice, clips = mine.ToArray() });
                    l.voices = list.ToArray();
                    found++;
                }
            }
            Debug.Log($"[VoiceLines] {name}: gán thêm clip cho {found} (câu, giọng)", this);
            UnityEditor.EditorUtility.SetDirty(this);
        }

        // key hoặc key + số (key_1, key2). Không lấy key_m09: đó là câu khác có key riêng.
        static bool IsVariantOf(string clipName, string key)
        {
            if (!clipName.StartsWith(key, System.StringComparison.OrdinalIgnoreCase)) return false;
            var rest = clipName.Substring(key.Length).TrimStart('_');
            foreach (var c in rest) if (!char.IsDigit(c)) return false;
            return true;
        }
#endif
    }
}
