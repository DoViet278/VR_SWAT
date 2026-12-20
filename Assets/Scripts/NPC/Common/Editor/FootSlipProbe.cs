using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using T = NPCPlayModeTests;

/// <summary>
/// Đo trượt chân của một NPC (đồng đội, nghi phạm, con tin) trong lúc nó làm việc: mỗi frame lấy bàn chân đang chạm đất và
/// xem nó trôi trên sàn bao nhiêu, chia theo pha: đi đều (khoá chân), tăng / giảm tốc + đoạn cuối, quay tại chỗ, đứng yên.
/// Gọi Tick mỗi frame, hết kịch bản thì Summarize (ghi log + chấm PASS / FAIL rồi xoá số đo).
/// </summary>
public class FootSlipProbe
{
    public enum Phase { Cruise, Precise, TurnInPlace, Stand }

    private const float ContactHeight = 0.02f; // bàn chân cao hơn mức đất của nó dưới ngần này (m) = đang chạm đất
    private const float LiftedHeight = 0.04f;  // cao hơn ngần này = chân đang nhấc

    public readonly string Name;
    private readonly Transform _root;
    private readonly Animator _anim;
    private readonly NPCLocomotion _loco;
    private readonly Transform[] _pts = new Transform[4];
    private readonly Vector3[] _prevWorld = new Vector3[4];
    private readonly float[] _ground = new float[4];
    private bool _crouch;
    private int _lastFrame = -1, _lastFoot = -1;
    private Vector3 _lastBody;
    private float _lastYaw;

    private readonly float[] _slip = new float[4], _body = new float[4], _time = new float[4];
    private readonly int[] _frames = new int[4];
    private float _worst;
    private string _worstNote;
    private readonly Dictionary<string, int> _reasons = new();

    /// <summary>Số lần cả thân nhảy vài cm trong một frame.</summary>
    public int Jumps { get; private set; }

    public FootSlipProbe(string name, GameObject go)
    {
        Name = name;
        _root = go.transform;
        _anim = go.GetComponent<Animator>();
        _loco = go.GetComponent<NPCLocomotion>();
        _anim.cullingMode = AnimatorCullingMode.AlwaysAnimate; // ngoài camera vẫn cập nhật xương để đo
        _skipUntil = Time.frameCount + 3; // đang khuất camera: dáng còn là dáng cũ, vài frame sau xương mới được cập nhật
        _pts[0] = _anim.GetBoneTransform(HumanBodyBones.LeftFoot);
        _pts[1] = _anim.GetBoneTransform(HumanBodyBones.RightFoot);
        _pts[2] = _anim.GetBoneTransform(HumanBodyBones.LeftToes);
        _pts[3] = _anim.GetBoneTransform(HumanBodyBones.RightToes);
        for (int i = 2; i < 4; i++) if (_pts[i] == null) _pts[i] = _pts[i - 2];
        ResetGround();
    }

    private int _skipUntil;

    /// <summary>
    /// Đo lại mức chạm đất. Đang đứng thì không cho cao hơn mức bàn chân đặt phẳng trên sàn (+1 cm): chân đang nhấc dở lúc bắt đầu đo
    /// mà lấy luôn làm mức đất thì nó bị tính là chân chạm đất.
    /// </summary>
    private void ResetGround()
    {
        for (int i = 0; i < 4; i++)
            _ground[i] = _crouch ? float.MaxValue : (i < 2 ? NPCGrounding.AnkleOnFloor : NPCGrounding.ToeOnFloor) + 0.01f;
    }

    public void Reset()
    {
        for (int i = 0; i < 4; i++) { _slip[i] = _body[i] = _time[i] = 0f; _frames[i] = 0; }
        _worst = 0f;
        _worstNote = null;
        _reasons.Clear();
        _pushed = _clamped = _otherSlip = _otherMeasured = _otherBody = 0f;
        _otherFoot = 0;
        _slipLog.Clear();
        _lastFrame = -1;
        ResetGround(); // mỗi kịch bản đo lại mức đất (clip chạy đặt mũi chân thấp hơn clip đứng)
    }

    // Chẩn đoán khi đo thấy trượt: tường đẩy / NavMesh kẹp, và lúc NPCLocomotion bám chân kia.
    private string _before = "-";
    private int _snapLog;
    private float _pushed, _clamped, _otherSlip, _otherMeasured, _otherBody;
    private int _otherFoot;
    private readonly List<string> _slipLog = new();

    /// <summary>Gọi mỗi frame (sau LateUpdate của frame trước). context: đang làm gì, để ghi vào dòng "tệ nhất".</summary>
    public void Tick(string context)
    {
        if (Time.frameCount == _lastFrame || Time.frameCount < _skipUntil) return;
        bool consecutive = Time.frameCount == _lastFrame + 1;
        _lastFrame = Time.frameCount;
        bool crouch = _anim.GetBool("IsCrouching");
        if (crouch != _crouch) { _crouch = crouch; ResetGround(); consecutive = false; }

        var local = new Vector3[4];
        for (int i = 0; i < 4; i++)
        {
            local[i] = _root.InverseTransformPoint(_pts[i].position);
            _ground[i] = Mathf.Min(_ground[i], local[i].y);
        }
        // NPCFootPin đang nhấc chân đó để bước lại: không phải chân trụ (pose của clip quay có khi thấp hơn clip đứng vài cm).
        _root.TryGetComponent(out NPCFootPin pin);
        float H(int p) => pin != null && pin.IsLifted(p % 2) ? 1f : local[p].y - _ground[p];
        int PointOf(int s) => H(s) <= H(s + 2) ? s : s + 2;
        int pl = PointOf(0), pr = PointOf(1);
        int planted = H(pl) <= H(pr) ? pl : pr;
        // Đang đi thì chỉ đo lúc MỘT chân chạm đất, chân kia nhấc rõ: không nhầm chân đang lăng sát đất với chân trụ.
        bool single = (H(pl) < ContactHeight && H(pr) > LiftedHeight) || (H(pr) < ContactHeight && H(pl) > LiftedHeight);
        float yaw = _root.eulerAngles.y, dt = Time.deltaTime;
        Vector3 body = _root.position;
        if (consecutive && Flat(body - _lastBody) > 0.03f + 4f * dt)
        {
            Jumps++;
            T.Log($"      (thân nhảy {Flat(body - _lastBody) * 100f:0.0} cm trong {dt * 1000f:0.0} ms lúc {context}: {_loco.LastMoveMode}, tường đẩy {Flat(_loco.LastSolidPush) * 100f:0.0} cm, " +
                  $"NavMesh kẹp {_loco.LastMoveError * 100f:0.0} cm, loco {_loco.CurrentSpeed:0.0} m/s, tại {body})");
        }

        // Chân nhảy hẳn một đoạn trong một frame lúc thân đứng yên: ghi trạng thái trước / sau để tìm nguồn.
        AnimatorStateInfo cur = _anim.GetCurrentAnimatorStateInfo(0), next = _anim.GetNextAnimatorStateInfo(0);
        string now = $"frame {Time.frameCount}, state {NameOf(cur)} {cur.normalizedTime:0.00}{(_anim.IsInTransition(0) ? $" → {NameOf(next)} {next.normalizedTime:0.00} ({_anim.GetAnimatorTransitionInfo(0).normalizedTime:0.00})" : "")}, " +
                     $"loco bật {_loco.enabled} xoay {_loco.IsTurning} khom {_loco.IsCrouched} khoá chân {_loco.FootLocked} tốc độ {_loco.CurrentSpeed:0.00}, bước xoay {(_root.TryGetComponent(out NPCStepTurn st) && st.IsStepping)}, " +
                     (pin != null ? $"trái {pin.Describe(0)}; phải {pin.Describe(1)}, giữ {pin.SnapCount}" : "không ghim");
        for (int i = 0; i < 4 && consecutive && _snapLog < 6; i++)
            if (H(i) < ContactHeight && Flat(_pts[i].position - _prevWorld[i]) > 0.08f && Flat(body - _lastBody) < 0.01f)
            {
                _snapLog++;
                T.Log($"      (chân {i} nhảy {Flat(_pts[i].position - _prevWorld[i]) * 100f:0.0} cm / {dt * 1000f:0.0} ms lúc {context}, thân quay {Mathf.DeltaAngle(_lastYaw, yaw):0}°)\n         trước: {_before}\n         sau:   {now}");
                break;
            }
        _before = now;

        if (consecutive && dt > 0f && planted % 2 == _lastFoot && H(planted) < ContactHeight)
        {
            float speed = Flat(body - _lastBody) / dt;
            float turn = Mathf.Abs(Mathf.DeltaAngle(_lastYaw, yaw)) / dt;
            Phase ph = speed > 0.15f ? (_loco.FootLocked ? Phase.Cruise : Phase.Precise)
                : turn > 5f ? Phase.TurnInPlace : Phase.Stand;
            float s = Flat(_pts[planted].position - _prevWorld[planted]);
            // Chân bị kéo trượt theo thân nhanh nhất cũng chỉ bằng thân. Đi TỚI nhanh hơn thân là chân đang vung, sượt sát sàn.
            Vector3 step = _pts[planted].position - _prevWorld[planted], bodyStep = body - _lastBody;
            if (ph <= Phase.Precise && Vector3.Dot(step, bodyStep) > 0f && s > 1.2f * Flat(bodyStep)) { Store(planted, body, yaw); return; }
            // Chân mà NPCLocomotion đang coi là chân trụ (bám tốc độ thân theo nó): trôi bao nhiêu, cao bao nhiêu, và chân đo đi tới hay lùi.
            int lp = _loco.PlantedPoint;
            string truth = lp < 0 || lp > 3 ? "loco không có chân trụ"
                : $"loco trụ chân {lp} trôi {Flat(_pts[lp].position - _prevWorld[lp]) * 100f:0.0} cm cao {H(lp) * 100f:0.0}; chân đo {planted} cao {H(planted) * 100f:0.0}, đi {(Vector3.Dot(_pts[planted].position - _prevWorld[planted], body - _lastBody) > 0f ? "tới" : "lùi")}";
            if (ph == Phase.Cruise && lp >= 0 && lp <= 3 && lp % 2 != planted % 2) { _otherFoot++; _otherSlip += Flat(_pts[lp].position - _prevWorld[lp]); _otherMeasured += s; _otherBody += Flat(body - _lastBody); }
            int k = (int)ph;
            if (ph <= Phase.Precise && !single)
            {
                // Hai chân cùng sát sàn. Đi bộ lúc nào cũng có một chân trụ: lấy chân đứng yên hơn. Chạy có pha bay: bỏ qua.
                if (BlendOf() > 1.2f) { Store(planted, body, yaw); return; }
                s = Mathf.Min(Flat(_pts[pl].position - _prevWorld[pl]), Flat(_pts[pr].position - _prevWorld[pr]));
            }
            _slip[k] += s;
            _body[k] += Flat(body - _lastBody);
            _time[k] += dt;
            _frames[k]++;
            if (ph == Phase.Cruise)
            {
                float push = Flat(_loco.LastSolidPush);
                _pushed += push;
                _clamped += _loco.LastMoveError;
                if (s > 0.008f && _slipLog.Count < 12)
                    _slipLog.Add($"         t {Time.time:0.00}: chân {planted} trôi {s * 100f:0.0} cm / {dt * 1000f:0} ms, thân {speed:0.00} (loco {_loco.CurrentSpeed:0.00}), tường đẩy {push * 100f:0.0}, NavMesh kẹp {_loco.LastMoveError * 100f:0.0} cm, quay {turn:0}°/s, blend {BlendOf():0.00}, {truth}, tại {body}");
            }
            if (ph == Phase.Precise)
            {
                string why = _loco.LastMoveMode.ToString();
                _reasons[why] = _reasons.TryGetValue(why, out int c) ? c + 1 : 1;
            }
            if (s / dt > _worst)
            {
                _worst = s / dt;
                _worstNote = $"{ph} lúc {context}: trôi {s * 100f:0.0} cm trong {dt * 1000f:0.0} ms, thân {speed:0.00} m/s, quay {turn:0}°/s, blend {BlendOf():0.00}, {_loco.LastMoveMode}, state {StateName()}, điểm {planted} cao {H(planted) * 100f:0.0} cm (y {local[planted].y * 100f:0.0})"
                    + (pin != null ? $", ghim {pin.Describe(planted % 2)}" : "");
            }
        }
        Store(planted, body, yaw);
    }

    private void Store(int planted, Vector3 body, float yaw)
    {
        _lastFoot = planted % 2;
        for (int i = 0; i < 4; i++) _prevWorld[i] = _pts[i].position;
        _lastBody = body;
        _lastYaw = yaw;
    }

    private float BlendOf() => new Vector2(_anim.GetFloat("MoveX"), _anim.GetFloat("MoveY")).magnitude;

    private static string NameOf(AnimatorStateInfo s) =>
        new[] { "Locomotion", "Crouch", "TurnLeft", "TurnRight", "Turn180", "Scared", "CallHelp", "Held", "HitFront" }.FirstOrDefault(x => s.IsName(x)) ?? s.shortNameHash.ToString();

    private string StateName()
    {
        AnimatorStateInfo s = _anim.IsInTransition(0) ? _anim.GetNextAnimatorStateInfo(0) : _anim.GetCurrentAnimatorStateInfo(0);
        string n = new[] { "Locomotion", "Crouch", "TurnLeft", "TurnRight", "Turn180", "Scared" }.FirstOrDefault(x => s.IsName(x)) ?? s.shortNameHash.ToString();
        return _anim.IsInTransition(0) ? "→" + n : n;
    }

    public float SlipSpeed(Phase ph) => _time[(int)ph] > 0f ? _slip[(int)ph] / _time[(int)ph] : 0f;
    public float BodySpeed(Phase ph) => _time[(int)ph] > 0f ? _body[(int)ph] / _time[(int)ph] : 0f;
    public float Seconds(Phase ph) => _time[(int)ph];

    private string Report(Phase ph) => Seconds(ph) <= 0f ? $"{ph} -"
        : $"{ph} trượt {SlipSpeed(ph):0.00} / thân {BodySpeed(ph):0.00} m/s ({_frames[(int)ph]} frame)";

    /// <summary>
    /// Ghi số đo và chấm: đang đi thì trượt ≤ maxMoveRatio quãng thân đi; đứng / quay tại chỗ thì trượt ≤ maxStandSlip m/s.
    /// Pha đo chưa đủ 0.2 s thì bỏ qua.
    /// </summary>
    public void Summarize(string label, float maxMoveRatio, float maxStandSlip)
    {
        T.Log($"   [{label}] {Name}: {Report(Phase.Cruise)} | {Report(Phase.Precise)} | {Report(Phase.TurnInPlace)} | {Report(Phase.Stand)}");
        if (SlipSpeed(Phase.Cruise) > 0.15f * Mathf.Max(0.01f, BodySpeed(Phase.Cruise)))
        {
            T.Log($"      (lúc đi: tường đẩy tổng {_pushed * 100f:0} cm, NavMesh kẹp tổng {_clamped * 100f:0} cm; {_otherFoot} frame loco trụ chân kia: chân đó trôi {_otherSlip * 100f:0.0} cm, chân đo trôi {_otherMeasured * 100f:0.0} cm, thân đi {_otherBody * 100f:0.0} cm)");
            foreach (string line in _slipLog) T.Log(line);
        }
        if (_root.TryGetComponent(out NPCFootPin footPin) && footPin.SnapCount > 0) T.Log($"      (đã giữ lại {footPin.SnapCount} cú nhảy chân)");
        if (_worstNote != null) T.Log($"      tệ nhất ({_worst:0.00} m/s): {_worstNote}"
            + (_reasons.Count > 0 ? $"; không khoá chân vì {string.Join(", ", _reasons.Select(r => $"{r.Key} {r.Value}"))}" : ""));
        foreach (Phase ph in new[] { Phase.Cruise, Phase.Precise })
        {
            if (Seconds(ph) < 0.2f) continue;
            float ratio = BodySpeed(ph) > 0.05f ? SlipSpeed(ph) / BodySpeed(ph) : 0f;
            // Đoạn bò chậm: trượt dưới mức cho phép lúc đứng thì mắt không thấy, dù tỉ lệ trên quãng đi lớn.
            T.Check(ratio <= maxMoveRatio || SlipSpeed(ph) <= maxStandSlip, $"{label} {Name} {ph}: chân trụ trượt {ratio:P0} quãng đi (≤ {maxMoveRatio:P0})");
        }
        foreach (Phase ph in new[] { Phase.TurnInPlace, Phase.Stand })
        {
            if (Seconds(ph) < 0.2f) continue;
            T.Check(SlipSpeed(ph) <= maxStandSlip, $"{label} {Name} {ph}: chân trụ trượt {SlipSpeed(ph):0.00} m/s (≤ {maxStandSlip:0.00})");
        }
        Reset();
    }

    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
}
