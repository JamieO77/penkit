# PenKit

I kept rebuilding Windows machines and doing the same boring setup every single time, so I built this to do it for me. It's one app that runs straight off a USB stick. Plug it in, open it, and it'll install my apps, tidy up Windows, run a Linux VM or a rescue distro, check the machine over, back stuff up, whatever I need at the time. Nothing gets installed on the PC you plug it into.

It's a self-contained .NET app, so it runs on pretty much any Windows 10/11 (64-bit) box with nothing else set up first.

![Overview](docs/img/overview.png)

## What's on it

Everything's split into pages down the left:

- **Overview** — quick health read on the machine, and a shortcut into every tool.
- **App Installer** — all my apps grouped up. Tick what I want, or a whole group, or just hit install-all. My own apps install silently off the stick, everything else comes through winget.
- **Browsers & Portals** — one-click links to my servers and admin pages, a bookmarks organiser that pulls every browser together, and a way to copy my extensions and SSH sessions onto a new machine.
- **Sys Optimizer** — a big pile of Windows tweaks for speed, privacy and getting rid of the junk. Each one tells me if it's already on and can be undone. Makes a restore point before it touches anything.
- **Sys Cleaner** — shows me how much each thing will free up before it deletes a single file. Temp files, browser and dev caches, Docker, WSL disks, Windows.old, all of it.
- **Registry** — back up and restore the registry, clear out the usual clutter, and a basic key editor.
- **Console** — CMD or PowerShell with a load of one-click shortcuts for the stuff I always end up typing out.
- **VM Loader** — spins up a Linux VM straight off the stick with QEMU, either headless over SSH or a full desktop window.
- **Security Distro** — boots a live security or rescue ISO (Kali, SystemRescue, that sort of thing) with a cheatsheet of handy commands.
- **Portable LLM** — runs a local model on demand through Ollama. It only fires up when I actually ask it to, never in the background.
- **Security Checker** — checks the machine against Cyber Essentials, ISO 27001, CIS and PCI DSS, fixes what it safely can, and gives me a report.
- **AV Checker** — Defender status, what security software is installed, threat history, and runs the scans.
- **Recovery** — reset or make local accounts when I'm locked out, back up my BitLocker keys and drivers, restore points, boot into the recovery environment.
- **Backup & Clone** — pick some folders and either mirror them or zip them up, with a password on the zip if I want one.
- **Troubleshooter** — errors, crashes, dodgy hardware and services, outdated apps, and the repair tools to fix them.

<p align="center">
  <img src="docs/img/install.png" width="32%"/>
  <img src="docs/img/security.png" width="32%"/>
  <img src="docs/img/trouble.png" width="32%"/>
</p>

## Getting it

Grab PenKit.exe from the [latest release](../../releases/latest), drop it and the `config` folder onto a USB stick, and name the stick PENKIT. Double-click it, let it have admin, done. Nothing to install (Windows 10/11, 64-bit).

Worth knowing: Windows 11 flat out won't auto-run a program off a USB stick, there's no way around that. There's a little helper in `tools/` that opens PenKit when I plug the stick into my own machines, but I have to run it once on each PC.

## Building it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download), then:

```powershell
cd src/PenKit
dotnet publish -c Release -o out
```

That spits out a single `PenKit.exe`.

## Changing stuff

The `config` folder is all plain text, so no rebuild needed to tweak it:

- `catalog.json` — what shows up in the App Installer (winget ids or local installers)
- `tweaks.txt` / `cleanup.txt` — the optimizer and cleaner entries
- `security.txt` — the security checks
- `vm.json` — the VMs
- `portals.json` — my servers and links. Copy `portals.sample.json` to make your own; the real one's gitignored so my hosts stay off GitHub.

## On privacy

Anything PenKit pulls off a machine — bookmarks, SSH sessions, BitLocker keys, whatever — stays on the stick. It doesn't phone home and none of it is in this repo.

## Licence

MIT. Do what you want with it. [LICENSE](LICENSE).
