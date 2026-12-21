using UnityEngine;

/// <summary>
/// Nhận lệnh hô hàng ("Police! Drop your weapon!"). Compliance.Order gọi mọi người nghe được qua interface này, không cần
/// biết đó là nghi phạm (NPCMorale) hay con tin (Hostage).
/// </summary>
public interface IComplianceReceiver
{
    /// <summary>issuer: người hô (Player / Teammate), có thể null. Trả true nếu lần này chịu đầu hàng.</summary>
    bool ReceiveComplianceOrder(Vector3 issuerPosition, GameObject issuer = null);
}
