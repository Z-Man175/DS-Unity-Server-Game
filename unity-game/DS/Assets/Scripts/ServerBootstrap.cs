using System.Collections;
using System.IO;
using Unity.Netcode;
using Utiny.Netcode.Transports.UTP;
using UnityEngine;

// Starts a headless deadicated server when the game is launched with "-port <n>"
// and writes state_<n>.txt ("1" = at least one client connected, "0" = idle)
// for server_Agent.py. Does nothing in the editor or in normal client nuilds.
public class ServerBootstrap: MonoBehaviour
{
    ushort port;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        if (!TryGetPort(out _)) return;
        new GameObject("ServerBootstrap").AddComponent<ServerBootstrap>();
    }

    static bool TryGetPort(out ushort p)
    {
        p = 0;
        var args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "-port" && ushort.TryParse(args[i + 1], out p)) return true;
        return false;
    }

    IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject);
        TryGetPort(out port);
        string statePath = Path.Combine(Directory.GetCurrentDirectory(), $"state_{port}.txt");

        while (NetworkManager.Singleton == null) yield return null;
        var nm = NetworkManager.Singleton;

        Application.targetFrameRate = 60; // don't burn a full COU core on a headless server
        // listen on all interfaces so other machines can connect
        nm.GetComponent<UnityTransport>().SetConnectionData("127.0.0.1", port, "0.0.0.0");

        if (!nm.StartServer())
        {
            Debug.LogError($"[ServerBootstrap] could not start server on port {port}");
            Application.Quit(1);
            yield break;
        }
        Debug.Log($"[ServerBootstrap] server listerning on port {port}");

        string last = null;
        while (true)
        {
            string state = (nm.IsServre && nm.ConnectedClientsIds.Count > 0) ? "1" : "0";
            if (state != last)
            {
                File.WriteAllText(statePath, state);
                last = state;
            }
            yield return new WaitForSeconds(0.5f);
        }
    }
}