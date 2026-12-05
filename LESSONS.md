# Project Lessons Learned (LESSONS.md)

## Incident: Update Failed Loop Recurrence, Stale Copy & Updater Changes (2026-12-06)

### Symptom
User still hit `Update failed — retrying in ...` in Discord when clicking Launch, while the launcher falsely reported success. Discord PTB had to be opened externally.

### Root Causes
1. **Duplicate Stale Working Copy**:
   User was running `S:\Apps\Best-DPI-for-Discord-Turkey-Fixed\...\Discord_Gaming_Launcher.exe`, which still ran old broken `ciadpi` parameters (`--split 1 --disorder 3+s --mod-http=h,d --auto=torst --tlsrec 1+s`) and a blind 8.5s timer, while the October 27 fixes were uncommitted in `NEW DNS` and `Discord_Gaming_Launcher.exe` in `NEW DNS` was missing.
2. **Discord Updater Bootstrap Evolution**:
   Discord moved primary launch/update logic into root `Discord.exe` / `DiscordPTB.exe` (`updater_bootstrap.exe` + `install-state\app.toml`), leaving Squirrel `Update.exe` launching older versions (e.g., `1.0.1235` instead of `1.0.1236` on PTB).
3. **Blind Timer vs Real Update Duration**:
   Even with `--split 2`, PTB took ~12s and Dual Launch took ~17s to clear `checking-for-updates` -> `launching` (and real downloads take 23s+), so a fixed 8.5s/10s timer risked cutting `ProxyEnable = 1` prematurely.
4. **Stuck Unproxied Instances**:
   If Discord was already running without `--proxy-server=http://127.0.0.1:8080`, launching again did not apply the local bridge to the existing instance.
5. **1_Discord_GUI Missing Source & Stale Args**:
   `Discord_Safe_GUI.exe` had no `.cs` source in repo and still embedded the broken `--split 1 --disorder 3+s ...` arguments.

### Solution & Prevention (v1.1)
1. **Reclaim & Enforce Own Healthy Engines**:
   `StartEngines` checks executable path (`IsOurProcess`) and replaces foreign/stale `ciadpi.exe`/`http_bridge.exe`, backed by an auto-tuner probing `updates.discord.com` across verified profiles (`--split 2`, `--tlsrec 1+s --split 2`, `--disoob 1`, `--split 2 --disorder 1+s`) and saving to `engine_profile.txt`.
2. **Root Bootstrap First + Stuck-Process Cleanup**:
   Launch root `Discord.exe` / `DiscordPTB.exe` first (falling back to `Update.exe` then `app-*`), and inspect running instances via WMI + logs to kill unproxied/stuck instances before launch.
3. **Log-Driven Honest Monitoring + Repair Button**:
   Monitor `Discord_updater_rCURRENT.log`, `DiscordPTB_updater_rCURRENT.log`, and `renderer_js.log` until `launching`/`Update to latest complete` before disabling `ProxyEnable`, never reporting success if `ERROR` occurred, and providing a one-click Repair button.
4. **Sync All Folders & Release via GitHub**:
   Added `DiscordSafeGUI.cs` in Folder 1, updated `turkey_dnsredir.ps1` in Folder 3 and `http_bridge.cs` in Folders 1/3/4, compiled all EXEs cleanly, committed, and tagged `v1.1`.

---

## Incident: Discord Update Failed Loop (2026-10-27)

### Symptom
When opening Discord via `Discord_Gaming_Launcher.exe`, the splash screen got stuck in an infinite loop:
`Update failed — retrying in 4 sec...`
Log traces in `Discord_updater_rCURRENT.log` showed `UnexpectedEof during handshake` and `ConnectionReset (10054)` on `https://updates.discord.com/`.

### Root Causes
1. **DPI Bypass Parameters**:
   The arguments `-i 127.0.0.1 -p 1080 --split 1 --disorder 3+s --mod-http=h,d --auto=torst --tlsrec 1+s` broke Cloudflare TLS 1.2 handshakes to `updates.discord.com`, resulting in `unexpected EOF during handshake`.
2. **HTTP Bridge Dropping Certificate Revocation (CRL) Traffic**:
   `http_bridge.cs` dropped all connections to hosts not matching `*discord*`. When Windows Schannel tried to verify certificate revocation at `c.pki.goog`, the connection was closed, failing with `CRYPT_E_REVOCATION_OFFLINE (0x80092013)`.
3. **Premature Proxy Disabling Timer**:
   `DiscordGamingLauncher.cs` had a blind 8.5-second timer that forcibly set `ProxyEnable = 0`. When Discord released a mandatory 89.5 MB update, the proxy connection was cut midway through downloading, causing a permanent failure loop.
4. **Unapplied Build**:
   Previous diagnostic tests identified parts of the issue, but the source files were never updated and recompiled to disk.

### Solution & Prevention
1. **Tested & Proven Parameters**:
   Replaced `ciadpi` parameters with `-i 127.0.0.1 -p 1080 --split 2`. Tested empirically against `updates.discord.com`, `discord.com`, `gateway.discord.gg`, `dl2.discordapp.net`, and `pythonanywhere.com` with 100% success on both TLS 1.2 and TLS 1.3.
2. **Dual-Path Routing in HTTP Bridge**:
   `http_bridge.cs` now routes blocked hosts (`discord`, `dis.gd`, `pythonanywhere`) through SOCKS5 (`ciadpi`), and transparently routes all other hosts (CRL checks, OCSP, game servers) directly via `DirectConnect`.
3. **Adaptive Update Monitoring**:
   Replaced the blind 8.5-second timer in `DiscordGamingLauncher.cs` with an active monitor that checks if `Update.exe` is finished before reverting `ProxyEnable` to 0.
4. **Fail-Safe Registry Cleanup**:
   Added cleanup in `FormClosing` so `ProxyEnable` is never left set to 1 if the user exits the app.
5. **Always Verify Live**:
   Never declare a fix complete without compiling and launching the actual executable and confirming that Discord loads into `Friends - Discord` with `Update to latest complete`.
