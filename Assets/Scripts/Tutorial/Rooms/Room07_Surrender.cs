using System.Collections;
using UnityEngine;
using VRSwat.Tutorial;

public class Room07_Surrender : TutorialRoomBase
{
    [SerializeField] GameObject suspect;   // đối tượng cầm súng (con tin không cần kéo)

    protected override IEnumerator Script()
    {
        // Đọc trạng thái của đối tượng, không chỉ chờ tín hiệu: người chơi có thể đã hô / còng trước khi phòng bắt đầu,
        // tín hiệu đó không phát lại. Đối tượng chết thì TutorialManager hiện bảng Game Over.
        var agent = suspect ? suspect.GetComponentInChildren<NPCAgentBase>(true) : null;
        bool gotSurrender = false, gotCuff = false;
        OnSignal<GameObject>(CONST.NPC_SURRENDERED, npc => gotSurrender |= !suspect || IsFrom(npc, suspect));
        OnSignal<GameObject>(CONST.NPC_RESTRAINED, npc => gotCuff |= !suspect || IsFrom(npc, suspect));
        bool Cuffed() => gotCuff || (agent && agent.IsRestrained);
        bool Surrendered() => gotSurrender || Cuffed() || (agent && agent.IsSurrendered);

        if (!Surrendered())
        {
            Say(CONST.TutorialLine.R7_SHOUT);
            yield return WaitFor(Surrendered);
        }

        Say(CONST.TutorialLine.R7_CUFF);
        yield return WaitFor(Cuffed, () => Cuffed() ? 1 : 0, 1, "Cuffed");
    }
}
