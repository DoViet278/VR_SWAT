using System.Collections;
using UnityEngine;
using VRSwat.Doors;
using VRSwat.Tutorial;
using static CONST;

public class Room09_TeamClear : TutorialRoomBase
{
    [SerializeField] DoorController doorA;   // mở được

    protected override IEnumerator Script()
    {
        Say(TutorialLine.R9_BANG_CLEAR);
        yield return WaitSignal(Sig.SquadRoomClear, source: doorA.gameObject);
    }
}
