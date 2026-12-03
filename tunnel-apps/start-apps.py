#!/usr/bin/env python3
"""start-apps.py — doc config.json, start moi app + TunnelClient cua no.

Doc: ~/workspace/tunnel-apps/config.json
  { "server": "wss://tunnel.siuteam.com",
    "apps": [ { "name", "uid", "port", "command", "cwd", "enabled" } ] }

- App nao chua nghe o port cua no thi chay `command` trong `cwd` (nohup, log
  ra logs/<name>.app.log, pid luu state/<name>.app.pid).
- TunnelClient nao chua chay voi --uid do thi chay ban Linux self-contained
  (khong can .NET, khong can token): TunnelClient --server <server>
  --uid <uid> --port <port>, log ra logs/<name>.tunnel.log.
- App nao bi xoa khoi config, hoac doi command/port/uid, thi stop process cu
  (theo state/applied.json) roi start lai theo config moi.
- Chay lai bao nhieu lan cung an toan: cai nao dang chay roi thi de yen.

Usage: python3 start-apps.py [--config PATH] [--stop NAME] [--status]
"""
import json
import os
import signal
import socket
import subprocess
import sys
import time

BASE = os.path.dirname(os.path.abspath(__file__))
CONFIG = os.path.join(BASE, "config.json")
LOGS = os.path.join(BASE, "logs")
STATE = os.path.join(BASE, "state")
APPLIED = os.path.join(STATE, "applied.json")
TUNNEL_CLIENT = "/home/hatch/workspace/tunnel-dotnet/publish/linux-x64/client/TunnelClient"


def port_open(port):
    try:
        with socket.create_connection(("127.0.0.1", port), timeout=2):
            return True
    except OSError:
        return False


def read_pid(path):
    try:
        pid = int(open(path).read().strip())
        os.kill(pid, 0)
        return pid
    except (OSError, ValueError):
        return None


def process_running(pid):
    try:
        os.kill(pid, 0)
        return True
    except OSError:
        return False


def stop_pid(path, name):
    pid = read_pid(path) if os.path.exists(path) else None
    if pid:
        print(f"  stop {name} (pid {pid})")
        try:
            os.kill(pid, signal.SIGTERM)
            for _ in range(10):
                time.sleep(0.5)
                if not process_running(pid):
                    break
            else:
                os.kill(pid, signal.SIGKILL)
        except ProcessLookupError:
            pass
    try:
        os.remove(path)
    except OSError:
        pass


def tunnel_running(uid):
    out = subprocess.run(["ps", "aux"], capture_output=True, text=True).stdout
    for line in out.splitlines():
        if "TunnelClient" in line and f"--uid {uid}" in line and "grep" not in line:
            return True
    return False


def start_detached(cmd, cwd, log_path):
    os.makedirs(LOGS, exist_ok=True)
    logf = open(log_path, "ab")
    env = dict(os.environ)
    for k in ("http_proxy", "https_proxy", "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "all_proxy"):
        env.pop(k, None)
    p = subprocess.Popen(
        ["bash", "-c", cmd], cwd=cwd, stdout=logf, stderr=subprocess.STDOUT,
        stdin=subprocess.DEVNULL, start_new_session=True, env=env,
    )
    return p.pid


def main():
    config_path = CONFIG
    args = sys.argv[1:]
    if "--config" in args:
        config_path = args[args.index("--config") + 1]
    try:
        cfg = json.load(open(config_path))
    except Exception as e:
        print(f"config loi: {e}")
        return 2
    server = cfg.get("server", "wss://tunnel.siuteam.com")
    apps = [a for a in cfg.get("apps", []) if a.get("enabled", True)]

    applied = {}
    if os.path.exists(APPLIED):
        try:
            applied = json.load(open(APPLIED))
        except Exception:
            applied = {}

    # Stop app bi xoa hoac doi cau hinh
    for name, old in applied.items():
        new = next((a for a in apps if a["name"] == name), None)
        if new is None or (new.get("command"), new.get("port"), new.get("uid")) != (
            old.get("command"), old.get("port"), old.get("uid")):
            print(f"[{name}] doi/xoa khoi config, stop process cu")
            stop_pid(os.path.join(STATE, f"{name}.app.pid"), f"{name} app")
            stop_pid(os.path.join(STATE, f"{name}.tunnel.pid"), f"{name} tunnel")
            # Kill tunnel client con sot theo uid cu
            subprocess.run(["pkill", "-f", f"TunnelClient.*--uid {old.get('uid')}"],
                           capture_output=True)

    new_applied = {}
    for app in apps:
        name, uid, port = app["name"], app["uid"], app["port"]
        cmd, cwd = app["command"], app.get("cwd", BASE)
        print(f"[{name}] uid={uid} port={port} -> https://{uid}-tunnel.siuteam.com")
        if port_open(port):
            print(f"  app da chay o port {port}, de yen")
        else:
            pid = start_detached(cmd, cwd, os.path.join(LOGS, f"{name}.app.log"))
            open(os.path.join(STATE, f"{name}.app.pid"), "w").write(str(pid))
            print(f"  start app (pid {pid}), log: logs/{name}.app.log")
            for _ in range(30):
                time.sleep(0.5)
                if port_open(port):
                    break
            print(f"  port {port} {'da mo' if port_open(port) else 'CHUA mo, xem log'}")
        if tunnel_running(uid):
            print(f"  tunnel {uid} da chay, de yen")
        else:
            pid = start_detached(
                f"{TUNNEL_CLIENT} --server {server} --uid {uid} --port {port}",
                BASE, os.path.join(LOGS, f"{name}.tunnel.log"))
            open(os.path.join(STATE, f"{name}.tunnel.pid"), "w").write(str(pid))
            print(f"  start tunnel (pid {pid}), log: logs/{name}.tunnel.log")
        new_applied[name] = {"command": cmd, "port": port, "uid": uid}

    json.dump(new_applied, open(APPLIED, "w"), indent=2)
    print("OK")
    return 0


if __name__ == "__main__":
    sys.exit(main())
