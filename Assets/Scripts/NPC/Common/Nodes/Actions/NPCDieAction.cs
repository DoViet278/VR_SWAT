using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;
using Random = UnityEngine.Random;

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "NPC Die", story: "Die", category: "NPC", id: "6df9c1bdd35bdb628782192f0ecaac0f")]
public partial class NPCDieAction : Action
{
    [SerializeReference] public BlackboardVariable<float> DestroyDelay = new(5f);

    // Controller NPC_M4A1 có 4 trigger chết, không có trigger "Die".
    private static readonly int[] DieTriggers =
    {
        Animator.StringToHash("DieFront"), Animator.StringToHash("DieBack"),
        Animator.StringToHash("DieLeft"), Animator.StringToHash("DieRight"),
    };

    protected override Status OnStart()
    {
        // Có NPC: cái chết do NPC.Die() xử lý ngay khi hết máu (dừng graph, anim, giữ xác). Node này không bao giờ giết
        // một NPC còn máu (vd. Blackboard Health chưa đồng bộ lúc vừa vào màn), và không giết lại người đã chết.
        if (GameObject.TryGetComponent(out NPC npc))
        {
            if (!npc.IsDead)
            {
                Debug.LogWarning($"[Die] {GameObject.name}: Blackboard báo hết máu nhưng NPC còn {npc.Health:0} máu, sửa lại Blackboard.", GameObject);
                npc.RefreshHealthVar();
                return Status.Failure;
            }
            return Status.Running;
        }
        Kill(GameObject, DestroyDelay.Value);
        return Status.Running;
    }

    // Giữ Running để logic chết chỉ chạy một lần.
    protected override Status OnUpdate() => Status.Running;

    /// <summary>
    /// Dừng di chuyển, tắt collider, phát anim chết theo hướng trúng đòn và hủy object sau destroyDelay giây
    /// (destroyDelay &lt;= 0: giữ xác mãi). NPC gọi trực tiếp khi chết (giữ xác mãi).
    /// </summary>
    public static void Kill(GameObject npc, float destroyDelay)
    {
        if (npc.TryGetComponent(out NPCLocomotion locomotion))
            locomotion.enabled = false;

        if (NPCActionUtils.TryGetAgent(npc, out NavMeshAgent agent))
            agent.isStopped = true;
        if (agent != null)
            agent.enabled = false;

        foreach (Collider col in npc.GetComponentsInChildren<Collider>())
            col.enabled = false;

        // Chết theo hướng trúng đòn cuối (NPC.LastHitSide), không có NPC thì chọn ngẫu nhiên.
        Animator animator = npc.GetComponentInChildren<Animator>();
        if (animator != null)
        {
            animator.SetTrigger(npc.TryGetComponent(out NPC stats)
                ? Animator.StringToHash("Die" + stats.LastHitSide)
                : DieTriggers[Random.Range(0, DieTriggers.Length)]);
        }
        // Anim chết chỉ quỵ xuống: gần hết anim thì ragdoll đổ nằm hẳn xuống đất.
        NPCRagdoll.Begin(npc);

        if (destroyDelay > 0f) UnityEngine.Object.Destroy(npc, destroyDelay);
    }
}
