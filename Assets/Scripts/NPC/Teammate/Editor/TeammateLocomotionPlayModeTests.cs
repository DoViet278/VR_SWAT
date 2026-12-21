using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode trượt chân của đồng đội KHI ĐANG LÀM VIỆC THẬT (graph + súng bật, khác Locomotion.FootSlide tắt graph):
/// Move To (chạy / đi bộ), đi theo người chơi, Open and Clear, Cover. Mỗi frame đo bàn chân đang chạm đất của cả 2 đồng
/// đội trượt trên sàn bao nhiêu, chia theo pha: đi đều, tăng / giảm tốc + đoạn cuối, quay tại chỗ, đứng yên.
/// Chạy: Tools/VR SWAT/Tests/Teammate - Locomotion, hoặc NPCPlayModeTests.Run("Teammate.Locomotion").
/// </summary>
[InitializeOnLoad]
public static class TeammateLocomotionPlayModeTests
{
    private const string DoorName = "Door_Room_1";
    /// <summary>Trượt / quãng thân đi được tối đa khi đang đi.</summary>
    private const float MaxMoveSlipRatio = 0.15f;
    /// <summary>Trượt tối đa (m/s) của chân trụ khi đứng yên / quay tại chỗ.</summary>
    private const float MaxStandSlip = 0.12f;

    static TeammateLocomotionPlayModeTests() => T.Register("Teammate.Locomotion", Test, 400f);

    [MenuItem("Tools/VR SWAT/Tests/Teammate - Locomotion")]
    private static void RunTest() => T.Run("Teammate.Locomotion");

    // ---------- Đo trượt ----------

    private enum Phase { Cruise, Precise, TurnInPlace, Stand }

    private class Probe
    {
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
        public readonly float[] Slip = new float[4], Body = new float[4], Time = new float[4];
        public readonly int[] Frames = new int[4];
        public float WorstFrame;
        public string WorstNote;
        public readonly Dictionary<string, int> Reasons = new();
        public int OtherFoot;


        /// <summary>Vì sao frame đang đi mà không khoá chân (NPCLocomotion.LastMoveMode).</summary>
        private string UnlockReason() => _loco.LastMoveMode == NPCLocomotion.MoveMode.Unmeasured
            ? $"Unmeasured(anim {_anim.enabled}, cull {_anim.cullingMode}, visible {_anim.hasBoundPlayables})"
            : _loco.LastMoveMode.ToString();

        public Probe(Teammate t)
        {
            Name = t.CallSign;
            _root = t.transform;
            _anim = t.GetComponent<Animator>();
            _loco = t.GetComponent<NPCLocomotion>();
            _anim.cullingMode = AnimatorCullingMode.AlwaysAnimate; // ngoài camera vẫn cập nhật xương để đo
            _pts[0] = _anim.GetBoneTransform(HumanBodyBones.LeftFoot);
            _pts[1] = _anim.GetBoneTransform(HumanBodyBones.RightFoot);
            _pts[2] = _anim.GetBoneTransform(HumanBodyBones.LeftToes) ?? _pts[0];
            _pts[3] = _anim.GetBoneTransform(HumanBodyBones.RightToes) ?? _pts[1];
            ResetGround();
        }

        private void ResetGround() { for (int i = 0; i < 4; i++) _ground[i] = float.MaxValue; }

        public void Reset() { for (int i = 0; i < 4; i++) { Slip[i] = Body[i] = Time[i] = 0f; Frames[i] = 0; } WorstFrame = 0f; WorstNote = null; Reasons.Clear(); OtherFoot = 0; }

        public void Tick(string context)
        {
            if (UnityEngine.Time.frameCount == _lastFrame) return;
            bool consecutive = UnityEngine.Time.frameCount == _lastFrame + 1;
            _lastFrame = UnityEngine.Time.frameCount;
            bool crouch = _anim.GetBool("IsCrouching");
            if (crouch != _crouch) { _crouch = crouch; ResetGround(); consecutive = false; }

            var local = new Vector3[4];
            for (int i = 0; i < 4; i++)
            {
                local[i] = _root.InverseTransformPoint(_pts[i].position);
                _ground[i] = Mathf.Min(_ground[i], local[i].y);
            }
            int PointOf(int s) => local[s].y - _ground[s] <= local[s + 2].y - _ground[s + 2] ? s : s + 2;
            float H(int p) => local[p].y - _ground[p];
            int pl = PointOf(0), pr = PointOf(1);
            int planted = H(pl) <= H(pr) ? pl : pr;
            float yaw = _root.eulerAngles.y;
            Vector3 body = _root.position;

            float dt = UnityEngine.Time.deltaTime;
            if (consecutive && dt > 0f && planted % 2 == _lastFoot && H(planted) < 0.02f)
            {
                float speed = Flat(body - _lastBody) / dt;
                float turn = Mathf.Abs(Mathf.DeltaAngle(_lastYaw, yaw)) / dt;
                Phase ph = speed > 0.15f ? (_loco.FootLocked ? Phase.Cruise : Phase.Precise)
                    : turn > 5f ? Phase.TurnInPlace : Phase.Stand;
                float s = Flat(_pts[planted].position - _prevWorld[planted]);
                int k = (int)ph;
                Slip[k] += s; Body[k] += Flat(body - _lastBody); Time[k] += dt; Frames[k]++;
                if (ph == Phase.Precise) Reasons[UnlockReason()] = Reasons.TryGetValue(UnlockReason(), out int c) ? c + 1 : 1;
                if (ph == Phase.Cruise && _loco.PlantedPoint >= 0 && _loco.PlantedPoint % 2 != planted % 2) OtherFoot++;
                if (s / dt > WorstFrame && ph != Phase.Cruise)
                {
                    WorstFrame = s / dt;
                    WorstNote = $"{ph} lúc {context}: thân {speed:0.00} m/s, quay {turn:0}°/s, loco {_loco.CurrentSpeed:0.00}, " +
                                $"state {StateName(_anim)}, crouch {crouch}";
                }
            }
            _lastFoot = planted % 2;
            for (int i = 0; i < 4; i++) _prevWorld[i] = _pts[i].position;
            _lastBody = body;
            _lastYaw = yaw;
        }

        public string Report(Phase ph)
        {
            int k = (int)ph;
            if (Time[k] <= 0f) return $"{ph}: -";
            return $"{ph}: trượt {Slip[k] / Time[k]:0.00} m/s, thân {Body[k] / Time[k]:0.00} m/s ({Frames[k]} frame)";
        }

        public float SlipSpeed(Phase ph) => Time[(int)ph] > 0f ? Slip[(int)ph] / Time[(int)ph] : 0f;
        public float BodySpeed(Phase ph) => Time[(int)ph] > 0f ? Body[(int)ph] / Time[(int)ph] : 0f;
        public float Seconds(Phase ph) => Time[(int)ph];
    }

    private static string StateName(Animator a)
    {
        AnimatorStateInfo s = a.IsInTransition(0) ? a.GetNextAnimatorStateInfo(0) : a.GetCurrentAnimatorStateInfo(0);
        foreach (string n in new[] { "Locomotion", "Crouch", "TurnLeft", "TurnRight", "Turn180", "Idle" })
            if (s.shortNameHash == Animator.StringToHash(n)) return n;
        return s.shortNameHash.ToString();
    }

    private static List<Probe> s_Probes;

    /// <summary>Chờ seconds giây (hoặc tới khi done) mà vẫn đo từng frame.</summary>
    private static IEnumerator<float> Watch(string context, float seconds, System.Func<bool> done = null)
    {
        float end = Time.time + seconds;
        while (Time.time < end && (done == null || !done()))
        {
            foreach (Probe p in s_Probes) p.Tick(context);
            yield return 0f;
        }
    }

    private static void Summarize(string label)
    {
        foreach (Probe p in s_Probes)
        {
            T.Log($"   [{label}] {p.Name}: {p.Report(Phase.Cruise)} | {p.Report(Phase.Precise)} | {p.Report(Phase.TurnInPlace)} | {p.Report(Phase.Stand)}");
            if (p.WorstNote != null) T.Log($"      tệ nhất ({p.WorstFrame:0.00} m/s): {p.WorstNote}");
            if (p.Reasons.Count > 0 || p.OtherFoot > 0)
                T.Log($"      không khoá chân vì: {string.Join(", ", p.Reasons.Select(r => $"{r.Key} {r.Value}"))}; lúc khoá, khác chân với test {p.OtherFoot} frame");
            foreach (Phase ph in new[] { Phase.Cruise, Phase.Precise })
            {
                if (p.Seconds(ph) < 0.3f) continue;
                float ratio = p.BodySpeed(ph) > 0.05f ? p.SlipSpeed(ph) / p.BodySpeed(ph) : 0f;
                T.Check(ratio <= MaxMoveSlipRatio, $"{label} {p.Name} {ph}: chân trụ trượt {ratio:P0} quãng đi (≤ {MaxMoveSlipRatio:P0})");
            }
            foreach (Phase ph in new[] { Phase.TurnInPlace, Phase.Stand })
            {
                if (p.Seconds(ph) < 0.3f) continue;
                T.Check(p.SlipSpeed(ph) <= MaxStandSlip, $"{label} {p.Name} {ph}: chân trụ trượt {p.SlipSpeed(ph):0.00} m/s (≤ {MaxStandSlip:0.00})");
            }
            p.Reset();
        }
    }

    // ---------- Kịch bản ----------

    private static IEnumerator<float> Test()
    {
        SquadController squad = SquadController.GetOrCreate();
        Teammate alpha = Teammate.Active.FirstOrDefault(t => t.Slot == 0);
        Teammate bravo = Teammate.Active.FirstOrDefault(t => t != alpha);
        if (!T.Check(alpha != null && bravo != null, "scene có 2 đồng đội")) yield break;
        // Tắt hẳn nghi phạm / con tin: thấy nghi phạm cầm súng là đội hô hàng / canh (đúng luật), lệnh di chuyển bị ngắt.
        foreach (NPC n in NPC.Active.Where(n => n != null && n.Team == Team.Suspect).ToList()) n.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.Where(h => h != null).ToList()) h.gameObject.SetActive(false);
        s_Probes = new List<Probe> { new(alpha), new(bravo) };
        IEnumerator<float> w;

        // 1. Move To xa (chạy) rồi gần (đi bộ).
        foreach ((string label, float dist) in new[] { ("MoveTo chạy", 9f), ("MoveTo đi bộ", 3.5f) })
        {
            if (!TryFindPoint(alpha.transform.position, dist, out Vector3 p)) { T.Log($"   (bỏ qua {label}: không có điểm)"); continue; }
            T.Check(squad.Issue(SquadCommand.MoveTo, null, null, null, alpha, p), $"{label}: ra lệnh được");
            w = Watch(label, 25f, () => !squad.IsBusy);
            while (w.MoveNext()) yield return w.Current;
            w = Watch(label + " (đứng)", 1.5f);
            while (w.MoveNext()) yield return w.Current;
            T.Check(Flat(alpha.transform.position - p) < 1f, $"{label}: Alpha tới điểm ({Flat(alpha.transform.position - p):0.0} m)");
            Summarize(label);
        }

        // 2. Cover: quay tại chỗ chĩa súng sang hướng khác (≈ 100°, rồi ngược lại).
        foreach (float ang in new[] { 100f, -150f })
        {
            Vector3 c = alpha.transform.position + Quaternion.Euler(0f, ang, 0f) * Flatten(alpha.transform.forward).normalized * 5f + Vector3.up * 1.3f;
            squad.Issue(SquadCommand.Cover, null, null, null, null, c);
            w = Watch($"Cover {ang:0}°", 3f);
            while (w.MoveNext()) yield return w.Current;
        }
        Summarize("Cover");

        // 3. Đi theo người chơi: dời rig người chơi từng bước.
        Transform cam = PlayerRig.Head;
        if (cam != null)
        {
            squad.Issue(SquadCommand.FallIn);
            Transform rig = cam.root;
            for (int i = 0; i < 4; i++)
            {
                if (!TryFindPoint(cam.position - Vector3.up * 1.5f, i % 2 == 0 ? 4f : 7f, out Vector3 p)) break;
                Vector3 d = p - cam.position;
                d.y = 0f;
                rig.position += d;
                w = Watch($"Follow bước {i + 1}", 5f);
                while (w.MoveNext()) yield return w.Current;
            }
            Summarize("Follow");
        }
        else T.Log("   (bỏ qua Follow: không có camera người chơi)");

        // 4. Open and Clear: stack, mở cửa, vào phòng, chĩa góc.
        DoorController door = DoorController.All.FirstOrDefault(d => d != null && d.name == DoorName) ?? squad.FindDoorNear(alpha.transform.position, 30f);
        // Cửa gần nhất có khi đang khoá: khoá thì đội dừng lại chờ lệnh người chơi (đúng thiết kế), không đo được bước vào phòng.
        if (door != null && door.State == DoorState.Locked) { T.Log("   (mở khoá cửa để đo)"); door.Unlock(); }
        if (door == null || door.stackLeft == null || door.clearLeft == null) T.Log("   (bỏ qua Open and Clear: không có cửa đủ điểm)");
        else
        {
            Vector3 mid = (door.stackLeft.position + door.stackRight.position) * 0.5f;
            Vector3 outward = Flatten(mid - (door.clearLeft.position + door.clearRight.position) * 0.5f).normalized;
            if (cam != null) { Vector3 d = mid + outward * 3f - (cam.position - Vector3.up * 1.5f); d.y = 0f; cam.root.position += d; }
            if (SquadController.IsOpen(door))
            {
                door.Request(DoorAction.Close, alpha, door.stackLeft.position);
                for (float t = 0f; t < 4f && SquadController.IsOpen(door); t += 0.25f) yield return 0.25f;
                door.Release(alpha);
            }
            if (!T.Check(squad.Issue(SquadCommand.OpenAndClear, door, false, door.stackLeft.position), $"Open and Clear: ra lệnh được ({squad.LastRejectReason})")) yield break;
            w = Watch("Open and Clear", 70f, () => !squad.IsBusy);
            while (w.MoveNext()) yield return w.Current;
            T.Check(!squad.IsBusy, "Open and Clear: làm xong");
            Summarize("Open and Clear");
        }
    }

    // ---------- Tiện ích ----------

    private static bool TryFindPoint(Vector3 from, float dist, out Vector3 point)
    {
        var path = new NavMeshPath();
        for (int i = 0; i < 24; i++)
        {
            Vector3 dir = Quaternion.Euler(0f, i * 15f + 7f, 0f) * Vector3.forward;
            if (!NavMesh.SamplePosition(from + dir * dist, out NavMeshHit hit, 1f, NavMesh.AllAreas)) continue;
            if (!NavMesh.CalculatePath(from, hit.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
            float len = 0f;
            for (int k = 1; k < path.corners.Length; k++) len += Vector3.Distance(path.corners[k - 1], path.corners[k]);
            if (len < dist * 1.5f && len > dist * 0.7f) { point = hit.position; return true; }
        }
        point = from;
        return false;
    }

    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    private static Vector3 Flatten(Vector3 v) => new(v.x, 0f, v.z);
}
