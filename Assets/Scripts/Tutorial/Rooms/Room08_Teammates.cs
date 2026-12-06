using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using VRSwat.Doors;
using VRSwat.Tutorial;
using static CONST;

public class Room08_Teammates : TutorialRoomBase
{
    [SerializeField] DoorController stackDoor;
    [Tooltip("Phúc nối câu tự giới thiệu của 2 đồng đội vào đây")]
    [SerializeField] UnityEvent teammatesIntro;

    protected override IEnumerator Script()
    {
        teammatesIntro.Invoke();
        Say(TutorialLine.R8_OPEN_MENU);
        yield return WaitSignal(MENU_OPENED);

        Say(TutorialLine.R8_FALLIN);
        yield return WaitSignal(CMD_FALL_IN);

        Say(TutorialLine.R8_STACKUP);
        yield return WaitSignal<GameObject>(SQUAD_STACKED, door => IsFrom(door, stackDoor.gameObject));

        Say(TutorialLine.R8_OPEN_CLEAR);
        yield return WaitSignal<GameObject>(SQUAD_ROOM_CLEAR, door => IsFrom(door, stackDoor.gameObject));
    }

}