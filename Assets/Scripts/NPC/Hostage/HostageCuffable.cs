using UnityEngine;

/// <summary>
/// Còng tay con tin đã đầu hàng: phần chung (đưa tay ra, giữ nút / phím R, HandcuffTool, đồng đội AI còng, gắn model
/// còng) ở <see cref="CuffableBase"/>. Riêng con tin:
/// - Nút còng: PlayerCuffInput > Hostage Cuff Button.
/// - Thoại "Cuffed", nhịp giật mình và câu "Thank god you're here!" do Hostage.Restrain tự lo (Hostage.CuffFlinchDelay).
/// - Khớp còng theo pose thật (Fit Cuffs To Wrists) giống nghi phạm: đặt nguyên cả cặp (hai vòng luôn nối liền) giữa
///   hai cổ tay. Tắt thì dùng offset tay (Cuffs Local Position / Euler).
/// </summary>
[RequireComponent(typeof(Hostage))]
public class HostageCuffable : CuffableBase
{
    [Header("Khớp còng vào cổ tay (con tin)")]
    [SerializeField] private bool _fitCuffsToWrists = true;
    [Tooltip("Dời tâm vòng còng từ khớp cổ tay lùi về phía khuỷu tay (m).")]
    [SerializeField] private float _cuffRingBackOffset = 0.012f;

    // Tâm hai vòng còng đo trên model Handcuff (toạ độ local của model, trước scale). Lỗ vòng xuyên theo trục Y.
    private static readonly Vector3 LeftRingCenter = new(-770f, 769f, 760f);
    private static readonly Vector3 RightRingCenter = new(-2445f, 681f, 760f);

    /// <summary>
    /// Bắn ra khi chuỗi anim bị còng đã chạy xong (Cuffed -> CuffedFlinch -> Cuffed), hoặc khi
    /// hết hạn chờ. Cặp còng cầm tay nghe tín hiệu này để tự xoá khỏi tay người chơi.
    /// </summary>
    public event System.Action<HostageCuffable> CuffAnimFinished;

    protected override void RaiseCuffAnimFinished() => CuffAnimFinished?.Invoke(this);

    protected override PlayerCuffInput.Target InputTarget => PlayerCuffInput.Target.Hostage;

    protected override float CuffFlinchDelay => _agent is Hostage h ? h.CuffFlinchDelay : -1f;

    protected override void FitCuffs(Transform cuffs)
    {
        if (_fitCuffsToWrists) FitCuffPairToWrists(cuffs, LeftRingCenter, RightRingCenter, Vector3.up, _cuffRingBackOffset);
    }

    protected override bool CuffRings(out Vector3 ringLeft, out Vector3 ringRight, out Vector3 ringAxis, out float backOffset)
    {
        ringLeft = LeftRingCenter;
        ringRight = RightRingCenter;
        ringAxis = Vector3.up;
        backOffset = _cuffRingBackOffset;
        return _fitCuffsToWrists;
    }
}
