using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public class Player : NetworkBehaviour
{
    public const int MaxHealth = 100;
    public static Player Local;                         // the player this client controls
    public static readonly List<Player> All = new();    // every spawned player
    float nextStep;
    public float moveSpeed = 6f, jumpForce = 12f;
    public Transform groundCheck;
    public LayerMask groundMask;
    public SpriteRenderer bodySprite;
    public Animator anim;
    public Transform healthFill;                        // bar above the head, pivot on its left edge

    public NetworkVariable<int> health = new(MaxHealth);
    NetworkVariable<float> aimAngle = new(0f);
    NetworkVariable<bool> moving = new(false);          // server-written, drives animation
    NetworkVariable<bool> onGround = new(true);

    Rigidbody2D rb;
    Weapon weapon;
    float moveInput, lastSentMove, lastSentAngle, nextAimSend, nextFireSend;
    bool jumpQueued;

    public string WeaponName => weapon.HasWeapon ? weapon.types[weapon.TypeId.Value].name : "None";

    void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        weapon = GetComponent<Weapon>();
    }

    public override void OnNetworkSpawn()
    {
        All.Add(this);
        if (IsOwner) Local = this;
    }

    public override void OnNetworkDespawn()
    {
        All.Remove(this);
        if (Local == this) Local = null;
    }

    void Update()
    {
        float angle = aimAngle.Value;

        if (IsOwner)
        {
            Vector3 mouse = Camera.main.ScreenToWorldPoint(Input.mousePosition);
            Vector2 d = mouse - transform.position;
            angle = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;

            float m = Input.GetAxisRaw("Horizontal");
            bool jump = Input.GetButtonDown("Jump");
            if (m != lastSentMove || jump) { lastSentMove = m; SendInputServerRpc(m, jump); }

            if (Input.GetButton("Fire1") && Time.time >= nextFireSend)
            {
                nextFireSend = Time.time + 0.05f;
                lastSentAngle = angle;
                FireServerRpc(angle);
            }
            else if (Time.time >= nextAimSend && Mathf.Abs(Mathf.DeltaAngle(angle, lastSentAngle)) > 1f)
            {
                nextAimSend = Time.time + 0.05f;
                lastSentAngle = angle;
                AimServerRpc(angle);
            }
        }

        weapon.Aim(angle);
        bodySprite.flipX = Mathf.Cos(angle * Mathf.Deg2Rad) < 0;

        anim.SetBool("Moving", moving.Value);
        anim.SetBool("Grounded", onGround.Value);
        anim.SetBool("Dead", health.Value <= 0);

        if (moving.Value && onGround.Value && health.Value > 0 && Time.time >= nextStep)
        {
            nextStep = Time.time + 0.3f;
            Sfx.Step();
        }

        if (healthFill != null)
            healthFill.localScale = new Vector3(Mathf.Clamp01(health.Value / (float)MaxHealth), 1f, 1f);
    }

    [ServerRpc]
    void SendInputServerRpc(float move, bool jump)
    {
        moveInput = Mathf.Clamp(move, -1f, 1f);
        if (jump) jumpQueued = true;
    }

    [ServerRpc]
    void AimServerRpc(float angle) { if (float.IsFinite(angle)) aimAngle.Value = angle; }

    [ServerRpc]
    void FireServerRpc(float angle)
    {
        if (!float.IsFinite(angle)) return;
        aimAngle.Value = angle;
        weapon.Fire(angle);
    }

    void FixedUpdate()
    {
        if (!IsServer) return;

        bool grounded = Physics2D.OverlapCircle(groundCheck.position, 0.15f, groundMask);
        onGround.Value = grounded;

        if (GameManager.Instance.MatchOver)
        {
            rb.linearVelocity = new Vector2(0, rb.linearVelocity.y);
            moving.Value = false;
            return;
        }

        rb.linearVelocity = new Vector2(moveInput * moveSpeed, rb.linearVelocity.y);
        moving.Value = Mathf.Abs(moveInput) > 0.01f;
        if (jumpQueued && grounded)
        {
            rb.linearVelocity = new Vector2(rb.linearVelocity.x, jumpForce);
            JumpClientRpc();
        }
        jumpQueued = false;
    }

    public void TakeDamage(int amount)
    {
        if (!IsServer || GameManager.Instance.MatchOver || health.Value <= 0) return;
        health.Value = Mathf.Max(0, health.Value - amount);
        bool dead = health.Value == 0;
        if (dead) GameManager.Instance.EndMatch(OwnerClientId);
        HitClientRpc(dead);
    }

    [ClientRpc]
    void HitClientRpc(bool dead)
    {
        if (dead) Sfx.Death();
        else { anim.SetTrigger("Hit"); Sfx.Hurt(); }
    }

    [ClientRpc]
    void JumpClientRpc() { Sfx.Jump(); }
}