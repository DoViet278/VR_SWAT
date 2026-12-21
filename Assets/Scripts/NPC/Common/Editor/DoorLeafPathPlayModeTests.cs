using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: đồng đội không mắc vào cánh cửa đang mở (NPCDoorLeafObstacle).
/// Mỗi cửa, mở về cả hai phía: (A) đi từ bên này sang bên kia cánh (đo cả khi tắt carving để thấy lỗi cũ);
/// (B) đi qua ô cửa vào phòng rồi ra, kiểm tra carving không bịt lối.
/// Chạy: Tools/VR SWAT/Tests/Door - Leaf Path, hoặc NPCPlayModeTests.Run("Door.LeafPath").
/// </summary>
[InitializeOnLoad]
public static class DoorLeafPathPlayModeTests
{
    static DoorLeafPathPlayModeTests() => T.Register("Door.LeafPath", Test, 600f, false);

    [MenuItem("Tools/VR SWAT/Tests/Door - Leaf Path")]
    private static void RunTest() => T.Run("Door.LeafPath");

    private static IEnumerator<float> Test()
    {
        Teammate[] mates = Object.FindObjectsByType<Teammate>(FindObjectsSortMode.None);
        if (!T.Check(mates.Length > 0, "có đồng đội")) yield break;
        Teammate mate = mates[0];
        foreach (Teammate m in mates)
        {
            if (m.TryGetComponent(out BehaviorGraphAgent g)) g.enabled = false;
            if (m != mate) m.gameObject.SetActive(false);
        }
        // Nghi phạm trong scene thấy là bắn chết người đang đo.
        foreach (NPC n in NPC.Active.ToList())
            if (n != null && n.Team == Team.Suspect) n.gameObject.SetActive(false);
        NavMeshAgent agent = mate.GetComponent<NavMeshAgent>();
        NPCActionUtils.SetupLocomotion(mate.gameObject, null);
        List<DoorController> doors = DoorController.All.Where(d => d != null && d.stackLeft != null && d.clearLeft != null)
            .OrderBy(d => d.name).ToList();
        if (!T.Check(doors.Count > 0, $"scene có cửa ({doors.Count})")) yield break;
        T.MovePlayerAway(doors[0].transform.position, 30f);

        int across = 0, stuckBefore = 0, through = 0;
        foreach (DoorController door in doors)
        {
            if (door.State == DoorState.Locked) door.Unlock();
            Vector3 stack = (door.stackLeft.position + door.stackRight.position) * 0.5f;
            Vector3 room = (door.clearLeft.position + door.clearRight.position) * 0.5f;
            Vector3 midLocal = door.transform.InverseTransformPoint(stack);
            midLocal.z = 0f;
            Vector3 doorway = door.transform.TransformPoint(midLocal);
            Vector3 hinge = door.transform.TransformPoint(door.HingeLocalPosition);
            Vector3 along = doorway - hinge;
            along.y = 0f;
            along.Normalize();

            for (int side = 0; side < 2; side++)
            {
                NPCLocomotion.SolidPushEnabled = true;
                door.Release(door.Occupant);
                if (door.State == DoorState.Open) { door.Request(DoorAction.Close, door, stack); door.Release(door); yield return 1.5f; }
                door.Request(DoorAction.Open, door, side == 0 ? stack : room);
                yield return 1.5f;
                door.Release(door);
                string label = $"{door.name} (góc {door.Angle:0})";

                Transform leafT = door.GetComponentsInChildren<BoxCollider>().FirstOrDefault(c => !c.isTrigger && c.name == "Door")?.transform;
                if (leafT == null) continue;
                Vector3 leafMid = leafT.GetComponent<BoxCollider>().bounds.center;
                leafMid.y = hinge.y;

                // ---------- A. Đi từ bên này sang bên kia cánh cửa ----------
                Vector3 a = leafMid + along * 0.7f, b = leafMid - along * 0.7f;
                NPCDoorLeafObstacle.CarvingEnabled = true;
                yield return 0.5f;
                if (NavMesh.SamplePosition(a, out NavMeshHit ha, 0.3f, NavMesh.AllAreas)
                    && NavMesh.SamplePosition(b, out NavMeshHit hb, 0.3f, NavMesh.AllAreas))
                {
                    for (int dir = 0; dir < 2; dir++)
                    for (int mode = 0; mode < 2; mode++)
                    {
                        NPCDoorLeafObstacle.CarvingEnabled = mode == 1;
                        Vector3 from = dir == 0 ? ha.position : hb.position;
                        Vector3 to = dir == 0 ? hb.position : ha.position;
                        yield return 0.5f;
                        agent.Warp(from);
                        yield return 0.4f;
                        var path = new NavMeshPath();
                        agent.CalculatePath(to, path);
                        bool complete = path.status == NavMeshPathStatus.PathComplete;
                        NPCActionUtils.MoveTo(agent, to, NPCActionUtils.SpeedFor(mate.gameObject, 1f), 0.2f);
                        bool arrived = false;
                        for (float t = 0f; t < 10f; t += 0.1f)
                        {
                            yield return 0.1f;
                            if (Flat(mate.transform.position - to) < 0.5f) { arrived = true; break; }
                        }
                        float left = Flat(mate.transform.position - to);
                        NPCActionUtils.Stop(agent);
                        if (mode == 0)
                        {
                            if (!arrived) stuckBefore++;
                            T.Log($"   (thông tin) {label} qua cánh chiều {dir}, TẮT carving: {(arrived ? "tới nơi" : $"KẸT, còn {left:0.00} m")}");
                        }
                        else if (complete)
                        {
                            across++;
                            T.Check(arrived, $"{label} qua cánh chiều {dir}: tới nơi (còn {left:0.00} m)");
                        }
                        else T.Log($"   (thông tin) {label} qua cánh chiều {dir}: không có đường vòng quanh cánh");
                    }
                }
                else T.Log($"   (bỏ qua A) {label}: một bên cánh không có NavMesh");

                // ---------- B. Đi qua ô cửa (carving không được bịt lối) ----------
                NPCDoorLeafObstacle.CarvingEnabled = true;
                yield return 0.5f;
                Vector3 outward = stack - room;
                outward.y = 0f;
                outward.Normalize();
                if (!NavMesh.SamplePosition(doorway + outward * 1.5f, out NavMeshHit outside, 1f, NavMesh.AllAreas)
                    || !NavMesh.SamplePosition(room, out NavMeshHit inside, 1f, NavMesh.AllAreas))
                { T.Log($"   (bỏ qua B) {label}: không có điểm NavMesh hai bên"); continue; }
                for (int leg = 0; leg < 2; leg++)
                {
                    Vector3 from = leg == 0 ? outside.position : inside.position;
                    Vector3 to = leg == 0 ? inside.position : outside.position;
                    agent.Warp(from);
                    yield return 0.4f;
                    var path = new NavMeshPath();
                    agent.CalculatePath(to, path);
                    NPCActionUtils.MoveTo(agent, to, NPCActionUtils.SpeedFor(mate.gameObject, 1f), 0.2f);
                    bool arrived = false;
                    for (float t = 0f; t < 15f; t += 0.1f)
                    {
                        yield return 0.1f;
                        if (Flat(mate.transform.position - to) < 0.6f) { arrived = true; break; }
                    }
                    float left = Flat(mate.transform.position - to);
                    NPCActionUtils.Stop(agent);
                    through++;
                    T.Check(path.status == NavMeshPathStatus.PathComplete && arrived,
                        $"{label} {(leg == 0 ? "vào" : "ra")} qua ô cửa: đường {path.status}, còn {left:0.00} m");
                }
            }
            door.Release(door.Occupant);
            door.Request(DoorAction.Close, door, stack);
            door.Release(door);
            yield return 1.5f;
            var leafObstacle = door.GetComponent<NPCDoorLeafObstacle>();
            T.Check(leafObstacle != null && leafObstacle.Obstacle != null && !leafObstacle.Obstacle.enabled,
                $"{door.name}: đóng cửa thì thôi cắt NavMesh");
        }
        NPCDoorLeafObstacle.CarvingEnabled = true;
        T.Log($"   (thông tin) tắt carving bị kẹt {stuckBefore} lượt; bật carving đã kiểm {across} lượt qua cánh, {through} lượt qua ô cửa");
    }

    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
}
