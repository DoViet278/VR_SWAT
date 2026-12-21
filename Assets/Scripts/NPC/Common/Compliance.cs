using System.Linq;
using UnityEngine;

/// <summary>
/// Lệnh hô hàng chung ("Police! Drop your weapon! / Get on the ground!") của người chơi và đồng đội, như SWAT 4:
/// mọi người có IComplianceReceiver nghe được (trong radius, có đường thông hoặc rất gần trong throughWallsRadius) đều xét.
/// - Nghi phạm: NPCMorale.ReceiveComplianceOrder (morale thấp / bị choáng / bị thương nặng thì đầu hàng,
///   đang nổ súng thì phớt lờ).
/// - Con tin: Hostage.ReceiveComplianceOrder (thường phải hô vài lần, bị choáng thì giơ tay ngay).
/// </summary>
public static class Compliance
{
    /// <summary>
    /// Hô hàng tại origin. exclude: bỏ qua người này (đã xử lý riêng). issuer: người hô (Player / Teammate), nghi phạm
    /// không chịu hàng thì nhắm người này. Trả số người chịu đầu hàng.
    /// </summary>
    public static int Order(Vector3 origin, float radius, float throughWallsRadius, GameObject exclude = null, GameObject issuer = null)
    {
        int complied = 0;
        // Người đang bị giữ xét sau cùng: kẻ giữ họ đầu hàng trong chính lượt hô này thì họ đã được tự do.
        foreach (NPCAgentBase agent in NPCAgentBase.All.OrderBy(a => a.HeldByObject != null).ToArray())
        {
            if (agent == null || agent.IsDead || agent.IsSurrendered || agent.gameObject == exclude) continue;
            if (!agent.TryGetComponent(out IComplianceReceiver receiver)) continue;
            Vector3 ear = NPCConditionUtils.EyeOf(agent.gameObject);
            float sqr = (ear - origin).sqrMagnitude;
            if (sqr > radius * radius) continue;
            if (sqr > throughWallsRadius * throughWallsRadius && !NPCConditionUtils.ClearPath(origin, ear, agent.transform)) continue;
            if (receiver.ReceiveComplianceOrder(origin, issuer)) complied++;
        }
        return complied;
    }
}
