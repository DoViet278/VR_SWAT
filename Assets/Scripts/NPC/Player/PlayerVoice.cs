using UnityEngine;

/// <summary>
/// Giọng người chơi (đội trưởng): một CharacterVoice 2D gắn dưới camera, tự tạo ở lần nói đầu tiên.
/// Bộ giọng Assets/Audios/NPC/Resources/Player_Voice, câu và clip trong Voice Player (giọng Lead).
/// </summary>
public static class PlayerVoice
{
    private const string Resource = "Player_Voice";
    private static CharacterVoice _voice;

    public static CharacterVoice Current => _voice;
    public static bool IsSpeaking => _voice != null && _voice.IsSpeaking;

    /// <summary>Nói một câu. Trả false nếu không phát (chưa có clip, đang cooldown, đã chết...).</summary>
    public static bool Say(VoiceLine line)
    {
        CharacterVoice voice = Ensure();
        return voice != null && voice.Play(line);
    }

    private static CharacterVoice Ensure()
    {
        if (_voice != null) return _voice;
        Camera cam = Application.isPlaying ? Camera.main : null;
        if (cam == null) return null;
        var set = Resources.Load<NPCVoiceSet>(Resource);
        if (set == null)
        {
            Debug.LogWarning($"[Voice] Không tìm thấy Resources/{Resource}.");
            return null;
        }
        var go = new GameObject("PlayerVoice");
        go.SetActive(false); // gán xong mới bật để Awake dùng đúng thiết lập
        go.transform.SetParent(cam.transform, false);
        go.AddComponent<AudioSource>();
        _voice = go.AddComponent<CharacterVoice>();
        _voice.VoiceSet = set;
        _voice.Spatial = false;
        go.SetActive(true);
        return _voice;
    }
}
