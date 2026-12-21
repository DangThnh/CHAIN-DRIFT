using UnityEngine;
using UnityEngine.UI;

// Speed line kiểu manga khi xe của MÌNH đang được gờ tăng tốc đẩy. Tự dựng Canvas và texture bằng code.
// Gắn lên MỘT object bất kỳ trong scene (ví dụ [MATCH_MANAGER]).
public class SpeedLinesOverlay : MonoBehaviour
{
    public Color lineColor = Color.white;
    [Range(0f, 1f)] public float maxAlpha = 0.6f;
    public float fadeInSpeed = 8f;
    public float fadeOutSpeed = 2.5f;
    public int rays = 44;
    [Range(0.2f, 1.1f)] public float innerRadiusMin = 0.50f;   // vùng giữa trong suốt (1 = chạm mép màn hình)
    [Range(0.2f, 1.2f)] public float innerRadiusMax = 0.78f;
    public int variants = 4;
    public int textureSize = 128;
    public float frameInterval = 0.06f;

    RawImage img;
    Texture2D[] tex;
    NetworkCarController mine;
    float blend, frameTimer, nextFind;
    int frame;

    void Awake()
    {
        GameObject cg = new GameObject("SpeedLinesCanvas");
        cg.transform.SetParent(transform, false);
        Canvas canvas = cg.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;

        GameObject ig = new GameObject("Lines");
        ig.transform.SetParent(cg.transform, false);
        img = ig.AddComponent<RawImage>();
        img.raycastTarget = false;
        RectTransform rt = img.rectTransform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;

        int v = Mathf.Max(2, variants);
        tex = new Texture2D[v];
        for (int i = 0; i < v; i++) tex[i] = Make(i);
        img.texture = tex[0];
        img.color = new Color(lineColor.r, lineColor.g, lineColor.b, 0f);
        img.enabled = false;
    }

    void OnDestroy()
    {
        if (tex != null) for (int i = 0; i < tex.Length; i++) if (tex[i] != null) Destroy(tex[i]);
    }

    void Update()
    {
        if (Time.unscaledTime >= nextFind)
        {
            nextFind = Time.unscaledTime + 0.25f;
            mine = null;
            var all = NetworkCarController.All;
            for (int i = 0; i < all.Count; i++)
            {
                var c = all[i];
                if (c != null && c.IsReady && c.HasInputAuthority) { mine = c; break; }
            }
        }
        bool boosting = mine != null && mine.IsReady && !mine.IsDead && mine.IsPadBoosting;
        blend = Mathf.MoveTowards(blend, boosting ? 1f : 0f, (boosting ? fadeInSpeed : fadeOutSpeed) * Time.deltaTime);
        if (blend <= 0.002f) { if (img.enabled) img.enabled = false; return; }
        if (!img.enabled) img.enabled = true;

        frameTimer -= Time.deltaTime;
        if (frameTimer <= 0f)
        {
            frameTimer = Mathf.Max(0.02f, frameInterval);
            frame = (frame + 1 + Random.Range(0, tex.Length - 1)) % tex.Length;
            img.texture = tex[frame];
            float s = Random.Range(1f, 1.08f);
            img.rectTransform.localScale = new Vector3(s, s, 1f);
        }
        Color c2 = lineColor;
        c2.a = maxAlpha * blend;
        img.color = c2;
    }

    Texture2D Make(int seed)
    {
        int N = Mathf.Clamp(textureSize, 32, 512);
        var t = new Texture2D(N, N, TextureFormat.RGBA32, false);
        t.filterMode = FilterMode.Point;
        t.wrapMode = TextureWrapMode.Clamp;
        var px = new Color32[N * N];
        var rnd = new System.Random(seed * 7717 + 13);
        int R = Mathf.Max(8, rays);
        float[] ang = new float[R], inner = new float[R], wid = new float[R];
        for (int i = 0; i < R; i++)
        {
            ang[i] = (i + (float)rnd.NextDouble() * 0.8f) / R * 2f * Mathf.PI;
            inner[i] = Mathf.Lerp(innerRadiusMin, Mathf.Max(innerRadiusMin, innerRadiusMax), (float)rnd.NextDouble());
            wid[i] = Mathf.Lerp(0.012f, 0.05f, (float)rnd.NextDouble());
        }
        const float rMax = 1.42f;
        float c = (N - 1) * 0.5f;
        var clear = new Color32(255, 255, 255, 0);
        var white = new Color32(255, 255, 255, 255);
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x - c) / c, dy = (y - c) / c;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Atan2(dy, dx);
                if (a < 0f) a += 2f * Mathf.PI;
                int sector = Mathf.Clamp(Mathf.FloorToInt(a / (2f * Mathf.PI) * R), 0, R - 1);
                bool on = false;
                for (int k = -1; k <= 1 && !on; k++)
                {
                    int i = (sector + k + R) % R;
                    if (r < inner[i]) continue;
                    float tt = Mathf.Clamp01((r - inner[i]) / (rMax - inner[i]));
                    float d = Mathf.Abs(a - ang[i]);
                    if (d > Mathf.PI) d = 2f * Mathf.PI - d;
                    if (d <= wid[i] * tt) on = true;
                }
                px[y * N + x] = on ? white : clear;
            }
        t.SetPixels32(px);
        t.Apply(false, true);
        return t;
    }
}