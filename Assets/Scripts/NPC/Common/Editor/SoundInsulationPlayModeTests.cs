using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRSwat.Doors;
using H = EnemyOfficerTagPlayModeTests;
using T = NPCPlayModeTests;

/// <summary>
/// NPC.SoundInsulation: cách âm của tường / cửa (NPCSoundOcclusion, NPCHearing).
/// - Tường dựng tạm trên cao: 1 lớp, 2 tấm sát nhau = 1 lớp, 2 bức tường, sàn, đồ đạc.
/// - Cửa thật trong scene: đóng, khoá, mở, đứng khuất sau tường cạnh cửa mở.
/// - Enemy thật: tiếng súng sau tường không nghe, tiếng đủ to thì vẫn nghe.
/// </summary>
[InitializeOnLoad]
public static class SoundInsulationPlayModeTests
{
    static SoundInsulationPlayModeTests() => T.Register("NPC.SoundInsulation", InsulationTest, 90f, true);

    [MenuItem("Tools/VR SWAT/Tests/Sound Insulation (Wall, Door)")]
    private static void Run() => T.Run("NPC.SoundInsulation");

    private static readonly List<GameObject> s_Temp = new();

    private static void Box(Vector3 center, Vector3 size, Quaternion rot)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = "NPCTest_SoundBox";
        go.transform.SetPositionAndRotation(center, rot);
        go.transform.localScale = size;
        s_Temp.Add(go);
        Physics.SyncTransforms();
    }

    private static void Clear()
    {
        foreach (GameObject go in s_Temp) if (go != null) Object.DestroyImmediate(go);
        s_Temp.Clear();
        Physics.SyncTransforms();
    }

    private static void Expect(float expected, Vector3 a, Vector3 b, string what)
    {
        float got = NPCSoundOcclusion.Loudness(a, b);
        T.Check(Mathf.Abs(got - expected) < 0.001f, $"{what}: còn {got:0.00} (cần {expected:0.00})");
    }

    private static IEnumerator<float> InsulationTest()
    {
        const float wall = NPCSoundOcclusion.WallFactor, shut = NPCSoundOcclusion.DoorFactor, obstacle = NPCSoundOcclusion.ObstacleFactor;
        T.Check(wall < 0.5f && shut < 0.5f, $"tường ({wall}) và cửa ({shut}) cản nhiều hơn mức cũ 0.5");

        // ---------- 1. Tường dựng tạm ----------
        Vector3 a = new Vector3(0f, 500f, 0f), b = a + Vector3.forward * 8f;
        var panel = new Vector3(4f, 3f, 0.02f);
        Quaternion id = Quaternion.identity;
        Expect(1f, a, b, "không có gì chắn");
        Box(a + Vector3.forward * 2f, panel, id);
        Expect(wall, a, b, "một tấm tường");
        Box(a + Vector3.forward * 2.3f, panel, id);
        Expect(wall, a, b, "hai mặt của cùng bức tường = một lớp");
        Expect(wall, a, a + new Vector3(1.8f, 0f, 3f), "đi chéo qua bức tường hai mặt = một lớp");
        Box(a + Vector3.forward * 5f, panel, id);
        Expect(wall * wall, a, b, "hai bức tường");
        Clear();
        Box(a + Vector3.forward * 2f, panel, Quaternion.Euler(0f, 45f, 0f));
        Expect(wall, a, b, "tường xoay chéo 45°");
        Clear();
        Box(a + Vector3.forward * 2f, new Vector3(0.9f, 1f, 0.9f), id);
        Expect(obstacle, a, b, "đồ đạc: như cũ");
        Clear();
        Box(a + Vector3.up * 2f, new Vector3(3.6f, 0.02f, 3.6f), id);
        Box(a + Vector3.up * 2.3f, new Vector3(3.6f, 0.02f, 3.6f), id);
        Expect(wall, a, a + Vector3.up * 4f, "trần + sàn tầng trên = một lớp");
        Clear();
        yield return 0.1f;

        // ---------- 2. Cửa thật ----------
        int tested = 0, corners = 0;
        foreach (DoorController door in DoorController.All.ToList())
        {
            Vector3 way = NPCDoorUtils.DoorwayCenter(door), f = door.transform.forward, r = door.transform.right;
            Vector3 p = way + f * 1.5f, q = way - f * 1.5f;
            if (NPCSoundOcclusion.Loudness(p, way, null, null, door) < 1f || NPCSoundOcclusion.Loudness(way, q, null, null, door) < 1f)
            {
                T.Log($"   (bỏ qua cửa {door.name} {door.transform.position}: có đồ vật sát cửa)");
                continue;
            }
            // Chỗ khuất: cạnh cửa, sau bức tường.
            Vector3? hidden = null;
            foreach (float side in new[] { 2.5f, -2.5f })
            {
                Vector3 h = q + r * side;
                if (hidden == null && Mathf.Abs(NPCSoundOcclusion.Loudness(p, h, null, null, door) - wall) < 0.001f
                    && NPCSoundOcclusion.Loudness(way, h, null, null, door) >= 1f) hidden = h;
            }
            tested++;
            string label = $"cửa {door.name} {door.transform.position}";
            bool locked = door.State == DoorState.Locked;
            for (int k = 0; k < 2; k++)
            {
                if (k == 0) door.Unlock(); else door.Lock();
                string state = door.State == DoorState.Locked ? "khoá" : "đóng";
                T.Check(!NPCSoundOcclusion.Reaches(p, q, 6.5f, null), $"{label} {state}: tiếng 6.5 m không lọt qua 3 m (mức cũ thì lọt)");
                T.Check(NPCSoundOcclusion.Reaches(p, q, 8.5f, null), $"{label} {state}: tiếng 8.5 m vẫn lọt");
                if (hidden.HasValue) T.Check(!NPCSoundOcclusion.Reaches(p, hidden.Value, 6f, null), $"{label} {state}: đứng khuất cạnh cửa không nghe tiếng 6 m");
            }
            door.Unlock();
            door.Request(DoorAction.Open, door, p);
            for (float t = 0f; t < 3f && (door.State != DoorState.Open || door.IsMoving); t += 0.1f) yield return 0.1f;
            Physics.SyncTransforms();
            T.Check(NPCSoundOcclusion.Reaches(p, q, 3.5f, null), $"{label} mở ({door.Angle:0}°): tiếng 3.5 m lọt thẳng qua");
            if (hidden.HasValue)
            {
                corners++;
                T.Check(NPCSoundOcclusion.Reaches(p, hidden.Value, 6f, null), $"{label} mở: đứng khuất cạnh cửa nghe được tiếng 6 m");
            }
            door.Release(door);
            door.ResetDoor();
            if (locked) door.Lock(); else door.Unlock();
            yield return 0.1f;
        }
        T.Check(tested > 0 && corners > 0, $"đã thử {tested} cửa, {corners} chỗ khuất cạnh cửa");

        // ---------- 3. Enemy thật nghe tiếng súng ----------
        NPC enemy = T.EnsureSuspect();
        if (!T.Check(enemy != null, "có nghi phạm")) yield break;
        foreach (NPCAgentBase x in NPCAgentBase.All.ToList()) if (x != enemy) x.gameObject.SetActive(false);
        T.MovePlayerAway(enemy.transform.position, 45f);
        H.Freeze(enemy);
        yield return 0.5f;
        Vector3 ear = NPCConditionUtils.EyeOf(enemy.gameObject);
        Vector3? shot = null;
        Quaternion toShot = id;
        for (int i = 0; i < 360 && shot == null; i += 10)
        {
            Quaternion yaw = Quaternion.Euler(0f, i, 0f);
            Vector3 s = ear + yaw * Vector3.forward * 4f;
            if (NPCSoundOcclusion.Loudness(s, ear, enemy.transform) >= 1f) { shot = s; toShot = yaw; }
        }
        if (!T.Check(shot.HasValue, "có hướng 4 m trống quanh Enemy")) yield break;
        T.Check(Hears(enemy, shot.Value, 4.5f), "Enemy: không có tường, nghe súng 4.5 m ở cách 4 m");
        Vector3 mid = Vector3.Lerp(ear, shot.Value, 0.5f);
        Box(mid - toShot * Vector3.forward * 0.1f, new Vector3(4f, 3f, 0.02f), toShot);
        Box(mid + toShot * Vector3.forward * 0.1f, new Vector3(4f, 3f, 0.02f), toShot);
        T.Check(!Hears(enemy, shot.Value, 10f), "Enemy: sau tường không nghe tiếng 10 m ở cách 4 m (mức cũ thì nghe)");
        T.Check(Hears(enemy, shot.Value, NPCWorldListener.GunshotRadius), "Enemy: sau tường vẫn nghe súng thật (30 m) ở cách 4 m");
        Clear();
    }

    private static bool Hears(NPC who, Vector3 pos, float radius)
    {
        bool heard = false;
        void On(NPCHearing h, HeardNoise n) => heard |= h.gameObject == who.gameObject;
        NPCHearing.AnyHeard += On;
        NPCHearing.Report(pos, radius, NoiseType.Gunshot);
        NPCHearing.AnyHeard -= On;
        return heard;
    }
}
