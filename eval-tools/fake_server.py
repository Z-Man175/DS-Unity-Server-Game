import sys
import time
import requests

# Ignore Jupyter/Colab .json kernel flags if run inside a notebook
is_jupyter = any(arg.endswith(".json") for arg in sys.argv)
SERVER_ID = sys.argv[1] if (len(sys.argv) > 1 and not is_jupyter) else "s1"
PORT = int(sys.argv[2]) if (len(sys.argv) > 2 and not is_jupyter) else 7777
COORDINATOR = sys.argv[3] if (len(sys.argv) > 3 and not is_jupyter) else "http://localhost:3000"


def register():
    payload = {
        "serverId": SERVER_ID,
        "ip": "127.0.0.1",
        "port": PORT,
    }
    res = requests.post(f"{COORDINATOR}/register", json=payload, timeout=3)
    res.raise_for_status()
    print(f"[{SERVER_ID}] Registered on 127.0.0.1:{PORT} -> {res.status_code}")


def send_heartbeat():
    payload = {
        "serverId": SERVER_ID,
        "activeMatches": 0,
    }
    res = requests.post(f"{COORDINATOR}/heartbeat", json=payload, timeout=3)
    if res.status_code == 404:
        print(f"[{SERVER_ID}] Unknown server (404), re-registering...")
        register()
        return
    res.raise_for_status()
    print(f"[{SERVER_ID}] Heartbeat sent (activeMatches=0) -> {res.status_code}")


if __name__ == "__main__":
    register()
    while True:
        time.sleep(2)
        try:
            send_heartbeat()
        except Exception as e:
            print(f"[{SERVER_ID}] Heartbeat error: {e}")
