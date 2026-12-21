using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: cửa vừa mở ra không được cắt đứt đường đi của NPC (NPCDoorLeafObstacle khoét NavMesh theo cánh cửa). Mỗi cửa
/// không khoá của scene: mở từ từng phía, mọi chỗ quanh cửa trước đó đi tới được thì sau khi mở vẫn phải đi tới được.
/// </summary>
[InitializeOnLoad]
public static class DoorOpenPathPlayModeTests
{
    static DoorOpenPathPlayModeTests() => T.Register("Door.OpenPath", Test, 200f, true);

    [MenuItem("Tools/VR SWAT/Tests/Door Open Path")]
    private static void Run() => T.Run("Door.OpenPath");

    private static IEnumerator<float> Test()
    {
        foreach (NPCAgentBase a in NPCAgentBase.All.ToList()) a.gameObject.SetActive(false);
        yield return 1f;
        List<DoorController> doors = DoorController.All.Where(d => d != null && d.State == DoorState.Closed).ToList();
        if (!T.Check(doors.Count > 0, $"scene có cửa không khoá ({doors.Count})")) yield break;
        foreach (DoorController door in doors)
        {
            Vector3 mid = door.transform.TransformPoint(door.HingeLocalPosition + Vector3.right * (0.5f * NPCDoorUtils.LeafWidth(door) * door.LeafAxisSign));
            foreach (float side in new[] { 1f, -1f })
            {
                Vector3 from = mid + door.transform.forward * side;
                if (!NavMesh.SamplePosition(from, out NavMeshHit start, 0.6f, NavMesh.AllAreas)) continue;
                List<Vector3> before = Around(mid).Where(p => Reach(start.position, p)).ToList();
                door.Request(DoorAction.Open, door, start.position);
                for (float t = 0f; t < 4f && (door.IsMoving || t < 1f); t += 0.25f) yield return 0.25f;
                yield return 1.5f; // khoét NavMesh + tự kiểm tra
                List<Vector3> lost = before.Where(p => NavMesh.SamplePosition(p, out NavMeshHit q, 0.4f, NavMesh.AllAreas) && !Reach(start.position, q.position)).ToList();
                T.Check(lost.Count == 0, $"{door.name} {door.transform.position}, mở từ phía {(side > 0f ? "+" : "-")}: góc {door.Angle:0}°, {before.Count - lost.Count}/{before.Count} chỗ còn đi tới được"
                                         + (lost.Count > 0 ? $" (mất {string.Join(" ", lost.Take(3))})" : ""));
                door.Release(door);
                door.ResetDoor();
                yield return 1f;
            }
        }
    }

    private static IEnumerable<Vector3> Around(Vector3 centre)
    {
        foreach (float r in new[] { 1.5f, 2.5f, 3.5f })
            for (int i = 0; i < 360; i += 30)
                if (NavMesh.SamplePosition(centre + Quaternion.Euler(0f, i, 0f) * Vector3.forward * r, out NavMeshHit hit, 0.3f, NavMesh.AllAreas)
                    && Mathf.Abs(hit.position.y - centre.y) < 0.5f)
                    yield return hit.position;
    }

    private static bool Reach(Vector3 a, Vector3 b)
    {
        var path = new NavMeshPath();
        if (!NavMesh.SamplePosition(a, out NavMeshHit s, 0.6f, NavMesh.AllAreas)) return false;
        return NavMesh.CalculatePath(s.position, b, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete && !NPCDoorUtils.CrossesLockedDoor(path);
    }
}
