# Install test over MCP against a fake game client and a fake server.
#
# Builds a throwaway client (Wow.exe + Data\common.MPQ) and server (worldserver.exe + data\sql\custom\db_world) in a
# temp folder, points a throwaway RaceForge data folder at them, then drives the app through its MCP tools:
# project_create, race_set, model_open, body_use, export_game, install. It checks that the patch MPQ landed in the fake
# client's Data folder and the race SQL in the fake server's db_world folder. The real client is only read.
#
#   python tools/install-test.py <RaceForge.Studio.exe> <real 3.3.5 client to read models from>
#
# The app answers its own install dialogs here (RACEFORGE_TEST_YES=1 works only with RACEFORGE_APPDATA set).
import json, os, shutil, subprocess, sys, tempfile

exe = sys.argv[1]
source_client = sys.argv[2]
root = tempfile.mkdtemp(prefix="rf-install-test-")
client = os.path.join(root, "client")
server = os.path.join(root, "server")
appdata = os.path.join(root, "appdata")
os.makedirs(os.path.join(client, "Data"))
open(os.path.join(client, "Wow.exe"), "wb").close()
open(os.path.join(client, "Data", "common.MPQ"), "wb").close()
os.makedirs(os.path.join(server, "data", "sql", "custom", "db_world"))
open(os.path.join(server, "worldserver.exe"), "wb").close()
os.makedirs(appdata)
json.dump({"WowClientPath": source_client, "WowExportClientPath": client, "WowServerPath": server,
           "ProjectsDirectory": os.path.join(root, "projects")}, open(os.path.join(appdata, "settings.json"), "w"))

env = dict(os.environ, RACEFORGE_APPDATA=appdata, RACEFORGE_TEST_YES="1")
p = subprocess.Popen([exe, "--mcp"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, env=env, text=True, encoding="utf-8")


def send(msg, answer=True):
    p.stdin.write(json.dumps(msg) + "\n")
    p.stdin.flush()
    return json.loads(p.stdout.readline()) if answer else None


def call(n, tool, args):
    r = send({"jsonrpc": "2.0", "id": n, "method": "tools/call", "params": {"name": tool, "arguments": args}})
    text = "".join(c.get("text", "") for c in r.get("result", {}).get("content", []))
    print(f"== {tool}\n{text[:600]}\n", flush=True)
    return text


send({"jsonrpc": "2.0", "id": 0, "method": "initialize", "params": {"protocolVersion": "2025-06-18"}})
send({"jsonrpc": "2.0", "method": "notifications/initialized"}, answer=False)
call(1, "project_create", {"name": "InstallTest"})
call(2, "race_set", {"fields": {"name": "InstallTest", "faction": "Alliance", "bodyGender": "male", "startZone": "Elwynn Forest"}})
call(3, "model_open", {"path": "character/human/male/humanmale.m2"})
call(4, "body_use", {})
call(5, "export_game", {})
said = call(6, "install", {})
p.stdin.close()
p.wait(timeout=60)

patches = [f for f in os.listdir(os.path.join(client, "Data")) if f.lower().startswith("patch-") and f.lower().endswith(".mpq")]
sql = [f for f in os.listdir(os.path.join(server, "data", "sql", "custom", "db_world")) if f.lower().endswith(".sql")]
print("patch in the fake client's Data:", patches)
print("sql in the fake server's db_world:", sql)
ok = bool(patches) and bool(sql)
shutil.rmtree(root, ignore_errors=True)
print("INSTALL TEST OK" if ok else "INSTALL TEST FAILED")
sys.exit(0 if ok else 1)
