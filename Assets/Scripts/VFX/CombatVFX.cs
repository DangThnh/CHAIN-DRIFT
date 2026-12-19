using System.Collections.Generic;
using UnityEngine;

// Hiệu ứng chiến đấu dùng chung: lửa nòng súng, đường đạn, tia lửa, đạn trúng, nổ, vệt khói tên lửa.
// Gắn lên MỘT object trong scene (ví dụ [MATCH_MANAGER]). Chỉ là hiệu ứng cục bộ, không đồng bộ mạng.
public class CombatVFX : MonoBehaviour
{
    public static CombatVFX Instance { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Instance = null; }

    [Header("Vật liệu (BẮT BUỘC): dùng vật liệu shader ChainDrift/DriftToon (Mat_DriftSmoke), Opaque, Alpha Clipping")]
    public Material toonMaterial;

    [Header("Chung")]
    public float effectDistance = 220f;                // xa camera hơn mức này thì không sinh hiệu ứng
    [Range(0.2f, 3f)] public float intensity = 1f;     // nhân số hạt (hạ xuống cho máy yếu)
    public bool steppedMotion = true;

    [Header("Màu")]
    public Color flashColor = new Color(1f, 0.92f, 0.55f);
    public Color sparkColor = new Color(1f, 0.72f, 0.20f);
    public Color fireColor = new Color(1f, 0.55f, 0.12f);
    public Color fireShade = new Color(0.72f, 0.16f, 0.08f);
    public Color smokeColor = new Color(0.58f, 0.58f, 0.62f);
    public Color smokeShade = new Color(0.25f, 0.25f, 0.30f);
    public Color ringColor = new Color(1f, 0.95f, 0.80f);

    ParticleSystem flashPS, sparkPS, tracerPS, fireBlobPS, smokeBlobPS, ringPS;
    Material matFlash, matSpark, matFire, matSmoke, matRing;
    Texture2D starTex, ringTex;
    Mesh blobMesh;
    float nextTrail;

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        if (toonMaterial == null)
        {
            Debug.LogWarning("[CombatVFX] Chưa gán Toon Material, bỏ qua hiệu ứng chiến đấu.");
            enabled = false;
            return;
        }
        Instance = this;

        starTex = MakeStarTex(8, 0.30f, 32);
        ringTex = MakeRingTex(64);
        blobMesh = MakeBlobMesh();

        matFlash = Mk(starTex, flashColor, flashColor, 0f);
        matSpark = Mk(Texture2D.whiteTexture, sparkColor, sparkColor, 0f);
        matFire = Mk(Texture2D.whiteTexture, fireColor, fireShade, 1f);
        matSmoke = Mk(Texture2D.whiteTexture, smokeColor, smokeShade, 1f);
        matRing = Mk(ringTex, ringColor, ringColor, 0f);

        flashPS = Make("Flash", matFlash, 48, ParticleSystemRenderMode.Billboard, null, false, 0f);
        sparkPS = Make("Spark", matSpark, 320, ParticleSystemRenderMode.Stretch, null, false, 0.8f);
        tracerPS = Make("Tracer", matSpark, 64, ParticleSystemRenderMode.Stretch, null, false, 0f);
        fireBlobPS = Make("Fire", matFire, 80, ParticleSystemRenderMode.Mesh, blobMesh, true, 0f);
        smokeBlobPS = Make("Smoke", matSmoke, 64, ParticleSystemRenderMode.Mesh, blobMesh, true, 0f);
        ringPS = Make("Ring", matRing, 8, ParticleSystemRenderMode.HorizontalBillboard, null, false, 0f);

        var sr = sparkPS.GetComponent<ParticleSystemRenderer>();
        sr.lengthScale = 1.2f; sr.velocityScale = 0.05f;
        var tr = tracerPS.GetComponent<ParticleSystemRenderer>();
        tr.lengthScale = 1f; tr.velocityScale = 0.012f;

        SetSize(flashPS, Curve(steppedMotion, new[] { 0f, 0.5f, 1f }, new[] { 0.6f, 1f, 0.3f }));
        SetSize(sparkPS, AnimationCurve.Linear(0f, 1f, 1f, 0.1f));
        SetSize(tracerPS, AnimationCurve.Linear(0f, 1f, 1f, 1f));
        SetSize(fireBlobPS, Curve(steppedMotion, new[] { 0f, 0.2f, 0.6f, 1f }, new[] { 0.5f, 1f, 0.9f, 0.15f }));
        SetSize(smokeBlobPS, Curve(steppedMotion, new[] { 0f, 0.3f, 1f }, new[] { 0.4f, 1f, 0.2f }));
        SetSize(ringPS, AnimationCurve.Linear(0f, 0.15f, 1f, 1f));
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (starTex != null) Destroy(starTex);
        if (ringTex != null) Destroy(ringTex);
        if (blobMesh != null) Destroy(blobMesh);
        if (matFlash != null) Destroy(matFlash);
        if (matSpark != null) Destroy(matSpark);
        if (matFire != null) Destroy(matFire);
        if (matSmoke != null) Destroy(matSmoke);
        if (matRing != null) Destroy(matRing);
    }

    bool Near(Vector3 p)
    {
        Camera cam = Camera.main;
        return cam == null || (cam.transform.position - p).sqrMagnitude < effectDistance * effectDistance;
    }

    // ---------------------------------------------------------------- API
    public static void Muzzle(Vector3 pos, Vector3 dir)
    {
        CombatVFX v = Instance;
        if (v == null || !v.Near(pos)) return;
        if (dir.sqrMagnitude < 1e-4f) dir = Vector3.forward;
        dir.Normalize();
        v.Emit2D(v.flashPS, pos + dir * 0.3f, Vector3.zero, Random.Range(1.1f, 1.7f), 0.06f, Random.Range(0f, 360f));
        int n = Mathf.Max(1, Mathf.RoundToInt(3f * v.intensity));
        for (int i = 0; i < n; i++)
        {
            Vector3 d = (dir + Random.insideUnitSphere * 0.35f).normalized;
            v.Emit2D(v.sparkPS, pos, d * Random.Range(10f, 26f), Random.Range(0.08f, 0.15f), Random.Range(0.12f, 0.25f), 0f);
        }
        v.Emit3D(v.smokeBlobPS, pos + dir * 0.4f, dir * 2.2f + Vector3.up * 0.7f, Random.Range(0.35f, 0.55f), Random.Range(0.35f, 0.55f));
    }

    public static void Tracer(Vector3 from, Vector3 to)
    {
        CombatVFX v = Instance;
        if (v == null || !v.Near(from)) return;
        Vector3 d = to - from;
        float dist = d.magnitude;
        if (dist < 1f) return;
        const float speed = 240f;
        v.Emit2D(v.tracerPS, from, d / dist * speed, 0.11f, Mathf.Max(0.03f, dist / speed), 0f);
    }

    public static void Hit(Vector3 pos, Vector3 normal, bool onTarget)
    {
        CombatVFX v = Instance;
        if (v == null || !v.Near(pos)) return;
        if (normal.sqrMagnitude < 1e-4f) normal = Vector3.up;
        normal.Normalize();
        v.Emit2D(v.flashPS, pos + normal * 0.2f, Vector3.zero, onTarget ? 1.2f : 0.8f, 0.07f, Random.Range(0f, 360f));
        int n = Mathf.Max(2, Mathf.RoundToInt((onTarget ? 8f : 5f) * v.intensity));
        for (int i = 0; i < n; i++)
        {
            Vector3 d = (normal + Random.insideUnitSphere * 0.7f).normalized;
            v.Emit2D(v.sparkPS, pos, d * Random.Range(5f, 15f), Random.Range(0.08f, 0.16f), Random.Range(0.15f, 0.35f), 0f);
        }
        if (onTarget) v.Emit3D(v.fireBlobPS, pos + normal * 0.3f, normal * 1.5f, Random.Range(0.45f, 0.7f), Random.Range(0.2f, 0.35f));
    }

    public static void Sparks(Vector3 pos, Vector3 dir, int count)
    {
        CombatVFX v = Instance;
        if (v == null || !v.Near(pos)) return;
        if (dir.sqrMagnitude < 1e-4f) dir = Vector3.up;
        dir.Normalize();
        int n = Mathf.Max(1, Mathf.RoundToInt(count * v.intensity));
        for (int i = 0; i < n; i++)
        {
            Vector3 d = (dir + Random.insideUnitSphere * 0.8f).normalized;
            v.Emit2D(v.sparkPS, pos, d * Random.Range(6f, 16f), Random.Range(0.1f, 0.2f), Random.Range(0.18f, 0.4f), 0f);
        }
    }

    public static void Trail(Vector3 pos)
    {
        CombatVFX v = Instance;
        if (v == null || Time.time < v.nextTrail || !v.Near(pos)) return;
        v.nextTrail = Time.time + 0.035f;
        v.Emit3D(v.smokeBlobPS, pos, Vector3.up * 0.8f + Random.insideUnitSphere * 0.4f, Random.Range(0.5f, 0.9f), Random.Range(0.5f, 0.8f));
        if (Random.value < 0.5f)
            v.Emit3D(v.fireBlobPS, pos, Random.insideUnitSphere * 0.3f, Random.Range(0.35f, 0.55f), 0.18f);
    }

    public static void Explosion(Vector3 pos, float scale)
    {
        CombatVFX v = Instance;
        if (v == null || !v.Near(pos)) return;
        scale = Mathf.Max(0.2f, scale);
        float k = v.intensity;

        v.Emit2D(v.flashPS, pos + Vector3.up * 0.5f * scale, Vector3.zero, 4.2f * scale, 0.16f, Random.Range(0f, 360f));
        v.Emit2D(v.ringPS, pos + Vector3.up * 0.25f, Vector3.zero, 16f * scale, 0.4f, Random.Range(0f, 360f));

        int nFire = Mathf.Max(3, Mathf.RoundToInt(9f * k));
        for (int i = 0; i < nFire; i++)
        {
            Vector3 d = Random.onUnitSphere;
            d.y = Mathf.Abs(d.y) * 0.8f + 0.1f;
            v.Emit3D(v.fireBlobPS, pos + d * 0.6f * scale, d * Random.Range(3f, 9f) * scale,
                     Random.Range(1.3f, 2.5f) * scale, Random.Range(0.45f, 0.75f));
        }
        int nSmoke = Mathf.Max(2, Mathf.RoundToInt(7f * k));
        for (int i = 0; i < nSmoke; i++)
        {
            Vector3 d = new Vector3(Random.Range(-1f, 1f), Random.Range(0.6f, 1.4f), Random.Range(-1f, 1f));
            v.Emit3D(v.smokeBlobPS, pos + new Vector3(Random.Range(-1f, 1f), 0.3f, Random.Range(-1f, 1f)) * scale,
                     d * Random.Range(1.2f, 3f) * scale, Random.Range(1.6f, 3f) * scale, Random.Range(0.9f, 1.5f));
        }
        int nSpark = Mathf.Max(6, Mathf.RoundToInt(22f * k));
        for (int i = 0; i < nSpark; i++)
        {
            Vector3 d = Random.onUnitSphere;
            d.y = Mathf.Abs(d.y) + 0.2f;
            v.Emit2D(v.sparkPS, pos, d.normalized * Random.Range(9f, 24f) * scale,
                     Random.Range(0.14f, 0.26f), Random.Range(0.3f, 0.65f), 0f);
        }
        CameraShake.Impulse(pos, Mathf.Clamp(0.55f * scale, 0.15f, 0.9f), 70f * Mathf.Max(1f, scale));
    }

    // ---------------------------------------------------------------- hàm phát hạt
    void Emit2D(ParticleSystem ps, Vector3 pos, Vector3 vel, float size, float life, float rotDeg)
    {
        var p = new ParticleSystem.EmitParams();
        p.position = pos; p.velocity = vel; p.startSize = size; p.startLifetime = life; p.rotation = rotDeg;
        ps.Emit(p, 1);
    }

    void Emit3D(ParticleSystem ps, Vector3 pos, Vector3 vel, float size, float life)
    {
        var p = new ParticleSystem.EmitParams();
        p.position = pos; p.velocity = vel; p.startSize = size; p.startLifetime = life;
        p.rotation3D = new Vector3(Random.value * 360f, Random.value * 360f, Random.value * 360f);
        ps.Emit(p, 1);
    }

    // ---------------------------------------------------------------- dựng hệ hạt và tài nguyên
    Material Mk(Texture tex, Color baseC, Color shadeC, float lit)
    {
        Material m = new Material(toonMaterial);
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", baseC);
        if (m.HasProperty("_ShadeColor")) m.SetColor("_ShadeColor", shadeC);
        if (m.HasProperty("_LitAmount")) m.SetFloat("_LitAmount", lit);
        if (m.HasProperty("_DissolveAmount")) m.SetFloat("_DissolveAmount", 0f);
        if (m.HasProperty("_UseVertexColor")) m.SetFloat("_UseVertexColor", 0f);
        return m;
    }

    ParticleSystem Make(string name, Material mat, int max, ParticleSystemRenderMode mode, Mesh mesh, bool rot3D, float gravity)
    {
        GameObject go = new GameObject("CombatVFX_" + name);
        go.transform.SetParent(transform, false);
        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startSpeed = 0f;
        main.startLifetime = 1f;
        main.startSize = 1f;
        main.maxParticles = max;
        main.startRotation3D = rot3D;
        main.gravityModifier = gravity;

        var em = ps.emission; em.enabled = false;
        var shape = ps.shape; shape.enabled = false;

        ParticleSystemRenderer r = go.GetComponent<ParticleSystemRenderer>();
        r.renderMode = mode;
        if (mesh != null) { r.mesh = mesh; r.alignment = ParticleSystemRenderSpace.World; }
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;

        ps.Play();
        return ps;
    }

    static void SetSize(ParticleSystem ps, AnimationCurve c)
    {
        var s = ps.sizeOverLifetime;
        s.enabled = true;
        s.size = new ParticleSystem.MinMaxCurve(1f, c);
    }

    static AnimationCurve Curve(bool stepped, float[] t, float[] v)
    {
        var keys = new Keyframe[t.Length];
        for (int i = 0; i < t.Length; i++)
            keys[i] = stepped ? new Keyframe(t[i], v[i], 0f, float.PositiveInfinity) : new Keyframe(t[i], v[i]);
        var c = new AnimationCurve(keys);
        if (!stepped) for (int i = 0; i < c.length; i++) c.SmoothTangents(i, 0f);
        return c;
    }

    static Texture2D MakeStarTex(int teeth, float inner, int N)
    {
        var t = new Texture2D(N, N, TextureFormat.RGBA32, false);
        t.filterMode = FilterMode.Point; t.wrapMode = TextureWrapMode.Clamp;
        var px = new Color32[N * N];
        float c = (N - 1) * 0.5f;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = x - c, dy = y - c;
                float d = Mathf.Sqrt(dx * dx + dy * dy) / c;
                float a = Mathf.Atan2(dy, dx) / (2f * Mathf.PI) + 0.5f;
                float tri = 1f - Mathf.Abs(2f * ((a * teeth) % 1f) - 1f);
                float r = Mathf.Lerp(inner, 1f, Mathf.Pow(tri, 1.5f));
                px[y * N + x] = d <= r ? new Color32(255, 255, 255, 255) : new Color32(255, 255, 255, 0);
            }
        t.SetPixels32(px);
        t.Apply(false, true);
        return t;
    }

    static Texture2D MakeRingTex(int N)
    {
        var t = new Texture2D(N, N, TextureFormat.RGBA32, false);
        t.filterMode = FilterMode.Point; t.wrapMode = TextureWrapMode.Clamp;
        var px = new Color32[N * N];
        float c = (N - 1) * 0.5f;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = x - c, dy = y - c;
                float d = Mathf.Sqrt(dx * dx + dy * dy) / c;
                float a = Mathf.Atan2(dy, dx);
                float wob = 0.04f * Mathf.Sin(a * 11f);
                bool inside = d >= 0.74f + wob && d <= 0.96f + wob;
                px[y * N + x] = inside ? new Color32(255, 255, 255, 255) : new Color32(255, 255, 255, 0);
            }
        t.SetPixels32(px);
        t.Apply(false, true);
        return t;
    }

    // Khối 20 mặt, đường kính 1, mặt phẳng (flat), UV cố định ở giữa
    static Mesh MakeBlobMesh()
    {
        float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
        Vector3[] v =
        {
            new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
            new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
            new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1)
        };
        int[] f =
        {
            0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
            3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
        };
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        for (int i = 0; i < f.Length; i += 3)
        {
            Vector3 a = v[f[i]].normalized * 0.5f, b = v[f[i + 1]].normalized * 0.5f, c = v[f[i + 2]].normalized * 0.5f;
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), a + b + c) < 0f) { Vector3 x = b; b = c; c = x; }
            int k = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c);
            uvs.Add(new Vector2(0.5f, 0.5f)); uvs.Add(new Vector2(0.5f, 0.5f)); uvs.Add(new Vector2(0.5f, 0.5f));
            tris.Add(k); tris.Add(k + 1); tris.Add(k + 2);
        }
        var m = new Mesh { name = "CombatBlob" };
        m.SetVertices(verts);
        m.SetUVs(0, uvs);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }
}