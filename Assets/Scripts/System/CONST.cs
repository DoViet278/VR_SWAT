using System.Collections.Generic;
using System.Reflection;

public static class CONST
{
    public static class TutorialLine
    {
        // Key lời dẫn tutorial. Giá trị = key trong asset TutorialLines (và tên file Resources/Voice/<key>).
        // Comment cuối dòng = nội dung gợi ý. Số phòng = thứ tự phòng hiện tại (Room01..Room09).

        // Chung
        public const string COMMON_ROOM_DONE = "common_room_done";       // Tốt lắm! Đi tiếp sang phòng sau.

        // Phòng 1 (Room01_Start): di chuyển, mở cửa. Chỉ phòng 1 có intro.
        public const string R1_WELCOME = "r1_welcome";                   // Chào mừng đến với khóa huấn luyện SWAT VR.
        public const string R1_MOVE = "r1_move";                         // Dùng cần điều khiển để đi tới vạch trước cửa.
        public const string R1_OPEN_DOOR = "r1_open_door";               // Nắm tay nắm và kéo cửa để mở.

        // Phòng 2 (Room02_StaticRange): mỗi súng một bia đèn, thứ tự nào cũng được.
        public const string R2_SHOOT3 = "r2_shoot3";                     // Cầm từng khẩu súng trên bàn, bắn vào bia của nó cho tới khi sáng hết đèn.
        public const string R2_RELOAD_MAG = "r2_reload_mag";             // Hết đạn. Lắp băng mới rồi kéo khóa nòng (pistol, rifle).
        public const string R2_RELOAD_SHOTGUN = "r2_reload_shotgun";     // Hết đạn. Nhồi đạn vào cửa nạp rồi kéo pump (shotgun).

        // Phòng 3 (Room03_PopUp): bia bật lên.
        public const string R3_SHOOT = "r3_shoot";                       // Bia sẽ bật lên vài giây, bắn trúng trước khi bia hạ xuống.

        // Phòng 4 (Room04_Grenades): ném lựu đạn vào đúng vòng, thứ tự nào cũng được.
        public const string R4_FLASH = "r4_flash";                       // Rút chốt và ném lựu đạn choáng vào vòng của nó.
        public const string R4_FRAG = "r4_frag";                         // Rút chốt và ném lựu đạn nổ vào vòng của nó.

        // Phòng 5 (Room05_Breach1): mở khóa bằng LockpickKit.
        public const string R5_GRAB_LOCKPICK = "r5_grab_lockpick";       // Cửa bị khóa. Cầm bộ dụng cụ mở khóa.
        public const string R5_PICK_LOCK = "r5_pick_lock";               // Đưa dụng cụ vào ổ khóa và giữ tới khi mở được.

        // Phòng 6 (Room06_Breach2): dán C4 rồi kích nổ.
        public const string R6_PLACE_C4 = "r6_place_c4";                 // Cửa bị khóa. Cầm khối C4 và dán lên cửa.
        public const string R6_DETONATE = "r6_detonate";                 // Lùi lại, cầm kíp nổ và bóp cò để phá cửa.

        // Phòng 7 (Room07_Surrender): ra lệnh đầu hàng, còng tay.
        public const string R7_SHOUT = "r7_shout";                       // Hô lớn để đối tượng đầu hàng.
        public const string R7_CUFF = "r7_cuff";                         // Còng tay đối tượng và con tin.

        // Phòng 8 (Room08_Teammates): ra lệnh đồng đội.
        public const string R8_OPEN_MENU = "r8_open_menu";               // Mở menu ra lệnh cho đồng đội.
        public const string R8_FALLIN = "r8_fallin";                     // Chọn lệnh "Theo tôi" để đồng đội đi theo.
        public const string R8_STACKUP = "r8_stackup";                   // Ra lệnh đồng đội áp sát cửa.
        public const string R8_OPEN_CLEAR = "r8_open_clear";             // Dùng lệnh "Open and clear" để đội mở cửa và dọn phòng.

        // Phòng 9 (Room09_TeamClear): cùng đội dọn phòng.
        public const string R9_BANG_CLEAR = "r9_bang_clear";             // Dùng lệnh "Open, bang and clear" để đội mở cửa, ném choáng và dọn phòng.

        public static IEnumerable<string> All()
        {
            foreach (var f in typeof(TutorialLine).GetFields(BindingFlags.Public | BindingFlags.Static))
                if (f.IsLiteral && f.FieldType == typeof(string))
                    yield return (string)f.GetRawConstantValue();
        }
    }
    

    #region TUTORIAL

    // Gun phát: (Gun gun, GameObject hitObject, RaycastHit hit)
    public const string PLAYER_SHOOT_TARGET = "player_shoot_target";
    // LightTarget phát khi đủ số phát: (LightTarget target)
    public const string TARGET_COMPLETED = "target_completed";

    // Gun phát khi người chơi cầm súng lên tay (không tính socket): (Gun gun)
    public const string WEAPON_GRABBED = "weapon_grabbed";
    // Gun phát khi người chơi thả hẳn súng khỏi tay: (Gun gun)
    public const string WEAPON_RELEASED = "weapon_released";
    // NPCProperties / Hostage phát khi đầu hàng: (GameObject npc)
    public const string NPC_SURRENDERED = "npc_surrendered";
    // NPCProperties / Hostage phát khi bị còng tay: (GameObject npc)
    public const string NPC_RESTRAINED = "npc_restrained";
    // PlayerShout phát khi người chơi hô: (Vector3 mouthPos)
    public const string PLAYER_SHOUT = "player_shout";
    // SquadCommandMenuInput phát khi mở menu lệnh (giữ Y): ()
    public const string MENU_OPENED = "menu_opened";
    // SquadController phát khi nhận lệnh Fall in: ()
    public const string CMD_FALL_IN = "cmd_fall_in";
    // SquadController phát khi nhận lệnh có cửa: (GameObject door)
    public const string CMD_DOOR = "cmd_door";
    // SquadController phát khi đội áp sát cửa: (GameObject door)
    public const string SQUAD_STACKED = "squad_stacked";
    // SquadController phát khi cửa bị khóa chặn đội: (GameObject door)
    public const string SQUAD_DOOR_LOCKED = "squad_door_locked";
    // SquadController phát khi đội dọn xong phòng: (GameObject door)
    public const string SQUAD_ROOM_CLEAR = "squad_room_clear";
    // VRGrenade phát khi lựu đạn choáng nổ: (Vector3 position)
    public const string FLASHBANG_EXPLODED = "flashbang_exploded";
    // VRGrenade phát khi lựu đạn nổ (frag) nổ: (Vector3 position)
    public const string FRAG_EXPLODED = "frag_exploded";

    #endregion
}