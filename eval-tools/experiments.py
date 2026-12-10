import sys
import time
import csv
from collections import Counter
import requests

# Ignore Jupyter/Colab .json kernel flags if run inside a notebook
is_jupyter = any(arg.endswith(".json") for arg in sys.argv)
NUM_PLAYERS = int(sys.argv[1]) if (len(sys.argv) > 1 and not is_jupyter) else 12
COORDINATOR = sys.argv[2] if (len(sys.argv) > 2 and not is_jupyter) else "http://localhost:3000"
CSV_FILE = "results.csv"


def run_experiment(n_players):
    rows = []
    start_all = time.perf_counter()

    # Step 1: Queue N simulated players (bot-1 .. bot-N) via POST /queue
    players = []
    for i in range(1, n_players + 1):
        player_id = f"bot-{i}"
        t0 = time.perf_counter()
        res = requests.post(
            f"{COORDINATOR}/queue",
            json={"playerId": player_id},
            timeout=5,
        )
        res.raise_for_status()
        players.append((player_id, t0))

    # Step 2: Poll GET /match/<playerId> until status == "ready" (or 15s timeout)
    for player_id, t0 in players:
        status = "waiting"
        assigned_ip = "NONE"
        assigned_port = "NONE"
        match_id = "NONE"

        while time.perf_counter() - t0 < 15.0:
            res = requests.get(
                f"{COORDINATOR}/match/{player_id}",
                timeout=5,
            )
            res.raise_for_status()
            data = res.json()
            status = data.get("status", "waiting")

            if status == "ready":
                assigned_ip = data.get("ip", "127.0.0.1")
                assigned_port = data.get("port", "UNKNOWN")
                match_id = data.get("matchId", "UNKNOWN")
                break
            time.sleep(0.1)

        latency_ms = round((time.perf_counter() - t0) * 1000, 2)
        rows.append({
            "player_id": player_id,
            "status": status,
            "match_id": match_id,
            "ip": assigned_ip,
            "port": assigned_port,
            "latency_ms": latency_ms,
        })

    total_time_s = round(time.perf_counter() - start_all, 3)

    # Step 3: Save detailed results to CSV
    with open(CSV_FILE, "w", newline="") as f:
        writer = csv.DictWriter(
            f,
            fieldnames=["player_id", "status", "match_id", "ip", "port", "latency_ms"],
        )
        writer.writeheader()
        writer.writerows(rows)

    # Step 4: Print summary metrics for report tables & charts
    ready_rows = [r for r in rows if r["status"] == "ready"]
    latencies = sorted(r["latency_ms"] for r in ready_rows)
    port_counts = Counter(r["port"] for r in rows)

    print(f"\n=== Experiment Summary ({n_players} players) ===")
    print(f"Matched players : {len(ready_rows)} / {n_players}")
    print(f"Total duration  : {total_time_s}s")

    if latencies:
        avg_lat = round(sum(latencies) / len(latencies), 2)
        p95_idx = min(len(latencies) - 1, int(0.95 * len(latencies)))
        p95_lat = latencies[p95_idx]
        print(f"Avg latency     : {avg_lat} ms")
        print(f"P95 latency     : {p95_lat} ms")
        print(f"Min / Max       : {latencies[0]} ms / {latencies[-1]} ms")

    print("Assignments per server port:")
    for port, count in sorted(port_counts.items(), key=lambda x: str(x[0])):
        print(f"  Port {port}: {count} players ({count // 2} matches)")

    # Optional: Print live server pool state from GET /servers
    try:
        srv_res = requests.get(f"{COORDINATOR}/servers", timeout=3)
        if srv_res.status_code == 200:
            print("Current /servers snapshot:")
            for s in srv_res.json():
                print(f"  {s['serverId']} (:{s['port']}) -> healthy={s['healthy']}, load={s['load']}")
    except Exception:
        pass

    print(f"Saved detailed log to {CSV_FILE}\n")


if __name__ == "__main__":
    run_experiment(NUM_PLAYERS)
