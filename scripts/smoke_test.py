#!/usr/bin/env python3
"""
InfraPulse end-to-end API smoke test (synthetic demo data only).

Exercises the full workflow from the project plan (section 4) plus key security boundaries.
Usage:  python scripts/smoke_test.py [base_url]      (default http://localhost:5080)
Requires the demo pack to be loaded (Seed:DemoData=true, Seed:DemoPassword=Demo-Pass-2026).
"""
import io
import json
import os
import struct
import sys
import urllib.error
import urllib.request
import uuid
import zlib

BASE = (sys.argv[1] if len(sys.argv) > 1 else "http://localhost:5080").rstrip("/")
DEMO_PW = os.environ.get("DEMO_PASSWORD", "Demo-Pass-2026")
ADMIN_BOOTSTRAP_PW = os.environ.get("ADMIN_BOOTSTRAP_PASSWORD", "ChangeMe-Admin-2026")
passed = failed = 0


def call(method, path, token=None, body=None, files=None, expect=None, cookie=None):
    headers = {}
    data = None
    if token:
        headers["Authorization"] = f"Bearer {token}"
    if cookie:
        headers["Cookie"] = cookie
    if files is not None:
        boundary = uuid.uuid4().hex
        parts = []
        for name, (filename, content, ctype) in files.items():
            parts.append(f"--{boundary}\r\nContent-Disposition: form-data; name=\"{name}\"; filename=\"{filename}\"\r\n"
                         f"Content-Type: {ctype}\r\n\r\n".encode() + content + b"\r\n")
        data = b"".join(parts) + f"--{boundary}--\r\n".encode()
        headers["Content-Type"] = f"multipart/form-data; boundary={boundary}"
    elif body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(BASE + path, data=data, method=method, headers=headers)
    try:
        with urllib.request.urlopen(req) as r:
            status, raw, hdrs = r.status, r.read(), r.headers
    except urllib.error.HTTPError as e:
        status, raw, hdrs = e.code, e.read(), e.headers
    payload = None
    if raw and (hdrs.get("Content-Type") or "").find("json") >= 0:
        payload = json.loads(raw)
    if expect is not None:
        check(status == expect, f"{method} {path} -> {status} (expected {expect})", payload if status != expect else None)
    return status, payload, hdrs


def check(cond, label, detail=None):
    global passed, failed
    if cond:
        passed += 1
        print(f"  PASS  {label}")
    else:
        failed += 1
        print(f"  FAIL  {label}  {json.dumps(detail)[:400] if detail else ''}")


def login(email, pw=DEMO_PW):
    s, p, h = call("POST", "/api/auth/login", body={"email": email, "password": pw})
    assert s == 200, f"login failed for {email}: {s} {p}"
    return p["accessToken"], h.get("Set-Cookie", "").split(";")[0]


def png_with_text_chunk():
    """Tiny 4x4 PNG carrying a tEXt metadata chunk (stands in for embedded metadata)."""
    def chunk(t, d):
        return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
    raw = b"".join(b"\x00" + b"\xff\x00\x00" * 4 for _ in range(4))
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", 4, 4, 8, 2, 0, 0, 0))
            + chunk(b"tEXt", b"GPS\x0012.3456,78.9012") + chunk(b"IDAT", zlib.compress(raw)) + chunk(b"IEND", b""))


print(f"InfraPulse smoke test against {BASE}\n")

print("[auth]")
call("GET", "/health", expect=200)
call("GET", "/api/officer/dashboard", expect=401)
s, p, _ = call("POST", "/api/auth/login", body={"email": "citizen1@infrapulse.example", "password": "wrong-password"})
check(s == 401 and p.get("code") == "invalid_credentials", "bad password is rejected generically")
cit, cit_cookie = login("citizen1@infrapulse.example")
off, _ = login("officer.roads@infrapulse.example")
wrk, _ = login("worker.roads1@infrapulse.example")
s, p, h = call("POST", "/api/auth/refresh", cookie=cit_cookie)
check(s == 200 and p.get("accessToken"), "refresh cookie rotates and issues a new access token")
new_cookie = h.get("Set-Cookie", "").split(";")[0]
s, _, _ = call("POST", "/api/auth/refresh", cookie=cit_cookie)
check(s == 401, "re-using a rotated refresh token is rejected (reuse detection)")
s, _, _ = call("POST", "/api/auth/refresh", cookie=new_cookie)
check(s == 401, "reuse detection revoked the whole token family")
cit, _ = login("citizen1@infrapulse.example")

print("\n[role isolation]")
call("GET", "/api/officer/complaints", token=cit, expect=403)
call("GET", "/api/admin/users", token=off, expect=403)
call("GET", "/api/worker/assignments", token=off, expect=403)
call("POST", "/api/complaints", token=off, body={}, expect=403)

print("\n[citizen submits]")
s, lookups, _ = call("GET", "/api/lookups", token=cit, expect=200)
pothole = next(c for c in lookups["categories"] if c["name"] == "Pothole")
ward = lookups["wards"][0]
call("POST", "/api/complaints", token=cit, body={"title": "x", "description": "short", "categoryId": pothole["id"],
     "wardId": ward["id"], "latitude": 1.0, "longitude": 1.0}, expect=400)
s, created, _ = call("POST", "/api/complaints", token=cit, expect=201, body={
    "title": "Smoke test pothole", "description": "Synthetic smoke-test complaint about a pothole.",
    "categoryId": pothole["id"], "wardId": ward["id"], "latitude": 26.8491, "longitude": 80.94811,
    "addressText": "Smoke test street"})
cid = created["id"]
check(created["complaintNumber"].startswith("IP-") and created["status"] == "Submitted", f"complaint {created['complaintNumber']} created as Submitted")
s, photo, _ = call("POST", f"/api/complaints/{cid}/photos", token=cit, files={"file": ("p.png", png_with_text_chunk(), "image/png")}, expect=201)
s, _, h = call("GET", f"/api/photos/{photo['id']}", token=cit)
check(s == 200 and h.get("Content-Type") == "image/jpeg", "uploaded photo is re-encoded as JPEG")
call("POST", f"/api/complaints/{cid}/photos", token=cit, files={"file": ("x.png", b"not an image at all", "image/png")}, expect=400)
other, _ = login("citizen2@infrapulse.example")
call("GET", f"/api/complaints/{cid}", token=other, expect=404)
call("GET", f"/api/photos/{photo['id']}", token=other, expect=404)

print("\n[officer verifies and assigns]")
s, detail, _ = call("GET", f"/api/officer/complaints/{cid}", token=off, expect=200)
stale = detail["rowVersion"]
call("POST", f"/api/officer/complaints/{cid}/verify", token=off, body={"priority": "High", "rowVersion": stale}, expect=204)
call("POST", f"/api/officer/complaints/{cid}/verify", token=off, body={"priority": "High"}, expect=409)
call("PUT", f"/api/officer/complaints/{cid}/priority", token=off, body={"priority": "Critical", "rowVersion": stale}, expect=409)
s, workers, _ = call("GET", f"/api/officer/complaints/{cid}/eligible-workers", token=off, expect=200)
w1 = next(w for w in workers if w["fullName"] == "Worker Arjun Asphalt")
call("POST", f"/api/officer/complaints/{cid}/assign", token=off, body={"workerId": w1["id"], "note": "Urgent"}, expect=204)
water_off, _ = login("officer.water@infrapulse.example")
call("GET", f"/api/officer/complaints/{cid}", token=water_off, expect=404)

print("\n[worker declines -> status restored, reassign, accept, work, submit]")
s, assignments, _ = call("GET", "/api/worker/assignments", token=wrk, expect=200)
aid = next(a["assignmentId"] for a in assignments if a["complaintId"] == cid)
call("POST", f"/api/worker/assignments/{aid}/decline", token=wrk, body={"reason": "On leave today"}, expect=204)
s, d, _ = call("GET", f"/api/officer/complaints/{cid}", token=off)
check(d["status"] == "Verified", "decline restores pre-assignment status (Verified)")
call("POST", f"/api/officer/complaints/{cid}/assign", token=off, body={"workerId": w1["id"]}, expect=204)
s, assignments, _ = call("GET", "/api/worker/assignments", token=wrk)
aid = next(a["assignmentId"] for a in assignments if a["complaintId"] == cid and a["status"] == "Pending")
w2, _ = login("worker.roads2@infrapulse.example")
call("GET", f"/api/worker/assignments/{aid}", token=w2, expect=404)
call("POST", f"/api/worker/assignments/{aid}/start", token=wrk, expect=409)
call("POST", f"/api/worker/assignments/{aid}/accept", token=wrk, expect=204)
call("POST", f"/api/worker/assignments/{aid}/accept", token=wrk, expect=409)
call("POST", f"/api/worker/assignments/{aid}/start", token=wrk, expect=204)
s, wd, _ = call("GET", f"/api/worker/assignments/{aid}", token=wrk, expect=200)
check("citizen" not in json.dumps(wd).lower(), "worker view contains no citizen identity")
call("POST", f"/api/worker/assignments/{aid}/logs", token=wrk, body={"note": "Cold-mix patch applied"}, expect=201)
call("POST", f"/api/worker/assignments/{aid}/submit", token=wrk, body={}, expect=409)
call("POST", f"/api/worker/assignments/{aid}/photos?kind=After", token=wrk, files={"file": ("a.png", png_with_text_chunk(), "image/png")}, expect=201)
call("POST", f"/api/worker/assignments/{aid}/submit", token=wrk, body={"note": "Done"}, expect=204)

print("\n[officer review: return, then approve]")
call("POST", f"/api/officer/complaints/{cid}/review", token=off, body={"approve": False}, expect=409)
call("POST", f"/api/officer/complaints/{cid}/review", token=off, body={"approve": False, "note": "Edges not sealed"}, expect=204)
call("POST", f"/api/worker/assignments/{aid}/submit", token=wrk, body={"note": "Edges sealed"}, expect=204)
call("POST", f"/api/officer/complaints/{cid}/review", token=off, body={"approve": True, "note": "Good"}, expect=204)
s, cd, _ = call("GET", f"/api/complaints/{cid}", token=cit, expect=200)
check(cd["status"] == "Resolved" and cd["canRequestReopen"], "citizen sees Resolved and may request reopening")
check("Arjun" not in json.dumps(cd), "citizen view does not disclose worker identity")
check([h["toStatus"] for h in cd["history"]][:3] == ["Submitted", "Verified", "Assigned"], "lifecycle history recorded")

print("\n[reopening]")
s, rr, _ = call("POST", f"/api/complaints/{cid}/reopen-requests", token=cit, body={"reason": "Pothole has reappeared after rain"}, expect=201)
call("POST", f"/api/complaints/{cid}/reopen-requests", token=cit, body={"reason": "Pothole has reappeared after rain"}, expect=409)
call("POST", f"/api/officer/reopen-requests/{rr['id']}/decide", token=off, body={"approve": True, "note": "Will re-inspect"}, expect=204)
s, d, _ = call("GET", f"/api/officer/complaints/{cid}", token=off)
check(d["status"] == "Reopened" and d["reopenCount"] == 1, "complaint reopened")

print("\n[maps & analytics privacy]")
s, markers, _ = call("GET", "/api/map/complaints", token=cit, expect=200)
public = [m for m in markers if not m["isPrecise"]]
check(public and all(m["id"] is None and m["title"] is None for m in public), "citizen public markers carry no identifiers")
check(all(round(m["latitude"], 3) == m["latitude"] for m in public), "citizen public markers are coarsened")
call("GET", "/api/analytics/summary", token=off, expect=200)
call("GET", "/api/analytics/summary", token=cit, expect=403)

print("\n[administrator (BR-37)]")
s, p, _ = call("POST", "/api/auth/login", body={"email": "admin@infrapulse.example", "password": ADMIN_BOOTSTRAP_PW})
if s == 200:
    adm = p["accessToken"]
    call("GET", "/api/admin/users", token=adm, expect=403)  # password change required first
    s, p, _ = call("POST", "/api/auth/change-password", token=adm, body={"currentPassword": ADMIN_BOOTSTRAP_PW, "newPassword": "Admin-Secure-2026"})
    adm = p["accessToken"]
else:
    adm, _ = login("admin@infrapulse.example", "Admin-Secure-2026")
call("GET", "/api/admin/users", token=adm, expect=200)
call("GET", f"/api/officer/complaints/{cid}", token=adm, expect=403)
call("GET", f"/api/complaints/{cid}", token=adm, expect=403)
call("GET", f"/api/photos/{photo['id']}", token=adm, expect=403)
call("GET", "/api/map/complaints", token=adm, expect=403)
s, an, _ = call("GET", "/api/analytics/summary", token=adm, expect=200)
check(an["workload"] is None, "admin analytics has no worker workload/names")
s, audit, _ = call("GET", "/api/admin/audit?pageSize=100", token=adm, expect=200)
check(all("Smoke test" not in json.dumps(e) for e in audit["items"]), "audit trail contains no complaint content")

print("\n[ticket routing + citizen call]")
s, dash, _ = call("GET", "/api/admin/tickets/dashboard", token=adm, expect=200)
check(dash["total"] >= 1 and len(dash["byDepartment"]) > 0, f"admin ticket dashboard: {dash['open']} open, {dash['unassigned']} not routed")
s, tickets, _ = call("GET", f"/api/admin/tickets?number={created['complaintNumber']}", token=adm, expect=200)
raw = json.dumps(tickets)
check(len(tickets["items"]) == 1 and "Smoke test" not in raw and "Asha" not in raw and "latitude" not in raw,
      "admin ticket list is de-identified (no title, citizen or location)")
s, users, _ = call("GET", "/api/admin/users?search=officer.roads@infrapulse.example", token=adm, expect=200)
s, wusers, _ = call("GET", "/api/admin/users?search=officer.water@infrapulse.example", token=adm, expect=200)
call("PUT", f"/api/admin/tickets/{cid}/handling-officer", token=adm, body={"officerId": wusers["items"][0]["id"]}, expect=400)
call("PUT", f"/api/admin/tickets/{cid}/handling-officer", token=adm, body={"officerId": users["items"][0]["id"]}, expect=204)
call("POST", f"/api/officer/complaints/{cid}/calls", token=adm, body={"outcome": "Answered"}, expect=403)
s, od, _ = call("GET", f"/api/officer/complaints/{cid}", token=off, expect=200)
check(od["canLogCalls"] and od["citizenPhone"] == "+91 50000 00101", "handling officer sees the citizen's phone number")
call("POST", f"/api/officer/complaints/{cid}/calls", token=off, body={"outcome": "Answered", "notes": "Smoke call note"}, expect=201)
s, cd, _ = call("GET", f"/api/complaints/{cid}", token=cit, expect=200)
check(len(cd["officerCalls"]) == 1 and "Smoke call note" not in json.dumps(cd), "citizen sees the call outcome but not the notes")
s, audit, _ = call("GET", "/api/admin/audit?eventType=complaint.citizen_called", token=adm, expect=200)
check(audit["totalCount"] >= 1 and "Smoke call note" not in json.dumps(audit), "call is audited without notes")

print("\n[profiles and account monitoring]")
s, me, _ = call("GET", "/api/profile", token=cit, expect=200)
check(me["role"] == "Citizen" and me["email"] == "citizen1@infrapulse.example", "citizen sees own profile")
call("PUT", "/api/profile", token=cit, body={"fullName": me["fullName"], "phoneNumber": "not a phone"}, expect=400)
s, me2, _ = call("PUT", "/api/profile", token=cit, body={"fullName": me["fullName"], "phoneNumber": me["phoneNumber"]}, expect=200)
check(me2["phoneNumber"] == me["phoneNumber"], "citizen saves profile")
s, users, _ = call("GET", "/api/admin/users?search=officer.roads@infrapulse.example", token=adm, expect=200)
s, ud, _ = call("GET", f"/api/admin/users/{users['items'][0]['id']}", token=adm, expect=200)
check(ud["lastSignInAt"] and any(w["label"] == "Open tickets handled" for w in ud["workload"]), "admin monitors an officer account")
check("Smoke" not in json.dumps(ud) and "entityId" not in json.dumps(ud), "account monitoring carries no complaint content or record ids")
call("GET", f"/api/admin/users/{users['items'][0]['id']}", token=off, expect=403)

print(f"\n{passed} passed, {failed} failed")
sys.exit(1 if failed else 0)
