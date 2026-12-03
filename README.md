# FaceGuard Pro

Locks your Windows PC when you walk away or someone else sits down, using your webcam and on-device face recognition.

<p align="center"><img src="docs/screenshot.png" alt="FaceGuard Pro" width="760"></p>

## Features

- **Presence lock** — locks when your face has not been seen for a set time.
- **Stranger detection** — locks when an unknown face appears in front of the PC.
- **Automatic unlock** — recognises you when you return; a password is always available as a fallback.
- **Low camera use** — snapshot mode checks every few seconds and pauses while you type or use the mouse.
- **Hard to bypass** — covers all monitors, blocks system shortcuts, and locks Windows if the app is closed.
- **Admin password** for settings, plus a configurable Windows lock after a timeout.

## Download

Get the latest version from **[Releases](https://github.com/mostakim99m/FaceGuard/releases/latest)**:

| File | Description |
|---|---|
| `FaceGuard-Setup-x.y.z.exe` | Installer — per-user, no admin rights needed |
| `FaceGuard-Portable-x.y.z.zip` | Portable — unzip anywhere and run `FaceGuard.exe` |

Requires Windows 10 or 11 (uses the built-in .NET Framework 4.8). Settings are stored in `%APPDATA%\FaceGuard`.

If an *OpenCvSharpExtern* error appears, install the [Microsoft Visual C++ Redistributable (x64)](https://aka.ms/vs/17/release/vc_redist.x64.exe).

> Windows SmartScreen may warn on first run because the app is not code-signed: choose **More info › Run anyway**.

## Getting started

1. Install and start FaceGuard; set an unlock password and an admin password.
2. The face models (~37 MB) download once from the OpenCV model zoo.
3. Click **Register Face**, then **Start Monitoring**.

## Building

Run **Actions › Build Windows › Run workflow** to build the installer and portable zip and publish a release (version from `FaceGuard/FaceGuard.csproj`). To build locally, install the .NET SDK and run `build.bat`.

You can also upload a `.zip` of the updated source to the repo root (**Add file › Upload files**): it is unpacked into the repo, built and released automatically. Bump the version first.

---

Developed by **Mostakim Alam**
