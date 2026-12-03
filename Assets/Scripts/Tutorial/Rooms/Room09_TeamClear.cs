using System.Collections;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using VRSwat.Doors;
using VRSwat.Tutorial;
using static CONST;

public class Room09_TeamClear : TutorialRoomBase
{
    [SerializeField] DoorController doorA;   // mở được
    [Tooltip("Vùng của phòng tiếp theo, bước vào thì bật Far Casting. Để trống = bật ngay khi xong phòng 9.")]
    [SerializeField] TutorialArea nextRoomArea;

    protected override IEnumerator Script()
    {
        Debug.Log("[Room9] Script() bắt đầu chạy", this);
        Say(TutorialLine.R9_BANG_CLEAR);
        yield return WaitSignal(Sig.SquadRoomClear, source: doorA.gameObject);
        Debug.Log("[Room9] Xong bước chờ SquadRoomClear", this);
        // Coroutine riêng để không giữ chân Script(): phòng vẫn hoàn thành và mở cửa ngay
        StartCoroutine(EnableFarCastingInNextRoom());
    }

    IEnumerator EnableFarCastingInNextRoom()
    {
        Transform head = TutorialManager.Instance.PlayerHead;
        while (nextRoomArea && !nextRoomArea.Contains(head.position)) yield return null;

        var origin = head.GetComponentInParent<XROrigin>();
        var interactors = origin.GetComponentsInChildren<NearFarInteractor>(true);   // cả 2 tay, kể cả đang tắt
        foreach (var interactor in interactors) interactor.enableFarCasting = true;
        Debug.Log($"[Room9] Đã bật Far Casting cho {interactors.Length} NearFarInteractor", this);
    }

    protected override void OnReset()
    {
        if (doorA) doorA.ResetDoor();
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    // DEBUG tạm: mỗi 2 giây in lý do phòng chưa kích hoạt. Xóa khi tìm xong lỗi.
    float nextDebugLog;

    void Update()
    {
        if (Time.time < nextDebugLog) return;
        nextDebugLog = Time.time + 2f;

        var manager = TutorialManager.Instance;
        if (!manager) { Debug.LogWarning("[Room9] Không có TutorialManager", this); return; }
        if (manager.CurrentRoom == this || IsComplete) return;   // đã kích hoạt rồi

        var current = manager.CurrentRoom;
        string state = current
            ? $"Manager đang ở '{current.name}', IsComplete={current.IsComplete} (false = phòng đó chưa xong nên chưa xét Entry Area)"
            : "Manager chưa vào phòng nào";

        if (!entryArea) { Debug.LogWarning($"[Room9] {state}. Room 9 chưa gán Entry Area", this); return; }

        Vector3 head = manager.PlayerHead.position;
        Vector3 local = entryArea.transform.InverseTransformPoint(head);
        string owner = entryArea.transform.parent ? entryArea.transform.parent.name : "(không có cha)";
        Debug.Log($"[Room9] {state}\n" +
                  $"Entry Area: '{entryArea.name}' thuộc '{owner}', tâm={entryArea.transform.position}, size={entryArea.size}\n" +
                  $"Đầu người chơi={head}, trong hệ Entry Area={local}, Contains={entryArea.Contains(head)}", entryArea);
    }
#endif
}
