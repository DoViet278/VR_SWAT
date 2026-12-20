using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Đo thân NPC lún / lơ lửng so với SÀN THẬT (collider, không phải NavMesh) bằng chính lưới da của nhân vật: nướng
/// SkinnedMeshRenderer ở pose đang hiện, lấy đỉnh thấp nhất của từng phần (bàn chân, gối + cẳng chân, phần còn lại; trừ súng).
/// Âm = lún xuống sàn, dương = hở sàn. Tạo lúc NPC đang đứng thẳng: khi đó mới chia được đỉnh nào thuộc phần nào.
/// </summary>
public class BodyGroundProbe
{
    public enum Part { Feet, Knees, Rest }

    private readonly NPCAgentBase _who;
    private readonly Animator _anim;
    private readonly SkinnedMeshRenderer[] _skins;
    private readonly Part[][] _partOf;
    private readonly Mesh _baked = new();
    private readonly List<Vector3> _verts = new();
    private readonly List<float[]> _samples = new(); // [phần] = độ cao đỉnh thấp nhất so với sàn
    private readonly List<float> _roots = new();     // đỉnh thấp nhất so với gốc
    private string _worst = "";
    private float _worstLow = float.MaxValue;
    private readonly Vector3[] _up = new Vector3[2], _fwd = new Vector3[2]; // pháp tuyến đế / hướng mũi giày trong hệ trục cổ chân (lấy lúc đứng)

    public BodyGroundProbe(NPCAgentBase who)
    {
        _who = who;
        _anim = who.GetComponentInChildren<Animator>();
        _skins = who.GetComponentsInChildren<SkinnedMeshRenderer>().Where(s => s.sharedMesh != null && s.enabled && s.GetComponentInParent<NPCWeapon>() == null).ToArray();
        _partOf = new Part[_skins.Length][];
        Transform lf = Bone(HumanBodyBones.LeftFoot), rf = Bone(HumanBodyBones.RightFoot), lk = Bone(HumanBodyBones.LeftLowerLeg), rk = Bone(HumanBodyBones.RightLowerLeg);
        for (int s = 0; s < 2; s++)
        {
            Transform a = s == 0 ? lf : rf, toe = Bone(s == 0 ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
            _up[s] = Quaternion.Inverse(a.rotation) * Vector3.up;
            _fwd[s] = Quaternion.Inverse(a.rotation) * Vector3.ProjectOnPlane(toe.position - a.position, Vector3.up).normalized;
        }
        float ankle = Mathf.Max(lf.position.y, rf.position.y) + 0.04f, knee = Mathf.Max(lk.position.y, rk.position.y) + 0.12f;
        for (int k = 0; k < _skins.Length; k++)
        {
            Bake(_skins[k], out Matrix4x4 m);
            _partOf[k] = new Part[_verts.Count];
            for (int i = 0; i < _verts.Count; i++)
            {
                Vector3 p = m.MultiplyPoint3x4(_verts[i]);
                float side = Mathf.Min(Flat(p - lk.position), Flat(p - rk.position));
                _partOf[k][i] = p.y < ankle ? Part.Feet : p.y < knee && side < 0.2f ? Part.Knees : Part.Rest;
            }
        }
    }

    private Transform Bone(HumanBodyBones b) => _anim.GetBoneTransform(b);
    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

    private void Bake(SkinnedMeshRenderer s, out Matrix4x4 m)
    {
        s.BakeMesh(_baked, true);
        _baked.GetVertices(_verts);
        m = s.transform.localToWorldMatrix;
    }

    public void Reset() { _samples.Clear(); _roots.Clear(); _worst = ""; _worstLow = float.MaxValue; }
    public int Count => _samples.Count;

    /// <summary>Độ cao sàn thật (collider nằm ngang, không phải người / cửa / vật rời) gần độ cao near nhất ngay dưới p.</summary>
    public static bool TryFloor(Vector3 p, float near, out float y)
    {
        y = 0f;
        bool found = false;
        foreach (RaycastHit h in Physics.RaycastAll(new Vector3(p.x, near + 0.3f, p.z), Vector3.down, 0.8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (h.normal.y < 0.6f || h.collider.attachedRigidbody != null || h.collider.GetComponentInParent<NPCAgentBase>() != null) continue;
            if (!found || Mathf.Abs(h.point.y - near) < Mathf.Abs(y - near)) { y = h.point.y; found = true; }
        }
        return found && Mathf.Abs(y - near) < 0.25f;
    }

    /// <summary>Đo pose đang hiện. Gọi đầu frame sau (pose của frame trước đã xong).</summary>
    public void Sample()
    {
        float rootY = _who.transform.position.y;
        var low = new[] { float.MaxValue, float.MaxValue, float.MaxValue };
        var at = new Vector3[3];
        for (int k = 0; k < _skins.Length; k++)
        {
            Bake(_skins[k], out Matrix4x4 m);
            for (int i = 0; i < _verts.Count; i++)
            {
                Vector3 v = _verts[i];
                float y = m.m10 * v.x + m.m11 * v.y + m.m12 * v.z + m.m13;
                int p = (int)_partOf[k][i];
                if (y < low[p]) { low[p] = y; at[p] = m.MultiplyPoint3x4(v); }
            }
        }
        if (!TryFloor(_who.transform.position, rootY, out float under)) return;
        var row = new float[3];
        for (int p = 0; p < 3; p++) row[p] = low[p] - (TryFloor(at[p], under, out float y) ? y : under);
        if (row[0] < _worstLow)
        {
            _worstLow = row[0];
            int s = (at[0] - Bone(HumanBodyBones.LeftFoot).position).sqrMagnitude < (at[0] - Bone(HumanBodyBones.RightFoot).position).sqrMagnitude ? 0 : 1;
            Transform a = Bone(s == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot), knee = Bone(s == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
            Vector3 d = Quaternion.Inverse(a.rotation) * (at[0] - a.position);
            _worst = $"{(s == 0 ? "trái" : "phải")}: trước cổ chân {Vector3.Dot(d, _fwd[s]) * 100f:0}, trên cổ chân {Vector3.Dot(d, _up[s]) * 100f:0} cm, đế nghiêng {Vector3.Angle(a.rotation * _up[s], Vector3.up):0}°, gối cao {(knee.position.y - under) * 100f:0}, cổ chân cao {(a.position.y - under) * 100f:0}";
        }
        _samples.Add(row);
        _roots.Add(low.Min() - rootY);
    }

    /// <summary>Điểm thấp nhất của cả thân ở phân vị p (0 = frame lún nhất).</summary>
    public float Percentile(float p) => At(_samples.Select(s => s.Min()), p);

    private static float At(IEnumerable<float> values, float p)
    {
        float[] v = values.OrderBy(x => x).ToArray();
        return v[Mathf.Clamp(Mathf.RoundToInt(p * (v.Length - 1)), 0, v.Length - 1)];
    }

    /// <summary>Từng phần: thấp nhất / giữa / cao nhất (cm so với sàn).</summary>
    public string Report()
    {
        if (_samples.Count == 0) return "không đo được";
        string Of(Part p) => $"{_samples.Min(s => s[(int)p]) * 100f:0.0} / {At(_samples.Select(s => s[(int)p]), 0.5f) * 100f:0.0} / {_samples.Max(s => s[(int)p]) * 100f:0.0}";
        return $"bàn chân {Of(Part.Feet)}, gối {Of(Part.Knees)}, còn lại thấp nhất {_samples.Min(s => s[2]) * 100f:0.0} cm; so với gốc {_roots.Min() * 100f:0.0} / {At(_roots, 0.5f) * 100f:0.0} ({_samples.Count}); lún nhất ở chân {_worst}";
    }

    /// <summary>Khớp gối cao hơn mặt da thấp nhất của gối bao nhiêu (cm): bán kính gối lúc quỳ.</summary>
    public string KneeShape() =>
        $"khớp gối trái {(Bone(HumanBodyBones.LeftLowerLeg).position.y - _who.transform.position.y) * 100f:0.0}, phải {(Bone(HumanBodyBones.RightLowerLeg).position.y - _who.transform.position.y) * 100f:0.0} cm so với gốc";

    /// <summary>Hình dạng bàn chân lúc đứng: để chỉnh hằng số của code đặt chân.</summary>
    public string FootShape()
    {
        var sb = new System.Text.StringBuilder();
        foreach (bool left in new[] { true, false })
        {
            Transform ankle = Bone(left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot), toe = Bone(left ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
            if (toe == null) { sb.Append("không có xương ngón; "); continue; }
            Vector3 fwd = toe.position - ankle.position;
            fwd.y = 0f;
            float len = fwd.magnitude;
            fwd /= len;
            Vector3 side = Vector3.Cross(Vector3.up, fwd);
            float tip = 0f, heel = 0f, sole = float.MaxValue, tipLow = float.MaxValue, width = 0f, readable = 0f;
            for (int k = 0; k < _skins.Length; k++)
            {
                if (_skins[k].sharedMesh.isReadable) readable++;
                Bake(_skins[k], out Matrix4x4 m);
                for (int i = 0; i < _verts.Count; i++)
                {
                    if (_partOf[k][i] != Part.Feet) continue;
                    Vector3 p = m.MultiplyPoint3x4(_verts[i]), d = p - ankle.position;
                    if (Mathf.Abs(Vector3.Dot(d, side)) > 0.09f) continue;
                    float f = Vector3.Dot(d, fwd);
                    if (f > tip) tip = f;
                    if (f < heel) heel = f;
                    sole = Mathf.Min(sole, p.y);
                    if (f > len + 0.02f) tipLow = Mathf.Min(tipLow, p.y);
                    width = Mathf.Max(width, Mathf.Abs(Vector3.Dot(d, side)));
                }
            }
            sb.Append($"{(left ? "trái" : "phải")}: cổ chân cao {(ankle.position.y - sole) * 100f:0.0}, gốc ngón cao {(toe.position.y - sole) * 100f:0.0}, cổ chân -> gốc ngón {len * 100f:0.0}, gốc ngón -> mũi giày {(tip - len) * 100f:0.0}, " +
                      $"gót sau cổ chân {-heel * 100f:0.0}, mũi giày cao hơn đế {(tipLow - sole) * 100f:0.0}, nửa bề ngang {width * 100f:0.0} cm, lưới đọc được {readable}/{_skins.Length}; ");
        }
        return sb.ToString();
    }
}
