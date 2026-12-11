import argparse
import os
import subprocess
import time
import psutil
import requests

HEARTBEAT_INTERVAL_S = 2.0
REQUEST_TIMEOUT_S = 2.0

def parse_args():
    p = argparse.ArgumentParser(description="Launch a Unity dedicated server and report to the coordinator")
    p.add_argument("--server-id", required=True, help="unique id, e.g. s1")
    p.add_argument("--port", type=int, required=True, help="game port, e.g. 7777")
    p.add_argument("--binary", required=True, help="path to the exported Unity server executable")
    p.add_argument("--coordinator", default="http://localhost:3000", help="coordinator base URL")
    p.add_argument("--ip", default="127.0.0.1", help="address clients should connect to")
    p.add_argument("--state-dir", default=".", help="folder where Unity writes state_<port>.txt")
    return p.parse_args()

def read_active_matches(state_path, last):
    """Read 0/1 from the state fle. If the file is missing, treat as idle (0);
    if it is unreadable (e.g. cought mid-write), keep the previous value."""
    try:
        with open(state_path) as f:
            return int(f.read().strip())
    except FileNotFoundError:
        return 0
    except (OSError, ValueError):
        return last

def register(args):
    """Try once. Return True if the coordinator accepted us."""
    body = {"serverId": args.server_id, "ip": args.ip, "port": args.port}
    try:
        r = requests.post(args.coordinator + "/register", json=body, timeout=REQUEST_TIMEOUT_S)
        if r.status_code == 200:
            print(f"[agent] registered as {args.server_id} on port {args.port}")
            return True
        print(f"[agent] register rejected: {r.status_code} {r.text}")
    except requests.RequestException as e:
        print(f"[agent] cannot reach coordinator: {e}")
    return False

def send_heartbeat(args, active, cpu, mem_mb):
    """Return True if OK, False if we must register again."""
    body = {
        "serverId": args.server_id,
        "activeMatches": active,
        "cpuPercent": round(cpu, 1),
        "memMb": round(mem_mb, 1)
    }
    try:
        r = requests.post(args.coordinator + "/heartbeat", json=body, timeout=REQUEST_TIMEOUT_S)
        if r.status_code == 404:
            print("[agent] coordinator doesn't know us, re-registering")
            return False
        return True
    except requests.RequestException as e:
        print(f"[agent] heartbeat failed: {e}")
        return True

def main():
    args = parse_args()
    os.makedirs(args.state_dir, exist_ok=True)
    state_path = os.path.join(args.state_dir, f"state_{args.port}.txt")
    if os.path.exists(state_path):
        os.remove(state_path)

    cmd = [os.path.abspath(args.binary), "-batchmode", "-nographics", "-port", str(args.port)]
    proc = subprocess.Popen(cmd, cwd=args.state_dir)
    print(f"[agent] started Unity server pid={proc.pid}: {' '.join(cmd)}")

    ps = psutil.Process(proc.pid)
    ps.cpu_percent(None)                  # first call always returns 0.0; this primes it
    registered = False
    active = 0

    try:
        while proc.poll() is None:
            if not registered:
                registered = register(args)
            if registered:
                try:
                    cpu = ps.cpu_percent(None)
                    mem_mb = ps.memory_info().rss / 1024 / 1024
                except psutil.NoSuchProcess:
                    break
                active = read_active_matches(state_path, active)
                if not send_heartbeat(args, active, cpu, mem_mb):
                    registered = False
                else:
                    print(f"[agent] heartbeat active={active} cpu={cpu:.1f}% mem={mem_mb:.0f}MB")
            time.sleep(HEARTBEAT_INTERVAL_S)
        print(f"[agent] Unity process exited (code {proc.poll()}); heartbeats stop now")
    except KeyboardInterrupt:
        print("[agent] Ctrl+C, shutting down")
    finally:
        if proc.poll() is None:
            proc.terminate()
            try:
                proc.wait(timeout=5)
            except subprocess.TimeoutExpired:
                proc.kill()

if __name__ == "__main__":
    main()