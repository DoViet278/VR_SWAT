using UnityEngine;
using VRSwat.Doors;

/// <summary>
/// Cách âm của tường / sàn / cửa cho NPCHearing. Tính "quãng đường nghe": quãng tiếng đi chia cho phần còn lại sau mỗi lớp
/// chắn, rồi so với bán kính của tiếng động (vd. súng 30 m: qua một bức tường nghe được 30 * WallFactor = 9 m).
/// - Mỗi bức tường / sàn nhân WallFactor, mỗi cửa đang đóng nhân DoorFactor; nhiều lớp thì nhân dồn.
/// - Tường trong scene là hai tấm mỏng (mặt trước + mặt sau), sàn + trần cũng vậy: các mặt sát nhau tính là một lớp.
/// - Đồ đạc, khung cửa, người khác, cánh cửa đang mở: chỉ cản nhẹ (ObstacleFactor, không nhân dồn).
/// - Tiếng còn đi vòng qua ô cửa (một cửa): cửa mở thì lọt thẳng, cửa đóng thì qua cánh cửa. Lấy đường nghe rõ nhất.
/// </summary>
public static class NPCSoundOcclusion
{
    /// <summary>Phần bán kính còn lại sau mỗi bức tường / sàn (nhỏ hơn = cách âm tốt hơn).</summary>
    public const float WallFactor = 0.3f;

    /// <summary>Phần bán kính còn lại sau mỗi cửa đang đóng / khoá.</summary>
    public const float DoorFactor = 0.4f;

    /// <summary>Phần bán kính còn lại khi chỉ vướng đồ đạc / người.</summary>
    public const float ObstacleFactor = 0.5f;

    private const float SameLayerGap = 0.4f; // m: hai mặt của cùng một bức tường / sàn + trần
    private const float SourceLift = 0.1f;   // m: nguồn tiếng nằm ngay mặt sàn thì không tính là bị sàn chắn

    private static readonly RaycastHit[] s_Hits = new RaycastHit[64];
    private static readonly System.Comparison<RaycastHit> s_ByDistance = (a, b) => a.distance.CompareTo(b.distance);
    private static readonly System.Collections.Generic.IComparer<RaycastHit> s_Comparer =
        System.Collections.Generic.Comparer<RaycastHit>.Create(s_ByDistance);

    /// <summary>
    /// Tiếng phát ở from (do source gây ra) có tới được tai listener trong bán kính radius không.
    /// </summary>
    public static bool Reaches(Vector3 from, Vector3 ear, float radius, Transform listener, GameObject source = null)
    {
        if (Vector3.Distance(from, ear) > radius) return false;
        Transform sourceRoot = source != null ? source.transform : null;

        // Tiếng của chính cánh cửa (mở, bị phá) phát ra từ giữa ô cửa, nghe được ở cả hai bên.
        DoorController sourceDoor = source != null ? source.GetComponent<DoorController>() : null;
        from = sourceDoor != null ? NPCDoorUtils.DoorwayCenter(sourceDoor) : from + Vector3.up * SourceLift;

        if (Loudness(from, ear, listener, sourceRoot, sourceDoor) * radius >= Vector3.Distance(from, ear)) return true;

        foreach (DoorController door in DoorController.All)
        {
            if (door == null || door == sourceDoor) continue;
            Vector3 way = NPCDoorUtils.DoorwayCenter(door);
            float length = Vector3.Distance(from, way) + Vector3.Distance(way, ear);
            float reach = radius * (IsShut(door) ? DoorFactor : 1f);
            if (length > reach) continue;
            reach *= Loudness(from, way, listener, sourceRoot, door);
            if (length > reach) continue;
            if (length <= reach * Loudness(way, ear, listener, sourceRoot, door)) return true;
        }
        return false;
    }

    /// <summary>
    /// Phần âm còn lại (0..1) khi đi thẳng từ from tới to. Bỏ qua collider của người nghe, của nguồn tiếng và cửa ignoreDoor.
    /// </summary>
    public static float Loudness(Vector3 from, Vector3 to, Transform listener = null, Transform source = null, DoorController ignoreDoor = null)
    {
        Vector3 d = to - from;
        float length = d.magnitude;
        if (length < 0.01f) return 1f;
        Vector3 dir = d / length;
        int n = Physics.RaycastNonAlloc(from, dir, s_Hits, length, NPCHitboxes.SolidLayers, QueryTriggerInteraction.Ignore);
        System.Array.Sort(s_Hits, 0, n, s_Comparer);

        float solid = 1f;
        bool obstacle = false, hasWall = false;
        RaycastHit wall = default;
        DoorController lastDoor = null;
        for (int i = 0; i < n; i++)
        {
            RaycastHit hit = s_Hits[i];
            Transform t = hit.collider.transform;
            if (listener != null && t.IsChildOf(listener)) continue;
            if (source != null && t.IsChildOf(source)) continue;

            DoorController door = t.GetComponentInParent<DoorController>();
            if (door != null)
            {
                if (door == ignoreDoor || door == lastDoor) continue;
                if (!IsShut(door)) { obstacle = true; continue; }
                lastDoor = door; // cánh cửa + tay nắm chỉ tính một lần
                solid *= DoorFactor;
                continue;
            }
            if (!IsStructure(hit.collider)) { obstacle = true; continue; }
            if (!hasWall || !SameLayer(wall, hit, dir)) solid *= WallFactor;
            wall = hit;
            hasWall = true;
        }
        return obstacle ? Mathf.Min(solid, ObstacleFactor) : solid;
    }

    private static bool IsShut(DoorController door) => door.State == DoorState.Closed || door.State == DoorState.Locked;

    /// <summary>Hai mặt sát nhau (góc tường), hoặc song song và cách nhau không quá bề dày một bức tường / sàn.</summary>
    private static bool SameLayer(in RaycastHit a, in RaycastHit b, Vector3 dir)
    {
        float gap = b.distance - a.distance;
        if (gap <= SameLayerGap) return true;
        return Mathf.Abs(Vector3.Dot(a.normal, b.normal)) > 0.9f && gap * Mathf.Abs(Vector3.Dot(a.normal, dir)) <= SameLayerGap;
    }

    /// <summary>
    /// Tường / sàn / trần (nhận theo kích thước vì scene không có tag hay layer riêng): tấm đứng cao, mỏng; tấm nằm rộng, mỏng;
    /// hoặc cả khối nhà. Còn lại là đồ đạc.
    /// </summary>
    private static bool IsStructure(Collider c)
    {
        Vector3 s = c.bounds.size;
        // Tấm BoxCollider xoay chéo thì bounds phình ra: đo theo trục của chính nó (chỉ khi đang đứng thẳng).
        if (c is BoxCollider box && Mathf.Abs(box.transform.up.y) > 0.99f)
        {
            Vector3 scale = box.transform.lossyScale;
            s = new Vector3(Mathf.Abs(box.size.x * scale.x), Mathf.Abs(box.size.y * scale.y), Mathf.Abs(box.size.z * scale.z));
        }
        float thin = Mathf.Min(s.x, s.z), wide = Mathf.Max(s.x, s.z);
        if (s.y >= 2.2f) return (thin <= 0.5f && wide >= 0.8f) || wide >= 4f;
        return s.y <= 0.5f && thin >= 1.5f;
    }
}
