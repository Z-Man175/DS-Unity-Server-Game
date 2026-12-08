using Unity.Netcode;
using UnityEngine;

public class Weapon : NetworkBehaviour
{
    [System.Serializable]
    public class WeaponType
    {
        public string name = "Pistol";
        public Sprite sprite;
        public int damage = 20;
        public float cooldown = 0.4f;
        public float bulletSpeed = 20f;
        public float bulletLifetime = 1.5f;
        public AudioClip fireSound;
    }

    public WeaponType[] types;
    public Bullet bulletPrefab;
    public Transform pivot, muzzle;          // pivot rotates to aim, muzzle is where bullets spawn
    public SpriteRenderer weaponSprite;

    public NetworkVariable<int> TypeId = new(-1);   // -1 = unarmed
    public bool HasWeapon => TypeId.Value >= 0;
    float nextFire;                                  // server-side

    public override void OnNetworkSpawn()
    {
        TypeId.OnValueChanged += OnTypeChanged;
        Show(TypeId.Value);
    }

    public override void OnNetworkDespawn() { TypeId.OnValueChanged -= OnTypeChanged; }

    void OnTypeChanged(int _, int now) { Show(now); }

    void Show(int id)
    {
        weaponSprite.enabled = id >= 0;
        if (id >= 0) weaponSprite.sprite = types[id].sprite;
    }

    public void Aim(float angle)                     // every client, every frame
    {
        pivot.rotation = Quaternion.Euler(0, 0, angle);
        weaponSprite.flipY = Mathf.Cos(angle * Mathf.Deg2Rad) < 0;   // keep it upright when aiming left
    }

    public bool Equip(int id)                        // server
    {
        if (id < 0 || id >= types.Length) return false;
        TypeId.Value = id;
        return true;
    }

    public void Fire(float angle)                    // server
    {
        if (!HasWeapon || Time.time < nextFire || GameManager.Instance.MatchOver) return;
        var t = types[TypeId.Value];
        nextFire = Time.time + t.cooldown;

        Aim(angle);                                  // make sure the muzzle is where the shooter is pointing
        Bullet b = Instantiate(bulletPrefab, muzzle.position, Quaternion.Euler(0, 0, angle));
        b.Init(t.damage, t.bulletSpeed, t.bulletLifetime, OwnerClientId);
        b.NetworkObject.Spawn(true);
        FireClientRpc(TypeId.Value);
        
       
    }
    [ClientRpc]
    void FireClientRpc(int typeId)
    { Sfx.Play(types[typeId].fireSound); }
}