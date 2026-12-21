using System.Collections.Generic;
using UnityEngine;

public class TrackTrapPlacer : MonoBehaviour
{
    [System.Serializable]
    public class Rule
    {
        public string label = "Bẫy";
        public GameObject prefab;
        [Range(0f, 1f)] public float from = 0.05f;      // phần trăm chiều dài track
        [Range(0f, 1f)] public float to = 0.95f;
        public int count = 10;                          // số điểm đặt
        public int clusterSize = 1;                     // số vật mỗi điểm (cụm thùng, hàng rào...)
        public float clusterSpacing = 3.5f;             // khoảng cách ngang giữa các vật trong cụm
        public Vector2 lateral = new Vector2(-4f, 4f);  // vị trí ngang (m) so với đường tim, dương = bên phải
        public bool randomYaw = false;
        public float yOffset = 0.02f;
        public float minGap = 60f;                      // khoảng cách tối thiểu giữa hai điểm cùng luật (m)
    }

    public TrackMeshBuilder track;
    public Rule[] rules;
    public int seed = 99;
    public float clearStart = 150f;       // chừa đoạn xuất phát (m)
    public float clearEnd = 80f;
    public float globalMinGap = 25f;      // khoảng cách tối thiểu giữa MỌI bẫy (m)

    List<Vector3> pts;
    float[] cum, bank;
    float total;

    [ContextMenu("Place Traps")]
    public void Place()
    {
        if (track == null || track.waypointsParent == null || track.waypointsParent.childCount < 2)
        {
            Debug.LogError("[Traps] Cần gán Track có waypoint.");
            return;
        }
        if (rules == null || rules.Length == 0) { Debug.LogError("[Traps] Chưa có luật nào."); return; }

        Clear();
        pts = track.SamplePath();
        bank = track.ComputeBanks();
        int n = pts.Count;
        if (bank.Length != n) bank = new float[n];
        cum = new float[n];
        for (int i = 1; i < n; i++) cum[i] = cum[i - 1] + Vector3.Distance(pts[i - 1], pts[i]);
        total = cum[n - 1];

        var rnd = new System.Random(seed);
        Transform root = new GameObject("TrapsGenerated").transform;
        root.SetParent(transform, false);
        var placedAll = new List<float>();
        float half = track.roadWidth * 0.5f - 1.2f;
        int made = 0;

        for (int ri = 0; ri < rules.Length; ri++)
        {
            Rule r = rules[ri];
            if (r.prefab == null) { Debug.LogWarning("[Traps] Luật '" + r.label + "' chưa gán prefab."); continue; }
            var placedRule = new List<float>();
            float a = Mathf.Max(clearStart, r.from * total), b = Mathf.Min(total - clearEnd, r.to * total);
            if (b - a < 20f) continue;

            for (int k = 0; k < r.count; k++)
            {
                float s = -1f;
                for (int attempt = 0; attempt < 40; attempt++)
                {
                    float c = a + (float)rnd.NextDouble() * (b - a);
                    if (Far(placedRule, c, r.minGap) && Far(placedAll, c, globalMinGap)) { s = c; break; }
                }
                if (s < 0f) continue;
                placedRule.Add(s);
                placedAll.Add(s);

                float baseLat = Mathf.Lerp(r.lateral.x, r.lateral.y, (float)rnd.NextDouble());
                int cs = Mathf.Max(1, r.clusterSize);
                for (int c = 0; c < cs; c++)
                {
                    float lat = Mathf.Clamp(baseLat + (c - (cs - 1) * 0.5f) * r.clusterSpacing, -half, half);
                    float yaw = r.randomYaw ? (float)rnd.NextDouble() * 360f : 0f;
                    Spawn(r, root, s, lat, yaw);
                    made++;
                }
            }
        }
        Debug.Log("[Traps] Đã đặt " + made + " vật bẫy, seed " + seed + ".");
    }

    [ContextMenu("Clear Traps")]
    public void Clear()
    {
        Transform t = transform.Find("TrapsGenerated");
        if (t != null) DestroyImmediate(t.gameObject);
    }

    static bool Far(List<float> list, float s, float gap)
    {
        for (int i = 0; i < list.Count; i++) if (Mathf.Abs(list[i] - s) < gap) return false;
        return true;
    }

    void Spawn(Rule r, Transform root, float s, float lat, float yaw)
    {
        int lo = 0, hi = pts.Count - 1;
        s = Mathf.Clamp(s, 0f, total);
        while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (cum[mid] <= s) lo = mid; else hi = mid; }
        float seg = cum[hi] - cum[lo];
        float u = seg > 1e-5f ? (s - cum[lo]) / seg : 0f;
        Vector3 P = Vector3.Lerp(pts[lo], pts[hi], u);
        float bk = Mathf.Lerp(bank[lo], bank[hi], u);
        Vector3 tan = pts[hi] - pts[lo];
        tan.y = 0f;
        if (tan.sqrMagnitude < 1e-6f) tan = Vector3.forward;
        tan.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, tan);

        Vector3 pos = P + right * lat;
        pos.y = P.y + Mathf.Sin(bk * Mathf.Deg2Rad) * lat + r.yOffset;
        Quaternion rot = Quaternion.LookRotation(tan, Vector3.up) * Quaternion.Euler(0f, 0f, bk);
        if (r.randomYaw) rot = Quaternion.AngleAxis(yaw, Vector3.up) * rot;

        GameObject go;
#if UNITY_EDITOR
        go = UnityEditor.PrefabUtility.InstantiatePrefab(r.prefab, root) as GameObject;
        if (go == null) return;
#else
        go = Instantiate(r.prefab, root);
#endif
        go.transform.SetPositionAndRotation(pos, rot);
    }
}