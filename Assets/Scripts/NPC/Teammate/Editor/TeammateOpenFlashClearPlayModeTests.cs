using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using VRSwat.Grenades;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: lệnh Open, Flash and Clear trước cửa Door-Main (2) (Main Scene, hành lang hẹp ~1 m).
/// - Teammate.OpenFlashClear.AlphaFirst: Alpha đi trước, Bravo đi sau.
/// - Teammate.OpenFlashClear.BravoFirst: Bravo đi trước, Alpha đi sau.
/// - Teammate.OpenFlashClear.HingeApproach: cửa Door-Main (5), đội tới từ phía bản lề (người đi sau phải vượt qua người đi trước).
/// - Teammate.OpenFlashClear.<AlphaFirst|BravoFirst>.<PlayerLeft|PlayerMid|PlayerRight>: người chơi đứng ngay trước cửa Door-Main (2),
///   phía trái (tay nắm) / giữa / phải (bản lề); cửa để nguyên trạng thái của scene (đang khoá: đội phá khoá).
/// - Teammate.OpenFlashClear.<AlphaBlocked|BravoBlocked>: đội tới Door-Main (2) từ phía bản lề, người đi trước vào chỗ bản lề là bịt
///   hành lang, người đi sau (Alpha / Bravo) không vượt qua được để tới tay nắm. Phải đổi vai: người đi trước đi tiếp tới tay nắm
///   mở cửa, người đi sau vào chỗ bản lề ném flash.
/// Quy trình chuẩn phải đúng mọi trường hợp: người đi trước đứng phía bản lề và ném flash, người đi sau đứng phía tay nắm
/// và mở cửa (bị chặn đường thì hai người đổi vai); flash nổ xong người mở cửa vào trước, người ném vào sau; quét xong ra báo cáo với người chơi. Không ai bị kẹt.
/// Tạm tắt mọi nghi phạm / con tin (chỉ trong Play Mode).
/// </summary>
[InitializeOnLoad]
public static class TeammateOpenFlashClearPlayModeTests
{
    private const string AlphaFirst = "Teammate.OpenFlashClear.AlphaFirst";
    private const string BravoFirst = "Teammate.OpenFlashClear.BravoFirst";
    private const string HingeApproach = "Teammate.OpenFlashClear.HingeApproach";
    private const string AlphaBlocked = "Teammate.OpenFlashClear.AlphaBlocked", BravoBlocked = "Teammate.OpenFlashClear.BravoBlocked";
    private const string Door2 = "Enivronment/Door/Door-Main (2)", Door5 = "Enivronment/Door/Door-Main (5)";

    private const float AtDoorZ = -0.12f; // giữa hành lang, cách mặt cửa Door-Main (2) ~0.9 m: khe hai bên người chơi hẹp nhất

    static TeammateOpenFlashClearPlayModeTests()
    {
        T.Register(AlphaFirst, () => Run(Door2, true, 0.05f, -1.15f, -2.6f), 150f);
        T.Register(BravoFirst, () => Run(Door2, false, 0.05f, -1.15f, -2.6f), 150f);
        T.Register(HingeApproach, () => Run(Door5, true, -1.2f, -2.4f, -3.8f), 150f);
        // Chỗ đứng lấy từ lần kẹt thật trong Play Mode: người chơi ở đầu hành lang phía bản lề, đội đứng trước mặt.
        T.Register(AlphaBlocked, () => Run(Door2, false, 1.1f, 2f, 2.45f, -0.48f, true, true, 0.3f), 170f);
        T.Register(BravoBlocked, () => Run(Door2, true, 1.1f, 2f, 2.45f, -0.48f, true, true, 0.3f), 170f);
        foreach (bool alphaFirst in new[] { true, false })
        foreach ((string where, float playerX, float frontX) in new[] { ("PlayerLeft", -0.77f, -1.75f), ("PlayerMid", 0f, -1.1f), ("PlayerRight", 0.77f, -0.5f) })
        {
            bool alpha = alphaFirst;
            float px = playerX, fx = frontX;
            T.Register($"{(alpha ? AlphaFirst : BravoFirst)}.{where}", () => Run(Door2, alpha, fx, fx - 1.1f, px, AtDoorZ, true), 170f);
        }
    }

    [MenuItem("Tools/VR SWAT/Tests/Teammate - Open Flash Clear (Alpha first)")]
    private static void RunAlpha() => T.Run(AlphaFirst);

    [MenuItem("Tools/VR SWAT/Tests/Teammate - Open Flash Clear (Bravo first)")]
    private static void RunBravo() => T.Run(BravoFirst);

    [MenuItem("Tools/VR SWAT/Tests/Teammate - Open Flash Clear (hinge side approach)")]
    private static void RunHinge() => T.Run(HingeApproach);

    [MenuItem("Tools/VR SWAT/Tests/Teammate - Open Flash Clear (Alpha blocked, swap roles)")]
    private static void RunAlphaBlocked() => T.Run(AlphaBlocked);

    [MenuItem("Tools/VR SWAT/Tests/Teammate - Open Flash Clear (Bravo blocked, swap roles)")]
    private static void RunBravoBlocked() => T.Run(BravoBlocked);

    /// <param name="frontX">Người đi trước cách giữa cửa ngần này m theo trục X world (dọc hành lang).</param>
    /// <param name="swaps">Người đi sau chắc chắn bị người đi trước chặn đường: hai người phải đổi vai cho nhau.</param>
    /// <param name="rearZ">Người đi sau đứng ở z này: sát tường cửa (0.3) thì không lách được qua người đi trước đang đứng ở bản lề.</param>
    private static IEnumerator<float> Run(string doorPath, bool alphaFirst, float frontX, float rearX, float playerX, float playerZ = -0.1f, bool keepLock = false, bool swaps = false, float rearZ = -0.1f)
    {
        SquadController squad = SquadController.GetOrCreate();
        foreach (Teammate t in Object.FindObjectsByType<Teammate>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            for (Transform p = t.transform; p != null; p = p.parent)
                if (!p.gameObject.activeSelf) p.gameObject.SetActive(true);
        yield return 1f;

        Teammate alpha = Teammate.Active.FirstOrDefault(t => t != null && t.CallSign == "Alpha");
        Teammate bravo = Teammate.Active.FirstOrDefault(t => t != null && t != alpha);
        if (!T.Check(alpha != null && bravo != null, "scene có 2 đồng đội")) yield break;
        foreach (NPC n in NPC.Active.ToList()) if (n != null && n.Team == Team.Suspect) n.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.ToList()) if (h != null) h.gameObject.SetActive(false);

        GameObject root = GameObject.Find(doorPath);
        DoorController door = root != null ? root.GetComponentInChildren<DoorController>() : null;
        if (!T.Check(door != null && door.stackLeft != null && door.clearLeft != null, $"scene có cửa {doorPath} đủ điểm")) yield break;
        if (!keepLock && door.State == DoorState.Locked) door.Unlock();

        Teammate front = alphaFirst ? alpha : bravo, rear = alphaFirst ? bravo : alpha;
        bool leftIsHandle = SquadController.IsHandleSide(door, door.stackLeft.position);
        Vector3 handleSpot = (leftIsHandle ? door.stackLeft : door.stackRight).position;
        Vector3 hingeSpot = (leftIsHandle ? door.stackRight : door.stackLeft).position;
        Vector3 mid = (handleSpot + hingeSpot) * 0.5f;
        float corridorZ = -0.1f; // giữa hành lang

        // Người chơi đứng cuối hàng, nhìn về phía cửa.
        Camera cam = Camera.main;
        if (!T.Check(cam != null, "có camera người chơi")) yield break;
        Vector3 player = new(mid.x + playerX, mid.y + 1.6f, playerZ);
        cam.transform.root.position += player - cam.transform.position;
        Warp(front, new Vector3(mid.x + frontX, mid.y, corridorZ));
        Warp(rear, new Vector3(mid.x + rearX, mid.y, rearZ));
        squad.Issue(SquadCommand.Cover, null, null, null, null, mid + Vector3.up * 1.3f);
        yield return 0.6f;
        T.Log($"   cửa {door.State}; đi trước {front.CallSign} {front.transform.position:F2}, đi sau {rear.CallSign} {rear.transform.position:F2}, người chơi {cam.transform.position:F2}");
        T.Log($"   tay nắm {handleSpot:F2}, bản lề {hingeSpot:F2}");
        foreach (Teammate m in new[] { front, rear })
            if (m.TryGetFollowSlot(out Vector3 slot)) T.Log($"   (nếu đang Follow Me thì {m.CallSign} đứng ở {slot:F2})");

        var mates = new[] { front, rear };
        var loco = mates.ToDictionary(m => m, m => m.GetComponent<NPCLocomotion>());
        var stuck = mates.ToDictionary(m => m, _ => 0f);
        var worst = mates.ToDictionary(m => m, _ => 0f);
        var run = mates.ToDictionary(m => m, _ => 0f);
        var entered = mates.ToDictionary(m => m, _ => -1f);
        var existing = new HashSet<Flashbang>(Object.FindObjectsByType<Flashbang>(FindObjectsSortMode.None));

        float start = Time.time, tStack = -1f, tOpen = -1f, tFlash = -1f, tBang = -1f;
        Teammate opener = null, thrower = null;
        Teammate flasher = swaps ? rear : front, doorman = swaps ? front : rear; // vai lúc xếp chỗ xong
        void OnStacked(DoorController d)
        {
            if (tStack >= 0f) return;
            tStack = Time.time;
            foreach (Teammate m in mates)
                T.Log($"   +{Time.time - start:0.0} s xếp chỗ: {m.CallSign} {m.transform.position:F2}, cách bản lề {Flat(m.transform.position, hingeSpot):0.00} m, tay nắm {Flat(m.transform.position, handleSpot):0.00} m");
            T.Check(Flat(flasher.transform.position, hingeSpot) < 0.5f, $"người ném flash ({flasher.CallSign}) đứng phía bản lề");
            T.Check(Flat(doorman.transform.position, handleSpot) < 0.5f, $"người mở cửa ({doorman.CallSign}) đứng phía tay nắm");
        }
        squad.OnStacked.AddListener(OnStacked);
        var idle = mates.ToDictionary(m => m, _ => 0f); // đang phải đi tới chỗ mà đứng yên (kể cả khi không báo bị chặn; không tính lúc xoay người tại chỗ)
        var worstIdle = mates.ToDictionary(m => m, _ => 0f);
        void OnFinished(Teammate m, int id, bool ok)
        {
            if (mates.Contains(m) && m.Order == TeammateOrder.MoveTo && tStack < 0f)
                T.Log($"   +{Time.time - start:0.00} s {m.CallSign} báo tới chỗ ({ok}) tại {m.transform.position:F2}, còn cách đích {Flat(m.transform.position, m.OrderPos):0.00} m");
        }
        Teammate.OrderFinished += OnFinished;
        if (!T.Check(squad.Issue(SquadCommand.OpenFlashAndClear, door), $"ra lệnh Open, Flash and Clear ({squad.LastRejectReason})")) yield break;

        bool Tracing(Teammate m) => (m.Order == TeammateOrder.ClearRoom && entered[m] < 0f) || (m.Order == TeammateOrder.MoveTo && tStack < 0f && !m.IsOrderFinished);
        float last = Time.time, nextTrace = 0f, nextEntry = 0f;
        while (squad.IsBusy && Time.time - start < 110f)
        {
            yield return 0f;
            float dt = Time.time - last;
            last = Time.time;
            if (tOpen < 0f && SquadController.IsOpen(door))
            {
                tOpen = Time.time;
                opener = mates.FirstOrDefault(m => m.Order == TeammateOrder.OpenDoor);
                T.Log($"   +{tOpen - start:0.0} s cửa mở, người mở: {(opener != null ? opener.CallSign : "?")}");
            }
            bool live = Object.FindObjectsByType<Flashbang>(FindObjectsSortMode.None).Any(f => f != null && !existing.Contains(f) && f.isActiveAndEnabled);
            if (tFlash < 0f && live)
            {
                tFlash = Time.time;
                thrower = mates.FirstOrDefault(m => m.Order == TeammateOrder.ThrowFlash);
                T.Log($"   +{tFlash - start:0.0} s flash ra tay, người ném: {(thrower != null ? $"{thrower.CallSign} {thrower.transform.position:F2}" : "?")}");
            }
            if (tFlash >= 0f && tBang < 0f && !live)
            {
                tBang = Time.time;
                T.Log($"   +{tBang - start:0.0} s flash nổ");
            }
            foreach (Teammate m in mates)
            {
                bool blocked = loco[m].Blocking is NPCLocomotion.BlockState.Waiting or NPCLocomotion.BlockState.NoRoute;
                if (blocked) { stuck[m] += dt; run[m] += dt; worst[m] = Mathf.Max(worst[m], run[m]); }
                else run[m] = 0f;
                if (tStack < 0f && m.Order == TeammateOrder.MoveTo && !m.IsOrderFinished && !loco[m].IsTurning && loco[m].Velocity.magnitude < 0.1f)
                {
                    idle[m] += dt;
                    worstIdle[m] = Mathf.Max(worstIdle[m], idle[m]);
                }
                else idle[m] = 0f;
                if (entered[m] < 0f && door.transform.InverseTransformPoint(m.transform.position).z > 0.3f)
                {
                    entered[m] = Time.time;
                    T.Log($"   +{Time.time - start:0.0} s {m.CallSign} qua cửa");
                }
            }
            // Qua cửa: ghi lại từng 0.4 s để thấy vì sao vào chậm.
            if (Time.time > nextEntry && mates.Any(m => Tracing(m)))
            {
                nextEntry = Time.time + 0.4f;
                foreach (Teammate m in mates.Where(Tracing))
                    T.Log($"   +{Time.time - start:0.0} s {m.CallSign} {m.Order} {m.transform.position:F2} hướng {m.transform.eulerAngles.y:0}°, xoay {loco[m].IsTurning}, {loco[m].Blocking}, " +
                          $"{loco[m].Velocity.magnitude:0.00} m/s, choáng {NPCStun.IsStunnedObject(m.gameObject)}, chú ý {loco[m].HasAttention}, chờ cửa {(m.GetComponent<NPCDoorPassage>().WaitingDoor != null)} -> {Agent(m)}");
            }
            if (squad.WaitingForPlayer || mates.Any(m => run[m] > 8f))
            {
                T.Fail(squad.WaitingForPlayer ? "đội không tự mở được cửa, đứng chờ người chơi" : "có người bị chặn đường quá 8 s, dừng test");
                break;
            }
            if (mates.Any(m => run[m] > 0.3f || idle[m] > 0.4f) && Time.time > nextTrace)
            {
                nextTrace = Time.time + 1f;
                T.Log($"   +{Time.time - start:0.0} s KẸT: " + string.Join("; ", mates.Select(m =>
                    $"{m.CallSign} {m.Order} {loco[m].Blocking} tại {m.transform.position:F2} -> {Agent(m)}")));
            }
        }
        squad.OnStacked.RemoveListener(OnStacked);
        Teammate.OrderFinished -= OnFinished;

        T.Log($"   xong sau {Time.time - start:0.0} s; bị chặn: " + string.Join(", ", mates.Select(m => $"{m.CallSign} tổng {stuck[m]:0.0} s, lâu nhất {worst[m]:0.0} s, đứng ì {worstIdle[m]:0.0} s")));
        T.Check(!squad.IsBusy, "lệnh chạy xong");
        T.Check(mates.All(m => worst[m] < 1.5f), "không ai bị chặn đường quá 1.5 s");
        T.Check(tStack > 0f && tStack - start < (swaps ? 10f : 8f), $"xếp chỗ xong trong {(swaps ? 10 : 8)} s ({tStack - start:0.0} s)");
        T.Check(mates.All(m => worstIdle[m] < 1.5f), "đi tới chỗ stack không ai đứng ì quá 1.5 s");
        T.Check(squad.RolesSwapped == swaps, swaps ? "bị chặn đường lúc xếp chỗ thì đổi vai" : "không bị chặn thì giữ nguyên vai");
        T.Check(opener == doorman, $"{(swaps ? "người đi trước" : "người đi sau")} ({doorman.CallSign}) mở cửa");
        T.Check(thrower == flasher, $"{(swaps ? "người đi sau" : "người đi trước")} ({flasher.CallSign}) ném flash");
        T.Check(tOpen > 0f && tFlash > tOpen, "cửa mở rồi mới ném flash");
        T.Check(tBang > 0f && mates.All(m => entered[m] > tBang), "flash nổ xong mới vào phòng");
        T.Check(entered[doorman] > 0f && entered[flasher] > entered[doorman], $"người mở cửa ({doorman.CallSign}) vào trước, người ném ({flasher.CallSign}) vào sau");
        T.Check(squad.LastClearedDoor == door, "kiểm tra phòng xong");
        float report = mates.Min(m => Flat(m.transform.position, cam.transform.position));
        T.Check(report < 2.8f, $"ra ngoài báo cáo cạnh người chơi (cách {report:0.0} m)");
    }

    private static string Agent(Component c)
    {
        NavMeshAgent a = c.GetComponent<NavMeshAgent>();
        return $"{a.destination:F2} (path {a.hasPath}, còn {a.remainingDistance:0.00}, muốn {a.desiredVelocity.magnitude:0.00} m/s hướng {Quaternion.LookRotation(a.desiredVelocity.sqrMagnitude > 0.001f ? a.desiredVelocity : Vector3.forward).eulerAngles.y:0}°, dừng {a.isStopped})";
    }

    private static void Warp(Component c, Vector3 pos)
    {
        if (!NavMesh.SamplePosition(pos, out NavMeshHit hit, 0.6f, NavMesh.AllAreas)) return;
        if (c.TryGetComponent(out NavMeshAgent a) && a.enabled) a.Warp(hit.position);
        c.transform.position = hit.position;
    }

    private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;
}
