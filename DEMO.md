# Running the TerrainX demo

```
Phone (TerrainX Capture) --Wi-Fi, UDP 5000--> Relay (laptop) --UDP 5001--> Unity viewer
```

## Network (do this first)

The phone and laptop must be able to reach each other. This worked on the `EACCESS 23` Wi-Fi on 2 December. On another network, if the relay receives nothing, use the **phone's hotspot** and try turning off VPNs such as Cloudflare WARP.

Switching away from the phone app stops the stream; tap **LIVE** again.

## 1. Relay

In PowerShell:

```powershell
cd D:\Projects\TerrainX\relay
```

```powershell
go build -o bin/ ./cmd/...
```

```powershell
.\bin\relay.exe
```

If Windows Firewall asks, allow access for the network type you are on (a hotspot usually counts as **Public**). The relay prints the laptop's IP addresses; use the one marked **Wi-Fi**.

## 2. Viewer

Open `CameraRenderer` in Unity, open `Assets/Scenes/SampleScene`, press **Play**, then click in the Game view.

| Control | Action |
|---|---|
| Right mouse | Look around |
| W A S D, Q E | Move, down, up |
| Shift | Move faster |
| C | Clear the map |
| - and = | Point size |
| F | Reset the view |
| G | Switch between soft splats and hard points |
| V | Filters on or off, for comparison |
| [ and ] | Lower or raise the confidence filter |
| , and . | Shorter or longer range |
| 1, 2, 3 | How many depth frames must see a point before it shows |

Soft splats are drawn live from the depth points. They are **not** trained Gaussian splatting.

The viewer starts with confidence 100, 2 sightings and a 3 m range. Changing a filter rebuilds the map from the packets already received (the latest 200,000), with a short pause on long scans. If a map looks too thin, lower the confidence or press 1.

### Viewer without the Unity editor

Build it once from the Unity menu **TerrainX > Build Windows Viewer** in the `CameraRenderer` project. Then, with the relay running:

```powershell
D:\Projects\TerrainX\CameraRenderer\Build\TerrainXViewer\TerrainXViewer.exe
```

The controls are the same. Close the window to quit. Only one viewer can use port 5001, so stop Play mode in Unity first.

To give it to someone else, zip the `TerrainXViewer` folder without the `...BackUpThisFolder_ButDontShipItWithYourGame` folder. If the viewer runs on a different computer from the relay, start the relay with `-viewers VIEWER-IP:5001`.

## 3. Phone

1. Open **TerrainX Capture** and allow the camera.
2. Wait for `AR session: SessionTracking`.
3. Tap **Laptop IP**, type the address the relay printed, and close the keyboard.
4. Tap **LIVE**.
5. Move slowly, pointing at textured things from 0.5 to 4 m away.

## Cave mode (no network)

1. In the phone app tap **RECORD**. The scan and a camera video are saved on the phone.
2. Move slowly with good light, then tap **STOP REC**. Switching away from the app also ends the recording.
3. Back on a network, with the relay and viewer running, enter the laptop IP and tap **SEND SAVED SCAN**. This sends the most recent recording at its original pace.

To copy all recordings and videos to the laptop over USB or wireless debugging:

```powershell
cd D:\Projects\TerrainX; .\pull-scans.ps1
```

To replay a copied scan (use its folder name):

```powershell
cd D:\Projects\TerrainX\relay; go run ./cmd/replay -file ..\recordings\FOLDER\scan.txrec
```

ARCore needs light to track and to estimate depth, so a real cave would need a strong lamp. Cave mode has not been tested in a cave or in the dark.

## Backup without the phone

With the relay and viewer running, in a second terminal:

```powershell
cd D:\Projects\TerrainX\relay
```

```powershell
.\bin\fakesender.exe -addr 127.0.0.1:5000 -duration 60s
```

This streams a **synthetic** room. Say so if you show it.

## If nothing appears

| Symptom | Check |
|---|---|
| Relay prints nothing after LIVE | Same network? Correct IP? Firewall allowed? VPN off? |
| Relay shows packets, viewer says waiting | Is Unity in Play mode? Is another program using port 5001? |
| Phone says sending but 0 points | Move the phone; avoid blank walls and darkness |
| Map looks doubled or smeared | Tracking drifted: press C and scan again, more slowly |

## Installing the app again

The APK is `CaptureApp\Build\TerrainXCapture.apk`. Rebuild it from the Unity menu **TerrainX > Build Android APK** in the `CaptureApp` project.
