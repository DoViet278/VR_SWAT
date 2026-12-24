using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using H = EnemyOfficerTagPlayModeTests;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode (Main Scene): đội bị bắn thì đồng đội ưu tiên bắn trả / hỗ trợ trên mọi việc khác. AI và đạn thật.
/// - Teammate.ReturnFire.Door    : Alpha mở cửa Door-Main (2) thì bị Enemy trong phòng bắn, Bravo đang dở lệnh của đội.
/// - Teammate.ReturnFire.Player  : người chơi bị bắn, Alpha đang canh nghi phạm ở chỗ khuất, Bravo đang đi theo.
/// - Teammate.ReturnFire.Hostage : Enemy đang giữ con tin, bị hô thì buông nhưng không đầu hàng mà bắn Alpha.
/// Enemy rất nhiều máu, đội bất tử: đủ thời gian đo cả hai người cùng bắn.
/// </summary>
[InitializeOnLoad]
public static class TeammateReturnFirePlayModeTests
{
    private const string Door = "Teammate.ReturnFire.Door", Player = "Teammate.ReturnFire.Player", Hostages = "Teammate.ReturnFire.Hostage";
    private const float ReturnWithin = 3f;    // người bị bắn / đang thấy địch
    private const float SupportWithin = 12f;  // người phải chạy từ chỗ khuất tới

    static TeammateReturnFirePlayModeTests()
    {
        T.Register(Door, DoorTest, 90f, true);
        T.Register(Player, PlayerTest, 90f, true);
        T.Register(Hostages, HostageTest, 90f, true);
    }

    [MenuItem("Tools/VR SWAT/Tests/Return Fire - Opening Door")]
    private static void RunDoor() => T.Run(Door);

    [MenuItem("Tools/VR SWAT/Tests/Return Fire - Player Shot")]
    private static void RunPlayer() => T.Run(Player);

    [MenuItem("Tools/VR SWAT/Tests/Return Fire - Hostage Released")]
    private static void RunHostage() => T.Run(Hostages);

    // ---------- 1. Mở cửa thì bị bắn ----------

    private static IEnumerator<float> DoorTest()
    {
        if (!Setup(out Teammate alpha, out Teammate bravo)) yield break;
        GameObject root = GameObject.Find("Enivronment/Door/Door-Main (2)");
        if (!T.Check(root != null, "có Door-Main (2)")) yield break;
        DoorController door = root.GetComponentInChildren<DoorController>();
        T.MovePlayerAway(door.transform.position, 45f);
        door.Unlock(); // cửa này khoá sẵn trong scene

        // Trước ô cửa, cách ~2.5 m phía trong phòng.
        NavMesh.SamplePosition(new Vector3(4.8f, 3.25f, 3.3f), out NavMeshHit inRoom, 1f, NavMesh.AllAreas);
        NPC enemy = SpawnEnemy(inRoom.position, door.transform.position);
        H.Warp(alpha, door.stackLeft.position);
        H.Warp(bravo, door.stackRight.position);
        foreach (Teammate t in new[] { alpha, bravo })
            t.GiveOrder(TeammateOrder.HoldAim, t.transform.position, inRoom.position + Vector3.up * 1.3f);
        yield return 1f;
        T.Check(door.State == DoorState.Closed && !alpha.HasEnemyTarget && !bravo.HasEnemyTarget, $"cửa {door.State}, Alpha và Bravo chưa thấy địch");
        SquadController squad = SquadController.GetOrCreate();
        if (!T.Check(squad.Issue(SquadCommand.OpenDoor, door, false, door.stackLeft.position, alpha), $"ra lệnh mở cửa ({squad.LastRejectReason})")) yield break;

        for (float t = 0f; t < 15f && Mathf.Abs(door.Angle) < 25f; t += 0.05f) yield return 0.05f;
        T.Check(Mathf.Abs(door.Angle) >= 25f, $"Alpha đang mở cửa (góc {door.Angle:0}°)");
        T.Log($"   lúc cửa mở: Alpha lệnh {alpha.Order} (xong {alpha.IsOrderFinished}), Bravo lệnh {bravo.Order} (xong {bravo.IsOrderFinished}), đội bận {squad.IsBusy}");
        enemy.JoinFight(alpha.gameObject);
        Graph(enemy, true);
        var w = new Watch(enemy, alpha, bravo);
        while (w.Step(alpha.gameObject)) yield return 0.05f;
        w.Report("đồng đội", ReturnWithin, SupportWithin);
        w.Dispose();
    }

    // ---------- 2. Người chơi bị bắn ----------

    private static IEnumerator<float> PlayerTest()
    {
        if (!Setup(out Teammate alpha, out Teammate bravo)) yield break;
        GameObject player = PlayerRig.Player;
        if (!T.Check(player != null, "có người chơi")) yield break;
        SwatPlayerHealth health = player.GetComponent<SwatPlayerHealth>();
        health.Invulnerable = true;

        NPC enemy = SpawnEnemy(new Vector3(10.25f, 0.04f, 6.2f), new Vector3(10.25f, 0f, 0f));
        yield return 0.3f;
        if (!(H.TryFindOpenPair(enemy.GetComponent<NavMeshAgent>(), out Vector3 enemyAt, out Vector3 playerAt)
                     && TryFindHidden(enemy, enemyAt, playerAt, out Vector3 hide)))
        {
            T.Fail("không có chỗ bố trí");
            yield break;
        }
        H.Warp(enemy, enemyAt);
        H.Face(enemy, playerAt);
        // Người chơi chờ ở chỗ bắt đầu màn (khuất Enemy). Không dời ra xa: ngoài bản đồ không có sàn, rig rơi mất.
        T.Check(!NPCConditionUtils.HasLineOfSight(enemy.gameObject, player), "người chơi đang ngoài tầm nhìn của Enemy");

        // Alpha canh một nghi phạm đã đầu hàng ở chỗ khuất; Bravo cũng ở đó, đang đi theo người chơi.
        NavMesh.SamplePosition(hide + Vector3.right * 1.5f, out NavMeshHit beside, 2f, NavMesh.AllAreas);
        NPC prisoner = SpawnEnemy(beside.position, hide);
        prisoner.name = "NPCTest_Prisoner";
        yield return 0.3f;
        prisoner.Surrender();
        H.Warp(alpha, hide);
        H.Warp(bravo, hide + (hide - beside.position).normalized);
        alpha.GiveOrder(TeammateOrder.HoldAim, hide, beside.position + Vector3.up);
        alpha.SetGuardTarget(prisoner.gameObject);
        bravo.GiveOrder(TeammateOrder.HoldAim, bravo.transform.position, beside.position + Vector3.up);
        yield return 2f;
        T.Check(alpha.HasGuardTarget && !alpha.HasEnemyTarget && !bravo.HasEnemyTarget, "Alpha đang canh nghi phạm, chưa ai biết có địch");

        // Người chơi bước vào tầm nhìn của Enemy.
        Vector3 head = PlayerRig.Head.position;
        player.transform.position += new Vector3(playerAt.x - head.x, 0f, playerAt.z - head.z);
        Physics.SyncTransforms();
        bravo.GiveOrder(TeammateOrder.Follow);
        H.Face(enemy, playerAt);
        enemy.JoinFight(player);
        Graph(enemy, true);
        T.Log($"   Enemy {enemyAt:F1}, người chơi {playerAt:F1}, Alpha {alpha.transform.position:F1}, Bravo {bravo.transform.position:F1}");
        var w = new Watch(enemy, alpha, bravo);
        while (w.Step(player)) yield return 0.05f;
        // Trúng hay trượt là do độ chính xác của Enemy: chỉ ghi lại, điều kiện của tình huống là Enemy bắn vào người chơi.
        T.Log($"   người chơi trúng đạn của Enemy: {health.LastDamage.Source == enemy.gameObject}");
        w.Report("người chơi", SupportWithin, SupportWithin);
        w.Dispose();
    }

    // ---------- 3. Buông con tin rồi bắn ----------

    private static IEnumerator<float> HostageTest()
    {
        if (!Setup(out Teammate alpha, out Teammate bravo)) yield break;
        NPC enemy = SpawnEnemy(new Vector3(10.25f, 0.04f, 6.2f), new Vector3(10.25f, 0f, 0f));
        yield return 0.3f;
        if (!(H.TryFindOpenPair(enemy.GetComponent<NavMeshAgent>(), out Vector3 enemyAt, out Vector3 mateAt)
                     && TryFindHidden(enemy, enemyAt, mateAt, out Vector3 hide)))
        {
            T.Fail("không có chỗ bố trí");
            yield break;
        }
        T.MovePlayerAway(enemyAt, 45f);
        H.Warp(enemy, enemyAt);
        H.Face(enemy, mateAt);
        Vector3 toMate = (mateAt - enemyAt).normalized;
        // Đứng bên cạnh, không chắn ngay trước mặt (Enemy phải vòng ra sau lưng con tin).
        NavMesh.SamplePosition(enemyAt + Vector3.Cross(Vector3.up, toMate) * 1.5f, out NavMeshHit front, 1f, NavMesh.AllAreas);
        Hostage hostage = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(T.HostagePrefabPath), front.position, Quaternion.LookRotation(toMate)).GetComponent<Hostage>();
        hostage.name = "NPCTest_Hostage";
        H.Warp(alpha, mateAt);
        H.Face(alpha, enemyAt);
        H.Warp(bravo, hide);
        alpha.GiveOrder(TeammateOrder.HoldAim, mateAt, enemyAt + Vector3.up * 1.3f);
        bravo.GiveOrder(TeammateOrder.HoldAim, hide, hide + bravo.transform.forward * 4f + Vector3.up * 1.3f);

        EnemyTactics tactics = EnemyNodeUtils.TacticsOf(enemy);
        NPCMorale morale = NPCMorale.Of(enemy);
        tactics.CanTakeHostage = true;
        morale.SetMoraleValue(1f);
        // Dựng cảnh khống chế: đội chưa nổ súng, không thì con tin chạy mất / Enemy đánh nhau trước khi kịp bắt.
        Graph(alpha.Npc, false);
        Graph(bravo.Npc, false);
        enemy.SetTarget(alpha.gameObject);
        enemy.NotifyThreat();
        for (float t = 0f; t < 3f && !enemy.CanSeeTarget; t += 0.1f) yield return 0.1f; // thấy cảnh sát rồi mới chọn việc
        Graph(enemy, true);
        for (float t = 0f; t < 6f && !hostage.IsHeld; t += 0.1f) { morale.SetMoraleValue(1f); yield return 0.1f; }
        if (!T.Check(hostage.IsHeld && hostage.HeldBy == enemy, "Enemy khống chế con tin"))
        {
            T.Log($"      (con tin cách {Vector3.Distance(hostage.transform.position, enemy.transform.position):0.0} m, giơ tay {hostage.IsSurrendered}, Enemy thấy {enemy.CanSeeTarget}, giao chiến {enemy.IsAlerted}, morale {morale.State})");
            yield break;
        }
        Graph(alpha.Npc, true);
        Graph(bravo.Npc, true);
        for (float t = 0f; t < 3f; t += 0.1f) { morale.SetMoraleValue(1f); yield return 0.1f; }

        float hostageHealth = hostage.Health;
        for (int i = 0; i < 4 && hostage.IsHeld; i++)
        {
            Compliance.Order(NPCConditionUtils.EyeOf(alpha.gameObject), 15f, 15f, alpha.gameObject);
            morale.SetMoraleValue(1f);
            for (float t = 0f; t < 0.5f && hostage.IsHeld; t += 0.05f) yield return 0.05f;
        }
        T.Check(!hostage.IsHeld && !enemy.IsSurrendered, "bị hô: Enemy buông con tin, không đầu hàng");
        var w = new Watch(enemy, alpha, bravo);
        while (w.Step(alpha.gameObject)) yield return 0.05f;
        w.Report("đồng đội", ReturnWithin, SupportWithin);
        T.Check(!hostage.IsDead && hostage.Health >= hostageHealth, $"con tin không trúng đạn (máu {hostageHealth:0} -> {hostage.Health:0})");
        w.Dispose();
    }

    // ---------- Đo ----------

    /// <summary>Lúc Enemy bắn phát đầu vào đội, lúc mỗi đồng đội nhận ra và bắn phát đầu SAU đó.</summary>
    private sealed class Watch
    {
        private readonly NPC _enemy;
        private readonly Teammate[] _mates;
        private readonly float[] _reacted = { -1f, -1f }, _fired = { -1f, -1f };
        private readonly string[] _doing = new string[2];
        private readonly Vector3[] _from = new Vector3[2];
        private readonly float _start = Time.time;
        private float _attack = -1f;
        private GameObject _victim, _wanted;
        private readonly List<string> _trace = new();
        private float _nextTrace;

        public Watch(NPC enemy, params Teammate[] mates)
        {
            _enemy = enemy;
            _mates = mates;
            NPCWeaponHolder.AnyFired += OnFired;
        }

        public void Dispose() => NPCWeaponHolder.AnyFired -= OnFired;

        private void OnFired(NPC shooter, GameObject target)
        {
            if (shooter == _enemy)
            {
                if (_attack >= 0f || !NPCTags.IsOfficer(target)) return;
                _attack = Time.time;
                _victim = target;
                for (int i = 0; i < 2; i++)
                {
                    Teammate m = _mates[i];
                    _from[i] = m.transform.position;
                    _doing[i] = $"lệnh {m.Order} (xong {m.IsOrderFinished}), canh {m.HasGuardTarget}, đã nhắm địch {m.EnemyTarget == _enemy && m.HasEnemyTarget}";
                }
                return;
            }
            for (int i = 0; i < 2; i++)
                if (_attack >= 0f && _fired[i] < 0f && shooter == _mates[i].Npc && target == _enemy.gameObject) _fired[i] = Time.time;
        }

        /// <summary>Gọi mỗi bước; false khi đã đo xong hoặc hết giờ.</summary>
        public bool Step(GameObject wanted)
        {
            _wanted = wanted;
            NPCMorale.Of(_enemy).SetMoraleValue(1f); // đứng đánh, không hoảng / đầu hàng
            for (int i = 0; i < 2; i++)
                if (_attack >= 0f && _reacted[i] < 0f && _mates[i].HasEnemyTarget && _mates[i].EnemyTarget == _enemy) _reacted[i] = Time.time;
            if (_attack < 0f) return Time.time - _start < 15f;
            if (Time.time >= _nextTrace)
            {
                _nextTrace = Time.time + 0.75f;
                _trace.Add($"      {Time.time - _attack,4:0.0} s: Enemy {_enemy.transform.position:F1} | {Where(_mates[0])} | {Where(_mates[1])}");
            }
            return (_fired[0] < 0f || _fired[1] < 0f) && Time.time - _attack < 20f;
        }

        private string Where(Teammate m)
        {
            NPCWeaponHolder gun = m.GetComponentInChildren<NPCWeaponHolder>();
            NavMeshAgent agent = m.GetComponent<NavMeshAgent>();
            var pass = m.GetComponent<NPCDoorPassage>();
            DoorController door = DoorController.All.OrderBy(d => Vector3.Distance(d.transform.position, m.transform.position)).First();
            return $"{m.CallSign} {m.transform.position:F1} thấy {m.Npc.CanSeeTarget} đường thấy {NPCConditionUtils.HasLineOfSight(m.gameObject, _enemy.gameObject)} ngắm {gun.IsAiming} chắn {gun.LineOfFireBlock} {gun.LineOfFireBlocker} vướng {gun.IsFireObstructed} vào nòng {gun.IsAimSettledOn(_enemy.gameObject)} " +
                   $"đi {agent.hasPath && !agent.isStopped} tới {agent.destination:F1}, cửa {door.Angle:0}° chờ cửa {(pass != null && pass.WaitingDoor != null)}";
        }

        public void Report(string victimName, float alphaWithin, float bravoWithin)
        {
            if (!T.Check(_attack >= 0f, $"Enemy nổ súng vào đội (sau {(_attack < 0f ? -1f : _attack - _start):0.0} s)"))
            {
                T.Log($"      (Enemy {_enemy.transform.position:F1} quay {_enemy.transform.forward:F1}, nhắm {(_enemy.Target != null ? _enemy.Target.name : "-")}, thấy {_enemy.CanSeeTarget}, giao chiến {_enemy.IsAlerted}, " +
                      $"{_wanted.name} tâm {NPCConditionUtils.CenterOf(_wanted):F1}, đường thấy {NPCConditionUtils.HasLineOfSight(_enemy.gameObject, _wanted)}, đầu người chơi {PlayerRig.Head.position:F1})");
                return;
            }
            // Bắn đồng đội: ai trong hai người cũng được (Enemy tự chọn). Bắn người chơi: phải đúng người chơi.
            T.Check(_victim == _wanted || (_victim.CompareTag(NPCTags.Teammate) && _wanted.CompareTag(NPCTags.Teammate)), $"phát đầu bắn vào {victimName} (thực tế: {_victim.name})");
            float[] within = { alphaWithin, bravoWithin };
            bool late = false;
            for (int i = 0; i < 2; i++)
            {
                Teammate m = _mates[i];
                T.Log($"   {m.CallSign} lúc bị bắn: {_doing[i]}");
                T.Check(_reacted[i] >= 0f && _reacted[i] - _attack < 0.5f, $"{m.CallSign} bỏ việc, nhắm Enemy ngay (sau {_reacted[i] - _attack:0.00} s)");
                T.Check(_fired[i] >= 0f && _fired[i] - _attack <= within[i],
                    $"{m.CallSign} bắn Enemy (sau {(_fired[i] < 0f ? -1f : _fired[i] - _attack):0.0} s, đi {Vector3.Distance(_from[i], m.transform.position):0.0} m, giới hạn {within[i]:0} s)");
                late |= _fired[i] < 0f || _fired[i] - _attack > within[i];
                if (_fired[i] < 0f) T.Log($"      ({m.transform.position:F1}, Enemy {_enemy.transform.position:F1}, thấy {m.Npc.CanSeeTarget}, hỗ trợ {m.IsSupporting}, chặn {m.GetComponentInChildren<NPCWeaponHolder>().LineOfFireBlock} {m.GetComponentInChildren<NPCWeaponHolder>().LineOfFireBlocker})");
            }
            if (late) foreach (string line in _trace) T.Log(line);
        }
    }

    // ---------- Dựng cảnh ----------

    private static bool Setup(out Teammate alpha, out Teammate bravo)
    {
        List<Teammate> mates = T.ShowTeammates();
        alpha = bravo = null;
        if (!T.Check(mates.Count >= 2, "có 2 đồng đội")) return false;
        alpha = mates.OrderBy(m => m.Slot).First();
        Teammate first = alpha;
        bravo = mates.First(m => m != first);
        foreach (NPCAgentBase a in NPCAgentBase.All.ToList())
            if (a.GetComponent<Teammate>() == null) a.gameObject.SetActive(false);
        foreach (Teammate m in mates) m.Invulnerable = true;
        return true;
    }

    private static NPC SpawnEnemy(Vector3 at, Vector3 lookAt)
    {
        Vector3 dir = lookAt - at;
        dir.y = 0f;
        GameObject go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(T.EnemyPrefabPath), at, Quaternion.LookRotation(dir));
        go.name = "NPCTest_Enemy";
        NPC enemy = go.GetComponent<NPC>();
        enemy.SetMaxHealth(100000f);
        EnemyNodeUtils.TacticsOf(enemy).CanFlee = false;
        Graph(enemy, false); // dựng xong mới chạy
        return enemy;
    }

    private static void Graph(NPC npc, bool on)
    {
        if (!npc.TryGetComponent(out BehaviorGraphAgent g)) return;
        g.enabled = on;
        if (on) g.Restart();
    }

    /// <summary>Chỗ khuất tầm nhìn của Enemy và của người ở other, đi bộ tới Enemy được, gần nhất.</summary>
    private static bool TryFindHidden(NPC enemy, Vector3 enemyAt, Vector3 other, out Vector3 spot)
    {
        spot = default;
        float best = float.MaxValue;
        var path = new NavMeshPath();
        for (float r = 4f; r <= 14f; r += 1f)
            for (int a = 0; a < 360; a += 20)
            {
                if (!NavMesh.SamplePosition(enemyAt + Quaternion.Euler(0f, a, 0f) * Vector3.forward * r, out NavMeshHit hit, 0.4f, NavMesh.AllAreas)) continue;
                Vector3 p = hit.position;
                if (Mathf.Abs(p.y - enemyAt.y) > 0.3f || !NavMesh.FindClosestEdge(p, out NavMeshHit edge, NavMesh.AllAreas) || edge.distance < 0.6f) continue;
                Vector3 eye = Vector3.up * 1.5f;
                if (NPCConditionUtils.ClearPath(p + eye, enemyAt + eye, enemy.transform) || NPCConditionUtils.ClearPath(p + eye, other + eye, enemy.transform)) continue;
                if (!NavMesh.CalculatePath(p, enemyAt, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete || NPCDoorUtils.CrossesLockedDoor(path)) continue;
                float length = 0f;
                for (int i = 1; i < path.corners.Length; i++) length += Vector3.Distance(path.corners[i - 1], path.corners[i]);
                if (length >= best) continue;
                best = length;
                spot = p;
            }
        return best < float.MaxValue;
    }
}
