using UnityEngine;
using UnityEngine.AI;

/// <summary>Một chỗ nấp: vật che (collider có tag Cover) và điểm đứng phía sau nó, khuất khỏi Target.</summary>
public struct CoverSpot
{
    public Collider Cover;
    public Vector3 Point;
}

/// <summary>
/// Chỗ nấp của nghi phạm (gắn cùng NPC): giữ chỗ nấp đang dùng, biết nó còn che được không, hẹn giờ nhô lên bắn, và tìm
/// chỗ nấp mới. Các node nấp / bắn của Enemy đọc qua đây; NPC và đồng đội không biết tới component này.
/// - Enter: ngồi xuống sau vật che, chờ CrouchSettleTime rồi mới được nhô lên bắn (ReadyTime).
/// - Vật che hết tác dụng (bị đẩy đi, Target vòng ra sau...) thì tự đứng dậy. Ai gọi NPC.StandUp thì coi như rời chỗ nấp.
/// - Thông số (số phát, thời gian nấp...) đọc thẳng từ NPC.Stats (NPCStats, mục Cover combat); không gán Stats thì dùng
///   giá trị mặc định của NPCStats.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NPC))]
public class EnemyCover : MonoBehaviour
{
    private const float InCoverDistance = 1f;
    private const float CoverProtectAngle = 110f;

    private static NPCStats s_DefaultStats;

    private NPC _npc;
    private CoverSpot _spot;

    /// <summary>EnemyCover của npc; prefab chưa gắn thì thêm lúc chạy. null nếu npc null.</summary>
    public static EnemyCover Of(NPC npc)
    {
        if (npc == null) return null;
        return npc.TryGetComponent(out EnemyCover c) ? c : npc.gameObject.AddComponent<EnemyCover>();
    }

    private NPCStats Stats
    {
        get
        {
            if (_npc.Stats != null) return _npc.Stats;
            if (s_DefaultStats == null) s_DefaultStats = ScriptableObject.CreateInstance<NPCStats>();
            return s_DefaultStats;
        }
    }

    /// <summary>Đã nhận một chỗ nấp và chưa rời (kể cả khi nó vừa hết che được).</summary>
    public bool HasSpot { get; private set; }

    /// <summary>Đang đứng ở chỗ nấp và vật che vẫn chắn giữa NPC và Target.</summary>
    public bool IsInCover =>
        HasSpot && _spot.Cover != null && _spot.Cover.enabled && _spot.Cover.gameObject.activeInHierarchy
        && Flat(transform.position - _spot.Point).magnitude <= InCoverDistance
        && Protects(_spot.Cover, transform.position, _npc.ThreatPosition, CoverProtectAngle);

    /// <summary>Thời điểm sớm nhất được đứng dậy bắn khi đang núp.</summary>
    public float ReadyTime { get; set; }

    /// <summary>Thời gian từ lúc đứng dậy tới phát bắn đầu tiên (chờ anim đứng lên).</summary>
    public float StandUpTime => Stats.StandUpTime;

    private void Awake() => _npc = GetComponent<NPC>();
    private void OnEnable() => _npc.StoodUp += Forget;
    private void OnDisable() => _npc.StoodUp -= Forget;

    private void Update()
    {
        if (!HasSpot) return;
        if (_npc.IsDead || _npc.IsSurrendered) Forget(); // NPC tự lo tư thế
        else if (!IsInCover) _npc.StandUp();
    }

    /// <summary>Vừa tới chỗ nấp: ngồi xuống (anim Crouch chạy 1 lần), chờ CrouchSettleTime rồi mới được đứng dậy bắn.</summary>
    public void Enter(CoverSpot spot)
    {
        _spot = spot;
        HasSpot = true;
        ReadyTime = Time.time + Stats.CrouchSettleTime;
        _npc.CrouchInPlace();
    }

    private void Forget()
    {
        _spot = default;
        HasSpot = false;
    }

    /// <summary>Số phát cho một lần đứng dậy bắn từ chỗ nấp. Morale thấp: bắn ít hơn.</summary>
    public int RollShots()
    {
        Vector2Int range = Stats.CoverShots;
        int shots = Random.Range(Mathf.Max(1, range.x), Mathf.Max(range.x, range.y) + 1);
        return NPCMorale.StateOf(_npc) switch
        {
            MoraleState.Defensive => Mathf.Max(1, shots - 1),
            MoraleState.Panicked => Random.Range(1, 3),
            _ => shots,
        };
    }

    /// <summary>Thời gian ngồi nấp trước lần đứng dậy kế tiếp. Morale thấp: nấp lâu hơn.</summary>
    public float RollHideTime()
    {
        Vector2 range = Stats.CoverHideTime;
        float time = Random.Range(range.x, Mathf.Max(range.x, range.y));
        return NPCMorale.StateOf(_npc) switch
        {
            MoraleState.Defensive => time * 1.5f,
            MoraleState.Panicked => time * 2.2f,
            _ => time,
        };
    }

    // ---------- Tìm chỗ nấp ----------

    private const float CoverGap = 0.6f;
    private const float NavMeshSnap = 2f;
    private const float MinProgress = 1f;
    private const float MinTargetDistance = 2f;
    private static readonly Collider[] s_Hits = new Collider[32];

    /// <summary>Tìm chỗ nấp theo CoverTag / SearchRadius của NPC.</summary>
    public static bool TryFind(NPC npc, out CoverSpot spot) =>
        TryFind(npc, npc != null ? npc.CoverTag : null, npc != null ? npc.SearchRadius : 0f, out spot);

    /// <summary>
    /// Chỗ nấp gần NPC nhất, hướng về vị trí Target đang biết. Một vật che hợp lệ khi:
    /// - có tag CoverTag, nằm trong SearchRadius và NPC NHÌN THẤY nó (không bị vật khác chắn);
    /// - điểm sau vật che (phía ngược với Target) nằm trên NavMesh;
    /// - điểm đó giúp tiến lên: đứng đó bắn tới Target được (trong AttackRange), hoặc gần Target hơn vị trí hiện tại.
    ///   Nhờ vậy NPC không lùi về chỗ nấp cũ khi Target đã ra khỏi tầm bắn.
    /// </summary>
    public static bool TryFind(NPC npc, string coverTag, float radius, out CoverSpot best)
    {
        best = default;
        if (npc == null || string.IsNullOrEmpty(coverTag)) return false;

        GameObject self = npc.gameObject;
        Vector3 pos = self.transform.position;
        Vector3 threat = npc.ThreatPosition;
        float selfToThreat = Flat(threat - pos).magnitude;
        float bestSqr = float.MaxValue;

        int count = Physics.OverlapSphereNonAlloc(pos, radius, s_Hits, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
        for (int i = 0; i < count; i++)
        {
            Collider cover = s_Hits[i];
            // So sánh chuỗi thay vì CompareTag: CompareTag báo lỗi mỗi frame nếu tag chưa khai báo trong Tag Manager.
            if (cover.tag != coverTag || cover.transform.IsChildOf(self.transform)) continue;
            if (!TryGetCoverPoint(cover, threat, self.transform.forward, out Vector3 point)) continue;

            float pointToThreat = Flat(threat - point).magnitude;
            if (pointToThreat < MinTargetDistance) continue;
            bool canShootFromThere = pointToThreat <= npc.AttackRange;
            bool movesCloser = pointToThreat <= selfToThreat - MinProgress;
            if (!canShootFromThere && !movesCloser) continue;

            if (!CanSeeCover(self, cover)) continue;

            float sqr = (point - pos).sqrMagnitude;
            if (sqr < bestSqr)
            {
                bestSqr = sqr;
                best = new CoverSpot { Cover = cover, Point = point };
            }
        }
        return best.Cover != null;
    }

    /// <summary>
    /// Chỗ nấp GẦN NHẤT (dùng khi hết đạn / hết bom): chỉ cần có tag CoverTag, điểm sau vật che nằm trên NavMesh
    /// và không quá sát Target. Không đòi nhìn thấy vật che hay tiến lên được như TryFind.
    /// Trong radius không có thì tìm rộng dần (x2, x4).
    /// </summary>
    public static bool TryFindNearest(NPC npc, string coverTag, float radius, out CoverSpot best)
    {
        best = default;
        if (npc == null || string.IsNullOrEmpty(coverTag)) return false;

        GameObject self = npc.gameObject;
        Vector3 pos = self.transform.position;
        Vector3 threat = npc.ThreatPosition;
        radius = Mathf.Max(1f, radius);

        for (int pass = 0; pass < 3 && best.Cover == null; pass++, radius *= 2f)
        {
            float bestSqr = float.MaxValue;
            int count = Physics.OverlapSphereNonAlloc(pos, radius, s_Hits, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
            for (int i = 0; i < count; i++)
            {
                Collider cover = s_Hits[i];
                if (cover.tag != coverTag || cover.transform.IsChildOf(self.transform)) continue;
                if (!TryGetCoverPoint(cover, threat, self.transform.forward, out Vector3 point)) continue;
                if (Flat(threat - point).magnitude < MinTargetDistance) continue;

                float sqr = (point - pos).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = new CoverSpot { Cover = cover, Point = point };
                }
            }
        }
        return best.Cover != null;
    }

    /// <summary>Vật che còn che được: NPC và threat ở hai phía đối diện của vật che.</summary>
    public static bool Protects(Collider cover, Vector3 npcPos, Vector3 threat, float minAngle)
    {
        if (cover == null) return false;
        Vector3 center = cover.bounds.center;
        return Vector3.Angle(Flat(threat - center), Flat(npcPos - center)) >= minAngle;
    }

    /// <summary>Điểm phía sau vật che, ngược hướng với threat, đã bám xuống NavMesh.</summary>
    private static bool TryGetCoverPoint(Collider cover, Vector3 threat, Vector3 fallbackForward, out Vector3 point)
    {
        Bounds b = cover.bounds;
        Vector3 away = Flat(b.center - threat).normalized;
        if (away == Vector3.zero) away = -Flat(fallbackForward).normalized;
        Vector3 candidate = b.center + away * (Mathf.Max(b.extents.x, b.extents.z) + CoverGap);
        candidate.y = b.min.y;

        bool ok = NavMesh.SamplePosition(candidate, out NavMeshHit hit, NavMeshSnap, NavMesh.AllAreas);
        point = ok ? hit.position : default;
        return ok;
    }

    private static bool CanSeeCover(GameObject self, Collider cover)
    {
        Vector3 eye = NPCConditionUtils.EyeOf(self);
        if (!Physics.Linecast(eye, cover.bounds.center, out RaycastHit hit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return true;
        return hit.collider == cover || hit.transform.IsChildOf(cover.transform) || hit.transform.IsChildOf(self.transform);
    }

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
}
