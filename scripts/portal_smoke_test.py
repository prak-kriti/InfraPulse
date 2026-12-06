"""InfraPulse Operations Portal smoke test (MVC/Razor, cookie auth + antiforgery).

Usage: python scripts/portal_smoke_test.py [base]
  Compose stack (one app, Portal under the web app): http://localhost:8080/portal   (default)
  Standalone dev Portal:                             http://localhost:5090
Requires the synthetic demo pack. Run scripts/smoke_test.py first so the admin password is already rotated.
"""
import http.cookiejar
import json
import struct
import uuid
import zlib
import os
import re
import sys
import urllib.error
import urllib.parse
import urllib.request

BASE = (sys.argv[1] if len(sys.argv) > 1 else "http://localhost:8080/portal").rstrip("/")
PREFIX = urllib.parse.urlparse(BASE).path          # "/portal" in the unified stack, "" standalone
ORIGIN = BASE[: len(BASE) - len(PREFIX)]
DEMO_PW = os.environ.get("DEMO_PASSWORD", "Demo-Pass-2026")
ADMIN_BOOTSTRAP_PW = os.environ.get("ADMIN_BOOTSTRAP_PASSWORD", "ChangeMe-Admin-2026")

def session():
    cj = http.cookiejar.CookieJar()
    return urllib.request.build_opener(urllib.request.HTTPCookieProcessor(cj))
def get(o, path):
    try:
        r = o.open(BASE + path); return r.status, r.read().decode(), r.geturl()
    except urllib.error.HTTPError as e: return e.code, e.read().decode(), path
def post(o, path, data, page):
    tok = re.search(r'name="__RequestVerificationToken" type="hidden" value="([^"]+)"', page).group(1)
    data["__RequestVerificationToken"] = tok
    try:
        r = o.open(BASE + path, urllib.parse.urlencode(data).encode()); return r.status, r.read().decode(), r.geturl()
    except urllib.error.HTTPError as e: return e.code, e.read().decode(), path
ok = 0; bad = 0
def check(c, label):
    global ok, bad
    print(("  PASS  " if c else "  FAIL  ") + label); ok += c; bad += (not c)
o = session()
s, page, url = get(o, "/Operations")
if PREFIX:
    check("/open-portal?returnUrl=" in url, "unauthenticated user sent to the web app for single sign-on")
else:
    check("/Account/Login" in url, "unauthenticated user redirected to login")
s, page, url = get(o, "/Account/Login")
s, page, url = post(o, "/Account/Login", {"Email": "citizen1@infrapulse.example", "Password": DEMO_PW}, page)
check("municipal staff only" in page, "citizen refused by portal")
s, page, url = get(o, "/Account/Login")
s, page, url = post(o, "/Account/Login", {"Email": "officer.roads@infrapulse.example", "Password": DEMO_PW}, page)
check(url.endswith("/Operations") and "complaint queue" in page, "officer lands on queue")
ids = re.findall(r'/Operations/Details/([0-9a-f-]{36})', page)
check(len(ids) > 0, f"queue lists {len(set(ids))} complaints")
sub = re.search(r'href="[^"]*/Operations/Details/([0-9a-f-]{36})">[^<]+</a></td>\s*<td>Deep pothole', page)
s, d, _ = get(o, "/Operations/Details/" + (sub.group(1) if sub else ids[0]))
check(s == 200 and "Lifecycle history" in d, "complaint detail renders")
if sub and '/Operations/Verify/' in d:
    s, d2, url = post(o, f"/Operations/Verify/{sub.group(1)}", {"priority": "High", "rowVersion": re.search(r'name="rowVersion" value="([^"]+)"', d).group(1)}, d)
    check("Complaint verified." in d2, "verify via portal form (antiforgery)")
s, q, _ = get(o, "/Operations?Mine=true")
mine = re.findall(r'/Operations/Details/([0-9a-f-]{36})', q)
check(s == 200 and len(mine) > 0, f"'my tickets' filter lists {len(set(mine))} routed ticket(s)")
if mine:
    s, d, _ = get(o, "/Operations/Details/" + mine[0])
    check("Citizen contact" in d and re.search(r'href="tel:(\+|&#x2B;)91', d) is not None, "routed ticket shows the citizen's phone with a Call link")
    s, d2, _ = post(o, f"/Operations/LogCall/{mine[0]}", {"outcome": "NoAnswer", "notes": "Portal smoke call"}, d)
    check("Call logged." in d2 and "Portal smoke call" in d2, "officer logs a call via portal form")
s, d, _ = get(o, "/Reports/Overdue"); check(s == 200 and "Overdue complaints" in d, "overdue report")
s, d, _ = get(o, "/Reports/Summary"); check(s == 200 and "Field-worker workload" in d, "summary report")
s, d, _ = get(o, "/Admin/Audit"); check("AccessDenied" in _ or "Access denied" in d, "officer cannot open audit viewer")
a = session()
s, page, _ = get(a, "/Account/Login")
for pw in ("Admin-Secure-2026", ADMIN_BOOTSTRAP_PW):
    s, d, url = post(a, "/Account/Login", {"Email": "admin@infrapulse.example", "Password": pw}, page)
    if "/Admin/Tickets" in url: break
    page = d
check("/Admin/Tickets" in url and "Ticket dashboard" in d, "admin lands on ticket dashboard")
check("tel:" not in d and "Deep pothole" not in d and "Asha" not in d, "admin ticket dashboard is de-identified (BR-37)")
unrouted = re.search(r'action="[^"]*/Admin/RouteTicket/([0-9a-f-]{36})"', d)
check(unrouted is not None, "admin can route tickets to a handling officer")
if unrouted:
    form = d[unrouted.start():d.index("</form>", unrouted.start())]
    officer_id = re.search(r'<option value="([0-9a-f-]{36})"', form).group(1)
    s, d2, rurl = post(a, f"/Admin/RouteTicket/{unrouted.group(1)}", {"officerId": officer_id, "returnUrl": PREFIX + "/Admin/Tickets"}, d)
    check("Ticket routed" in d2 or "no_change" in d2 or "already" in d2.lower(), "route ticket via portal form (antiforgery)")
    check(rurl.startswith(BASE + "/Admin/Tickets") and "Ticket dashboard" in d2, "after routing, admin stays in the Portal")
s, d, _ = get(a, "/Admin/Audit"); check(s == 200 and "Audit trail" in d, "admin audit viewer")
s, d, url = get(a, "/Operations"); check("Access denied" in d, "admin cannot open operations queue (BR-37)")
s, d, _ = get(a, "/Admin/Summary"); check(s == 200 and "Field-worker workload" not in d, "admin summary is de-identified")

if PREFIX:
    # Single sign-on: web-app session -> single-use ticket -> Portal cookie, no second password.
    def api(path, body, token=None):
        req = urllib.request.Request(ORIGIN + path, json.dumps(body).encode(), {"Content-Type": "application/json"})
        if token: req.add_header("Authorization", "Bearer " + token)
        try:
            with urllib.request.urlopen(req) as r: return r.status, json.loads(r.read() or b"null")
        except urllib.error.HTTPError as e: return e.code, None
    s, auth = api("/api/auth/login", {"email": "officer.roads@infrapulse.example", "password": DEMO_PW})
    s, t = api("/api/auth/portal-ticket", {}, auth["accessToken"])
    check(bool(s == 200 and t and t["ticket"]), "web app issues a portal ticket to an officer")
    sso = session()
    form = urllib.parse.urlencode({"ticket": t["ticket"], "returnUrl": PREFIX + "/Operations?Mine=true"}).encode()
    r = sso.open(BASE + "/Account/Sso", form); page = r.read().decode()
    check(r.geturl().endswith("/Operations?Mine=true") and "complaint queue" in page, "ticket signs the officer into the Portal (no password)")
    r = session().open(BASE + "/Account/Sso", form); page = r.read().decode()
    check("expired" in page and "complaint queue" not in page, "a used ticket cannot be replayed")
    s, auth = api("/api/auth/login", {"email": "citizen1@infrapulse.example", "password": DEMO_PW})
    s, _t = api("/api/auth/portal-ticket", {}, auth["accessToken"])
    check(s == 403, "citizens cannot get a portal ticket")
    home = session().open(ORIGIN + "/").read().decode()
    check("<ip-root" in home, "web app and Portal share one address")

# ---------------------------------------------------------------- field work in the Portal
def api_call(method, path, body=None, token=None):
    req = urllib.request.Request(ORIGIN_API + path, json.dumps(body).encode() if body is not None else None,
                                 {"Content-Type": "application/json"}, method=method)
    if token: req.add_header("Authorization", "Bearer " + token)
    with urllib.request.urlopen(req) as r: return json.loads(r.read() or b"null")
def png(color):
    raw = b"".join(bytes([0]) + bytes(color) * 16 for _ in range(16))
    chunk = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d))
    sig = bytes([0x89]) + b"PNG" + bytes([13, 10, 26, 10])
    return sig + chunk(b"IHDR", struct.pack(">IIBBBBB", 16, 16, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw)) + chunk(b"IEND", b"")
CRLF = bytes([13, 10]).decode()
def upload(o, path, fields, file_bytes, page):
    fields["__RequestVerificationToken"] = re.search(r'name="__RequestVerificationToken" type="hidden" value="([^"]+)"', page).group(1)
    boundary = uuid.uuid4().hex; body = b""
    for k, v in fields.items():
        body += (f'--{boundary}{CRLF}Content-Disposition: form-data; name="{k}"{CRLF}{CRLF}{v}{CRLF}').encode()
    body += (f'--{boundary}{CRLF}Content-Disposition: form-data; name="file"; filename="e.png"{CRLF}Content-Type: image/png{CRLF}{CRLF}').encode()
    body += file_bytes + CRLF.encode() + f"--{boundary}--{CRLF}".encode()
    req = urllib.request.Request(BASE + path, body, {"Content-Type": f"multipart/form-data; boundary={boundary}"})
    r = o.open(req); return r.status, r.read().decode(), r.geturl()

ORIGIN_API = os.environ.get("API_BASE", ORIGIN if PREFIX else "http://localhost:5080")
print("[field work]")
cit = api_call("POST", "/api/auth/login", {"email": "citizen2@infrapulse.example", "password": DEMO_PW})["accessToken"]
lk = api_call("GET", "/api/lookups", token=cit)
cat = next(c for c in lk["categories"] if c["name"] == "Pothole")
ward = next(w for w in lk["wards"] if "Charbagh" in w["name"])
cid = api_call("POST", "/api/complaints", {"title": "Portal field-work smoke pothole", "description": "Synthetic portal smoke-test complaint.",
               "categoryId": cat["id"], "wardId": ward["id"], "latitude": 26.8325, "longitude": 80.9225}, cit)["id"]
s, d, _ = get(o, f"/Operations/Details/{cid}")
rv = lambda page: re.search(r'name="rowVersion" value="([^"]+)"', page).group(1)
s, d, _ = post(o, f"/Operations/Verify/{cid}", {"priority": "High", "rowVersion": rv(d)}, d)
bina = re.search(r'<option value="([0-9a-f-]{36})">Worker Bina Builder', d)
s, d, _ = post(o, f"/Operations/Assign/{cid}", {"workerId": bina.group(1) if bina else "", "note": "Bring cold-mix", "rowVersion": rv(d)}, d)
check("Field worker assigned." in d, "officer verifies and assigns a field worker in the Portal")

w = session()
s, page, _ = get(w, "/Account/Login")
s, page, url = post(w, "/Account/Login", {"Email": "worker.roads2@infrapulse.example", "Password": DEMO_PW}, page)
check(url.split("?")[0].endswith("/Work") and "My assignments" in page, "field worker signs in and lands on My assignments")
m = re.search(r'href="[^"]*/Work/Details/([0-9a-f-]{36})">([^<]+)</a>', page)
num = api_call("GET", f"/api/complaints/{cid}", token=cit)["complaintNumber"]
aid = next((x for x, n in re.findall(r'href="[^"]*/Work/Details/([0-9a-f-]{36})">([^<]+)</a>', page) if n == num), None)
check(aid is not None, f"new assignment {num} is listed for the worker")
s, d, _ = get(w, f"/Work/Details/{aid}")
check("Citizen" not in d and "citizen2" not in d, "worker view shows no citizen identity")
s, d, _ = post(w, f"/Work/Accept/{aid}", {}, d);               check("Assignment accepted" in d, "accept assignment")
s, d, _ = upload(w, f"/Work/Evidence/{aid}", {"kind": "Before"}, png((200, 80, 40)), d); check("Before photo uploaded" in d, "upload Before evidence")
s, d, _ = post(w, f"/Work/Start/{aid}", {}, d);                check("Work started" in d, "start field work")
s, d, _ = post(w, f"/Work/Submit/{aid}", {"note": "too early"}, d); check("photo is required before submitting" in d and "In Progress" in d, "cannot submit without an After photo")
s, d, _ = post(w, f"/Work/Log/{aid}", {"note": "Cut and cleaned the pothole edges"}, d); check("Cut and cleaned" in d, "add a work-log entry")
s, d, _ = upload(w, f"/Work/Evidence/{aid}", {"kind": "After"}, png((60, 60, 60)), d); check("After photo uploaded" in d, "upload After evidence")
photo = re.search(r'<img src="([^"]+/Work/Photo/[0-9a-f-]{36})"', d)
check(photo is not None and w.open(ORIGIN + photo.group(1)).headers.get("Content-Type") == "image/jpeg", "evidence photo is served (re-encoded JPEG)")
s, d, _ = post(w, f"/Work/Submit/{aid}", {"note": "Patched and compacted"}, d); check("submitted for the officer" in d, "submit work for review")
s, d, _ = get(w, "/Operations"); check("Access denied" in d, "field worker cannot open the officer queue")
s, d, _ = get(o, f"/Operations/Details/{cid}"); check("pending review" in d.lower() and "Patched and compacted" in d, "officer sees the submitted work")

# ---------------------------------------------------------------- profiles and account management
print("[profiles and accounts]")
for sess, email in ((o, "officer.roads@infrapulse.example"), (w, "worker.roads2@infrapulse.example"), (a, "admin@infrapulse.example")):
    s, d, _ = get(sess, "/Profile")
    check(s == 200 and "My profile" in d and email in d, f"profile page for {email.split('@')[0]}")
s, d, _ = get(w, "/Profile")
s, d, _ = post(w, "/Profile", {"fullName": "Worker Bina Builder", "phoneNumber": "+91 50000 00777"}, d)
check("Profile saved" in d and "50000 00777" in d, "field worker edits their phone number")
s, d, _ = post(w, "/Profile", {"fullName": "Worker Bina Builder", "phoneNumber": "not a phone"}, d)
check("valid phone number" in d, "invalid phone number is rejected")
s, d, url = get(session(), "/Profile")
check("/Profile" not in url.split("returnUrl")[0], "profile requires sign-in")

s, d, _ = get(a, "/Admin/Users")
check("Create a staff account" in d and "worker.roads2@infrapulse.example" in d, "admin sees all accounts")
roads = re.search(r'<option value="(\d+)">Roads &amp; Footpaths</option>', d)
email = f"fw.{uuid.uuid4().hex[:8]}@infrapulse.test"
s, d, url = post(a, "/Admin/CreateUser", {"fullName": "Portal New Worker", "email": email, "role": "FieldWorker", "departmentId": roads.group(1) if roads else ""}, d)
temp = re.search(r"shown once, give it to them securely\): (Tmp-[A-Za-z0-9]+)", d)
check("/Admin/UserDetails/" in url and temp is not None, "admin creates a field-worker account with a one-time password")
check("Recent account activity" in d and "Must change temporary password" in d, "new account detail shows status and activity")
nw = session()
s, page, _ = get(nw, "/Account/Login")
s, page, url = post(nw, "/Account/Login", {"Email": email, "Password": temp.group(1) if temp else ""}, page)
check("change your temporary password" in page, "new staff must change the temporary password before using the Portal")
s, d, _ = get(a, "/Admin/Users?Search=worker.roads2")
wid = re.search(r'/Admin/UserDetails/([0-9a-f-]{36})', d)
s, d, _ = get(a, f"/Admin/UserDetails/{wid.group(1)}")
check("Active sessions" in d and "Active assignments" in d and "auth.login.succeeded" in d, "admin monitors a field worker's sessions, workload and activity")
check("Charbagh" not in d and "pothole" not in d.lower(), "account monitoring shows no complaint content (BR-37)")
s, d, _ = post(a, f"/Admin/SignOutEverywhere/{wid.group(1)}", {}, d)
check("All sessions of this account have been ended" in d, "admin signs the worker out everywhere")
s, d, url = get(w, "/Work")
check("/open-portal" in url or "/Account/Login" in url, "worker's Portal session ended")

print(f"{ok} passed, {bad} failed"); sys.exit(1 if bad else 0)
