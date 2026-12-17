using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: đồng đội tới gần cửa mở cửa (lệnh Open Door), súng sát tường / cánh cửa:
/// - Chỉ hạ súng (low ready): NPCWeaponWallAvoid không xoay thân trên, kéo súng sát ngực tối đa 0.1 m.
/// - Thân trên không bị bẻ ngửa ra sau (ngực không ngả sau hông).
/// - Không giật: hướng ngực đổi mỗi frame không quá ngưỡng.
/// - Thân trên không vặn lệch khỏi thân dưới (hướng ngực so với hướng hông) quá 45°.
/// Tạm tắt nghi phạm / con tin. Chạy: ghi "Teammate.DoorPosture" vào Library/NPCTestRequest.txt.
/// </summary>
[InitializeOnLoad]
public static class TeammateDoorPosturePlayModeTests
{
    private const string DoorName = "Door_Room_1";

    static TeammateDoorPosturePlayModeTests() => T.Register("Teammate.DoorPosture", Run, 90f);

    [MenuItem("Tools/VR SWAT/Tests/Teammate - Door Posture")]
    private static void RunMenu() => T.Run("Teammate.DoorPosture");

    private static IEnumerator<float> Run()
    {
        yield return 1f;
        SquadController squad = SquadController.GetOrCreate();
        Teammate alpha = Teammate.Active.FirstOrDefault(t => t != null && !t.IsDead);
        if (!T.Check(alpha != null, "scene có đồng đội")) yield break;
        foreach (NPC n in NPC.Active.ToList())
            if (n != null && n.Team == Team.Suspect && !n.TryGetComponent(out Teammate _)) n.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.ToList()) if (h != null) h.gameObject.SetActive(false);

        DoorController door = DoorController.All.FirstOrDefault(d => d != null && d.name == DoorName) ?? squad.FindDoorNear(alpha.transform.position, 15f);
        if (!T.Check(door != null, "có cửa đủ điểm stack")) yield break;
        if (door.State == DoorState.Locked) door.Unlock();
        if (SquadController.IsOpen(door))
        {
            door.Request(DoorAction.Close, alpha, door.stackLeft.position);
            for (float t = 0f; t < 4f && SquadController.IsOpen(door); t += 0.25f) yield return 0.25f;
            door.Release(alpha);
        }

        Animator anim = alpha.GetComponentInChildren<Animator>();
        NPCWeaponWallAvoid wall = alpha.GetComponentInChildren<NPCWeaponWallAvoid>();
        Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
        Transform chest = anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest);
        if (!T.Check(hips != null && chest != null && wall != null, "rig người + NPCWeaponWallAvoid")) yield break;
        if (anim.cullingMode != AnimatorCullingMode.AlwaysAnimate) anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        Vector3 roomCenter = (door.clearLeft.position + door.clearRight.position) * 0.5f;
        Vector3 mid = (door.stackLeft.position + door.stackRight.position) * 0.5f;
        Vector3 outward = new Vector3(mid.x - roomCenter.x, 0f, mid.z - roomCenter.z).normalized;
        if (NavMesh.SamplePosition(door.stackLeft.position + outward * 3f, out NavMeshHit hit, 2f, NavMesh.AllAreas)
            && alpha.TryGetComponent(out NavMeshAgent agent)) agent.Warp(hit.position);
        yield return 0.5f;

        T.Check(squad.Issue(SquadCommand.OpenDoor, door, null, door.stackLeft.position, alpha), $"ra lệnh Open Door ({squad.LastRejectReason})");
        float maxLean = 0f, maxJitter = 0f, maxYaw = 0f, maxTwist = 0f, maxPull = 0f, maxLower = 0f;
        int lowerFrames = 0;
        float yawAnimOnly = 0f, yawCorrected = 0f;
        NPCWeaponHolder holder = alpha.GetComponentInChildren<NPCWeaponHolder>();
        Quaternion lastRel = Quaternion.Inverse(hips.rotation) * chest.rotation;
        float lastT = Time.time;
        for (float t = 0f; t < 25f && squad.IsBusy; t += 0.02f)
        {
            yield return 0.02f;
            float dt = Mathf.Max(1e-3f, Time.time - lastT);
            lastT = Time.time;
            Vector3 body = alpha.transform.forward;
            // Ngả ra sau: ngực nằm sau hông theo hướng người đang quay mặt (m).
            float lean = -Vector3.Dot(chest.position - hips.position, new Vector3(body.x, 0f, body.z).normalized);
            maxLean = Mathf.Max(maxLean, lean);
            // Giật: tốc độ đổi tư thế ngực SO VỚI HÔNG (độ/giây), không tính cả người đang quay.
            Quaternion rel = Quaternion.Inverse(hips.rotation) * chest.rotation;
            float chestTurn = Quaternion.Angle(lastRel, rel) / dt;
            lastRel = rel;
            maxJitter = Mathf.Max(maxJitter, chestTurn);
            // Thân trên vặn so với thân dưới (ngang).
            Vector3 cf = Vector3.ProjectOnPlane(chest.forward, Vector3.up), hf = Vector3.ProjectOnPlane(hips.forward, Vector3.up);
            if (cf.sqrMagnitude > 1e-4f && hf.sqrMagnitude > 1e-4f)
            {
                float y = Vector3.Angle(cf, hf);
                maxYaw = Mathf.Max(maxYaw, y);
                if (holder != null && holder.AimCorrectionWeight > 0.01f && !wall.Lowering) yawCorrected = Mathf.Max(yawCorrected, y);
                else yawAnimOnly = Mathf.Max(yawAnimOnly, y);
            }
            maxTwist = Mathf.Max(maxTwist, wall.Twist);
            maxPull = Mathf.Max(maxPull, wall.Pull);
            maxLower = Mathf.Max(maxLower, wall.LowerAngle);
            if (wall.LowerAngle > 1f) lowerFrames++;
        }
        T.Log($"   lệch thân: lúc chỉnh nòng {yawCorrected:0}°, lúc theo anim / hạ súng {yawAnimOnly:0}°");
        T.Log($"   ngả sau lớn nhất {maxLean:0.000} m, đổi hướng ngực nhanh nhất {maxJitter:0} °/s, thân trên lệch thân dưới {maxYaw:0} °, " +
              $"WallAvoid: hạ {maxLower:0}° ({lowerFrames} frame), kéo {maxPull:0.000} m, xoay thân {maxTwist:0}°");
        T.Check(SquadController.IsOpen(door), "cửa được mở");
        T.Check(maxTwist < 1f, $"sát tường không xoay thân trên ({maxTwist:0.0}°)");
        T.Check(maxPull <= 0.101f, $"sát tường chỉ kéo súng sát ngực một chút ({maxPull:0.000} m <= 0.1)");
        T.Check(maxLean < 0.05f, $"thân trên không bị đẩy ngửa ra sau ({maxLean:0.000} m)");
        T.Check(maxJitter < 400f, $"không giật thân trên ({maxJitter:0} °/s)");
        T.Check(maxYaw < 45f, $"thân trên khớp thân dưới ({maxYaw:0}°)");
    }
}
