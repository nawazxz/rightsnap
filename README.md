# RightSnap

A tiny screenshot tool for Windows and Mac. **Hold Ctrl, drag over anything, let go.** It's on your clipboard, so just paste.

No window, no editor, no files to clean up. The app you were typing in keeps focus. Nothing is sent online.

**[Download the latest version](https://github.com/nawazxz/rightsnap/releases/latest)**

## Windows 10 and 11

1. Download `RightSnap-Windows.zip`, choose Extract All, and keep the folder somewhere permanent.
2. Open `RightSnap.exe`. The app is not signed, so Windows may warn you: click **More info**, then **Run anyway**.

## Mac (macOS 13 or later, Apple silicon and Intel)

1. Download `RightSnap-Mac.zip`, open it, and move `RightSnap` to Applications.
2. Open it. The app is not notarized by Apple, so macOS will block it the first time. Go to **System Settings > Privacy & Security**, scroll down, and click **Open Anyway**.
3. Allow **Accessibility** (to notice Control-drag) and **Screen Recording** (to take the picture) when asked, then quit and reopen RightSnap.

After an update, macOS may ask for both permissions again.

## Using it

| | Windows | Mac |
|---|---|---|
| Take a screenshot | Hold Ctrl and drag | Hold Control and drag |
| Another way | Ctrl+Alt+S, then drag | Control-Option-S, then drag |
| Cancel | Esc or right-click | Esc or right-click |
| Pause, start at login, quit | Icon near the clock | Icon in the menu bar |

Ctrl+click still works as normal. Ctrl+drag no longer reaches other apps. In File Explorer, to copy a file by dragging, start the drag first and then press Ctrl.

On Windows, it may not respond while an app running as administrator is in front.

## Build it yourself

- Windows: run `windows\build.cmd`. It uses the compiler that comes with Windows, so there is nothing to install.
- Mac: run `bash mac/build.sh`. It needs the Xcode command line tools.
