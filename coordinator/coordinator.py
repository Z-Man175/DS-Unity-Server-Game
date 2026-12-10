import threading
import time
from flask import Flask, jsonify, request

# Constants
PORT = 3000
HEARTBEAT_TIMEOUT_S = 6.0
MONITOR_INTERVAL_S = 1.0
PLAYERS_PER_MATCH = 2
MATCHES_PER_SERVER = 1

app = Flask(__name__)

# in-memory state: always touch these insinde 'with lock:'
lock = threading.Lock()

servers = {} # serverId -> {serverId, ip, port, load, healthy, lastSeen, regOrder}
queue = [] # playerIds waiting, oldest first
matches = {} # playerId -> {ip, port, matchId}

reg_counter = 0 # gives each new server a regOrder
match_counter = 0 # gives each match a matchId

# this checks the health of the coordinator server
@app.route("/health")
def health():
    return jsonify({"status": "ok"})

# the game-server side, meaning /register, /heartbeat and /servers
def read_json():
    """Return the request's JSON body as a dict, or {} if missing/invalid."""
    data = request.get_json(silent=True)
    return data if isinstance(data, dict) else {}

def error(message, status):
    return jsonify({"error": message}), status

def is_int(value):
    # bool is a subclass of int in Python so exclude it exclude it explocitly
    return isinstance(value, int) and not isinstance(value, bool)

@app.route("/register", methods=["POST"])
def register():
    global reg_counter
    data = read_json()
    server_id = data.get("serverId")
    ip = data.get("ip")
    port = data.get("port")

    if not (isinstance(server_id, str) and server_id and isinstance(ip, str) and ip and is_int(port)):
        return error("serverId (string, ip (String and port (number) are required", 400)

    with lock:
        existing = servers.get(server_id)
        if existing is None:
            reg_counter += 1
            reg_order = reg_counter
        else:
            reg_order = existing["regOrder"] # keep original tie-break rank

        servers[server_id] = {
            "serverId": server_id,
            "ip": ip,
            "port": port,
            "load": 0,
            "healthy": True,
            "lastSeen": time.monotonic(),
            "regOrder": reg_order
        }
    return "", 200

@app.route("/heartbeat", methods=["POST"])
def heartbeat():
    data = read_json()
    server_id = data.get("serverId")
    active = data.get("activeMatches")

    if not (isinstance(server_id, str) and is_int(active) and active >= 0):
        return error("serverId (string) and activeMatches (number >= 0) are required", 400)

    with lock:
        server = servers.get(server_id)
        if server is None:
            return error("unknown server", 404)
        server["load"] = active
        server["lastSeen"] = time.monotonic()
        server["healthy"] = True
    return "", 200

@app.route("/servers")
def list_servers():
    now = time.monotonic()
    with lock:
        result = [
            {
                "serverId": s["serverId"],
                "ip": s["ip"],
                "port": s["port"],
                "load": s["load"],
                "healthy": s["healthy"],
                "lastSeenMsAgo": int((now - s["lastSeen"]) * 1000),
            }
            for s in sorted(servers.values(), key=lambda s: s["regOrder"])
        ]
    return jsonify(result)

if __name__ == "__main__":
    # threaded=True lets Flask handle several requests at once
    app.run(host="0.0.0.0", port=PORT, threaded=True)