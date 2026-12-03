# FaceGuard Pro

A Windows app that locks your PC when you walk away or someone else sits down. It uses your webcam to recognise your face, and unlocks again when you come back.

**Download:** https://github.com/mostakim99m/FaceGuard/releases

## Features

- **Locks when you leave:** if your face isn't seen for a set time (20 seconds by default), the screen locks.
- **Stranger detection:** an unknown face in front of the PC locks it. Optionally it can lock even while you are there too.
- **Unlocks for you:** when you come back it recognises your face and unlocks by itself. A password always works as a fallback.
- **Easy on the camera:** in *Snapshot* mode the camera opens every few seconds for a couple of frames and closes again, and it is skipped entirely while you are typing or using the mouse. *Continuous* mode catches a stranger in about a second.
- **Works in the dark:** when the camera can't see anything, keyboard and mouse use count as you being here.
- **Windows lock as a second step:** if the lock screen stays up for a while (2 minutes by default, 0 = off), Windows itself is locked too.
- **Two lock screen styles:** *Smart* (big 12-hour clock, status and countdown) and *Classic*.
- **Hard to get around:** Win, Alt+Tab, Alt+F4 and Ctrl+Esc are blocked while locked, every monitor is covered, and a watchdog locks Windows if FaceGuard is killed while locked.
- **Admin password** protects the settings and re-registering the face.
- Tray icon, start with Windows, start minimised.

## How to use

1. Download **FaceGuard-Setup-x.y.z.exe** from Releases and run it (no admin rights needed).
   It runs on the .NET Framework 4.8 that is built into Windows 10/11, so there is nothing else to install.
   Windows SmartScreen may warn because the app is not code-signed: **More info › Run anyway**.
2. On first start, set an **unlock password** and an **admin password**. FaceGuard then downloads its two face models (about 37 MB, once) from the OpenCV model zoo.
3. Click **📸 Register Face**, look at the camera and turn your head a little while it takes the shots. Then press **Start Monitoring**.
4. Fine-tune in **Settings**. The Dashboard shows the *distance* of each face: lower means more similar. Your own face usually scores 0.10–0.40 and other people 0.65 or more. If you are not recognised well, register your face again in your usual light.

**Portable:** unzip **FaceGuard-Portable-x.y.z.zip** anywhere, e.g. `E:\`, and run `E:\FaceGuard\FaceGuard.exe`. Settings stay in `%APPDATA%\FaceGuard`, so the installed and portable versions share them.

If FaceGuard reports an *OpenCvSharpExtern* error on start, install the Microsoft Visual C++ Redistributable (x64): `winget install Microsoft.VCRedist.2015+.x64`

## Building

- **On GitHub:** Actions › **Build Windows** › **Run workflow**. The Setup .exe and portable zip appear under the run's Artifacts and, with *Publish a Release* ticked, as a Release. Pushing a tag like `v4.0.1` does the same.
  The version comes from `<Version>` in `FaceGuard/FaceGuard.csproj`.
- **On your PC:** install the .NET SDK (`winget install Microsoft.DotNet.SDK.8`) and double-click `build.bat`. It runs the core tests and builds `dist\FaceGuard\FaceGuard.exe`.

Built with C# / .NET Framework 4.8 (WinForms), OpenCvSharp, YuNet face detection and SFace face recognition.

## Privacy

- Camera frames are analysed **in memory only**. Nothing is recorded, saved or sent anywhere.
- Your face profile is a short list of numbers (not photos) stored in `%APPDATA%\FaceGuard\data` on your PC.
- Passwords are stored as salted PBKDF2 hashes, never as plain text.
- The internet is used only once, to download the two face models.

## বাংলায় সংক্ষেপে

আপনি পিসির সামনে থেকে উঠে গেলে বা অন্য কেউ বসলে ওয়েবক্যামে মুখ চিনে স্ক্রিন লক করে, ফিরে এলে নিজেই খুলে দেয়। Releases থেকে Setup .exe নামিয়ে ইনস্টল করুন, অথবা পোর্টেবল zip যেকোনো ড্রাইভে extract করে চালান। প্রথমবার পাসওয়ার্ড দিয়ে **Register Face** করুন। ক্যামেরার ছবি কোথাও সেভ বা পাঠানো হয় না।

---

Made by **Mostakim Alam**
