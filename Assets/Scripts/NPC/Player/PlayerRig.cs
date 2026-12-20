using UnityEngine;

/// <summary>Vị trí người chơi VR dùng chung cho mọi script NPC / súng / lệnh đội.</summary>
public static class PlayerRig
{
    /// <summary>Đầu người chơi (camera chính). null nếu scene chưa có camera.</summary>
    public static Transform Head => Camera.main != null ? Camera.main.transform : null;

    /// <summary>GameObject người chơi (mang tag Player), dùng làm nguồn tiếng động / kẻ bắn. null nếu scene chưa có.</summary>
    public static GameObject Player => SwatPlayerHealth.Instance != null ? SwatPlayerHealth.Instance.gameObject : null;
}
