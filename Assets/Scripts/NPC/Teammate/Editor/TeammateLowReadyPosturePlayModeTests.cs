using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using K = SurrenderKneelPlayModeTests;
using T = NPCPlayModeTests;
using W = WeaponLineOfFirePlayModeTests;

/// <summary>
/// Test Play Mode "Teammate.LowReadyPosture": đường bắn bị chắn thì Teammate hạ súng bằng tay, lưng vẫn thẳng.
/// Ba trường hợp, mỗi trường hợp hai mục:
/// - Enemy sau cửa đóng (Teammate cách cửa 1 m): lưng thẳng khi hạ súng; Enemy hiện ra thì giơ súng lên ngắm lại được.
/// - Hostage đứng giữa Teammate và Enemy: lưng thẳng; nòng hạ, không chĩa vào Hostage.
/// - Player đứng ngay trước mặt (1 m): lưng thẳng; nòng hạ, không chĩa vào Player.
/// </summary>
[InitializeOnLoad]
public static class TeammateLowReadyPosturePlayModeTests
{
    private const float MaxExtraLean = 12f; // lưng được nghiêng thêm so với lúc ngắm thẳng (độ)
    private const float GunRadius = 0.035f;

    static TeammateLowReadyPosturePlayModeTests() => T.Register("Teammate.LowReadyPosture", Run, 60f);

    [MenuItem("Tools/VR SWAT/Tests/Teammate - Low Ready Posture")]
    private static void RunMenu() => T.Run("Teammate.LowReadyPosture");

    private class Stats
    {
        public int Frames, Blocked, Low, AtPerson;
        public float Lean, InBody = float.MinValue, HandGap, MinPitch = 90f, MaxPitch;
        public string Blocker;
    }

    private static Teammate s_Mate;
    private static NavMeshAgent s_Agent;
    private static NPCWeaponHolder s_Gun;
    private static Animator s_Anim;

    private static IEnumerator<float> Run()
    {
        T.ShowTeammates();
        yield return 0.3f;
        s_Mate = Teammate.Active.FirstOrDefault(t => t != null && !t.IsDead);
        NPC enemy = T.FirstSuspect();
        Hostage hostage = T.FirstHostage();
        if (s_Mate == null || enemy == null || hostage == null) { T.Fail("scene thiếu Teammate / Enemy / Hostage"); yield break; }
        foreach (Teammate m in Teammate.Active.Where(m => m != null && m != s_Mate).ToList()) m.gameObject.SetActive(false);
        foreach (NPC n in NPC.Active.Where(n => n != null && n != enemy && n.GetComponent<Teammate>() == null).ToList()) n.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.Where(h => h != null && h != hostage).ToList()) h.gameObject.SetActive(false);
        foreach (SquadController c in UnityEngine.Object.FindObjectsByType<SquadController>(FindObjectsSortMode.None)) c.enabled = false;
        if (NPCMorale.Of(enemy) != null) NPCMorale.Of(enemy).enabled = false;
        if (s_Mate.TryGetComponent(out NPCIdleVariety idle)) idle.enabled = false;
        s_Mate.Invulnerable = true;
        W.Freeze(s_Mate.gameObject);
        W.Freeze(enemy.gameObject);
        W.Freeze(hostage.gameObject);
        s_Agent = s_Mate.GetComponent<NavMeshAgent>();
        s_Gun = s_Mate.GetComponentInChildren<NPCWeaponHolder>();
        s_Anim = s_Gun.GetComponent<Animator>();

        if (!W.FindOpenPair(out Vector3 p, out Vector3 q)) { T.Fail("không có chỗ trống 5 m"); yield break; }
        Vector3 mid = (p + q) * 0.5f, dir = (q - p).normalized, side = Vector3.Cross(Vector3.up, dir);

        // Mốc: ngắm thẳng Enemy, không gì chắn.
        W.Place(s_Mate.gameObject, p);
        W.Place(enemy.gameObject, q);
        W.Place(hostage.gameObject, mid + side * 20f, true);
        K.PlacePlayer(p - dir * 25f);
        var open = new Stats();
        foreach (float w in Observe(enemy.gameObject, open, null)) yield return w;
        Report("mốc, không gì chắn", open);
        float limit = open.Lean + MaxExtraLean;

        // 1. Enemy sau cửa đóng.
        if (FindDoorSpot(out Vector3 front, out Vector3 room))
        {
            W.Place(s_Mate.gameObject, front);
            W.Place(enemy.gameObject, room);
            K.PlacePlayer(front + (front - room).normalized * 25f);
            var s = new Stats();
            foreach (float w in Observe(enemy.gameObject, s, null)) yield return w;
            Report("Enemy sau cửa đóng", s);
            T.Check(s.Blocked == s.Frames && s.Low == s.Frames && s.Lean <= limit,
                $"Enemy: hạ súng mà lưng vẫn thẳng (nghiêng {s.Lean:0}° <= {limit:0}°, hạ súng {s.Low}/{s.Frames} frame, bị {s.Blocker} chắn)");

            W.Place(s_Mate.gameObject, p);
            W.Place(enemy.gameObject, q);
            K.PlacePlayer(p - dir * 25f);
            float ready = -1f;
            for (float t = 0f; t < 2f && ready < 0f; t += Time.deltaTime)
            {
                TeammateNodeUtils.HoldAim(s_Mate, s_Agent, enemy.gameObject);
                yield return 0f;
                Transform m = s_Gun.Weapon.Muzzle;
                if (!s_Gun.IsFireObstructed && Vector3.Angle(m.forward, W.Chest(enemy.gameObject) - m.position) < 4f) ready = t;
            }
            T.Check(ready >= 0f && ready < 1.2f, $"Enemy: hết bị chắn thì giơ súng ngắm lại (sau {ready:0.00} s)");
        }
        else T.Fail("không có cửa đóng để đứng cách 1 m");

        // 2. Hostage đứng giữa.
        W.Place(s_Mate.gameObject, p);
        W.Place(enemy.gameObject, q);
        W.Place(hostage.gameObject, p + dir * 1.5f);
        {
            Collider[] body = hostage.GetComponentsInChildren<Collider>();
            var s = new Stats();
            foreach (float w in Observe(enemy.gameObject, s, r => body.Any(c => c != null && c.enabled && !c.isTrigger && c.Raycast(r, out _, 8f)))) yield return w;
            Report("Hostage đứng giữa", s);
            Judge("Hostage", s, limit);
        }

        // 3. Player đứng ngay trước mặt (thân không có collider: dùng capsule như đạn).
        W.Place(hostage.gameObject, mid + side * 20f, true);
        K.PlacePlayer(p + dir);
        {
            var s = new Stats();
            foreach (float w in Observe(enemy.gameObject, s, HitsPlayer)) yield return w;
            Report("Player đứng trước mặt", s);
            Judge("Player", s, limit);
        }
    }

    private static void Judge(string who, Stats s, float limit)
    {
        T.Check(s.Blocked == s.Frames && s.Lean <= limit, $"{who}: lưng vẫn thẳng (nghiêng {s.Lean:0}° <= {limit:0}°)");
        T.Check(s.Low == s.Frames && s.AtPerson == 0, $"{who}: nòng hạ, không chĩa vào người (hạ {s.Low}/{s.Frames} frame, chĩa vào {s.AtPerson} frame)");
    }

    private static bool HitsPlayer(Ray r)
    {
        Vector3 top = PlayerRig.Head.position - Vector3.up * 0.02f;
        return NPCBullet.RayCapsule(r.origin, r.direction, 8f, top, top - Vector3.up * NPCBullet.PlayerBodyHeight, NPCBullet.PlayerBodyRadius, out _);
    }

    /// <summary>Giữ súng ngắm target 1.5 s cho ổn định, rồi đo 1 s.</summary>
    private static IEnumerable<float> Observe(GameObject target, Stats s, Func<Ray, bool> hitsPerson)
    {
        for (float t = 0f; t < 1.5f; t += Time.deltaTime) { TeammateNodeUtils.HoldAim(s_Mate, s_Agent, target); yield return 0f; }
        Transform hips = s_Anim.GetBoneTransform(HumanBodyBones.Hips), neck = s_Anim.GetBoneTransform(HumanBodyBones.Neck);
        Transform hand = s_Anim.GetBoneTransform(HumanBodyBones.LeftHand);
        for (float t = 0f; t < 1f; t += Time.deltaTime)
        {
            TeammateNodeUtils.HoldAim(s_Mate, s_Agent, target);
            yield return 0f;
            Transform m = s_Gun.Weapon.Muzzle;
            s.Frames++;
            if (s_Gun.IsLineOfFireBlocked) { s.Blocked++; s.Blocker = s_Gun.LineOfFireBlocker; }
            s.Lean = Mathf.Max(s.Lean, Vector3.Angle(neck.position - hips.position, Vector3.up));
            float pitch = Mathf.Asin(Mathf.Clamp(-m.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            s.MinPitch = Mathf.Min(s.MinPitch, pitch);
            s.MaxPitch = Mathf.Max(s.MaxPitch, pitch);
            if (pitch > 20f) s.Low++;
            if (hitsPerson != null && hitsPerson(new Ray(m.position, m.forward))) s.AtPerson++;
            NPCWeaponWallAvoid.MeasureGunInBody(s_Anim, s_Gun.Weapon, GunRadius, out float inFront, out _);
            s.InBody = Mathf.Max(s.InBody, inFront);
            if (s_Gun.Weapon.LeftHandGrip != null) s.HandGap = Mathf.Max(s.HandGap, Vector3.Distance(hand.position, s_Gun.Weapon.LeftHandGrip.position));
        }
    }

    private static void Report(string what, Stats s) =>
        T.Log($"   (thông tin) {what}: lưng nghiêng {s.Lean:0}°, nòng chúc {s.MinPitch:0}-{s.MaxPitch:0}°, súng lấn vào người {s.InBody:0.000} m (âm = còn cách), " +
              $"tay trái cách tay cầm {s.HandGap:0.000} m, bị chắn {s.Blocked}/{s.Frames} ({s.Blocker})");

    /// <summary>Chỗ cách cửa đang đóng khoảng 1 m, đối diện điểm giữa phòng bên kia cửa.</summary>
    private static bool FindDoorSpot(out Vector3 front, out Vector3 room)
    {
        front = room = default;
        foreach (DoorController d in DoorController.All)
        {
            if (d == null || SquadController.IsOpen(d) || !d.stackLeft || !d.stackRight || !d.clearLeft || !d.clearRight) continue;
            Vector3 mid = (d.stackLeft.position + d.stackRight.position) * 0.5f, inside = (d.clearLeft.position + d.clearRight.position) * 0.5f;
            Vector3 outward = Vector3.ProjectOnPlane(mid - inside, Vector3.up).normalized;
            if (!NavMesh.SamplePosition(mid + outward, out NavMeshHit a, 0.15f, NavMesh.AllAreas)) continue;
            if (!NavMesh.SamplePosition(inside, out NavMeshHit b, 0.5f, NavMesh.AllAreas)) continue;
            front = a.position;
            room = b.position;
            return true;
        }
        return false;
    }
}
