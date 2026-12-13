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
