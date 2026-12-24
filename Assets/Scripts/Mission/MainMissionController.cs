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

        // Quy tắc theo phòng (MissionSpawnPoint.Room).
        const int MaxEnemiesPerRoom = 2;
        const int MaxHostagesPerRoom = 1;

        // Giây: địch vừa đầu hàng chưa quá ngần này mà bị bắn chết thì chưa phạt (người chơi không kịp ngừng bắn).
        const float SurrenderGrace = 0.5f;

        [SerializeField] GameObject npcRoot;
        [SerializeField] GameOverMenu menu;

        [Header("Kết thúc nhiệm vụ")]
        [Tooltip("Nhạc nền của scene; để trống sẽ tự tìm SceneMusic trong scene.")]
        [SerializeField] VRSwat.Audio.SceneMusic music;
        [SerializeField] AudioClip winSound;
        [SerializeField] AudioClip loseSound;
        [Range(0f, 1f)]
        [SerializeField] float endSoundVolume = 1f;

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
            if (!music) music = roots.Select(root => root.GetComponentInChildren<VRSwat.Audio.SceneMusic>(true)).FirstOrDefault(m => m);
            if (npcRoot) npcRoot.SetActive(false);
        }

        void Start()
        {
            // Awake tắt NPCs để xếp chỗ trước khi chúng chạy. Chuẩn bị lỗi (vd. MissionSpawnPoint chưa đặt số phòng)
            // thì vẫn bật lại, NPC đứng ở chỗ đặt sẵn trong scene, không để cả đội / địch biến mất.
            try { Prepare(); }
            finally { if (npcRoot && !npcRoot.activeSelf) npcRoot.SetActive(true); }
        }

        void Prepare()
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
            var enemyPoints = Collect(points, SpawnGroup.Enemy, used);
            var hostagePoints = Collect(points, SpawnGroup.Hostage, used);
            if (!PickByRoom(enemyPoints, hostagePoints, out enemyPoints, out hostagePoints)) return;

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
            List<Vector3> used)
        {
            var valid = new List<(MissionSpawnPoint, Vector3)>();
            foreach (var point in points)
            {
                if (!point.enabled || point.Group != group) continue;
                if (!point.TryGetPosition(out var position))
                {
                    Debug.LogWarning($"Skipping {group} spawn '{point.name}' (room {point.Room}): {DescribeNavMeshMiss(point.transform.position)}", point);
                    continue;
                }
                int clash = used.FindIndex(p => (p - position).sqrMagnitude < 0.25f);
                if (clash >= 0)
                {
                    Debug.LogWarning($"Skipping {group} spawn '{point.name}' (room {point.Room}): " +
                                     $"{Vector3.Distance(used[clash], position):0.00}m from another spawn point or teammate at {used[clash]} (needs 0.5m).", point);
                    continue;
                }
                valid.Add((point, position));
                used.Add(position);
            }

            var perRoom = valid.GroupBy(v => v.Item1.Room).OrderBy(g => g.Key)
                .Select(g => $"R{g.Key}: {g.Count()} ({string.Join(", ", g.Select(v => v.Item1.name))})");
            int total = points.Count(p => p.enabled && p.Group == group);
            Debug.Log($"[Mission] {group} spawn points usable: {valid.Count}/{total}. {string.Join(" | ", perRoom)}", this);
            Shuffle(valid);
            return valid;
        }

        // Giải thích vì sao MissionSpawnPoint.TryGetPosition thất bại (bán kính 0.6m, lệch cao tối đa 0.35m).
        static string DescribeNavMeshMiss(Vector3 origin)
        {
            if (!UnityEngine.AI.NavMesh.SamplePosition(origin, out var hit, 5f, UnityEngine.AI.NavMesh.AllAreas))
                return $"no NavMesh within 5m of {origin}. Bake the NavMesh for this area.";
            float distance = Vector3.Distance(origin, hit.position);
            float height = hit.position.y - origin.y;
            if (distance > 0.6f)
                return $"nearest NavMesh is {distance:0.00}m away at {hit.position} (max 0.6m). Move the point onto the NavMesh or re-bake.";
            return $"nearest NavMesh is {Mathf.Abs(height):0.00}m {(height > 0 ? "above" : "below")} the point (max 0.35m). " +
                   "Place the point at floor height.";
        }

        static void Shuffle<T>(IList<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        /// <summary>
        /// Chọn điểm spawn theo phòng: mỗi phòng tối đa <see cref="MaxEnemiesPerRoom"/> enemy và
        /// <see cref="MaxHostagesPerRoom"/> con tin, và phòng nào có con tin thì phải có ít nhất một enemy.
        /// Chỉ dùng các phòng có con tin: mỗi phòng được chọn có đúng một con tin và một hoặc hai enemy,
        /// không phòng nào chỉ có enemy hoặc chỉ có con tin.
        /// </summary>
        bool PickByRoom(List<(MissionSpawnPoint point, Vector3 position)> enemyCandidates,
            List<(MissionSpawnPoint point, Vector3 position)> hostageCandidates,
            out List<(MissionSpawnPoint point, Vector3 position)> enemyPicks,
            out List<(MissionSpawnPoint point, Vector3 position)> hostagePicks)
        {
            enemyPicks = new List<(MissionSpawnPoint point, Vector3 position)>();
            hostagePicks = new List<(MissionSpawnPoint point, Vector3 position)>();

            // Danh sách ứng viên đã được xáo trong Collect, nên thứ tự trong từng phòng cũng ngẫu nhiên.
            var enemiesByRoom = enemyCandidates.GroupBy(c => c.point.Room).ToDictionary(g => g.Key, g => g.ToList());
            var hostagesByRoom = hostageCandidates.GroupBy(c => c.point.Room).ToDictionary(g => g.Key, g => g.ToList());

            // Phòng có thể dùng: có điểm con tin và có điểm enemy. Chỉ spawn vào các phòng này,
            // nên không phòng nào chỉ có enemy hoặc chỉ có con tin.
            var candidateRooms = hostagesByRoom.Keys.Where(enemiesByRoom.ContainsKey).ToList();
            Debug.Log("[Mission] Rooms with both a usable hostage and enemy spawn: " +
                      (candidateRooms.Count == 0 ? "none" : string.Join(", ", candidateRooms.OrderBy(r => r)
                          .Select(r => $"R{r} (enemy capacity {Mathf.Min(MaxEnemiesPerRoom, enemiesByRoom[r].Count)})"))), this);
            Shuffle(candidateRooms);
            int Capacity(int room) => Mathf.Min(MaxEnemiesPerRoom, enemiesByRoom[room].Count);

            // Mỗi phòng tối đa MaxHostagesPerRoom (= 1) con tin, nên cần đúng HostageCount phòng,
            // và tổng chỗ enemy của các phòng đó phải đủ EnemyCount.
            var rooms = FindRooms(candidateRooms, HostageCount, EnemyCount, Capacity);
            if (rooms == null)
            {
                Debug.LogError($"Mission preparation needs {HostageCount} rooms that each have a hostage and an enemy spawn point, " +
                               $"with room for {EnemyCount} enemies in total at {MaxEnemiesPerRoom} per room " +
                               $"(found {candidateRooms.Count} rooms with both). Check each MissionSpawnPoint's room number.", this);
                return false;
            }

            var enemiesInRoom = new Dictionary<int, int>();
            foreach (int room in rooms)
            {
                hostagePicks.Add(hostagesByRoom[room][0]);
                var roomEnemies = enemiesByRoom[room];
                enemyPicks.Add(roomEnemies[0]);
                roomEnemies.RemoveAt(0);
                enemiesInRoom[room] = 1;
            }

            // Enemy còn lại: xáo các điểm chưa dùng trong các phòng đã chọn, lấy điểm nào phòng còn chỗ.
            var rest = rooms.SelectMany(room => enemiesByRoom[room]).ToList();
            Shuffle(rest);
            foreach (var candidate in rest)
            {
                if (enemyPicks.Count == EnemyCount) break;
                int room = candidate.point.Room;
                if (enemiesInRoom.GetValueOrDefault(room) >= MaxEnemiesPerRoom) continue;
                enemyPicks.Add(candidate);
                enemiesInRoom[room] = enemiesInRoom.GetValueOrDefault(room) + 1;
            }

            // Con tin và enemy đi cùng được đặt vào đầu danh sách; xáo để không phải enemy đầu luôn đứng cạnh con tin.
            Shuffle(enemyPicks);
            return true;
        }

        /// <summary>
        /// Tìm <paramref name="count"/> phòng (theo thứ tự đã xáo) có tổng sức chứa enemy ít nhất <paramref name="needed"/>.
        /// Trả về null nếu không có tổ hợp nào thoả.
        /// </summary>
        static List<int> FindRooms(List<int> rooms, int count, int needed, Func<int, int> capacity)
        {
            var picked = new List<int>();
            bool Search(int start, int remaining)
            {
                if (picked.Count == count) return remaining <= 0;
                for (int i = start; i <= rooms.Count - (count - picked.Count); i++)
                {
                    picked.Add(rooms[i]);
                    if (Search(i + 1, remaining - capacity(rooms[i]))) return true;
                    picked.RemoveAt(picked.Count - 1);
                }
                return false;
            }
            return Search(0, needed) ? picked : null;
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
                score += IsProtected(npc) ? -150 : 50;
            resolvedEnemies.Add(npc);
            CheckWin();
        }

        // Giết người này thì bị phạt: đã còng, hoặc đã đầu hàng quá SurrenderGrace giây.
        static bool IsProtected(NPC npc) =>
            npc.IsRestrained || (npc.IsSurrendered && Time.time - npc.SurrenderedAt > SurrenderGrace);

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
            PlayEndSound();
            menu.ShowResult(outcome, score, seconds, board, rank);
        }

        // Tắt nhạc nền, phát nhạc thắng/thua 1 lần.
        void PlayEndSound()
        {
            if (!music) music = gameObject.AddComponent<VRSwat.Audio.SceneMusic>();
            music.PlayOnce(outcome == MissionOutcome.Won ? winSound : loseSound, endSoundVolume);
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
