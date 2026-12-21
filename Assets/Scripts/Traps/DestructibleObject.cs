using UnityEngine;
using System.Collections.Generic;

public class DestructibleObject : MonoBehaviour
{
    [Header("Fracture Settings")]
    public GameObject fracturedPrefab;
    public float breakForce = 500f;
    public float explosionRadius = 5f;

    [Header("Requirement")]
    public string breakerTag = "Cargo";
    // Bỏ minImpactSpeed đi vì dùng Trigger không đo được lực va chạm ngay lập tức

    [Header("Chướng ngại: hậu quả khi xe thường đâm xuyên")]
    public float damageMultiplier = 1f;   // 0 = vô hại, 2 = nặng (nhân với Crash Damage trên xe)
    public float slowMultiplier = 1f;     // nhân thời gian bị giảm tốc

    private bool isBroken = false;

    // DÙNG TRIGGER ĐỂ BẮT VA CHẠM TRƯỚC KHI VẬT LÝ KỊP PHẢN LỰC
    void OnTriggerEnter(Collider other)
    {
        if (isBroken) return;

        NetworkCarController car = null;
        bool canBreakIt = false;

        if (other.CompareTag(breakerTag))
        {
            canBreakIt = true;                                   // Cargo
        }
        else
        {
            car = other.GetComponentInParent<NetworkCarController>();
            if (car != null && car.IsReady) canBreakIt = true;   // MỌI xe đều phá được
        }
        if (!canBreakIt) return;

        Vector3 impactVel = Vector3.zero;
        Rigidbody hitRb = other.attachedRigidbody;
        if (hitRb != null) impactVel = hitRb.linearVelocity;
        Vector3 impactPoint = other.ClosestPoint(transform.position);

        // Server tính hậu quả cho xe đâm xuyên (mất máu, nhấp nháy, giảm tốc) và hiệu ứng va chạm
        if (car != null) car.ServerOnBreakThrough(impactPoint, damageMultiplier, slowMultiplier);

        BreakIt(impactPoint, impactVel);
    }

    void BreakIt(Vector3 impactPoint, Vector3 impactVelocity)
    {
        isBroken = true;

        GameObject fracturedObj = Instantiate(fracturedPrefab, transform.position, transform.rotation);

        Rigidbody[] debrisRbs = fracturedObj.GetComponentsInChildren<Rigidbody>();
        foreach (Rigidbody rb in debrisRbs)
        {
            rb.AddExplosionForce(breakForce, impactPoint, explosionRadius);

            // Ép mảnh vỡ bay theo hướng xe đang lao tới
            rb.linearVelocity = impactVelocity * 0.8f;

            // Giảm khối lượng gạch xuống cực nhẹ để xe lướt qua không bị kẹt
            rb.mass = 0.1f;

            rb.gameObject.AddComponent<DebrisOptimizer>();
        }

        gameObject.SetActive(false);
    }

    public static readonly List<DestructibleObject> All = new List<DestructibleObject>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { All.Clear(); }

    void Awake() { All.Add(this); }
    void OnDestroy() { All.Remove(this); }

    public static void ResetAll()
    {
        for (int i = 0; i < All.Count; i++) All[i].ResetWall();
    }

    void ResetWall()
    {
        isBroken = false;
        if (!gameObject.activeSelf) gameObject.SetActive(true);
    }

}