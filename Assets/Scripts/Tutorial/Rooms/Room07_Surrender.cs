using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using VRSwat.Tutorial;

public class Room07_Surrender : TutorialRoomBase
{
    [SerializeField] GameObject suspect;   // đối tượng cầm súng (con tin không cần kéo)

    protected override IEnumerator Script()
    {
        // Đếm còng ngay từ đầu phòng: còng con tin trước khi đối tượng đầu hàng vẫn được tính
        var cuffed = new HashSet<GameObject>();
        OnSignal<GameObject>(CONST.NPC_RESTRAINED, npc => cuffed.Add(npc));

        Say(CONST.TutorialLine.R7_SHOUT);
        yield return WaitSignal<GameObject>(CONST.NPC_SURRENDERED, npc => !suspect || IsFrom(npc, suspect));

        Say(CONST.TutorialLine.R7_CUFF);
        yield return WaitFor(() => cuffed.Count == 1, () => cuffed.Count, 2, "Đã còng");   // đối tượng + con tin
    }
}