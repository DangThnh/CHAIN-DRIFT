using UnityEngine;
using Fusion;

public class PowerUpBox : NetworkBehaviour
{
    public enum PowerUpType { Armor, Gun, Drill, Missile , Heal } // Thêm loại Gun
    public PowerUpType myType = PowerUpType.Armor;

    public float respawnTime = 10f;
    public float healAmount = 40f;   // chỉ dùng khi myType = Heal
    [Networked] private NetworkBool isHidden { get; set; }
    private float hideTimer = 0f;

    private MeshRenderer meshRenderer;
    private Collider col;

    public override void Spawned()
    {
        meshRenderer = GetComponent<MeshRenderer>();
        col = GetComponent<Collider>();
    }

    public override void FixedUpdateNetwork()
    {
        // Chỉ Server mới lo vụ Respawn
        if (Object.HasStateAuthority && isHidden)
        {
            hideTimer -= Runner.DeltaTime;
            if (hideTimer <= 0)
            {
                isHidden = false;
            }
        }
    }

    public override void Render()
    {
        // Tất cả mọi máy đều ẩn/hiện hộp quà theo biến isHidden
        meshRenderer.enabled = !isHidden;
    }

    void OnTriggerEnter(Collider other)
    {
        if (!Object.HasStateAuthority || isHidden) return;

        NetworkCarController car = other.GetComponentInParent<NetworkCarController>();
        if (car == null || !car.IsReady || car.IsDead) return;

        if (myType == PowerUpType.Heal)
        {
            // Hồi máu không phải power-up: không xóa power-up đang giữ, người kéo hàng vẫn ăn được.
            if (!car.ServerHeal(healAmount)) return;   // máu đầy: để lại hộp
        }
        else
        {
            NetworkTowController towCtrl = car.GetComponent<NetworkTowController>();
            if (towCtrl != null && towCtrl.AttachedCargo != null)
            {
                Debug.Log(">> HỘP QUÀ TỪ CHỐI: XE NÀY ĐANG BẬN KÉO HÀNG! <<");
                return;
            }
            car.GivePowerUp(myType);
        }

        isHidden = true;
        hideTimer = respawnTime;
    }
}