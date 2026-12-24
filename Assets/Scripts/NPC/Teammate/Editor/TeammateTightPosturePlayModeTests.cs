using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using K = SurrenderKneelPlayModeTests;
using P = WeaponPointBlankPlayModeTests;
using T = NPCPlayModeTests;
using W = WeaponLineOfFirePlayModeTests;

/// <summary>
/// Test Play Mode "Teammate.TightPosture": Teammate giơ súng khi đứng sát tường / sát người chơi thì lưng không gập.
/// Bãi thử tạm ngoài bản đồ (sàn + tường dựng sẵn) để cự ly chính xác. Mỗi tình huống đo từ lúc giơ súng, và đo tiếp
/// lúc vật chắn vừa mất đi (súng nâng lại):
/// - Tường trước mặt 0.35 - 1.2 m (canh một điểm trên tường; địch sau tường), tường bên phải / bên trái.
/// - Người chơi trước mặt 0.5 - 1.4 m, lệch hai bên, đi ngang qua trước nòng; người chơi trước mặt mà lưng sát tường.
/// </summary>
[InitializeOnLoad]
public static class TeammateTightPosturePlayModeTests
{
    private const float MaxExtraLean = 12f; // lưng được nghiêng thêm so với lúc ngắm thẳng (độ)
    private const string TeammatePrefab = "Assets/Prefabs/NPC/Teammate.prefab";
    private static readonly Vector3 Origin = new(0f, -200f, 0f);
    private static readonly Vector3 FarAway = new(0f, 0f, -40f);

    static TeammateTightPosturePlayModeTests() => T.Register("Teammate.TightPosture", Run, 100f);

    [MenuItem("Tools/VR SWAT/Tests/Teammate - Tight Posture")]
    private static void RunMenu() => T.Run("Teammate.TightPosture");

    private class Case
    {
        public string Name;
        public Vector3? Wall;                 // tâm mặt tường (local), null = không có tường
        public float WallYaw;                 // 0 = tường chắn trước mặt, 90 = tường dọc bên hông
        public Func<float, Vector3> Player;   // vị trí người chơi theo thời gian (local), null = ở xa
        public Vector3? Point;                // canh một điểm (local), null = canh Enemy
    }

    private static IEnumerator<float> Run()
    {
        foreach (NPC n in NPC.Active.Where(n => n != null).ToList()) n.gameObject.SetActive(false);
        foreach (Teammate m in Teammate.Active.Where(m => m != null).ToList()) m.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.Where(h => h != null).ToList()) h.gameObject.SetActive(false);
        foreach (SquadController c in UnityEngine.Object.FindObjectsByType<SquadController>(FindObjectsSortMode.None)) c.enabled = false;

        GameObject floor = Box("NPCTest_Floor", Origin - Vector3.up * 0.5f, new Vector3(120f, 1f, 120f));
        GameObject wall = Box("NPCTest_Wall", Origin + FarAway, new Vector3(12f, 3f, 0.2f));
        var parent = new GameObject("NPCTest_NPCs").transform; // NPC trong scene nằm chung một object cha
        K.PlacePlayer(Origin + FarAway);
        GameObject mateGo = Spawn(TeammatePrefab, Origin, parent), enemyGo = Spawn(T.EnemyPrefabPath, Origin + Vector3.forward * 4f, parent);
        enemyGo.transform.rotation = Quaternion.LookRotation(Vector3.back);
        yield return 1f;
        W.Freeze(mateGo);
        W.Freeze(enemyGo);
        foreach (GameObject g in new[] { mateGo, enemyGo })
            if (g.TryGetComponent(out NPCIdleVariety idle)) idle.enabled = false;
        if (NPCMorale.Of(enemyGo.GetComponent<NPC>()) != null) NPCMorale.Of(enemyGo.GetComponent<NPC>()).enabled = false;
        Teammate mate = mateGo.GetComponent<Teammate>();
        NavMeshAgent agent = mateGo.GetComponent<NavMeshAgent>();
        NPCWeaponHolder gun = mateGo.GetComponentInChildren<NPCWeaponHolder>();
        NPCWeaponWallAvoid avoid = mateGo.GetComponentInChildren<NPCWeaponWallAvoid>();
        Animator anim = gun.GetComponent<Animator>();
        Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
        Transform chest = anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest);

        var cases = new List<Case> { new() { Name = "mốc: trống trải" } };
        foreach (float d in new[] { 0.35f, 0.5f, 0.7f, 0.9f, 1.2f })
            cases.Add(new Case { Name = $"canh điểm trên tường trước mặt {d:0.00} m", Wall = new Vector3(0f, 1.5f, d + 0.1f), Point = new Vector3(0f, 1.3f, d) });
        foreach (float d in new[] { 0.4f, 0.8f, 1.2f })
            cases.Add(new Case { Name = $"Enemy sau tường trước mặt {d:0.00} m", Wall = new Vector3(0f, 1.5f, d + 0.1f) });
        cases.Add(new Case { Name = "tường bên phải 0.35 m", Wall = new Vector3(0.45f, 1.5f, 0f), WallYaw = 90f });
        cases.Add(new Case { Name = "tường bên trái 0.35 m", Wall = new Vector3(-0.45f, 1.5f, 0f), WallYaw = 90f });
        foreach (float d in new[] { 0.5f, 0.7f, 1f, 1.4f })
            cases.Add(new Case { Name = $"người chơi trước mặt {d:0.0} m", Player = _ => new Vector3(0f, 0f, d) });
        cases.Add(new Case { Name = "người chơi trước mặt, lệch phải", Player = _ => new Vector3(0.35f, 0f, 0.6f) });
        cases.Add(new Case { Name = "người chơi trước mặt, lệch trái", Player = _ => new Vector3(-0.35f, 0f, 0.6f) });
        cases.Add(new Case { Name = "người chơi đi ngang trước nòng", Player = t => new Vector3(Mathf.Lerp(-1.4f, 1.4f, t / 1.5f), 0f, 0.8f) });
        cases.Add(new Case { Name = "người chơi trước mặt 0.6 m, lưng sát tường", Player = _ => new Vector3(0f, 0f, 0.6f), Wall = new Vector3(0f, 1.5f, -0.45f) });
        cases.Add(new Case { Name = "canh điểm, người chơi trước mặt 0.6 m", Player = _ => new Vector3(0f, 0f, 0.6f), Point = new Vector3(0f, 1.3f, 3f) });
        cases.Add(new Case { Name = "người chơi trước mặt 0.6 m, tường bên phải", Player = _ => new Vector3(0f, 0f, 0.6f), Wall = new Vector3(0.45f, 1.5f, 0f), WallYaw = 90f });

        float limit = 0f;
        foreach (Case c in cases)
        {
            gun.StopAiming();
            mateGo.transform.SetPositionAndRotation(Origin, Quaternion.identity);
            wall.transform.SetPositionAndRotation(Origin + (c.Wall ?? FarAway + Vector3.up * 1.5f), Quaternion.Euler(0f, c.WallYaw, 0f));
            K.PlacePlayer(Origin + (c.Player != null ? c.Player(0f) : FarAway));
            Physics.SyncTransforms();
            for (float t = 0f; t < 0.5f; t += Time.deltaTime) { mateGo.transform.position = Origin; yield return 0f; }

            float maxLean = 0f, sum = 0f, maxTurn = 0f, minPitch = 90f, maxPitch = -90f;
            int frames = 0, over = 0;
            string at = "-";
            Quaternion lastRel = Quaternion.Inverse(hips.rotation) * chest.rotation;
            const float held = 1.5f, after = 0.7f;
            for (float t = 0f; t < held + after; t += Time.deltaTime)
            {
                bool cleared = t >= held; // vật chắn vừa mất đi
                if (cleared) wall.transform.position = Origin + FarAway;
                K.PlacePlayer(Origin + (c.Player != null && !cleared ? c.Player(t) : FarAway));
                if (c.Point.HasValue) TeammateNodeUtils.HoldAim(mate, agent, Origin + (cleared ? new Vector3(0f, 1.3f, 4f) : c.Point.Value));
                else TeammateNodeUtils.HoldAim(mate, agent, enemyGo);
                yield return 0f;
                float lean = P.Lean(anim), pitch = P.Pitch(gun.Weapon.Muzzle);
                Quaternion rel = Quaternion.Inverse(hips.rotation) * chest.rotation;
                if (t > 0.35f) maxTurn = Mathf.Max(maxTurn, Quaternion.Angle(lastRel, rel) / Mathf.Max(1e-3f, Time.deltaTime));
                lastRel = rel;
                frames++;
                sum += lean;
                if (limit > 0f && lean > limit) over++;
                if (!cleared && t > 1f) { minPitch = Mathf.Min(minPitch, pitch); maxPitch = Mathf.Max(maxPitch, pitch); }
                if (lean <= maxLean) continue;
                maxLean = lean;
                at = $"t={t:0.00}{(cleared ? " (vừa hết chắn)" : "")} nòng {pitch:0}°, đường bắn {gun.LineOfFireBlock} {gun.LineOfFireBlocker}, vướng {avoid.Blocked}, tay hạ {avoid.LowerAngle:0}°, lệch {gun.AimError:0}°";
            }
            if (limit <= 0f) limit = maxLean + MaxExtraLean;
            T.Log($"   (thông tin) lưng TB {sum / Mathf.Max(1, frames):0}°, max {maxLean:0}° [{at}]; nòng chúc {minPitch:0}..{maxPitch:0}°; ngực đổi hướng tối đa {maxTurn:0}°/s; quá giới hạn {over}/{frames} frame");
            T.Check(maxLean <= limit, $"{c.Name}: lưng {maxLean:0}° <= {limit:0}°");
        }
        UnityEngine.Object.Destroy(floor);
    }

    private static GameObject Box(string name, Vector3 at, Vector3 size)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.position = at;
        go.transform.localScale = size;
        return go;
    }

    private static GameObject Spawn(string path, Vector3 at, Transform parent)
    {
        GameObject go = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path), at, Quaternion.identity, parent);
        go.SetActive(false);
        go.name = "NPCTest_" + go.name;
        if (go.TryGetComponent(out NavMeshAgent agent)) agent.enabled = false; // bãi thử không có NavMesh
        if (go.TryGetComponent(out Unity.Behavior.BehaviorGraphAgent graph)) graph.enabled = false;
        go.SetActive(true);
        return go;
    }
}
