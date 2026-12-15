using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode:
/// Weapon.DropPhysics: Enemy đầu hàng thả súng -> súng có Rigidbody + collider ôm sát (dài, dẹt), rơi xuống và nằm
///   ngang / nghiêng trên sàn, không đứng thẳng. Chạy vài lần vì lực xoay ngẫu nhiên.
/// </summary>
[InitializeOnLoad]
public static class WeaponDropPlayModeTests
{
    private const string EnemyPrefab = "Assets/Prefabs/NPC/Enemy.prefab";

    static WeaponDropPlayModeTests()
    {
        T.Register("Weapon.DropPhysics", DropPhysics, 90f, true);
        T.Register("Weapon.DropNearWall", DropNearWall, 180f, true);
    }

    [MenuItem("Tools/VR SWAT/Tests/Weapon - Drop Near Wall")]
    private static void RunWall() => T.Run("Weapon.DropNearWall");

    /// <summary>
    /// NPC đứng sát tường (sát nhất NavMesh cho phép) theo 4 hướng, đầu hàng hoặc chết: súng phải rơi xuống sàn,
    /// không mắc trên tường, không cắm vào tường.
    /// </summary>
    private static IEnumerator<float> DropNearWall()
    {
        List<Teammate> mates = T.ShowTeammates();
        Vector3 anchor = mates.Count > 0 ? mates[0].transform.position : Camera.main.transform.position;
        foreach (Teammate m in mates) m.gameObject.SetActive(false);
        T.MovePlayerAway(anchor, 40f);

        if (!T.Check(FindWallSpot(anchor, out Vector3 spot, out Vector3 wallNormal, out Collider wall), "tìm được chỗ đứng sát tường")) yield break;
        T.Log($"   (thông tin) tường {wall.name} ({wall.GetType().Name}), NPC cách tường {DistToWall(spot, wallNormal, wall):0.00} m");

        var cases = new (string name, float yaw)[] { ("mặt vào tường", 180f), ("tường bên phải", 90f), ("lưng vào tường", 0f), ("chéo 45°", 135f) };
        int ok = 0, total = 0;
        NPCWeapon keep = null;
        foreach (bool die in new[] { false, true })
        {
            foreach (var c in cases)
            {
                string label = $"{(die ? "chết" : "đầu hàng")}, {c.name}";
                GameObject go = Spawn(EnemyPrefab, spot);
                NPC e = go != null ? go.GetComponent<NPC>() : null;
                if (!T.Check(e != null, $"{label}: sinh Enemy")) continue;
                yield return 1.2f;
                if (e.TryGetComponent(out Unity.Behavior.BehaviorGraphAgent g)) g.enabled = false;
                if (e.MoraleComponent != null) e.MoraleComponent.enabled = false;
                if (e.TryGetComponent(out NavMeshAgent agent) && agent.enabled) { agent.Warp(spot); agent.isStopped = true; agent.updateRotation = false; }
                // yaw 0 = quay lưng vào tường (nhìn theo pháp tuyến), 180 = mặt vào tường.
                e.transform.rotation = Quaternion.AngleAxis(c.yaw, Vector3.up) * Quaternion.LookRotation(Vector3.ProjectOnPlane(wallNormal, Vector3.up));
                yield return 0.3f;
                NPCWeapon w = e.GetComponentInChildren<NPCWeapon>();
                if (!T.Check(w != null, $"{label}: có súng")) { Object.Destroy(go); continue; }

                if (die) e.ApplyDamage(DamageInfo.Bullet(100000f, e.transform.position + e.transform.forward * 3f + Vector3.up * 1.4f).WithZone(HitZone.Torso));
                else e.Surrender();
                yield return die ? 7f : 6f;

                total++;
                bool detached = w.transform.parent == null;
                Bounds b = GunBounds(w);
                float gap = FloorGap(w, b, out Vector3 floorPoint);
                float pen = MaxPenetration(w, wall);
                NPCDroppedWeapon d = w.GetComponent<NPCDroppedWeapon>();
                Rigidbody body = w.GetComponent<Rigidbody>();
                bool good = detached && gap < 0.08f && pen < 0.02f;
                if (good) ok++;
                T.Log($"   {label}: đáy súng cách sàn {gap:0.00} m, cao tâm {b.center.y - floorPoint.y:0.00} m, cắm tường {pen:0.000} m, " +
                      $"gỡ kẹt {(d != null ? d.UnstuckCount : -1)} lần ({(d != null ? d.LastUnstick : "")}), v {(body != null ? body.linearVelocity.magnitude : -1f):0.00}");
                T.Check(good, $"{label}: súng rơi xuống sàn, không mắc / cắm vào tường");
                if (keep == null && d != null) keep = w; // giữ 1 khẩu cho ca ép kẹt bên dưới
                else Object.Destroy(w.gameObject);
                Object.Destroy(go);
                yield return 0.3f;
            }
        }
        T.Log($"   (thông tin) {ok}/{total} lần súng nằm trên sàn");

        // Ca ép kẹt: cắm ngang khẩu súng (nòng đâm vào tường) ở độ cao 1.1 m, vận tốc 0 -> phải tự xuống sàn.
        if (keep != null)
        {
            Rigidbody kb = keep.GetComponent<Rigidbody>();
            NPCDroppedWeapon kd = keep.GetComponent<NPCDroppedWeapon>();
            Vector3 wallPoint = spot - wallNormal * DistToWall(spot, wallNormal, wall) + Vector3.up * 1.1f;
            Quaternion rot = Quaternion.LookRotation(-wallNormal, Vector3.up);
            kb.position = keep.transform.position = wallPoint + wallNormal * 0.15f;
            kb.rotation = keep.transform.rotation = rot;
            kb.linearVelocity = kb.angularVelocity = Vector3.zero;
            Physics.SyncTransforms();
            float pen0 = MaxPenetration(keep, wall);
            int unstuck0 = kd.UnstuckCount;
            kd.Rearm();
            yield return 6f;
            Bounds kbnd = GunBounds(keep);
            float kgap = FloorGap(keep, kbnd, out _);
            float kpen = MaxPenetration(keep, wall);
            T.Log($"   ép kẹt: cắm tường lúc đầu {pen0:0.00} m -> {kpen:0.000} m, đáy súng cách sàn {kgap:0.00} m, " +
                  $"gỡ kẹt {kd.UnstuckCount - unstuck0} lần ({kd.LastUnstick}); theo dõi {kd.enabled}, nằm yên {kd.Settled}, " +
                  $"ngủ {kb.IsSleeping()}, v {kb.linearVelocity.magnitude:0.00}, w {kb.angularVelocity.magnitude:0.00}, đỡ dưới {kd.HasSupportBelow()}, kinematic {kb.isKinematic}");
            T.Check(kgap < 0.08f && kpen < 0.02f, "ép kẹt: súng cắm trên tường tự rơi xuống sàn");
            Object.Destroy(keep.gameObject);
        }
    }

    private static Bounds GunBounds(NPCWeapon w)
    {
        Bounds b = new(w.transform.position, Vector3.zero);
        bool first = true;
        foreach (Collider c in w.GetComponentsInChildren<Collider>())
        {
            if (first) { b = c.bounds; first = false; }
            else b.Encapsulate(c.bounds);
        }
        return b;
    }

    /// <summary>Khoảng cách đáy súng tới mặt sàn ngay dưới tâm súng (bỏ qua chính súng và người).</summary>
    private static float FloorGap(NPCWeapon w, Bounds b, out Vector3 floorPoint)
    {
        floorPoint = b.center + Vector3.down * 10f;
        RaycastHit[] hits = Physics.RaycastAll(b.center, Vector3.down, 5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        foreach (RaycastHit h in hits)
        {
            if (h.collider.transform.IsChildOf(w.transform) || h.collider.GetComponentInParent<NPCAgentBase>() != null) continue;
            if (h.normal.y < 0.6f || h.distance >= best) continue;
            best = h.distance;
            floorPoint = h.point;
        }
        return best == float.MaxValue ? 99f : Mathf.Max(0f, b.min.y - floorPoint.y);
    }

    private static float MaxPenetration(NPCWeapon w, Collider wall)
    {
        float max = 0f;
        foreach (Collider c in w.GetComponentsInChildren<Collider>())
            if (Physics.ComputePenetration(c, c.transform.position, c.transform.rotation, wall, wall.transform.position, wall.transform.rotation, out _, out float d))
                max = Mathf.Max(max, d);
        return max;
    }

    private static float DistToWall(Vector3 spot, Vector3 normal, Collider wall)
    {
        Vector3 from = spot + Vector3.up * 1f;
        return wall.Raycast(new Ray(from, -normal), out RaycastHit h, 5f) ? h.distance : -1f;
    }

    /// <summary>Điểm NavMesh sát một bức tường (thẳng đứng, không có Rigidbody) gần anchor, sàn phẳng xung quanh.</summary>
    private static bool FindWallSpot(Vector3 anchor, out Vector3 spot, out Vector3 normal, out Collider wall)
    {
        spot = normal = default;
        wall = null;
        float best = float.MaxValue;
        for (int r = 0; r < 4; r++)
        {
            Vector3 from = anchor + Quaternion.Euler(0f, r * 90f, 0f) * Vector3.forward * r * 1.5f + Vector3.up * 1f;
            for (int i = 0; i < 16; i++)
            {
                Vector3 d = Quaternion.Euler(0f, i * 22.5f, 0f) * Vector3.forward;
                if (!Physics.Raycast(from, d, out RaycastHit h, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                if (h.rigidbody != null || Mathf.Abs(h.normal.y) > 0.2f || h.collider.GetComponentInParent<NPCAgentBase>() != null) continue;
                if (!NavMesh.SamplePosition(h.point + h.normal * 0.3f - Vector3.up * 1f, out NavMeshHit nh, 0.6f, NavMesh.AllAreas)) continue;
                Vector3 n = Vector3.ProjectOnPlane(h.normal, Vector3.up).normalized;
                // Tường phải liền một đoạn rộng (không phải mép cửa): dò thêm 2 bên.
                Vector3 side = Vector3.Cross(Vector3.up, n);
                if (!Physics.Raycast(nh.position + Vector3.up + side * 0.5f, -n, 1.2f) || !Physics.Raycast(nh.position + Vector3.up - side * 0.5f, -n, 1.2f)) continue;
                float dist = Vector3.Distance(nh.position, anchor);
                if (dist < best) { best = dist; spot = nh.position; normal = n; wall = h.collider; }
            }
        }
        return wall != null;
    }

    [MenuItem("Tools/VR SWAT/Tests/Weapon - Drop Physics")]
    private static void Run() => T.Run("Weapon.DropPhysics");

    private static IEnumerator<float> DropPhysics()
    {
        List<Teammate> mates = T.ShowTeammates();
        Vector3 anchor = mates.Count > 0 ? mates[0].transform.position : Camera.main.transform.position;
        foreach (Teammate m in mates) m.gameObject.SetActive(false);
        T.MovePlayerAway(anchor, 40f);

        const int count = 4;
        var enemies = new List<NPC>();
        var guns = new List<NPCWeapon>();
        for (int i = 0; i < count; i++)
        {
            GameObject go = Spawn(EnemyPrefab, anchor + Quaternion.Euler(0f, i * 90f, 0f) * Vector3.forward * 2.5f);
            NPC e = go != null ? go.GetComponent<NPC>() : null;
            if (e == null) continue;
            enemies.Add(e);
        }
        if (!T.Check(enemies.Count == count, $"sinh {count} Enemy")) yield break;
        yield return 1.5f;
        foreach (NPC e in enemies)
        {
            if (e.TryGetComponent(out Unity.Behavior.BehaviorGraphAgent g)) g.enabled = false;
            if (e.MoraleComponent != null) e.MoraleComponent.enabled = false;
            NPCWeapon w = e.GetComponentInChildren<NPCWeapon>();
            guns.Add(w);
            e.Surrender();
        }
        T.Check(guns.TrueForAll(w => w != null), "mỗi Enemy có súng");
        yield return 6f; // anim thả súng (~1.5 s) + súng rơi và nằm yên

        int lying = 0;
        for (int i = 0; i < count; i++)
        {
            NPCWeapon w = guns[i];
            if (w == null) continue;
            bool detached = w.transform.parent == null;
            bool hasBody = w.TryGetComponent(out Rigidbody body) && !body.isKinematic;
            Collider[] cols = w.GetComponentsInChildren<Collider>();
            Bounds b = new(w.transform.position, Vector3.zero);
            foreach (Collider c in cols) b.Encapsulate(c.bounds);
            // Nòng súng (trục dài nhất của collider ghép) gần song song mặt đất = nằm, không đứng thẳng.
            Vector3 longAxis = LongestLocalAxis(w);
            float upDot = Mathf.Abs(Vector3.Dot(longAxis, Vector3.up));
            bool flat = upDot < 0.5f;       // nghiêng < 30° so với phương thẳng đứng thì coi là đứng
            bool low = b.size.y < 0.35f;     // nằm trên sàn: chiều cao bao ngoài thấp
            float speed = hasBody ? body.linearVelocity.magnitude : -1f;
            T.Log($"   súng {i}: tách tay {detached}, rigidbody {hasBody}, {cols.Length} collider, " +
                  $"cao {b.size.y:0.00} m (rộng {b.size.x:0.00} x {b.size.z:0.00}), |nòng·up| {upDot:0.00}, vận tốc {speed:0.00}, y {w.transform.position.y:0.00}");
            T.Check(detached && hasBody && cols.Length > 0, $"súng {i}: rời tay, có Rigidbody + collider");
            if (flat && low) lying++;
        }
        T.Check(lying == count, $"súng nằm trên sàn (không đứng thẳng): {lying}/{count}");

        foreach (NPC e in enemies) if (e != null) Object.Destroy(e.gameObject);
        foreach (NPCWeapon w in guns) if (w != null) Object.Destroy(w.gameObject);
    }

    /// <summary>Hướng thế giới của trục dài nhất của collider lớn nhất trên súng.</summary>
    private static Vector3 LongestLocalAxis(NPCWeapon w)
    {
        BoxCollider best = null;
        float bestVol = -1f;
        foreach (BoxCollider bc in w.GetComponentsInChildren<BoxCollider>())
        {
            Vector3 s = Vector3.Scale(bc.size, bc.transform.lossyScale);
            float vol = Mathf.Abs(s.x * s.y * s.z);
            if (vol > bestVol) { bestVol = vol; best = bc; }
        }
        if (best == null) return w.transform.forward;
        Vector3 size = Vector3.Scale(best.size, best.transform.lossyScale);
        size = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));
        Transform t = best.transform;
        if (size.x >= size.y && size.x >= size.z) return t.right;
        if (size.y >= size.z) return t.up;
        return t.forward;
    }

    private static GameObject Spawn(string path, Vector3 near)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null) return null;
        Vector3 pos;
        if (NavMesh.SamplePosition(near, out NavMeshHit hit, 10f, NavMesh.AllAreas)) pos = hit.position;
        else if (Physics.Raycast(near + Vector3.up * 2f, Vector3.down, out RaycastHit rh, 10f)) pos = rh.point;
        else { T.Log($"   không có NavMesh / sàn gần {near}"); return null; }
        GameObject go = Object.Instantiate(prefab, pos, Quaternion.identity);
        go.name = "NPCTest_" + prefab.name;
        return go;
    }
}
