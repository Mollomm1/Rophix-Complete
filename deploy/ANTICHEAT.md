# Player launcher anticheat

How to set the key, build the launcher, deploy it and turn enforcement on. Run all commands from the repo root
(`C:\ROPHIX\rophix-project`) in an **admin PowerShell** on the vault machine (on a single box that's the box).

## What it is

`RophixPlayerLauncher.exe` stays running next to the client while you play:

- **Before launch:** every client file is checked against the version's manifest (changed files: reinstall), and stray
  `.dll` files next to the exe are deleted.
- **While playing:** every 3 seconds it looks for a debugger on the client, blocked or unsigned DLLs loaded into it, and
  known cheat tools. When it finds one it closes the client, shows **"Anticheat Detected &lt;name&gt;"** and reports it.
- **Heartbeats** to `games.rophix.lol` every 15 seconds, chained (each answers the server's last reply) and signed with
  the **anticheat key** built into the launcher.
- **Reports** land in the admin panel under **Moderation → Abuse reports**, by "Launcher anticheat", reason Exploiting.
  Reports never punish anyone by themselves.

With the site flag **`FFlagLauncherAnticheatRequired`** on, a Windows client can only join while its launcher is
heartbeating, outdated launchers are refused, and players whose launcher goes quiet mid-game are kicked. Studio, Mac,
mobile and the play.rophix.lol web client are never checked.

It all runs on the player's machine, so it stops casual cheating, not a determined reverse engineer.

## 1. Make the key

```powershell
py -I deploy\rophix.py set-anticheat
```

This makes a random 64-character hex key and stores it in the secret store. The games service gets it as
`Anticheat__LauncherSecret` the next time it starts. Never put the key in `appsettings.json` (that file is in git).

## 2. Deploy the services

Rebuild one at a time (rebuilding everything at once overloads the box):

```powershell
py deploy\stack.py rebuild games
py deploy\stack.py rebuild auth
py deploy\stack.py rebuild usermoderation
py deploy\stack.py rebuild admin
```

`py deploy\stack.py status` lists the exact service names if one doesn't match.

Then rebuild the admin panel page so anticheat reports are labelled (it writes straight into the live panel):

```powershell
cd admin-panel; npm run build; cd ..
```

## 3. Build the launcher

The key is passed straight from the secret store into the build, so it never shows on screen or in history:

```powershell
$key = py -I deploy\rophix.py set-anticheat --print
cmake -S bootstrapper -B bootstrapper\build -A x64 "-DROPHIX_AC_SECRET=$key"
Remove-Variable key
cmake --build bootstrapper\build --config Release
```

- If you sign your launchers, add `"-DROPHIX_SIGNER=<cert sha1>"` to the first `cmake` line and sign
  `bootstrapper\build\Release\RophixPlayerLauncher.exe` afterwards.
- `bootstrapper\build\CMakeCache.txt` now contains the key. The folder is in `.gitignore`; don't copy it anywhere public.
- A launcher built **without** the key sends unsigned heartbeats, which games rejects once a key is set. Players
  would then be refused at join when the flag is on.

## 4. Publish it

`publish.py` takes launchers from `C:\ROPHIX\rophix-bootstrapper\build\Release`, not from this repo:

```powershell
copy bootstrapper\build\Release\RophixPlayerLauncher.exe C:\ROPHIX\rophix-bootstrapper\build\Release\
cd C:\ROPHIX\rophix-setup; py -I publish.py player; cd C:\ROPHIX\rophix-project
```

A new launcher makes a new player version. Installed launchers update themselves the next time someone presses Play,
and the website download (`cdn\RophixPlayerLauncher.exe`) is replaced. Publishing from the admin panel's Client page
does the same once the exe is copied.

## 5. Check it works

Press Play on a game from the website, then:

1. **Task Manager:** `RophixPlayerLauncher.exe` is still running next to `RobloxPlayerBeta.exe`.
2. **Launcher log** (`%LocalAppData%\Rophix\Logs`, newest Player log): `anticheat: session for user <you>` and
   `anticheat: watching pid …`, and no `heartbeat answered 409` lines.
3. **Detection:** open Cheat Engine while in game. The client closes with "Anticheat Detected cheatengine-x86_64.exe",
   and a report shows up under Moderation → Abuse reports.

## 6. Turn enforcement on

Wait until most players have pressed Play once (so they're on the new launcher), then in the admin panel set
**Site flags → games → `FFlagLauncherAnticheatRequired`** to `True`. It's read every 30 seconds. To back out, set it
to `False`; nothing else changes.

Right after turning it on, join a game yourself, and also try starting the client without the launcher: that join
should be refused with "Start Rophix from rophix.lol to play".

## Changing the key

If the key leaks (or once in a while):

```powershell
py -I deploy\rophix.py set-anticheat --rotate
py deploy\stack.py restart games
```

Then build and publish the launcher again (steps 3 and 4). The old key keeps working, so launchers already out there
don't break. Once players have updated:

```powershell
py -I deploy\rophix.py set-anticheat --drop-previous
py deploy\stack.py restart games
```

## Settings

Optional, in the games service's `appsettings.json` under `Anticheat` (these aren't secret). The launcher gets them at
every launch, no rebuild needed.

| Setting | Default | What it does |
|---|---|---|
| `UnsignedModuleAction` | `kill` | Unsigned DLL loaded into the client from outside Windows/the install folder: `kill`, `report` or `off` |
| `PrivateExecAction` | `report` | Big blocks of executable memory no DLL owns (manually mapped code) |
| `PrivateExecMinKb` | `256` | Size before that counts |
| `DebuggerAction` | `kill` | Debugger attached to the client |
| `BlockedProcesses` | Cheat Engine, ArtMoney, x32dbg, OllyDbg, injectors | Lowercase exe names; any of them running closes the client |
| `BlockedModules` | Cheat Engine speedhack/VEH DLLs | Lowercase DLL names that close the client |
| `AllowedModules` | RivaTuner, Steam, Discord, OBS overlays | Unsigned DLLs that are fine |
| `HeartbeatSeconds` / `ScanSeconds` | `15` / `3` | How often |

Setting a list replaces the built-in one, so include the defaults you want to keep. If players report the game closing
because of an overlay or mouse/RGB tool, add its DLL name to `AllowedModules`, or set `UnsignedModuleAction` to
`report` while you find out what people have loaded.

## Troubleshooting

| You see | Means |
|---|---|
| `heartbeat answered 409` over and over in the launcher log | Launcher and games have different keys. Rebuild the launcher with `--print`'s key, or restart games after `set-anticheat` |
| "Rophix needs to update" when pressing Play | Flag is on and this launcher isn't the published one (started with `-noselfupdate`, or an unpublished test build) |
| "Start Rophix from rophix.lol to play" | Flag is on and games hasn't heard from a launcher for this user in 45 seconds. Games log: `join refused for user …` |
| Players kicked with "launcher stopped watching your game" | Launcher closed or lost its connection mid-game for over a minute |
| `anticheat: no session` in the launcher log | games.rophix.lol couldn't be reached; scans still run, nothing gets reported |
