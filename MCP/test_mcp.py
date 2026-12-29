import hashlib, json, os, subprocess, sys, tempfile
from pathlib import Path
from datetime import datetime, timedelta
from zoneinfo import ZoneInfo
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
def slice_row(time, start, ms, category="study", **extra):
    return dict(rec(time, category), offsetMS=start, durationMS=ms, **extra)


with tempfile.TemporaryDirectory() as d:
    key = "2026-02-10"
    rows = [
        slice_row("10:00", 0, 25_000),
        slice_row("10:00", 25_000, 35_000),
        slice_row("10:00", 1, 55_000),  # overlaps the two valid slices
        slice_row("10:01", 0, 14_000),
        slice_row("10:01", 14_000, 46_000, "distract"),
        slice_row("10:02", 0, 10_000, "distract"),
        slice_row("10:02", 10_000, 50_000),
        slice_row("10:03", 0, 35_000),
        slice_row("10:03", 36_000, 24_000),  # a one-second gap
        slice_row("10:04", 0, 60_001),
        slice_row("25:00", 0, 60_000),
        dict(rec("10:04", "study"), offsetMS=0),
    ]
    Path(d, key + ".json").write_text(json.dumps(rows))
    day, _ = call(d, "get_study_day", day=key)
    check("slice totals and exact desk ratio", (day["study_minutes"], day["distract_minutes"],
          day["at_desk_minutes"], day["study_percent_of_desk"]) == (3, 0, 3, 77))
    check("short sessions grouped by hour and activity", day["study_minutes_by_hour"] == {"10": 3}
          and day["top_study"] == [{"name": "Coin Change - LeetCode (Chrome)", "minutes": 3}])
    check("same rounded minute but correct longest block", day["longest_study_block"] ==
          {"start": "10:02", "end": "10:03", "category": "study", "minutes": 1})
    check("slice gaps split and continuous category switches count at desk",
          len(day["timeline"]) == 4 and day["dashboard_meter"]["first"] == "10:00")
    rows = [slice_row("23:59", 30_000, 30_000), rec("00:00", "study"), slice_row("00:01", 0, 40_000)]
    Path(d, key + ".json").write_text(json.dumps(rows))
    day, _ = call(d, "get_study_day", day=key)
    check("mixed legacy and new samples, under three minutes",
          day["dashboard_meter"]["first"] is None and day["longest_study_block"]["minutes"] == 2)

with tempfile.TemporaryDirectory() as d:
    rows = [dict(rec("08:00", "study", "private conversation"), app="ChatGPT"),
            dict(rec("08:01", "study", "private session"), bundleID="com.openai.codex"),
            dict(rec("08:02", "study", "private command"), app="Terminal"),
            rec("08:03", "study", "private web chat - ChatGPT")]
    folder = Path(d, "ChatTitles.noindex")
    folder.mkdir()
    hidden = folder / "2026-03-03.json"
    hidden.write_text(json.dumps([rec("08:03", "study", "private index data")]))
    Path(d, "2026-03-03.json").symlink_to(hidden)
    Path(d, "2026-03-04.json").write_text(json.dumps(rows))
    day, _ = call(d, "get_study_day", day="2026-03-04")
    check("no ChatGPT or terminal titles", "private" not in json.dumps(day) and day["study_minutes"] == 4)
    check("never enter sidecar files", call(d, "list_study_days")[0]["days"] == ["2026-03-04"]
          and call(d, "get_study_day", day="2026-03-03")[0]["recorded"] is False)

with tempfile.TemporaryDirectory() as d:
    today = (datetime.now(ZoneInfo("Asia/Seoul")) - timedelta(hours=5)).date()
    for key in [today, today - timedelta(days=1)]:
        Path(d, key.isoformat() + ".json").write_text(json.dumps([slice_row("10:00", 0, 32_000)]))
    period, _ = call(d, "get_study_period", days=2)
    check("Seoul study date, combine subminute fractions across days",
          period["to"] == today.isoformat() and period["total"]["study_minutes"] == 1
          and [row["study_minutes"] for row in period["per_day"]] == [0, 0]
          and period["study_minutes_by_hour"] == {"10": 1})
print("ALL PASSED" if failures == 0 else "%d FAILED" % failures)
sys.exit(failures > 0)
