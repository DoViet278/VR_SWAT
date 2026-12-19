using TMPro;
using UnityEngine;

/// <summary>
/// Gợi ý "PULL" nổi trên tay cò: chấm tròn trắng ngay tại tay cò, một vạch thẳng đứng đi lên,
/// và chữ PULL ở đầu vạch. Dựng toàn bộ lúc chạy nên không cần prefab riêng.
/// ChargingHandle tạo và điều khiển bật/tắt.
/// </summary>
public class ChargingHandlePullHint : MonoBehaviour
{
    private const string LineShaderName = "Sprites/Default";

    private Transform target;
    private Transform cameraTransform;
    private Transform dot;
    private LineRenderer line;
    private TextMeshPro label;
    private Material lineMaterial;
    private Material dotMaterial;
    private Texture2D dotTexture;

    private float lineLength;
    private float dotSize;
    private float visibility;
    private bool shown;

    private const float FadeSpeed = 8f;

    public static ChargingHandlePullHint Create(Transform target, string text, TMP_FontAsset font,
        float lineLength, float lineWidth, float dotSize, float fontSize, Color color)
    {
        var root = new GameObject($"{target.name} PullHint");
        var hint = root.AddComponent<ChargingHandlePullHint>();
        hint.Build(target, text, font, lineLength, lineWidth, dotSize, fontSize, color);
        return hint;
    }

    private void Build(Transform target, string text, TMP_FontAsset font,
        float lineLength, float lineWidth, float dotSize, float fontSize, Color color)
    {
        this.target = target;
        this.lineLength = lineLength;
        this.dotSize = dotSize;

        Shader shader = Shader.Find(LineShaderName);

        // Vạch đứng
        line = gameObject.AddComponent<LineRenderer>();
        line.useWorldSpace = false;
        line.positionCount = 2;
        line.SetPosition(0, Vector3.zero);
        line.SetPosition(1, Vector3.up * lineLength);
        line.widthMultiplier = lineWidth;
        line.numCapVertices = 4;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        if (shader != null)
        {
            lineMaterial = new Material(shader);
            line.material = lineMaterial;
        }
        line.startColor = color;
        line.endColor = color;

        // Chấm tròn: quad quay về phía camera, texture hình tròn sinh lúc chạy
        GameObject dotGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
        dotGo.name = "Dot";
        Destroy(dotGo.GetComponent<Collider>());
        dot = dotGo.transform;
        dot.SetParent(transform, false);
        dot.localScale = Vector3.one * dotSize;

        var dotRenderer = dotGo.GetComponent<MeshRenderer>();
        dotRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        dotRenderer.receiveShadows = false;
        if (shader != null)
        {
            dotTexture = BuildCircleTexture(64);
            dotMaterial = new Material(shader) { mainTexture = dotTexture, color = color };
            dotRenderer.material = dotMaterial;
        }

        // Chữ PULL ở đầu vạch
        var labelGo = new GameObject("Label");
        labelGo.transform.SetParent(transform, false);
        label = labelGo.AddComponent<TextMeshPro>();
        if (font != null)
            label.font = font;
        label.text = text;
        label.fontSize = fontSize;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.Bottom;
        label.color = color;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.rectTransform.sizeDelta = new Vector2(lineLength * 3f, fontSize * 0.2f);
        label.rectTransform.pivot = new Vector2(0.5f, 0f);
        labelGo.transform.localPosition = Vector3.up * (lineLength + lineWidth * 2f);

        SetAlpha(0f);
        gameObject.SetActive(false);
    }

    public void SetVisible(bool visible)
    {
        if (visible == shown)
            return;

        shown = visible;

        if (visible)
        {
            gameObject.SetActive(true);
            Follow();
        }
    }

    private void LateUpdate()
    {
        if (target == null)
        {
            Destroy(gameObject);
            return;
        }

        visibility = Mathf.MoveTowards(visibility, shown ? 1f : 0f, FadeSpeed * Time.deltaTime);
        SetAlpha(visibility);

        if (!shown && visibility <= 0f)
        {
            gameObject.SetActive(false);
            return;
        }

        Follow();

        // Chấm nhấp nháy nhẹ cho dễ để ý
        float pulse = 1f + 0.15f * Mathf.Sin(Time.time * 6f);
        dot.localScale = Vector3.one * (dotSize * pulse);
    }

    private void Follow()
    {
        transform.position = target.position;

        if (cameraTransform == null && Camera.main != null)
            cameraTransform = Camera.main.transform;

        if (cameraTransform == null)
            return;

        // Chỉ xoay quanh trục đứng: vạch luôn thẳng đứng, mặt chữ và chấm hướng về người chơi.
        Vector3 toCamera = cameraTransform.position - transform.position;
        toCamera.y = 0f;
        if (toCamera.sqrMagnitude > 1e-6f)
            transform.rotation = Quaternion.LookRotation(-toCamera.normalized, Vector3.up);

        // Chấm quay thẳng về camera (kể cả nhìn từ trên xuống).
        dot.rotation = Quaternion.LookRotation(dot.position - cameraTransform.position, Vector3.up);
    }

    private void SetAlpha(float alpha)
    {
        if (line != null)
        {
            Color c = line.startColor;
            c.a = alpha;
            line.startColor = c;
            line.endColor = c;
        }

        if (dotMaterial != null)
        {
            Color c = dotMaterial.color;
            c.a = alpha;
            dotMaterial.color = c;
        }

        if (label != null)
            label.alpha = alpha;
    }

    private static Texture2D BuildCircleTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };

        float r = size * 0.5f;
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
                byte a = (byte)(Mathf.Clamp01(r - d) * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, a);
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply();
        return tex;
    }

    private void OnDestroy()
    {
        if (lineMaterial != null) Destroy(lineMaterial);
        if (dotMaterial != null) Destroy(dotMaterial);
        if (dotTexture != null) Destroy(dotTexture);
    }
}
