using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VRSwat.Mission
{
    public enum MissionOutcome { Won, PlayerDied, OfficerDied, HostageDied }

    [DefaultExecutionOrder(-10000)]
    public sealed class MainMissionController : MonoBehaviour
    {
        const int EnemyCount = 5;
        const int HostageCount = 3;

        // Điểm spawn "gần nhau" = cách nhau (theo mặt phẳng ngang) dưới ngần này và cùng tầng.
        const int MaxPerCluster = 2;
        const float SameFloorHeight = 2.2f; // lệch cao hơn mức này là khác tầng (cùng ngưỡng với NPCBodies)

        [SerializeField] GameObject npcRoot;
        [SerializeField] GameOverMenu menu;
        [Tooltip("Hai điểm spawn cùng tầng cách nhau dưới ngần này (m) được tính là gần nhau. Mỗi cụm gần nhau chứa tối đa 2 điểm được chọn.")]
        [SerializeField, Min(0.5f)] float clusterRadius = 4f;
        SwatPlayerHealth player;
        NPC[] enemies;
        Hostage[] hostages;
        Teammate[] officers;
        readonly HashSet<NPC> resolvedEnemies = new();
        int securedHostages;
        int score;
        double startedAt;
        double seconds;
        bool running;
        MissionOutcome outcome;
        int terminalFrame = -1;

        // Setup NPCs can replace the whole NPC hierarchy in the editor.
        void Awake()
        {
            var roots = gameObject.scene.GetRootGameObjects();
            if (!npcRoot) npcRoot = Array.Find(roots, root => root.name == "NPCs");
            if (!menu) menu = roots.Select(root => root.GetComponentInChildren<GameOverMenu>(true)).FirstOrDefault(m => m);
            if (npcRoot) npcRoot.SetActive(false);
        }

        void Start()
        {
            player = SwatPlayerHealth.EnsureOnPlayer();
            if (!npcRoot || !player || !menu)
            {
                Debug.LogError("Mission preparation requires the NPCs root, player and results menu.", this);
                return;
            }

            enemies = npcRoot.GetComponentsInChildren<NPC>(true).Where(n => n.Team == Team.Suspect).ToArray();
            hostages = npcRoot.GetComponentsInChildren<Hostage>(true);
            officers = npcRoot.GetComponentsInChildren<Teammate>(true);
            if (enemies.Length != EnemyCount || hostages.Length != HostageCount || officers.Length == 0)
            {
                Debug.LogError($"Mission preparation requires 5 enemies, 3 hostages and at least one teammate. Found {enemies.Length}, {hostages.Length} and {officers.Length}.", this);
                return;
            }

            var used = new List<Vector3>(officers.Select(officer => officer.transform.position));
            var points = GetComponentsInChildren<MissionSpawnPoint>();
            var enemyPoints = Collect(points, SpawnGroup.Enemy, EnemyCount, used);
            var hostagePoints = Collect(points, SpawnGroup.Hostage, HostageCount, used);
            if (enemyPoints.Count <= EnemyCount || hostagePoints.Count <= HostageCount) return;

            // Enemy và hostage dùng chung danh sách điểm đã chọn, nên hostage cũng không bị dồn vào cụm đã đủ 2 người.
            var picked = new List<Vector3>();
            enemyPoints = PickSpread(enemyPoints, EnemyCount, picked, "Enemy");
            hostagePoints = PickSpread(hostagePoints, HostageCount, picked, "Hostage");

            for (int i = 0; i < enemies.Length; i++)
            {
                var spawn = enemyPoints[i];
                enemies[i].transform.SetPositionAndRotation(spawn.position, spawn.point.transform.rotation);
                enemies[i].SetSpawnRoute(spawn.point.PatrolRoute);
            }
            for (int i = 0; i < hostages.Length; i++)
            {
                var spawn = hostagePoints[i];
                hostages[i].transform.SetPositionAndRotation(spawn.position, spawn.point.transform.rotation);
                hostages[i].SetSpawnRoute(spawn.point.PatrolRoute);
            }

            NPC.AnyRestrained += EnemyRestrained;
            NPC.AnyDied += EnemyDied;
            Hostage.AnyRestrained += HostageRestrained;
            Hostage.AnyDied += HostageDied;
            Teammate.Died += OfficerDied;
            SwatPlayerHealth.Died += PlayerDied;
            startedAt = Time.timeAsDouble;
            running = true;
            npcRoot.SetActive(true);
        }

        List<(MissionSpawnPoint point, Vector3 position)> Collect(MissionSpawnPoint[] points, SpawnGroup group,
            int required, List<Vector3> used)
        {
            var valid = new List<(MissionSpawnPoint, Vector3)>();
            foreach (var point in points)
            {
                if (!point.enabled || point.Group != group) continue;
                if (!point.TryGetPosition(out var position) || used.Exists(p => (p - position).sqrMagnitude < 0.25f))
                {
                    Debug.LogWarning($"Skipping {group} spawn '{point.name}'. Check its floor, NavMesh and spacing.", point);
                    continue;
                }
                valid.Add((point, position));
                used.Add(position);
            }
            if (valid.Count <= required)
                Debug.LogError($"Mission preparation needs at least {required + 1} distinct {group} spawn points on the correct NavMesh floor. Found {valid.Count}.", this);
            for (int i = valid.Count - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                (valid[i], valid[j]) = (valid[j], valid[i]);
            }
            return valid;
        }

        /// <summary>
        /// Lấy <paramref name="count"/> điểm từ danh sách đã xáo, sao cho quanh mỗi điểm (cùng tầng, trong
        /// <see cref="clusterRadius"/>) có tối đa <see cref="MaxPerCluster"/> điểm được chọn, tính cả nó.
        /// Hết điểm thoả thì lấy tiếp điểm ít vi phạm nhất và ghi cảnh báo, để nhiệm vụ vẫn khởi động được.
        /// </summary>
        List<(MissionSpawnPoint point, Vector3 position)> PickSpread(
            List<(MissionSpawnPoint point, Vector3 position)> candidates, int count, List<Vector3> picked, string group)
        {
            var result = new List<(MissionSpawnPoint point, Vector3 position)>();
            var rest = new List<(MissionSpawnPoint point, Vector3 position)>(candidates);
            bool relaxed = false;

            while (result.Count < count && rest.Count > 0)
            {
                int index = rest.FindIndex(c => FitsCluster(c.position, picked));

                if (index < 0)
                {
                    // Không còn điểm nào thoả: lấy điểm có ít điểm đã chọn ở gần nhất.
                    relaxed = true;
                    int best = int.MaxValue;
                    for (int i = 0; i < rest.Count; i++)
                    {
                        int near = CountNear(rest[i].position, picked, -1);
                        if (near < best) { best = near; index = i; }
                    }
                }

                result.Add(rest[index]);
                picked.Add(rest[index].position);
                rest.RemoveAt(index);
            }

            if (relaxed)
                Debug.LogWarning($"Not enough {group} spawn points spread out to keep at most {MaxPerCluster} per cluster " +
                                 $"(radius {clusterRadius} m). Add spawn points on other rooms or floors.", this);
            return result;
        }

        /// <summary>Thêm điểm này có làm cụm nào vượt quá <see cref="MaxPerCluster"/> không?</summary>
        bool FitsCluster(Vector3 candidate, List<Vector3> picked)
        {
            if (CountNear(candidate, picked, -1) + 1 > MaxPerCluster) return false;

            for (int i = 0; i < picked.Count; i++)
            {
                if (IsNear(candidate, picked[i]) && CountNear(picked[i], picked, i) + 2 > MaxPerCluster)
                    return false; // điểm đã chọn này sẽ có thêm một người hàng xóm nữa
            }
            return true;
        }

        int CountNear(Vector3 position, List<Vector3> others, int skipIndex)
        {
            int n = 0;
            for (int i = 0; i < others.Count; i++)
                if (i != skipIndex && IsNear(position, others[i])) n++;
            return n;
        }

        bool IsNear(Vector3 a, Vector3 b)
        {
            if (Mathf.Abs(a.y - b.y) > SameFloorHeight) return false;
            float dx = a.x - b.x, dz = a.z - b.z;
            return dx * dx + dz * dz < clusterRadius * clusterRadius;
        }

        // Accept all events in the terminal frame, even from LateUpdate or the physics loop.
        bool Accepting => running && (terminalFrame < 0 || terminalFrame == Time.frameCount);

        void EnemyRestrained(NPC npc)
        {
            if (!Accepting || Array.IndexOf(enemies, npc) < 0) return;
            score += 150;
            resolvedEnemies.Add(npc);
            CheckWin();
        }

        void EnemyDied(NPC npc)
        {
            if (!Accepting || Array.IndexOf(enemies, npc) < 0) return;
            if (SwatPlayerHealth.Of(npc.LastDamage.Source) == player)
                score += npc.IsSurrendered || npc.IsRestrained ? -150 : 50;
            resolvedEnemies.Add(npc);
            CheckWin();
        }

        void HostageRestrained(Hostage hostage)
        {
            if (!Accepting || Array.IndexOf(hostages, hostage) < 0) return;
            score += 100;
            securedHostages++;
            CheckWin();
        }

        void CheckWin()
        {
            if (terminalFrame < 0 && resolvedEnemies.Count == EnemyCount && securedHostages == HostageCount)
                End(MissionOutcome.Won);
        }

        void HostageDied(Hostage hostage)
        {
            if (Array.IndexOf(hostages, hostage) >= 0) End(MissionOutcome.HostageDied);
        }

        void OfficerDied(Teammate officer)
        {
            if (Array.IndexOf(officers, officer) >= 0) End(MissionOutcome.OfficerDied);
        }

        void PlayerDied(SwatPlayerHealth who)
        {
            if (who == player) End(MissionOutcome.PlayerDied);
        }

        void End(MissionOutcome result)
        {
            if (!Accepting) return;
            if (terminalFrame < 0)
            {
                seconds = Time.timeAsDouble - startedAt;
                terminalFrame = Time.frameCount;
                outcome = result;
            }
            else if (outcome == MissionOutcome.Won || result == MissionOutcome.PlayerDied)
                outcome = result;
        }

        void Update()
        {
            if (!running || terminalFrame < 0 || Time.frameCount == terminalFrame) return;
            running = false;
            var board = MissionLeaderboard.Load();
            int rank = -1;
            if (outcome == MissionOutcome.Won)
            {
                score += Mathf.RoundToInt((float)(30000d / (300d + seconds)));
                rank = board.RecordWin(score, seconds);
            }
            menu.ShowResult(outcome, score, seconds, board, rank);
        }

        void OnDestroy()
        {
            NPC.AnyRestrained -= EnemyRestrained;
            NPC.AnyDied -= EnemyDied;
            Hostage.AnyRestrained -= HostageRestrained;
            Hostage.AnyDied -= HostageDied;
            Teammate.Died -= OfficerDied;
            SwatPlayerHealth.Died -= PlayerDied;
        }
    }
}
