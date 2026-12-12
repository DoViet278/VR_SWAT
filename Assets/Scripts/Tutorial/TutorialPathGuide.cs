using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;

namespace VRSwat.Tutorial
{
    // Vẽ đường mũi tên (LineRenderer) từ chân người chơi tới đích của phòng hiện tại, đi theo NavMesh.
    // - Mới vào phòng: chỉ hiện nếu phòng khai báo GuideStartArea hoặc GuideDoorOnEnter.
    // - Phòng xong nhiệm vụ: chỉ tới exitDoor.
    // - Bước qua exitDoor: tắt hẳn cho phòng đó, quay lại cũng không hiện nữa.
    [RequireComponent(typeof(LineRenderer))]
    public class TutorialPathGuide : MonoBehaviour
    {
        [Tooltip("Độ cao đường so với NavMesh")]
        [SerializeField] float heightOffset = 0.05f;
        [Tooltip("Đường bắt đầu cách chân người chơi một đoạn")]
        [SerializeField] float startGap = 0.5f;
        [Tooltip("Phòng 5, 6: tới gần cửa cỡ này thì tắt mũi tên đầu phòng")]
        [SerializeField] float nearDoorDistance = 1.5f;
        [Tooltip("Đi qua mặt cửa quá đoạn này thì tính là đã qua cửa")]
        [SerializeField] float passDepth = 0.35f;
        [SerializeField] float refreshInterval = 0.1f;

        [Header("Độ cong")]
        [Tooltip("Bán kính bo khúc cua. Càng lớn càng cong, quá lớn có thể lấn vào góc tường")]
        [SerializeField, Min(0f)] float cornerRadius = 1.5f;
        [Tooltip("Đường bắt đầu lượn vào cửa từ cách cửa đoạn này")]
        [SerializeField, Min(0.1f)] float doorApproach = 1.8f;
        [Tooltip("Số đoạn nhỏ trên mỗi khúc cua")]
        [SerializeField, Range(2, 30)] int curveSegments = 12;

        // Vị trí khung cửa, chụp lúc vào phòng (cửa còn đóng)
        struct Doorway
        {
            public Vector3 center, normal, right;   // normal chỉ về phía trong phòng
            public float halfWidth;
        }

        LineRenderer line;
        NavMeshPath path;
        XROrigin origin;
        TutorialRoomBase room;
        Doorway doorway;
        bool hasDoor, startDone;
        float nextRefresh;
        readonly HashSet<TutorialRoomBase> passed = new HashSet<TutorialRoomBase>();
        readonly List<Vector3> points = new List<Vector3>();
        readonly List<Vector3> curve = new List<Vector3>();

        void Awake()
        {
            line = GetComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.enabled = false;
            path = new NavMeshPath();
        }

        void LateUpdate()
        {
            var manager = TutorialManager.Instance;
            if (!manager || !manager.CurrentRoom) { Hide(); return; }

            Vector3 head = manager.PlayerHead.position;
            if (manager.CurrentRoom != room) SetRoom(manager.CurrentRoom, head);

            if (passed.Contains(room)) { Hide(); return; }
            if (hasDoor && HasPassedDoor(head)) { passed.Add(room); Hide(); return; }

            if (!TryGetTarget(head, out Vector3 target)) { Hide(); return; }

            if (line.enabled && Time.time < nextRefresh) return;
            nextRefresh = Time.time + refreshInterval;
            Draw(head, target);
        }

        void SetRoom(TutorialRoomBase next, Vector3 head)
        {
            room = next;
            startDone = false;
            nextRefresh = 0f;
            hasDoor = room.exitDoor;
            if (hasDoor) doorway = Measure(room.exitDoor, head);
        }

        // Đích cần chỉ tới lúc này, false = không hiện
        bool TryGetTarget(Vector3 head, out Vector3 target)
        {
            target = default;
            if (!room.IsComplete)
            {
                if (startDone) return false;

                TutorialArea area = room.GuideStartArea;
                if (area)
                {
                    if (area.Contains(head)) { startDone = true; return false; }
                    target = area.transform.position;
                    return true;
                }

                if (!room.GuideDoorOnEnter || !hasDoor) return false;
                if (room.GuideHideNearDoor && Flat(head - doorway.center).magnitude <= nearDoorDistance)
                {
                    startDone = true;
                    return false;
                }
            }

            if (!hasDoor) return false;
            target = doorway.center;
            return true;
        }

        bool HasPassedDoor(Vector3 head)
        {
            Vector3 offset = head - doorway.center;
            float depth = Vector3.Dot(offset, doorway.normal);
            float side = Mathf.Abs(Vector3.Dot(offset, doorway.right));
            return depth < -passDepth && depth > -2f && side <= doorway.halfWidth + 0.3f;
        }

        static Doorway Measure(DoorController door, Vector3 head)
        {
            Transform t = door.transform;
            var d = new Doorway
            {
                center = t.position,
                normal = Flat(t.forward).normalized,
                right = Flat(t.right).normalized,
                halfWidth = 0.6f
            };

            var renderers = door.GetComponentsInChildren<MeshRenderer>();
            if (renderers.Length > 0)
            {
                Bounds b = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
                d.center = b.center;
                d.halfWidth = Mathf.Abs(d.right.x) * b.extents.x + Mathf.Abs(d.right.z) * b.extents.z;
            }

            if (Vector3.Dot(head - d.center, d.normal) < 0f) d.normal = -d.normal;
            return d;
        }

        void Draw(Vector3 head, Vector3 target)
        {
            if (!origin) origin = TutorialManager.Instance.PlayerHead.GetComponentInParent<XROrigin>();
            float floor = origin ? origin.transform.position.y : head.y - 1.6f;

            Vector3 from = new Vector3(head.x, floor, head.z);
            Vector3 to = new Vector3(target.x, floor, target.z);

            // Đích là cửa: dẫn đường tới điểm trước cửa (cửa khóa khoét NavMesh), rồi nối thẳng vào cửa.
            // Người chơi đã ở gần thì rút ngắn điểm này, tránh đường vòng ngược lại.
            bool toDoor = hasDoor && target == doorway.center;
            Vector3 navGoal = to;
            if (toDoor)
            {
                float depth = Vector3.Dot(from - to, doorway.normal);
                navGoal += doorway.normal * Mathf.Clamp(depth * 0.6f, 0.2f, doorApproach);
            }

            points.Clear();
            if (NavMesh.SamplePosition(from, out NavMeshHit a, 1.5f, NavMesh.AllAreas) &&
                NavMesh.SamplePosition(navGoal, out NavMeshHit b, 2f, NavMesh.AllAreas) &&
                NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, path))
                points.AddRange(path.corners);

            if (points.Count < 2)   // ngoài NavMesh: nối thẳng
            {
                points.Clear();
                points.Add(from);
                points.Add(navGoal);
            }
            points.Add(new Vector3(to.x, points[points.Count - 1].y, to.z));

            RoundCorners();
            if (!TrimStart(startGap)) { Hide(); return; }

            line.positionCount = points.Count;
            for (int i = 0; i < points.Count; i++)
                line.SetPosition(i, points[i] + Vector3.up * heightOffset);
            line.enabled = true;
        }

        // Thay mỗi góc gãy bằng một đường cong Bezier
        void RoundCorners()
        {
            if (points.Count < 3 || cornerRadius <= 0f) return;

            curve.Clear();
            curve.Add(points[0]);
            int last = points.Count - 1;
            for (int i = 1; i < last; i++)
            {
                Vector3 prev = points[i - 1], corner = points[i], next = points[i + 1];
                // Đoạn nằm giữa hai góc thì mỗi góc dùng một nửa; đoạn đầu/cuối dùng được cả đoạn
                float before = Vector3.Distance(prev, corner) * (i == 1 ? 1f : 0.5f);
                float after = Vector3.Distance(corner, next) * (i == last - 1 ? 1f : 0.5f);
                float radius = Mathf.Min(cornerRadius, before, after);

                Vector3 start = Vector3.MoveTowards(corner, prev, radius);
                Vector3 end = Vector3.MoveTowards(corner, next, radius);
                for (int s = 0; s <= curveSegments; s++)
                {
                    float t = s / (float)curveSegments;
                    AddToCurve(Vector3.Lerp(Vector3.Lerp(start, corner, t), Vector3.Lerp(corner, end, t), t));
                }
            }
            AddToCurve(points[last]);

            points.Clear();
            points.AddRange(curve);
        }

        void AddToCurve(Vector3 p)
        {
            if ((p - curve[curve.Count - 1]).sqrMagnitude > 0.0001f) curve.Add(p);
        }

        // Cắt bớt đoạn đầu đường; false nếu đường ngắn hơn đoạn cần cắt
        bool TrimStart(float length)
        {
            while (points.Count >= 2)
            {
                float segment = Vector3.Distance(points[0], points[1]);
                if (segment > length)
                {
                    points[0] = Vector3.MoveTowards(points[0], points[1], length);
                    return true;
                }
                length -= segment;
                points.RemoveAt(0);
            }
            return false;
        }

        void Hide()
        {
            if (line.enabled) line.enabled = false;
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
    }
}
