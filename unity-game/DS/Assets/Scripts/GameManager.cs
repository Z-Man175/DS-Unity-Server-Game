using System.Collections;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

public class GameManager : NetworkBehaviour
{
    public static GameManager Instance;
    public Transform[] spawnPoints;
    public float returnDelay = 3f;

    public bool MatchOver;                                                        // server-side
    public bool InUse => IsServer && NetworkManager.ConnectedClientsIds.Count > 0; // use this for the heartbeat
    public ulong WinnerId => winnerId.Value;

    NetworkVariable<ulong> winnerId = new(ulong.MaxValue);                        // MaxValue = no winner

    void Awake() { Instance = this; }

    public override void OnNetworkSpawn()
    {
        if (!IsServer) return;
        ResetArena();
        NetworkManager.OnClientConnectedCallback += OnConnected;
        NetworkManager.OnClientDisconnectCallback += OnDisconnected;

        int i = 0;                                         // players that connected before this object spawned
        foreach (var id in NetworkManager.ConnectedClientsIds) Place(id, i++);
    }

    public override void OnNetworkDespawn()
    {
        if (!IsServer || NetworkManager.Singleton == null) return;
        NetworkManager.Singleton.OnClientConnectedCallback -= OnConnected;
        NetworkManager.Singleton.OnClientDisconnectCallback -= OnDisconnected;
    }

    void OnConnected(ulong id) { Place(id, NetworkManager.ConnectedClientsIds.Count - 1); }

    void Place(ulong id, int slot)
    {
        if (slot >= 2 || slot >= spawnPoints.Length) { NetworkManager.DisconnectClient(id); return; }  // 2 players max
        var player = NetworkManager.ConnectedClients[id].PlayerObject;
        if (player == null) return;
        Vector3 pos = spawnPoints[slot].position;
        player.transform.position = pos;
        player.GetComponent<NetworkTransform>().Teleport(pos, Quaternion.identity, player.transform.localScale);
    }

    void OnDisconnected(ulong id) { Invoke(nameof(CheckEmpty), 0.5f); }

    void CheckEmpty()
    {
        if (IsSpawned && NetworkManager.ConnectedClientsIds.Count == 0) ResetArena();   // ready for the next two players
    }

    void ResetArena()
    {
        MatchOver = false;
        winnerId.Value = ulong.MaxValue;
        foreach (var p in FindObjectsByType<WeaponPickup>(FindObjectsSortMode.None)) p.ResetPickup();
    }

    public void EndMatch(ulong loserId)
    {
        if (MatchOver) return;
        MatchOver = true;
        foreach (var id in NetworkManager.ConnectedClientsIds)
            if (id != loserId) winnerId.Value = id;
        ReturnToMenuClientRpc();
    }

    [ClientRpc]
    void ReturnToMenuClientRpc() { StartCoroutine(ReturnToMenu()); }

    IEnumerator ReturnToMenu()
    {
        yield return new WaitForSeconds(returnDelay);
        NetworkManager.Singleton.Shutdown();     // client drops back to the start screen
    }

   
}