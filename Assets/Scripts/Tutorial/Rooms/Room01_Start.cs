using System.Collections;
using UnityEngine;
using VRSwat.Doors;
using VRSwat.Tutorial;

public class Room01_Start : TutorialRoomBase
{
    // [SerializeField] GameObject floorArrows;
    [SerializeField] TutorialArea doorArea;      // vạch trước cửa
    [SerializeField] DoorController firstDoor;   // cửa không khóa, cũng là lối ra (exitDoor để trống)

    protected override IEnumerator Script()
    {
        SayIntro(CONST.TutorialLine.R1_WELCOME);

        // Highlight(floorArrows);
        Say(CONST.TutorialLine.R1_MOVE);
        yield return WaitZone(doorArea);

        // Highlight(null);
        Say(CONST.TutorialLine.R1_OPEN_DOOR);
        doorStep = true;
        yield return WaitDoor(firstDoor, DoorGoal.OpenedPastAngle, 45f);
        doorStep = false;
        Outline(firstDoor, false);
    }

    bool doorStep;
    bool doorTouched;

    protected override void OnReset()
    {
        doorStep = false;
        doorTouched = false;
        if (firstDoor)
        {
            Outline(firstDoor, false);
            firstDoor.ResetDoor();
        }
    }

    // Cửa có outline tới khi người chơi nắm tay nắm / mở cửa
    protected override void OnWaitTick()
    {
        if (!doorStep || !firstDoor) return;
        if (firstDoor.IsGrabbed || Mathf.Abs(firstDoor.Angle) > 2f) doorTouched = true;
        Outline(firstDoor, !doorTouched);
    }
}