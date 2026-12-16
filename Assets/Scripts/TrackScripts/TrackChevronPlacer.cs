using System.Collections.Generic;
using UnityEngine;

// Đặt biển chevron trước và dọc các khúc cua lớn. Chuột phải vào tiêu đề component: "Generate Chevrons", "Clear Chevrons".
// Khúc cua = đoạn có góc quay >= minAngle trong một cửa sổ dài windowLength mét.
// Để trống prefab thì dùng biển giả (cột, bảng, mũi tên). Prefab cần hướng MẶT BIỂN về +Z, đáy ở gốc.
public class TrackChevronPlacer : MonoBehaviour
{
    [Header("Đầu vào")]
    public TrackMeshBuilder track;
    public GameObject chevronLeft;       // mũi tên chỉ cua TRÁI
    public GameObject chevronRight;      // chỉ cua PHẢI. Để trống = dùng chevronLeft lật gương
    public Material boardMaterial;       // chỉ cho biển giả (không bắt buộc)
    public Material markMaterial;
    public float prefabScale = 1f;

    [Header("Phát hiện khúc cua")]
    public float windowLength = 30f;
    public float minAngle = 20f;         // độ. Dưới mức này trong cửa sổ thì không có biển
    public float mergeGap = 25f;         // hai khúc cua cùng chiều cách nhau dưới mức này thì gộp

    [Header("Vị trí biển")]
    public float warnDistance = 45f;     // biển cảnh báo trước đầu khúc cua (m)
    public float alongSpacing = 20f;     // khoảng cách các biển dọc khúc cua. 0 = chỉ biển cảnh báo
    public int maxAlong = 8;
    public float sideOffset = 2.5f;      // ngoài mép tường chắn
    [Range(0f, 80f)] public float warnFaceYaw = 20f;
    [Range(0f, 80f)] public float alongFaceYaw = 45f;

    struct Curve { public int sign; public float sStart, sEnd; }

    List<Vector3> ptsC;
    float[] cumC, bankC;
    float wallOuterC;

    [ContextMenu("Generate Chevrons")]
    public void Generate()
    {
        if (track == null || track.waypointsParent == null || track.waypointsParent.childCount < 2)
        {
            Debug.LogError("[Chevron] Cần gán Track có waypoint.");
            return;
        }
        Clear();
        ptsC = track.SamplePath();
        int n = ptsC.Count;
        if (n < 4) return;
        bankC = track.ComputeBanks();
        if (bankC.Length != n) bankC = new float[n];
        wallOuterC = track.roadWidth * 0.5f + (track.buildWalls ? track.wallThickness : 0f);

        cumC = new float[n];
        float[] head = new float[n];
        for (int i = 1; i < n; i++) cumC[i] = cumC[i - 1] + Vector3.Distance(ptsC[i - 1], ptsC[i]);
        for (int i = 0; i < n; i++)
        {
            Vector3 t = ptsC[Mathf.Min(i + 1, n - 1)] - ptsC[Mathf.Max(i - 1, 0)];
            t.y = 0f;
            head[i] = t.sqrMagnitude < 1e-6f ? (i > 0 ? head[i - 1] : 0f) : Mathf.Atan2(t.x, t.z) * Mathf.Rad2Deg;
        }
        float totalLen = cumC[n - 1];

        float[] turnAng = new float[n];
        int j = 0;
        for (int i = 0; i < n; i++)
        {
            float target = cumC[i] + Mathf.Max(5f, windowLength);
            if (target > totalLen) { turnAng[i] = 0f; continue; }
            if (j < i) j = i;
            while (j < n - 1 && cumC[j] < target) j++;
            turnAng[i] = Mathf.DeltaAngle(head[i], head[j]);   // dương = rẽ phải
        }

        var curves = new List<Curve>();
        int k = 0;
        while (k < n)
        {
            if (Mathf.Abs(turnAng[k]) < minAngle) { k++; continue; }
            int sign = turnAng[k] > 0f ? 1 : -1;
            int start = k;
            while (k < n && Mathf.Abs(turnAng[k]) >= minAngle && (turnAng[k] > 0f ? 1 : -1) == sign) k++;
            float sStart = cumC[start];
            float sEnd = Mathf.Min(totalLen, cumC[k - 1] + windowLength);
            if (curves.Count > 0)
            {
                Curve prev = curves[curves.Count - 1];
                if (prev.sign == sign && sStart - prev.sEnd < mergeGap)
                {
                    prev.sEnd = sEnd;
                    curves[curves.Count - 1] = prev;
                    continue;
                }
            }
            curves.Add(new Curve { sign = sign, sStart = sStart, sEnd = sEnd });
        }

        Transform root = new GameObject("ChevronsGenerated").transform;
        root.SetParent(transform, false);
        int signs = 0;
        foreach (Curve c in curves)
        {
            int outer = c.sign > 0 ? -1 : 1;           // cua phải: mép ngoài là bên trái
            bool leftTurn = c.sign < 0;
            PlaceSign(root, Mathf.Max(0f, c.sStart - warnDistance), outer, leftTurn, warnFaceYaw);
            signs++;
            if (alongSpacing > 1f)
            {
                int m = 0;
                for (float s = c.sStart + alongSpacing * 0.5f; s <= c.sEnd && m < maxAlong; s += alongSpacing, m++)
                {
                    PlaceSign(root, s, outer, leftTurn, alongFaceYaw);
                    signs++;
                }
            }
            Debug.Log("[Chevron] Khúc cua " + (leftTurn ? "TRÁI" : "PHẢI") + " từ " + c.sStart.ToString("0") + " m, dài khoảng "
                      + (c.sEnd - c.sStart).ToString("0") + " m.");
        }
        Debug.Log("[Chevron] Đã đặt " + signs + " biển cho " + curves.Count + " khúc cua.");
    }

    [ContextMenu("Clear Chevrons")]
    public void Clear()
    {
        Transform t = transform.Find("ChevronsGenerated");
        if (t != null) DestroyImmediate(t.gameObject);
    }

    void Sample(float s, out Vector3 P, out Vector3 T, out float bankDeg)
    {
        s = Mathf.Clamp(s, 0f, cumC[cumC.Length - 1]);
        int lo = 0, hi = ptsC.Count - 1;
        while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (cumC[mid] <= s) lo = mid; else hi = mid; }
        float seg = cumC[hi] - cumC[lo];
        float u = seg > 1e-5f ? (s - cumC[lo]) / seg : 0f;
        P = Vector3.Lerp(ptsC[lo], ptsC[hi], u);
        Vector3 t = ptsC[hi] - ptsC[lo];
        t.y = 0f;
        T = t.sqrMagnitude < 1e-6f ? Vector3.forward : t.normalized;
        bankDeg = Mathf.Lerp(bankC[lo], bankC[hi], u);
    }

    void PlaceSign(Transform root, float s, int outer, bool leftTurn, float yaw)
    {
        Vector3 P, T;
        float bk;
        Sample(s, out P, out T, out bk);
        Vector3 right = Vector3.Cross(Vector3.up, T);
        float lat = outer * (wallOuterC + sideOffset);
        Vector3 pos = P + right * lat;
        pos.y = P.y + Mathf.Sin(bk * Mathf.Deg2Rad) * lat;
        // Mặt biển hướng về phía người lái đang tới, xoay nhẹ về phía lòng đường
        Vector3 dir = (-T + right * (-outer * Mathf.Tan(yaw * Mathf.Deg2Rad))).normalized;
        Quaternion rot = Quaternion.LookRotation(dir, Vector3.up);

        GameObject prefab = leftTurn ? chevronLeft : chevronRight;
        bool mirror = false;
        if (prefab == null)
        {
            prefab = leftTurn ? chevronRight : chevronLeft;
            mirror = prefab != null;
        }
        GameObject go;
        if (prefab != null)
        {
            Vector3 sc = prefab.transform.localScale * prefabScale;
            if (mirror) sc.x = -sc.x;
            go = CityUtil.Spawn(prefab, root, pos, rot, sc, true, false);
        }
        else
        {
            go = MakePlaceholder(leftTurn);
            go.transform.SetParent(root, false);
            go.transform.SetPositionAndRotation(pos, rot);
            go.transform.localScale = Vector3.one * prefabScale;
        }
        go.name = (leftTurn ? "Chevron_L_" : "Chevron_R_") + Mathf.RoundToInt(s);
    }

    // Biển giả: cột, bảng, hai thanh tạo mũi tên. Với người nhìn từ phía trước (mặt +Z), mũi tên trái có đỉnh nằm bên trái.
    GameObject MakePlaceholder(bool left)
    {
        GameObject rootGo = new GameObject(left ? "ChevronPlaceholder_L" : "ChevronPlaceholder_R");
        Transform root = rootGo.transform;
        Part(root, "Post", new Vector3(0f, 0.65f, 0f), new Vector3(0.15f, 1.3f, 0.15f), 0f, boardMaterial);
        Part(root, "Board", new Vector3(0f, 2.1f, 0f), new Vector3(1.8f, 1.8f, 0.1f), 0f, boardMaterial);
        Transform arrow = new GameObject("Arrow").transform;
        arrow.SetParent(root, false);
        arrow.localScale = new Vector3(left ? 1f : -1f, 1f, 1f);
        Part(arrow, "ArmUp", new Vector3(0.032f, 2.418f, 0.08f), new Vector3(0.9f, 0.2f, 0.06f), 135f, markMaterial);
        Part(arrow, "ArmDown", new Vector3(0.032f, 1.782f, 0.08f), new Vector3(0.9f, 0.2f, 0.06f), -135f, markMaterial);
        return rootGo;
    }

    static void Part(Transform parent, string name, Vector3 pos, Vector3 scale, float rotZ, Material mat)
    {
        GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.name = name;
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localRotation = Quaternion.Euler(0f, 0f, rotZ);
        g.transform.localScale = scale;
        Collider c = g.GetComponent<Collider>();
        if (c != null) DestroyImmediate(c);
        if (mat != null) g.GetComponent<MeshRenderer>().sharedMaterial = mat;
    }
}