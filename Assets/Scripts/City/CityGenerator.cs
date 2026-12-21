using System.Collections.Generic;
using UnityEngine;

// Máy sinh thành phố từ module (v3). Chuột phải vào tiêu đề component: "Generate City", "Clear City", "Đo module".
// Thứ tự sinh: Build Track, Generate Overpass, Generate City, Generate Chevrons.
// Object này nên đặt ở (0,0,0), xoay 0, scale 1.
public class CityGenerator : MonoBehaviour
{
    [Header("Đầu vào")]
    public TrackMeshBuilder track;
    public OverpassGenerator overpass;
    public Material asphaltMaterial;
    public Material sidewalkMaterial;
    public Material backdropMaterial;
    public int seed = 4242;

    [Header("Cao độ")]
    public float cityDrop = 4.5f;               // nền thành phố thấp hơn mặt đường chạy (m). Đặt Ground Drop của OverpassGenerator bằng giá trị này
    public bool buildSkirt = true;              // tường bê tông chắn từ mép đường xuống nền

    [Header("Vùng thành phố (phần trăm chiều dài track)")]
    public CityZone[] zones = { new CityZone() };
    public AnimationCurve heightByZone = new AnimationCurve(new Keyframe(0f, 0.4f), new Keyframe(0.5f, 1f), new Keyframe(1f, 0.4f));

    [Header("Module")]
    public HouseModule[] houses;
    public SignModule[] signs;
    public RoofModule[] roofs;
    public LocalAxis signOutwardAxis = LocalAxis.PlusZ;

    [Header("Lớp nhà dọc đường chính")]
    public int mainLayers = 2;
    public float setbackMin = 8f;
    public float setbackMax = 12f;
    public Vector2 layerGap = new Vector2(7f, 11f);
    public int backLayerStackBonus = 1;

    [Header("Phố ngang và block")]
    public Vector2 crossStreetWidth = new Vector2(12f, 22f);
    public Vector2 rowLength = new Vector2(50f, 110f);
    [Range(0f, 1f)] public float standaloneChance = 0.1f;
    [Range(0f, 1f)] public float contactChance = 0.8f;
    public Vector2 looseGap = new Vector2(1.5f, 3.5f);
    [Range(0f, 1f)] public float themeChance = 0.7f;
    public bool deepLayersCrossStreets = true;  // lớp sau liền mạch qua phố ngang thường (so le), chỉ ngắt ở ngã tư dày

    [Header("Ngã tư dày")]
    public int crossLayers = 5;
    [Range(0f, 1f)] public float thickCrossChance = 0.3f;
    public float armSidewalk = 2.5f;
    public bool overpassCrossArms = false;      // nhà dày vuông góc track tại chỗ cầu vượt (thay bằng nhà dọc theo cầu)

    [Header("Nhà dọc theo cầu vượt")]
    public int overpassFlankHouses = 3;         // số nhà mỗi phía sàn cầu, mỗi hướng (0 = tắt)
    public float flankGap = 2.5f;               // khe giữa mép sàn cầu và nhà

    [Header("Khoảng trống")]
    public float trackClearance = 1.5f;
    public float highwayMargin = 4f;
    public float curveMargin = 2f;

    [Header("Vỉa hè và đường nhựa")]
    public float sidewalkWidth = 2.5f;
    public float curbHeight = 0.18f;
    public float baseSink = 0.3f;
    public float asphaltReach = 110f;
    public float padStep = 4f;
    public float uvScale = 0.2f;
    public float chunkLength = 150f;

    [Header("Biển quảng cáo và nóc")]
    [Range(0f, 1f)] public float signChance = 0.6f;
    public float signMinBuildingHeight = 8f;
    public float signMinHeightAboveGround = 3f;
    public float signMinGap = 3.5f;
    public float signInset = 0.03f;
    public bool signOnBack = false;
    [Range(0f, 1f)] public float roofChance = 0.7f;
    public float roofFit = 1f;

    [Header("Biển quảng cáo gắn vào tường thật (bỏ qua ống nước, cục nóng nhô ra)")]
    public float signEmbed = 1f;                  // biển chìm vào tường bấy nhiêu mét
    public float signMinProtrusion = 0.3f;        // phần biển nhô ra khỏi tường tối thiểu (m)
    [Range(0.05f, 1f)] public float wallAreaFraction = 0.25f;   // tường chính = mặt ngoài cùng có diện tích >= tỉ lệ này so với mặt lớn nhất
    public float wallBin = 0.1f;
    readonly Dictionary<HouseModule, WallPlanes> wallCache = new Dictionary<HouseModule, WallPlanes>();

    [Header("Ảnh bìa (backdrop) nhiều lớp song song với đường")]
    public bool buildBackdrop = true;
    public int backdropLayers = 4;
    public float backdropGap = 6f;              // từ lưng lớp nhà cuối tới lớp bìa đầu
    public float backdropLayerSpacing = 10f;
    public float backdropHeight = 45f;          // cao của lớp gần nhất
    public float backdropHeightStep = 12f;      // mỗi lớp xa hơn cao thêm
    [Range(0f, 0.5f)] public float backdropHeightJitter = 0.15f;
    public Vector2 backdropSegment = new Vector2(40f, 120f);
    public Vector2 backdropBreak = new Vector2(8f, 28f);
    public float backdropTile = 60f;
    public float backdropSink = 2f;
    public float backdropStep = 6f;
    public Color backdropNearTint = new Color(0.72f, 0.78f, 0.88f, 1f);   // cần bật "Dùng màu đỉnh" trên vật liệu bìa
    public Color backdropFarTint = Color.white;

    [Header("Tối ưu")]
    public bool stripColliders = true;
    public bool batchingStatic = true;

    class Placed
    {
        public HouseModule def;
        public ModuleMetrics m;
        public int side, stack, layer;
        public float sc, w, d, tFront, radius, step, height;
        public Vector3 pos, fwd;
        public Box2 box;
        public bool arm, flank;
    }

    class Street { public float s0, s1; public bool thick; }
    class ArmPlan { public int side, zi; public float s, half, zs, ze; }
    struct Pad { public int side; public float s0, s1, t0, t1; }
    struct Slab { public Vector3 c, ax, az; public float hx, hz, y; public int chunk; }
    struct Obs { public int side; public float s0, s1, depth; }

    class MeshData
    {
        public List<Vector3> v = new List<Vector3>();
        public List<Vector2> uv = new List<Vector2>();
        public List<Color> col = new List<Color>();
        public List<int> t = new List<int>();

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, float uvs)
        {
            QuadUV(a, b, c, d, new Vector2(a.x, a.z) * uvs, new Vector2(b.x, b.z) * uvs,
                   new Vector2(c.x, c.z) * uvs, new Vector2(d.x, d.z) * uvs, outward, Color.white);
        }

        public void QuadUV(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud,
                           Vector3 outward, Color color)
        {
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) < 0f)
            {
                Vector3 x = b; b = d; d = x;
                Vector2 xu = ub; ub = ud; ud = xu;
            }
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            uv.Add(ua); uv.Add(ub); uv.Add(uc); uv.Add(ud);
            col.Add(color); col.Add(color); col.Add(color); col.Add(color);
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
            t.Add(i); t.Add(i + 2); t.Add(i + 3);
        }
    }

    List<Vector3> pts;
    float[] cum, radius, bank;
    Vector3[] tans;
    int[] turn;
    float total, halfRoad, wallOuter, hwHalf, deckHalf;
    readonly List<Vector3> hwSamples = new List<Vector3>();
    readonly Dictionary<GameObject, ModuleMetrics> metrics = new Dictionary<GameObject, ModuleMetrics>();
    System.Random rnd;
    List<Placed> placed;
    List<Pad> pads;
    List<Slab> slabs;
    List<ArmPlan> armPlans;
    List<Obs> obs;
    float[] zoneBack;
    Transform root;
    Dictionary<int, Transform> chunks;
    long statTris;
    int statHouse, statSign, statRoof, statFlank;

    // ------------------------------------------------------------ chính
    [ContextMenu("Generate City")]
    public void Generate()
    {
        if (track == null || track.waypointsParent == null) { Debug.LogError("[City] Cần gán Track (TrackMeshBuilder)."); return; }
        if (zones == null || zones.Length == 0) { Debug.LogError("[City] Chưa khai báo vùng thành phố."); return; }
        metrics.Clear();
        wallCache.Clear();
        if (PickW(houses, WHouse) == null) { Debug.LogError("[City] Chưa có module nhà hợp lệ (cần gán prefab có mesh)."); return; }
        if (!BuildCache()) { Debug.LogError("[City] Track quá ngắn hoặc chưa có waypoint."); return; }

        ClearCity();
        WarnIfTransformOffset();
        rnd = new System.Random(seed);

        hwSamples.Clear();
        hwHalf = 0f;
        deckHalf = 0f;
        var crossPts = new List<Vector3>();
        var crossDirs = new List<Vector3>();
        if (overpass != null)
        {
            overpass.CollectCorridor(hwSamples, out hwHalf);
            overpass.CollectCrossings(crossPts, crossDirs);
            deckHalf = Mathf.Max(2f, hwHalf - overpass.cityMargin);
        }

        placed = new List<Placed>();
        pads = new List<Pad>();
        slabs = new List<Slab>();
        armPlans = new List<ArmPlan>();
        obs = new List<Obs>();
        zoneBack = new float[zones.Length * 2];
        chunks = new Dictionary<int, Transform>();
        statTris = 0; statHouse = 0; statSign = 0; statRoof = 0; statFlank = 0;
        root = new GameObject("CityGenerated").transform;
        root.SetParent(transform, false);

        // 1) các lớp nhà dọc đường chính
        for (int zi = 0; zi < zones.Length; zi++)
        {
            CityZone z = zones[zi];
            float zs = Mathf.Clamp01(z.start) * total, ze = Mathf.Clamp01(z.end) * total;
            if (ze - zs < 10f) continue;
            List<Street> streets = PlanStreets(zs, ze);

            foreach (Street st in streets)
            {
                if (!st.thick) continue;
                for (int sd = 0; sd < 2; sd++)
                {
                    int side = sd == 0 ? -1 : 1;
                    if (!SideOn(z, side)) continue;
                    armPlans.Add(new ArmPlan { side = side, zi = zi, s = (st.s0 + st.s1) * 0.5f, half = (st.s1 - st.s0) * 0.5f, zs = zs, ze = ze });
                }
            }
            for (int sd = 0; sd < 2; sd++)
            {
                int side = sd == 0 ? -1 : 1;
                if (!SideOn(z, side)) continue;
                PlaceSide(zi, side, streets, zs, ze, z);
            }
        }

        // 2) ngã tư dày, 3) nhà dọc theo cầu vượt
        if (overpassCrossArms) AddOverpassArms(crossPts, crossDirs);
        PlaceArms();
        PlaceOverpassFlanks(crossPts, crossDirs);

        // 4) dựng nhà, biển, nóc
        foreach (Placed p in placed)
        {
            Transform parent = Chunk(Mathf.FloorToInt(p.sc / chunkLength));
            SpawnBuilding(p, parent);
            PlaceSigns(p, parent);
            PlaceRoof(p, parent);
        }

        // 5) vỉa hè, tường chắn, đường nhựa, ảnh bìa
        var sidewalk = new Dictionary<int, MeshData>();
        var asphalt = new Dictionary<int, MeshData>();
        var backdrop = new Dictionary<int, MeshData>();
        foreach (Pad pd in pads) AddPad(DataFor(sidewalk, Mathf.FloorToInt(0.5f * (pd.s0 + pd.s1) / chunkLength)), pd);
        foreach (Slab sl in slabs) AddSlab(DataFor(sidewalk, sl.chunk), sl);

        float layersExtent = Mathf.Max(1, backdropLayers) * backdropLayerSpacing;
        for (int zi = 0; zi < zones.Length; zi++)
        {
            CityZone z = zones[zi];
            float zs = Mathf.Clamp01(z.start) * total, ze = Mathf.Clamp01(z.end) * total;
            if (ze - zs < 10f) continue;
            for (int sd = 0; sd < 2; sd++)
            {
                int side = sd == 0 ? -1 : 1;
                if (!SideOn(z, side)) continue;
                float baseReach = Mathf.Max(asphaltReach, zoneBack[zi * 2 + sd] + backdropGap + layersExtent + 6f);
                for (int c = Mathf.FloorToInt(zs / chunkLength); c <= Mathf.FloorToInt(ze / chunkLength); c++)
                {
                    float a = Mathf.Max(zs, c * chunkLength), b = Mathf.Min(ze, (c + 1) * chunkLength);
                    if (b - a < 2f) continue;
                    AddAsphalt(DataFor(asphalt, c), side, a, b, baseReach, layersExtent);
                    if (buildSkirt) AddSkirt(DataFor(sidewalk, c), side, a, b);
                }
            }
        }
        if (buildBackdrop) BuildBackdrops(backdrop);

        foreach (var kv in sidewalk) CreateMeshObject(Chunk(kv.Key), "Sidewalk", kv.Value, sidewalkMaterial, false);
        foreach (var kv in asphalt) CreateMeshObject(Chunk(kv.Key), "Asphalt", kv.Value, asphaltMaterial, false);
        foreach (var kv in backdrop) CreateMeshObject(Chunk(kv.Key), "Backdrop", kv.Value, backdropMaterial, true);

        Debug.Log("[City] Đã sinh " + placed.Count + " công trình (" + statFlank + " nhà dọc cầu vượt), " + statHouse + " module nhà, " + statSign
                  + " biển, " + statRoof + " nóc, " + pads.Count + " vỉa hè, " + chunks.Count + " đoạn, khoảng " + statTris
                  + " tam giác module. Seed " + seed + ". Hành lang cầu vượt: " + hwSamples.Count + " điểm. City Drop " + cityDrop + " m.");
    }

    [ContextMenu("Clear City")]
    public void ClearCity()
    {
        Transform t = transform.Find("CityGenerated");
        if (t == null) return;
        foreach (MeshFilter mf in t.GetComponentsInChildren<MeshFilter>(true))
            if (mf.sharedMesh != null && mf.sharedMesh.name.StartsWith("CityGen_")) DestroyImmediate(mf.sharedMesh);
        DestroyImmediate(t.gameObject);
    }

    [ContextMenu("Đo module")]
    public void MeasureModules()
    {
        var mats = new HashSet<Material>();
        if (houses != null) foreach (HouseModule h in houses) Report("Nhà " + h.label, h.prefab, mats);
        if (signs != null) foreach (SignModule s in signs) Report("Biển " + s.label, s.prefab, mats);
        if (roofs != null) foreach (RoofModule r in roofs) Report("Nóc " + r.label, r.prefab, mats);
        Debug.Log("[City] Tổng số Material khác nhau của mọi module: " + mats.Count + " (càng ít càng nhẹ, nên dưới 8).");
    }

    void Report(string label, GameObject prefab, HashSet<Material> mats)
    {
        if (prefab == null) { Debug.LogWarning("[City] " + label + ": chưa gán prefab."); return; }
        ModuleMetrics m = CityUtil.Measure(prefab);
        int slots = 0;
        foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
            foreach (Material mt in r.sharedMaterials) if (mt != null) { mats.Add(mt); slots++; }
        Debug.Log("[City] " + label + ": X " + m.size.x.ToString("0.0") + " x Y " + m.size.y.ToString("0.0") + " x Z "
                  + m.size.z.ToString("0.0") + " m, " + m.triangles + " tam giác, " + slots + " ô material");
    }

    void WarnIfTransformOffset()
    {
        Transform t = transform;
        if (t.position.sqrMagnitude > 0.01f || t.rotation != Quaternion.identity || (t.lossyScale - Vector3.one).sqrMagnitude > 0.0001f)
            Debug.LogWarning("[City] Object '" + name + "' không nằm ở (0,0,0) hoặc có xoay/scale. Hãy đặt Position 0,0,0, Rotation 0,0,0, Scale 1,1,1 (kể cả object cha).");
    }

    static bool SideOn(CityZone z, int side) { return side < 0 ? z.left : z.right; }

    int ZoneAt(float s)
    {
        for (int zi = 0; zi < zones.Length; zi++)
        {
            float zs = Mathf.Clamp01(zones[zi].start) * total, ze = Mathf.Clamp01(zones[zi].end) * total;
            if (s >= zs && s <= ze) return zi;
        }
        return -1;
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
        halfRoad = track.roadWidth * 0.5f;
        wallOuter = halfRoad + (track.buildWalls ? track.wallThickness : 0f);
        return true;
    }

    int IndexAt(float s)
    {
        s = Mathf.Clamp(s, 0f, total);
        int lo = 0, hi = pts.Count - 1;
        while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (cum[mid] <= s) lo = mid; else hi = mid; }
        return lo;
    }

    int NearestIndex(Vector3 p)
    {
        int best = 0;
        float bd = float.MaxValue;
        for (int i = 0; i < pts.Count; i++)
        {
            float dx = pts[i].x - p.x, dz = pts[i].z - p.z;
            float d2 = dx * dx + dz * dz;
            if (d2 < bd) { bd = d2; best = i; }
        }
        return best;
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

    float AllowedDepth(int side, float s0, float s1)
    {
        int i0 = Mathf.Max(0, IndexAt(s0) - 1), i1 = Mathf.Min(pts.Count - 1, IndexAt(s1) + 2);
        float lim = float.MaxValue;
        for (int i = i0; i <= i1; i++)
            if (turn[i] == side) lim = Mathf.Min(lim, radius[i] - curveMargin);
        return lim;
    }

    // ------------------------------------------------------------ chọn module
    ModuleMetrics Metrics(GameObject prefab)
    {
        ModuleMetrics m;
        if (!metrics.TryGetValue(prefab, out m)) { m = CityUtil.Measure(prefab); metrics[prefab] = m; }
        return m;
    }

    float WHouse(HouseModule h) { return (h != null && h.prefab != null && Metrics(h.prefab).valid) ? Mathf.Max(0.0001f, h.weight) : 0f; }
    float WSign(SignModule s) { return (s != null && s.prefab != null && Metrics(s.prefab).valid) ? Mathf.Max(0.0001f, s.weight) : 0f; }
    float WRoof(RoofModule r) { return (r != null && r.prefab != null && Metrics(r.prefab).valid) ? Mathf.Max(0.0001f, r.weight) : 0f; }

    T PickW<T>(T[] arr, System.Func<T, float> weight) where T : class
    {
        if (arr == null) return null;
        float tot = 0f;
        for (int i = 0; i < arr.Length; i++) tot += weight(arr[i]);
        if (tot <= 0f) return null;
        float r = rnd != null ? (float)rnd.NextDouble() * tot : 0f;
        T last = null;
        for (int i = 0; i < arr.Length; i++)
        {
            float w = weight(arr[i]);
            if (w <= 0f) continue;
            last = arr[i];
            r -= w;
            if (r <= 0f) return arr[i];
        }
        return last;
    }

    float R(Vector2 r) { return r.x + (float)rnd.NextDouble() * (r.y - r.x); }

    static void Footprint(HouseModule def, ModuleMetrics m, out float w, out float d)
    {
        bool x = def.frontAxis == LocalAxis.PlusX || def.frontAxis == LocalAxis.MinusX;
        w = x ? m.size.z : m.size.x;
        d = x ? m.size.x : m.size.z;
    }

    int StackFor(HouseModule def, int layer, float hf)
    {
        int bonus = layer * backLayerStackBonus;
        int smin = Mathf.Max(1, def.minStack + bonus);
        int smaxCfg = Mathf.Max(smin, def.maxStack + bonus);
        int smax = Mathf.Max(smin, Mathf.RoundToInt(Mathf.Lerp(smin, smaxCfg, hf)));
        return rnd.Next(smin, smax + 1);
    }

    // ------------------------------------------------------------ quy hoạch dãy phố
    List<Street> PlanStreets(float zs, float ze)
    {
        var list = new List<Street>();
        float s = zs;
        int guard = 0;
        while (s < ze && guard++ < 2000)
        {
            s += R(rowLength);
            if (s >= ze - 8f) break;
            float W = R(crossStreetWidth);
            var st = new Street { s0 = s, s1 = Mathf.Min(ze, s + W), thick = rnd.NextDouble() < thickCrossChance };
            list.Add(st);
            s = st.s1;
        }
        return list;
    }

    // Các đoạn giữa các phố ngang. onlyThick: chỉ ngắt ở ngã tư dày
    static List<Vector2> Ranges(List<Street> streets, float zs, float ze, bool onlyThick)
    {
        var res = new List<Vector2>();
        float cur = zs;
        foreach (Street st in streets)
        {
            if (onlyThick && !st.thick) continue;
            if (st.s0 > cur) res.Add(new Vector2(cur, st.s0));
            cur = st.s1;
        }
        if (ze > cur) res.Add(new Vector2(cur, ze));
        return res;
    }

    void PlaceSide(int zi, int side, List<Street> streets, float zs, float ze, CityZone z)
    {
        var blocks0 = Ranges(streets, zs, ze, false);
        var deep = Ranges(streets, zs, ze, deepLayersCrossStreets);
        int layers = Mathf.Max(1, mainLayers);
        int zIdx = zi * 2 + (side > 0 ? 1 : 0);

        foreach (Vector2 D in deep)
        {
            if (D.y - D.x < 8f) continue;
            float maxBack = 0f;
            foreach (Vector2 B in blocks0)
            {
                if (B.x < D.x - 0.01f || B.y > D.y + 0.01f || B.y - B.x < 8f) continue;
                if (rnd.NextDouble() > z.density) continue;
                HouseModule theme = PickW(houses, WHouse);
                if (theme == null) return;
                bool standalone = rnd.NextDouble() < standaloneChance;
                float tFront = wallOuter + R(new Vector2(setbackMin, setbackMax));
                List<Placed> row = FillRow(side, 0, B.x, B.y, tFront, theme, standalone, zs, ze);
                if (row.Count == 0) continue;
                maxBack = Mathf.Max(maxBack, RegisterRow(row, side, 0, tFront, zIdx));
            }
            if (layers == 1 || maxBack <= 0f) continue;

            float prev = maxBack;
            for (int layer = 1; layer < layers; layer++)
            {
                HouseModule theme = PickW(houses, WHouse);
                if (theme == null) break;
                float tFront = prev + R(layerGap);
                List<Placed> row = FillRow(side, layer, D.x, D.y, tFront, theme, false, zs, ze);
                if (row.Count == 0) break;
                prev = RegisterRow(row, side, layer, tFront, zIdx);
            }
        }
    }

    float RegisterRow(List<Placed> row, int side, int layer, float tFront, int zIdx)
    {
        float tBack = 0f;
        foreach (Placed p in row) tBack = Mathf.Max(tBack, p.tFront + p.d);
        int a = 0;
        for (int i = 1; i <= row.Count; i++)
        {
            bool cut = i == row.Count;
            if (!cut)
            {
                Placed prev = row[i - 1], cur = row[i];
                float gap = (cur.sc - cur.w * 0.5f) - (prev.sc + prev.w * 0.5f);
                float spanLen = (cur.sc + cur.w * 0.5f) - (row[a].sc - row[a].w * 0.5f);
                cut = gap > 6f || spanLen > 80f;
            }
            if (!cut) continue;
            Placed first = row[a], last = row[i - 1];
            float s0 = Mathf.Max(0f, first.sc - first.w * 0.5f - sidewalkWidth);
            float s1 = Mathf.Min(total, last.sc + last.w * 0.5f + sidewalkWidth);
            float t0 = layer == 0 ? wallOuter + 0.4f : tFront - sidewalkWidth;
            float t1 = Mathf.Min(tBack + sidewalkWidth, AllowedDepth(side, s0, s1));
            if (t1 > t0 + 0.5f) pads.Add(new Pad { side = side, s0 = s0, s1 = s1, t0 = t0, t1 = t1 });
            a = i;
        }
        zoneBack[zIdx] = Mathf.Max(zoneBack[zIdx], tBack);
        return tBack;
    }

    List<Placed> FillRow(int side, int layer, float b0, float b1, float tFront, HouseModule theme, bool standalone, float zs, float ze)
    {
        var row = new List<Placed>();
        float cursor = b0 + (layer > 0 ? R(new Vector2(0f, 4f)) : 0f);
        int fails = 0, guard = 0;
        while (cursor < b1 && guard++ < 400)
        {
            if (standalone && row.Count >= 1) break;
            HouseModule def = rnd.NextDouble() < themeChance ? theme : PickW(houses, WHouse);
            if (def == null) break;
            ModuleMetrics m = Metrics(def.prefab);
            float w, d;
            Footprint(def, m, out w, out d);
            if (standalone && row.Count == 0) cursor = b0 + Mathf.Max(0f, (b1 - b0 - w) * 0.5f);
            if (cursor + w > b1 + 0.01f)
            {
                fails++;
                if (fails > 6 || row.Count > 0) break;
                cursor += 5f;
                continue;
            }
            float sc = cursor + w * 0.5f;
            float hf = Mathf.Clamp01(heightByZone.Evaluate(Mathf.InverseLerp(zs, ze, sc)));
            Placed p = MakePlaced(def, m, side, sc, w, d, tFront, StackFor(def, layer, hf), layer);
            if (!Fits(p))
            {
                fails++;
                if (fails > 6) break;
                cursor += 5f;
                continue;
            }
            placed.Add(p);
            row.Add(p);
            cursor += w + (rnd.NextDouble() < contactChance ? 0f : R(looseGap));
        }
        return row;
    }

    Placed MakePlaced(HouseModule def, ModuleMetrics m, int side, float sc, float w, float d, float tFront, int stack, int layer)
    {
        Vector3 P, T;
        Frame(sc, out P, out T);
        Vector3 right = Vector3.Cross(Vector3.up, T);
        Vector3 N = right * side;
        Placed p = new Placed();
        p.def = def; p.m = m; p.side = side; p.sc = sc; p.w = w; p.d = d; p.tFront = tFront; p.stack = stack; p.layer = layer;
        p.step = def.stackStep > 0.01f ? def.stackStep : m.size.y;
        p.height = (stack - 1) * p.step + m.size.y;
        p.fwd = -N;
        p.pos = P + N * (tFront + d * 0.5f);
        p.pos.y = P.y - cityDrop + curbHeight;
        p.radius = 0.5f * Mathf.Sqrt(w * w + d * d);
        p.box = new Box2(new Vector2(p.pos.x, p.pos.z), new Vector2(T.x, T.z).normalized, new Vector2(N.x, N.z).normalized, w * 0.5f, d * 0.5f);
        return p;
    }

    Placed MakeArmPlaced(HouseModule def, ModuleMetrics m, ArmPlan ap, float w, float d, int stack, Vector3 pos,
                         Vector3 fwd, Vector3 widthAxis, Vector3 depthAxis, int layer)
    {
        Placed p = new Placed();
        p.def = def; p.m = m; p.side = ap.side; p.sc = ap.s; p.w = w; p.d = d; p.tFront = 0f; p.stack = stack; p.layer = layer; p.arm = true;
        p.step = def.stackStep > 0.01f ? def.stackStep : m.size.y;
        p.height = (stack - 1) * p.step + m.size.y;
        p.fwd = fwd;
        p.pos = pos;
        p.radius = 0.5f * Mathf.Sqrt(w * w + d * d);
        p.box = new Box2(new Vector2(pos.x, pos.z), new Vector2(widthAxis.x, widthAxis.z).normalized,
                         new Vector2(depthAxis.x, depthAxis.z).normalized, w * 0.5f, d * 0.5f);
        return p;
    }

    bool Fits(Placed p)
    {
        if (!p.arm && p.tFront + p.d > AllowedDepth(p.side, p.sc - p.w * 0.5f, p.sc + p.w * 0.5f)) return false;

        for (int i = 0; i < placed.Count; i++)
        {
            Placed q = placed[i];
            float rr = p.radius + q.radius;
            if ((q.box.c - p.box.c).sqrMagnitude > rr * rr) continue;
            if (CityUtil.Overlap(p.box, q.box, 0.2f)) return false;
        }

        float clear = wallOuter + trackClearance;
        float rc = p.radius + clear;
        float rc2 = rc * rc;
        for (int i = 0; i < pts.Count; i++)
        {
            Vector2 v = new Vector2(pts[i].x, pts[i].z);
            if ((v - p.box.c).sqrMagnitude > rc2) continue;
            if (CityUtil.DistTo(p.box, v) < clear) return false;
        }

        if (hwSamples.Count > 0)
        {
            float hc = p.flank ? (deckHalf + flankGap * 0.5f) : (hwHalf + highwayMargin);
            float rh = p.radius + hc;
            for (int i = 0; i < hwSamples.Count; i++)
            {
                Vector2 v = new Vector2(hwSamples[i].x, hwSamples[i].z);
                if ((v - p.box.c).sqrMagnitude > rh * rh) continue;
                if (CityUtil.DistTo(p.box, v) < hc) return false;
            }
        }
        return true;
    }

    bool BlockedAt(Placed self, Vector3 pt)
    {
        Vector2 v = new Vector2(pt.x, pt.z);
        for (int i = 0; i < placed.Count; i++)
        {
            Placed q = placed[i];
            if (q == self) continue;
            if (CityUtil.Contains(q.box, v, 0f)) return true;
        }
        return false;
    }

    // Ghi nhận phần sâu nhất (tính từ track) mà ngôi nhà này chiếm, để ảnh bìa và đường nhựa lùi ra xa hơn ở đó
    void AddObs(Placed p, int side)
    {
        int idx = NearestIndex(new Vector3(p.box.c.x, 0f, p.box.c.y));
        float s = cum[idx];
        Vector3 P, T;
        Frame(s, out P, out T);
        Vector3 N = Vector3.Cross(Vector3.up, T) * side;
        float depth = 0f;
        for (int k = 0; k < 4; k++)
        {
            float sx = (k & 1) == 0 ? -1f : 1f, sy = (k & 2) == 0 ? -1f : 1f;
            Vector2 c = p.box.c + p.box.ax * (sx * p.box.hx) + p.box.ay * (sy * p.box.hy);
            depth = Mathf.Max(depth, (c.x - P.x) * N.x + (c.y - P.z) * N.z);
        }
        obs.Add(new Obs { side = side, s0 = s - p.radius - 8f, s1 = s + p.radius + 8f, depth = depth });
    }

    float ObsDepth(int side, float s)
    {
        float d = 0f;
        for (int i = 0; i < obs.Count; i++)
        {
            Obs o = obs[i];
            if (o.side == side && s >= o.s0 && s <= o.s1) d = Mathf.Max(d, o.depth);
        }
        return d;
    }

    // ------------------------------------------------------------ ngã tư dày
    bool HasArmNear(int side, float s, float dist)
    {
        for (int i = 0; i < armPlans.Count; i++)
            if (armPlans[i].side == side && Mathf.Abs(armPlans[i].s - s) < dist) return true;
        return false;
    }

    void AddOverpassArms(List<Vector3> cp, List<Vector3> cd)
    {
        for (int i = 0; i < cp.Count; i++)
        {
            int idx = NearestIndex(cp[i]);
            float s = cum[idx];
            Vector3 P, T;
            Frame(s, out P, out T);
            Vector3 right = Vector3.Cross(Vector3.up, T);
            Vector3 dir = cd[i];
            dir.y = 0f;
            float cosPhi = dir.sqrMagnitude > 1e-6f ? Mathf.Abs(Vector3.Dot(dir.normalized, right)) : 1f;
            float half = Mathf.Max(8f, Mathf.Min(40f, hwHalf / Mathf.Max(0.4f, cosPhi)));
            for (int zi = 0; zi < zones.Length; zi++)
            {
                CityZone z = zones[zi];
                float zs = Mathf.Clamp01(z.start) * total, ze = Mathf.Clamp01(z.end) * total;
                if (s < zs || s > ze) continue;
                for (int sd = 0; sd < 2; sd++)
                {
                    int side = sd == 0 ? -1 : 1;
                    if (!SideOn(z, side)) continue;
                    if (HasArmNear(side, s, 60f)) continue;
                    armPlans.Add(new ArmPlan { side = side, zi = zi, s = s, half = half, zs = zs, ze = ze });
                }
            }
        }
    }

    void PlaceArms()
    {
        int want = Mathf.Max(0, crossLayers - Mathf.Max(1, mainLayers));
        if (want == 0) return;
        for (int pi = 0; pi < armPlans.Count; pi++)
        {
            ArmPlan ap = armPlans[pi];
            Vector3 P, T;
            Frame(ap.s, out P, out T);
            Vector3 N = Vector3.Cross(Vector3.up, T) * ap.side;

            float u0 = 0f;
            bool any = false;
            for (int i = 0; i < placed.Count; i++)
            {
                Placed q = placed[i];
                if (q.arm || q.side != ap.side) continue;
                if (Mathf.Abs(q.sc - ap.s) > ap.half + 45f) continue;
                u0 = Mathf.Max(u0, q.tFront + q.d);
                any = true;
            }
            if (!any) u0 = wallOuter + setbackMax + Mathf.Max(1, mainLayers) * (12f + layerGap.y);
            else u0 += R(layerGap);

            float limit = AllowedDepth(ap.side, ap.s - ap.half - 30f, ap.s + ap.half + 30f);
            float[] flankEnd = { u0, u0 };
            float[] flankDepth = { 0f, 0f };
            int[] flankCount = { 0, 0 };

            for (int fi = 0; fi < 2; fi++)
            {
                int flankSign = fi == 0 ? -1 : 1;
                HouseModule theme = PickW(houses, WHouse);
                if (theme == null) break;
                float u = u0;
                int made = 0, fails = 0;
                while (made < want && fails < 8)
                {
                    HouseModule def = rnd.NextDouble() < themeChance ? theme : PickW(houses, WHouse);
                    if (def == null) break;
                    ModuleMetrics m = Metrics(def.prefab);
                    float w, d;
                    Footprint(def, m, out w, out d);
                    if (u + w > limit) break;

                    Vector3 c = P + N * (u + w * 0.5f) + T * (flankSign * (ap.half + armSidewalk + d * 0.5f));
                    c.y = P.y - cityDrop + curbHeight;
                    int layer = Mathf.Max(1, mainLayers) + made;
                    float hf = Mathf.Clamp01(heightByZone.Evaluate(Mathf.InverseLerp(ap.zs, ap.ze, ap.s)));
                    Placed p = MakeArmPlaced(def, m, ap, w, d, StackFor(def, layer, hf), c, -T * flankSign, N, T, layer);
                    if (!Fits(p)) { fails++; u += 4f; continue; }
                    placed.Add(p);
                    AddObs(p, ap.side);
                    made++;
                    flankCount[fi]++;
                    flankDepth[fi] = Mathf.Max(flankDepth[fi], d);
                    u += w + (rnd.NextDouble() < contactChance ? 0f : R(looseGap));
                    flankEnd[fi] = u;
                }
            }
            if (flankCount[0] + flankCount[1] == 0) continue;

            for (int fi = 0; fi < 2; fi++)
            {
                if (flankCount[fi] == 0) continue;
                int flankSign = fi == 0 ? -1 : 1;
                float oIn = ap.half, oOut = ap.half + armSidewalk * 2f + flankDepth[fi];
                Slab sl = new Slab();
                sl.c = P + N * ((u0 + flankEnd[fi]) * 0.5f) + T * (flankSign * (oIn + oOut) * 0.5f);
                sl.ax = N; sl.az = T;
                sl.hx = (flankEnd[fi] - u0) * 0.5f + 0.5f;
                sl.hz = (oOut - oIn) * 0.5f;
                sl.y = P.y - cityDrop;
                sl.chunk = Mathf.FloorToInt(ap.s / chunkLength);
                slabs.Add(sl);
            }
        }
    }

    // ------------------------------------------------------------ nhà dọc theo cầu vượt
    void PlaceOverpassFlanks(List<Vector3> cp, List<Vector3> cd)
    {
        if (overpassFlankHouses <= 0 || overpass == null) return;
        for (int i = 0; i < cp.Count; i++)
        {
            int idx = NearestIndex(cp[i]);
            float s = cum[idx];
            int zi = ZoneAt(s);
            if (zi < 0) continue;
            CityZone z = zones[zi];
            float zs = Mathf.Clamp01(z.start) * total, ze = Mathf.Clamp01(z.end) * total;
            Vector3 P, T;
            Frame(s, out P, out T);
            Vector3 right = Vector3.Cross(Vector3.up, T);
            Vector3 dir = cd[i];
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-6f) continue;
            dir.Normalize();

            for (int ds = -1; ds <= 1; ds += 2)
            {
                Vector3 md = dir * ds;
                float lat = Vector3.Dot(md, right);
                int side = lat >= 0f ? 1 : -1;
                if (!SideOn(z, side)) continue;
                float t0 = (wallOuter + trackClearance + 1f) / Mathf.Max(0.3f, Mathf.Abs(lat));

                for (int fl = -1; fl <= 1; fl += 2)
                {
                    Vector3 e = Vector3.Cross(Vector3.up, md) * fl;      // hướng ra khỏi sàn cầu
                    HouseModule theme = PickW(houses, WHouse);
                    if (theme == null) return;
                    float t = t0;
                    int made = 0, fails = 0;
                    float rowStart = -1f, rowEnd = 0f, rowDepth = 0f;
                    while (made < overpassFlankHouses && fails < 10)
                    {
                        HouseModule def = rnd.NextDouble() < themeChance ? theme : PickW(houses, WHouse);
                        if (def == null) break;
                        ModuleMetrics m = Metrics(def.prefab);
                        float w, d;
                        Footprint(def, m, out w, out d);

                        Vector3 c = cp[i] + md * (t + w * 0.5f) + e * (deckHalf + flankGap + d * 0.5f);
                        c.y = P.y - cityDrop + curbHeight;
                        float hf = Mathf.Clamp01(heightByZone.Evaluate(Mathf.InverseLerp(zs, ze, s)));
                        ArmPlan ap = new ArmPlan { side = side, zi = zi, s = s, half = 0f, zs = zs, ze = ze };
                        Placed p = MakeArmPlaced(def, m, ap, w, d, StackFor(def, Mathf.Max(1, mainLayers), hf), c, -e, md, e, Mathf.Max(1, mainLayers));
                        p.flank = true;
                        if (!Fits(p)) { fails++; t += 4f; continue; }
                        placed.Add(p);
                        AddObs(p, side);
                        made++;
                        statFlank++;
                        if (rowStart < 0f) rowStart = t;
                        rowEnd = t + w;
                        rowDepth = Mathf.Max(rowDepth, d);
                        t += w + (rnd.NextDouble() < contactChance ? 0f : R(looseGap));
                    }
                    if (made > 0)
                    {
                        float oIn = deckHalf + flankGap * 0.5f;
                        float oOut = deckHalf + flankGap + rowDepth + armSidewalk;
                        Slab sl = new Slab();
                        sl.ax = md; sl.az = e;
                        sl.c = cp[i] + md * ((rowStart + rowEnd) * 0.5f) + e * ((oIn + oOut) * 0.5f);
                        sl.hx = (rowEnd - rowStart) * 0.5f + 1f;
                        sl.hz = (oOut - oIn) * 0.5f;
                        sl.y = P.y - cityDrop;
                        sl.chunk = Mathf.FloorToInt(s / chunkLength);
                        slabs.Add(sl);
                    }
                }
            }
        }
    }

    // ------------------------------------------------------------ dựng module
    Transform Chunk(int ci)
    {
        Transform t;
        if (chunks.TryGetValue(ci, out t)) return t;
        GameObject go = new GameObject("CityChunk_" + ci);
        go.transform.SetParent(root, false);
        CityChunk c = go.AddComponent<CityChunk>();
        c.startDist = ci * chunkLength;
        c.endDist = (ci + 1) * chunkLength;
        chunks[ci] = go.transform;
        return go.transform;
    }

    void SpawnBuilding(Placed p, Transform parent)
    {
        Quaternion rot = Quaternion.LookRotation(p.fwd, Vector3.up) * CityUtil.AxisFix(p.def.frontAxis);
        Vector3 anchor = CityUtil.BottomAnchor(p.m);
        Vector3 baseCenter = p.pos - Vector3.up * baseSink;
        for (int i = 0; i < p.stack; i++)
        {
            Vector3 target = baseCenter + Vector3.up * (i * p.step);
            Vector3 pos = CityUtil.PosFor(anchor, target, rot, Vector3.one);
            CityUtil.Spawn(p.def.prefab, parent, pos, rot, p.def.prefab.transform.localScale, stripColliders, batchingStatic);
            statHouse++; statTris += p.m.triangles;
        }
    }

    void PlaceSigns(Placed p, Transform parent)
    {
        if (!p.def.allowSigns || signs == null || signs.Length == 0) return;
        if (p.height < signMinBuildingHeight) return;
        Vector3 right = Vector3.Cross(Vector3.up, p.fwd);
        Vector3 baseCenter = p.pos - Vector3.up * baseSink;
        WallPlanes wp = WallsOf(p.def);

        for (int f = 0; f < 4; f++)
        {
            Vector3 outw, lat;
            float fw, plane;
            if (f == 0) { outw = p.fwd; lat = right; fw = p.w; plane = wp.valid ? wp.front : p.d * 0.5f; }
            else if (f == 1) { outw = right; lat = p.fwd; fw = p.d; plane = wp.valid ? wp.right : p.w * 0.5f; }
            else if (f == 2) { outw = -right; lat = p.fwd; fw = p.d; plane = wp.valid ? wp.left : p.w * 0.5f; }
            else { if (!signOnBack) continue; outw = -p.fwd; lat = right; fw = p.w; plane = wp.valid ? wp.back : p.d * 0.5f; }

            if (rnd.NextDouble() > signChance) continue;
            Vector3 mid = baseCenter + outw * plane;                 // điểm giữa mặt TƯỜNG CHÍNH
            if (BlockedAt(p, mid + outw * signMinGap)) continue;     // mặt tiếp xúc hoặc bị chắn

            SignModule sg = PickW(signs, WSign);
            if (sg == null) return;
            ModuleMetrics sm = Metrics(sg.prefab);
            bool outZ = signOutwardAxis == LocalAxis.PlusZ || signOutwardAxis == LocalAxis.MinusZ;
            float sW = outZ ? sm.size.x : sm.size.z;
            float signDepth = outZ ? sm.size.z : sm.size.x;
            if (sW > fw * 0.9f) continue;
            float lo = signMinHeightAboveGround, hi = p.height - sm.size.y - 0.3f;
            if (hi < lo) continue;

            // chìm vào tường nhưng luôn nhô ra tối thiểu signMinProtrusion
            float embed = Mathf.Clamp(signEmbed, 0f, Mathf.Max(0f, signDepth - signMinProtrusion));

            float y0 = Mathf.Lerp(lo, hi, (float)rnd.NextDouble());
            float lateral = ((float)rnd.NextDouble() * 2f - 1f) * (fw - sW) * 0.4f;
            Quaternion rot = Quaternion.LookRotation(outw, Vector3.up) * CityUtil.AxisFix(signOutwardAxis);
            Vector3 anchor = CityUtil.WallAnchor(sm, signOutwardAxis);
            Vector3 target = mid - outw * embed + lat * lateral + Vector3.up * (y0 + sm.size.y * 0.5f);
            Vector3 pos = CityUtil.PosFor(anchor, target, rot, Vector3.one);
            CityUtil.Spawn(sg.prefab, parent, pos, rot, sg.prefab.transform.localScale, stripColliders, batchingStatic);
            statSign++; statTris += sm.triangles;
        }
    }

    void PlaceRoof(Placed p, Transform parent)
    {
        if (!p.def.allowRoof || roofs == null || roofs.Length == 0) return;
        if (rnd.NextDouble() > roofChance) return;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            RoofModule rf = PickW(roofs, WRoof);
            if (rf == null) return;
            ModuleMetrics rm = Metrics(rf.prefab);
            bool fx = rf.frontAxis == LocalAxis.PlusX || rf.frontAxis == LocalAxis.MinusX;
            float rw = fx ? rm.size.z : rm.size.x, rd = fx ? rm.size.x : rm.size.z;
            if (rw > p.w * roofFit || rd > p.d * roofFit) continue;

            Vector3 baseCenter = p.pos - Vector3.up * baseSink;
            Quaternion rot = Quaternion.LookRotation(p.fwd, Vector3.up) * CityUtil.AxisFix(rf.frontAxis);
            Vector3 target = baseCenter + Vector3.up * p.height + p.fwd * rf.frontOffset;
            Vector3 pos = CityUtil.PosFor(CityUtil.BottomAnchor(rm), target, rot, Vector3.one);
            CityUtil.Spawn(rf.prefab, parent, pos, rot, rf.prefab.transform.localScale, stripColliders, batchingStatic);
            statRoof++; statTris += rm.triangles;
            return;
        }
    }

    // ------------------------------------------------------------ vỉa hè, tường chắn, đường nhựa
    MeshData DataFor(Dictionary<int, MeshData> d, int ci)
    {
        MeshData m;
        if (!d.TryGetValue(ci, out m)) { m = new MeshData(); d[ci] = m; }
        return m;
    }

    void AddPad(MeshData m, Pad pd)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt((pd.s1 - pd.s0) / padStep));
        Vector3[] ta = new Vector3[steps + 1], tb = new Vector3[steps + 1], ga = new Vector3[steps + 1], gb = new Vector3[steps + 1];
        for (int k = 0; k <= steps; k++)
        {
            Vector3 P, T;
            Frame(Mathf.Lerp(pd.s0, pd.s1, k / (float)steps), out P, out T);
            Vector3 Rr = Vector3.Cross(Vector3.up, T) * pd.side;
            Vector3 a = P + Rr * pd.t0, b = P + Rr * pd.t1;
            float gy = P.y - cityDrop;
            ta[k] = new Vector3(a.x, gy + curbHeight, a.z);
            tb[k] = new Vector3(b.x, gy + curbHeight, b.z);
            ga[k] = new Vector3(a.x, gy - 0.05f, a.z);
            gb[k] = new Vector3(b.x, gy - 0.05f, b.z);
        }
        for (int k = 0; k < steps; k++)
        {
            Vector3 rr = (tb[k] - ta[k]).normalized;
            m.Quad(ta[k], ta[k + 1], tb[k + 1], tb[k], Vector3.up, uvScale);
            m.Quad(ga[k], ga[k + 1], ta[k + 1], ta[k], -rr, uvScale);
            m.Quad(gb[k], gb[k + 1], tb[k + 1], tb[k], rr, uvScale);
        }
        Vector3 t0 = (ta[1] - ta[0]).normalized, t1 = (ta[steps] - ta[steps - 1]).normalized;
        m.Quad(ga[0], gb[0], tb[0], ta[0], -t0, uvScale);
        m.Quad(ga[steps], gb[steps], tb[steps], ta[steps], t1, uvScale);
    }

    void AddSlab(MeshData m, Slab s)
    {
        Vector3 q0 = s.c - s.ax * s.hx - s.az * s.hz;
        Vector3 q1 = s.c + s.ax * s.hx - s.az * s.hz;
        Vector3 q2 = s.c + s.ax * s.hx + s.az * s.hz;
        Vector3 q3 = s.c - s.ax * s.hx + s.az * s.hz;
        float yt = s.y + curbHeight, yb = s.y - 0.05f;
        Vector3 t0 = new Vector3(q0.x, yt, q0.z), t1 = new Vector3(q1.x, yt, q1.z), t2 = new Vector3(q2.x, yt, q2.z), t3 = new Vector3(q3.x, yt, q3.z);
        Vector3 b0 = new Vector3(q0.x, yb, q0.z), b1 = new Vector3(q1.x, yb, q1.z), b2 = new Vector3(q2.x, yb, q2.z), b3 = new Vector3(q3.x, yb, q3.z);
        m.Quad(t0, t1, t2, t3, Vector3.up, uvScale);
        m.Quad(b0, b1, t1, t0, -s.az, uvScale);
        m.Quad(b1, b2, t2, t1, s.ax, uvScale);
        m.Quad(b2, b3, t3, t2, s.az, uvScale);
        m.Quad(b3, b0, t0, t3, -s.ax, uvScale);
    }

    // Tường bê tông chắn dọc mép ngoài tường chắn đường đua, từ đáy tường xuống nền thành phố
    void AddSkirt(MeshData m, int side, float a, float b)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt((b - a) / padStep));
        Vector3 prevTop = Vector3.zero, prevBot = Vector3.zero;
        float prevU = 0f;
        bool has = false;
        for (int k = 0; k <= steps; k++)
        {
            float s = Mathf.Lerp(a, b, k / (float)steps);
            Vector3 P, T;
            Frame(s, out P, out T);
            Vector3 Rr = Vector3.Cross(Vector3.up, T) * side;
            float lat = side * wallOuter;
            float edgeY = P.y + Mathf.Sin(BankAt(s) * Mathf.Deg2Rad) * lat - 0.3f;
            float botY = P.y - cityDrop - 0.2f;
            Vector3 top = P + Rr * wallOuter;
            top.y = edgeY;
            Vector3 bot = top;
            bot.y = botY;
            float u = s * uvScale;
            if (has && top.y - bot.y > 0.05f && prevTop.y - prevBot.y > 0.05f)
                m.QuadUV(prevBot, bot, top, prevTop,
                         new Vector2(prevU, prevBot.y * uvScale), new Vector2(u, bot.y * uvScale),
                         new Vector2(u, top.y * uvScale), new Vector2(prevU, prevTop.y * uvScale), Rr, Color.white);
            prevTop = top; prevBot = bot; prevU = u; has = true;
        }
    }

    void AddAsphalt(MeshData m, int side, float a, float b, float baseReach, float layersExtent)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt((b - a) / padStep));
        Vector3 prevN = Vector3.zero, prevF = Vector3.zero;
        bool has = false;
        for (int k = 0; k <= steps; k++)
        {
            float s = Mathf.Lerp(a, b, k / (float)steps);
            Vector3 P, T;
            Frame(s, out P, out T);
            Vector3 Rr = Vector3.Cross(Vector3.up, T) * side;
            int idx = IndexAt(s);
            float reach = baseReach;
            float od = ObsDepth(side, s);
            if (od > 0f) reach = Mathf.Max(reach, od + backdropGap + layersExtent + 6f);
            float lim = turn[idx] == side ? Mathf.Max(wallOuter + 0.5f, radius[idx] - curveMargin) : float.MaxValue;
            float t1 = Mathf.Max(wallOuter + 0.5f, Mathf.Min(reach, lim));
            Vector3 n = P + Rr * wallOuter, f = P + Rr * t1;
            float gy = P.y - cityDrop - 0.03f;
            n.y = gy; f.y = gy;
            if (has) m.Quad(prevN, n, f, prevF, Vector3.up, uvScale);
            prevN = n; prevF = f; has = true;
        }
    }

    // ------------------------------------------------------------ ảnh bìa nhiều lớp
    void BuildBackdrops(Dictionary<int, MeshData> bd)
    {
        int layers = Mathf.Max(1, backdropLayers);
        var rr = new System.Random(seed * 7919 + 13);
        for (int zi = 0; zi < zones.Length; zi++)
        {
            CityZone z = zones[zi];
            float zs = Mathf.Clamp01(z.start) * total, ze = Mathf.Clamp01(z.end) * total;
            if (ze - zs < 10f) continue;
            for (int sd = 0; sd < 2; sd++)
            {
                int side = sd == 0 ? -1 : 1;
                if (!SideOn(z, side)) continue;
                float back = zoneBack[zi * 2 + sd];
                if (back <= 0f) continue;

                for (int L = 0; L < layers; L++)
                {
                    float extra = L * backdropLayerSpacing;
                    float baseTb = back + backdropGap + extra;
                    float hBase = backdropHeight + L * backdropHeightStep;
                    Color tint = Color.Lerp(backdropNearTint, backdropFarTint, layers > 1 ? L / (float)(layers - 1) : 0f);
                    float uOff = (float)rr.NextDouble();
                    float s = zs + (float)rr.NextDouble() * backdropBreak.y * (L % 2 == 0 ? 0.3f : 1.2f);
                    int guard = 0;
                    while (s < ze && guard++ < 5000)
                    {
                        float segLen = backdropSegment.x + (float)rr.NextDouble() * (backdropSegment.y - backdropSegment.x);
                        float brk = backdropBreak.x + (float)rr.NextDouble() * (backdropBreak.y - backdropBreak.x);
                        float segEnd = Mathf.Min(ze, s + segLen);
                        float h = hBase * (1f + backdropHeightJitter * ((float)rr.NextDouble() * 2f - 1f));
                        BackdropSegment(bd, side, s, segEnd, baseTb, extra, h, tint, uOff + (float)rr.NextDouble());
                        s = segEnd + brk;
                    }
                }
            }
        }
    }

    void BackdropSegment(Dictionary<int, MeshData> bd, int side, float s0, float s1, float baseTb, float extra,
                         float height, Color tint, float uOff)
    {
        var poly = new List<Vector3>();
        int polyChunk = -1;
        float lastTb = -1f;
        float step = Mathf.Max(2f, backdropStep);
        for (float s = s0; s <= s1 + 0.01f; s += step)
        {
            float tb = baseTb;
            float od = ObsDepth(side, s);
            if (od > 0f) tb = Mathf.Max(tb, od + backdropGap + extra);
            int idx = IndexAt(s);
            bool ok = !(turn[idx] == side && tb > radius[idx] - curveMargin);
            if (!ok || (lastTb >= 0f && Mathf.Abs(tb - lastTb) > 0.75f))
            {
                FlushRibbon(bd, poly, polyChunk, side, height, tint, uOff);
                poly.Clear();
                lastTb = -1f;
                if (!ok) continue;
            }
            Vector3 P, T;
            Frame(s, out P, out T);
            Vector3 pt = P + Vector3.Cross(Vector3.up, T) * (side * tb);
            pt.y = P.y - cityDrop;
            int ci = Mathf.FloorToInt(s / chunkLength);
            if (poly.Count > 0 && ci != polyChunk)
            {
                poly.Add(pt);
                FlushRibbon(bd, poly, polyChunk, side, height, tint, uOff);
                poly.Clear();
            }
            poly.Add(pt);
            polyChunk = ci;
            lastTb = tb;
        }
        FlushRibbon(bd, poly, polyChunk, side, height, tint, uOff);
    }

    void FlushRibbon(Dictionary<int, MeshData> bd, List<Vector3> poly, int chunk, int side, float height, Color tint, float uOff)
    {
        if (poly.Count < 2) return;
        AddRibbon(DataFor(bd, chunk), poly, side, height, tint, uOff);
    }

    void AddRibbon(MeshData m, List<Vector3> poly, int side, float height, Color tint, float uOff)
    {
        float len = 0f;
        for (int i = 0; i < poly.Count - 1; i++)
        {
            Vector3 a = poly[i], b = poly[i + 1];
            Vector3 d = new Vector3(b.x - a.x, 0f, b.z - a.z);
            float seg = d.magnitude;
            if (seg < 0.01f) continue;
            Vector3 inward = (float)(-side) * Vector3.Cross(Vector3.up, d);
            float u0 = uOff + len / backdropTile, u1 = uOff + (len + seg) / backdropTile;
            Vector3 a0 = new Vector3(a.x, a.y - backdropSink, a.z), a1 = new Vector3(a.x, a.y + height, a.z);
            Vector3 b0 = new Vector3(b.x, b.y - backdropSink, b.z), b1 = new Vector3(b.x, b.y + height, b.z);
            m.QuadUV(a0, b0, b1, a1, new Vector2(u0, 0f), new Vector2(u1, 0f), new Vector2(u1, 1f), new Vector2(u0, 1f), inward, tint);
            len += seg;
        }
    }

    void CreateMeshObject(Transform parent, string name, MeshData d, Material mat, bool withColors)
    {
        if (d.v.Count == 0) return;
        if (mat == null) Debug.LogWarning("[City] Chưa gán vật liệu cho " + name + ".");
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);

        Vector3[] local = new Vector3[d.v.Count];
        for (int i = 0; i < local.Length; i++) local[i] = transform.InverseTransformPoint(d.v[i]);

        Mesh mesh = new Mesh { name = "CityGen_" + name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.vertices = local;
        mesh.SetUVs(0, d.uv);
        if (withColors && d.col.Count == d.v.Count) mesh.SetColors(d.col);
        mesh.SetTriangles(d.t, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        if (mat != null) mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
#if UNITY_EDITOR
        UnityEditor.GameObjectUtility.SetStaticEditorFlags(go, UnityEditor.StaticEditorFlags.BatchingStatic);
#endif
    }

    WallPlanes WallsOf(HouseModule def)
    {
        WallPlanes wp;
        if (wallCache.TryGetValue(def, out wp)) return wp;
        wp = CityUtil.MeasureWalls(def.prefab, def.frontAxis, Metrics(def.prefab), wallAreaFraction, wallBin);
        wallCache[def] = wp;
        return wp;
    }

    [ContextMenu("Đo tường module nhà")]
    public void MeasureWallsReport()
    {
        metrics.Clear();
        wallCache.Clear();
        if (houses == null) return;
        foreach (HouseModule h in houses)
        {
            if (h == null || h.prefab == null) continue;
            ModuleMetrics m = Metrics(h.prefab);
            if (!m.valid) continue;
            float w, d;
            Footprint(h, m, out w, out d);
            WallPlanes wp = WallsOf(h);
            if (!wp.valid) { Debug.LogWarning("[City] " + h.label + ": không đo được tường thật, dùng khung bao."); continue; }
            Debug.Log("[City] " + h.label + ": khung bao rộng " + w.ToString("0.0") + " x sâu " + d.ToString("0.0")
                      + " | tường chính cách tâm: trước " + wp.front.ToString("0.00") + " (khung bao " + (d * 0.5f).ToString("0.00")
                      + "), sau " + wp.back.ToString("0.00") + ", phải " + wp.right.ToString("0.00")
                      + " (khung bao " + (w * 0.5f).ToString("0.00") + "), trái " + wp.left.ToString("0.00"));
        }
    }

}