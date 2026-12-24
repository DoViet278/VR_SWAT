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

    bool cleared;

    // Nghe từ khi vào scene: đội có thể dọn cửa A trước khi phòng 9 bắt đầu, tín hiệu không phát lại
    // và cửa đã mở thì lệnh ném choáng rồi dọn bị từ chối.
    void OnEnable() =>
        OnSignal<GameObject>(SQUAD_ROOM_CLEAR, door => cleared |= doorA && IsFrom(door, doorA.gameObject));

    protected override IEnumerator Script()
    {
        Debug.Log("[Room9] Script() bắt đầu chạy", this);
        if (!cleared)
        {
            Say(TutorialLine.R9_BANG_CLEAR);
            yield return WaitFor(() => cleared);
        }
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

        Vector3 head = manager.PlayerHead.position;
        Vector3 local = entryArea.transform.InverseTransformPoint(head);
        string owner = entryArea.transform.parent ? entryArea.transform.parent.name : "(không có cha)";
    }
#endif
}
