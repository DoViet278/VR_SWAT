using UnityEngine;

/// <summary>
/// Tag dùng để nghi phạm (Enemy) nhận biết cảnh sát: tấn công, ẩn nấp, đầu hàng.
/// Tag phải có trong Tag Manager ("Player" là tag có sẵn của Unity).
/// </summary>
public static class NPCTags
{
    /// <summary>Người chơi (XR Origin).</summary>
    public const string Player = "Player";

    /// <summary>Đồng đội (prefab Teammate).</summary>
    public const string Teammate = "Teammate";

    public static bool IsOfficer(GameObject go) => go != null && (go.CompareTag(Player) || go.CompareTag(Teammate));
}
