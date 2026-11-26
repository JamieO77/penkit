---
layout: default
title: PenKit
---

# PenKit

**A portable Windows admin console that runs from a USB pen.** One self-contained app — install apps, tune and clean Windows 11, run Linux VMs and security distros, audit security, check antivirus, recover accounts, back up folders, run a local LLM, and troubleshoot — with nothing to install on the host.

[**⬇ Download the latest PenKit.exe**](https://github.com/JamieO77/penkit/releases/latest)

![Overview](img/overview.png)

## Pages

### Install & set up
- **Overview** — live system readout and a tile per module.
- **App Installer** — grouped catalogue; install singly, by group or all. Own apps install silently, the rest via `winget`.
- **Browsers & Portals** — one-click portal/SSH links, a bookmarks organiser that merges every browser, extension & session restore.

![App Installer](img/install.png)

### Tune & clean
- **Sys Optimizer** — 35 speed/privacy/debloat/advanced tweaks with current-state and revert; makes a restore point first.
- **Sys Cleaner** — measures reclaimable space before deleting: caches, Docker, WSL, logs, Windows.old, deep clean.
- **Registry** — back up/restore, clear clutter, and a key/value editor.
- **Console** — CMD/PowerShell with one-click helpers.

![Console](img/console.png)

### Run
- **VM Loader** — portable QEMU Linux VMs from the pen (SSH or XFCE desktop), provisioned by cloud-init.
- **Security Distro** — boot a live security/rescue ISO (Kali, SystemRescue…) with a command cheatsheet.
- **Portable LLM** — run a local model on demand via Ollama.

![Security Distro](img/secdistro.png)

### Protect & recover
- **Security Checker** — audits against Cyber Essentials, ISO 27001, CIS Windows 11 and PCI DSS; one-click fixes; HTML report.
- **AV Checker** — Defender status, products, threat history, quick/full/offline scans.
- **Recovery** — local-account reset/enable/admin, BitLocker-key/driver/product-key export, restore points, boot-to-recovery.
- **Backup & Clone** — mirror or archive folders with optional AES-256 password.

![Security Checker](img/security.png)

### Diagnose
- **Troubleshooter** — health, repair tools, error-log summary and outdated-app updates, on tabs.

![Troubleshooter](img/trouble.png)

## Run it

1. Download `PenKit.exe` from [Releases](https://github.com/JamieO77/penkit/releases/latest).
2. Copy it and the `config/` folder to a USB pen labelled `PENKIT`.
3. Double-click it — it elevates and needs nothing installed on the host (Windows 10/11 x64).

Source, build instructions and configuration are in the [repository](https://github.com/JamieO77/penkit).
