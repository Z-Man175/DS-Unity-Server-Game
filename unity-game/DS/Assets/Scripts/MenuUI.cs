using System.Collections;
using TMPro;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

public class MenuUI : MonoBehaviour
{
    public GameObject menuPanel;
    public Button findMatchButton, hostButton, joinButton, quitButton;
    public TMP_InputField ipInput;
    public TMP_Text statusText;
    public string coordinatorUrl = "http://localhost:3000";

    bool searching;
    string playerId;

    [System.Serializable] class MatchInfo { public string status, ip; public int port; }

    void Start()
    {
        playerId = System.Guid.NewGuid().ToString();
        ipInput.text = "127.0.0.1";

        findMatchButton.onClick.AddListener(ToggleSearch);
        hostButton.onClick.AddListener(() => NetworkManager.Singleton.StartHost());
        joinButton.onClick.AddListener(() => Connect(ipInput.text.Trim(), 7777));
        quitButton.onClick.AddListener(Application.Quit);

        NetworkManager.Singleton.OnClientDisconnectCallback += _ => statusText.text = "Disconnected from the match.";
    }

    void Update()
    {
        var nm = NetworkManager.Singleton;
        bool inGame = nm.IsClient || nm.IsServer;
        menuPanel.SetActive(!inGame);

        findMatchButton.GetComponentInChildren<TMP_Text>().text = searching ? "Cancel" : "Find Match";
        hostButton.interactable = joinButton.interactable = !searching;
    }

    void Connect(string ip, int port)
    {
        NetworkManager.Singleton.GetComponent<UnityTransport>().SetConnectionData(ip, (ushort)port);
        NetworkManager.Singleton.StartClient();
        statusText.text = "Connecting...";
    }

    void ToggleSearch()
    {
        if (searching)
        {
            searching = false;
            MakePost("/cancel", $"{{\"playerId\":\"{playerId}\"}}").SendWebRequest();
            statusText.text = "Search cancelled.";
        }
        else StartCoroutine(FindMatch());
    }

    IEnumerator FindMatch()
    {
        searching = true;
        statusText.text = "Searching for a match...";

        var q = MakePost("/queue", $"{{\"playerId\":\"{playerId}\"}}");
        yield return q.SendWebRequest();
        if (q.result != UnityWebRequest.Result.Success)
        {
            statusText.text = "Can't reach the matchmaking server.";
            searching = false;
            yield break;
        }

        while (searching)
        {
            var req = UnityWebRequest.Get(coordinatorUrl + "/match/" + playerId);
            yield return req.SendWebRequest();
            if (!searching) yield break;                       // cancelled while waiting

            if (req.result != UnityWebRequest.Result.Success)
            {
                statusText.text = "Lost contact with the matchmaking server.";
                searching = false;
                yield break;
            }

            var info = JsonUtility.FromJson<MatchInfo>(req.downloadHandler.text);
            if (info.status == "ready")
            {
                searching = false;
                Connect(info.ip, info.port);
                yield break;
            }
            yield return new WaitForSeconds(1f);
        }
    }

    UnityWebRequest MakePost(string path, string json)
    {
        var r = new UnityWebRequest(coordinatorUrl + path, "POST");
        r.uploadHandler = new UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(json));
        r.downloadHandler = new DownloadHandlerBuffer();
        r.SetRequestHeader("Content-Type", "application/json");
        return r;
    }
}