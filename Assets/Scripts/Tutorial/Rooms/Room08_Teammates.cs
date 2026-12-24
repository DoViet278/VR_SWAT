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

    bool cleared;

    // Nghe từ khi vào scene, không chờ tới bước của mình: người chơi có thể cho đội dọn cửa này sớm, tín hiệu không phát lại.
    // Phòng xong hoặc bị tắt thì TutorialRoomBase tự hủy đăng ký.
    void OnEnable() =>
        OnSignal<GameObject>(SQUAD_ROOM_CLEAR, door => cleared |= stackDoor && IsFrom(door, stackDoor.gameObject));

    protected override IEnumerator Script()
    {
        // Mở menu rồi chọn Fall in ngay thì tín hiệu tới trước khi bước Fall in bắt đầu chờ: ghi nhận từ đầu phòng.
        bool fellIn = false;
        OnSignal(CMD_FALL_IN, () => fellIn = true);

        teammatesIntro.Invoke();
        Say(TutorialLine.R8_OPEN_MENU);
        yield return WaitSignal(MENU_OPENED);

        Say(TutorialLine.R8_FALLIN);
        yield return WaitFor(() => fellIn);

        if (cleared) yield break;   // đội đã dọn cửa này rồi, không bắt làm lại
        Say(TutorialLine.R8_OPEN_CLEAR);
        yield return WaitFor(() => cleared);
    }

}