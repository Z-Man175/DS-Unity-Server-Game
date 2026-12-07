using Unity.Netcode;
using UnityEngine;

public class Bullet : NetworkBehaviour
{
    int damage;
    float speed, lifetime;
    ulong shooterId;

    public void Init(int damage, float speed, float lifetime, ulong shooterId)   // server, before Spawn
    {
        this.damage = damage;
        this.speed = speed;
        this.lifetime = lifetime;
        this.shooterId = shooterId;
    }

    public override void OnNetworkSpawn()
    {
        if (!IsServer) return;
        GetComponent<Rigidbody2D>().linearVelocity = transform.right * speed;
        Invoke(nameof(Kill), lifetime);
    }

    void OnTriggerEnter2D(Collider2D other)
    {
        if (!IsServer || !IsSpawned || other.isTrigger) return;   // ignore pickups and other bullets
        if (other.TryGetComponent(out Player p))
        {
            if (p.OwnerClientId == shooterId) return;             // don't hit the shooter
            p.TakeDamage(damage);
        }
        Kill();                                                    // hit a player or a wall
    }

    void Kill() { if (IsSpawned) NetworkObject.Despawn(); }
}