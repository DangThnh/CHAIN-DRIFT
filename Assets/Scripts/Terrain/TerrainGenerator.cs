using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

public enum TerrainMode { None, Hills, Lake }

[System.Serializable]
public class TerrainZone
{
    [Range(0f, 1f)] public float start = 0f;
    [Range(0f, 1f)] public float end = 1f;
    public TerrainMode left = TerrainMode.Hills;     // bên trái theo chiều chạy
    public TerrainMode right = TerrainMode.Lake;     // bên phải theo chiều chạy
}

// Máy sinh địa hình tự nhiên (v2): LƯỚI THEO TRỤC THẾ GIỚI, độ cao tính từ điểm gần nhất trên đường đua.
// Chuột phải vào tiêu đề component: "Generate Terrain", "Clear Terrain".
// Thứ tự sinh: Build Track, Generate Overpass, Generate City, Generate Terrain, Generate Chevrons.
// Object này nên đặt ở (0,0,0), xoay 0, scale 1.
public class TerrainGenerator : MonoBehaviour
{
    [Header("Đầu vào")]
    public TrackMeshBuilder track;
    public CityGenerator city;
    public Material terrainMaterial;            // shader ChainDrift/Terrain
    public Material waterMaterial;              // để trống = dùng terrainMaterial
    public int seed = 777;

    [Header("Vùng (phần trăm chiều dài track)")]
    public TerrainZone[] zones = { new TerrainZone() };
    public bool skipCityZones = true;           // vùng thành phố: tắt địa hình sát đường, giữ núi xa phía sau
    public float cityBlend = 300f;              // hòa dần từ nền thành phố sang địa hình tự nhiên
    public float cityTerrainStart = 190f;       // trong vùng thành phố: địa hình chỉ bắt đầu từ khoảng cách này (m) tính từ mép tường chắn
    [Range(0f, 1.5f)] public float cityMountainFactor = 0.8f;   // núi xa phía sau thành phố

    [Header("Lưới địa hình")]
    public float gridCell = 12f;                // kích thước ô lưới (m). Lớn hơn = nhẹ hơn
    public int tileCells = 12;                  // số ô mỗi cạnh một tile
    public int waterCellMul = 2;                // ô nước lớn gấp bao nhiêu lần ô đất (phải chia hết tileCells)
    public float heightBlend = 24f;             // trộn độ cao nền từ các đoạn đường lân cận (m), làm mượt chỗ cua gắt
    public float seamSink = 0.08f;              // hạ lưới dưới taluy để không z-fight
    public bool saveMeshesAsAssets = true;      // lưu mesh vào Assets/Art/TerrainMeshes thay vì nhúng vào scene
    public bool colorsToLinear = true;
    public bool batchingStatic = true;

    [Header("Chung")]
    public float naturalDrop = 3f;
    public float bankWidth = 7f;
    public float sStep = 8f;
    public float curveMargin = 3f;

    [Header("Đồi núi (bên Hills)")]
    public float flatWidth = 22f;
    public float rampWidth = 90f;
    public float hillAmp = 24f;
    public float hillWave = 110f;
    public float rollAmp = 1.5f;
    public float mountainStart = 150f;
    public float mountainRamp = 220f;
    public float mountainAmp = 120f;
    public float mountainWave = 300f;
    public float hillMaxWidth = 460f;
    public float rockLine = 38f;
    public float snowLine = 80f;
    [Range(0f, 1f)] public float rockSlope = 0.72f;

    [Header("Hồ (bên Lake)")]
    public bool autoWaterLevel = true;
    public float waterLevel = 0f;
    public float lakeDepthBelow = 3.5f;
    public float grassStrip = 28f;
    public float shoreRunRatio = 3.5f;
    public float minShoreRun = 25f;
    [Range(0f, 1f)] public float shoreNoise = 0.3f;
    public float bedWidth = 40f;
    public float bedDepth = 6f;
    public float lakeWidth = 280f;              // bề rộng dải nước tính từ đầu dốc bờ (lưới nước)
    public Transform lakeFillCenter;            // tùy chọn: tâm mặt nước lấp xa phía ngoài hồ
    public Vector2 lakeFillSize = new Vector2(3000f, 3000f);

    [Header("Cây")]
    public bool trees = true;
    public float treeSpacing = 9f;
    public float treeClear = 12f;
    public float treeMaxU = 260f;
    public float forestWave = 140f;
    [Range(0f, 1f)] public float forestThreshold = 0.48f;
    [Range(0f, 0.3f)] public float scatterChance = 0.04f;
    public float treeMaxSlope = 0.55f;
    public float treeLine = 60f;
    [Range(0f, 1f)] public float lakeTreeChance = 0.15f;
    [Range(0f, 1f)] public float pineChance = 0.7f;
    public Vector2 treeHeight = new Vector2(5f, 11f);
    public int maxTreesPerChunk = 90;           // tối đa cây mỗi tile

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

    // ------------------------------------------------------------ kiểu dữ liệu
    struct Info
    {
        public bool inCity;
        public int side;
        public float d, u, s, Gnat, Gcity, w, edgeY;
        public TerrainMode mode;
    }

    class Seg { public float ax, az, ux, uz, len, ya, yb, sa, sb, ka, kb; }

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

    class TileData
    {
        public int tx, tz;
        public MeshData terr = new MeshData(), treesM = new MeshData(), water = new MeshData();
    }

    const float HC = 64f;                       // ô băm không gian
    const string MeshFolder = "Assets/Art/TerrainMeshes";

    List<Vector3> pts;
    float[] cum, radius, bank;
    Vector3[] tans;
    int[] turn;
    float total, wallOuter, waterY, offX, offY, maxBand, tileSize;
    int wm;
    bool hasLake;
    Seg[] segs;
    int[] stamp;
    int curStamp;
    Dictionary<long, List<int>> hash;
    readonly List<Vector2> cityL = new List<Vector2>();
    readonly List<Vector2> cityR = new List<Vector2>();
    Transform root;
    Dictionary<long, TileData> tiles;
    long statTris;
    int statTrees;

    // trạng thái tạm của Query
    float qBest, qT, qD, accY, accW, accNat;
    int qSeg, qSide;

    // ------------------------------------------------------------ chính
    [ContextMenu("Generate Terrain")]
    public void Generate()
    {
        if (track == null || track.waypointsParent == null) { Debug.LogError("[Terrain] Cần gán Track (TrackMeshBuilder)."); return; }
        if (terrainMaterial == null) { Debug.LogError("[Terrain] Cần gán Terrain Material (shader ChainDrift/Terrain)."); return; }
        if (zones == null || zones.Length == 0) { Debug.LogError("[Terrain] Chưa khai báo vùng."); return; }
        if (!BuildCache()) { Debug.LogError("[Terrain] Track quá ngắn hoặc chưa có waypoint."); return; }

        float t0 = Time.realtimeSinceStartup;
        ClearTerrain();
        WarnIfTransformOffset();
        offX = 137.31f + (seed % 997) * 1.7f;
        offY = 291.77f + (seed % 991) * 2.3f;
        ReadCityZones();
        ComputeWaterLevel();
        BuildSegments();

        float cs = Mathf.Max(2f, gridCell);
        int nC = Mathf.Max(2, tileCells);
        wm = Mathf.Max(1, waterCellMul);
        if (nC % wm != 0) { wm = 1; Debug.LogWarning("[Terrain] Water Cell Mul phải chia hết Tile Cells. Đã đặt về 1."); }
        maxBand = Mathf.Max(hillMaxWidth, grassStrip + lakeWidth) + wallOuter + 2f * cs;
        tileSize = nC * cs;

        root = new GameObject("TerrainGenerated").transform;
        root.SetParent(transform, false);
        tiles = new Dictionary<long, TileData>();
        statTris = 0; statTrees = 0;

        BuildRibbons();
        List<Vector2Int> list = MarkTiles();
        bool cancelled = false;
#if UNITY_EDITOR
        try
        {
#endif
            for (int i = 0; i < list.Count; i++)
            {
#if UNITY_EDITOR
                if (i % 8 == 0 && EditorUtility.DisplayCancelableProgressBar("Sinh địa hình", i + " / " + list.Count + " tile", i / (float)list.Count))
                { cancelled = true; break; }
#endif
                BuildTile(list[i].x, list[i].y);
            }
#if UNITY_EDITOR
        }
        finally { EditorUtility.ClearProgressBar(); }
#endif
        if (cancelled) { Debug.LogWarning("[Terrain] Đã hủy. Chạy Clear Terrain trước khi sinh lại."); return; }

        int objs = CreateObjects();
        BuildLakeFill();
        Debug.Log("[Terrain] Đã sinh " + objs + " tile, khoảng " + statTris + " tam giác, " + statTrees + " cây, trong "
                  + (Time.realtimeSinceStartup - t0).ToString("0.0") + " s. Mực nước "
                  + (hasLake ? waterY.ToString("0.0") : "(không có hồ)") + " m. Seed " + seed + ".");
    }

    [ContextMenu("Clear Terrain")]
    public void ClearTerrain()
    {
        Transform t = transform.Find("TerrainGenerated");
        if (t != null)
        {
            foreach (MeshFilter mf in t.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh != null && !IsAssetMesh(mf.sharedMesh)) DestroyImmediate(mf.sharedMesh);
            DestroyImmediate(t.gameObject);
        }
#if UNITY_EDITOR
        if (AssetDatabase.IsValidFolder(MeshFolder)) { AssetDatabase.DeleteAsset(MeshFolder); AssetDatabase.Refresh(); }
#endif
    }

    static bool IsAssetMesh(Mesh m)
    {
#if UNITY_EDITOR
        return AssetDatabase.Contains(m);
#else
        return false;
#endif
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

    void FrameAt(float s, out Vector3 pos, out Vector3 tn)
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

    float YAt(float s)
    {
        Vector3 p, t;
        FrameAt(s, out p, out t);
        return p.y;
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

    TerrainMode ModeAt(int side, float s)
    {
        TerrainMode m = TerrainMode.None;
        for (int i = 0; i < zones.Length; i++)
        {
            TerrainZone z = zones[i];
            float zs = Mathf.Clamp01(z.start) * total, ze = Mathf.Clamp01(z.end) * total;
            if (s >= zs && s <= ze) m = side < 0 ? z.left : z.right;
        }
        return m;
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
                for (float s = zs; s <= ze; s += 20f)
                {
                    float infl = CityInfl(side, s);
                    if (infl > 0.5f) continue;
                    float g = YAt(s) - Mathf.Lerp(naturalDrop, CityDropValue(), infl);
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
                Debug.LogWarning("[Terrain] Mực nước " + waterLevel + " cao hơn nền ven hồ. Đã hạ xuống " + waterY.ToString("0.0") + " m để nước không sát đường.");
        }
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

    static long CellKey(int a, int b) { return (((long)a) << 32) | (uint)b; }

    // ------------------------------------------------------------ truy vấn điểm gần nhất trên đường đua
    void BuildSegments()
    {
        int n = pts.Count;
        int k = Mathf.Max(1, Mathf.RoundToInt(12f / Mathf.Max(0.5f, track.sampleSpacing)));
        var idx = new List<int>();
        for (int i = 0; i < n; i += k) idx.Add(i);
        if (idx[idx.Count - 1] != n - 1) idx.Add(n - 1);
        var list = new List<Seg>();
        for (int a = 0; a < idx.Count - 1; a++)
        {
            int i0 = idx[a], i1 = idx[a + 1];
            float dx = pts[i1].x - pts[i0].x, dz = pts[i1].z - pts[i0].z;
            float len = Mathf.Sqrt(dx * dx + dz * dz);
            if (len < 0.05f) continue;
            list.Add(new Seg
            {
                ax = pts[i0].x,
                az = pts[i0].z,
                ux = dx / len,
                uz = dz / len,
                len = len,
                ya = pts[i0].y,
                yb = pts[i1].y,
                sa = cum[i0],
                sb = cum[i1],
                ka = bank[i0],
                kb = bank[i1]
            });
        }
        segs = list.ToArray();
        stamp = new int[segs.Length];
        curStamp = 0;
        hash = new Dictionary<long, List<int>>();
        for (int i = 0; i < segs.Length; i++)
        {
            Seg g = segs[i];
            float bx = g.ax + g.ux * g.len, bz = g.az + g.uz * g.len;
            int x0 = Mathf.FloorToInt(Mathf.Min(g.ax, bx) / HC), x1 = Mathf.FloorToInt(Mathf.Max(g.ax, bx) / HC);
            int z0 = Mathf.FloorToInt(Mathf.Min(g.az, bz) / HC), z1 = Mathf.FloorToInt(Mathf.Max(g.az, bz) / HC);
            for (int cx = x0; cx <= x1; cx++)
                for (int cz = z0; cz <= z1; cz++)
                {
                    long key = CellKey(cx, cz);
                    List<int> l;
                    if (!hash.TryGetValue(key, out l)) { l = new List<int>(); hash[key] = l; }
                    l.Add(i);
                }
        }
    }

    void ScanRing(int cx, int cz, int r, float x, float z, bool pass2)
    {
        for (int dz = -r; dz <= r; dz++)
        {
            bool edgeRow = dz == -r || dz == r;
            int step = (edgeRow || r == 0) ? 1 : 2 * r;
            for (int dx = -r; dx <= r; dx += step)
            {
                List<int> list;
                if (!hash.TryGetValue(CellKey(cx + dx, cz + dz), out list)) continue;
                for (int k = 0; k < list.Count; k++)
                {
                    int si = list[k];
                    if (stamp[si] == curStamp) continue;
                    stamp[si] = curStamp;
                    Seg g = segs[si];
                    float t = Mathf.Clamp01(((x - g.ax) * g.ux + (z - g.az) * g.uz) / g.len);
                    float qx = g.ax + g.ux * g.len * t - x, qz = g.az + g.uz * g.len * t - z;
                    float d2 = qx * qx + qz * qz;
                    if (!pass2)
                    {
                        if (d2 < qBest) { qBest = d2; qSeg = si; qT = t; }
                    }
                    else
                    {
                        float dist = Mathf.Sqrt(d2);
                        if (dist > qD + heightBlend) continue;
                        float wg = 1f - (dist - qD) / heightBlend;
                        float wt = wg * wg;
                        float sj = Mathf.Lerp(g.sa, g.sb, t);
                        accY += wt * Mathf.Lerp(g.ya, g.yb, t);
                        accW += wt;
                        accNat += wt * (1f - CityInfl(qSide, sj));
                    }
                }
            }
        }
    }

    bool Query(float x, float z, out Info I) { return Query(x, z, maxBand, out I); }

    bool Query(float x, float z, float limit, out Info I)
    {
        I = default(Info);
        if (segs == null || segs.Length == 0) return false;
        int cx = Mathf.FloorToInt(x / HC), cz = Mathf.FloorToInt(z / HC);
        int maxR = Mathf.CeilToInt(limit / HC) + 1;
        qBest = float.MaxValue; qSeg = -1; qT = 0f;
        curStamp++;
        int rUsed = 0;
        for (int r = 0; r <= maxR; r++)
        {
            if (r >= 1)
            {
                float lim = (r - 1) * HC;
                if (qSeg < 0) { if (lim > limit) break; }
                else if (lim >= Mathf.Sqrt(qBest) + heightBlend) break;
            }
            rUsed = r;
            ScanRing(cx, cz, r, x, z, false);
        }
        if (qSeg < 0) return false;
        float d = Mathf.Sqrt(qBest);
        if (d > limit) return false;

        Seg g = segs[qSeg];
        float t = qT;
        float s = Mathf.Lerp(g.sa, g.sb, t);
        float ny = Mathf.Lerp(g.ya, g.yb, t);
        float bk = Mathf.Lerp(g.ka, g.kb, t);
        float nx = g.ax + g.ux * g.len * t, nz = g.az + g.uz * g.len * t;
        float lat = (x - nx) * g.uz - (z - nz) * g.ux;
        int side = lat >= 0f ? 1 : -1;

        float infl = CityInfl(side, s);
        float ySum = ny, wSum = 1f, natW = 1f - infl;
        if (heightBlend > 0.5f)
        {
            qD = d; qSide = side; accY = 0f; accW = 0f; accNat = 0f;
            curStamp++;
            for (int r = 0; r <= rUsed; r++) ScanRing(cx, cz, r, x, z, true);
            if (accW > 1e-5f) { ySum = accY; wSum = accW; natW = accNat; }
        }
        float gy = ySum / wSum;
        I.side = side; I.d = d; I.u = d - wallOuter; I.s = s;
        I.Gnat = gy - naturalDrop;
        I.Gcity = gy - CityDropValue();
        I.w = Mathf.Clamp01(natW / wSum);
        I.edgeY = ny + Mathf.Sin(bk * Mathf.Deg2Rad) * side * wallOuter - 0.3f;
        I.inCity = infl >= 0.999f;
        I.mode = ModeAt(side, s);
        return true;
    }

    // ------------------------------------------------------------ độ cao
    float MountainFade(float u) { return 1f - SS((u - hillMaxWidth * 0.78f) / Mathf.Max(1f, hillMaxWidth * 0.22f)); }

    float ShoreRun(in Info I, float x, float z)
    {
        float run = Mathf.Max(minShoreRun, Mathf.Max(0.5f, I.Gnat - waterY) * shoreRunRatio);
        return run * (1f + shoreNoise * (Noise(x / 90f, z / 90f) * 2f - 1f));
    }

    float NaturalAbove(in Info I, float x, float z, float u)
    {
        if (I.mode == TerrainMode.Lake && hasLake)
        {
            if (u <= grassStrip) return I.Gnat;
            float run = Mathf.Max(1f, ShoreRun(I, x, z));
            float k = (u - grassStrip) / run;
            if (k <= 1f) return Mathf.Lerp(I.Gnat, waterY, 0.5f * (k + SS(k)));
            return waterY - bedDepth * SS((u - grassStrip - run) / Mathf.Max(1f, bedWidth));
        }
        float roll = (Noise(x / 70f, z / 70f) - 0.5f) * 2f * rollAmp * SS((u - bankWidth) / 20f);
        float ramp = SS((u - flatWidth) / Mathf.Max(1f, rampWidth));
        float hills = hillAmp * ramp * Fbm(x / hillWave, z / hillWave);
        float mt = mountainAmp * SS((u - mountainStart) / Mathf.Max(1f, mountainRamp)) * Ridged(x / mountainWave, z / mountainWave)
                   * MountainFade(u) * I.w;
        return I.Gnat + roll + hills + mt;
    }

    float Total(in Info I, float x, float z)
    {
        float u = Mathf.Max(0f, I.u);
        float gCity = I.Gcity - 0.12f;
        if (u <= bankWidth)
        {
            float ground = Mathf.Lerp(gCity, I.Gnat, I.w);
            return Mathf.Lerp(I.edgeY, ground, SS(u / Mathf.Max(0.1f, bankWidth)));
        }
        float mtCity = mountainAmp * cityMountainFactor * SS((u - cityTerrainStart) / Mathf.Max(1f, mountainRamp))
                       * Ridged(x / mountainWave, z / mountainWave) * MountainFade(u);
        float yCity = gCity + mtCity;
        if (I.w <= 0.001f) return yCity;
        return Mathf.Lerp(yCity, NaturalAbove(I, x, z, u), I.w);
    }

    // Lưới: vùng taluy được lấp bằng dải riêng, nên hạ lưới xuống một chút ở đó
    float GridH(in Info I, float x, float z)
    {
        if (I.u < bankWidth)
        {
            float ground = Mathf.Lerp(I.Gcity - 0.12f, I.Gnat, I.w);
            return Mathf.Min(ground, I.edgeY) - seamSink;
        }
        return Total(I, x, z);
    }

    // ------------------------------------------------------------ màu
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
        if (mode == TerrainMode.Lake && hasLake)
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

    // ------------------------------------------------------------ tile
    TileData GetTile(int tx, int tz)
    {
        long key = CellKey(tx, tz);
        TileData td;
        if (!tiles.TryGetValue(key, out td)) { td = new TileData { tx = tx, tz = tz }; tiles[key] = td; }
        return td;
    }

    TileData TileAtWorld(float x, float z)
    {
        return GetTile(Mathf.FloorToInt(x / tileSize), Mathf.FloorToInt(z / tileSize));
    }

    List<Vector2Int> MarkTiles()
    {
        var set = new HashSet<long>();
        var list = new List<Vector2Int>();
        for (int i = 0; i < segs.Length; i++)
        {
            Seg g = segs[i];
            int tx0 = Mathf.FloorToInt((g.ax - maxBand) / tileSize), tx1 = Mathf.FloorToInt((g.ax + maxBand) / tileSize);
            int tz0 = Mathf.FloorToInt((g.az - maxBand) / tileSize), tz1 = Mathf.FloorToInt((g.az + maxBand) / tileSize);
            for (int tx = tx0; tx <= tx1; tx++)
                for (int tz = tz0; tz <= tz1; tz++)
                    if (set.Add(CellKey(tx, tz))) list.Add(new Vector2Int(tx, tz));
        }
        return list;
    }

    void BuildTile(int tx, int tz)
    {
        int n = Mathf.Max(2, tileCells);
        float cs = Mathf.Max(2f, gridCell);
        float x0 = tx * tileSize, z0 = tz * tileSize;

        Info c;
        if (!Query(x0 + tileSize * 0.5f, z0 + tileSize * 0.5f, maxBand + tileSize * 0.75f, out c)) return;

        TileData td = GetTile(tx, tz);
        int vn = n + 1;
        Info[] inf = new Info[vn * vn];
        float[] hv = new float[vn * vn];
        bool[] ok = new bool[vn * vn];
        for (int iz = 0; iz < vn; iz++)
            for (int ix = 0; ix < vn; ix++)
            {
                int k = iz * vn + ix;
                float x = x0 + ix * cs, z = z0 + iz * cs;
                ok[k] = Query(x, z, out inf[k]);
                hv[k] = ok[k] ? GridH(inf[k], x, z) : 0f;
            }

        float cityCut = cityTerrainStart - 8f;
        for (int iz = 0; iz < n; iz++)
            for (int ix = 0; ix < n; ix++)
            {
                int a = iz * vn + ix, b = a + 1, cc = a + vn, d = cc + 1;
                if (!(ok[a] && ok[b] && ok[cc] && ok[d])) continue;
                if (inf[a].u < bankWidth && inf[b].u < bankWidth && inf[cc].u < bankWidth && inf[d].u < bankWidth) continue;
                int none = (inf[a].mode == TerrainMode.None ? 1 : 0) + (inf[b].mode == TerrainMode.None ? 1 : 0)
                         + (inf[cc].mode == TerrainMode.None ? 1 : 0) + (inf[d].mode == TerrainMode.None ? 1 : 0);
                if (none > 1) continue;
                if (inf[a].inCity && inf[b].inCity && inf[cc].inCity && inf[d].inCity
                    && inf[a].u < cityCut && inf[b].u < cityCut && inf[cc].u < cityCut && inf[d].u < cityCut) continue;
                if (hasLake && inf[a].mode == TerrainMode.Lake && inf[b].mode == TerrainMode.Lake && inf[cc].mode == TerrainMode.Lake
                    && inf[d].mode == TerrainMode.Lake
                    && hv[a] < waterY - 1.5f && hv[b] < waterY - 1.5f && hv[cc] < waterY - 1.5f && hv[d] < waterY - 1.5f) continue;

                Vector3 pa = new Vector3(x0 + ix * cs, hv[a], z0 + iz * cs);
                Vector3 pb = new Vector3(x0 + (ix + 1) * cs, hv[b], z0 + iz * cs);
                Vector3 pc = new Vector3(x0 + ix * cs, hv[cc], z0 + (iz + 1) * cs);
                Vector3 pd = new Vector3(x0 + (ix + 1) * cs, hv[d], z0 + (iz + 1) * cs);
                if (((ix + iz) & 1) == 0)
                {
                    EmitTri(td.terr, pa, pc, pd, inf[a], inf[cc], inf[d]);
                    EmitTri(td.terr, pa, pd, pb, inf[a], inf[d], inf[b]);
                }
                else
                {
                    EmitTri(td.terr, pa, pc, pb, inf[a], inf[cc], inf[b]);
                    EmitTri(td.terr, pb, pc, pd, inf[b], inf[cc], inf[d]);
                }
            }

        if (hasLake) BuildWater(td, x0, z0, cs, n);
        if (trees) BuildTrees(td, x0, z0);
    }

    void EmitTri(MeshData m, Vector3 a, Vector3 b, Vector3 c, in Info ia, in Info ib, in Info ic)
    {
        Vector3 nrm = Vector3.Cross(b - a, c - a);
        if (nrm.sqrMagnitude < 1e-8f) return;
        nrm.Normalize();
        if (nrm.y < 0f) nrm = -nrm;
        float u = (ia.u + ib.u + ic.u) / 3f, s = (ia.s + ib.s + ic.s) / 3f, G = (ia.Gnat + ib.Gnat + ic.Gnat) / 3f;
        float y = (a.y + b.y + c.y) / 3f;
        TerrainMode mode = ia.mode != TerrainMode.None ? ia.mode : (ib.mode != TerrainMode.None ? ib.mode : ic.mode);
        m.Tri(a, b, c, FaceColor(mode, s, u, y, G, nrm.y), Vector3.up);
        statTris++;
    }

    // ------------------------------------------------------------ taluy dọc đường (dải hẹp, chính xác sát mép tường chắn)
    void BuildRibbons()
    {
        float step = Mathf.Max(4f, sStep);
        for (int zi = 0; zi < zones.Length; zi++)
        {
            TerrainZone z = zones[zi];
            float zs = Mathf.Clamp01(z.start) * total, ze = Mathf.Clamp01(z.end) * total;
            for (int sd = 0; sd < 2; sd++)
            {
                int side = sd == 0 ? -1 : 1;
                TerrainMode mode = side < 0 ? z.left : z.right;
                if (mode == TerrainMode.None) continue;
                if (mode == TerrainMode.Lake && !hasLake) continue;
                Vector3[] prev = null;
                for (float s = zs; s <= ze + 0.01f; s += step)
                {
                    if (CityInfl(side, s) >= 0.999f) { prev = null; continue; }
                    Vector3 P, T;
                    FrameAt(s, out P, out T);
                    Vector3 N = Vector3.Cross(Vector3.up, T) * side;
                    int idx = IndexAt(s);
                    float lim = turn[idx] == side ? Mathf.Max(0.5f, radius[idx] - curveMargin - wallOuter) : float.MaxValue;
                    Vector3[] cur = new Vector3[3];
                    bool good = true;
                    for (int c = 0; c < 3; c++)
                    {
                        float u = Mathf.Min(bankWidth * c * 0.5f, lim);
                        Vector3 p = P + N * (wallOuter + u);
                        Info I;
                        if (!Query(p.x, p.z, out I)) { good = false; break; }
                        p.y = Total(I, p.x, p.z);
                        cur[c] = p;
                    }
                    if (!good) { prev = null; continue; }
                    if (prev != null)
                    {
                        TileData td = TileAtWorld((cur[0].x + prev[2].x) * 0.5f, (cur[0].z + prev[2].z) * 0.5f);
                        for (int c = 0; c < 2; c++)
                        {
                            td.terr.Quad(prev[c], cur[c], cur[c + 1], prev[c + 1], cBank, Vector3.up);
                            statTris += 2;
                        }
                    }
                    prev = cur;
                }
            }
        }
    }

    // ------------------------------------------------------------ nước (lưới phẳng, ô lớn)
    void BuildWater(TileData td, float x0, float z0, float cs, int n)
    {
        float wcs = cs * wm;
        int wn = n / wm;
        for (int cz = 0; cz < wn; cz++)
            for (int cx = 0; cx < wn; cx++)
            {
                float xa = x0 + cx * wcs, za = z0 + cz * wcs;
                float xc = xa + wcs * 0.5f, zc = za + wcs * 0.5f;
                Info I;
                if (!Query(xc, zc, out I)) continue;
                if (I.mode != TerrainMode.Lake || I.inCity || I.w < 0.35f) continue;
                if (I.u < grassStrip - wcs || I.u > grassStrip + lakeWidth) continue;
                float h = Total(I, xc, zc);
                if (h > waterY + 3f) continue;
                float depth = waterY - h;
                Color col = depth < 1.2f ? cFoam : (depth < 4f ? cShallow : (depth < 9f ? cWaterMid : cDeep));
                Vector3 a = new Vector3(xa, waterY, za), b = new Vector3(xa + wcs, waterY, za);
                Vector3 c = new Vector3(xa + wcs, waterY, za + wcs), d = new Vector3(xa, waterY, za + wcs);
                td.water.Quad(a, d, c, b, col, Vector3.up);
                statTris += 2;
            }
    }

    void BuildLakeFill()
    {
        if (!hasLake || lakeFillCenter == null) return;
        Vector3 c = lakeFillCenter.position;
        float hx = lakeFillSize.x * 0.5f, hz = lakeFillSize.y * 0.5f, y = waterY - 0.15f;
        var m = new MeshData();
        m.Quad(new Vector3(c.x - hx, y, c.z - hz), new Vector3(c.x + hx, y, c.z - hz),
               new Vector3(c.x + hx, y, c.z + hz), new Vector3(c.x - hx, y, c.z + hz), cDeep, Vector3.up);
        GameObject go = new GameObject("LakeFill");
        go.transform.SetParent(root, false);
        AttachMesh(go, "LakeFill", m, waterMaterial != null ? waterMaterial : terrainMaterial);
        Debug.LogWarning("[Terrain] LakeFill phủ vùng " + lakeFillSize + " m quanh tâm đã chọn. Nếu nước tràn ra ngoài khu vực hồ, giảm kích thước.");
    }

    // ------------------------------------------------------------ cây
    void BuildTrees(TileData td, float x0, float z0)
    {
        float ts = Mathf.Max(3f, treeSpacing);
        int ix0 = Mathf.CeilToInt(x0 / ts), ix1 = Mathf.CeilToInt((x0 + tileSize) / ts) - 1;
        int iz0 = Mathf.CeilToInt(z0 / ts), iz1 = Mathf.CeilToInt((z0 + tileSize) / ts) - 1;
        float uMin = Mathf.Max(bankWidth + treeClear, 6f);
        int count = 0;
        for (int ix = ix0; ix <= ix1; ix++)
            for (int iz = iz0; iz <= iz1; iz++)
            {
                if (count >= maxTreesPerChunk) return;
                float h1 = Hash01(ix, iz, seed + 21), h2 = Hash01(ix, iz, seed + 22), h3 = Hash01(ix, iz, seed + 23);
                float h4 = Hash01(ix, iz, seed + 24), h5 = Hash01(ix, iz, seed + 25);
                float x = ix * ts + (h1 - 0.5f) * ts * 0.8f, z = iz * ts + (h2 - 0.5f) * ts * 0.8f;
                Info I;
                if (!Query(x, z, out I)) continue;
                if (I.mode == TerrainMode.None || I.inCity || I.w < 0.3f) continue;
                bool lake = I.mode == TerrainMode.Lake && hasLake;
                float uMax = lake ? grassStrip - 4f : treeMaxU;
                if (I.u < uMin || I.u > uMax) continue;

                float chance;
                if (lake) chance = lakeTreeChance;
                else
                {
                    float f = Fbm(x / forestWave + 31f, z / forestWave + 57f);
                    chance = f > forestThreshold ? Mathf.Lerp(0.55f, 0.95f, Mathf.InverseLerp(forestThreshold, 1f, f)) : scatterChance;
                }
                if (h3 > chance) continue;
                if (!lake && IsFieldCell(I.s, I.u)) continue;

                float y = GridH(I, x, z);
                Info I2, I3;
                if (!Query(x + 2.5f, z, out I2) || !Query(x, z + 2.5f, out I3)) continue;
                float sx = (GridH(I2, x + 2.5f, z) - y) / 2.5f, sz = (GridH(I3, x, z + 2.5f) - y) / 2.5f;
                if (Mathf.Max(Mathf.Abs(sx), Mathf.Abs(sz)) > treeMaxSlope) continue;
                if (y - I.Gnat > treeLine) continue;
                if (lake && y < waterY + 2.2f) continue;

                Vector3 pos = new Vector3(x, y, z);
                float h = Mathf.Lerp(treeHeight.x, treeHeight.y, h4);
                Color fol = foliage[Mathf.Min(foliage.Length - 1, Mathf.FloorToInt(h5 * foliage.Length))];
                if (h5 < pineChance) AddPine(td.treesM, pos, h, fol, h1 * 6.28f);
                else AddRound(td.treesM, pos, h, fol);
                statTrees++;
                statTris += 14;
                count++;
            }
    }

    void AddTrunk(MeshData m, Vector3 p, float half, float height)
    {
        Vector3 up = Vector3.up * height;
        Vector3 a = p + new Vector3(-half, 0f, -half * 0.6f), b = p + new Vector3(half, 0f, -half * 0.6f), c = p + new Vector3(0f, 0f, half);
        m.Quad(a, b, b + up, a + up, cTrunk, Vector3.back);
        m.Quad(b, c, c + up, b + up, cTrunk, new Vector3(1f, 0f, 1f));
        m.Quad(c, a, a + up, c + up, cTrunk, new Vector3(-1f, 0f, 1f));
    }

    void AddPine(MeshData m, Vector3 p, float h, Color fol, float rot)
    {
        float trunkH = h * 0.28f;
        AddTrunk(m, p + Vector3.down * 0.2f, Mathf.Max(0.25f, h * 0.04f), trunkH + 0.2f);
        const int sides = 4;
        for (int L = 0; L < 2; L++)
        {
            float baseY = p.y + trunkH + L * h * 0.28f;
            float topY = baseY + h * (0.52f - 0.1f * L);
            float r = h * 0.32f * (1f - 0.28f * L);
            Vector3 apex = new Vector3(p.x, topY, p.z);
            Vector3 axis = new Vector3(p.x, (baseY + topY) * 0.5f, p.z);
            Color cc = Color.Lerp(fol, Color.white, 0.07f * L);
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

    // ------------------------------------------------------------ tạo object và mesh
    int CreateObjects()
    {
        int count = 0;
        bool assets = false;
#if UNITY_EDITOR
        assets = saveMeshesAsAssets;
        if (assets) PrepareFolder();
        if (assets) AssetDatabase.StartAssetEditing();
        try
        {
#endif
            foreach (var kv in tiles)
            {
                TileData td = kv.Value;
                if (td.terr.v.Count == 0 && td.treesM.v.Count == 0 && td.water.v.Count == 0) continue;
                GameObject tg = new GameObject("TerrainTile_" + td.tx + "_" + td.tz);
                tg.transform.SetParent(root, false);
                tg.AddComponent<TerrainChunk>();
                string tag = td.tx.ToString().Replace('-', 'n') + "_" + td.tz.ToString().Replace('-', 'n');
                AddPart(tg.transform, "Terrain", "T_" + tag + "_Terrain", td.terr, terrainMaterial);
                AddPart(tg.transform, "Trees", "T_" + tag + "_Trees", td.treesM, terrainMaterial);
                AddPart(tg.transform, "Water", "T_" + tag + "_Water", td.water, waterMaterial != null ? waterMaterial : terrainMaterial);
                count++;
            }
#if UNITY_EDITOR
        }
        finally { if (assets) AssetDatabase.StopAssetEditing(); }
        if (assets) AssetDatabase.SaveAssets();
#endif
        return count;
    }

#if UNITY_EDITOR
    static void PrepareFolder()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Art")) AssetDatabase.CreateFolder("Assets", "Art");
        if (!AssetDatabase.IsValidFolder(MeshFolder)) AssetDatabase.CreateFolder("Assets/Art", "TerrainMeshes");
    }
#endif

    void AddPart(Transform parent, string objName, string meshName, MeshData d, Material mat)
    {
        if (d.v.Count == 0) return;
        GameObject go = new GameObject(objName);
        go.transform.SetParent(parent, false);
        AttachMesh(go, meshName, d, mat);
    }

    void AttachMesh(GameObject go, string meshName, MeshData d, Material mat)
    {
        int vc = d.v.Count;
        Vector3[] local = new Vector3[vc];
        Color32[] cols = new Color32[vc];
        for (int i = 0; i < vc; i++)
        {
            local[i] = transform.InverseTransformPoint(d.v[i]);
            Color c = d.c[i];
            cols[i] = colorsToLinear ? (Color32)c.linear : (Color32)c;
        }
        Mesh mesh = new Mesh();
        mesh.name = "TerrainGen_" + meshName;
        if (vc > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.vertices = local;
        mesh.colors32 = cols;
        mesh.triangles = d.t.ToArray();
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
#if UNITY_EDITOR
        if (saveMeshesAsAssets) AssetDatabase.CreateAsset(mesh, MeshFolder + "/" + mesh.name + ".asset");
#endif
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
#if UNITY_EDITOR
        if (batchingStatic) GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
#endif
    }
}