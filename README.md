# TerrainX: Real-Time Phone-Based Terrain Sensing and Reconstruction

**Point a phone at unknown terrain and watch it being reconstructed live in 3D.**

## Team
- Apoorv Singhal, CSED
- Yash Aggarwal, CSED
- Divit Malhotra, CSED

---

## Origin

Inspired by ISRO's **Bharatiya Antariksh Hackathon (BAH) 2026**, particularly challenges involving terrain analysis and planetary exploration.

## Problem Statement

Terrain exploration projects tend to be either simulations on preloaded terrain, or hardware prototypes with limited sensing and no real-time visualization. TerrainX aims to be an accessible, low-cost system that scans real unknown terrain, reconstructs it live, and lets someone view it remotely.

## Objective

- Capture depth, color and position with an Android phone
- Stream the data through a relay server
- Reconstruct the environment live in Unity
- Record scans without a network and replay them later

---

## System Architecture

```mermaid
flowchart LR
    A[Android capture app<br/>ARCore depth + pose] -->|UDP 5000| R[Go relay]
    R -->|UDP 5001| V[Unity viewer<br/>live 3D point map]
```

| Part | Folder | What it does |
|---|---|---|
| Capture app | [`CaptureApp`](CaptureApp) | Unity AR Foundation app that turns ARCore depth frames into colored points and sends them |
| Relay | [`relay`](relay) | Go server that validates packets and forwards them to viewers |
| Viewer | [`CameraRenderer`](CameraRenderer) | Unity desktop app that merges points into a voxel map and draws it on the GPU |
| Protocol | [`protocol`](protocol) | Packet format and the C# package shared by both Unity projects |

## Current Status (December 2026)

| Feature | Status |
|---|---|
| Live colored point cloud, phone to Unity over Wi-Fi | Working prototype |
| Packet format with Go and C# tests | Done |
| Synthetic room sender for testing without a phone | Done |
| Cave mode: record scan and video offline, send or replay later | Working prototype |
| Session storage (PostgreSQL) and playback controls | Planned |
| Gaussian splat rendering | Planned |
| Latency, packet loss and accuracy measurements | Not yet measured |

### First live scan (Samsung Galaxy S24)

![First live scan](Diagrams/viewer_first_real_scan.png)

### Synthetic test room (not a real scan)

![Synthetic test room](Diagrams/viewer_synthetic_room.png)

---

## Requirements

- Unity 6000.6.4f1 with Android Build Support
- Go 1.27 or later
- An Android phone that [supports the ARCore Depth API](https://developers.google.com/ar/devices)
- Phone and computer on a network where they can reach each other

## Running It

See [DEMO.md](DEMO.md) for the full steps and troubleshooting. In short:

1. In the `relay` folder, run `go run ./cmd/relay`.
2. Open `CameraRenderer` in Unity, open `Assets/Scenes/SampleScene` and press **Play**.
3. Build `CaptureApp` (menu **TerrainX > Build Android APK**) and install it on the phone.
4. In the app, enter the computer's IP address and tap **LIVE**. Without a network, tap **RECORD** and send the scan later.

Without a phone, run `go run ./cmd/fakesender -addr 127.0.0.1:5000` in a second terminal to stream the synthetic room.

---

## Evaluation Criteria

| Metric | Target or measure |
|---|---|
| End-to-end latency | 300–500 ms or less (target) |
| Packet loss | Percentage of packets missing |
| Reconstruction accuracy | Map distances compared with tape measurements |
| Frame consistency | Viewer frame rate and its variation |
| Throughput and stability | Sustained data rate over a long run |

## Risks and Mitigations

| Risk | Mitigation |
|---|---|
| Noisy depth, or little depth on blank walls | Confidence filtering, textured surfaces, good light |
| Position tracking drift | Slow, steady movement and short scans |
| High data volume | Voxel merging, range and confidence limits |
| UDP packet loss | Packets decode independently; later frames fill gaps |

---

## Future Scope: Rover

The main intended use of TerrainX is **exploring unknown territories**. In future, the phone or dedicated sensors could be mounted on a rover that enters places which are unsafe or hard for people to reach, while an operator watches the 3D map build remotely. Possible extensions include remote or autonomous driving, LiDAR, sensor fusion, onboard computing and longer-range communication.

The rover is not part of the current project; it was dropped because of budget.

The diagrams in [`Diagrams`](Diagrams) other than the two viewer screenshots show the original rover-based design.

## More

[context.md](context.md) holds the build plan, packet details and presentation notes.
