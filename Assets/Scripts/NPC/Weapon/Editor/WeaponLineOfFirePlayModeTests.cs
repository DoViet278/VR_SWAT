using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;
using K = SurrenderKneelPlayModeTests;

/// <summary>
/// Test Play Mode "Weapon.LineOfFire" (Main Scene): nòng súng không chĩa xuyên vật chắn, không bắn khi đường bắn bị chắn.
/// 1. Teammate canh Enemy khuất sau tường / đồ vật: LineOfFireBlock = Geometry, đoạn ngực -> điểm nòng chĩa và trục nòng
///    không cắt vật chắn nào (chĩa vào góc khuất / hạ nòng), IsAimSettledOn = false (không bắn).
/// 2. Con tin đứng giữa Teammate và Enemy: Person, nòng hạ xuống (không chĩa vào con tin), không bắn.
/// 3. Con tin tránh ra: đường bắn trống lại, nòng chĩa thẳng ngực Enemy (lệch &lt; 4°), bắn được.
/// 4. Người chơi (thân không có collider) đứng giữa: Person ("Player").
/// 5. Enemy: nhắm người chơi mà con tin đứng giữa -> Person, không bắn; nhắm Teammate khuất sau tường -> Geometry, không bắn.
/// </summary>
[InitializeOnLoad]
public static class WeaponLineOfFirePlayModeTests
{
    static WeaponLineOfFirePlayModeTests() => T.Register("Weapon.LineOfFire", Run, 200f, false);

    [MenuItem("Tools/VR SWAT/Tests/Weapon - Line Of Fire (Main Scene)")]
    private static void RunMenu() => T.Run("Weapon.LineOfFire");

    private class Stats
    {
        public int Frames, Blocked, ClearAimLine, ClearBarrel, Settled, LowMuzzle, MuzzleAtPerson;
        public float MaxErr;
        public readonly HashSet<string> Blockers = new();
        public readonly Dictionary<string, int> BarrelHits = new();
        public readonly HashSet<NPCWeaponHolder.AimBlock> Kinds = new();
    }

    private static IEnumerator<float> Run()
    {
        T.ShowTeammates();
        yield return 0.5f;
        Teammate mate = Teammate.Active.FirstOrDefault(t => t != null && !t.IsDead);
        NPC enemy = T.FirstSuspect();
        Hostage hostage = T.FirstHostage();
        if (!T.Check(mate != null && enemy != null && hostage != null, "scene có Teammate, Enemy, con tin")) yield break;
        foreach (Teammate m in Teammate.Active.Where(m => m != null && m != mate).ToList()) m.gameObject.SetActive(false);
        foreach (NPC n in NPC.Active.Where(n => n != null && n != enemy && n.GetComponent<Teammate>() == null).ToList()) n.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.Where(h => h != null && h != hostage).ToList()) h.gameObject.SetActive(false);
        NPCWeaponHolder mateGun = mate.GetComponentInChildren<NPCWeaponHolder>();
        NPCWeaponHolder enemyGun = enemy.GetComponentInChildren<NPCWeaponHolder>();
        if (!T.Check(mateGun != null && mateGun.HasWeapon && enemyGun != null && enemyGun.HasWeapon, "Teammate và Enemy có súng")) yield break;
        if (enemy.MoraleComponent != null) enemy.MoraleComponent.enabled = false;
        mate.Invulnerable = true;
        enemy.SetMaxHealth(100000f);
        Freeze(mate.gameObject);
        Freeze(enemy.gameObject);
        Freeze(hostage.gameObject);
        NavMeshAgent mateAgent = mate.GetComponent<NavMeshAgent>();
        yield return 0.3f;

        // 1. Khuất sau tường / đồ vật.
        if (T.Check(FindBlockedPair(out Vector3 a, out Vector3 b), "có cặp chỗ đứng bị tường / đồ vật che, đi vòng tới được"))
        {
            Place(hostage.gameObject, a + Vector3.right * 40f, true);
            Place(mate.gameObject, a);
            Place(enemy.gameObject, b);
            K.PlacePlayer(a + (a - b).normalized * 25f);
            var s = new Stats();
            foreach (float w in Observe(mateGun, enemy.gameObject, 2.5f, () => TeammateNodeUtils.HoldAim(mate, mateAgent, enemy.gameObject), s, null, 1.5f)) yield return w;
            Report("Teammate - Enemy khuất sau vật", s);
            T.Check(s.Kinds.Contains(NPCWeaponHolder.AimBlock.Geometry) && s.Blocked >= s.Frames * 0.9f, $"Teammate: nhận ra đường bắn bị vật chắn ({s.Blocked}/{s.Frames} frame, vật chắn {string.Join(", ", s.Blockers)})");
            T.Check(s.ClearAimLine >= s.Frames * 0.95f, $"Teammate: điểm nòng chĩa vào không nằm sau vật chắn ({s.ClearAimLine}/{s.Frames})");
            T.Check(s.ClearBarrel >= s.Frames * 0.95f, $"Teammate: trục nòng không xuyên vật chắn ({s.ClearBarrel}/{s.Frames})");
            T.Check(s.Settled == 0, $"Teammate: không bắn khi mục tiêu khuất (sẵn sàng bắn {s.Settled} frame)");
        }

        // 2-4. Chỗ trống: Teammate - Enemy cách 5 m.
        if (!T.Check(FindOpenPair(out Vector3 p, out Vector3 q), "có chỗ trống 5 m cho Teammate - Enemy")) yield break;
        Place(mate.gameObject, p);
        Place(enemy.gameObject, q);
        Vector3 mid = (p + q) * 0.5f;
        Place(hostage.gameObject, mid);
        Vector3 side = Vector3.Cross(Vector3.up, (q - p).normalized);
        K.PlacePlayer(mid + side * 20f);
        {
            var s = new Stats();
            foreach (float w in Observe(mateGun, enemy.gameObject, 2f, () => TeammateNodeUtils.HoldAim(mate, mateAgent, enemy.gameObject), s, hostage.gameObject)) yield return w;
            Report("Teammate - con tin đứng giữa", s);
            T.Check(s.Kinds.Contains(NPCWeaponHolder.AimBlock.Person) && s.Blocked >= s.Frames * 0.9f, $"Teammate: nhận ra con tin chắn đường bắn ({s.Blocked}/{s.Frames}, {string.Join(", ", s.Blockers)})");
            T.Check(s.LowMuzzle >= s.Frames * 0.8f, $"Teammate: hạ nòng xuống ({s.LowMuzzle}/{s.Frames} frame nòng chúc xuống)");
            T.Check(s.MuzzleAtPerson == 0, $"Teammate: nòng không chĩa vào con tin ({s.MuzzleAtPerson} frame)");
            T.Check(s.Settled == 0, $"Teammate: không bắn qua con tin ({s.Settled} frame)");
        }
        {
            Place(hostage.gameObject, mid + side * 3f);
            var s = new Stats();
            foreach (float w in Observe(mateGun, enemy.gameObject, 1f, () => TeammateNodeUtils.HoldAim(mate, mateAgent, enemy.gameObject), s, null, 2.5f)) yield return w;
            Report("Teammate - con tin tránh ra", s);
            T.Check(s.Blocked == 0, $"Teammate: đường bắn trống lại ({s.Blocked} frame bị chắn)");
            T.Check(s.MaxErr < 4f, $"Teammate: nòng chĩa thẳng ngực Enemy (lệch lớn nhất {s.MaxErr:0.0}°)");
            T.Check(s.Settled > 0, "Teammate: sẵn sàng bắn khi đường bắn trống");
        }
        {
            Place(hostage.gameObject, mid + side * 20f, true);
            K.PlacePlayer(mid);
            var s = new Stats();
            foreach (float w in Observe(mateGun, enemy.gameObject, 1.5f, () => TeammateNodeUtils.HoldAim(mate, mateAgent, enemy.gameObject), s, null)) yield return w;
            Report("Teammate - người chơi đứng giữa", s);
            T.Check(s.Kinds.Contains(NPCWeaponHolder.AimBlock.Person) && s.Blockers.Contains("Player"), $"Teammate: nhận ra người chơi chắn đường bắn ({string.Join(", ", s.Blockers)})");
            T.Check(s.Settled == 0, $"Teammate: không bắn qua người chơi ({s.Settled} frame)");
        }

        // 5. Enemy.
        mateGun.StopAiming();
        {
            // Enemy nhắm người chơi (đứng chỗ Teammate), con tin đứng giữa.
            mate.gameObject.SetActive(false);
            K.PlacePlayer(p);
            Place(hostage.gameObject, mid);
            Transform cam = Camera.main != null ? Camera.main.transform : null;
            GameObject player = cam != null ? cam.root.gameObject : null;
            if (T.Check(player != null, "có rig người chơi"))
            {
                var s = new Stats();
                foreach (float w in Observe(enemyGun, player, 2f, () => { enemy.transform.rotation = Quaternion.LookRotation(Flat(enemyGun.LookPointFor(Chest(player)) - enemy.transform.position)); enemyGun.KeepAiming(player); }, s, hostage.gameObject)) yield return w;
                Report("Enemy - con tin đứng giữa người chơi", s);
                T.Check(s.Kinds.Contains(NPCWeaponHolder.AimBlock.Person), $"Enemy: nhận ra con tin chắn đường bắn ({string.Join(", ", s.Blockers)})");
                T.Check(s.MuzzleAtPerson == 0 && s.Settled == 0, $"Enemy: không chĩa / không bắn vào con tin (chĩa {s.MuzzleAtPerson}, sẵn sàng bắn {s.Settled} frame)");
            }
            mate.gameObject.SetActive(true);
            Freeze(mate.gameObject);
        }
        if (FindBlockedPair(out Vector3 a2, out Vector3 b2))
        {
            Place(hostage.gameObject, a2 + Vector3.right * 40f, true);
            Place(mate.gameObject, b2);
            Place(enemy.gameObject, a2);
            K.PlacePlayer(a2 + (a2 - b2).normalized * 25f);
            var s = new Stats();
            foreach (float w in Observe(enemyGun, mate.gameObject, 2.5f, () => { enemy.transform.rotation = Quaternion.LookRotation(Flat(enemyGun.LookPointFor(Chest(mate.gameObject)) - enemy.transform.position)); enemyGun.KeepAiming(mate.gameObject); }, s, null, 1.5f)) yield return w;
            Report("Enemy - Teammate khuất sau vật", s);
            T.Check(s.Kinds.Contains(NPCWeaponHolder.AimBlock.Geometry), $"Enemy: nhận ra đường bắn bị vật chắn ({string.Join(", ", s.Blockers)})");
            T.Check(s.ClearBarrel >= s.Frames * 0.95f, $"Enemy: trục nòng không xuyên vật chắn ({s.ClearBarrel}/{s.Frames})");
            T.Check(s.Settled == 0, $"Enemy: không bắn xuyên tường / cửa ({s.Settled} frame sẵn sàng bắn)");
        }
    }

    // ---------- Đo ----------

    private static IEnumerable<float> Observe(NPCWeaponHolder gun, GameObject target, float duration, System.Action drive, Stats s, GameObject person, float settle = 0.6f)
    {
        for (float t = 0f; t < settle; t += Time.deltaTime) { drive(); yield return 0f; }
        Transform self = gun.GetComponentInParent<NPCAgentBase>() != null ? gun.GetComponentInParent<NPCAgentBase>().transform : gun.transform;
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            drive();
            yield return 0f;
            Transform m = gun.Weapon.Muzzle;
            s.Frames++;
            if (gun.IsLineOfFireBlocked)
            {
                s.Blocked++;
                s.Kinds.Add(gun.LineOfFireBlock);
                if (gun.LineOfFireBlocker != null) s.Blockers.Add(gun.LineOfFireBlocker);
            }
            Vector3 chest = Chest(self.gameObject);
            Vector3 resolved = gun.ResolvedAimPoint;
            if (TeammateNodeUtils.ClearShot(chest, resolved, self, null)) s.ClearAimLine++;
            float reach = Mathf.Max(0.5f, Vector3.Distance(m.position, resolved) - 0.1f);
            if (Physics.Raycast(m.position, m.forward, out RaycastHit hit, reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) == false
                || hit.collider.transform.IsChildOf(self) || (hit.collider.attachedRigidbody != null && !hit.collider.attachedRigidbody.isKinematic)
                || hit.collider.bounds.size.magnitude < 0.3f
                || hit.normal.y > 0.7f /* chạm sàn: đang hạ nòng chĩa xuống sàn, đúng ý */ || hit.distance > reach - 0.4f)
                s.ClearBarrel++;
            else
            {
                string key = $"{hit.collider.name} @{hit.distance:0.00}/{reach:0.00}m dốc {m.forward.y:0.00} điểm {resolved.y - self.position.y:0.00}";
                s.BarrelHits[key] = s.BarrelHits.TryGetValue(key, out int c) ? c + 1 : 1;
            }
            if (gun.IsAimSettledOn(target)) s.Settled++;
            if (m.forward.y < -0.35f) s.LowMuzzle++;
            if (person != null && Physics.Raycast(m.position, m.forward, out RaycastHit ph, 8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                && ph.collider.transform.IsChildOf(person.transform))
                s.MuzzleAtPerson++;
            if (!gun.IsLineOfFireBlocked) s.MaxErr = Mathf.Max(s.MaxErr, Vector3.Angle(m.forward, Chest(target) - m.position));
        }
    }

    private static void Report(string what, Stats s) =>
        T.Log($"   (thông tin) {what}: {s.Frames} frame, bị chắn {s.Blocked} ({string.Join("/", s.Kinds)}; {string.Join(", ", s.Blockers)}), " +
              $"đường ngắm trống {s.ClearAimLine}, trục nòng trống {s.ClearBarrel}, nòng chúc xuống {s.LowMuzzle}, nòng vào người {s.MuzzleAtPerson}, sẵn sàng bắn {s.Settled}, lệch khi trống {s.MaxErr:0.0}°" + (s.BarrelHits.Count > 0 ? "; nòng chạm: " + string.Join(" | ", s.BarrelHits.OrderByDescending(x => x.Value).Take(4).Select(x => $"{x.Key} ×{x.Value}")) : ""));

    private static Vector3 Chest(GameObject go)
    {
        if (SwatPlayerHealth.Of(go) != null && Teammate.PlayerHead != null) return Teammate.PlayerHead.position - Vector3.up * 0.45f;
        Animator a = go.GetComponentInChildren<Animator>();
        Transform c = a != null && a.isHuman ? a.GetBoneTransform(HumanBodyBones.Chest) : null;
        return c != null ? c.position : NPCConditionUtils.CenterOf(go);
    }

    // ---------- Chỗ đứng ----------

    /// <summary>Hai chỗ trên NavMesh cách 3-8 m, cùng tầng, đường ngực - ngực bị tường / đồ vật (tĩnh) chắn, đi vòng tới được.</summary>
    private static bool FindBlockedPair(out Vector3 a, out Vector3 b)
    {
        a = b = default;
        NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
        var path = new NavMeshPath();
        for (int i = 0; i < 800; i++)
        {
            if (!RandomNav(tri, out Vector3 p)) continue;
            Vector3 dir = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward;
            if (!NavMesh.SamplePosition(p + dir * Random.Range(3f, 8f), out NavMeshHit h, 0.5f, NavMesh.AllAreas)) continue;
            Vector3 q = h.position;
            if (Mathf.Abs(q.y - p.y) > 0.3f) continue;
            // Đứng giữa phòng (cách mép NavMesh / tường >= 0.6 m): sát tường thì súng do NPCWeaponWallAvoid lo, không thuộc test này.
            if (!NavMesh.FindClosestEdge(p, out NavMeshHit ep, NavMesh.AllAreas) || ep.distance < 0.6f) continue;
            if (!NavMesh.FindClosestEdge(q, out NavMeshHit eq, NavMesh.AllAreas) || eq.distance < 0.6f) continue;
            if (!StaticBlocked(p + Vector3.up * 1.35f, q + Vector3.up * 1.3f)) continue;
            if (!NavMesh.CalculatePath(p, q, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete || path.corners.Length < 3) continue;
            float len = 0f;
            for (int k = 1; k < path.corners.Length; k++) len += Vector3.Distance(path.corners[k - 1], path.corners[k]);
            if (len > 14f || path.corners.Any(c => Mathf.Abs(c.y - p.y) > 0.4f)) continue;
            a = p;
            b = q;
            return true;
        }
        return false;
    }

    /// <summary>Hai chỗ cách 5 m, đường giữa trống và rộng (đủ đặt con tin / người chơi đứng giữa).</summary>
    private static bool FindOpenPair(out Vector3 a, out Vector3 b)
    {
        a = b = default;
        NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
        for (int i = 0; i < 800; i++)
        {
            if (!RandomNav(tri, out Vector3 p)) continue;
            Vector3 dir = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward;
            if (!NavMesh.SamplePosition(p + dir * 5f, out NavMeshHit h, 0.3f, NavMesh.AllAreas)) continue;
            Vector3 q = h.position;
            if (Mathf.Abs(q.y - p.y) > 0.1f || NavMesh.Raycast(p, q, out _, NavMesh.AllAreas)) continue;
            Vector3 side = Vector3.Cross(Vector3.up, Flat(q - p).normalized);
            Vector3 mid = (p + q) * 0.5f;
            if (NavMesh.Raycast(mid, mid + side * 3f, out _, NavMesh.AllAreas)) continue; // chỗ cho con tin tránh ra
            if (Physics.SphereCastAll(p + Vector3.up * 1.3f, 0.4f, Flat(q - p).normalized, 5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                .Any(x => x.collider.GetComponentInParent<NPCAgentBase>() == null && (x.collider.attachedRigidbody == null || x.collider.attachedRigidbody.isKinematic)))
                continue;
            a = p;
            b = q;
            return true;
        }
        return false;
    }

    private static bool RandomNav(NavMeshTriangulation tri, out Vector3 p)
    {
        p = default;
        if (tri.indices.Length == 0) return false;
        int t = Random.Range(0, tri.indices.Length / 3) * 3;
        Vector3 a = tri.vertices[tri.indices[t]], b = tri.vertices[tri.indices[t + 1]], c = tri.vertices[tri.indices[t + 2]];
        float u = Random.value, v = Random.value;
        if (u + v > 1f) { u = 1f - u; v = 1f - v; }
        if (!NavMesh.SamplePosition(a + (b - a) * u + (c - a) * v, out NavMeshHit hit, 0.3f, NavMesh.AllAreas)) return false;
        p = hit.position;
        return true;
    }

    private static bool StaticBlocked(Vector3 from, Vector3 to)
    {
        Vector3 d = to - from;
        foreach (RaycastHit h in Physics.RaycastAll(from, d.normalized, d.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            Collider c = h.collider;
            if (c.GetComponentInParent<NPCAgentBase>() != null || SwatPlayerHealth.Of(c.gameObject) != null) continue;
            if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue;
            if (c.bounds.size.magnitude < 0.3f) continue;
            return true;
        }
        return false;
    }

    private static void Place(GameObject go, Vector3 at, bool anywhere = false)
    {
        if (go.TryGetComponent(out NavMeshAgent ag) && ag.enabled && !anywhere && ag.Warp(at)) { ag.ResetPath(); return; }
        if (ag != null && ag.enabled && anywhere && NavMesh.SamplePosition(at, out NavMeshHit h, 30f, NavMesh.AllAreas)) { ag.Warp(h.position); return; }
        go.transform.position = at;
    }

    private static void Freeze(GameObject go)
    {
        if (go.TryGetComponent(out Unity.Behavior.BehaviorGraphAgent g)) g.enabled = false;
        if (go.TryGetComponent(out NavMeshAgent ag) && ag.enabled && ag.isOnNavMesh) ag.ResetPath();
        Animator a = go.GetComponentInChildren<Animator>();
        if (a != null) a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        if (go.TryGetComponent(out NPCNoiseAttention na)) na.enabled = false;
    }

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
}
