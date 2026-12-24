using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;

/// <summary>Hàm hình học về cửa dùng chung cho mọi NPC (NPCDoorPassage, node mở cửa / phá khóa của đồng đội).</summary>
public static class NPCDoorUtils
{
    /// <summary>Phía cửa (+1 / -1 theo trục Z của cửa) của point.</summary>
    public static float DoorSide(DoorController door, Vector3 point) =>
        door.transform.InverseTransformPoint(point).z >= 0f ? 1f : -1f;

    /// <summary>
    /// Tay nắm cửa phía side (gọi lúc cửa còn đóng): DoorHandleGrab trong cửa nằm xa nhất về phía đó,
    /// không có thì LockPoint nếu đã gán. Không có cả hai thì null (dùng DoorHandlePoint để ước lượng).
    /// </summary>
    public static Transform FindDoorHandle(DoorController door, float side)
    {
        Vector3 normal = door.transform.forward * side;
        Transform best = null;
        float bestScore = float.NegativeInfinity;
        foreach (DoorHandleGrab h in door.GetComponentsInChildren<DoorHandleGrab>())
        {
            float score = Vector3.Dot(h.transform.position - door.transform.position, normal);
            if (score > bestScore) { bestScore = score; best = h.transform; }
        }
        if (best != null) return best;
        return door.LockPoint != door.transform ? door.LockPoint : null;
    }

    /// <summary>
    /// Vị trí tay nắm hiện tại (quay theo cánh cửa). handle null: ước lượng cách bản lề 0.8 m, cao 1 m,
    /// lệch 5 cm về phía side.
    /// </summary>
    public static Vector3 DoorHandlePoint(DoorController door, Transform handle, float side)
    {
        if (handle != null) return handle.position;
        Quaternion swing = Quaternion.Euler(0f, door.Angle, 0f);
        Vector3 local = door.HingeLocalPosition + swing * new Vector3(0.8f * door.LeafAxisSign, 0f, 0.05f * side);
        local.y = door.transform.InverseTransformPoint(door.transform.position + Vector3.up).y;
        return door.transform.TransformPoint(local);
    }

    private static readonly Dictionary<DoorController, float> s_Widths = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ClearCache() => s_Widths.Clear();

    /// <summary>Bề ngang cánh cửa: khoảng cách ngang bản lề -> tay nắm (không đổi khi cửa quay) + mép, mặc định 0.9 m.</summary>
    public static float LeafWidth(DoorController door)
    {
        if (s_Widths.TryGetValue(door, out float w)) return w;
        w = 0.9f;
        Transform handle = FindDoorHandle(door, 1f) ?? FindDoorHandle(door, -1f);
        if (handle != null && handle != door.transform)
        {
            Vector3 hinge = door.transform.TransformPoint(door.HingeLocalPosition);
            Vector3 d = handle.position - hinge;
            d.y = 0f;
            w = Mathf.Clamp(d.magnitude + 0.1f, 0.6f, 1.6f);
        }
        s_Widths[door] = w;
        return w;
    }

    /// <summary>Giữa ô cửa (không đổi khi cánh quay), cao ngang ngực: chỗ tiếng động lọt qua cửa.</summary>
    public static Vector3 DoorwayCenter(DoorController door)
    {
        Vector3 local = door.HingeLocalPosition + Vector3.right * (0.5f * LeafWidth(door) * door.LeafAxisSign);
        Vector3 center = door.transform.TransformPoint(local);
        center.y = door.transform.position.y + 1.3f;
        return center;
    }

    /// <summary>Điểm p nằm trong khung cửa (cách mặt cửa dưới clearance m, trong bề ngang ô cửa): đứng đây là chắn lối người khác.</summary>
    public static bool InDoorway(Vector3 p, float clearance)
    {
        foreach (DoorController door in DoorController.All)
        {
            if (door == null || Mathf.Abs(p.y - door.transform.position.y) > 1.5f) continue;
            Vector3 local = door.transform.InverseTransformPoint(p);
            float hingeX = door.HingeLocalPosition.x, farX = hingeX + door.LeafAxisSign * LeafWidth(door);
            if (Mathf.Abs(local.z) < clearance && local.x > Mathf.Min(hingeX, farX) - 0.2f && local.x < Mathf.Max(hingeX, farX) + 0.2f) return true;
        }
        return false;
    }

    /// <summary>
    /// Đường đi có cắt qua một cửa đang KHOÁ không. NavMesh đi xuyên mọi cửa đóng (NPCDoorPassage tự mở cửa không khoá), nên
    /// muốn biết có tới được thật không thì phải hỏi thêm ở đây.
    /// </summary>
    public static bool CrossesLockedDoor(NavMeshPath path)
    {
        Vector3[] corners = path.corners;
        foreach (DoorController door in DoorController.All)
        {
            if (door == null || door.State != DoorState.Locked) continue;
            Transform dt = door.transform;
            float hingeX = door.HingeLocalPosition.x, farX = hingeX + door.LeafAxisSign * LeafWidth(door);
            float lo = Mathf.Min(hingeX, farX) - 0.3f, hi = Mathf.Max(hingeX, farX) + 0.3f;
            for (int i = 1; i < corners.Length; i++)
            {
                Vector3 a = dt.InverseTransformPoint(corners[i - 1]), b = dt.InverseTransformPoint(corners[i]);
                if ((a.z > 0f) == (b.z > 0f)) continue;
                Vector3 cross = Vector3.Lerp(a, b, a.z / (a.z - b.z));
                if (cross.x > lo && cross.x < hi && Mathf.Abs(dt.TransformPoint(cross).y - dt.position.y) < 1.5f) return true;
            }
        }
        return false;
    }
}
