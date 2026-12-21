using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: ô Follow Player On Start của Teammate.
/// 1. Bật (mặc định): đồng đội trong scene vào màn là Follow.
/// 2. Tắt: bản sao đồng đội vào màn đứng tại chỗ (HoldAim), người chơi đi xa vẫn không đi theo.
/// 3. Ra lệnh Follow Me / Move Forward / Cover Me: bắt đầu đi theo (Order = Follow, đội hình đúng).
/// </summary>
[InitializeOnLoad]
public static class TeammateFollowOnStartPlayModeTests
{
    static TeammateFollowOnStartPlayModeTests() => T.Register("Teammate.FollowOnStart", FollowOnStart, 60f);

    [MenuItem("Tools/VR SWAT/Tests/Teammate - Follow Player On Start")]
    private static void RunTest() => T.Run("Teammate.FollowOnStart");

    private static IEnumerator<float> FollowOnStart()
    {
        List<Teammate> mates = Teammate.Active.Where(t => t != null && !t.IsDead).ToList();
        if (!T.Check(mates.Count > 0, $"scene có đồng đội ({mates.Count})")) yield break;
        Teammate source = mates[0];

        // 1. Mặc định bật: vào màn là Follow.
        T.Check(source.FollowPlayerOnStart, "mặc định Follow Player On Start = bật");
        T.Check(source.Order == TeammateOrder.Follow, $"đồng đội bật ô: Order = Follow ({source.Order})");

        // 2. Bản sao tắt ô (đặt trước Start: Instantiate chạy Awake ngay, Start ở frame sau).
        Teammate clone = Object.Instantiate(source, source.transform.position, source.transform.rotation);
        clone.FollowPlayerOnStart = false;
        clone.Invulnerable = true;
        foreach (Teammate m in mates) m.gameObject.SetActive(false);
        yield return 0.5f;
        T.Check(clone.Order == TeammateOrder.HoldAim, $"tắt ô: vào màn Order = HoldAim ({clone.Order})");
        Vector3 start = clone.transform.position;

        T.MovePlayerAway(start, 12f);
        yield return 4f;
        float moved = Vector3.Distance(start, clone.transform.position);
        T.Check(clone.Order == TeammateOrder.HoldAim && moved < 0.5f, $"tắt ô: người chơi đi xa, đồng đội đứng yên (đi {moved:0.00} m)");

        // 3. Ra lệnh trong menu thì mới đi theo.
        SquadController squad = SquadController.GetOrCreate();
        foreach (var (cmd, formation) in new[]
                 {
                     (SquadCommand.FallIn, SquadFormation.FollowMe),
                     (SquadCommand.MoveForward, SquadFormation.MoveForward),
                     (SquadCommand.CoverMe, SquadFormation.CoverMe),
                 })
        {
            if (!T.Check(squad.Issue(cmd), $"{cmd}: ra lệnh được ({squad.LastRejectReason})")) continue;
            yield return 0.3f;
            T.Check(clone.Order == TeammateOrder.Follow && squad.Formation == formation,
                $"{cmd}: Order = Follow ({clone.Order}), đội hình {squad.Formation}");
        }
        yield return 4f;
        float movedAfter = Vector3.Distance(start, clone.transform.position);
        T.Check(movedAfter > 2f, $"sau lệnh: đồng đội đi theo người chơi (đi {movedAfter:0.00} m)");

        Object.Destroy(clone.gameObject);
        foreach (Teammate m in mates) m.gameObject.SetActive(true);
    }
}
