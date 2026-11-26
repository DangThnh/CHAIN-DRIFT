using System.Collections.Generic;
using UnityEngine;

public enum CityBuildingType { Tower, Block, Shop, OldHouse }

[System.Serializable]
public class BuildingSpec
{
    public CityBuildingType type = CityBuildingType.Tower;
    public float weight = 1f;
    public Vector2 width = new Vector2(6f, 9f);
    public Vector2 depth = new Vector2(8f, 12f);
    public Vector2Int floors = new Vector2Int(9, 15);

    public BuildingSpec() { }
    public BuildingSpec(CityBuildingType t, float wt, float w0, float w1, float d0, float d1, int f0, int f1)
    {
        type = t; weight = wt;
        width = new Vector2(w0, w1); depth = new Vector2(d0, d1); floors = new Vector2Int(f0, f1);
    }
}

// Công cụ Editor: chuột phải vào tiêu đề component, chọn Generate City. Kết quả lưu vào scene (mesh tĩnh, không collider).
// Lớp CityChunk nằm trong file CityChunk.cs riêng.
public class CityBuildingGenerator : MonoBehaviour
{
    [Header("Đầu vào")]
    public TrackMeshBuilder track;          // Kéo object Track vào
    public Material facadeMaterial;         // Mat_CityFacade
    public Material paletteMaterial;        // Mat_CityPalette

    [Header("Ngẫu nhiên (cùng seed = cùng thành phố)")]
    public int seed = 12345;

    [Header("Vùng thành phố (0..1 dọc đường; x = bắt đầu, y = kết thúc)")]
    public Vector2[] cityZones = { new Vector2(0f, 0.28f), new Vector2(0.45f, 0.72f) };
    [Range(0f, 1f)] public float density = 0.85f;

    [Header("Đặt công trình")]
    public float setbackMin = 3f;           // khoảng cách từ mép ngoài tường chắn
    public float setbackMax = 14f;
    public float gapMin = 0.5f;             // khe giữa hai nhà dọc đường
    public float gapMax = 3f;
    public float clearanceMargin = 1.5f;    // cách mọi đoạn đường, kể cả đoạn khác của track
    public float groundOffsetY = -0.3f;
    public float chunkLength = 150f;
    public bool castShadows = false;

    [Header("Kích thước (giữ bayWidth : floorHeight = 2 : 3 để cửa sổ không méo)")]
    public float floorHeight = 3f;
    public float bayWidth = 2f;

    [Header("Chi tiết (0 = tối giản, 1 = đầy đủ)")]
    [Range(0f, 1f)] public float detail = 1f;               // nhân mọi xác suất bên dưới
    public int maxTrianglesPerBuilding = 450;               // vượt thì bỏ bớt chi tiết, không bỏ thân nhà
    [Range(0f, 1f)] public float tierChance = 0.45f;        // tòa nhà thu nhỏ theo bậc
    [Range(0f, 1f)] public float balconyChance = 0.6f;
    [Range(0f, 1f)] public float pipeChance = 0.6f;
    [Range(0f, 1f)] public float ductChance = 0.25f;        // ống thông gió lớn ở mặt bên
    [Range(0f, 1f)] public float signChance = 0.5f;         // bảng hiệu treo vuông góc

    [Header("Loại công trình")]
    public BuildingSpec[] specs =
    {
        new BuildingSpec(CityBuildingType.Tower,    3f,  6f,  9f,  8f, 12f, 9, 15),
        new BuildingSpec(CityBuildingType.Block,    3f, 10f, 16f, 10f, 16f, 5,  9),
        new BuildingSpec(CityBuildingType.Shop,     2f,  8f, 14f,  8f, 12f, 2,  4),
        new BuildingSpec(CityBuildingType.OldHouse, 1f,  7f, 10f,  8f, 12f, 1,  2)
    };

    const int cTile = CityAtlasLayout.Terracotta, cSlate = CityAtlasLayout.Slate, cConc = CityAtlasLayout.Concrete,
              cTeal = CityAtlasLayout.Teal, cWhite = CityAtlasLayout.OffWhite;

    // ---------------------------------------------------------------- tạo / xóa
    [ContextMenu("Generate City")]
    public void Generate()
    {
        if (track == null || track.waypointsParent == null || facadeMaterial == null || paletteMaterial == null)
        {
            Debug.LogError("[City] Cần gán Track (TrackMeshBuilder), Facade Material và Palette Material.");
            return;
        }
        if (specs == null || specs.Length == 0) { Debug.LogError("[City] Chưa có loại công trình nào."); return; }

        ClearCity();
        var rnd = new System.Random(seed);
        List<Vector3> pts = track.SamplePath();
        int n = pts.Count;
        if (n < 2) return;

        // Số kiểu mặt tiền và số màu lấy theo kích thước ảnh thật, nên atlas tự vẽ vẫn dùng được
        int styleCount = CityAtlasLayout.GeneratedStyles;
        int paletteCount = CityAtlasLayout.GeneratedPalette;
        Texture ft = TexOf(facadeMaterial);
        if (ft != null) styleCount = Mathf.Max(1, ft.width / CityAtlasLayout.TileW);
        Texture pt = TexOf(paletteMaterial);
        if (pt != null) paletteCount = Mathf.Max(1, pt.width);

        float[] cum = new float[n];
        for (int i = 1; i < n; i++) cum[i] = cum[i - 1] + Vector3.Distance(pts[i - 1], pts[i]);
        float total = cum[n - 1];

        float halfRoad = track.roadWidth * 0.5f + track.wallThickness;
        float roadClear = halfRoad + clearanceMargin;

        Transform root = new GameObject("CityBuildings").transform;
        root.SetParent(transform, false);
        var chunks = new Dictionary<int, Transform>();
        var placed = new List<Vector3>();     // (x, z, bán kính)
        int made = 0;
        long tris = 0;

        for (int s = 0; s < 2; s++)
        {
            float side = s == 0 ? -1f : 1f;
            float d = 0f;
            while (d < total)
            {
                if (!InZone(d / total)) { d += 10f; continue; }
                if (rnd.NextDouble() > density) { d += R(rnd, new Vector2(3f, 8f)); continue; }

                BuildingSpec spec = Pick(rnd);
                float w = R(rnd, spec.width), dep = R(rnd, spec.depth);
                int floors = rnd.Next(spec.floors.x, spec.floors.y + 1);
                float setback = R(rnd, new Vector2(setbackMin, setbackMax));

                float dc = d + w * 0.5f;
                Vector3 tan;
                Vector3 p = PointAt(pts, cum, dc, out tan);
                tan.y = 0f;
                if (tan.sqrMagnitude < 1e-6f) { d += w; continue; }
                tan.Normalize();
                Vector3 right = Vector3.Cross(Vector3.up, tan);
                Vector3 toRoad = -right * side;

                Vector3 center = p + right * (side * (halfRoad + setback + dep * 0.5f));
                center.y = p.y + groundOffsetY;
                float radius = 0.5f * Mathf.Sqrt(w * w + dep * dep);

                if (!Fits(center, radius, pts, roadClear, placed)) { d += 4f; continue; }

                int style = rnd.Next(styleCount);
                int triCount;
                Mesh mesh = BuildMesh(rnd, spec, w, dep, floors, style, styleCount, paletteCount, out triCount);

                int ci = Mathf.FloorToInt(dc / chunkLength);
                Transform parent;
                if (!chunks.TryGetValue(ci, out parent))
                {
                    var cg = new GameObject("CityChunk_" + ci);
                    cg.transform.SetParent(root, false);
                    var cc = cg.AddComponent<CityChunk>();
                    cc.startDist = ci * chunkLength;
                    cc.endDist = (ci + 1) * chunkLength;
                    parent = cg.transform;
                    chunks[ci] = parent;
                }

                var go = new GameObject("Bldg_" + spec.type + "_" + made);
                go.transform.SetParent(parent, false);
                go.transform.SetPositionAndRotation(center, Quaternion.LookRotation(toRoad, Vector3.up));
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = new[] { facadeMaterial, paletteMaterial };
                mr.shadowCastingMode = castShadows
                    ? UnityEngine.Rendering.ShadowCastingMode.On
                    : UnityEngine.Rendering.ShadowCastingMode.Off;
                go.isStatic = true;

                placed.Add(new Vector3(center.x, center.z, radius));
                made++;
                tris += triCount;
                d += w + R(rnd, new Vector2(gapMin, gapMax));
            }
        }
        Debug.Log("[City] Đã sinh " + made + " công trình, " + tris + " tam giác (trung bình "
                  + (made > 0 ? tris / made : 0) + "/nhà), " + chunks.Count + " đoạn. Seed " + seed
                  + ". Atlas: " + styleCount + " kiểu mặt tiền, " + paletteCount + " màu.");
    }

    [ContextMenu("Clear City")]
    public void ClearCity()
    {
        Transform t = transform.Find("CityBuildings");
        if (t == null) return;
        foreach (var mf in t.GetComponentsInChildren<MeshFilter>())
            if (mf.sharedMesh != null) DestroyImmediate(mf.sharedMesh);
        DestroyImmediate(t.gameObject);
    }

    // ---------------------------------------------------------------- hàm phụ chọn và đặt
    static Texture TexOf(Material m)
    {
        if (m == null) return null;
        if (m.HasProperty("_BaseMap")) return m.GetTexture("_BaseMap");
        return m.mainTexture;
    }

    bool InZone(float t)
    {
        if (cityZones == null) return false;
        for (int i = 0; i < cityZones.Length; i++)
            if (t >= cityZones[i].x && t <= cityZones[i].y) return true;
        return false;
    }

    static float R(System.Random r, Vector2 range) { return range.x + (float)r.NextDouble() * (range.y - range.x); }

    BuildingSpec Pick(System.Random rnd)
    {
        float tot = 0f;
        for (int i = 0; i < specs.Length; i++) tot += Mathf.Max(0f, specs[i].weight);
        float r = (float)rnd.NextDouble() * tot;
        for (int i = 0; i < specs.Length; i++)
        {
            r -= Mathf.Max(0f, specs[i].weight);
            if (r <= 0f) return specs[i];
        }
        return specs[specs.Length - 1];
    }

    static Vector3 PointAt(List<Vector3> pts, float[] cum, float d, out Vector3 tan)
    {
        int lo = 0, hi = pts.Count - 1;
        d = Mathf.Clamp(d, 0f, cum[hi]);
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (cum[mid] <= d) lo = mid; else hi = mid;
        }
        float seg = cum[hi] - cum[lo];
        float u = seg > 1e-5f ? (d - cum[lo]) / seg : 0f;
        tan = pts[hi] - pts[lo];
        return Vector3.Lerp(pts[lo], pts[hi], u);
    }

    // Không đè lên bất kỳ đoạn nào của đường (kể cả đoạn khác của track đi ngang qua) và không đè nhà khác
    static bool Fits(Vector3 c, float radius, List<Vector3> pts, float roadClear, List<Vector3> placed)
    {
        float rc = roadClear + radius, rc2 = rc * rc;
        for (int i = 0; i < pts.Count; i++)
        {
            float dx = pts[i].x - c.x, dz = pts[i].z - c.z;
            if (dx * dx + dz * dz < rc2) return false;
        }
        for (int i = 0; i < placed.Count; i++)
        {
            Vector3 q = placed[i];
            float dx = q.x - c.x, dz = q.y - c.z, r = q.z + radius + 0.5f;
            if (dx * dx + dz * dz < r * r) return false;
        }
        return true;
    }

    // ---------------------------------------------------------------- mesh
    class Geo
    {
        public List<Vector3> v = new List<Vector3>();
        public List<Vector2> uv = new List<Vector2>();
        public List<int> walls = new List<int>();   // submesh 0: mặt tiền (atlas)
        public List<int> solid = new List<int>();   // submesh 1: mái, chi tiết (dải màu)
        readonly int pc;

        public Geo(int paletteCount) { pc = Mathf.Max(1, paletteCount); }
        public int Tris { get { return (walls.Count + solid.Count) / 3; } }

        public void Quad(bool isWall, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
                         Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, Vector3 outward)
        {
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) < 0f)
            {
                Vector3 t = b; b = d; d = t;
                Vector2 tu = ub; ub = ud; ud = tu;
            }
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            uv.Add(ua); uv.Add(ub); uv.Add(uc); uv.Add(ud);
            List<int> l = isWall ? walls : solid;
            l.Add(i); l.Add(i + 1); l.Add(i + 2);
            l.Add(i); l.Add(i + 2); l.Add(i + 3);
        }

        public void SolidQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int color, Vector3 outward)
        {
            Vector2 u = CityAtlasLayout.PaletteUV(color, pc);
            Quad(false, a, b, c, d, u, u, u, u, outward);
        }

        public void SolidTri(Vector3 a, Vector3 b, Vector3 c, int color, Vector3 outward)
        {
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) < 0f) { Vector3 t = b; b = c; c = t; }
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c);
            Vector2 u = CityAtlasLayout.PaletteUV(color, pc);
            uv.Add(u); uv.Add(u); uv.Add(u);
            solid.Add(i); solid.Add(i + 1); solid.Add(i + 2);
        }

        // front >= 0: mặt +Z (hướng ra đường) dùng màu riêng. bottom = true: có mặt dưới (cho vật nhìn từ dưới lên)
        public void Box(Vector3 mn, Vector3 mx, int side, int top, int front = -1, bool bottom = false)
        {
            int f = front >= 0 ? front : side;
            SolidQuad(new Vector3(mn.x, mn.y, mx.z), new Vector3(mx.x, mn.y, mx.z), new Vector3(mx.x, mx.y, mx.z), new Vector3(mn.x, mx.y, mx.z), f, Vector3.forward);
            SolidQuad(new Vector3(mx.x, mn.y, mn.z), new Vector3(mn.x, mn.y, mn.z), new Vector3(mn.x, mx.y, mn.z), new Vector3(mx.x, mx.y, mn.z), side, Vector3.back);
            SolidQuad(new Vector3(mx.x, mn.y, mx.z), new Vector3(mx.x, mn.y, mn.z), new Vector3(mx.x, mx.y, mn.z), new Vector3(mx.x, mx.y, mx.z), side, Vector3.right);
            SolidQuad(new Vector3(mn.x, mn.y, mn.z), new Vector3(mn.x, mn.y, mx.z), new Vector3(mn.x, mx.y, mx.z), new Vector3(mn.x, mx.y, mn.z), side, Vector3.left);
            SolidQuad(new Vector3(mn.x, mx.y, mn.z), new Vector3(mn.x, mx.y, mx.z), new Vector3(mx.x, mx.y, mx.z), new Vector3(mx.x, mx.y, mn.z), top, Vector3.up);
            if (bottom)
                SolidQuad(new Vector3(mn.x, mn.y, mn.z), new Vector3(mx.x, mn.y, mn.z), new Vector3(mx.x, mn.y, mx.z), new Vector3(mn.x, mn.y, mx.z), side, Vector3.down);
        }
    }

    static bool Can(Geo g, int budget, int cost) { return g.Tris + cost <= budget; }

    // Màu nhấn: 3 màu bảng hiệu gốc + mọi màu từ ô thứ 9 trở đi của dải màu
    static int Accent(System.Random rnd, int paletteCount)
    {
        int extra = Mathf.Max(0, paletteCount - CityAtlasLayout.NamedColors);
        int k = rnd.Next(3 + extra);
        return k < 3 ? CityAtlasLayout.SignPink + k : CityAtlasLayout.NamedColors + (k - 3);
    }

    // Mỗi nhịp cửa sổ là một quad cao hết tầng, V lặp theo số tầng (texture Repeat) nên rất ít tam giác
    static void Facade(Geo g, Vector3 p0, Vector3 p1, Vector3 outward, int bays, float H, int floors, float u0, float u1)
    {
        Vector3 up = Vector3.up * H;
        for (int k = 0; k < bays; k++)
        {
            Vector3 a = Vector3.Lerp(p0, p1, k / (float)bays);
            Vector3 b = Vector3.Lerp(p0, p1, (k + 1) / (float)bays);
            g.Quad(true, a, b, b + up, a + up,
                   new Vector2(u0, 0f), new Vector2(u1, 0f), new Vector2(u1, floors), new Vector2(u0, floors), outward);
        }
    }

    // Một khối tường bốn mặt, tâm (cx, cz), nửa rộng hw và nửa sâu hd, bắt đầu ở độ cao y0
    void AddTier(Geo g, float cx, float cz, float hw, float hd, float y0, int fl, float u0, float u1)
    {
        float Ht = fl * floorHeight;
        int bx = Mathf.Max(2, Mathf.RoundToInt(hw * 2f / bayWidth));
        int bz = Mathf.Max(2, Mathf.RoundToInt(hd * 2f / bayWidth));
        Facade(g, new Vector3(cx - hw, y0, cz + hd), new Vector3(cx + hw, y0, cz + hd), Vector3.forward, bx, Ht, fl, u0, u1);
        Facade(g, new Vector3(cx + hw, y0, cz - hd), new Vector3(cx - hw, y0, cz - hd), Vector3.back, bx, Ht, fl, u0, u1);
        Facade(g, new Vector3(cx + hw, y0, cz + hd), new Vector3(cx + hw, y0, cz - hd), Vector3.right, bz, Ht, fl, u0, u1);
        Facade(g, new Vector3(cx - hw, y0, cz - hd), new Vector3(cx - hw, y0, cz + hd), Vector3.left, bz, Ht, fl, u0, u1);
    }

    // Không gian cục bộ: +Z hướng ra đường, y từ 0 (mặt đất) lên
    Mesh BuildMesh(System.Random rnd, BuildingSpec spec, float w, float dep, int floors, int style,
                   int styleCount, int pc, out int triCount)
    {
        var g = new Geo(pc);
        float fh = floorHeight, hw = w * 0.5f, hd = dep * 0.5f, det = detail;
        bool oldHouse = spec.type == CityBuildingType.OldHouse;
        bool isTower = spec.type == CityBuildingType.Tower;
        bool isBlock = spec.type == CityBuildingType.Block;
        bool isShop = spec.type == CityBuildingType.Shop;
        int budget = Mathf.Max(60, maxTrianglesPerBuilding);

        float u0, u1;
        CityAtlasLayout.StyleU(style, styleCount, out u0, out u1);

        // ---------- thân nhà (có thể thu nhỏ theo bậc) ----------
        int baseFloors = floors;
        float topCx = 0f, topCz = 0f, topHw = hw, topHd = hd, topY = floors * fh;

        if (!oldHouse && floors >= 8 && rnd.NextDouble() < tierChance * det)
        {
            baseFloors = Mathf.Clamp(Mathf.RoundToInt(floors * R(rnd, new Vector2(0.4f, 0.6f))), 3, floors - 4);
            float shrink = R(rnd, new Vector2(0.65f, 0.8f));
            topHw = hw * shrink; topHd = hd * shrink;
            topCx = (float)(rnd.NextDouble() * 2.0 - 1.0) * (hw - topHw) * 0.6f;
            topCz = -(hd - topHd) * (float)rnd.NextDouble();
            float baseH = baseFloors * fh;

            int style2 = rnd.NextDouble() < 0.5 ? style : rnd.Next(styleCount);
            float v0, v1;
            CityAtlasLayout.StyleU(style2, styleCount, out v0, out v1);

            AddTier(g, 0f, 0f, hw, hd, 0f, baseFloors, u0, u1);
            g.SolidQuad(new Vector3(-hw, baseH, -hd), new Vector3(-hw, baseH, hd), new Vector3(hw, baseH, hd),
                        new Vector3(hw, baseH, -hd), cConc, Vector3.up);          // mái của bậc dưới
            AddTier(g, topCx, topCz, topHw, topHd, baseH, floors - baseFloors, v0, v1);
        }
        else
        {
            AddTier(g, 0f, 0f, hw, hd, 0f, floors, u0, u1);
        }
        float baseHeight = baseFloors * fh;

        // ---------- mái ----------
        if (oldHouse)
        {
            // Mái ngói hai dốc, nóc chạy dọc theo chiều rộng
            float H = floors * fh, o = 0.35f, rh = Mathf.Min(2.2f, hd * 0.4f);
            g.SolidQuad(new Vector3(-hw - o, H, -hd - o), new Vector3(hw + o, H, -hd - o),
                        new Vector3(hw + o, H + rh, 0f), new Vector3(-hw - o, H + rh, 0f), cTile, new Vector3(0f, hd + o, -rh));
            g.SolidQuad(new Vector3(hw + o, H, hd + o), new Vector3(-hw - o, H, hd + o),
                        new Vector3(-hw - o, H + rh, 0f), new Vector3(hw + o, H + rh, 0f), cTile, new Vector3(0f, hd + o, rh));
            g.SolidTri(new Vector3(-hw, H, -hd), new Vector3(-hw, H, hd), new Vector3(-hw, H + rh, 0f), cWhite, Vector3.left);
            g.SolidTri(new Vector3(hw, H, -hd), new Vector3(hw, H, hd), new Vector3(hw, H + rh, 0f), cWhite, Vector3.right);

            if (rnd.NextDouble() < 0.5 * det && Can(g, budget, 10))   // ống khói
            {
                float cx = (rnd.Next(2) == 0 ? -1f : 1f) * hw * 0.5f;
                g.Box(new Vector3(cx - 0.3f, H, -0.3f), new Vector3(cx + 0.3f, H + rh + 0.9f, 0.3f), cConc, cSlate);
            }
        }
        else
        {
            int[] roofColors = { cSlate, cConc, cConc, cTeal };
            int roofCol = roofColors[rnd.Next(roofColors.Length)];
            g.SolidQuad(new Vector3(topCx - topHw, topY, topCz - topHd), new Vector3(topCx - topHw, topY, topCz + topHd),
                        new Vector3(topCx + topHw, topY, topCz + topHd), new Vector3(topCx + topHw, topY, topCz - topHd),
                        roofCol, Vector3.up);

            if (rnd.NextDouble() < 0.7 && Can(g, budget, 10))   // hộp mái (bể nước, cầu thang)
            {
                float bw = R(rnd, new Vector2(1.5f, 3f)), bd = R(rnd, new Vector2(1.5f, 3f)), bh = R(rnd, new Vector2(1.2f, 2.2f));
                float maxX = Mathf.Max(0f, topHw - bw * 0.5f - 0.5f), maxZ = Mathf.Max(0f, topHd - bd * 0.5f - 0.5f);
                float cx = topCx + (float)(rnd.NextDouble() * 2.0 - 1.0) * maxX;
                float cz = topCz + (float)(rnd.NextDouble() * 2.0 - 1.0) * maxZ;
                g.Box(new Vector3(cx - bw * 0.5f, topY, cz - bd * 0.5f), new Vector3(cx + bw * 0.5f, topY + bh, cz + bd * 0.5f), cConc, cSlate);
            }

            if (rnd.NextDouble() < 0.3 * det && Can(g, budget, 10))   // bể nước
            {
                float tw = R(rnd, new Vector2(1.2f, 1.8f)), th = R(rnd, new Vector2(1.4f, 2f));
                float maxX = Mathf.Max(0f, topHw - tw * 0.5f - 0.5f), maxZ = Mathf.Max(0f, topHd - tw * 0.5f - 0.5f);
                float cx = topCx + (float)(rnd.NextDouble() * 2.0 - 1.0) * maxX;
                float cz = topCz + (float)(rnd.NextDouble() * 2.0 - 1.0) * maxZ;
                g.Box(new Vector3(cx - tw * 0.5f, topY, cz - tw * 0.5f), new Vector3(cx + tw * 0.5f, topY + th, cz + tw * 0.5f), cTeal, cSlate);
            }

            if (floors >= 6 && rnd.NextDouble() < 0.4 * det && Can(g, budget, 10))   // ăng-ten
            {
                float cx = topCx + (float)(rnd.NextDouble() * 2.0 - 1.0) * Mathf.Max(0f, topHw - 0.6f);
                float cz = topCz + (float)(rnd.NextDouble() * 2.0 - 1.0) * Mathf.Max(0f, topHd - 0.6f);
                g.Box(new Vector3(cx - 0.05f, topY, cz - 0.05f), new Vector3(cx + 0.05f, topY + R(rnd, new Vector2(3f, 5f)), cz + 0.05f), cSlate, cSlate);
            }

            if ((isTower || isBlock) && floors >= 5 && rnd.NextDouble() < 0.35 * det && Can(g, budget, 30))   // biển hiệu lớn trên mái
            {
                float sw = Mathf.Min(6f, R(rnd, new Vector2(topHw, topHw * 1.8f))), sh = R(rnd, new Vector2(2f, 3f));
                float z = topCz + topHd - 0.8f, px = sw * 0.4f;
                g.Box(new Vector3(topCx - px - 0.12f, topY, z - 0.12f), new Vector3(topCx - px + 0.12f, topY + 0.8f, z + 0.12f), cSlate, cSlate);
                g.Box(new Vector3(topCx + px - 0.12f, topY, z - 0.12f), new Vector3(topCx + px + 0.12f, topY + 0.8f, z + 0.12f), cSlate, cSlate);
                g.Box(new Vector3(topCx - sw * 0.5f, topY + 0.8f, z - 0.15f), new Vector3(topCx + sw * 0.5f, topY + 0.8f + sh, z + 0.15f),
                      cSlate, cSlate, Accent(rnd, pc));
            }
        }

        // ---------- mặt tiền cửa hàng (tầng trệt) ----------
        bool store = isShop || rnd.NextDouble() < (oldHouse ? 0.3 : 0.5) * det;
        if (store && Can(g, budget, 40))
        {
            int[] panelColors = { cSlate, cTeal, cTile };
            int panelCol = panelColors[rnd.Next(panelColors.Length)];
            g.Box(new Vector3(-hw * 0.92f, 0f, hd), new Vector3(hw * 0.92f, fh * 0.95f, hd + 0.06f), cSlate, cSlate, panelCol);

            int awn = Accent(rnd, pc);   // mái hiên
            g.Box(new Vector3(-hw * 0.96f, fh * 1.02f, hd), new Vector3(hw * 0.96f, fh * 1.16f, hd + 1.4f), awn, awn, -1, true);

            g.Box(new Vector3(-hw * 0.8f, fh * 1.3f, hd), new Vector3(hw * 0.8f, fh * 1.3f + 0.9f, hd + 0.16f),
                  cSlate, cSlate, Accent(rnd, pc));   // bảng hiệu ngang
        }

        // ---------- ban công chạy dọc mặt tiền ----------
        if (!oldHouse && baseFloors >= 3 && rnd.NextDouble() < balconyChance * det * (isShop ? 0.3 : 1.0))
        {
            int step = rnd.Next(1, 3);
            int startF = 1 + rnd.Next(step);
            for (int f = startF; f < baseFloors; f += step)
            {
                if (!Can(g, budget, 24)) break;
                float y = f * fh;
                g.Box(new Vector3(-hw, y, hd), new Vector3(hw, y + 0.12f, hd + 0.9f), cConc, cConc, -1, true);
                g.Box(new Vector3(-hw, y + 0.95f, hd + 0.84f), new Vector3(hw, y + 1.03f, hd + 0.9f), cSlate, cSlate);
            }
        }

        // ---------- ống nước dọc ở góc nhà ----------
        if (rnd.NextDouble() < pipeChance * det)
        {
            for (int sgn = -1; sgn <= 1; sgn += 2)
            {
                if (rnd.NextDouble() > 0.55 || !Can(g, budget, 10)) continue;
                float x = sgn * (hw - 0.25f);
                g.Box(new Vector3(x - 0.07f, 0f, hd), new Vector3(x + 0.07f, baseHeight, hd + 0.14f), cConc, cSlate);
            }
        }

        // ---------- ống thông gió lớn ở mặt bên ----------
        if ((isTower || isBlock) && rnd.NextDouble() < ductChance * det && Can(g, budget, 10))
        {
            float sx = rnd.Next(2) == 0 ? 1f : -1f;
            float z = R(rnd, new Vector2(-hd + 0.8f, hd - 0.8f));
            float h = baseHeight * R(rnd, new Vector2(0.5f, 0.9f));
            Vector3 a = new Vector3(sx * hw, 0f, z - 0.3f), b = new Vector3(sx * hw + sx * 0.5f, h, z + 0.3f);
            g.Box(Vector3.Min(a, b), Vector3.Max(a, b), cConc, cSlate);
        }

        // ---------- bảng hiệu treo vuông góc ----------
        if (rnd.NextDouble() < signChance * det)
        {
            int ns = 1 + rnd.Next(2);
            for (int i = 0; i < ns; i++)
            {
                if (!Can(g, budget, 10)) break;
                float x = (rnd.Next(2) == 0 ? -1f : 1f) * (hw - 0.3f);
                float y0 = R(rnd, new Vector2(2.2f, 4.2f)), h = R(rnd, new Vector2(1.4f, 2.6f)), len = R(rnd, new Vector2(1f, 1.6f));
                g.Box(new Vector3(x - 0.07f, y0, hd), new Vector3(x + 0.07f, y0 + h, hd + len), Accent(rnd, pc), cSlate, cSlate);
            }
        }

        // ---------- cục nóng điều hòa ----------
        if (baseFloors >= 2)
        {
            int acMax = Mathf.RoundToInt((1f + baseFloors * 0.7f) * det);
            int acN = acMax > 0 ? rnd.Next(0, acMax + 1) : 0;
            for (int i = 0; i < acN; i++)
            {
                if (!Can(g, budget, 10)) break;
                int f = 1 + rnd.Next(Mathf.Max(1, baseFloors - 1));
                float y = f * fh + 0.35f;
                if (rnd.NextDouble() < 0.7)
                {
                    float x = R(rnd, new Vector2(-hw + 0.7f, hw - 0.7f));
                    g.Box(new Vector3(x - 0.4f, y, hd), new Vector3(x + 0.4f, y + 0.5f, hd + 0.35f), cWhite, cWhite, cConc);
                }
                else
                {
                    float sx = rnd.Next(2) == 0 ? 1f : -1f;
                    float z = R(rnd, new Vector2(-hd + 0.7f, hd - 0.7f));
                    Vector3 a = new Vector3(sx * hw, y, z - 0.4f), b = new Vector3(sx * hw + sx * 0.35f, y + 0.5f, z + 0.4f);
                    g.Box(Vector3.Min(a, b), Vector3.Max(a, b), cWhite, cWhite);
                }
            }
        }

        triCount = g.Tris;
        var m = new Mesh { name = "Bldg" };
        m.SetVertices(g.v);
        m.SetUVs(0, g.uv);
        m.subMeshCount = 2;
        m.SetTriangles(g.walls, 0);
        m.SetTriangles(g.solid, 1);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }
}