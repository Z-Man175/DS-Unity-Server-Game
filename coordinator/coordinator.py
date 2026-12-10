import threading
import time
from flask import Flask, jsonify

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

@app.route("/health")
#this checks the health of the coordinator server
def health():
    return jsonify({"status": "ok"})

if __name__ == "__main__":
    # threaded=True lets Flask handle several requests at once
    app.run(host="0.0.0.0", port=PORT, threaded=True)