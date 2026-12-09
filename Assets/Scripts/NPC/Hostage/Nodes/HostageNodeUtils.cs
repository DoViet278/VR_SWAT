using Unity.Behavior;
using UnityEngine;

/// <summary>
/// Hàm dùng chung cho Condition / Action của Hostage.
/// Ô của node NỐI với biến Blackboard thì dùng giá trị Blackboard, CHƯA NỐI thì lấy từ component Hostage
/// (cùng quy ước với NPCConditionUtils).
/// </summary>
public static class HostageNodeUtils
{
    public static Hostage Of(GameObject go) => NPCConditionUtils.ComponentOf<Hostage>(go);

    /// <summary>Self chưa nối / trống thì là GameObject đang chạy graph.</summary>
    public static Hostage Of(BlackboardVariable<GameObject> self, GameObject graphOwner) =>
        NPCConditionUtils.ComponentOf<Hostage>(self, graphOwner);

    // Resolve (ô nối Blackboard hay lấy từ Hostage): dùng NPCConditionUtils.Resolve (generic).
}
