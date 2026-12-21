using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode Bullet.DoorMain2 (Main Scene): Enemy đứng trong phòng có cửa Door-Main (2), Teammate đứng ngoài, cửa đóng
/// và khoá. Cả hai chạy AI thật: không được thấy / bắn nhau qua tường quanh cửa.
/// Lượt 1: scene như đang có. Lượt 2 (đối chứng): cùng vị trí, mảnh tường khung cửa nào thiếu collider thì thêm MeshCollider
/// tạm (chỉ trong Play Mode). Lượt 1 FAIL mà lượt 2 PASS thì nguyên nhân là tường thiếu collider, không phải code bắn.
/// </summary>
[InitializeOnLoad]
public static class DoorMain2RoomPlayModeTests
{
    private const string TestName = "Bullet.DoorMain2";
    private const float WallZ = 0.87f;   // giữa hai lớp tường (z 0.75 và 0.99)
    private const float RunTime = 6f;

    static DoorMain2RoomPlayModeTests() => T.Register(TestName, Run, 120f, true);

    [MenuItem("Tools/VR SWAT/Tests/Bullet - Door-Main (2) Room")]
    private static void RunMenu() => T.Run(TestName);

    private struct Spot
    {
        public string Name;
        public Vector3 Enemy, Mate;
    }

    private static IEnumerator<float> Run()
    {
        GameObject root = GameObject.Find("Enivronment/Door/Door-Main (2)");
        if (!T.Check(root != null, "scene có Door-Main (2)")) yield break;
        DoorController door = root.GetComponentInChildren<DoorController>();
        if (door.State == DoorState.Closed) door.Lock(); // NPC không tự mở cửa giữa chừng
        T.Log($"   cửa: {door.State}");

        // Cô lập: tắt NPC có sẵn của scene (chỉ trong Play Mode).
        foreach (NPCAgentBase a in Object.FindObjectsByType<NPCAgentBase>(FindObjectsSortMode.None)) a.gameObject.SetActive(false);
        yield return 0.2f;
        Physics.SyncTransforms();

        List<Spot> spots = FindSpots();
        if (!T.Check(spots.Count > 0, $"tìm được chỗ đứng hai bên tường ({spots.Count})")) yield break;

        for (int round = 1; round <= 2; round++)
        {
            if (round == 2)
            {
                int added = 0;
                foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>().Where(m => m.name.StartsWith("Wall_1-5m_door")))
                {
                    if (mf.GetComponent<Collider>() != null) continue;
                    // Trong Play Mode mesh bị static batching gộp: lấy mesh gốc từ prefab.
                    GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                        "Assets/HQ_ResidentialHouse/Bonus content_Modular Interiors/Prefabs/Wall_1-5m_door.prefab");
                    mf.gameObject.AddComponent<MeshCollider>().sharedMesh = prefab.GetComponentInChildren<MeshFilter>().sharedMesh;
                    added++;
                }
                Physics.SyncTransforms();
                T.Log($"--- Lượt 2: thêm tạm MeshCollider cho {added} mảnh tường khung cửa ---");
            }
            else T.Log("--- Lượt 1: scene như đang có ---");

            foreach (Spot s in spots)
            {
                GameObject e = Spawn(T.EnemyPrefabPath, s.Enemy, s.Mate);
                GameObject m = Spawn("Assets/Prefabs/NPC/Teammate.prefab", s.Mate, s.Enemy);
                NPC en = e.GetComponent<NPC>(), mn = m.GetComponent<NPC>();
                NPCWeaponHolder eh = e.GetComponentInChildren<NPCWeaponHolder>(), mh = m.GetComponentInChildren<NPCWeaponHolder>();
                yield return 0.1f;
                float ehp = en.Health, mhp = mn.Health, eFire = eh.LastFireTime, mFire = mh.LastFireTime;
                bool eSaw = false, mSaw = false, shot = false;
                int eShots = 0, mShots = 0;
                string first = null;
                for (float end = Time.time + RunTime; Time.time < end && !en.IsDead && !mn.IsDead;)
                {
                    yield return 0f;
                    // Chỉ tính lúc còn ở hai phía tường và cửa còn đóng.
                    if (e.transform.position.z < 1f || m.transform.position.z > 0.7f || door.State != DoorState.Locked) break;
                    eSaw |= en.Target == m && en.CanSeeTarget;
                    mSaw |= mn.Target == e && mn.CanSeeTarget;
                    if (eh.LastFireTime != eFire) { eFire = eh.LastFireTime; eShots++; first ??= Crossing("Enemy", eh, m); }
                    if (mh.LastFireTime != mFire) { mFire = mh.LastFireTime; mShots++; first ??= Crossing("Teammate", mh, e); }
                    if (!shot && round == 1 && eShots + mShots > 0) { shot = true; Capture(s.Name, e, m); }
                }
                T.Log($"   {s.Name}: Enemy {e.transform.position:F2}, Teammate {m.transform.position:F2}, cửa {door.State}");
                T.Log($"      Enemy thấy {eSaw}, bắn {eShots}, máu {ehp:0} -> {en.Health:0} | Teammate thấy {mSaw}, bắn {mShots}, máu {mhp:0} -> {mn.Health:0}");
                if (first != null) T.Log($"      phát đầu: {first}");
                T.Check(!eSaw && !mSaw, $"lượt {round}, {s.Name}: không nhìn xuyên tường");
                T.Check(eShots + mShots == 0 && en.Health >= ehp && mn.Health >= mhp, $"lượt {round}, {s.Name}: không bắn xuyên tường, không ai mất máu");
                Object.Destroy(e);
                Object.Destroy(m);
                yield return 0.5f;
            }
        }
    }

    private static string Crossing(string who, NPCWeaponHolder holder, GameObject target)
    {
        Vector3 a = holder.Weapon.Muzzle.position, b = NPCConditionUtils.CenterOf(target);
        Vector3 p = Vector3.Lerp(a, b, Mathf.InverseLerp(a.z, b.z, WallZ));
        return $"{who}, nòng {a:F2}, đường đạn qua tường tại x = {p.x:F2}, y = {p.y:F2}";
    }

    /// <summary>
    /// Cặp chỗ đứng trên NavMesh hai phía tường: đối diện qua cánh cửa (luôn phải bị chắn), và qua phần tường bên trái / phải
    /// khung cửa, chỗ đường ngắm thoáng nhất nếu có khe.
    /// </summary>
    private static List<Spot> FindSpots()
    {
        var list = new List<Spot>();
        Add(list, "đối diện qua cánh cửa", 4.83f, 4.83f);
        Add(list, "qua tường trái khung cửa", 3.91f, 4.07f);
        Add(list, "qua tường phải khung cửa", 5.60f, 5.71f);
        return list;
    }

    private static void Add(List<Spot> list, string name, float x0, float x1)
    {
        float mid = (x0 + x1) * 0.5f, best = float.MaxValue;
        Spot pick = default;
        for (float ax = mid - 0.6f; ax <= mid + 0.61f; ax += 0.1f)
        for (float az = 2f; az <= 4f; az += 0.25f)
        for (float bz = -0.6f; bz <= 0.21f; bz += 0.2f)
        {
            // Đường thẳng Enemy -> Teammate đi qua đúng giữa khoảng tường cần thử.
            float bx = ax + (mid - ax) * (az - bz) / (az - WallZ);
            if (!OnFloor(new Vector3(ax, 3.3f, az), out Vector3 a) || !OnFloor(new Vector3(bx, 3.3f, bz), out Vector3 b)) continue;
            Vector3 eye = a + Vector3.up * NPCConditionUtils.EyeHeight, chest = b + Vector3.up;
            bool furniture = Physics.Linecast(eye, Vector3.Lerp(eye, chest, (a.z - 1.1f) / (a.z - b.z)), Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (furniture) continue;
            float score = Mathf.Abs(ax - bx) + Mathf.Abs(az - 2.75f) * 0.1f;
            if (score >= best) continue;
            best = score;
            pick = new Spot { Name = name, Enemy = a, Mate = b };
        }
        if (best < float.MaxValue) list.Add(pick);
        else T.Log($"   (không có chỗ đứng cho '{name}')");
    }

    private static bool OnFloor(Vector3 p, out Vector3 floor)
    {
        bool ok = NavMesh.SamplePosition(p, out NavMeshHit h, 0.3f, NavMesh.AllAreas);
        floor = h.position;
        return ok && Vector2.Distance(new Vector2(p.x, p.z), new Vector2(floor.x, floor.z)) < 0.03f;
    }

    private static GameObject Spawn(string path, Vector3 pos, Vector3 lookAt)
    {
        Vector3 dir = lookAt - pos;
        dir.y = 0f;
        GameObject go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path), pos, Quaternion.LookRotation(dir));
        go.name = "NPCTest_" + go.name;
        return go;
    }

    /// <summary>Ảnh nhìn từ trên xuống (dưới trần) kèm đường ngắm: Library/NPCTest_DoorMain2_*.png.</summary>
    private static void Capture(string name, GameObject enemy, GameObject mate)
    {
        var line = new GameObject("NPCTest_Line").AddComponent<LineRenderer>();
        line.material = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { color = Color.red };
        line.widthMultiplier = 0.03f;
        line.SetPositions(new[] { NPCConditionUtils.EyeOf(enemy), NPCConditionUtils.CenterOf(mate) });
        var cam = new GameObject("NPCTest_Cam").AddComponent<Camera>();
        cam.transform.SetPositionAndRotation(new Vector3(4.8f, 5.95f, 1.2f), Quaternion.Euler(90f, 0f, 0f));
        cam.orthographic = true;
        cam.orthographicSize = 2.4f;
        cam.nearClipPlane = 0.01f;
        cam.stereoTargetEye = StereoTargetEyeMask.None;
        var rt = new RenderTexture(1000, 1000, 24);
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture old = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(1000, 1000, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 1000, 1000), 0, 0);
        RenderTexture.active = old;
        string side = name.Contains("trái") ? "Left" : name.Contains("phải") ? "Right" : "Door";
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(T.ResultPath) ?? "", $"NPCTest_DoorMain2_{side}.png"), tex.EncodeToPNG());
        cam.targetTexture = null;
        Object.Destroy(cam.gameObject);
        Object.Destroy(line.gameObject);
        Object.Destroy(rt);
        Object.Destroy(tex);
    }
}
