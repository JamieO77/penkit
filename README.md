# PenKit

**A portable Windows admin console that runs from a USB pen.** One self-contained app to install your apps, tune and clean Windows 11, run Linux VMs and security distros, check security and antivirus, recover accounts, back up folders, run a local LLM, and troubleshoot a PC — with nothing to install on the host.

![Overview](docs/img/overview.png)

## Highlights

| Page | What it does |
|------|--------------|
| **Overview** | Live system readout (disk, firewall, Defender, BitLocker, errors, VM acceleration) and a tile per module. |
| **App Installer** | Grouped app catalogue; install singly, by group, or all. Your own apps install silently; the rest via `winget`. |
| **Browsers & Portals** | One-click links to your admin portals and SSH hosts; a bookmarks organiser that merges every Chromium browser; extension and SSH-session restore. |
| **Sys Optimizer** | 20+ speed/privacy/debloat tweaks, each with a current-state readout and a revert. Makes a restore point first. |
| **Sys Cleaner** | Measures reclaimable space per target before deleting: all caches, Docker, WSL disks, logs, Windows.old, deep clean. |
| **Registry** | Back up / restore the registry, clear clutter keys, and a simple key/value editor. |
| **Console** | CMD or PowerShell with one-click helpers (ports, Wi-Fi keys, top processes, winget install, downloads…). |
| **VM Loader** | Portable QEMU Linux VMs from the pen — headless SSH or full XFCE desktop, provisioned by cloud-init. |
| **Security Distro** | Boot a live security/rescue ISO (Kali, SystemRescue…) in QEMU, with a command cheatsheet. |
| **Portable LLM** | Run a local model on demand via Ollama — no internet once downloaded. |
| **Security Checker** | Audits Windows against Cyber Essentials, ISO 27001, CIS Windows 11 and PCI DSS profiles; one-click fixes; HTML report. |
| **AV Checker** | Microsoft Defender status, registered products, threat history, quick/full/offline scans. |
| **Recovery** | Local-account reset/enable/admin, BitLocker-key + driver + product-key export, restore points, boot-to-WinRE. |
| **Backup & Clone** | Mirror or archive selected folders, with optional AES-256 password (via 7-Zip). |
| **Troubleshooter** | Health, repair tools (SFC/DISM/network reset…), error-log summary, and outdated-app updates — on tabs. |

<p align="center">
  <img src="docs/img/install.png" width="32%"/>
  <img src="docs/img/security.png" width="32%"/>
  <img src="docs/img/trouble.png" width="32%"/>
</p>

## Download & run

1. Grab `PenKit.exe` from the [latest release](../../releases/latest).
2. Copy it (and the `config/` folder) to the root of a USB pen; label the pen `PENKIT`.
3. Double-click `PenKit.exe`. It asks for administrator rights and needs nothing installed on the host (Windows 10/11 x64, self-contained).

> **Autorun:** Windows 11 blocks programs from auto-starting off a USB drive. `tools/install-usb-helper.ps1` registers a per-user task that opens PenKit when the labelled pen is inserted — run it once on PCs you own.

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
cd src/PenKit
dotnet publish -c Release -o out
# out/PenKit.exe is a single self-contained executable
```

## Configure

Everything is data-driven under `config/` — edit the text files, no rebuild needed:

- `catalog.json` — the App Installer catalogue (`winget` ids or local installers).
- `tweaks.txt`, `cleanup.txt` — Sys Optimizer / Sys Cleaner entries (id + description + check/apply/revert scripts).
- `security.txt` — Security Checker controls, tagged by standard.
- `vm.json` — VM Loader machines.
- `portals.json` — your portals (copy `portals.sample.json`; the real file is git-ignored so your hosts stay private).

## Privacy

PenKit keeps what it captures (bookmarks, SSH sessions, BitLocker keys, inventory) **on the pen only** — nothing leaves the machine. Those folders are git-ignored and never part of this repo.

## Licence

See [LICENSE](LICENSE).
