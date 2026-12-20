/// <summary>
/// Component ghép cạnh NPC có thể có việc gấp hơn đi tuần (vd. EnemyTactics nghe tiếng động cần đi xem).
/// NPCMoveToWayPointAction hỏi qua đây để dừng cho graph chọn lại nhánh.
/// </summary>
public interface IPatrolInterrupter
{
    bool WantsToInterruptPatrol { get; }
}
