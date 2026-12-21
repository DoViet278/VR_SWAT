using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Đồng đội tránh đường cho người chơi khi đang rảnh (không lệnh / lệnh đã xong) hoặc đang làm lệnh Follow Me, Move
/// Forward, Cover Me; đang làm lệnh khác của người chơi thì KHÔNG tránh cho tới khi làm xong lệnh. Người chơi đi tới mà đồng đội nằm trên đường đi (trong
/// "ống" rộng CorridorHalfWidth phía trước, trong LookAhead m), hoặc người chơi đứng sát hơn CloseDistance, thì đồng đội
/// bước sang chỗ trống bên cạnh đường đi (NPCLocomotion.SetYieldPoint; agent vẫn giữ đích / lệnh cũ). Người chơi đi qua
/// (cả chỗ đang đứng lẫn chỗ sắp đi tiếp không còn vướng trong HoldTime giây) thì đồng đội làm tiếp đúng lệnh đang làm:
/// đang đi thì đi tiếp theo agent, đang đứng giữ chỗ thì về chỗ cũ. Chỉ khi người chơi ra lệnh khác (OrderId đổi) mới
/// bỏ lệnh cũ, làm lệnh mới.
/// - Chỗ tránh: ưu tiên bước ngang về phía đồng đội đang đứng lệch sẵn; không được thì bên kia; hẹp quá (hành lang) thì
///   tìm quanh mình (2 vòng, 12 hướng) chỗ nào ra khỏi đường đi của người chơi. Chỗ phải trên NavMesh, đi thẳng tới được,
///   không có ai đứng, đường tới không lướt qua người chơi.
/// - Đang ở state không đi được (ném flash, phá khóa, bắn...) thì NPCLocomotion tự đứng yên tới khi xong.
/// Teammate.Awake tự gắn component này.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NPCLocomotion))]
public class TeammateMakeWay : MonoBehaviour
{
    [Tooltip("Bật / tắt tránh đường cho người chơi.")]
    [SerializeField] private bool _enabled = true;
    [Tooltip("Người chơi đang đi nhanh hơn ngần này (m/s) thì xét theo hướng đi.")]
    [SerializeField] private float _minPlayerSpeed = 0.3f;
    [Tooltip("Xét đường đi của người chơi xa tới ngần này phía trước (m).")]
    [SerializeField] private float _lookAhead = 4f;
    [Tooltip("Nửa bề rộng đường đi của người chơi (m, tính từ tâm người chơi tới tâm đồng đội).")]
    [SerializeField] private float _corridorHalfWidth = 0.75f;
    [Tooltip("Người chơi đứng (hoặc đi chậm) sát hơn ngần này (m) thì cũng tránh ra.")]
    [SerializeField] private float _closeDistance = 0.8f;
    [Tooltip("Chỗ tránh cách đường đi của người chơi ít nhất ngần này (m).")]
    [SerializeField] private float _clearance = 1.0f;
    [Tooltip("Người chơi hết vướng liền ngần này (s) thì quay lại việc đang làm.")]
    [SerializeField] private float _holdTime = 0.8f;
    [Tooltip("Đang tránh tối đa ngần này (s) rồi thôi (người chơi đứng ì mãi).")]
    [SerializeField] private float _maxYieldTime = 8f;
    [Tooltip("Log mỗi lần tránh / quay về.")]
    [SerializeField] private bool _log;

    private NPCLocomotion _loco;
    private Teammate _teammate;
    private float _clearSince;
    private float _yieldStart;
    private float _nextTry;
    private Vector3 _dir; // hướng đường đi của người chơi lúc chọn chỗ tránh
    private Vector3 _origin; // chỗ đứng trước khi tránh
    private int _orderId;
    private bool _returning;
    private bool _pendingReturn;
    private NavMeshAgent _agent;

    /// <summary>Đang tránh đường cho người chơi.</summary>
    public bool IsYielding => _loco != null && _loco.IsYielding;

    /// <summary>Đang đi về chỗ đứng cũ sau khi tránh.</summary>
    public bool IsReturning => IsYielding && _returning;

    /// <summary>Số lần đã tránh (để test).</summary>
    public int YieldCount { get; private set; }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            if (!value) Release();
        }
    }

    /// <summary>
    /// Được tránh đường lúc này: đội không làm lệnh nào (chưa ra lệnh / đã xong lệnh), hoặc lệnh đang chạy là
    /// Follow Me (FallIn), Move Forward, Cover Me. Lệnh khác (mở cửa, clear, còng, Move To...) thì làm xong mới tránh.
    /// </summary>
    public static bool CommandAllowsYield(SquadController squad)
    {
        if (squad == null || !squad.IsBusy) return true;
        return squad.CurrentCommand is SquadCommand.FallIn or SquadCommand.MoveForward or SquadCommand.CoverMe;
    }

    public bool CanYieldNow => CommandAllowsYield(SquadController.Instance);

    /// <summary>
    /// Vào màn với Follow Player On Start tắt và người chơi chưa ra lệnh nào (còn nguyên lệnh HoldAim đầu tiên): đứng
    /// yên tại chỗ chờ lệnh, không bước tránh khi người chơi đi lại gần (trước đây bị đẩy dạt vào tường).
    /// </summary>
    private bool HoldingStartPost =>
        _teammate != null && _teammate.OrderId <= 1 && _teammate.Order == TeammateOrder.HoldAim;

    private void Awake()
    {
        _loco = GetComponent<NPCLocomotion>();
        _teammate = GetComponent<Teammate>();
        _agent = GetComponent<NavMeshAgent>();
    }

    private void OnDisable()
    {
        Release();
        _returning = false;
    }

    private void Update()
    {
        if (!_enabled || _loco == null || !_loco.enabled || (_teammate != null && _teammate.IsDead) || !TryGetPlayer(out NPCBodies.Body player))
        {
            Release();
            return;
        }
        // Đang làm lệnh của người chơi (trừ Follow Me / Move Forward / Cover Me): không tránh cho tới khi xong lệnh.
        if (!CanYieldNow || HoldingStartPost)
        {
            Release();
            _returning = false;
            _pendingReturn = false;
            return;
        }

        Vector3 me = transform.position;
        // Người chơi đứng yên mà chính mình đang đi theo lệnh tới gần: không né (NPCLocomotion tự chờ / đi vòng), chỉ né khi
        // người chơi đang đi tới, hoặc người chơi đứng sát lúc mình đang đứng yên.
        bool inWay = InPlayerWay(me, player, out Vector3 dir) && (PlayerMoving(player) || !HasPath || _loco.IsYielding);

        // Nhận lệnh mới trong lúc tránh: bỏ chỗ cũ, làm lệnh mới (vẫn tránh tiếp nếu người chơi còn vướng).
        if (_loco.IsYielding && _teammate != null && _teammate.OrderId != _orderId)
        {
            Release();
            _returning = false;
        }

        if (_loco.IsYielding && _returning)
        {
            // Đang quay về chỗ cũ: tới nơi / có đường mới (lệnh mới) thì thôi; người chơi lại tới thì tránh tiếp.
            if (_loco.YieldArrived || HasPath)
            {
                Release();
                _returning = false;
            }
            else if (inWay && Time.time >= _nextTry)
            {
                _nextTry = Time.time + 0.3f;
                if (TryFindSpot(me, player, dir, out Vector3 p)) Yield(p, dir, false);
                _returning = false;
            }
            return;
        }

        if (_loco.IsYielding)
        {
            // Người chơi đổi hướng, chỗ đang tránh lại nằm trên đường đi: chọn chỗ khác.
            Vector3 spot = _loco.YieldPoint.Value;
            if (Time.time >= _nextTry && InPlayerWay(spot, player, out Vector3 d2) && Vector3.Angle(d2, _dir) > 30f)
            {
                _nextTry = Time.time + 0.4f;
                if (TryFindSpot(me, player, d2, out Vector3 again)) Yield(again, d2, false);
            }
            // Người chơi chỉ "đã qua" khi cả chỗ mình đứng lẫn chỗ sắp đi về (chỗ cũ / điểm kế tiếp của đường đi theo
            // lệnh) đều không còn nằm trên đường người chơi.
            if (inWay || InPlayerWay(ResumePoint, player, out _)) _clearSince = Time.time;
            bool passed = Time.time - _clearSince >= _holdTime;
            if (passed || Time.time - _yieldStart > _maxYieldTime) EndYield(player);
            return;
        }

        // Tránh xong mà chưa về được chỗ cũ (người chơi đứng lì ở đó): về khi chỗ đó trống.
        if (_pendingReturn)
        {
            if (HasPath || (_teammate != null && _teammate.OrderId != _orderId)) _pendingReturn = false;
            else if (!inWay && Time.time >= _nextTry)
            {
                _nextTry = Time.time + 0.3f;
                TryReturn(player);
            }
        }

        if (!inWay || Time.time < _nextTry) return;
        _nextTry = Time.time + 0.3f;
        if (TryFindSpot(me, player, dir, out Vector3 point)) Yield(point, dir, true);
    }

    /// <summary>Chỗ sẽ đi tiếp sau khi tránh: đang đi theo lệnh thì góc đường kế tiếp, đứng giữ chỗ thì chỗ cũ.</summary>
    private Vector3 ResumePoint => HasPath && !_agent.pathPending ? _agent.steeringTarget : _origin;

    /// <summary>
    /// Người chơi đã qua: đang có đường đi (lệnh đang chạy) thì đi tiếp theo agent; đứng giữ chỗ (HoldAim, chờ lệnh...)
    /// thì đi về chỗ đứng cũ (chỗ đó đang vướng người chơi / có người đứng thì chờ, trống thì về).
    /// </summary>
    private void EndYield(NPCBodies.Body player)
    {
        Release();
        _pendingReturn = !HasPath;
        if (_pendingReturn) TryReturn(player);
    }

    private void TryReturn(NPCBodies.Body player)
    {
        Vector3 me = transform.position;
        Vector3 d = _origin - me;
        if (new Vector2(d.x, d.z).magnitude < 0.15f) { _pendingReturn = false; return; }
        if (InPlayerWay(_origin, player, out _) || !NPCBodies.IsSpotFree(_loco, _origin)) return;
        if (NavMesh.Raycast(me, _origin, out _, NavMesh.AllAreas)) { _pendingReturn = false; return; }
        _pendingReturn = false;
        _loco.SetYieldPoint(_origin);
        _returning = true;
        if (_log) Debug.Log($"[MakeWay] {name} người chơi đã qua: về chỗ cũ {_origin}.", this);
    }

    private bool PlayerMoving(NPCBodies.Body player) => Flat(player.Velocity).magnitude >= _minPlayerSpeed;

    /// <summary>Còn đường phải đi (agent có đường và chưa tới nơi). Tới nơi rồi mà chưa ResetPath (Follow đứng ở chỗ đội hình) = đứng yên.</summary>
    private bool HasPath => _agent != null && _agent.enabled && _agent.isOnNavMesh
                            && (_agent.pathPending || (_agent.hasPath && _agent.remainingDistance > _agent.stoppingDistance + 0.15f));

    private void Yield(Vector3 point, Vector3 dir, bool fresh)
    {
        // Chưa về tới chỗ cũ (đang về / chờ về) mà phải tránh tiếp: vẫn nhớ chỗ cũ của lệnh này.
        bool keepOrigin = (_returning || _pendingReturn) && (_teammate == null || _teammate.OrderId == _orderId);
        _loco.SetYieldPoint(point, quickTurn: true); // né gấp: xoay nhanh, không chờ clip quay
        _dir = dir;
        _clearSince = Time.time;
        _returning = false;
        _pendingReturn = false;
        _yieldStart = Time.time;
        if (!fresh) return;
        if (!keepOrigin) _origin = transform.position;
        _orderId = _teammate != null ? _teammate.OrderId : 0;
        YieldCount++;
        if (_log && TryGetPlayer(out NPCBodies.Body pl))
            Debug.Log($"[MakeWay] {name} tránh đường người chơi (cách {Flat(pl.Position - transform.position).magnitude:0.00} m, người chơi {Flat(pl.Velocity).magnitude:0.0} m/s) -> {point}.", this);
    }

    private void Release()
    {
        if (_loco != null && _loco.IsYielding) _loco.ClearYieldPoint();
    }

    private static bool TryGetPlayer(out NPCBodies.Body player)
    {
        foreach (NPCBodies.Body b in NPCBodies.All)
            if (b.IsPlayer)
            {
                player = b;
                return true;
            }
        player = default;
        return false;
    }

    /// <summary>
    /// point nằm trên đường người chơi sắp đi (đang đi: ống phía trước; đứng yên: trong CloseDistance).
    /// dir = hướng đường đi (đứng yên: hướng từ người chơi tới point).
    /// </summary>
    private bool InPlayerWay(Vector3 point, NPCBodies.Body player, out Vector3 dir)
    {
        Vector3 rel = Flat(point - player.Position);
        if (Mathf.Abs(point.y - player.Position.y) > 2.2f) // Position của người chơi là đầu (camera), như NPCBodies
        {
            dir = Vector3.forward;
            return false; // tầng khác
        }
        float dist = rel.magnitude;
        Vector3 v = Flat(player.Velocity);
        float speed = v.magnitude;
        if (speed >= _minPlayerSpeed)
        {
            dir = v / speed;
            float along = Vector3.Dot(rel, dir);
            float lateral = (rel - dir * along).magnitude;
            if (along > -0.2f && along < _lookAhead && lateral < _corridorHalfWidth) return true;
        }
        else dir = dist > 0.01f ? rel / dist : Flat(transform.forward).normalized;
        return dist < _closeDistance;
    }

    /// <summary>Chỗ tránh tốt nhất (gần mình nhất, ưu tiên bước ngang về phía đang lệch sẵn).</summary>
    private bool TryFindSpot(Vector3 me, NPCBodies.Body player, Vector3 dir, out Vector3 best)
    {
        best = default;
        float bestCost = float.PositiveInfinity;
        Vector3 rel = Flat(me - player.Position);
        Vector3 right = Vector3.Cross(Vector3.up, dir);
        float lateral = Vector3.Dot(rel, right);
        float side = lateral >= 0f ? 1f : -1f;
        float along = Mathf.Max(0f, Vector3.Dot(rel, dir));
        Vector3 basePos = new Vector3(player.Position.x, me.y, player.Position.z) + dir * along;

        // Bước ngang khỏi đường đi (hai bên, nhích trước / sau một chút).
        foreach (float s in new[] { side, -side })
        foreach (float f in new[] { 0f, 0.4f, -0.4f, 0.8f })
        {
            Vector3 c = basePos + right * (s * _clearance) + dir * f;
            float penalty = s == side ? 0f : 0.5f;
            Consider(me, player, c, penalty, ref best, ref bestCost);
        }
        // Hẹp quá: tìm quanh mình.
        if (bestCost == float.PositiveInfinity)
            foreach (float r in new[] { 1.2f, 2f })
            for (int i = 0; i < 12; i++)
            {
                Vector3 c = me + Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward * r;
                Consider(me, player, c, 0.3f, ref best, ref bestCost);
            }
        return bestCost < float.PositiveInfinity;
    }

    private void Consider(Vector3 me, NPCBodies.Body player, Vector3 wanted, float penalty, ref Vector3 best, ref float bestCost)
    {
        if (!NavMesh.SamplePosition(wanted, out NavMeshHit hit, 0.35f, NavMesh.AllAreas)) return;
        Vector3 c = hit.position;
        if (Mathf.Abs(c.y - me.y) > 0.5f) return;
        if (InPlayerWay(c, player, out _)) return;
        // Còn ở sát đường đi theo hướng _dir cũ / người chơi đứng yên: phải cách người chơi đủ xa.
        if (Flat(c - player.Position).magnitude < _closeDistance + 0.3f) return;
        if (NavMesh.Raycast(me, c, out _, NavMesh.AllAreas)) return;
        if (!NPCBodies.IsSpotFree(_loco, c)) return;
        if (!AwayFromPlayer(me, c, player)) return;
        float cost = Vector3.Distance(me, c) + penalty;
        if (cost >= bestCost) return;
        bestCost = cost;
        best = c;
    }

    /// <summary>Đường me -> c không đi lại gần người chơi hơn bây giờ (không cắt ngang qua người chơi).</summary>
    private static bool AwayFromPlayer(Vector3 me, Vector3 c, NPCBodies.Body player)
    {
        Vector3 ab = Flat(c - me);
        Vector3 ap = Flat(player.Position - me);
        float len2 = ab.sqrMagnitude;
        float t = len2 > 0.0001f ? Mathf.Clamp01(Vector3.Dot(ap, ab) / len2) : 0f;
        float closest = (ap - ab * t).magnitude;
        return closest >= Mathf.Min(ap.magnitude, 0.6f) - 0.01f;
    }

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
}
