using UnityEngine;

// Vũng dầu: xe ở trong vùng này bị giảm độ bám. Gắn lên object có BoxCollider (Is Trigger), đặt trên mặt đường.
[RequireComponent(typeof(BoxCollider))]
public class OilSlick : MonoBehaviour
{
    public float refreshSeconds = 0.45f;   // thời gian mất bám còn lại sau khi rời vũng
    public Material placeholderMaterial;

    void Reset()
    {
        BoxCollider c = GetComponent<BoxCollider>();
        c.isTrigger = true;
        c.size = new Vector3(7f, 1f, 7f);
        c.center = new Vector3(0f, 0.5f, 0f);
    }

    void OnTriggerEnter(Collider other) { Apply(other); }
    void OnTriggerStay(Collider other) { Apply(other); }

    void Apply(Collider other)
    {
        NetworkCarController car = other.GetComponentInParent<NetworkCarController>();
        if (car == null || !car.IsReady || car.Object == null || !car.Object.HasStateAuthority) return;
        car.ServerSetOil(refreshSeconds);
    }

    [ContextMenu("Tạo hình mẫu")]
    void BuildPlaceholder()
    {
        Transform old = transform.Find("Visual");
        if (old != null) DestroyImmediate(old.gameObject);
        BoxCollider bc = GetComponent<BoxCollider>();
        Vector3 size = bc != null ? bc.size : new Vector3(7f, 1f, 7f);

        Transform v = new GameObject("Visual").transform;
        v.SetParent(transform, false);
        GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        g.name = "Puddle";
        g.transform.SetParent(v, false);
        g.transform.localPosition = new Vector3(0f, 0.03f, 0f);
        g.transform.localScale = new Vector3(size.x, 0.03f, size.z);
        Collider c = g.GetComponent<Collider>();
        if (c != null) DestroyImmediate(c);
        if (placeholderMaterial != null) g.GetComponent<MeshRenderer>().sharedMaterial = placeholderMaterial;
    }
}