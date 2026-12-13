using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;

/// <summary>
/// Kiểm tra NavMesh cho NPC sau khi bấm Bake trên NavMeshSurface: mọi cửa (DoorController) đi từ stackLeft vào
/// clearLeft được, và đường đi của NPC không cắt qua tường static.
///
/// Main Scene chỉ có MỘT NavMeshSurface (GameObject "NavMesh", Physics Colliders). Đừng gắn thêm Surface lên từng ô sàn:
/// mỗi Surface bake cả scene thành một lớp NavMesh riêng, các lớp chồng nhau không nối với nhau.
/// Bấm Bake trên Surface đó là ra NavMesh đúng nhờ các thiết lập sau (đừng đổi lại):
/// - Agent type Humanoid (Window > AI > Navigation > Agents): cao 1.7 m, bán kính 0.3 m. Cao 2 m thì không đứng được trên
///   bậc cửa 0.23 m của mesh WallInt_0_door_0 nên mọi cửa bị bịt; cao 1.8 m thì đứt ở chân cầu thang Floor2/Stairs_1-5m
///   (mép Ceiling_3m chỉ cách mặt dốc 1.87 m), NPC không lên/xuống tầng 2 được. Cầu thang là dốc liền, không cần NavMeshLink.
/// - Mỗi cửa (GameObject có DoorController, prefab Door_0_Base) có NavMeshModifier Ignore From Build: cánh cửa đang đóng
///   không bịt lối qua cửa. Cửa mới đặt vào scene cũng phải gắn.
/// - Đồ cầm được trong scene (súng, đồ vật) có NavMeshModifier Ignore From Build. KHÔNG gắn lên sàn Plane (nó cũng là
///   TeleportationArea), không thì NavMesh trống trơn.
/// Đồ cầm được đặt thêm vào scene sau này: gắn NavMeshModifier (Ignore From Build) cho nó, không thì nó khoét lỗ NavMesh.
///
/// Menu: Tools/VR SWAT/NPC/Check NavMesh.
/// </summary>
public static class NPCNavMeshBakeTool
{
    [MenuItem("Tools/VR SWAT/NPC/Check NavMesh")]
    public static void CheckMenu()
    {
        string report = $"{NavMesh.CalculateTriangulation().indices.Length / 3} tam giác. {CheckDoors()} {CheckWalls()}";
        Debug.Log("[NavMesh] " + report);
        EditorUtility.DisplayDialog("Check NavMesh", report, "OK");
    }

    /// <summary>Mọi cửa: đi từ stackLeft vào clearLeft được không.</summary>
    public static string CheckDoors()
    {
        int ok = 0;
        var blocked = new List<string>();
        foreach (DoorController d in Object.FindObjectsByType<DoorController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (d.stackLeft == null || d.clearLeft == null) continue;
            var path = new NavMeshPath();
            bool pass = NavMesh.SamplePosition(d.stackLeft.position, out NavMeshHit a, 1f, NavMesh.AllAreas)
                        && NavMesh.SamplePosition(d.clearLeft.position, out NavMeshHit b, 1f, NavMesh.AllAreas)
                        && NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, path)
                        && path.status == NavMeshPathStatus.PathComplete;
            if (pass) ok++;
            else blocked.Add(d.name);
        }
        return $"Cửa qua được {ok}/{ok + blocked.Count}{(blocked.Count > 0 ? " (bịt: " + string.Join(", ", blocked) + ")" : "")}.";
    }

    /// <summary>Từ chỗ mỗi NPC, đường NavMesh tới các điểm quanh 3–12 m có cắt qua tường static không.</summary>
    public static string CheckWalls()
    {
        int wall = 0, total = 0;
        var path = new NavMeshPath();
        foreach (NavMeshAgent n in Object.FindObjectsByType<NavMeshAgent>(FindObjectsSortMode.None))
        {
            Vector3 from = n.transform.position;
            for (int i = 0; i < 36; i++)
            for (float dist = 3f; dist <= 12f; dist += 3f)
            {
                Vector3 dir = Quaternion.Euler(0f, i * 10f, 0f) * Vector3.forward;
                if (!NavMesh.SamplePosition(from + dir * dist, out NavMeshHit h, 1f, NavMesh.AllAreas)) continue;
                if (!NavMesh.CalculatePath(from, h.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                total++;
                bool hitWall = false;
                for (int k = 1; k < path.corners.Length && !hitWall; k++)
                {
                    Vector3 p0 = path.corners[k - 1] + Vector3.up, p1 = path.corners[k] + Vector3.up;
                    foreach (RaycastHit hit in Physics.RaycastAll(p0, (p1 - p0).normalized, Vector3.Distance(p0, p1), ~0, QueryTriggerInteraction.Ignore))
                        if (hit.collider.gameObject.isStatic && hit.collider.GetComponentInParent<NavMeshAgent>() == null) { hitWall = true; break; }
                }
                if (hitWall) wall++;
            }
        }
        return $"Đường xuyên tường {wall}/{total}.";
    }
}
