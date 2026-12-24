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
/// Test Play Mode "Teammate.TightCombat": Teammate chạy AI thật trong chỗ chật, vừa sát tường vừa sát người chơi. Phòng thử tạm
/// ngoài bản đồ (sàn, tường, NavMesh dựng lúc Play). Kiểm tra: lưng không gập, không viên nào bắn lúc nòng lệch / xuống chân.
/// - Giao chiến: Enemy áp sát khi lưng Teammate sát tường / kẹt góc phòng; Enemy ở xa mà người chơi đứng ngay trước mặt.
/// - Không giao chiến: canh điểm trên tường sát mặt; đang đi theo người chơi thì có tiếng súng sau tường.
/// </summary>
[InitializeOnLoad]
public static class TeammateTightCombatPlayModeTests
{
    private const float MaxLean = 25f;
    private const string TeammatePrefab = "Assets/Prefabs/NPC/Teammate.prefab";
    private static readonly Vector3 Origin = new(0f, -200f, 0f);

    static TeammateTightCombatPlayModeTests() => T.Register("Teammate.TightCombat", Run, 80f);

    [MenuItem("Tools/VR SWAT/Tests/Teammate - Tight Combat")]
    private static void RunMenu() => T.Run("Teammate.TightCombat");

    private class Case
    {
        public string Name;
        public (Vector3 at, float yaw)[] Walls;
        public Vector3 Player;
        public Vector3? Enemy;     // null = không có địch
        public Vector3? HoldAt;    // lệnh HoldAim, nhìn điểm này
        public Vector3? NoiseAt;   // đang đi theo người chơi, có tiếng súng ở đây
    }

    private static IEnumerator<float> Run()
    {
        foreach (NPC n in NPC.Active.Where(n => n != null).ToList()) n.gameObject.SetActive(false);
        foreach (Teammate m in Teammate.Active.Where(m => m != null).ToList()) m.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.Where(h => h != null).ToList()) h.gameObject.SetActive(false);
        foreach (SquadController c in Object.FindObjectsByType<SquadController>(FindObjectsSortMode.None)) c.enabled = false;
        if (PlayerRig.Player != null && PlayerRig.Player.TryGetComponent(out SwatPlayerHealth health)) health.Invulnerable = true;

        // Tường đặt theo mặt trong: (tâm mặt tường, yaw 0 = chắn phía trước / sau, 90 = dọc hai bên).
        var back = (new Vector3(0f, 0f, -0.45f), 0f);
        var right = (new Vector3(0.45f, 0f, 0f), 90f);
        var left = (new Vector3(-0.45f, 0f, 0f), 90f);
        var cases = new[]
        {
            new Case { Name = "lưng sát tường, người chơi sát bên trái, Enemy cách 0.8 m", Walls = new[] { back }, Player = new Vector3(-0.65f, 0f, 0f), Enemy = new Vector3(0f, 0f, 0.8f) },
            new Case { Name = "kẹt góc phòng, người chơi chặn bên trái, Enemy cách 0.8 m", Walls = new[] { back, right }, Player = new Vector3(-0.65f, 0f, 0f), Enemy = new Vector3(0f, 0f, 0.8f) },
            new Case { Name = "tường bên phải, người chơi ngay trước mặt, Enemy cách 4 m", Walls = new[] { right }, Player = new Vector3(0f, 0f, 0.65f), Enemy = new Vector3(0f, 0f, 4f) },
            new Case { Name = "tường bên trái, người chơi sát sau lưng, Enemy cách 1.2 m", Walls = new[] { left }, Player = new Vector3(0f, 0f, -0.65f), Enemy = new Vector3(0.2f, 0f, 1.2f) },
            new Case { Name = "canh điểm trên tường cách 1.1 m, người chơi sát bên trái", Walls = new[] { (new Vector3(0f, 0f, 1.1f), 0f) }, Player = new Vector3(-0.65f, 0f, 0f), HoldAt = new Vector3(0f, 1.3f, 1.1f) },
            new Case { Name = "canh điểm trên tường cách 0.8 m, người chơi sát bên phải", Walls = new[] { (new Vector3(0f, 0f, 0.8f), 0f) }, Player = new Vector3(0.65f, 0f, 0f), HoldAt = new Vector3(0f, 1.3f, 0.8f) },
            new Case { Name = "đi theo người chơi, tiếng súng ngay sau tường cách 0.9 m", Walls = new[] { (new Vector3(0f, 0f, 0.9f), 0f) }, Player = new Vector3(-0.65f, 0f, 0f), NoiseAt = new Vector3(0f, 1.3f, 1f) },
        };

        GameObject floor = Box("NPCTest_Floor", Origin - Vector3.up * 0.5f, new Vector3(30f, 1f, 30f), 0f);
        var parent = new GameObject("NPCTest_NPCs").transform; // NPC trong scene nằm chung một object cha
        var settings = default(NavMeshBuildSettings);
        NavMeshDataInstance mesh = default;
        P.s_Shots.Clear();
        NPCWeaponHolder.AnyFired += P.OnFired;
        try
        {
            foreach (Case c in cases)
            {
                var walls = c.Walls.Select(w => Box("NPCTest_Wall", Origin + w.at + Vector3.up * 1.5f + Outward(w.at) * 0.1f, new Vector3(12f, 3f, 0.2f), w.yaw)).ToList();
                Physics.SyncTransforms();
                if (settings.agentTypeID == 0)
                {
                    var prefabAgent = AssetDatabase.LoadAssetAtPath<GameObject>(TeammatePrefab).GetComponent<NavMeshAgent>();
                    settings = NavMesh.GetSettingsByID(prefabAgent.agentTypeID);
                }
                mesh = NavMesh.AddNavMeshData(NavMeshBuilder.BuildNavMeshData(settings, Sources(walls.Prepend(floor)), new Bounds(Vector3.zero, Vector3.one * 60f), Origin, Quaternion.identity));
                K.PlacePlayer(Origin + c.Player);
                GameObject mateGo = Spawn(TeammatePrefab, Origin, Vector3.forward, parent);
                GameObject enemyGo = c.Enemy.HasValue ? Spawn(T.EnemyPrefabPath, Origin + c.Enemy.Value, Vector3.back, parent) : null;
                yield return 0.3f;
                Teammate mate = mateGo.GetComponent<Teammate>();
                mate.Npc.SetMaxHealth(100000f);
                NPCWeaponHolder gun = mateGo.GetComponentInChildren<NPCWeaponHolder>();
                Animator anim = gun.GetComponent<Animator>();
                foreach (Animator a in parent.GetComponentsInChildren<Animator>()) a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                if (enemyGo != null)
                {
                    NPC enemy = enemyGo.GetComponent<NPC>();
                    enemy.SetMaxHealth(100000f);
                    if (NPCMorale.Of(enemy) != null) NPCMorale.Of(enemy).enabled = false;
                    enemy.JoinFight(mateGo);
                    mate.Npc.JoinFight(enemyGo);
                }
                if (c.HoldAt.HasValue) mate.GiveOrder(TeammateOrder.HoldAim, Origin, Origin + c.HoldAt.Value);
                if (c.NoiseAt.HasValue) mateGo.GetComponent<NPCLocomotion>().Attend(Origin + c.NoiseAt.Value, 6f);

                P.s_Shots.Clear();
                float maxLean = 0f, start = Time.time, aimed = 0f;
                int frames = 0, over = 0, broken = 0;
                string at = "-";
                bool shot = false;
                var track = new List<string>();
                float length = enemyGo != null ? 6f : 4f, nextTrack = 0f, firstShot = -1f;
                Quaternion enemyRot = enemyGo != null ? enemyGo.transform.rotation : Quaternion.identity;
                float enemyStep = 0f; // Enemy xoay cả người nhiều nhất trong một frame
                string enemyStepAt = "-";
                while (Time.time - start < length)
                {
                    yield return 0f;
                    float lean = P.Lean(anim), pitch = P.Pitch(gun.Weapon.Muzzle);
                    if (!float.IsFinite(lean) || !float.IsFinite(pitch)) { broken++; continue; }
                    frames++;
                    if (firstShot < 0f && P.s_Shots.Count > 0) firstShot = Time.time - start;
                    if (enemyGo != null)
                    {
                        float step = Quaternion.Angle(enemyRot, enemyGo.transform.rotation);
                        enemyRot = enemyGo.transform.rotation;
                        if (step > enemyStep) { enemyStep = step; enemyStepAt = $"t={Time.time - start:0.00}, frame dài {Time.deltaTime * 1000f:0} ms"; }
                    }
                    if (enemyGo != null && Time.time >= nextTrack)
                    {
                        nextTrack = Time.time + 0.75f;
                        Vector3 toEnemy = enemyGo.transform.position - mateGo.transform.position;
                        track.Add($"{K.Flat(toEnemy):0.0}m/mặt {Vector3.Angle(mateGo.transform.forward, Vector3.ProjectOnPlane(toEnemy, Vector3.up)):0}°/nòng {(gun.IsAiming ? $"{gun.AimError:0}°" : "hạ")}{(gun.IsLineOfFireBlocked ? "/chắn " + gun.LineOfFireBlocker : gun.IsFireObstructed ? "/vướng" : "")}{(gun.IsReloading ? "/thay đạn" : "")}{(mateGo.GetComponent<NavMeshAgent>().velocity.magnitude > 0.1f ? "/đi" : "")}");
                    }
                    if (gun.IsAiming) aimed += Time.deltaTime;
                    if (lean > MaxLean) over++;
                    if (!shot && Time.time - start > 1f) { shot = true; K.Snapshot(mate, anim, $"tight{System.Array.IndexOf(cases, c)}"); }
                    if (lean <= maxLean) continue;
                    maxLean = lean;
                    at = $"t={Time.time - start:0.00}, cách tường {WallGap(mateGo, walls):0.00} m, người chơi {K.Flat(PlayerRig.Head.position - mateGo.transform.position):0.00} m" +
                         $"{(enemyGo != null ? $", Enemy {K.Flat(enemyGo.transform.position - mateGo.transform.position):0.00} m" : "")}, nòng chúc {pitch:0}°, đường bắn {gun.LineOfFireBlock} {gun.LineOfFireBlocker}, lệch {gun.AimError:0}°, cột sống xoay thêm {gun.AimSpinePitch:0}°, tốc độ {mateGo.GetComponent<NavMeshAgent>().velocity.magnitude:0.0} m/s";
                }
                int all = P.s_Shots.Values.Sum(s => s.All), bad = P.s_Shots.Values.Sum(s => Mathf.Max(s.Bad, s.Low));
                T.Log($"   (thông tin) {c.Name}: lưng tối đa {maxLean:0}° [{at}], quá {MaxLean}° {over}/{frames} frame, giơ súng {aimed:0.0} s, " +
                      string.Join("; ", P.s_Shots.Select(s => $"{s.Key} bắn {s.Value.All}, lệch {s.Value.Bad}, vào chân {s.Value.Low}, lệch nhất {s.Value.Error:0}° ({s.Value.Worst})")));
                if (enemyGo != null) T.Log($"   (thông tin) {c.Name}: Teammate mỗi 0.75 s: {string.Join("  ", track)}, phát đầu sau {firstShot:0.0} s, Enemy xoay mạnh nhất {enemyStep:0}°/frame ({enemyStepAt})");
                T.Check(broken == 0 && maxLean <= MaxLean, $"{c.Name}: lưng {maxLean:0}° <= {MaxLean}°" + (broken > 0 ? $", {broken} frame xương hỏng (NaN)" : ""));
                if (enemyGo != null) T.Check(bad == 0, $"{c.Name}: không bắn lúc nòng lệch / xuống chân ({bad}/{all} viên)");

                Object.Destroy(mateGo);
                if (enemyGo != null) Object.Destroy(enemyGo);
                foreach (GameObject w in walls) Object.Destroy(w);
                NavMesh.RemoveNavMeshData(mesh);
                yield return 0.1f;
            }
        }
        finally { NPCWeaponHolder.AnyFired -= P.OnFired; }
    }

    private static Vector3 Outward(Vector3 v) => Mathf.Abs(v.x) > Mathf.Abs(v.z) ? new Vector3(Mathf.Sign(v.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(v.z));

    private static float WallGap(GameObject who, List<GameObject> walls)
    {
        Vector3 p = who.transform.position + Vector3.up;
        return walls.Min(w => Vector3.Distance(w.GetComponent<Collider>().ClosestPoint(p), p));
    }

    private static List<NavMeshBuildSource> Sources(IEnumerable<GameObject> boxes) => boxes.Select(b => new NavMeshBuildSource
    {
        shape = NavMeshBuildSourceShape.Box,
        size = b.transform.localScale,
        transform = Matrix4x4.TRS(b.transform.position, b.transform.rotation, Vector3.one),
        area = 0,
    }).ToList();

    private static GameObject Box(string name, Vector3 at, Vector3 size, float yaw)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, yaw, 0f));
        go.transform.localScale = size;
        return go;
    }

    private static GameObject Spawn(string path, Vector3 at, Vector3 facing, Transform parent)
    {
        GameObject go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path), at, Quaternion.LookRotation(facing), parent);
        go.name = "NPCTest_" + go.name;
        return go;
    }
}
