using System.Collections.Generic;
using UnityEngine;
using VRSwat.Restraints;

/// <summary>
/// Dấu nhận diện người (nghi phạm / con tin) đang được NGƯỜI CHƠI chọn để còng: vòng tròn dưới chân + icon còng trên đầu.
///
/// Trạng thái:
/// - <see cref="MarkerState.Hidden"/>: không ai chọn.
/// - <see cref="MarkerState.Selected"/> (vàng, nhấp nháy nhẹ): người chơi cầm cặp còng (<see cref="HandcuffTool"/>) đang
///   chĩa vào đúng người này (<c>CurrentTarget</c> / <c>CurrentEnemyTarget</c>), hoặc đưa tay trần tới cổ tay người đã
///   đầu hàng. Mỗi lúc chỉ MỘT người được chọn.
/// - <see cref="MarkerState.Locked"/> (xanh): đã bóp cò còng vào người này, hoặc đang giữ nút còng ở cổ tay (vòng tiến độ
///   chạy theo <see cref="CuffableBase.CuffProgress"/>). Từ đây dấu không còn phụ thuộc hướng chĩa: chỉ tắt khi còng xong
///   hẳn (<c>CuffAnimFinished</c>), khi chết, hoặc khi buông nút còng tay trần giữa chừng.
///
/// Đồng đội AI còng thì không hiện dấu (chỉ đánh dấu lựa chọn của người chơi).
/// Tự gắn bởi <see cref="CuffableBase"/>; mọi hình vẽ tạo lúc chạy, không cần asset.
/// </summary>
[DisallowMultipleComponent]
public class CuffTargetMarker : MonoBehaviour
{
    public enum MarkerState { Hidden, Selected, Locked }

    [Header("Chọn")]
    [Tooltip("Tay trần cách cổ tay / điểm còng trong khoảng này (m) thì coi là đang chọn người này.")]
    [SerializeField] private float _handReachDistance = 0.6f;
    [Tooltip("Hết bị chĩa / hết đưa tay tới bao lâu (giây) thì mới tắt dấu Selected (chống nhấp nháy khi hai người quỳ sát nhau).")]
    [SerializeField] private float _selectGrace = 0.2f;
    [Tooltip("Đã khoá mà quá chừng này giây vẫn chưa thấy CuffAnimFinished thì tự tắt (phòng kẹt dấu).")]
    [SerializeField] private float _lockTimeout = 12f;

    [Header("Hình")]
    [SerializeField] private Color _selectedColor = new(1f, 0.82f, 0.1f, 1f);
    [SerializeField] private Color _lockedColor = new(0.25f, 1f, 0.4f, 1f);
    [Tooltip("Bán kính vòng tròn dưới chân (m).")]
    [SerializeField] private float _ringRadius = 0.55f;
    [SerializeField] private float _ringWidth = 0.035f;
    [Tooltip("Icon cao hơn đỉnh đầu bao nhiêu (m).")]
    [SerializeField] private float _iconAboveHead = 0.38f;
    [Tooltip("Cỡ icon còng (m).")]
    [SerializeField] private float _iconSize = 0.22f;
    [Tooltip("Material cho dấu. Trống = tự tạo (Sprites/Default, màu theo vertex).")]
    [SerializeField] private Material _material;

    /// <summary>Mọi dấu đang bật.</summary>
    public static readonly List<CuffTargetMarker> Active = new();

    public MarkerState State { get; private set; }

    /// <summary>Hình vẽ đang hiện.</summary>
    public bool IsVisible => _root != null && _root.activeSelf;

    private CuffableBase _cuff;
    private NPCAgentBase _agent;
    private Transform _head;

    private float _selectedUntil = float.NegativeInfinity;
    private float _lockedAt;
    private bool _lockedByTool;

    private GameObject _root;
    private Transform _icon;
    private LineRenderer _ring;
    private LineRenderer _progress;
    private LineRenderer[] _iconLines;

    private const int RingSegments = 48;
    private static Material s_DefaultMaterial;

    // ---------- Vòng đời ----------

    private void Awake()
    {
        _cuff = GetComponent<CuffableBase>();
        _agent = GetComponent<NPCAgentBase>();
        Animator anim = GetComponentInChildren<Animator>();
        if (anim != null && anim.isHuman) _head = anim.GetBoneTransform(HumanBodyBones.Head);
        BuildVisuals();
        SetState(MarkerState.Hidden);
    }

    private void OnEnable()
    {
        Active.Add(this);
        if (_cuff is NPCCuffable e) e.CuffAnimFinished += OnEnemyCuffFinished;
        else if (_cuff is HostageCuffable h) h.CuffAnimFinished += OnHostageCuffFinished;
    }

    private void OnDisable()
    {
        Active.Remove(this);
        if (_cuff is NPCCuffable e) e.CuffAnimFinished -= OnEnemyCuffFinished;
        else if (_cuff is HostageCuffable h) h.CuffAnimFinished -= OnHostageCuffFinished;
        SetState(MarkerState.Hidden);
    }

    private void OnDestroy()
    {
        if (_root != null) Destroy(_root);
    }

    private void OnEnemyCuffFinished(NPCCuffable _) => Unlock();
    private void OnHostageCuffFinished(HostageCuffable _) => Unlock();

    private void Unlock()
    {
        _lockedByTool = false;
        _selectedUntil = float.NegativeInfinity;
        SetState(MarkerState.Hidden);
    }

    private void LateUpdate()
    {
        Resolve();
        UpdateVisuals();
    }

    // ---------- Chọn ai (một lần mỗi frame cho mọi dấu) ----------

    private static int s_ResolvedFrame = -1;
    private static readonly List<HandcuffTool> s_Tools = new();
    private static readonly HashSet<HandcuffTool> s_Hooked = new();
    private static float s_ToolsRefresh = float.NegativeInfinity;
    private static CuffTargetMarker s_Selected;

    /// <summary>Người đang được chọn (Selected), hoặc null.</summary>
    public static CuffTargetMarker Current => s_Selected;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        s_ResolvedFrame = -1;
        s_Tools.Clear();
        s_Hooked.Clear();
        s_ToolsRefresh = float.NegativeInfinity;
        s_Selected = null;
        Active.Clear();
    }

    private static void Resolve()
    {
        if (s_ResolvedFrame == Time.frameCount) return;
        s_ResolvedFrame = Time.frameCount;

        RefreshTools();

        // 1) Cặp còng cầm tay đang chĩa vào ai: ưu tiên cao nhất (chính HandcuffTool đã chọn đúng một người).
        CuffTargetMarker toolPick = null;
        foreach (HandcuffTool tool in s_Tools)
        {
            if (tool == null || !tool.isActiveAndEnabled || !tool.Held) continue;
            CuffableBase target = tool.CurrentTarget != null ? (CuffableBase)tool.CurrentTarget : tool.CurrentEnemyTarget;
            if (target != null && target.TryGetComponent(out CuffTargetMarker m) && m.CanBeSelected)
            {
                toolPick = m;
                break;
            }
        }

        // 2) Tay trần tới cổ tay: giữ người đang chọn nếu vẫn hợp lệ, không thì lấy người đầu tiên hợp lệ.
        CuffTargetMarker pick = toolPick;
        if (pick == null)
        {
            if (s_Selected != null && s_Selected.HandReaching()) pick = s_Selected;
            else
            {
                foreach (CuffTargetMarker m in Active)
                {
                    if (m != null && m.HandReaching()) { pick = m; break; }
                }
            }
        }

        if (pick != null)
        {
            if (s_Selected != null && s_Selected != pick) s_Selected._selectedUntil = float.NegativeInfinity;
            s_Selected = pick;
            pick._selectedUntil = Time.time + pick._selectGrace;
        }

        foreach (CuffTargetMarker m in Active)
        {
            if (m != null) m.Evaluate();
        }

        if (s_Selected != null && s_Selected.State == MarkerState.Hidden) s_Selected = null;
    }

    private static void RefreshTools()
    {
        if (Time.time < s_ToolsRefresh) return;
        s_ToolsRefresh = Time.time + 0.5f;
        s_Tools.Clear();
        s_Tools.AddRange(FindObjectsByType<HandcuffTool>(FindObjectsSortMode.None));
        s_Hooked.RemoveWhere(t => t == null);
        foreach (HandcuffTool tool in s_Tools)
        {
            if (tool == null || !s_Hooked.Add(tool)) continue;
            tool.Cuffed += OnToolCuffed;
            tool.CuffedEnemy += OnToolCuffed;
        }
    }

    private static void OnToolCuffed(HandcuffTool tool, HostageCuffable target) => LockFromTool(target);
    private static void OnToolCuffed(HandcuffTool tool, NPCCuffable target) => LockFromTool(target);

    private static void LockFromTool(CuffableBase target)
    {
        if (target == null || !target.TryGetComponent(out CuffTargetMarker m)) return;
        m._lockedByTool = true;
        m.SetState(MarkerState.Locked);
        if (s_Selected == m) s_Selected = null;
    }

    /// <summary>Người chơi còn còng được người này (chưa bị còng, còn sống, đồng đội AI không đang còng).</summary>
    private bool CanBeSelected =>
        _cuff != null && _cuff.isActiveAndEnabled && _cuff.CanForceSurrender && !_cuff.IsHeldForAICuff;

    /// <summary>Tay trần (bất kỳ tay nào) đang ở cổ tay / điểm còng của người đã đầu hàng, đủ gần để còng.</summary>
    private bool HandReaching()
    {
        if (!CanBeSelected || !_cuff.CanBeCuffed) return false;
        PlayerCuffInput input = PlayerCuffInput.Instance;
        return Near(input, _cuff.CuffPoint) || Near(input, _cuff.LeftWrist) || Near(input, _cuff.RightWrist);
    }

    private bool Near(PlayerCuffInput input, Transform p) => p != null && input.IsAnyHandNear(p.position, _handReachDistance);

    private void Evaluate()
    {
        if (_cuff == null || _agent == null || _agent.IsDead) { Unlock(); return; }

        if (State == MarkerState.Locked)
        {
            if (Time.time > _lockedAt + _lockTimeout) { Unlock(); return; }
            // Còng tay trần buông giữa chừng: chưa bị còng, không còn giữ nút, không còn ép đầu hàng.
            if (!_lockedByTool && !_agent.IsRestrained && !_cuff.IsCuffSettling && _cuff.CuffProgress <= 0f)
                SetState(Time.time < _selectedUntil ? MarkerState.Selected : MarkerState.Hidden);
            return;
        }

        // Đang chọn mà người này vừa bị còng (bóp cò trước khi kịp nghe event của cặp còng mới cầm lên): vẫn khoá.
        if (State == MarkerState.Selected && !_cuff.IsAICuffing && (_agent.IsRestrained || _cuff.IsCuffSettling))
        {
            _lockedByTool = true;
            SetState(MarkerState.Locked);
            return;
        }

        if (_cuff.IsHeldForAICuff) { SetState(MarkerState.Hidden); return; }

        // Đang giữ nút còng ở cổ tay (người chơi): khoá.
        if (_cuff.CuffProgress > 0f && !_agent.IsRestrained) { _lockedByTool = false; SetState(MarkerState.Locked); return; }

        bool selected = s_Selected == this && Time.time < _selectedUntil && CanBeSelected;
        SetState(selected ? MarkerState.Selected : MarkerState.Hidden);
    }

    private void SetState(MarkerState state)
    {
        if (state == MarkerState.Locked && State != MarkerState.Locked) _lockedAt = Time.time;
        State = state;
        if (_root != null && _root.activeSelf != (state != MarkerState.Hidden)) _root.SetActive(state != MarkerState.Hidden);
    }

    // ---------- Hình vẽ ----------

    private void BuildVisuals()
    {
        Material mat = _material != null ? _material : DefaultMaterial();

        // Không làm con của NPC: tránh bị scale / ragdoll / NPCCuffedMakeWay xoay theo, tự bám vị trí trong LateUpdate.
        _root = new GameObject($"{name}_CuffMarker");

        _ring = NewLine("Ring", _root.transform, mat, true);
        _ring.positionCount = RingSegments;
        for (int i = 0; i < RingSegments; i++)
        {
            float a = i / (float)RingSegments * Mathf.PI * 2f;
            _ring.SetPosition(i, new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * _ringRadius);
        }

        _progress = NewLine("Progress", _root.transform, mat, false);
        _progress.widthMultiplier = _ringWidth * 2.2f;

        // Icon còng: hai vòng tròn nối bằng một đoạn xích, luôn quay về phía camera.
        _icon = new GameObject("Icon").transform;
        _icon.SetParent(_root.transform, false);
        float r = _iconSize * 0.26f;
        float gap = _iconSize * 0.5f;
        LineRenderer left = NewLine("CuffL", _icon, mat, true);
        LineRenderer right = NewLine("CuffR", _icon, mat, true);
        LineRenderer chain = NewLine("Chain", _icon, mat, false);
        Circle(left, new Vector3(-gap * 0.5f - r * 0.2f, 0f, 0f), r, 24);
        Circle(right, new Vector3(gap * 0.5f + r * 0.2f, 0f, 0f), r, 24);
        chain.positionCount = 2;
        chain.SetPosition(0, new Vector3(-gap * 0.5f + r * 0.8f, 0f, 0f));
        chain.SetPosition(1, new Vector3(gap * 0.5f - r * 0.8f, 0f, 0f));
        _iconLines = new[] { left, right, chain };
        foreach (LineRenderer l in _iconLines) l.widthMultiplier = _iconSize * 0.12f;
    }

    private LineRenderer NewLine(string lineName, Transform parent, Material mat, bool loop)
    {
        var go = new GameObject(lineName);
        go.transform.SetParent(parent, false);
        var l = go.AddComponent<LineRenderer>();
        l.useWorldSpace = false;
        l.loop = loop;
        l.sharedMaterial = mat;
        l.widthMultiplier = _ringWidth;
        l.numCapVertices = 2;
        l.numCornerVertices = 2;
        l.alignment = LineAlignment.View;
        l.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        l.receiveShadows = false;
        l.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        l.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        return l;
    }

    private static void Circle(LineRenderer l, Vector3 center, float radius, int segments)
    {
        l.positionCount = segments;
        for (int i = 0; i < segments; i++)
        {
            float a = i / (float)segments * Mathf.PI * 2f;
            l.SetPosition(i, center + new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * radius);
        }
    }

    private static Material DefaultMaterial()
    {
        if (s_DefaultMaterial != null) return s_DefaultMaterial;
        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
        s_DefaultMaterial = new Material(shader) { name = "CuffTargetMarker (auto)", renderQueue = 3100 };
        return s_DefaultMaterial;
    }

    private void UpdateVisuals()
    {
        if (!IsVisible) return;

        Vector3 feet = transform.position + Vector3.up * 0.03f;
        _root.transform.SetPositionAndRotation(feet, Quaternion.identity);

        bool locked = State == MarkerState.Locked;
        Color c = locked ? _lockedColor : _selectedColor;
        // Selected thì nhấp nháy nhẹ cho dễ thấy; Locked thì sáng đứng.
        if (!locked) c.a *= 0.65f + 0.35f * Mathf.Sin(Time.time * 8f);
        SetColor(_ring, c);
        foreach (LineRenderer l in _iconLines) SetColor(l, c);

        // Vòng tiến độ: còng tay trần chạy theo CuffProgress; đã khoá bằng cặp còng / đã còng thì đầy.
        float progress = !locked ? 0f
            : _agent.IsRestrained || _lockedByTool ? 1f
            : _cuff.CuffProgress;
        int n = Mathf.Max(0, Mathf.CeilToInt(progress * RingSegments));
        _progress.enabled = n > 0;
        if (n > 0)
        {
            _progress.positionCount = n + 1;
            for (int i = 0; i <= n; i++)
            {
                float a = Mathf.PI * 0.5f - Mathf.Min(i / (float)RingSegments, progress) * Mathf.PI * 2f;
                _progress.SetPosition(i, new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * _ringRadius);
            }
            SetColor(_progress, _lockedColor);
        }

        // Icon trên đầu: bám xương đầu (quỳ thì hạ thấp theo), quay về phía camera.
        Vector3 top = _head != null ? _head.position + Vector3.up * _iconAboveHead : transform.position + Vector3.up * 2.1f;
        _icon.position = top;
        Camera cam = Camera.main;
        if (cam != null)
        {
            Vector3 toCam = cam.transform.position - top;
            if (toCam.sqrMagnitude > 0.0001f) _icon.rotation = Quaternion.LookRotation(-toCam.normalized, Vector3.up);
        }
    }

    private static void SetColor(LineRenderer l, Color c)
    {
        l.startColor = c;
        l.endColor = c;
    }
}
