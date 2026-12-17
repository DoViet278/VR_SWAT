using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode Bullet.WallsDoors (chạy trong scene đang mở, ví dụ Main Scene): đạn / tầm nhìn NPC không xuyên tường, cửa.
/// 1. Quét bề mặt mesh mọi tường / tường khung cửa / cửa: tia bắn vào bề mặt phải chạm collider (chỗ hiển thị đặc thì đạn không lọt).
/// 2. Đạn thật (NPCBullet) bắn vào tường khung cửa và cánh cửa đang đóng: dừng ngay ở bề mặt.
/// 3. Enemy và Teammate đứng hai bên một cánh cửa đóng: Enemy không thấy, không bắn, Teammate không mất máu.
/// </summary>
[InitializeOnLoad]
public static class BulletWallPlayModeTests
{
    private const string TestName = "Bullet.WallsDoors";
    private static string SamplePath => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath) ?? "", "Library", "BulletWallSamples.txt");

    static BulletWallPlayModeTests()
    {
        T.Register(TestName, Run, 120f, true);
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    /// <summary>
    /// Lấy mẫu bề mặt TRƯỚC khi vào Play Mode: trong Play Mode tường tĩnh bị static batching gộp thành một mesh không
    /// đọc được (mất cả liên kết prefab), nên không lấy được tam giác gốc nữa.
    /// </summary>
    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.ExitingEditMode || SessionState.GetString("NPCPlayModeTests.Pending", "") != TestName) return;
        var rnd = new System.Random(7);
        var sb = new System.Text.StringBuilder();
        foreach (MeshRenderer r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy || !IsWallOrDoor(r) || IsMovingLeaf(r)) continue;
            if (!Sampler.TryCreate(r, out Sampler s) || s.Area < 0.3f) continue;
            string name = PathOf(r.transform).Replace('\t', ' ');
            for (int k = 0; k < 60; k++)
            {
                s.Sample(rnd, out Vector3 p, out Vector3 n);
                sb.Append(name).Append('\t').Append(p.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('\t').Append(p.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('\t').Append(p.z.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                  .Append('\t').Append(n.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('\t').Append(n.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('\t').Append(n.z.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
            }
        }
        System.IO.File.WriteAllText(SamplePath, sb.ToString());
    }

    [MenuItem("Tools/VR SWAT/Tests/Bullet - Walls & Doors")]
    private static void RunMenu() => T.Run("Bullet.WallsDoors");

    private static IEnumerator<float> Run()
    {
        T.Log($"   (scene {UnityEngine.SceneManagement.SceneManager.GetActiveScene().name})");
        yield return 0.5f;
        Physics.SyncTransforms();

        // ---------- 1. Quét bề mặt ----------
        // Mẫu bề mặt (tên mesh, điểm, pháp tuyến) đã lấy lúc rời edit mode (OnPlayModeChanged).
        var bySurface = new Dictionary<string, (int total, int miss)>();
        var targets = new List<(string name, Vector3 p, Vector3 n)>();
        var perDoorWall = new Dictionary<string, int>();
        if (System.IO.File.Exists(SamplePath))
        {
            foreach (string line in System.IO.File.ReadAllLines(SamplePath))
            {
                string[] f = line.Split('\t');
                if (f.Length < 7) continue;
                var p = new Vector3(float.Parse(f[1], System.Globalization.CultureInfo.InvariantCulture), float.Parse(f[2], System.Globalization.CultureInfo.InvariantCulture), float.Parse(f[3], System.Globalization.CultureInfo.InvariantCulture));
                var n = new Vector3(float.Parse(f[4], System.Globalization.CultureInfo.InvariantCulture), float.Parse(f[5], System.Globalization.CultureInfo.InvariantCulture), float.Parse(f[6], System.Globalization.CultureInfo.InvariantCulture));
                // Bắn từ 1 m ngoài mặt (không bắt đầu trong collider dày): phải chạm gì đó trước / ngay tại bề mặt.
                bool miss = !Physics.Raycast(p + n * 1f, -n, out RaycastHit h, 1.1f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                            || h.distance > 1.03f;
                bySurface.TryGetValue(f[0], out var c);
                bySurface[f[0]] = (c.total + 1, c.miss + (miss ? 1 : 0));

                // Bước 2: 3 điểm (mặt đứng) trên mỗi tường khung cửa cho đạn thật.
                string leafName = f[0].Substring(f[0].LastIndexOf('/') + 1);
                if (leafName.StartsWith("Wall_1-5m_door") && Mathf.Abs(n.y) < 0.3f)
                {
                    perDoorWall.TryGetValue(f[0], out int k);
                    if (k < 3)
                    {
                        perDoorWall[f[0]] = k + 1;
                        targets.Add((f[0], p, n));
                    }
                }
            }
        }
        int bad = 0;
        foreach (var kv in bySurface.OrderByDescending(k => k.Value.miss))
        {
            if (kv.Value.miss * 100 / kv.Value.total <= 5) continue;
            bad++;
            T.Log($"   lọt {kv.Value.miss * 100 / kv.Value.total}%: {kv.Key}");
        }
        T.Check(bySurface.Count > 20, $"quét được bề mặt tường / cửa ({bySurface.Count} mesh, {bySurface.Values.Sum(v => v.total)} tia)");
        T.Check(bad == 0, $"mọi tường / cửa đều chặn tia ({bad} mesh còn lọt)");

        // ---------- 2. Đạn thật ----------
        int stopped = 0, through = 0, doorShots = 0, doorsShot = 0;
        var payload = new BulletPayload { Damage = 0f, Accuracy = 1f };
        // Tường khung cửa: các điểm đã lấy mẫu.
        foreach (var t in targets)
        {
            NPCBullet.Fire(t.p + t.n * 1.2f, -t.n, NPCBullet.DefaultSpeed, 0.004f, 0.0014f, Physics.DefaultRaycastLayers, null, payload);
            yield return 0.06f;
            if (Stopped(t.p, t.n, t.name, ref through)) stopped++;
        }
        int wallShots = targets.Count;

        // Cánh cửa đóng: khoá lại (logic scene không mở giữa chừng), lấy vị trí cánh NGAY trước khi bắn.
        List<DoorController> closed = Object.FindObjectsByType<DoorController>(FindObjectsSortMode.None)
            .Where(d => d.State == DoorState.Closed || d.State == DoorState.Locked).ToList();
        foreach (DoorController d in closed)
        {
            if (d.State != DoorState.Closed && d.State != DoorState.Locked) continue; // đã bị mở
            BoxCollider leaf = LeafOf(d);
            if (leaf == null) continue;
            bool locked = d.State == DoorState.Closed;
            if (locked) d.Lock();
            doorsShot++;
            foreach (Vector2 o in new[] { new Vector2(0f, 0f), new Vector2(0.3f, 0.4f), new Vector2(-0.3f, -0.4f) })
                foreach (float side in new[] { 1f, -1f })
                {
                    Physics.SyncTransforms();
                    LeafFrame(leaf, out Vector3 c, out Vector3 n, out Vector3 u, out Vector3 v);
                    Vector3 p = c + u * o.x + v * o.y + n * side * Thick(leaf) * 0.5f;
                    NPCBullet.Fire(p + n * side * 1.2f, -n * side, NPCBullet.DefaultSpeed, 0.004f, 0.0014f, Physics.DefaultRaycastLayers, null, payload);
                    yield return 0.06f;
                    doorShots++;
                    if (Stopped(p, n * side, $"cửa {d.name} ({d.State})", ref through)) stopped++;
                }
            if (locked) d.Unlock();
        }
        T.Log($"   đạn thật: {wallShots + doorShots} phát ({wallShots} vào {perDoorWall.Count} tường khung cửa, {doorShots} vào {doorsShot} cửa đóng)");
        T.Check(wallShots >= 20 && doorShots > 0 && through == 0, $"đạn thật dừng ở tường khung cửa / cánh cửa ({stopped}/{wallShots + doorShots}, lọt {through})");

        // ---------- 3. Enemy - cửa đóng - Teammate ----------
        GameObject enemyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(T.EnemyPrefabPath);
        GameObject matePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NPC/Teammate.prefab");
        int tested = 0;
        bool controlDone = false;
        foreach (DoorController d in closed)
        {
            if (tested >= 3) break;
            if (d.State != DoorState.Closed && d.State != DoorState.Locked) continue; // đã bị mở giữa chừng
            BoxCollider leaf = LeafOf(d);
            if (leaf == null) continue;
            LeafFrame(leaf, out Vector3 c, out Vector3 n, out _, out _);
            if (!Floor(c + n * 1.6f, out Vector3 a) || !Floor(c - n * 1.6f, out Vector3 b)) continue;

            // Đối chứng (1 lần): cùng phía cửa, không gì chắn -> Enemy phải thấy Teammate (phép đo hoạt động).
            if (!controlDone && Floor(a + Vector3.Cross(Vector3.up, n).normalized * 1.2f, out Vector3 a2))
            {
                controlDone = true;
                GameObject ce = Object.Instantiate(enemyPrefab, a, Quaternion.LookRotation(Flat(a2 - a)));
                GameObject cm = Object.Instantiate(matePrefab, a2, Quaternion.LookRotation(Flat(a - a2)));
                if (cm.TryGetComponent(out Unity.Behavior.BehaviorGraphAgent cg)) cg.enabled = false;
                yield return 0.5f;
                bool seen = NPCConditionUtils.CanSee(ce, cm, 30f, 360f);
                T.Check(seen, $"đối chứng: không có gì chắn thì Enemy thấy Teammate ({seen})");
                Object.Destroy(ce);
                Object.Destroy(cm);
                yield return 0.3f;
            }

            // Khoá cửa trong lúc thử (NPC không tự mở cửa giữa chừng).
            bool locked = d.State == DoorState.Closed;
            if (locked) d.Lock();
            tested++;

            GameObject eGo = Object.Instantiate(enemyPrefab, a, Quaternion.LookRotation(Flat(b - a)));
            GameObject mGo = Object.Instantiate(matePrefab, b, Quaternion.LookRotation(Flat(a - b)));
            eGo.name = "NPCTest_Enemy";
            mGo.name = "NPCTest_Teammate";
            NPC enemy = eGo.GetComponent<NPC>();
            NPCAgentBase mate = mGo.GetComponent<NPCAgentBase>();
            // Teammate đứng yên làm bia (không tự đi, không bắn).
            if (mGo.TryGetComponent(out Unity.Behavior.BehaviorGraphAgent mg)) mg.enabled = false;
            yield return 0.5f;
            NPCWeaponHolder holder = eGo.GetComponentInChildren<NPCWeaponHolder>();
            int ammo0 = holder != null && holder.Weapon != null ? holder.Weapon.Ammo : 0;
            float hp0 = mate.Health;
            bool sawEver = false;
            for (float t = 0f; t < 3f; t += 0.1f)
            {
                yield return 0.1f;
                if (enemy == null || mate == null) break;
                eGo.transform.rotation = Quaternion.LookRotation(Flat(mGo.transform.position - eGo.transform.position));
                sawEver |= NPCConditionUtils.CanSee(eGo, mGo, 30f, 360f) || (enemy.Target == mGo && enemy.CanSeeTarget);
            }
            int shots = holder != null && holder.Weapon != null ? ammo0 - holder.Weapon.Ammo : 0;
            T.Log($"   cửa {d.name} ({d.State}): Enemy thấy Teammate {sawEver}, bắn {shots} phát, Teammate máu {hp0:0} -> {mate.Health:0}");
            T.Check(!sawEver, $"cửa {d.name}: Enemy không nhìn xuyên cửa");
            T.Check(shots == 0 && mate.Health >= hp0, $"cửa {d.name}: Enemy không bắn xuyên cửa, Teammate không mất máu");
            Object.Destroy(eGo);
            Object.Destroy(mGo);
            if (locked) d.Unlock();
            yield return 0.3f;
        }
        T.Check(tested > 0, $"có cửa đóng để thử Enemy / Teammate ({tested})");
    }

    /// <summary>Viên vừa bắn vào điểm p (pháp tuyến n, bắn theo -n) dừng ở mặt trước, không bay ra phía sau bề mặt.</summary>
    private static bool Stopped(Vector3 p, Vector3 n, string what, ref int through)
    {
        Vector3 hit = NPCBullet.LastHitPoint;
        float behind = Vector3.Dot(hit - p, -n);
        if (behind <= 0.12f && Vector3.Distance(hit, p) < 1.3f) return true;
        through++;
        Collider c = NPCBullet.LastHitCollider;
        if (through <= 8) T.Log($"   đạn lọt qua {what} (trúng {(c != null ? c.name : "-")} sau bề mặt {behind:0.00} m)");
        return false;
    }

    private static bool IsWallOrDoor(MeshRenderer r)
    {
        string n = r.name.ToLowerInvariant();
        if (!(n.Contains("wall") || n.Contains("door"))) return false;
        // Cánh tủ bếp (đồ nội thất có anim mở): không tính.
        return r.transform.parent == null || !r.transform.parent.name.StartsWith("KitchenSet");
    }

    /// <summary>Cánh cửa của DoorController (đo riêng ở bước 2, quét bề mặt theo mesh cánh cửa đang mở thì vô nghĩa).</summary>
    private static bool IsMovingLeaf(MeshRenderer r) => r.GetComponentInParent<DoorController>() != null && !r.name.StartsWith("Wall_");

    private static BoxCollider LeafOf(DoorController d) =>
        d.GetComponentsInChildren<BoxCollider>().FirstOrDefault(b => b.enabled && !b.isTrigger && b.name == "Door");

    private static float Thick(BoxCollider b) => Mathf.Min(b.size.x * b.transform.lossyScale.x, b.size.z * b.transform.lossyScale.z);

    /// <summary>Tâm, pháp tuyến (trục mỏng nhất) và hai trục trong mặt phẳng cánh cửa.</summary>
    private static void LeafFrame(BoxCollider b, out Vector3 c, out Vector3 n, out Vector3 u, out Vector3 v)
    {
        Transform t = b.transform;
        c = t.TransformPoint(b.center);
        Vector3 s = Vector3.Scale(b.size, t.lossyScale);
        bool xThin = s.x < s.z;
        n = (xThin ? t.right : t.forward).normalized;
        u = (xThin ? t.forward : t.right).normalized;
        v = t.up;
    }

    private static bool Floor(Vector3 p, out Vector3 floor)
    {
        floor = default;
        if (NavMesh.SamplePosition(p, out NavMeshHit h, 1.5f, NavMesh.AllAreas))
        {
            floor = h.position;
            return true;
        }
        if (Physics.Raycast(p + Vector3.up * 0.5f, Vector3.down, out RaycastHit rh, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            floor = rh.point;
            return true;
        }
        return false;
    }

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 1e-4f ? v.normalized : Vector3.forward;
    }

    private static string PathOf(Transform t)
    {
        string p = t.name;
        while (t.parent != null)
        {
            t = t.parent;
            p = t.name + "/" + p;
        }
        return p;
    }

    /// <summary>Lấy mẫu điểm ngẫu nhiên đều theo diện tích trên mesh (toạ độ thế giới), kèm pháp tuyến mặt.</summary>
    private struct Sampler
    {
        private Vector3[] _a, _b, _c;
        private float[] _cum;
        public float Area;

        public static bool TryCreate(MeshRenderer r, out Sampler s)
        {
            s = default;
            MeshFilter mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return false;
            UnityEngine.Mesh mesh = mf.sharedMesh;
            // Static batching (Play Mode): sharedMesh là mesh gộp cả scene, đỉnh đã ở toạ độ thế giới; phần của renderer
            // này là các submesh từ subMeshStartIndex (mỗi material một submesh). Mesh gộp thường không đọc được:
            // lấy mesh gốc từ prefab nguồn (toạ độ local của renderer).
            bool batched = r.isPartOfStaticBatch;
            if (!mesh.isReadable || batched)
            {
                MeshFilter src = PrefabUtility.GetCorrespondingObjectFromSource(mf);
                if (src != null && src.sharedMesh != null && src.sharedMesh.isReadable)
                {
                    mesh = src.sharedMesh;
                    batched = false;
                }
                else if (!mesh.isReadable) return false;
            }
            Vector3[] v = mesh.vertices;
            int[] t;
            if (batched)
            {
                var list = new List<int>();
                int count = r.sharedMaterials.Length;
                for (int k = 0; k < count && r.subMeshStartIndex + k < mesh.subMeshCount; k++)
                    list.AddRange(mesh.GetTriangles(r.subMeshStartIndex + k));
                t = list.ToArray();
            }
            else t = mesh.triangles;
            int n = t.Length / 3;
            if (n == 0) return false;
            s._a = new Vector3[n];
            s._b = new Vector3[n];
            s._c = new Vector3[n];
            s._cum = new float[n];
            Transform tr = r.transform;
            float sum = 0f;
            for (int i = 0; i < n; i++)
            {
                s._a[i] = batched ? v[t[3 * i]] : tr.TransformPoint(v[t[3 * i]]);
                s._b[i] = batched ? v[t[3 * i + 1]] : tr.TransformPoint(v[t[3 * i + 1]]);
                s._c[i] = batched ? v[t[3 * i + 2]] : tr.TransformPoint(v[t[3 * i + 2]]);
                sum += Vector3.Cross(s._b[i] - s._a[i], s._c[i] - s._a[i]).magnitude * 0.5f;
                s._cum[i] = sum;
            }
            s.Area = sum;
            return sum > 0f;
        }

        public void Sample(System.Random rnd, out Vector3 p, out Vector3 n)
        {
            float x = (float)rnd.NextDouble() * Area;
            int i = System.Array.BinarySearch(_cum, x);
            if (i < 0) i = ~i;
            i = Mathf.Min(i, _cum.Length - 1);
            float u = (float)rnd.NextDouble(), w = (float)rnd.NextDouble();
            if (u + w > 1f)
            {
                u = 1f - u;
                w = 1f - w;
            }
            p = _a[i] + (_b[i] - _a[i]) * u + (_c[i] - _a[i]) * w;
            n = Vector3.Cross(_b[i] - _a[i], _c[i] - _a[i]).normalized;
        }
    }
}
