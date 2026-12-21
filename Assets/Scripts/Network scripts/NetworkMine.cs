using System.Collections.Generic;
using Fusion;
using UnityEngine;

// Mìn: NetworkObject đặt sẵn trong scene (giống PowerUpBox). Gắn lên object có Collider (Is Trigger).
// Hình ảnh phải nằm ở object CON (kéo vào ô Visual) để ẩn được khi đã nổ.
public class NetworkMine : NetworkBehaviour
{
    public GameObject visual;
    public float blastRadius = 7f;
    public float carDamage = 45f;
    public float cargoDamage = 0f;            // 0 = không làm hại Cargo
    public float pushVelocity = 9f;
    public float pushUpward = 0.35f;
    public float respawnSeconds = 25f;
    public float fxScale = 0.8f;

    [Networked] private NetworkBool Spent { get; set; }
    [Networked] private TickTimer RespawnTimer { get; set; }

    bool fxPlayed;
    readonly Collider[] hits = new Collider[24];
    readonly HashSet<Component> done = new HashSet<Component>();

    public override void Spawned()
    {
        if (Object.HasStateAuthority) Spent = false;
    }

    public override void FixedUpdateNetwork()
    {
        if (!Object.HasStateAuthority || !Spent) return;
        MatchManager mm = MatchManager.Instance;
        if ((mm != null && mm.State != MatchState.Playing) || RespawnTimer.Expired(Runner)) Spent = false;
    }

    void OnTriggerEnter(Collider other)
    {
        if (Object == null || !Object.IsValid || !Object.HasStateAuthority || Spent) return;
        MatchManager mm = MatchManager.Instance;
        if (mm != null && mm.State != MatchState.Playing) return;
        NetworkCarController car = other.GetComponentInParent<NetworkCarController>();
        if (car == null || !car.IsReady || car.IsDead) return;
        Explode();
    }

    void Explode()
    {
        Spent = true;
        RespawnTimer = TickTimer.CreateFromSeconds(Runner, respawnSeconds);
        Vector3 c = transform.position;
        int n = Physics.OverlapSphereNonAlloc(c, blastRadius, hits, ~0, QueryTriggerInteraction.Ignore);
        done.Clear();
        for (int i = 0; i < n; i++)
        {
            Collider col = hits[i];
            NetworkCarController car = col.GetComponentInParent<NetworkCarController>();
            if (car != null)
            {
                if (!car.IsReady || car.IsDead || !done.Add(car)) continue;
                float f = Mathf.Clamp01(Vector3.Distance(c, car.transform.position) / blastRadius);
                car.RPC_TakeDamage(carDamage * Mathf.Lerp(1f, 0.4f, f));
                Rigidbody rb = car.GetComponent<Rigidbody>();
                if (rb != null) rb.AddExplosionForce(pushVelocity, c, blastRadius, pushUpward, ForceMode.VelocityChange);
                continue;
            }
            if (cargoDamage > 0f)
            {
                CargoManager cargo = col.GetComponentInParent<CargoManager>();
                if (cargo != null && done.Add(cargo)) cargo.ServerDamage(cargoDamage, true);
            }
        }
    }

    public override void Render()
    {
        if (visual != null && visual.activeSelf == Spent) visual.SetActive(!Spent);
        if (Spent && !fxPlayed)
        {
            fxPlayed = true;
            CombatVFX.Explosion(transform.position + Vector3.up * 0.3f, fxScale);
        }
        else if (!Spent) fxPlayed = false;
    }
}