import json
import os
import threading
import time
from flask import Flask, jsonify, request

# Constants
PORT = 3000
HEARTBEAT_TIMEOUT_S = 6.0
MONITOR_INTERVAL_S = 1.0
PLAYERS_PER_MATCH = 2
MATCHES_PER_SERVER = 1
ASSIGN_GRACE_S = 10.0 # after assigning a match, ignore heartbeats that report a lower load for this long

EVENTS_FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "events.jsonl")

app = Flask(__name__)

# lets dashboard.html read our responses
@app.after_request
def add_cors(resp):
    resp.headers["Access-Control-Allow-Origin"] = "*"
    resp.headers["Access-Control-Allow-Headers"] = "Content-Type"
    resp.headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS"
    return resp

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

# step 2
def read_json():
    """Return the request's JSON body as a dict, or {} if missing/invalid."""
    data = request.get_json(silent=True)
    return data if isinstance(data, dict) else {}

def error(message, status):
    return jsonify({"error": message}), status

def is_int(value):
    # bool is a subclass of int in Python so exclude it exclude it explocitly
    return isinstance(value, int) and not isinstance(value, bool)

def is_num(value):
    return isinstance(value, (int, float)) and not isinstance(value, bool)

#---
def try_pair():
    """Pair waiting players with free healthy servers. Caller must already hold 'lock' (taking it again wou;d deadlock)."""
    global match_counter
    while len(queue) >= PLAYERS_PER_MATCH:
        free = [s for s in servers.values()
                if s["healthy"] and s["load"] < MATCHES_PER_SERVER]
        if not free:
            return # everyone busy, players stay queued
        # lowest load first; ties go to whoever registered first
        server = min(free, key=lambda s: (s["load"], s["regOrder"]))

        p1 = queue.pop(0)
        p2 = queue.pop(0)
        match_counter += 1
        info = {"ip": server["ip"], "port": server["port"], "matchId": f"m-{match_counter}"}
        matches[p1] = dict(info)
        matches[p2] = dict(info)
        server["load"] += 1
        server["assignedAt"] = time.monotonic()

# ____ step 3 ____
def log_event(event):
    """Append and JSON line to events.jsonl. Call this outside the lock."""
    with open(EVENTS_FILE, "a") as f:
        f.write(json.dumps(event) + "\n")
# ________________

@app.route("/register", methods=["POST"])
def register():
    global reg_counter
    data = read_json()
    server_id = data.get("serverId")
    ip = data.get("ip")
    port = data.get("port")

    if not (isinstance(server_id, str) and server_id and isinstance(ip, str) and ip and is_int(port)):
        return error("serverId (string), ip (string) and port (number) are required", 400)

    with lock:
        existing = servers.get(server_id)
        was_down = existing is not None and not existing["healthy"]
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
            "regOrder": reg_order,
            "assignedAt": None, # when we last assigned a match here
            "cpuPercent": None,
            "memMb": None
        }
        try_pair()
    if was_down:
        log_event({"event": "server_recovered", "serverId": server_id, "at": time.time()})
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
        recovered = not server["healthy"]
        now = time.monotonic()
        recently_assigned = (server["assignedAt"] is not None and now - server["assignedAt"] < ASSIGN_GRACE_S)
        if active >= server["load"] or not recently_assigned:
            server["load"] = active
        server["lastSeen"] = now
        server["healthy"] = True
        cpu, mem = data.get("cpuPercent"), data.get("memMb")
        if is_num(cpu):
            server["cpuPercent"] = float(cpu)
        if is_num(mem):
            server["memMb"] = float(mem)
        try_pair()
    if recovered:
        log_event({"event": "server_recovered", "serverId": server_id, "at": time.time()})
    return "", 200

def server_view(s, now):
    return {
        "serverId": s["serverId"],
        "ip": s["ip"],
        "port": s["port"],
        "load": s["load"],
        "healthy": s["healthy"],
        "lastSeenMsAgo": int((now - s["lastSeen"]) * 1000),
        "cpuPercent": s.get("cpuPercent"),
        "memMb": s.get("memMb")
    }

@app.route("/servers")
def list_servers():
    now = time.monotonic()
    with lock:
        result = [server_view(s, now)
                  for s in sorted(servers.values(), key=lambda s: s["regOrder"])]
    return jsonify(result)

@app.route("/status")
def status():
    now = time.monotonic()
    with lock:
        result = {
            "queueLength": len(queue),
            "servers": [server_view(s, now)
                        for s in sorted(servers.values(), key=lambda s: s["regOrder"])]
        }
    return jsonify(result)

#---
@app.route("/queue", methods=["POST"])
def join_queue():
    player_id = read_json().get("playerId")
    if not (isinstance(player_id, str) and player_id):
        return error("playerId (string) is required", 400)

    with lock:
        matches.pop(player_id, None) # forget any old results
        if player_id not in queue: # np duplicates
            queue.append(player_id)
        try_pair()
    return "", 200

@app.route("/cancel", methods=["POST"])
def cancel():
    player_id = read_json().get("playerId")
    if not (isinstance(player_id, str) and player_id):
        return error("playerId (string) is required", 400)

    with lock:
        if player_id in queue:
            queue.remove(player_id)
        matches.pop(player_id, None)
    return "", 200

@app.route("/match/<player_id>")
def get_match(player_id):
    with lock:
        m = matches.get(player_id)
        if m is None:
            return jsonify({"status": "waiting"})
        return jsonify({"status": "ready", **m})

# step 3
def monitor_loop():
    while True:
        time.sleep(MONITOR_INTERVAL_S)
        try:
            now = time.monotonic()
            wall = time.time()
            events = []
            with lock:
                for s in servers.values():
                    age = now - s["lastSeen"]
                    if s["healthy"] and age > HEARTBEAT_TIMEOUT_S:
                        s["healthy"] = False
                        events.append({
                            "event": "server_unhealthy",
                            "serverId": s["serverId"],
                            "port": s["port"],
                            "detectedAt": wall,
                            "lastHeartbeatAt": wall - age,
                            "silenceMs": int(age * 1000)
                        })
            for e in events: # file I/O after releasing the lock
                log_event(e)
        except Exception as exc: # never let the thread die silently
            print("monitor_loop error:", exc)
            
if __name__ == "__main__":
    # start the monitor thread
    threading.Thread(target=monitor_loop, daemon=True).start()
    # threaded=True lets Flask handle several requests at once
    app.run(host="0.0.0.0", port=PORT, threaded=True)