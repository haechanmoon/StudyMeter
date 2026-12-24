import hashlib, json, os, subprocess, sys, tempfile
from pathlib import Path
SERVER = str(Path(__file__).parent / "studymeter_mcp.py")
failures = 0
def check(name, ok):
    global failures
    print("PASS" if ok else "FAIL", name)
    failures += not ok
def talk(folder, messages):
    env = {"STUDYMETER_DIR": folder, "PATH": "/usr/bin:/bin"}
    text = "".join((m if isinstance(m, str) else json.dumps(m)) + "\n" for m in messages)
    run = subprocess.run(["/usr/bin/python3", SERVER], input=text.encode(), stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=env, timeout=20)
    if run.stderr: print(run.stderr.decode())
    return [json.loads(line) for line in run.stdout.decode().splitlines()]
def call(folder, name, **arguments):
    r = talk(folder, [{"jsonrpc": "2.0", "id": 1, "method": "tools/call", "params": {"name": name, "arguments": arguments}}])[0]["result"]
    text = r["content"][0]["text"]
    return (text, True) if r.get("isError") else (json.loads(text), False)
def rec(time, category, title="Coin Change - LeetCode"):
    return {"time": time, "category": category, "app": "Chrome", "title": title, "reason": ""}
with tempfile.TemporaryDirectory() as d:
    records = [rec("00:00", "study"), rec("23:58", "study"), rec("23:59", "study"), rec("00:01", "distract", "cats\n- YouTube"), rec("00:05", "study"), rec("00:06", "away", "")]
    Path(d, "2026-01-01.json").write_text(json.dumps(records)); Path(d, "rules.json").write_text("{}"); Path(d, "2026-01-02.json").write_text("broken")
    before = {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in Path(d).iterdir()}
    out = talk(d, [{"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2025-06-18"}}, {"jsonrpc": "2.0", "method": "notifications/initialized"}, {"jsonrpc": "2.0", "id": "a", "method": "tools/list"}, {"jsonrpc": "2.0", "id": 3, "method": "nope"}, "garbage", {"jsonrpc": "2.0", "id": 4, "method": "ping"}])
    check("handshake", out[0]["result"]["serverInfo"]["name"] == "studymeter" and out[0]["result"]["protocolVersion"] == "2025-06-18")
    check("notification gets no reply, ids kept", [m["id"] for m in out] == [1, "a", 3, None, 4])
    check("three read-only tools", len(out[1]["result"]["tools"]) == 3 and all(t["annotations"]["readOnlyHint"] for t in out[1]["result"]["tools"]))
    check("unknown method is an error", out[2]["error"]["code"] == -32601 and out[3]["error"]["code"] == -32700)
    day, _ = call(d, "get_study_day", day="2026-01-01")
    check("totals", (day["study_minutes"], day["distract_minutes"], day["away_minutes"], day["at_desk_minutes"], day["study_percent_of_desk"]) == (4, 1, 1, 5, 80))
    check("night joins across midnight", day["longest_study_block"] == {"start": "23:58", "end": "00:00", "category": "study", "minutes": 3})
    meter = day["dashboard_meter"]
    check("dashboard numbers", (meter["study"], meter["desk"], meter["distract"], meter["unclear"], meter["first"], meter["updated"]) == (4, 5, 1, 0, "23:58", "00:06"))
    Path(d, "2026-01-04.json").write_text(json.dumps([rec("05:09", "unclear"), rec("05:10", "away"), rec("08:40", "study"), rec("08:42", "study"), rec("08:43", "distract"), rec("08:44", "study")]))
    check("a glance is not sitting down", call(d, "get_study_day", day="2026-01-04")[0]["dashboard_meter"]["first"] == "08:42")
    Path(d, "2026-01-04.json").unlink()
    check("gap splits blocks", [b["minutes"] for b in day["timeline"]] == [3, 1, 1, 1])
    check("title is one line", day["top_distract"][0]["name"] == "cats - YouTube (Chrome)")
    Path(d, "2026-01-03.json").write_text(json.dumps([dict(rec("10:00", "distract", "친구 이름"), app="카카오톡"), dict(rec("10:01", "unclear", "비밀 메일"), app="Mail")], ensure_ascii=False))
    private = json.dumps(call(d, "get_study_day", day="2026-01-03")[0], ensure_ascii=False)
    check("chat and mail titles hidden", "친구 이름" not in private and "비밀 메일" not in private and "카카오톡" in private)
    Path(d, "2026-01-03.json").unlink()
    check("rules file is not a day", call(d, "list_study_days")[0]["days"] == ["2026-01-01", "2026-01-02"])
    check("empty day", call(d, "get_study_day", day="2025-01-01")[0]["recorded"] is False)
    check("path tricks refused", call(d, "get_study_day", day="../rules")[1] and call(d, "get_study_day", day=5)[1])
    check("broken file reported", call(d, "get_study_day", day="2026-01-02")[1])
    check("bad range refused", call(d, "get_study_period", days=0)[1] and call(d, "get_study_period", days=True)[1])
    check("empty period", call(d, "get_study_period", days=1)[0]["total"]["study_percent_of_desk"] == 0)
    check("missing folder", call(d + "/none", "list_study_days")[0]["days"] == [])
    after = {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in Path(d).iterdir()}
    check("nothing was changed", before == after)
print("ALL PASSED" if failures == 0 else "%d FAILED" % failures)
sys.exit(failures > 0)
