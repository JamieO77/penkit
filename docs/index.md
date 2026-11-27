---
layout: default
title: PenKit
---

# PenKit

I kept rebuilding Windows machines and doing the same boring setup every time, so I built this to do it for me. One app, runs straight off a USB stick. It installs my apps, tidies up Windows, runs a Linux VM or a rescue distro, checks the machine over, backs stuff up, whatever I need. Nothing gets installed on the PC you plug it into.

[**Download the latest PenKit.exe**](https://github.com/JamieO77/penkit/releases/latest)

![Overview](img/overview.png)

## What's on it

**Install and set up**
- **Overview** — quick health read and a shortcut into every tool.
- **App Installer** — my apps grouped up; tick one, a group, or the lot. Mine install off the stick, the rest via winget.
- **Browsers & Portals** — links to my servers and admin pages, a bookmarks organiser across every browser, and extension/SSH-session copying.

![App Installer](img/install.png)

**Tune and clean**
- **Sys Optimizer** — a pile of speed/privacy/debloat tweaks, each undoable, with a restore point first.
- **Sys Cleaner** — tells me how much each thing frees before it deletes anything (temp, caches, Docker, WSL, Windows.old).
- **Registry** — back up, restore, clear clutter, basic editor.
- **Console** — CMD/PowerShell with a load of one-click shortcuts.

![Console](img/console.png)

**Run**
- **VM Loader** — Linux VM off the stick with QEMU, SSH or full desktop.
- **Security Distro** — boots a live security/rescue ISO with a command cheatsheet.
- **Portable LLM** — a local model on demand through Ollama, only when I ask.

![Security Distro](img/secdistro.png)

**Protect and recover**
- **Security Checker** — checks against Cyber Essentials, ISO 27001, CIS and PCI DSS, fixes what it can, gives a report.
- **AV Checker** — Defender status, installed security software, threats, scans.
- **Recovery** — reset or make local accounts, back up BitLocker keys and drivers, restore points, boot to recovery.
- **Backup & Clone** — mirror or zip folders, password on the zip if I want one.

![Security Checker](img/security.png)

**Diagnose**
- **Troubleshooter** — errors, crashes, bad hardware, outdated apps, and the tools to fix them.

![Troubleshooter](img/trouble.png)

## Running it

Grab `PenKit.exe` from [Releases](https://github.com/JamieO77/penkit/releases/latest), drop it and the `config` folder on a USB stick, call the stick PENKIT, double-click it. It asks for admin and that's it (Windows 10/11, 64-bit).

Source and build notes are in the [repo](https://github.com/JamieO77/penkit).
