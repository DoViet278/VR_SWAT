using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: NPC đi sát bản lề không lấn vào cánh cửa đang mở (NPCLocomotion.PushOutOfSolids).
/// Với mỗi cửa: Enemy đi từ ngoài vào trong sát phía bản lề (tự mở cửa), rồi đi ngược ra ngoài khi cửa đang mở.
/// Đo khoảng cách ngang nhỏ nhất từ thân tới cánh cửa; bán kính thân 0.3 m nên phải >= 0.25 m.
/// Có đo lại với lớp đẩy tắt để thấy test có bắt được lỗi, và kiểm tra NPC vẫn đi qua được khung cửa.
/// Chạy: Tools/VR SWAT/Tests/Door - Leaf Clearance, hoặc NPCPlayModeTests.Run("Door.LeafClearance").
/// </summary>
[InitializeOnLoad]
public static class DoorLeafClearancePlayModeTests
{
    private const float MinClearance = 0.25f;

    static DoorLeafClearancePlayModeTests() => T.Register("Door.LeafClearance", Test, 400f, true);

    [MenuItem("Tools/VR SWAT/Tests/Door - Leaf Clearance")]
    private static void RunTest() => T.Run("Door.LeafClearance");

    private static IEnumerator<float> Test()
    {
        NPC enemy = T.EnsureSuspect();
        if (!T.Check(enemy != null, "có nghi phạm")) yield break;
        List<DoorController> doors = DoorController.All.Where(d => d != null && d.stackLeft != null && d.clearLeft != null)
            .OrderBy(d => d.name).ToList();
        if (!T.Check(doors.Count > 0, $"scene có cửa ({doors.Count})")) yield break;

        if (enemy.TryGetComponent(out BehaviorGraphAgent g)) g.enabled = false;
        NavMeshAgent agent = enemy.GetComponent<NavMeshAgent>();
        NPCActionUtils.SetupLocomotion(enemy.gameObject, null);
        T.MovePlayerAway(doors[0].transform.position, 30f);

        int tested = 0;
        float worstOn = 99f;
        foreach (DoorController door in doors)
        {
            if (door.State == DoorState.Locked) door.Unlock();
            BoxCollider leaf = FindLeaf(door);
            if (leaf == null) { T.Log($"   (bỏ qua) {door.name}: không có BoxCollider 'Door'"); continue; }

            Vector3 mid = (door.stackLeft.position + door.stackRight.position) * 0.5f;
            Vector3 room = (door.clearLeft.position + door.clearRight.position) * 0.5f;
            Vector3 outward = Flatten(mid - room).normalized;
            Vector3 midLocal = door.transform.InverseTransformPoint(mid);
            midLocal.z = 0f;
            Vector3 doorway = door.transform.TransformPoint(midLocal);
            Vector3 hinge = door.transform.TransformPoint(door.HingeLocalPosition);
            Vector3 lateral = Flatten(hinge - doorway);
            lateral = lateral.sqrMagnitude > 1e-4f ? lateral.normalized : Vector3.zero;

            Vector3 outsidePt = doorway + outward * 2.2f + lateral * 0.3f;
            Vector3 insidePt = doorway - outward * 2.2f + lateral * 0.3f;
            if (!NavMesh.SamplePosition(outsidePt, out NavMeshHit outside, 1.5f, NavMesh.AllAreas)
                || !NavMesh.SamplePosition(insidePt, out NavMeshHit inside, 1.5f, NavMesh.AllAreas))
            { T.Log($"   (bỏ qua) {door.name}: không có điểm NavMesh hai bên"); continue; }
            tested++;

            float[] minOff = new float[2];
            float[] minOn = new float[2];
            bool[] reached = new bool[2];
            for (int mode = 0; mode < 2; mode++)
            {
                NPCLocomotion.SolidPushEnabled = mode == 1; // 0 = tắt (so sánh), 1 = bật
                float best = 99f;
                bool ok = true;
                for (int leg = 0; leg < 2 && ok; leg++)
                {
                    if (leg == 0) yield return CloseDoor(door);
                    Vector3 from = leg == 0 ? outside.position : inside.position;
                    Vector3 to = leg == 0 ? inside.position : outside.position;
                    Warp(agent, from);
                    yield return 0.4f;
                    NPCActionUtils.MoveTo(agent, to, NPCActionUtils.SpeedFor(enemy.gameObject, 1f), 0.2f);
                    bool arrived = false;
                    for (float t = 0f; t < 20f; t += 0.05f)
                    {
                        yield return 0.05f;
                        Vector3 p = enemy.transform.position;
                        if (Flat(p - doorway) < 1.6f) best = Mathf.Min(best, Clearance(leaf, p));
                        if (Flat(p - to) < 0.6f) { arrived = true; break; }
                    }
                    ok = arrived;
                    NPCActionUtils.Stop(agent);
                }
                if (mode == 0) { minOff[0] = best; reached[0] = ok; }
                else { minOn[0] = best; reached[1] = ok; }
            }
            NPCLocomotion.SolidPushEnabled = true;
            worstOn = Mathf.Min(worstOn, minOn[0]);
            T.Log($"   (thông tin) {door.name}: khoảng cách tới cánh tắt đẩy {minOff[0]:0.000} m, bật đẩy {minOn[0]:0.000} m");
            T.Check(reached[1], $"{door.name}: vào rồi ra khỏi cửa được khi bật lớp đẩy");
            T.Check(minOn[0] >= MinClearance, $"{door.name}: không lấn vào cánh cửa (gần nhất {minOn[0]:0.000} m, cần >= {MinClearance} m)");

            NPCActionUtils.Stop(agent);
            yield return CloseDoor(door);
        }
        NPCLocomotion.SolidPushEnabled = true;
        T.Check(tested > 0, $"đã thử {tested} cửa");

        // ---------- B. NPC đứng yên, cánh cửa quét vào người (người chơi mở cửa về phía NPC) ----------
        float worstSweepOff = 99f, worstSweepOn = 99f;
        foreach (DoorController door in doors.Take(4))
        {
            if (door.State == DoorState.Locked) door.Unlock();
            BoxCollider leaf = FindLeaf(door);
            if (leaf == null) continue;
            Vector3 mid = (door.stackLeft.position + door.stackRight.position) * 0.5f;
            Vector3 room = (door.clearLeft.position + door.clearRight.position) * 0.5f;
            Vector3 outward = Flatten(mid - room).normalized;
            Vector3 midLocal = door.transform.InverseTransformPoint(mid);
            midLocal.z = 0f;
            Vector3 doorway = door.transform.TransformPoint(midLocal);
            Vector3 hinge = door.transform.TransformPoint(door.HingeLocalPosition);
            Vector3 along = Flatten(doorway - hinge).normalized; // dọc cánh đóng, từ bản lề
            Vector3 leafMid = hinge + along * 0.6f;

            for (int side = 0; side < 2; side++)
            for (int mode = 0; mode < 2; mode++)
            {
                NPCLocomotion.SolidPushEnabled = mode == 1;
                Vector3 outDir = side == 0 ? outward : -outward;
                yield return CloseDoor(door);
                Vector3 stand = leafMid + outDir * 0.45f;
                Warp(agent, stand);
                NPCActionUtils.Stop(agent);
                yield return 0.4f;
                // Mở cửa từ phía đối diện NPC: cánh quét về phía NPC.
                Vector3 opener = leafMid - outDir * 1.5f;
                door.Release(door.Occupant);
                door.Request(DoorAction.Open, door, opener);
                float best = 99f;
                for (float t = 0f; t < 2.5f; t += 0.03f)
                {
                    yield return 0.03f;
                    best = Mathf.Min(best, Clearance(leaf, enemy.transform.position));
                }
                door.Release(door);
                if (mode == 0) worstSweepOff = Mathf.Min(worstSweepOff, best); else worstSweepOn = Mathf.Min(worstSweepOn, best);
                T.Log($"   (thông tin) {door.name} phía {side}: đẩy {(mode == 1 ? "bật" : "tắt")} -> gần nhất {best:0.000} m, cửa {door.State} {door.Angle:0}°");
            }
        }
        NPCLocomotion.SolidPushEnabled = true;
        T.Log($"   (thông tin) NPC đứng yên, cánh quét vào: tắt đẩy {worstSweepOff:0.000} m, bật đẩy {worstSweepOn:0.000} m");
        T.Check(worstSweepOn >= MinClearance, $"NPC đứng yên không bị cánh cửa quét xuyên người (gần nhất {worstSweepOn:0.000} m, cần >= {MinClearance} m)");
        T.Log($"   (thông tin) khoảng cách nhỏ nhất mọi cửa khi bật đẩy: {worstOn:0.000} m");
    }

    private static BoxCollider FindLeaf(DoorController door)
    {
        var so = new SerializedObject(door);
        Transform hinge = so.FindProperty("hinge").objectReferenceValue as Transform;
        if (hinge == null) return null;
        return hinge.GetComponentsInChildren<BoxCollider>().FirstOrDefault(c => !c.isTrigger && c.name == "Door");
    }

    /// <summary>Khoảng cách ngang từ tâm thân tới mặt cánh cửa (ở độ cao giữa cánh).</summary>
    private static float Clearance(BoxCollider leaf, Vector3 p)
    {
        Vector3 q = new(p.x, leaf.bounds.center.y, p.z);
        return Vector3.Distance(leaf.ClosestPoint(q), q);
    }

    private static float CloseDoor(DoorController door)
    {
        if (SquadController.IsOpen(door) && door.State != DoorState.Breached)
        {
            door.Release(door.Occupant);
            door.Request(DoorAction.Close, door, door.stackLeft.position);
            door.Release(door);
            return 2f;
        }
        return 0f;
    }

    private static void Warp(NavMeshAgent agent, Vector3 pos)
    {
        if (agent == null || !NavMesh.SamplePosition(pos, out NavMeshHit hit, 2f, NavMesh.AllAreas)) return;
        if (agent.enabled) agent.Warp(hit.position);
        else agent.transform.position = hit.position;
    }

    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    private static Vector3 Flatten(Vector3 v) => new(v.x, 0f, v.z);
}
