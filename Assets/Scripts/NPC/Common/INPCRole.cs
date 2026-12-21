/// <summary>
/// Vai trò ghép thêm cạnh component NPC (vd. Teammate). Phần chung (NPC và các component phản xạ) chỉ biết interface này,
/// không biết tên lớp cụ thể: thêm vai trò mới thì viết thêm lớp cài interface, không sửa phần chung.
/// NPC không có vai trò nào (nghi phạm) thì dùng hành vi mặc định của NPC.
/// </summary>
public interface INPCRole
{
    /// <summary>Được quay mặt về hướng tiếng súng lúc này (NPCNoiseAttention).</summary>
    bool MayAttendNoise { get; }

    /// <summary>Không có việc gì của vai trò này: được phát idle ngẫu nhiên (NPCIdleVariety).</summary>
    bool IsRelaxed { get; }

    /// <summary>Đang giơ súng canh nhưng được tạm hạ súng để phát idle.</summary>
    bool MayLowerGun { get; }

    /// <summary>Nói một câu theo cách của vai trò này (vd. Teammate ghi log, phát OnSay).</summary>
    void Speak(VoiceLine line);
}
