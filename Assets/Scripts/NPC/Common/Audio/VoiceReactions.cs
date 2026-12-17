using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Câu phản ứng theo sự kiện gameplay (nghi phạm đầu hàng / chết, cảnh sát gục, cửa bị phá). Mỗi sự kiện chỉ MỘT
/// nhân vật nói (người gần nhất còn nói được), có cooldown chung và với câu phản ứng thì không phải lần nào cũng nói.
/// </summary>
public static class VoiceReactions
{
    private const float HearRadius = 15f;
    private const float Cooldown = 6f;
    private static readonly Dictionary<VoiceLine, float> NextAllowed = new();

    /// <summary>Xác suất nói câu phản ứng (đồng bọn / cảnh sát gục, nghi phạm chết). Test đặt 1.</summary>
    public static float Chance = 0.5f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Subscribe()
    {
        NextAllowed.Clear();
        NPC.AnySurrendered -= OnSurrendered;
        NPC.AnySurrendered += OnSurrendered;
        NPC.AnyDied -= OnDied;
        NPC.AnyDied += OnDied;
        Teammate.Died -= OnTeammateDied;
        Teammate.Died += OnTeammateDied;
        SwatPlayerHealth.Died -= OnPlayerDied;
        SwatPlayerHealth.Died += OnPlayerDied;
    }

    /// <summary>Bỏ cooldown (test).</summary>
    public static void ResetCooldowns() => NextAllowed.Clear();

    private static void OnSurrendered(NPC npc)
    {
        if (npc != null && npc.Team == Team.Suspect)
            Say(VoiceLine.SuspectComplied, Team.Police, npc.transform.position, npc, 1f);
    }

    private static void OnDied(NPC npc)
    {
        if (npc == null || npc.Team != Team.Suspect) return;
        Say(VoiceLine.SuspectDown, Team.Police, npc.transform.position, npc, Chance);
        Say(VoiceLine.AllyDown, Team.Suspect, npc.transform.position, npc, Chance);
    }

    private static void OnTeammateDied(Teammate mate)
    {
        if (mate != null) CopDown(mate.transform.position);
    }

    private static void OnPlayerDied(SwatPlayerHealth player)
    {
        if (player != null) CopDown(player.transform.position);
    }

    public static void CopDown(Vector3 at) => Say(VoiceLine.CopDown, Team.Suspect, at, null, Chance);

    /// <summary>Cửa bị phá: nghi phạm gần cửa phản ứng.</summary>
    public static void DoorBreached(Vector3 at) => Say(VoiceLine.BreachReaction, Team.Suspect, at, null, 1f);

    private static void Say(VoiceLine line, Team team, Vector3 at, NPC except, float chance)
    {
        if (NextAllowed.TryGetValue(line, out float next) && Time.time < next) return;
        if (Random.value > chance) return;

        NPC speaker = null;
        float best = HearRadius * HearRadius;
        foreach (NPC n in NPC.Active)
        {
            if (n == null || n == except || n.Team != team || n.IsDead || n.IsRestrained || n.IsSurrendered) continue;
            float d = (n.transform.position - at).sqrMagnitude;
            if (d >= best) continue;
            best = d;
            speaker = n;
        }
        if (speaker == null) return;

        // Đồng đội nói qua Teammate để có log / OnSay như mọi câu khác.
        if (speaker.TryGetComponent(out Teammate mate)) mate.Say(line.ToString(), line);
        else speaker.Say(line);
        NextAllowed[line] = Time.time + Cooldown;
    }
}
