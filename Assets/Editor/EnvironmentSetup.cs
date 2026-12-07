using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Dựng nhanh cửa bản lề từ một object mesh có sẵn trong scene.
///
/// Dựng tay thì phải tự tính anchor và axis của HingeJoint trong local space của cửa, tự thêm
/// tay nắm, tự nhớ siết lại Rigidbody cho khỏi rung - rất dễ sai. Tool này làm hết:
/// collider -> Rigidbody (đã siết) -> joint (anchor đúng cạnh bản lề) -> component -> tay nắm.
///
/// Chạy qua menu Tools &gt; VR SWAT &gt; Environment Setup.
/// </summary>
public class EnvironmentSetup : EditorWindow
{
    private enum HingeSide
    {
        Left,
        Right,
        Bottom,
        Top
    }

    private HingeSide hingeSide = HingeSide.Left;
    private float openAngle = 95f;
    private bool swingBothWays;

    private float mass = 25f;
    private bool addHandle = true;
    private float handleInset = 0.07f;
    private float handleColliderSize = 0.12f;

    private Vector2 scroll;

    [MenuItem("Tools/VR SWAT/Environment Setup")]
    private static void Open()
    {
        GetWindow<EnvironmentSetup>("Environment Setup").minSize = new Vector2(330f, 360f);
    }

    private void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);

        EditorGUILayout.HelpBox(
            "Chọn (các) object mesh trong scene rồi bấm nút dưới.\n\n" +
            "Object phải đang ở TRẠNG THÁI ĐÓNG: mốc 0 của joint là pose hiện tại.",
            MessageType.Info);

        hingeSide = (HingeSide)EditorGUILayout.EnumPopup(
            new GUIContent("Hinge side", "In the door object's local space."), hingeSide);
        openAngle = EditorGUILayout.FloatField(
            new GUIContent("Open angle (deg)", "The sign sets the swing direction. Flip it if the door opens the wrong way."), openAngle);
        swingBothWays = EditorGUILayout.Toggle("Swing both ways", swingBothWays);

        EditorGUILayout.Space();
        mass = EditorGUILayout.FloatField(new GUIContent("Mass (kg)", "Wooden door ~25, steel door ~60."), mass);

        EditorGUILayout.Space();
        addHandle = EditorGUILayout.Toggle("Add handle", addHandle);

        using (new EditorGUI.DisabledScope(!addHandle))
        {
            EditorGUI.indentLevel++;
            handleInset = EditorGUILayout.FloatField("Inset from far edge (m)", handleInset);
            handleColliderSize = EditorGUILayout.FloatField("Grab zone size (m)", handleColliderSize);
            EditorGUI.indentLevel--;
        }

        EditorGUILayout.Space();

        GameObject[] targets = Selection.gameObjects;

        using (new EditorGUI.DisabledScope(targets.Length == 0))
        {
            if (GUILayout.Button(targets.Length <= 1 ? "Build" : $"Build {targets.Length} objects", GUILayout.Height(30f)))
                BuildAll(targets);
        }

        if (targets.Length == 0)
            EditorGUILayout.HelpBox("No object selected.", MessageType.Warning);

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox(
            "Sau khi dựng:\n" +
            "- Gán mesh quả đấm vào field Knob của DoorHandle nếu muốn nó quay.\n" +
            "- Gán AudioSource + clip cho tiếng chốt / lắc ổ khoá.\n" +
            "- Bật Start Locked trên cửa cần phá hoặc cần chìa.",
            MessageType.None);

        EditorGUILayout.EndScrollView();
    }

    private void BuildAll(GameObject[] targets)
    {
        foreach (GameObject target in targets)
        {
            if (target == null || target.scene.IsValid() == false)
                continue;

            Undo.SetCurrentGroupName("Environment Setup");

            BuildHingedDoor(target);
        }

        EditorSceneManager.MarkAllScenesDirty();
    }

    private void BuildHingedDoor(GameObject target)
    {
        Bounds bounds = GetLocalBounds(target);

        EnsureCollider(target, bounds);
        Rigidbody body = EnsureStableRigidbody(target);

        GetHingeFrame(bounds, out Vector3 anchor, out Vector3 axis);

        HingeJoint hinge = target.GetComponent<HingeJoint>();

        if (hinge == null)
            hinge = Undo.AddComponent<HingeJoint>(target);

        Undo.RecordObject(hinge, "Setup Hinge");
        hinge.anchor = anchor;
        hinge.axis = axis;
        hinge.autoConfigureConnectedAnchor = true;
        hinge.connectedBody = null;
        // Preprocessing tắt đi thì joint ít bị "nổ" khi cửa bị đẩy vào tường hoặc bị kẹt.
        hinge.enablePreprocessing = false;

        HingedDoor door = target.GetComponent<HingedDoor>();

        if (door == null)
            door = Undo.AddComponent<HingedDoor>(target);

        Transform handle = addHandle ? CreateHandle(target, bounds, OppositeEdgeLocalPosition(bounds)) : null;

        SerializedObject so = new SerializedObject(door);
        SetFloat(so, "openAngle", openAngle);
        SetBool(so, "swingBothWays", swingBothWays);

        if (handle != null)
            SetObject(so, "pushAnchor", handle);

        so.ApplyModifiedProperties();

        if (handle != null)
            LinkHandle(handle, door, handle);

        Debug.Log($"[Environment Setup] {target.name}: cửa bản lề, bản lề {hingeSide}, góc {openAngle}°, {body.mass} kg.", target);
    }

    private void GetHingeFrame(Bounds bounds, out Vector3 anchor, out Vector3 axis)
    {
        Vector3 center = bounds.center;

        switch (hingeSide)
        {
            case HingeSide.Right:
                anchor = new Vector3(bounds.max.x, center.y, center.z);
                axis = Vector3.up;
                break;

            case HingeSide.Bottom:
                anchor = new Vector3(center.x, bounds.min.y, center.z);
                axis = Vector3.right;
                break;

            case HingeSide.Top:
                anchor = new Vector3(center.x, bounds.max.y, center.z);
                axis = Vector3.right;
                break;

            default:
                anchor = new Vector3(bounds.min.x, center.y, center.z);
                axis = Vector3.up;
                break;
        }
    }

    /// <summary>Vị trí tay nắm: cạnh đối diện bản lề, lùi vào <see cref="handleInset"/>.</summary>
    private Vector3 OppositeEdgeLocalPosition(Bounds bounds)
    {
        Vector3 center = bounds.center;

        switch (hingeSide)
        {
            case HingeSide.Right:
                return new Vector3(bounds.min.x + handleInset, center.y, center.z);

            case HingeSide.Bottom:
                return new Vector3(center.x, bounds.max.y - handleInset, center.z);

            case HingeSide.Top:
                return new Vector3(center.x, bounds.min.y + handleInset, center.z);

            default:
                return new Vector3(bounds.max.x - handleInset, center.y, center.z);
        }
    }

    // ------------------------------------------------------------------ Phần dùng chung

    private static void EnsureCollider(GameObject target, Bounds bounds)
    {
        if (target.GetComponent<Collider>() != null)
            return;

        BoxCollider box = Undo.AddComponent<BoxCollider>(target);
        box.center = bounds.center;
        box.size = bounds.size;
    }

    /// <summary>
    /// Rigidbody đã siết sẵn cho cửa: nếu để mặc định Unity (Discrete + Interpolate None +
    /// maxDepenetrationVelocity 10) thì cửa va vào tường hay sàn sẽ bị nảy và rung lập bập.
    /// </summary>
    private Rigidbody EnsureStableRigidbody(GameObject target)
    {
        Rigidbody body = target.GetComponent<Rigidbody>();

        if (body == null)
            body = Undo.AddComponent<Rigidbody>(target);

        Undo.RecordObject(body, "Setup Rigidbody");
        body.mass = Mathf.Max(0.1f, mass);
        body.useGravity = true;
        body.angularDamping = 0.5f;
        body.linearDamping = 0.05f;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        body.solverIterations = 16;
        body.solverVelocityIterations = 4;
        body.maxDepenetrationVelocity = 1f;

        return body;
    }

    private Transform CreateHandle(GameObject target, Bounds bounds, Vector3 localPosition)
    {
        Transform existing = target.transform.Find("Handle");

        if (existing != null)
            return existing;

        GameObject handle = new GameObject("Handle");
        Undo.RegisterCreatedObjectUndo(handle, "Create Handle");
        handle.transform.SetParent(target.transform, false);
        handle.transform.localPosition = localPosition;
        handle.transform.localRotation = Quaternion.identity;
        handle.layer = target.layer;

        BoxCollider box = handle.AddComponent<BoxCollider>();
        box.size = Vector3.one * Mathf.Max(0.02f, handleColliderSize);
        // Trigger: tay nắm là con của Rigidbody cửa, collider đặc ở đây sẽ làm cửa rung.
        box.isTrigger = true;

        handle.AddComponent<DoorHandle>();

        return handle.transform;
    }

    private static void LinkHandle(Transform handleTransform, HingedDoor part, Transform grabAnchor)
    {
        DoorHandle handle = handleTransform.GetComponent<DoorHandle>();

        if (handle == null)
            return;

        SerializedObject so = new SerializedObject(handle);
        SetObject(so, "part", part);
        SetObject(so, "grabAnchor", grabAnchor);
        so.ApplyModifiedProperties();
    }

    /// <summary>
    /// Bounds của toàn bộ mesh con, tính trong local space của <paramref name="go"/>. Ước lượng
    /// bằng 8 góc world AABB của từng renderer nên object con bị xoay sẽ cho bounds hơi rộng.
    /// </summary>
    private static Bounds GetLocalBounds(GameObject go)
    {
        Renderer[] renderers = go.GetComponentsInChildren<Renderer>();

        if (renderers.Length == 0)
            return new Bounds(Vector3.zero, Vector3.one);

        bool initialized = false;
        Bounds result = new Bounds();

        foreach (Renderer renderer in renderers)
        {
            Bounds world = renderer.bounds;
            Vector3 min = world.min;
            Vector3 max = world.max;

            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new Vector3(
                    (i & 1) == 0 ? min.x : max.x,
                    (i & 2) == 0 ? min.y : max.y,
                    (i & 4) == 0 ? min.z : max.z);

                Vector3 local = go.transform.InverseTransformPoint(corner);

                if (!initialized)
                {
                    result = new Bounds(local, Vector3.zero);
                    initialized = true;
                }
                else
                {
                    result.Encapsulate(local);
                }
            }
        }

        return result;
    }

    private static void SetFloat(SerializedObject so, string path, float value)
    {
        SerializedProperty property = so.FindProperty(path);

        if (property != null)
            property.floatValue = value;
    }

    private static void SetBool(SerializedObject so, string path, bool value)
    {
        SerializedProperty property = so.FindProperty(path);

        if (property != null)
            property.boolValue = value;
    }

    private static void SetVector(SerializedObject so, string path, Vector3 value)
    {
        SerializedProperty property = so.FindProperty(path);

        if (property != null)
            property.vector3Value = value;
    }

    private static void SetObject(SerializedObject so, string path, UnityEngine.Object value)
    {
        SerializedProperty property = so.FindProperty(path);

        if (property != null)
            property.objectReferenceValue = value;
    }
}
