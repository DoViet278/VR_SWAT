using System.Collections;
using UnityEngine;

/// <summary>
/// Còng tay nghi phạm (NPC) đã đầu hàng: phần chung (đưa tay ra, giữ nút / phím R, HandcuffTool, đồng đội AI còng,
/// gắn model còng) ở <see cref="CuffableBase"/>. Riêng nghi phạm:
/// - Nút còng: PlayerCuffInput > Enemy Cuff Button.
/// - Còng xong thì hô một câu (NPCVoiceLine.Cuffed) và giật mình một nhịp (state CuffedFlinch) sau CuffFlinchDelay giây.
/// - Khớp cặp còng vào hai cổ tay theo pose thật của rig (Fit Cuffs To Wrists), vì rig Enemy khác rig con tin.
/// </summary>
[RequireComponent(typeof(NPC))]
public class NPCCuffable : CuffableBase
{
    [Header("Còng (nghi phạm)")]
    [Tooltip("Còng xong thì NPC hô một câu (NPCVoiceLine.Cuffed), giống con tin.")]
    [SerializeField] private bool _sayWhenCuffed = true;
    [Tooltip("Còng xong bao lâu thì giật mình một nhịp (state CuffedFlinch, qua trigger Flinch). " +
             "0 = giật ngay trong frame còng; số âm = không giật, chỉ giữ tư thế Cuffed.")]
    [SerializeField] private float _cuffFlinchDelay = 0.6f;

    [Header("Khớp còng vào cổ tay (nghi phạm)")]
    [Tooltip("Tự khớp cặp còng vào hai cổ tay theo tư thế thật của rig: tâm mỗi vòng còng đặt lên " +
             "đúng xương cổ tay (trái / phải), trục vòng dọc theo cẳng tay. Không phụ thuộc rig, nên " +
             "không cần căn tay Cuffs Local Position / Euler. Tắt thì dùng offset tay như cũ.")]
    [SerializeField] private bool _fitCuffsToWrists = true;

    [Tooltip("Tâm vòng còng thứ nhất (gắn cổ tay TRÁI) trong toạ độ local của model còng " +
             "(trước scale). Mặc định đo từ Prefabs/Handcuff.prefab.")]
    [SerializeField] private Vector3 _cuffRingLeft = new Vector3(-916.5f, 768.9f, 673.1f);

    [Tooltip("Tâm vòng còng thứ hai (gắn cổ tay PHẢI) trong toạ độ local của model còng.")]
    [SerializeField] private Vector3 _cuffRingRight = new Vector3(-2300.5f, 681f, 673.1f);

    [Tooltip("Trục xuyên qua lỗ vòng còng (local của model còng). Được đặt dọc theo cẳng tay.")]
    [SerializeField] private Vector3 _cuffRingAxis = Vector3.up;

    [Tooltip("Dời vòng còng từ khớp cổ tay lùi về phía khuỷu tay bấy nhiêu mét (vòng còng ôm " +
             "cổ tay chứ không ôm bàn tay).")]
    [SerializeField] private float _cuffRingBackOffset = 0.03f;

    /// <summary>
    /// Bắn ra khi chuỗi anim bị còng đã chạy xong (Cuffed -> CuffedFlinch -> Cuffed), hoặc khi
    /// hết hạn chờ. Cặp còng cầm tay (HandcuffTool) nghe tín hiệu này để tự xoá khỏi tay người chơi.
    /// </summary>
    public event System.Action<NPCCuffable> CuffAnimFinished;

    protected override void RaiseCuffAnimFinished() => CuffAnimFinished?.Invoke(this);

    protected override PlayerCuffInput.Target InputTarget => PlayerCuffInput.Target.Enemy;

    protected override float CuffFlinchDelay => _cuffFlinchDelay;

    protected override void OnCuffed()
    {
        if (_sayWhenCuffed) _agent.Say(NPCVoiceLine.Cuffed);

        // Nhịp giật mình sau khi còng: hẹn giờ thay vì set cả 2 trigger trong cùng frame, vì
        // trigger Flinch đặt cùng lúc với Restrain sẽ bị tiêu ngay khi vừa vào Cuffed và cắt mất
        // tư thế Cuffed mà người chơi cần thấy.
        if (_cuffFlinchDelay >= 0f) StartCoroutine(FlinchAfter(_cuffFlinchDelay));
    }

    private IEnumerator FlinchAfter(float delay)
    {
        if (delay > 0f) yield return new WaitForSeconds(delay);
        if (!_agent.IsDead && _agent.IsRestrained) _agent.Flinch();
    }

    /// <summary>
    /// Đặt cặp còng theo đúng hai cổ tay của pose hiện tại: vòng trái nằm trên xương cổ tay trái,
    /// vòng phải trên cổ tay phải, lỗ vòng dọc theo cẳng tay. Offset tay cố định (căn trên rig con
    /// tin) đặt lên rig Enemy thì lệch hẳn khỏi cổ tay, vì tỉ lệ tay và tư thế Cuffed khác nhau.
    /// </summary>
    protected override void FitCuffs(Transform cuffs)
    {
        if (_fitCuffsToWrists) FitCuffPairToWrists(cuffs, _cuffRingLeft, _cuffRingRight, _cuffRingAxis, _cuffRingBackOffset);
    }

    protected override bool CuffRings(out Vector3 ringLeft, out Vector3 ringRight, out Vector3 ringAxis, out float backOffset)
    {
        ringLeft = _cuffRingLeft;
        ringRight = _cuffRingRight;
        ringAxis = _cuffRingAxis;
        backOffset = _cuffRingBackOffset;
        return _fitCuffsToWrists;
    }
}
