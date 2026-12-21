using UnityEngine;
using VRSwat.Doors;

/// <summary>
/// Đồng đội qua cửa (logic chung ở <see cref="NPCDoorPassage"/>): giữ cửa dưới danh nghĩa chính Teammate (trùng actor
/// với node Open Door nên không tự báo Busy với nhau) và báo "Door is locked." khi đường bị cửa khóa chặn.
/// Teammate tự thêm component này lúc Awake.
/// </summary>
public class TeammateDoorPassage : NPCDoorPassage
{
    private Teammate _teammate;

    private Teammate Mate => _teammate != null ? _teammate : _teammate = GetComponent<Teammate>();

    protected override void OnDoorLocked(DoorController door)
    {
        if (Mate != null) Mate.SayDoorLocked();
    }

    protected override Object Actor => Mate != null ? Mate : this;

    protected override string CallSign => Mate != null ? Mate.CallSign : name;
}
