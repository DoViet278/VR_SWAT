using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Chẩn đoán: mới vào màn (Follow Player On Start tắt), đồng đội phải đứng yên tại chỗ chờ lệnh.
/// Log vị trí / lệnh / agent mỗi 0.25 s trong 8 s. Chạy: Tools/VR SWAT/Tests/Teammate Start Idle.
/// </summary>
[InitializeOnLoad]
public static class TeammateStartIdlePlayModeTests
{
    static TeammateStartIdlePlayModeTests()
    {
        T.Register("Teammate.StartIdle", Test, 30f, false);
        T.Register("Teammate.StartIdleWalk", WalkTest, 60f, false);
    }

    /// <summary>Người chơi đi bộ thẳng tới từng đồng đội (chưa ra lệnh): hai đồng đội phải đứng yên, không né vào tường.</summary>
    private static IEnumerator<float> WalkTest()
    {
        List<Teammate> mates = Teammate.Active.ToList();
        Camera cam = Camera.main;
        if (!T.Check(mates.Count > 0 && cam != null, "có đồng đội + camera")) yield break;
        T.Check(mates.All(m => m.Order == TeammateOrder.HoldAim && m.OrderId <= 1), "chưa có lệnh nào (HoldAim đầu tiên)");
        var start = mates.ToDictionary(m => m, m => m.transform.position);
        var maxMove = mates.ToDictionary(m => m, _ => 0f);
        Transform rig = cam.transform.root;

        foreach (Teammate target in mates.OrderBy(m => Vector3.Distance(m.transform.position, cam.transform.position)))
        {
            for (float t = 0f; t < 6f; t += 0.05f)
            {
                Vector3 to = target.transform.position - cam.transform.position;
                to.y = 0f;
                if (to.magnitude < 0.9f) break;
                rig.position += to.normalized * 1.5f * 0.05f;
                yield return 0.05f;
                foreach (Teammate m in mates)
                    maxMove[m] = Mathf.Max(maxMove[m], Vector3.Distance(start[m], m.transform.position));
            }
        }
        yield return 1.5f;
        foreach (Teammate m in mates)
        {
            maxMove[m] = Mathf.Max(maxMove[m], Vector3.Distance(start[m], m.transform.position));
            T.Check(maxMove[m] < 0.3f, $"{m.CallSign}: người chơi đi sát mà chưa ra lệnh vẫn đứng yên (dời tối đa {maxMove[m]:0.00} m)");
        }
    }

    [MenuItem("Tools/VR SWAT/Tests/Teammate Start Idle")]
    private static void Run() => T.Run("Teammate.StartIdle");

    private static IEnumerator<float> Test()
    {
        List<Teammate> mates = Teammate.Active.ToList();
        if (!T.Check(mates.Count > 0, "scene có đồng đội")) yield break;
        var start = mates.ToDictionary(m => m, m => m.transform.position);
        var maxMove = mates.ToDictionary(m => m, _ => 0f);

        Transform head = Teammate.PlayerHead;
        T.Log(head != null ? $"người chơi (camera) ở {head.position.ToString("F2")}" : "KHÔNG có Camera.main");
        foreach (Teammate m in mates)
            T.Log($"{m.CallSign} ở {m.transform.position.ToString("F2")}, cách người chơi {(head != null ? Vector3.Distance(new Vector3(head.position.x, 0, head.position.z), new Vector3(m.transform.position.x, 0, m.transform.position.z)) : -1f):0.00} m");

        for (float t = 0f; t < 8f; t += 0.25f)
        {
            yield return 0.25f;
            foreach (NPCBodies.Body b in NPCBodies.All)
                if (b.IsPlayer) T.Log($"  +{t + 0.25f:0.00}s người chơi: pos {b.Position.ToString("F2")}, vận tốc {new Vector3(b.Velocity.x, 0, b.Velocity.z).magnitude:0.00} m/s");
            foreach (Teammate m in mates)
            {
                NavMeshAgent a = m.GetComponent<NavMeshAgent>();
                TeammateMakeWay mw = m.GetComponent<TeammateMakeWay>();
                NPCLocomotion loco = m.GetComponent<NPCLocomotion>();
                float d = Vector3.Distance(start[m], m.transform.position);
                maxMove[m] = Mathf.Max(maxMove[m], d);
                T.Log($"  +{t + 0.25f:0.00}s {m.CallSign}: dời {d:0.00} m, lệnh {m.Order} #{m.OrderId}, agent(onNav={a.isOnNavMesh}, hasPath={a.hasPath}, v={a.velocity.magnitude:0.00}, dest={a.destination}), " +
                      $"yield={(mw != null && mw.IsYielding)}, yieldPt={(loco != null ? loco.YieldPoint?.ToString("F2") : "-")}, địch={m.HasEnemyTarget}, canh={m.HasGuardTarget}, " +
                      $"squadBusy={SquadController.Instance != null && SquadController.Instance.IsBusy}");
            }
        }
        foreach (Teammate m in mates)
            T.Check(maxMove[m] < 0.3f, $"{m.CallSign}: đứng yên lúc mới vào màn (dời tối đa {maxMove[m]:0.00} m)");
    }
}
