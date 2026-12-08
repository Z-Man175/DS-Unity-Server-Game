using Unity.Netcode;
using UnityEngine;

public class WeaponPickup : NetworkBehaviour
{
    public int weaponType = 0;       // index into the Types list on the Player's Weapon component

    NetworkVariable<bool> available = new(true);
    SpriteRenderer sprite;
    Collider2D col;

    void Awake()
    {
        sprite = GetComponent<SpriteRenderer>();
        col = GetComponent<Collider2D>();
    }

    public override void OnNetworkSpawn()
    {
        available.OnValueChanged += OnChanged;
        Apply(available.Value);
    }

    public override void OnNetworkDespawn() { available.OnValueChanged -= OnChanged; }

    void OnChanged(bool _, bool now)
    {
        Apply(now);
        if (!now) Sfx.Pickup();
    }
    void Apply(bool on) { sprite.enabled = on; col.enabled = on; }

    public void ResetPickup() { if (IsServer) available.Value = true; }

    void OnTriggerEnter2D(Collider2D other)
    {
        if (!IsServer || !IsSpawned || !available.Value) return;
        if (other.TryGetComponent(out Weapon w) && w.Equip(weaponType))
            available.Value = false;
    }
}