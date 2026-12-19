# Harpocrates

**A local-first, human-centered desktop privacy and security suite for Windows.**

Harpocrates is built on a simple conviction: privacy should never require memorizing cryptic command-line flags, trusting opaque cloud servers, or suffering through "security fatigue." It wraps proven cryptographic and OS-level primitives into a clean, approachable Windows desktop utility that keeps your data strictly on your machine.

---

## Core Modules

### 1. Vault (File & Folder Encryptor)
* Encrypts files and folders locally using **AES-256-CBC** paired with **HMAC-SHA256** (Encrypt-then-MAC) for authenticated confidentiality and tamper detection.
* Derives keys using **PBKDF2** and integrates with Windows **DPAPI** for local key protection.
* Designed for everyday, frictionless use without third-party cloud storage or telemetry.

### 2. File Watcher (Real-Time File Access Auditor)
* Monitors sensitive or decoy files in real time using event-driven OS-level watching.
* Immediately alerts you when monitored files are accessed, modified, or tampered with, detecting unauthorized access early.

### 3. Metadata Sanitizer (Image EXIF Scrubber)
* Strips identifying metadata (such as EXIF tags, device details, timestamps, and GPS coordinates) from images before you share them.
* Processes everything offline so your original files never leave your device.

---

## Philosophy

* **Local-first & zero telemetry:** No accounts, no tracking, no background phone-home requests.
* **Usable security:** Security tools only protect people if they are actually comfortable to use. Harpocrates prioritizes clear workflows and sensible defaults over complex CLI setup.
* **Free and open source forever:** Anyone should be able to inspect the code that protects their privacy, learn from it, and improve it without fear of it being locked behind a proprietary wall.

---

## Technical Overview

* **Platform:** Windows 11
* **Framework:** .NET (10) / WPF (C#, XAML)
* **Elevation:** Uses `app.manifest` for UAC elevation where kernel/system-level monitoring requires it.
* **Architecture:** Modular desktop codebase (~5,000 lines) separating UI, cryptographic engine, file watching, and sanitization logic.

---

## Getting Started

1. Clone or download this repository.
2. Open `Harpocrates.slnx` in **Visual Studio**.
3. Restore dependencies (if prompted) and build the solution in **Release** or **Debug** mode.
4. Run the application (accept the UAC prompt when prompted for elevated monitoring features).

---

## License

Harpocrates is licensed under the **GNU Affero General Public License v3.0 (AGPL-3.0)**.  
See the [`LICENSE`](LICENSE) file for full details.

You are free to use, study, modify, and share this software. If you distribute or host a modified version, it **must** remain open source under the same AGPL-3.0 license.
