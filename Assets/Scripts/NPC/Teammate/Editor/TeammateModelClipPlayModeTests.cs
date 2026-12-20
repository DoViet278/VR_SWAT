using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using T = NPCPlayModeTests;

/// <summary>
/// Chẩn đoán: model đồng đội có đâm xuyên cửa / tường khi làm việc quanh cửa không. Với mỗi cửa, ra lệnh StackUp rồi
/// OpenAndClear; mỗi 0.05 s lấy vị trí các xương (đầu, vai, khuỷu, tay, gối, bàn chân, hông, ngực) + đầu nòng súng,
/// đếm số lần điểm nằm trong collider tĩnh / cánh cửa (độ sâu = bán kính thử - khoảng cách tới bề mặt).
/// Chạy: NPCPlayModeTests.Run("Teammate.ModelClip").
/// </summary>
[InitializeOnLoad]
public static class TeammateModelClipPlayModeTests
{
    private const float ProbeRadius = 0.05f;
    static TeammateModelClipPlayModeTests() => T.Register("Teammate.ModelClip", Test, 500f);

    private static readonly HumanBodyBones[] Bones =
    {
        HumanBodyBones.Head, HumanBodyBones.Hips, HumanBodyBones.Chest, HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder,
        HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm, HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
        HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
    };

    private class Rec { public int Frames; public float Depth; public string Phase; public Vector3 At; public string Clips; public float Gap; }
    private static SphereCollider s_probe;

    private static IEnumerator<float> Test()
    {
        SquadController squad = SquadController.GetOrCreate();
        Teammate alpha = Teammate.Active.FirstOrDefault(t => t.Slot == 0);
        Teammate bravo = Teammate.Active.FirstOrDefault(t => t != alpha);
        if (!T.Check(alpha != null && bravo != null, "scene có 2 đồng đội")) yield break;
        foreach (NPC n in NPC.Active.Where(n => n != null && n.GetComponent<Teammate>() == null).ToList()) n.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.Where(h => h != null).ToList()) h.gameObject.SetActive(false);
        List<DoorController> doors = DoorController.All.Where(d => d != null && d.stackLeft != null && d.clearLeft != null).OrderBy(d => d.name).ToList();
        if (!T.Check(doors.Count > 0, $"scene có cửa ({doors.Count})")) yield break;
        T.MovePlayerAway(doors[0].transform.position, 30f);

        var pg = new GameObject("ClipProbe"); s_probe = pg.AddComponent<SphereCollider>(); s_probe.radius = ProbeRadius;
        var total = new Dictionary<string, Rec>();
        foreach (DoorController door in doors)
        {
            if (door.State == DoorState.Locked) door.Unlock();
            if (SquadController.IsOpen(door) && door.State != DoorState.Breached)
            {
                door.Request(DoorAction.Close, alpha, door.stackLeft.position);
                for (float w = 0f; w < 4f && SquadController.IsOpen(door); w += 0.25f) yield return 0.25f;
                door.Release(alpha);
            }
            Vector3 mid = (door.stackLeft.position + door.stackRight.position) * 0.5f;
            Vector3 room = (door.clearLeft.position + door.clearRight.position) * 0.5f;
            Vector3 outward = new Vector3(mid.x - room.x, 0f, mid.z - room.z).normalized;
            Warp(alpha, door.stackLeft.position + outward * 2.5f);
            Warp(bravo, door.stackRight.position + outward * 2.5f);
            yield return 0.8f;
            Vector3 issuer = mid + outward * 1.5f + Vector3.up * 1.6f;

            var phases = new[] { (SquadCommand.StackUp, 7f), (SquadCommand.OpenAndClear, 22f) };
            foreach (var (cmd, dur) in phases)
            {
                bool ok = squad.Issue(cmd, door, false, issuer);
                T.Log($"   {door.name}: {cmd} -> {(ok ? "ok" : "bị từ chối: " + squad.LastRejectReason)}");
                if (!ok) continue;
                for (float t = 0f; t < dur; t += 0.05f)
                {
                    yield return 0.05f;
                    foreach (Teammate m in new[] { alpha, bravo }) Sample(m, $"{door.name}/{cmd}", total);
                    if (cmd == SquadCommand.OpenAndClear && !squad.IsBusy && t > 6f) break;
                }
            }
        }

        T.Log("   --- tổng kết (độ sâu = m xuyên vào collider; chỉ in cái >= 1 frame) ---");
        foreach (var kv in total.OrderByDescending(k => k.Value.Depth).Take(25))
            T.Log($"   {kv.Key}: {kv.Value.Frames} frame, sâu nhất {kv.Value.Depth:0.000} m tại {kv.Value.At} [{kv.Value.Phase}] clip: {kv.Value.Clips}");
        float worst = total.Count > 0 ? total.Values.Max(r => r.Depth) : 0f;
        Object.Destroy(pg);
        T.Check(worst < 0.05f, $"model không xuyên cửa / tường quá 5 cm (xấu nhất {worst:0.000} m, {total.Count} cặp xương-vật)");
    }

    private static void Sample(Teammate m, string phase, Dictionary<string, Rec> total)
    {
        Animator a = m.GetComponentInChildren<Animator>();
        if (a == null || !a.isHuman) return;
        var pts = new List<(string, Vector3)>();
        foreach (HumanBodyBones b in Bones)
        {
            Transform t = a.GetBoneTransform(b);
            if (t != null) pts.Add((b.ToString(), t.position));
        }
        NPCWeapon w = m.GetComponentInChildren<NPCWeapon>();
        if (w != null && w.Muzzle != null) { pts.Add(("Muzzle", w.Muzzle.position)); pts.Add(("GunMid", Vector3.Lerp(w.Muzzle.position, w.transform.position, 0.5f))); }
        foreach (Renderer r in new Renderer[0])
            if (r is not SkinnedMeshRenderer && r.name.ToLower().Contains("muzzle")) pts.Add(("Muzzle", r.bounds.center));
        foreach (var (name, p) in pts)
        {
            if (p.y < m.transform.position.y + 0.25f) continue; // sát sàn
            int n = Physics.OverlapSphereNonAlloc(p, ProbeRadius, s_buf, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = s_buf[i];
                if (c.transform.IsChildOf(m.transform) || c.GetComponentInParent<NPCLocomotion>() != null
                    || c.GetComponentInParent<CharacterController>() != null) continue;
                bool door = c.GetComponentInParent<DoorController>() != null;
                if (!door && !(c.attachedRigidbody == null && c.gameObject.isStatic)) continue;
                s_probe.transform.position = p;
                if (!Physics.ComputePenetration(s_probe, p, Quaternion.identity, c, c.transform.position, c.transform.rotation, out _, out float pen)) continue;
                float dist = pen;
                float depth = dist - ProbeRadius; // tâm xương nằm sâu trong vật bao nhiêu (<= 0: chỉ chạm mặt)
                if (depth <= 0.02f) continue;
                string key = $"{m.CallSign}.{name} vs {c.name}";
                if (!total.TryGetValue(key, out Rec r)) total[key] = r = new Rec();
                r.Frames++;
                if (depth >= r.Depth) { r.Depth = depth; r.Phase = phase; r.At = p; r.Clips = Clips(a); }
            }
        }
    }

    private static readonly Collider[] s_buf = new Collider[32];

    private static string Clips(Animator a)
    {
        var l = new List<string>();
        for (int i = 0; i < a.layerCount; i++)
            foreach (AnimatorClipInfo ci in a.GetCurrentAnimatorClipInfo(i)) if (ci.weight > 0.3f && a.GetLayerWeight(i) > 0.01f) l.Add($"L{i}:{ci.clip.name}");
        return string.Join(",", l);
    }

    private static void Warp(Component c, Vector3 pos)
    {
        if (!NavMesh.SamplePosition(pos, out NavMeshHit hit, 2f, NavMesh.AllAreas)) return;
        if (c.TryGetComponent(out NavMeshAgent a) && a.enabled) a.Warp(hit.position);
        else c.transform.position = hit.position;
    }
}
