using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static CONST;

/// <summary>
/// Hỗ trợ đấu súng trong đội: một người đụng địch thì đồng đội đang rảnh chạy tới bắn cùng.
/// "Đụng địch" (Contact) là khi:
/// - người chơi bắn trúng / bắn sát một nghi phạm, hoặc nghi phạm nổ súng vào người chơi / đồng đội;
/// - một đồng đội đang nhìn thấy nghi phạm chưa đầu hàng, hoặc đang bắn nó.
/// Ai rảnh (Teammate.MaySupport: đang đi theo, đứng canh, xong lệnh; không canh nghi phạm, không yếu máu) và chưa tự thấy
/// địch thì được gọi nếu đi bộ tới được (không vướng cửa khoá) (Teammate.Support); TeammateEngageAction lo chạy tới chỗ có đường bắn. Xong thì về lệnh cũ.
///
/// Đội BỊ BẮN (nghi phạm nổ súng vào / làm bị thương người chơi hay đồng đội) là ưu tiên cao nhất: mọi đồng đội còn đánh được
/// bắn trả / tới hỗ trợ ngay (Teammate.ReturnFire), kể cả đang làm lệnh, đang canh nghi phạm hay đang nhắm người khác.
/// Teammate đầu tiên gọi Ensure.
/// </summary>
[DisallowMultipleComponent]
public class SquadSupport : MonoBehaviour
{
    private const float Interval = 0.25f;
    private const float ContactMemory = 8f;  // giây sau lần đụng địch cuối thì thôi gọi (đủ để người đang chạy tới đi nốt)
    private const float MaxDistance = 25f;
    private const float MaxWalk = 35f;       // đường đi bộ tới chỗ địch dài hơn / phải qua cửa khoá thì không gọi
    private const float NearMiss = 1.2f;     // đạn người chơi sượt qua cách thân nghi phạm ngần này (m) cũng tính

    private static SquadSupport s_Instance;

    private readonly Dictionary<NPC, float> _contacts = new();
    private readonly Dictionary<NPC, float> _attackers = new(); // nghi phạm -> lần cuối bắn vào đội
    private float _next;

    /// <summary>Nghi phạm đang giao chiến với đội (test / debug).</summary>
    public static bool IsContact(NPC suspect) =>
        s_Instance != null && suspect != null && s_Instance._contacts.TryGetValue(suspect, out float t) && Time.time - t <= ContactMemory;

    /// <summary>Nghi phạm vừa bắn vào người chơi / đồng đội.</summary>
    public static bool IsAttacker(NPC suspect) =>
        s_Instance != null && suspect != null && s_Instance._attackers.TryGetValue(suspect, out float t) && Time.time - t <= ContactMemory;

    public static void Ensure()
    {
        if (Application.isPlaying && s_Instance == null) s_Instance = new GameObject(nameof(SquadSupport)).AddComponent<SquadSupport>();
    }

    private void OnEnable()
    {
        ObserverManager.Register(PLAYER_SHOOT_TARGET, (Action<Gun, GameObject, RaycastHit>)OnPlayerShoot);
        NPCWeaponHolder.AnyFired += OnNpcFired;
        NPC.AnyDamaged += OnDamaged;
        SwatPlayerHealth.AnyDamaged += OnPlayerDamaged;
    }

    private void OnDisable()
    {
        ObserverManager.Unregister(PLAYER_SHOOT_TARGET, (Action<Gun, GameObject, RaycastHit>)OnPlayerShoot);
        NPCWeaponHolder.AnyFired -= OnNpcFired;
        NPC.AnyDamaged -= OnDamaged;
        SwatPlayerHealth.AnyDamaged -= OnPlayerDamaged;
    }

    // ---------- Đụng địch ----------

    private void Contact(NPC suspect)
    {
        if (IsFightable(suspect)) _contacts[suspect] = Time.time;
    }

    /// <summary>suspect bắn vào đội. Phát đầu tiên: gọi người ngay trong frame này, không chờ lượt quét.</summary>
    private void Attacked(NPC suspect)
    {
        if (!IsFightable(suspect)) return;
        if (!IsAttacker(suspect)) _next = 0f;
        _attackers[suspect] = Time.time;
        Contact(suspect);
    }

    private static bool IsFightable(NPC suspect) =>
        suspect != null && suspect.Team == Team.Suspect && suspect.isActiveAndEnabled && !suspect.IsDead && !suspect.IsSurrendered;

    private void OnPlayerShoot(Gun gun, GameObject hitObject, RaycastHit hit)
    {
        Transform head = PlayerRig.Head;
        Vector3 from = head != null ? head.position : gun != null ? gun.transform.position : hit.point;
        foreach (NPC suspect in NPC.Active)
        {
            if (!IsFightable(suspect)) continue;
            Vector3 body = NPCConditionUtils.CenterOf(suspect.gameObject);
            bool shotAt = (hitObject != null && hitObject.transform.IsChildOf(suspect.transform))
                          || (DistanceToSegment(body, from, hit.point) <= NearMiss && NPCConditionUtils.ClearPath(from, body, suspect.transform));
            if (shotAt) Contact(suspect);
        }
    }

    private void OnNpcFired(NPC shooter, GameObject target)
    {
        if (shooter == null || target == null) return;
        if (shooter.Team == Team.Suspect)
        {
            if (NPCTags.IsOfficer(target)) Attacked(shooter);
        }
        else if (target.TryGetComponent(out NPC suspect)) Contact(suspect);
    }

    private void OnDamaged(NPC victim, float amount, DamageInfo info)
    {
        if (victim == null || info.Source == null) return;
        if (victim.Team == Team.Suspect)
        {
            if (NPCTags.IsOfficer(info.Source)) Contact(victim);
        }
        else if (info.Source.TryGetComponent(out NPC shooter)) Attacked(shooter);
    }

    private void OnPlayerDamaged(SwatPlayerHealth player, float amount, DamageInfo info)
    {
        if (info.Source != null && info.Source.TryGetComponent(out NPC shooter)) Attacked(shooter);
    }

    // ---------- Gọi người rảnh ----------

    private void Update()
    {
        if (Time.time < _next) return;
        _next = Time.time + Interval;

        foreach (Teammate t in Teammate.Active)
            if (t != null && t.HasEnemyTarget && t.Npc.CanSeeTarget) Contact(t.EnemyTarget);

        Forget(_contacts);
        Forget(_attackers);
        if (_contacts.Count == 0) return;

        foreach (Teammate t in Teammate.Active)
        {
            if (t == null) continue;
            if (_attackers.Count > 0 && t.MayReturnFire(out bool canRun))
            {
                // Đang thấy và đánh một kẻ bắn vào đội: đánh tiếp nó, không đổi qua đổi lại. Chưa thấy thì chọn kẻ gần nhất.
                bool fighting = t.HasEnemyTarget && t.Npc.CanSeeTarget && _attackers.ContainsKey(t.EnemyTarget);
                NPC attacker = fighting ? t.EnemyTarget : Nearest(t, _attackers.Keys, canRun, true);
                if (attacker != null)
                {
                    t.ReturnFire(attacker);
                    continue;
                }
            }
            if (!t.MaySupport) continue;
            NPC nearest = Nearest(t, _contacts.Keys, true, false);
            if (nearest != null) t.Support(nearest);
        }
    }

    private static void Forget(Dictionary<NPC, float> list)
    {
        foreach (NPC old in list.Where(c => !IsFightable(c.Key) || Time.time - c.Value > ContactMemory).Select(c => c.Key).ToList())
            list.Remove(old);
    }

    /// <summary>Nghi phạm gần t nhất mà t đi bộ tới được (canRun), hoặc bắn được ngay từ chỗ đang đứng (orVisible).</summary>
    private static NPC Nearest(Teammate t, IEnumerable<NPC> suspects, bool canRun, bool orVisible)
    {
        NPC nearest = null;
        float best = MaxDistance;
        foreach (NPC suspect in suspects)
        {
            float d = Vector3.Distance(t.transform.position, suspect.transform.position);
            if (d >= best) continue;
            // Đang chạy tới nó rồi thì không xét đường lại (cửa đang mở quét ngang làm đường tạm đứt), khỏi bỏ cuộc giữa chừng.
            bool ok = (canRun && t.IsSupporting && t.EnemyTarget == suspect)
                      || (orVisible && NPCConditionUtils.HasLineOfSight(t.gameObject, suspect.gameObject))
                      || (canRun && NPCActionUtils.CanWalkTo(t.gameObject, suspect.transform.position, MaxWalk));
            if (!ok) continue;
            best = d;
            nearest = suspect;
        }
        return nearest;
    }

    private static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
        return Vector3.Distance(p, a + ab * t);
    }
}
