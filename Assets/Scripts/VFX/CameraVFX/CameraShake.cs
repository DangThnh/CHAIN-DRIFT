using UnityEngine;

// Rung camera kiểu "trauma": thêm giá trị, camera tự giảm dần. CarCameraController áp dụng.
public static class CameraShake
{
    public static float Trauma;     // 0..1

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Trauma = 0f; }

    public static void Add(float amount) { Trauma = Mathf.Min(1f, Trauma + Mathf.Max(0f, amount)); }

    // Rung theo khoảng cách tới camera: càng xa càng yếu, ngoài 'radius' thì không rung
    public static void Impulse(Vector3 worldPos, float strength, float radius)
    {
        Camera cam = Camera.main;
        if (cam == null || radius <= 0.01f) return;
        float d = Vector3.Distance(cam.transform.position, worldPos);
        if (d >= radius) return;
        Add(strength * (1f - d / radius));
    }
}