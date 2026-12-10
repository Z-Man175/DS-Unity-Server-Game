using System;
using System.Collections;
using System.Reflection;
using System.Text;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Networking;

namespace DSGame.Matchmaking
{
    public enum CoordinatorApiMode
    {
        RepoApiContract,   // POST /queue, POST /cancel, GET /match/{playerId}
        TaskGuideContract  // POST /matchmaking/join, GET /matchmaking/status/{ticketId}
    }

    [Serializable]
    public class MatchAssignedEvent : UnityEvent<string, ushort, string> { }

    [Serializable]
    public class MatchmakingMessageEvent : UnityEvent<string> { }

    public class MatchmakingClient : MonoBehaviour
    {
        [Header("Coordinator Settings")]
        [SerializeField] private string coordinatorBaseUrl = "http://localhost:3000";
        [SerializeField] private CoordinatorApiMode apiMode = CoordinatorApiMode.RepoApiContract;
        [SerializeField] private float pollIntervalSeconds = 1.0f;
        [SerializeField] private int requestTimeoutSeconds = 5;

        [Header("Optional Ziad Integration References")]
        [Tooltip("Optional: Assign Ziad's NetworkBootstrap or script with ConnectToServer(string, ushort). If left empty, MatchmakingClient searches scene MonoBehaviours or configures UnityTransport + NetworkManager directly.")]
        [SerializeField] private MonoBehaviour ziadConnectionTarget;
        [Tooltip("Optional: If true, calls UnityTransport.SetConnectionData + NetworkManager.Singleton.StartClient() when no custom ConnectToServer hook is found.")]
        [SerializeField] private bool fallbackToTransportAndStartClient = true;

        [Header("Open Events for Ziad's Menus / HUD / Overlays")]
        public UnityEvent onSearchStarted;
        public UnityEvent onSearchCanceled;
        public MatchAssignedEvent onMatchFound;
        public MatchmakingMessageEvent onMatchmakingError;
        public MatchmakingMessageEvent onServerDisconnected;

        private Coroutine _pollCoroutine;
        private bool _isSearching;
        private bool _isConnectedToMatchServer;
        private bool _intentionalDisconnect;
        private bool _disconnectListenerAttached;

        private string _activePlayerId = "";
        private string _activeTicketId = "";
        private string _activeMatchId = "";

        public bool IsSearching => _isSearching;
        public bool IsConnectedToMatchServer => _isConnectedToMatchServer;
        public string ActiveMatchId => _activeMatchId;

        [Serializable]
        private class JoinPayload
        {
            public string playerId;
            public string playerName;
        }

        [Serializable]
        private class CancelPayload
        {
            public string playerId;
            public string ticketId;
        }

        [Serializable]
        private class MatchPollResponse
        {
            public string status;
            public string ticketId;
            public string matchId;
            public string ip;
            public string host;
            public int port;
            public string error;
        }

        private void OnEnable()
        {
            AttachDisconnectListener();
        }

        private void OnDisable()
        {
            StopPolling();
            DetachDisconnectListener();
        }

        public void StartMatchmaking(string playerNameOrId)
        {
            if (_isSearching)
                return;

            string cleanId = string.IsNullOrWhiteSpace(playerNameOrId)
                ? "player-" + UnityEngine.Random.Range(1000, 9999)
                : playerNameOrId.Trim();

            _activePlayerId = cleanId;
            _activeTicketId = "";
            _activeMatchId = "";
            _intentionalDisconnect = false;

            StopPolling();
            _pollCoroutine = StartCoroutine(JoinAndPollRoutine(cleanId));
        }

        public void CancelMatchmaking()
        {
            if (!_isSearching)
                return;

            _isSearching = false;
            StopPolling();
            StartCoroutine(SendCancelRoutine(_activePlayerId, _activeTicketId));
            onSearchCanceled?.Invoke();
        }

        public void DisconnectFromMatchServer()
        {
            _isSearching = false;
            _isConnectedToMatchServer = false;
            _intentionalDisconnect = true;
            StopPolling();

            if (NetworkManager.Singleton != null &&
                (NetworkManager.Singleton.IsClient || NetworkManager.Singleton.IsListening))
            {
                NetworkManager.Singleton.Shutdown();
            }
        }

        private IEnumerator JoinAndPollRoutine(string playerId)
        {
            _isSearching = true;
            onSearchStarted?.Invoke();

            string baseUrl = coordinatorBaseUrl.Trim().TrimEnd('/');
            string joinUrl = apiMode == CoordinatorApiMode.TaskGuideContract
                ? $"{baseUrl}/matchmaking/join"
                : $"{baseUrl}/queue";

            JoinPayload bodyData = new JoinPayload
            {
                playerId = playerId,
                playerName = playerId
            };
            byte[] rawBody = Encoding.UTF8.GetBytes(JsonUtility.ToJson(bodyData));

            using (UnityWebRequest joinReq = new UnityWebRequest(joinUrl, UnityWebRequest.kHttpVerbPOST))
            {
                joinReq.uploadHandler = new UploadHandlerRaw(rawBody);
                joinReq.downloadHandler = new DownloadHandlerBuffer();
                joinReq.SetRequestHeader("Content-Type", "application/json");
                joinReq.timeout = requestTimeoutSeconds;

                yield return joinReq.SendWebRequest();

                if (!_isSearching)
                    yield break;

                if (joinReq.result != UnityWebRequest.Result.Success)
                {
                    FailMatchmaking($"Failed to join queue: {joinReq.error}");
                    yield break;
                }

                if (apiMode == CoordinatorApiMode.TaskGuideContract &&
                    !string.IsNullOrEmpty(joinReq.downloadHandler.text))
                {
                    MatchPollResponse joinResp = JsonUtility.FromJson<MatchPollResponse>(joinReq.downloadHandler.text);
                    if (joinResp != null && !string.IsNullOrEmpty(joinResp.ticketId))
                    {
                        _activeTicketId = joinResp.ticketId;
                    }
                }
            }

            WaitForSeconds wait = new WaitForSeconds(Mathf.Max(0.2f, pollIntervalSeconds));

            while (_isSearching)
            {
                yield return wait;

                if (!_isSearching)
                    yield break;

                string lookupKey = apiMode == CoordinatorApiMode.TaskGuideContract && !string.IsNullOrEmpty(_activeTicketId)
                    ? UnityWebRequest.EscapeURL(_activeTicketId)
                    : UnityWebRequest.EscapeURL(_activePlayerId);

                string statusUrl = apiMode == CoordinatorApiMode.TaskGuideContract
                    ? $"{baseUrl}/matchmaking/status/{lookupKey}"
                    : $"{baseUrl}/match/{lookupKey}";

                using (UnityWebRequest pollReq = UnityWebRequest.Get(statusUrl))
                {
                    pollReq.SetRequestHeader("Accept", "application/json");
                    pollReq.timeout = requestTimeoutSeconds;

                    yield return pollReq.SendWebRequest();

                    if (!_isSearching)
                        yield break;

                    if (pollReq.result != UnityWebRequest.Result.Success)
                    {
                        FailMatchmaking($"Matchmaking poll failed: {pollReq.error}");
                        yield break;
                    }

                    MatchPollResponse data = JsonUtility.FromJson<MatchPollResponse>(pollReq.downloadHandler.text);
                    if (data == null)
                        continue;

                    string status = (data.status ?? "").Trim().ToLowerInvariant();
                    if (status == "ready" || status == "matched")
                    {
                        string ip = !string.IsNullOrWhiteSpace(data.ip)
                            ? data.ip.Trim()
                            : (string.IsNullOrWhiteSpace(data.host) ? "127.0.0.1" : data.host.Trim());

                        ushort port = data.port > 0 && data.port <= ushort.MaxValue
                            ? (ushort)data.port
                            : (ushort)7777;

                        _activeMatchId = data.matchId ?? "";
                        _isSearching = false;
                        _isConnectedToMatchServer = true;
                        _intentionalDisconnect = false;

                        AttachDisconnectListener();
                        onMatchFound?.Invoke(ip, port, _activeMatchId);
                        ConnectClientToServer(ip, port);
                        yield break;
                    }

                    if (status == "error" || status == "failed" || status == "no_server")
                    {
                        string errMsg = string.IsNullOrWhiteSpace(data.error)
                            ? "Coordinator reported matchmaking error."
                            : data.error;
                        FailMatchmaking(errMsg);
                        yield break;
                    }
                }
            }
        }

        private IEnumerator SendCancelRoutine(string playerId, string ticketId)
        {
            if (string.IsNullOrEmpty(playerId) && string.IsNullOrEmpty(ticketId))
                yield break;

            string baseUrl = coordinatorBaseUrl.Trim().TrimEnd('/');
            string cancelUrl = apiMode == CoordinatorApiMode.TaskGuideContract
                ? $"{baseUrl}/matchmaking/cancel"
                : $"{baseUrl}/cancel";

            CancelPayload cancelBody = new CancelPayload
            {
                playerId = playerId,
                ticketId = ticketId
            };
            byte[] rawBytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(cancelBody));

            using (UnityWebRequest req = new UnityWebRequest(cancelUrl, UnityWebRequest.kHttpVerbPOST))
            {
                req.uploadHandler = new UploadHandlerRaw(rawBytes);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                req.timeout = requestTimeoutSeconds;
                yield return req.SendWebRequest();
            }
        }

        private void ConnectClientToServer(string ip, ushort port)
        {
            if (TryInvokeConnectToServer(ziadConnectionTarget, ip, port))
                return;

            MonoBehaviour[] allBehaviours = FindObjectsOfType<MonoBehaviour>(true);
            foreach (MonoBehaviour mb in allBehaviours)
            {
                if (mb == null || mb == this)
                    continue;

                if (TryInvokeConnectToServer(mb, ip, port))
                    return;
            }

            if (!fallbackToTransportAndStartClient)
            {
                FailMatchmaking($"No ConnectToServer hook found for {ip}:{port}.");
                return;
            }

            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null)
            {
                FailMatchmaking("NetworkManager.Singleton is missing in scene.");
                return;
            }

            UnityTransport transport = nm.GetComponent<UnityTransport>();
            if (transport == null)
                transport = FindObjectOfType<UnityTransport>(true);

            if (transport == null)
            {
                FailMatchmaking("UnityTransport component not found on NetworkManager.");
                return;
            }

            transport.SetConnectionData(ip, port);
            if (!nm.StartClient())
            {
                FailMatchmaking($"Failed to start Netcode client for {ip}:{port}.");
            }
        }

        private bool TryInvokeConnectToServer(MonoBehaviour target, string ip, ushort port)
        {
            if (target == null)
                return false;

            MethodInfo method = target.GetType().GetMethod(
                "ConnectToServer",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string), typeof(ushort) },
                null
            );

            if (method == null)
                return false;

            method.Invoke(target, new object[] { ip, port });
            return true;
        }

        private void AttachDisconnectListener()
        {
            if (_disconnectListenerAttached || NetworkManager.Singleton == null)
                return;

            NetworkManager.Singleton.OnClientDisconnectCallback += HandleClientDisconnect;
            _disconnectListenerAttached = true;
        }

        private void DetachDisconnectListener()
        {
            if (!_disconnectListenerAttached)
                return;

            if (NetworkManager.Singleton != null)
            {
                NetworkManager.Singleton.OnClientDisconnectCallback -= HandleClientDisconnect;
            }
            _disconnectListenerAttached = false;
        }

        private void HandleClientDisconnect(ulong clientId)
        {
            if (NetworkManager.Singleton != null && clientId != NetworkManager.Singleton.LocalClientId)
                return;

            if (_intentionalDisconnect)
            {
                _intentionalDisconnect = false;
                return;
            }

            if (_isConnectedToMatchServer)
            {
                _isConnectedToMatchServer = false;
                onServerDisconnected?.Invoke("Server Lost");
            }
        }

        private void FailMatchmaking(string reason)
        {
            _isSearching = false;
            _isConnectedToMatchServer = false;
            StopPolling();
            onMatchmakingError?.Invoke(reason);
        }

        private void StopPolling()
        {
            if (_pollCoroutine != null)
            {
                StopCoroutine(_pollCoroutine);
                _pollCoroutine = null;
            }
        }
    }
}