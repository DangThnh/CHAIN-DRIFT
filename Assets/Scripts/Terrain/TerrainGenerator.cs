using System.Collections.Generic;
using UnityEngine;

public enum TerrainMode { None, Hills, Lake }

[System.Serializable]
public class TerrainZone
{
    [Range(0f, 1f)] public float start = 0f;
    [Range(0f, 1f)] public float end = 1f;
    public TerrainMode left = TerrainMode.Hills;     // bên trái theo chiều chạy
    public TerrainMode right = TerrainMode.Lake;     // bên phải theo chiều chạy
}

// Máy sinh địa hình tự nhiên dọc track. Chuột phải vào tiêu đề component: "Generate Terrain", "Clear Terrain".
// Thứ tự sinh: Build Track, Generate Overpass, Generate City, Generate Terrain, Generate Chevrons.
// Object này nên đặt ở (0,0,0), xoay 0, scale 1.
public class TerrainGenerator : MonoBehaviour
{
    [Header("Đầu vào")]
    public TrackMeshBuilder track;
    public CityGenerator city;                  // để bỏ qua vùng thành phố và hòa nền vào thành phố (có thể để trống)
    public Material terrainMaterial;            // shader ChainDrift/Terrain
    public Material waterMaterial;              // để trống = dùng terrainMaterial
    public int seed = 777;

    [Header("Vùng (phần trăm chiều dài track)")]
    public TerrainZone[] zones = { new TerrainZone() };
    public bool skipCityZones = true;
    public float cityBlend = 120f;              // hòa nền vào thành phố trong khoảng này quanh ranh giới

    [Header("Chung")]
    public float naturalDrop = 3f;              // nền tự nhiên thấp hơn mặt đường chạy (m)
    public float bankWidth = 7f;                // taluy dốc từ mép đường xuống nền (m)
    public float sStep = 10f;
    public float chunkLength = 150f;
    public float curveMargin = 3f;
    public bool colorsToLinear = true;          // tắt nếu màu bị nhạt hoặc quá sáng
    public bool batchingStatic = true;

    [Header("Đồi núi (bên Hills)")]
    public float flatWidth = 22f;               // vai đường phẳng
    public float rampWidth = 90f;
    public float hillAmp = 24f;
    public float hillWave = 110f;
    public float rollAmp = 1.5f;
    public float mountainStart = 150f;
    public float mountainRamp = 220f;
    public float mountainAmp = 120f;
    public float mountainWave = 300f;
    public float hillMaxWidth = 460f;
    public float rockLine = 38f;                // cao hơn mặt nền bấy nhiêu thì thành đá
    public float snowLine = 80f;                // ... thì thành tuyết
    [Range(0f, 1f)] public float rockSlope = 0.72f;

    [Header("Hồ (bên Lake)")]
    public bool autoWaterLevel = true;
    public float waterLevel = 0f;               // dùng khi tắt autoWaterLevel
    public float lakeDepthBelow = 3.5f;         // mực nước thấp hơn điểm nền thấp nhất ven hồ
    public float grassStrip = 28f;              // thảm cỏ phẳng từ mép tường chắn tới đầu dốc bờ (m)
    public float shoreRunRatio = 3.5f;          // chiều dài dốc bờ = độ chênh cao x hệ số này
    public float minShoreRun = 25f;
    [Range(0f, 1f)] public float shoreNoise = 0.3f;
    public float bedWidth = 40f;
    public float bedDepth = 6f;
    public float lakeWidth = 1200f;             // bề rộng dải nước tính từ đầu dốc bờ
    public Transform lakeFillCenter;            // tùy chọn: tâm mặt nước lấp giữa hồ (đặt ở giữa hồ)
    public Vector2 lakeFillSize = new Vector2(3000f, 3000f);

    [Header("Cây")]
    public bool trees = true;
    public float treeSpacing = 9f;
    public float treeClear = 12f;               // cách mép taluy
    public float treeMaxU = 260f;
    public float forestWave = 140f;
    [Range(0f, 1f)] public float forestThreshold = 0.48f;
    [Range(0f, 0.3f)] public float scatterChance = 0.04f;
    public float treeMaxSlope = 0.55f;
    public float treeLine = 60f;
    [Range(0f, 1f)] public float lakeTreeChance = 0.15f;
    [Range(0f, 1f)] public float pineChance = 0.7f;
    public Vector2 treeHeight = new Vector2(5f, 11f);
    public int maxTreesPerChunk = 260;

    [Header("Cánh đồng")]
    public bool fields = true;
    public float fieldMinU = 14f;
    public float fieldMaxU = 150f;
    public Vector2 fieldCell = new Vector2(40f, 30f);
    [Range(0f, 1f)] public float fieldChance = 0.45f;
    public float fieldStripe = 5f;
    [Range(0f, 0.5f)] public float maxFieldSlope = 0.06f;

    [Header("Màu địa hình")]
    public Color cBank = new Color(0.30f, 0.55f, 0.25f);
    public Color cGrassDark = new Color(0.30f, 0.55f, 0.25f);
    public Color cGrassA = new Color(0.46f, 0.74f, 0.32f);
    public Color cGrassB = new Color(0.56f, 0.80f, 0.36f);
    public Color cRock = new Color(0.52f, 0.50f, 0.52f);
    public Color cRockDark = new Color(0.40f, 0.38f, 0.42f);
    public Color cSnow = new Color(0.96f, 0.98f, 1f);
    public Color cSand = new Color(0.93f, 0.85f, 0.62f);
    public Color cBed = new Color(0.20f, 0.32f, 0.45f);
    public Color[] crops =
    {
        new Color(0.72f, 0.84f, 0.30f), new Color(0.95f, 0.82f, 0.35f),
        new Color(0.55f, 0.80f, 0.35f), new Color(0.66f, 0.50f, 0.34f)
    };

    [Header("Màu cây")]
    public Color cTrunk = new Color(0.42f, 0.30f, 0.20f);
    public Color[] foliage =
    {
        new Color(0.16f, 0.42f, 0.24f), new Color(0.22f, 0.50f, 0.26f), new Color(0.30f, 0.58f, 0.28f)
    };

    [Header("Màu nước")]
    public Color cFoam = new Color(0.85f, 0.95f, 0.98f);
    public Color cShallow = new Color(0.45f, 0.80f, 0.88f);
    public Color cWaterMid = new Color(0.28f, 0.62f, 0.82f);
    public Color cDeep = new Color(0.16f, 0.40f, 0.68f);

    struct Ctx
    {
        public float s, w, G, edgeY, limit, shoreRun;
        public Vector3 P, T, N;
    }

    class MeshData
    {
        public List<Vector3> v = new List<Vector3>();
        public List<Color> c = new List<Color>();
        public List<int> t = new List<int>();

        public void Tri(Vector3 a, Vector3 b, Vector3 d, Color col, Vector3 outward)
        {
            if (Vector3.Dot(Vector3.Cross(b - a, d - a), outward) < 0f) { Vector3 x = b; b = d; d = x; }
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(d);
            c.Add(col); c.Add(col); c.Add(col);
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
        }

        public void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Color col, Vector3 outward)
        {
            Tri(p0, p1, p2, col, outward);
            Tri(p0, p2, p3, col, outward);
        }
    }

    List<Vector3> pts;
    float[] cum, radius, bank;
    Vector3[] tans;
    int[] turn;
    float total, wallOuter, sStepEff, waterY, offX, offY;
    bool hasLake;
    readonly List<Vector2> cityL = new List<Vector2>();
    readonly List<Vector2> cityR = new List<Vector2>();
    readonly List<float> hillU = new List<float>();
    Transform root;
    Dictionary<int, Transform> chunks;
    Dictionary<int, int> treeCount;
    long statTris;
    int statTrees, statChunks;
    const int ShoreSteps = 8;

    // ------------------------------------------------------------ chính
    [ContextMenu("Generate Terrain")]
    public void Generate()
    {
        if (track == null || track.waypointsParent == null) { Debug.LogError("[Terrain] Cần gán Track (TrackMeshBuilder)."); return; }
        if (terrainMaterial == null) { Debug.LogError("[Terrain] Cần gán Terrain Material (shader ChainDrift/Terrain)."); return; }
        if (zones == null || zones.Length == 0) { Debug.LogError("[Terrain] Chưa khai báo vùng."); return; }
        if (!BuildCache()) { Debug.LogError("[Terrain] Track quá ngắn hoặc chưa có waypoint."); return; }

        ClearTerrain();
        WarnIfTransformOffset();
        sStepEff = chunkLength / Mathf.Max(1, Mathf.RoundToInt(chunkLength / Mathf.Max(2f, sStep)));
        offX = 137.31f + (seed % 997) * 1.7f;
        offY = 291.77f + (seed % 991) * 2.3f;
        ReadCityZones();
        BuildHillColumns();
        ComputeWaterLevel();

        root = new GameObject("TerrainGenerated").transform;
        root.SetParent(transform, false);
        chunks = new Dictionary<int, Transform>();
        treeCount = new Dictionary<int, int>();
        var terr = new Dictionary<int, MeshData>();
        var water = new Dictionary<int, MeshData>();
        statTris = 0; statTrees = 0;

        for (int zi = 0; zi < zones.Length; zi++)
        {
            TerrainZone z = zones[zi];
            float zs = Mathf.Clamp01(z.start) * total, ze = Mathf.Clamp01(z.end) * total;
            if (ze - zs < 10f) continue;
            for (int sd = 0; sd < 2; sd++)
            {
                int side = sd == 0 ? -1 : 1;
                TerrainMode mode = side < 0 ? z.left : z.right;
                if (mode == TerrainMode.None) continue;
                if (mode == TerrainMode.Lake && !hasLake) continue;
                foreach (Vector2 iv in Intervals(zs, ze, side))
                {
                    if (iv.y - iv.x < sStepEff * 2f) continue;
                    BuildStrip(side, mode, iv.x, iv.y, terr);
                    if (mode == TerrainMode.Lake) BuildWater(side, iv.x, iv.y, water);
                    if (trees) PlaceTrees(side, mode, iv.x, iv.y, terr);
                }
            }
        }

        foreach (var kv in terr)
        {
            statTris += kv.Value.t.Count / 3;
            CreateMeshObject(Chunk(kv.Key >> 1), "Terrain_" + ((kv.Key & 1) == 1 ? "R" : "L"), kv.Value, terrainMaterial);
        }
        foreach (var kv in water)
        {
            statTris += kv.Value.t.Count / 3;
            CreateMeshObject(Chunk(kv.Key >> 1), "Water_" + ((kv.Key & 1) == 1 ? "R" : "L"), kv.Value, waterMaterial != null ? waterMaterial : terrainMaterial);
        }
        BuildLakeFill();

        statChunks = chunks.Count;
        Debug.Log("[Terrain] Đã sinh " + statChunks + " đoạn, khoảng " + statTris + " tam giác, " + statTrees + " cây. Mực nước "
                  + (hasLake ? waterY.ToString("0.0") : "(không có hồ)") + " m. Seed " + seed + ".");
    }

    [ContextMenu("Clear Terrain")]
    public void ClearTerrain()
    {
        Transform t = transform.Find("TerrainGenerated");
        if (t == null) return;
        foreach (MeshFilter mf in t.GetComponentsInChildren<MeshFilter>(true))
            if (mf.sharedMesh != null && mf.sharedMesh.name.StartsWith("TerrainGen_")) DestroyImmediate(mf.sharedMesh);
        DestroyImmediate(t.gameObject);
    }

    void WarnIfTransformOffset()
    {
        Transform t = transform;
        if (t.position.sqrMagnitude > 0.01f || t.rotation != Quaternion.identity || (t.lossyScale - Vector3.one).sqrMagnitude > 0.0001f)
            Debug.LogWarning("[Terrain] Object '" + name + "' không nằm ở (0,0,0) hoặc có xoay/scale. Hãy đặt Position 0,0,0, Rotation 0,0,0, Scale 1,1,1.");
    }

    // ------------------------------------------------------------ dữ liệu track
    bool BuildCache()
    {
        pts = track.SamplePath();
        int n = pts.Count;
        if (n < 3) return false;
        bank = track.ComputeBanks();
        if (bank.Length != n) bank = new float[n];
        cum = new float[n]; tans = new Vector3[n]; radius = new float[n]; turn = new int[n];
        for (int i = 1; i < n; i++) cum[i] = cum[i - 1] + Vector3.Distance(pts[i - 1], pts[i]);
        total = cum[n - 1];
        for (int i = 0; i < n; i++)
        {
            Vector3 t = pts[Mathf.Min(i + 1, n - 1)] - pts[Mathf.Max(i - 1, 0)];
            t.y = 0f;
            tans[i] = t.sqrMagnitude < 1e-6f ? Vector3.forward : t.normalized;
            radius[i] = float.MaxValue;
        }
        for (int i = 1; i < n - 1; i++)
        {
            Vector3 a = pts[i] - pts[i - 1], b = pts[i + 1] - pts[i];
            a.y = 0f; b.y = 0f;
            if (a.magnitude < 1e-4f || b.magnitude < 1e-4f) continue;
            Vector3 cr = Vector3.Cross(a, b);
            float ang = Mathf.Atan2(Mathf.Abs(cr.y), Vector3.Dot(a, b));
            if (ang < 1e-4f) continue;
            radius[i] = (a.magnitude + b.magnitude) * 0.5f / ang;
            turn[i] = cr.y > 0f ? 1 : -1;     // +1: cua phải, phía trong là bên phải
        }
        wallOuter = track.roadWidth * 0.5f + (track.buildWalls ? track.wallThickness : 0f);
        return true;
    }

    int IndexAt(float s)
    {
        s = Mathf.Clamp(s, 0f, total);
        int lo = 0, hi = pts.Count - 1;
        while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (cum[mid] <= s) lo = mid; else hi = mid; }
        return lo;
    }

    void Frame(float s, out Vector3 pos, out Vector3 tn)
    {
        s = Mathf.Clamp(s, 0f, total);
        int lo = IndexAt(s), hi = Mathf.Min(lo + 1, pts.Count - 1);
        float seg = cum[hi] - cum[lo];
        float u = seg > 1e-5f ? (s - cum[lo]) / seg : 0f;
        pos = Vector3.Lerp(pts[lo], pts[hi], u);
        tn = Vector3.Lerp(tans[lo], tans[hi], u);
        tn.y = 0f;
        tn = tn.sqrMagnitude < 1e-6f ? Vector3.forward : tn.normalized;
    }

    float BankAt(float s)
    {
        s = Mathf.Clamp(s, 0f, total);
        int lo = IndexAt(s), hi = Mathf.Min(lo + 1, pts.Count - 1);
        float seg = cum[hi] - cum[lo];
        float u = seg > 1e-5f ? (s - cum[lo]) / seg : 0f;
        return Mathf.Lerp(bank[lo], bank[hi], u);
    }

    // ------------------------------------------------------------ tiện ích nhiễu
    static float SS(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

    float Noise(float x, float y) { return Mathf.PerlinNoise(x + offX, y + offY); }
    float Fbm(float x, float y) { return 0.65f * Noise(x, y) + 0.35f * Noise(x * 2.1f + 17f, y * 2.1f + 31f); }
    float Ridged(float x, float y) { float r = 1f - Mathf.Abs(2f * Fbm(x, y) - 1f); return r * r; }

    static float Hash01(int a, int b, int c)
    {
        unchecked
        {
            uint h = (uint)a * 374761393u + (uint)b * 668265263u + (uint)c * 2246822519u;
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFFu) / 16777216f;
        }
    }

    // ------------------------------------------------------------ thành phố và hồ
    void ReadCityZones()
    {
        cityL.Clear(); cityR.Clear();
        if (city == null || !skipCityZones || city.zones == null) return;
        foreach (CityZone z in city.zones)
        {
            float zs = Mathf.Clamp01(z.start) * total, ze = Mathf.Clamp01(z.end) * total;
            if (z.left) cityL.Add(new Vector2(zs, ze));
            if (z.right) cityR.Add(new Vector2(zs, ze));
        }
    }

    float CityDropValue() { return city != null ? city.cityDrop : naturalDrop; }

    float CityInfl(int side, float s)
    {
        List<Vector2> list = side < 0 ? cityL : cityR;
        float infl = 0f;
        for (int i = 0; i < list.Count; i++)
        {
            Vector2 z = list[i];
            float d = s < z.x ? z.x - s : (s > z.y ? s - z.y : 0f);
            infl = Mathf.Max(infl, 1f - SS(d / Mathf.Max(1f, cityBlend)));
        }
        return infl;
    }

    List<Vector2> Intervals(float a, float b, int side)
    {
        var res = new List<Vector2> { new Vector2(a, b) };
        List<Vector2> cz = side < 0 ? cityL : cityR;
        for (int c = 0; c < cz.Count; c++)
        {
            float czs = cz[c].x, cze = cz[c].y;
            var next = new List<Vector2>();
            foreach (Vector2 iv in res)
            {
                if (cze <= iv.x || czs >= iv.y) { next.Add(iv); continue; }
                if (czs > iv.x) next.Add(new Vector2(iv.x, czs));
                if (cze < iv.y) next.Add(new Vector2(cze, iv.y));
            }
            res = next;
        }
        return res;
    }

    void ComputeWaterLevel()
    {
        float minG = float.MaxValue;
        hasLake = false;
        for (int zi = 0; zi < zones.Length; zi++)
        {
            TerrainZone z = zones[zi];
            float zs = Mathf.Clamp01(z.start) * total, ze = Mathf.Clamp01(z.end) * total;
            for (int sd = 0; sd < 2; sd++)
            {
                int side = sd == 0 ? -1 : 1;
                if ((side < 0 ? z.left : z.right) != TerrainMode.Lake) continue;
                foreach (Vector2 iv in Intervals(zs, ze, side))
                    for (float s = iv.x; s <= iv.y; s += 20f)
                    {
                        float w = 1f - CityInfl(side, s);
                        if (w < 0.5f) continue;
                        Vector3 P, T;
                        Frame(s, out P, out T);
                        float g = P.y - Mathf.Lerp(naturalDrop, CityDropValue(), 1f - w);
                        minG = Mathf.Min(minG, g);
                        hasLake = true;
                    }
            }
        }
        if (!hasLake) return;
        if (autoWaterLevel) waterY = minG - Mathf.Max(1f, lakeDepthBelow);
        else
        {
            waterY = Mathf.Min(waterLevel, minG - 1f);
            if (waterY < waterLevel - 0.01f)
                Debug.LogWarning("[Terrain] Mực nước " + waterLevel + " cao hơn nền ven hồ. Đã hạ xuống " + waterY.ToString("0.0") + " để nước không sát đường.");
        }
    }

    // ------------------------------------------------------------ khung hình học tại một vị trí dọc đường
    Ctx MakeCtx(int side, TerrainMode mode, float s)
    {
        Ctx c = new Ctx();
        Vector3 P, T;
        Frame(s, out P, out T);
        c.s = s; c.P = P; c.T = T;
        c.N = Vector3.Cross(Vector3.up, T) * side;
        c.w = 1f - CityInfl(side, s);
        float drop = Mathf.Lerp(naturalDrop, CityDropValue(), 1f - c.w);
        c.G = P.y - drop;
        float lat = side * wallOuter;
        c.edgeY = P.y + Mathf.Sin(BankAt(s) * Mathf.Deg2Rad) * lat - 0.3f;
        int idx = IndexAt(s);
        c.limit = turn[idx] == side ? Mathf.Max(0f, radius[idx] - curveMargin - wallOuter) : float.MaxValue;
        if (mode == TerrainMode.Lake)
        {
            float h = Mathf.Max(0.5f, c.G - waterY);
            c.shoreRun = Mathf.Max(minShoreRun, h * shoreRunRatio) * (1f + shoreNoise * (Noise(s / 90f, 3.3f) * 2f - 1f));
        }
        return c;
    }

    float Height(TerrainMode mode, Ctx c, float u)
    {
        if (u <= bankWidth) return Mathf.Lerp(c.edgeY, c.G, SS(u / Mathf.Max(0.1f, bankWidth)));
        float y;
        if (mode == TerrainMode.Lake)
        {
            if (u <= grassStrip) y = c.G;
            else
            {
                float k = (u - grassStrip) / Mathf.Max(1f, c.shoreRun);
                if (k <= 1f) y = Mathf.Lerp(c.G, waterY, 0.5f * (k + SS(k)));
                else y = waterY - bedDepth * SS((u - grassStrip - c.shoreRun) / Mathf.Max(1f, bedWidth));
            }
            return Mathf.Lerp(c.G, y, c.w);
        }
        float roll = (Noise(c.s / 70f, u / 70f) - 0.5f) * 2f * rollAmp * SS((u - bankWidth) / 20f);
        float ramp = SS((u - flatWidth) / Mathf.Max(1f, rampWidth));
        float hills = hillAmp * ramp * Fbm(c.s / hillWave, u / hillWave);
        float mt = mountainAmp * SS((u - mountainStart) / Mathf.Max(1f, mountainRamp)) * Ridged(c.s / mountainWave, u / mountainWave);
        float edge = 1f - SS((u - hillMaxWidth * 0.78f) / Mathf.Max(1f, hillMaxWidth * 0.22f));
        y = c.G + (roll + hills + mt * edge) * c.w;
        return y;
    }

    // ------------------------------------------------------------ cột (vị trí ngang) của lưới
    void BuildHillColumns()
    {
        hillU.Clear();
        hillU.Add(0f);
        hillU.Add(bankWidth);
        float cur = bankWidth;
        float maxU = Mathf.Max(bankWidth + 10f, hillMaxWidth);
        while (cur < maxU - 0.1f)
        {
            float st = cur < 40f ? 5f : cur < 100f ? 10f : cur < 220f ? 20f : 40f;
            cur = Mathf.Min(maxU, cur + st);
            hillU.Add(cur);
        }
    }

    float[] Columns(TerrainMode mode, Ctx c)
    {
        float[] a;
        if (mode == TerrainMode.Hills)
        {
            a = hillU.ToArray();
        }
        else
        {
            int ng = Mathf.Max(1, Mathf.CeilToInt((grassStrip - bankWidth) / 9f));
            a = new float[2 + ng + ShoreSteps + 2];
            a[0] = 0f; a[1] = bankWidth;
            int k = 2;
            for (int i = 1; i <= ng; i++) a[k++] = Mathf.Lerp(bankWidth, grassStrip, i / (float)ng);
            for (int i = 1; i <= ShoreSteps; i++) a[k++] = grassStrip + c.shoreRun * i / (float)ShoreSteps;
            for (int i = 1; i <= 2; i++) a[k++] = grassStrip + c.shoreRun + bedWidth * i / 2f;
        }
        for (int i = 0; i < a.Length; i++) a[i] = Mathf.Min(a[i], c.limit);
        return a;
    }

    List<float> RowList(float a, float b)
    {
        var rows = new List<float> { a };
        float s = Mathf.Ceil(a / sStepEff + 0.001f) * sStepEff;
        for (; s < b - 0.01f; s += sStepEff) if (s > a + 0.01f) rows.Add(s);
        rows.Add(b);
        return rows;
    }

    // ------------------------------------------------------------ mặt đất
    void BuildStrip(int side, TerrainMode mode, float a, float b, Dictionary<int, MeshData> terr)
    {
        List<float> rows = RowList(a, b);
        int n = rows.Count;
        if (n < 2) return;
        var ctxs = new Ctx[n];
        var us = new float[n][];
        var ps = new Vector3[n][];
        for (int i = 0; i < n; i++)
        {
            ctxs[i] = MakeCtx(side, mode, rows[i]);
            us[i] = Columns(mode, ctxs[i]);
            ps[i] = new Vector3[us[i].Length];
            for (int k = 0; k < us[i].Length; k++)
            {
                float u = us[i][k];
                Vector3 p = ctxs[i].P + ctxs[i].N * (wallOuter + u);
                p.y = Height(mode, ctxs[i], u);
                ps[i][k] = p;
            }
        }
        for (int i = 0; i < n - 1; i++)
        {
            int len = us[i].Length;
            if (us[i + 1].Length != len) continue;
            int ci = Mathf.FloorToInt(0.5f * (rows[i] + rows[i + 1]) / chunkLength);
            MeshData m = DataFor(terr, ci * 2 + (side > 0 ? 1 : 0));
            float G = 0.5f * (ctxs[i].G + ctxs[i + 1].G);
            for (int k = 0; k < len - 1; k++)
            {
                Vector3 A = ps[i][k], B = ps[i][k + 1], C = ps[i + 1][k + 1], D = ps[i + 1][k];
                Face(m, mode, A, B, C, rows[i], rows[i], rows[i + 1], us[i][k], us[i][k + 1], us[i + 1][k + 1], G);
                Face(m, mode, A, C, D, rows[i], rows[i + 1], rows[i + 1], us[i][k], us[i + 1][k + 1], us[i + 1][k], G);
            }
        }
    }

    void Face(MeshData m, TerrainMode mode, Vector3 a, Vector3 b, Vector3 c, float sa, float sb, float sc,
              float ua, float ub, float uc, float G)
    {
        Vector3 n = Vector3.Cross(b - a, c - a);
        if (n.sqrMagnitude < 1e-6f) return;
        n.Normalize();
        if (n.y < 0f) n = -n;
        float s = (sa + sb + sc) / 3f, u = (ua + ub + uc) / 3f, y = (a.y + b.y + c.y) / 3f;
        m.Tri(a, b, c, FaceColor(mode, s, u, y, G, n.y), Vector3.up);
    }

    Color Grass(float s, float u)
    {
        float n = Fbm(s / 80f, u / 80f);
        return n < 0.38f ? cGrassDark : (n < 0.62f ? cGrassA : cGrassB);
    }

    bool IsFieldCell(float s, float u)
    {
        if (!fields || u < fieldMinU || u > fieldMaxU) return false;
        int cs = Mathf.FloorToInt(s / Mathf.Max(4f, fieldCell.x)), cu = Mathf.FloorToInt(u / Mathf.Max(4f, fieldCell.y));
        return Hash01(cs, cu, seed) <= fieldChance;
    }

    Color FieldColor(float s, float u)
    {
        int cs = Mathf.FloorToInt(s / Mathf.Max(4f, fieldCell.x)), cu = Mathf.FloorToInt(u / Mathf.Max(4f, fieldCell.y));
        int crop = Mathf.Min(crops.Length - 1, Mathf.FloorToInt(Hash01(cs, cu, seed + 5) * crops.Length));
        float stripe = (Mathf.FloorToInt(u / Mathf.Max(1f, fieldStripe)) & 1) == 0 ? 1f : 0.86f;
        Color c = crops[crop] * stripe;
        c.a = 1f;
        return c;
    }

    Color FaceColor(TerrainMode mode, float s, float u, float y, float G, float ny)
    {
        if (u < bankWidth * 0.8f) return cBank;
        if (mode == TerrainMode.Lake)
        {
            if (y < waterY - 0.4f) return cBed;
            if (y < waterY + 1.8f) return cSand;
            return Grass(s, u);
        }
        float rel = y - G;
        float jitter = (Noise(s / 40f, u / 40f) - 0.5f) * 14f;
        if (rel > snowLine + jitter) return cSnow;
        if (rel > rockLine + jitter * 0.5f || ny < rockSlope) return Color.Lerp(cRock, cRockDark, Noise(s / 25f, u / 25f));
        if (ny > 1f - maxFieldSlope && IsFieldCell(s, u)) return FieldColor(s, u);
        return Grass(s, u);
    }

    // ------------------------------------------------------------ nước
    void BuildWater(int side, float a, float b, Dictionary<int, MeshData> water)
    {
        List<float> rows = RowList(a, b);
        int n = rows.Count;
        if (n < 2) return;
        const int cols = 5;
        var pp = new Vector3[n][];
        for (int i = 0; i < n; i++)
        {
            Ctx c = MakeCtx(side, TerrainMode.Lake, rows[i]);
            float far = Mathf.Min(grassStrip + lakeWidth, c.limit);
            float[] u = new float[cols];
            u[0] = grassStrip;
            u[1] = grassStrip + c.shoreRun + 12f;
            u[2] = grassStrip + c.shoreRun + 70f;
            u[3] = grassStrip + c.shoreRun + 220f;
            u[4] = grassStrip + lakeWidth;
            pp[i] = new Vector3[cols];
            for (int k = 0; k < cols; k++)
            {
                Vector3 p = c.P + c.N * (wallOuter + Mathf.Min(u[k], far));
                p.y = waterY - 0.05f;
                pp[i][k] = p;
            }
        }
        Color[] col = { cFoam, cShallow, cWaterMid, cDeep };
        for (int i = 0; i < n - 1; i++)
        {
            int ci = Mathf.FloorToInt(0.5f * (rows[i] + rows[i + 1]) / chunkLength);
            MeshData m = DataFor(water, ci * 2 + (side > 0 ? 1 : 0));
            for (int k = 0; k < cols - 1; k++)
                m.Quad(pp[i][k], pp[i][k + 1], pp[i + 1][k + 1], pp[i + 1][k], col[k], Vector3.up);
        }
    }

    void BuildLakeFill()
    {
        if (!hasLake || lakeFillCenter == null) return;
        Vector3 c = lakeFillCenter.position;
        float hx = lakeFillSize.x * 0.5f, hz = lakeFillSize.y * 0.5f, y = waterY - 0.12f;
        var m = new MeshData();
        m.Quad(new Vector3(c.x - hx, y, c.z - hz), new Vector3(c.x + hx, y, c.z - hz),
               new Vector3(c.x + hx, y, c.z + hz), new Vector3(c.x - hx, y, c.z + hz), cDeep, Vector3.up);
        CreateMeshObject(root, "LakeFill", m, waterMaterial != null ? waterMaterial : terrainMaterial);
        Debug.LogWarning("[Terrain] LakeFill phủ vùng " + lakeFillSize + " m quanh tâm đã chọn. Nếu nước tràn ra ngoài khu vực hồ, giảm kích thước.");
    }

    // ------------------------------------------------------------ cây
    void PlaceTrees(int side, TerrainMode mode, float a, float b, Dictionary<int, MeshData> terr)
    {
        float ts = Mathf.Max(3f, treeSpacing);
        int i0 = Mathf.CeilToInt(a / ts), i1 = Mathf.FloorToInt(b / ts);
        float uMin = Mathf.Max(bankWidth + treeClear, 6f);
        for (int isx = i0; isx <= i1; isx++)
        {
            float s = isx * ts;
            Ctx c = MakeCtx(side, mode, s);
            if (c.w < 0.3f) continue;
            float uMax = mode == TerrainMode.Hills ? Mathf.Min(treeMaxU, c.limit - 4f) : Mathf.Min(grassStrip - 4f, c.limit - 4f);
            if (uMax <= uMin) continue;
            int key = Mathf.FloorToInt(s / chunkLength) * 2 + (side > 0 ? 1 : 0);

            for (float u0 = uMin; u0 < uMax; u0 += ts)
            {
                int iu = Mathf.FloorToInt(u0 / ts);
                float h1 = Hash01(isx, iu, seed + 21), h2 = Hash01(isx, iu, seed + 22);
                float h3 = Hash01(isx, iu, seed + 23), h4 = Hash01(isx, iu, seed + 24), h5 = Hash01(isx, iu, seed + 25);
                float u = u0 + (h1 - 0.5f) * ts * 0.8f;
                float sOff = (h2 - 0.5f) * ts * 0.8f;
                if (u < uMin || u > uMax) continue;

                float chance;
                if (mode == TerrainMode.Lake) chance = lakeTreeChance;
                else
                {
                    float f = Fbm(s / forestWave + 31f, u / forestWave + 57f);
                    chance = f > forestThreshold ? Mathf.Lerp(0.55f, 0.95f, Mathf.InverseLerp(forestThreshold, 1f, f)) : scatterChance;
                }
                if (h3 > chance) continue;
                if (mode == TerrainMode.Hills && IsFieldCell(s, u)) continue;

                float y = Height(mode, c, u);
                float dy = (Height(mode, c, u + 2.5f) - Height(mode, c, u - 2.5f)) / 5f;
                if (Mathf.Abs(dy) > treeMaxSlope) continue;
                if (y - c.G > treeLine) continue;
                if (mode == TerrainMode.Lake && y < waterY + 2.2f) continue;

                int count;
                treeCount.TryGetValue(key, out count);
                if (count >= maxTreesPerChunk) continue;
                treeCount[key] = count + 1;

                Vector3 pos = c.P + c.N * (wallOuter + u) + c.T * sOff;
                pos.y = y;
                float h = Mathf.Lerp(treeHeight.x, treeHeight.y, h4);
                Color fol = foliage[Mathf.Min(foliage.Length - 1, Mathf.FloorToInt(h5 * foliage.Length))];
                MeshData m = DataFor(terr, key);
                if (h5 < pineChance) AddPine(m, pos, h, fol, h1 * 6.28f);
                else AddRound(m, pos, h, fol);
                statTrees++;
            }
        }
    }

    void AddTrunk(MeshData m, Vector3 p, float half, float height)
    {
        Vector3 up = Vector3.up * height;
        Vector3 a = p + new Vector3(-half, 0f, -half), b = p + new Vector3(half, 0f, -half);
        Vector3 c = p + new Vector3(half, 0f, half), d = p + new Vector3(-half, 0f, half);
        m.Quad(a, b, b + up, a + up, cTrunk, Vector3.back);
        m.Quad(b, c, c + up, b + up, cTrunk, Vector3.right);
        m.Quad(c, d, d + up, c + up, cTrunk, Vector3.forward);
        m.Quad(d, a, a + up, d + up, cTrunk, Vector3.left);
    }

    void AddPine(MeshData m, Vector3 p, float h, Color fol, float rot)
    {
        float trunkH = h * 0.28f;
        AddTrunk(m, p + Vector3.down * 0.2f, Mathf.Max(0.25f, h * 0.04f), trunkH + 0.2f);
        const int sides = 5;
        for (int L = 0; L < 3; L++)
        {
            float baseY = p.y + trunkH + L * h * 0.22f;
            float topY = baseY + h * (0.42f - 0.04f * L);
            float r = h * 0.30f * (1f - 0.25f * L);
            Vector3 apex = new Vector3(p.x, topY, p.z);
            Vector3 axis = new Vector3(p.x, (baseY + topY) * 0.5f, p.z);
            Color cc = Color.Lerp(fol, Color.white, 0.06f * L);
            for (int k = 0; k < sides; k++)
            {
                float a0 = rot + k * 6.2832f / sides, a1 = rot + (k + 1) * 6.2832f / sides;
                Vector3 b0 = new Vector3(p.x + Mathf.Cos(a0) * r, baseY, p.z + Mathf.Sin(a0) * r);
                Vector3 b1 = new Vector3(p.x + Mathf.Cos(a1) * r, baseY, p.z + Mathf.Sin(a1) * r);
                m.Tri(b0, b1, apex, cc, (b0 + b1 + apex) / 3f - axis);
            }
        }
    }

    void AddRound(MeshData m, Vector3 p, float h, Color fol)
    {
        float trunkH = h * 0.35f;
        AddTrunk(m, p + Vector3.down * 0.2f, Mathf.Max(0.25f, h * 0.045f), trunkH + 0.2f);
        float r = h * 0.32f;
        Vector3 ctr = new Vector3(p.x, p.y + trunkH + r * 0.9f, p.z);
        Vector3 top = ctr + Vector3.up * r * 1.2f, bot = ctr - Vector3.up * r * 0.8f;
        Vector3[] e =
        {
            ctr + new Vector3(r, 0f, 0f), ctr + new Vector3(0f, 0f, r),
            ctr + new Vector3(-r, 0f, 0f), ctr + new Vector3(0f, 0f, -r)
        };
        for (int k = 0; k < 4; k++)
        {
            Vector3 e0 = e[k], e1 = e[(k + 1) % 4];
            m.Tri(top, e0, e1, fol, (top + e0 + e1) / 3f - ctr);
            m.Tri(bot, e1, e0, Color.Lerp(fol, Color.black, 0.15f), (bot + e0 + e1) / 3f - ctr);
        }
    }

    // ------------------------------------------------------------ mesh và đoạn
    MeshData DataFor(Dictionary<int, MeshData> d, int key)
    {
        MeshData m;
        if (!d.TryGetValue(key, out m)) { m = new MeshData(); d[key] = m; }
        return m;
    }

    Transform Chunk(int ci)
    {
        Transform t;
        if (chunks.TryGetValue(ci, out t)) return t;
        GameObject go = new GameObject("TerrainChunk_" + ci);
        go.transform.SetParent(root, false);
        TerrainChunk tc = go.AddComponent<TerrainChunk>();
        tc.startDist = ci * chunkLength;
        tc.endDist = (ci + 1) * chunkLength;
        chunks[ci] = go.transform;
        return go.transform;
    }

    void CreateMeshObject(Transform parent, string name, MeshData d, Material mat)
    {
        if (d.v.Count == 0) return;
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        Vector3[] local = new Vector3[d.v.Count];
        Color[] cols = new Color[d.c.Count];
        for (int i = 0; i < local.Length; i++)
        {
            local[i] = transform.InverseTransformPoint(d.v[i]);
            cols[i] = colorsToLinear ? d.c[i].linear : d.c[i];
        }
        Mesh mesh = new Mesh { name = "TerrainGen_" + name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.vertices = local;
        mesh.colors = cols;
        mesh.triangles = d.t.ToArray();
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
#if UNITY_EDITOR
        if (batchingStatic) UnityEditor.GameObjectUtility.SetStaticEditorFlags(go, UnityEditor.StaticEditorFlags.BatchingStatic);
#endif
    }
}