# TerrainX: Project Context

Written 2 December 2026. Use this to build the presentation and to follow the build plan.

## 0. Read this first

- **Status (2 December, 11 pm): first live scan works.** A Galaxy S24 sent coloured points over Wi-Fi through the Go relay to the Unity viewer. In a short test the map reached about 21,000 points, with updates of roughly 4 to 9 frames per second reaching the relay and no rejected packets. Latency, loss and accuracy are not measured. Offline recording and replay work (section 4.5); PostgreSQL storage, playback controls and Gaussian splatting are not built. Demo: 3 December. Run steps are in [DEMO.md](DEMO.md). First scan: [viewer_first_real_scan.png](Diagrams/viewer_first_real_scan.png).
- **Present unbuilt features as planned.** There are no latency or reconstruction accuracy results.
- **Fake stream test (2 December, one laptop, no Wi-Fi):** 200 of 200 synthetic frames arrived complete at 10 per second, about 12.1 Mbit/s.
- **First measured result (2 December, Galaxy S24):** ARCore depth is supported, with 160×90 depth images at about 30 per second. The share of pixels with depth was mostly between about 25% and 90% in a short handheld test.
- **The schedule has slipped.** The [Gantt chart](Diagrams/gantt_chart.png) shows the final demo in the week of 6 December 2026. It needs updating.
- **The rover has been dropped because of budget.** The final project uses only an Android phone camera. The rover appears only under future scope (section 9).
- **The README matches the phone-only design (updated 3 December).** The original diagrams still show the rover design (see section 3).

## 1. The project in brief

**TerrainX** is a real-time terrain sensing and 3D reconstruction system. A person carries a phone through an unknown space, and a live 3D map of that space builds up on a computer.

**Suggested title:** TerrainX: Real-Time Phone-Based Terrain Sensing and Reconstruction

**One-line pitch:** Point a phone at unknown terrain and watch it being reconstructed live in 3D.

**Origin:** Inspired by ISRO's Bharatiya Antariksh Hackathon (BAH) 2026, in particular its terrain analysis and planetary exploration challenges.

**Problem:** Terrain exploration projects tend to be either simulations on preloaded terrain, or hardware prototypes with limited sensing and no real-time visualisation. We want an accessible, low-cost system that scans real unknown terrain, captures spatial data, reconstructs it live, and supports remote viewing and replay.

(The problem statement is adapted from the README. We have not done a literature or market survey to back it up.)

## 2. Team

- Apoorv Singhal, CSED
- Yash Aggarwal, CSED
- Divit Malhotra, CSED

## 3. What changed

| Area | README design | Final project |
|---|---|---|
| Platform | Physical rover | Handheld Android phone |
| Sensor | LiDAR or depth camera | Phone camera with ARCore depth |
| Compute | Raspberry Pi or Jetson | The phone itself |
| Backend | Django | Go relay (proposed) |
| Viewer | Unity point clouds | Unity point clouds, then Gaussian splatting |

**Why a phone:** it combines camera, motion tracking, compute and Wi-Fi in one affordable device.

**Why Go:** it handles many concurrent network streams well and ships as a single program.

## 4. Architecture

```mermaid
flowchart LR
    A[Android capture app<br/>camera + depth + pose] -->|UDP points| R[Relay server]
    A <-->|control| R
    R -->|UDP points| V[Unity viewer<br/>live 3D map]
    V <-->|control| R
    R --> F[(Session recordings)]
    R --> D[(PostgreSQL<br/>session details)]
    F -->|replay| R
```

### 4.1 Capture app (Android)
- Built with **Unity AR Foundation + ARCore** in C#. This reuses the team's Unity skills; a native Kotlin app is the alternative.
- For each depth frame: read depth, confidence, colour and the phone's position and orientation; drop low-confidence pixels; turn the rest into coloured 3D points; send them.
- Needs a phone that [supports the ARCore Depth API](https://developers.google.com/ar/devices). A hardware depth sensor is not required.
- [Raw Depth](https://developers.google.com/ar/develop/unity-arf/depth/raw-depth) provides a confidence value per pixel. Blank, textureless surfaces usually get zero confidence.

### 4.2 Relay server
- Receives points from the phone and forwards them to every connected viewer.
- Manages sessions, records the stream to files and replays it.
- Does no 3D processing.

### 4.3 Unity viewer (desktop)
- Receives points, places them in the world using the phone's pose, and merges them into a map.
- A voxel grid (one stored point per small cube) stops the map growing without limit.
- Draws on the GPU.

### 4.4 Packet format (version 1)
Each UDP packet is at most 1200 bytes and can be decoded on its own, so a lost packet only leaves a small temporary gap.

| Part | Contents | Size |
|---|---|---|
| Header | magic, version, type, session id, frame number, chunk number and count, timestamp, camera position and rotation, point count, reserved | 56 bytes |
| Each point | x, y, z in millimetres relative to the camera (16-bit), RGB, confidence | 10 bytes |

**Data rate:** the test phone gives 160×90 depth frames. At 10 frames per second with every pixel kept, that is 114 points per packet and 127 packets per frame. The fake stream measured about 12.1 Mbit/s between programs on one laptop; Wi-Fi is not yet tested. Ten minutes of recording would be roughly 900 MB (estimate), so raw points go in files and PostgreSQL holds only session details.

### 4.5 Cave mode (added 3 December)
Without a network, the app saves the point packets and a camera video (ARCore session recording, 640×480 H.264) on the phone. Later it sends the saved scan, or the laptop replays a copied file. Tested indoors: recording, video, replay from the laptop and sending from the phone all worked. In one 13-second test the scan and video together took about 19 MB. Not tested in a cave or in the dark; ARCore needs light.

## 5. Gaussian splatting

**In plain words:** instead of hard dots, the scene is drawn as many soft, semi-transparent 3D blobs. With enough optimisation it can look close to a photograph.

| Level | What it is | When | Risk |
|---|---|---|---|
| 1. Points | Each point drawn as a small dot | First | Low |
| 2. Live splats | Each incoming point drawn as a soft Gaussian blob, with no training | Next | Medium |
| 3. Trained splats | A recorded session is optimised afterwards into a true Gaussian splat scene | Stretch goal | High |

**Say this accurately:** level 2 looks like splatting but is not trained 3D Gaussian splatting.

**Why we do not promise live trained splatting:** published research systems report heavy requirements. One [comparison](https://arxiv.org/pdf/2506.00970) reports MonoGS at about 1.9 frames per second with about 9 GB of GPU memory, and SplaTAM slower and larger. Figures vary by benchmark, but the development laptop has a 6 GB RTX 4050.

For level 3, the app must also save colour images with their poses. A candidate viewer is [UnityGaussianSplatting](https://github.com/aras-p/UnityGaussianSplatting). Whether training fits in 6 GB must be tested.

## 6. Build plan

| Phase | Steps | Done when |
|---|---|---|
| **0. Setup** | 1. `.gitignore` for Unity and Go (done). 2. Unity project setup, Unity MCP connection and Git-friendly settings (done). 3. Go 1.27.4 installed (done); PostgreSQL before phase 5. 4. Test phone is a Samsung Galaxy S24 (SM-S921B) with ARCore installed; ARCore depth confirmed on the device. `CaptureApp/` installs and runs with a depth check screen (done, 2 December). First commit pending. | Clean first commit; empty app runs on the phone |
| **1. Protocol** (done 2 December) | 1. Format in [protocol/README.md](protocol/README.md). 2. Go and C# encoder and decoder with tests. 3. Fake sender and packet checker. | Both sides pass tests against the same sample packet |
| **2. Viewer** | 1. Receive UDP on a background thread. 2. Decode and apply pose. 3. Fill a GPU buffer. 4. Write a point shader. 5. Add voxel merging, fly camera and on-screen statistics. | The synthetic room appears live from the fake sender |
| **3. Relay** | 1. UDP intake. 2. Viewer registration and fan-out. 3. Session start and stop. 4. Counters for loss, order and throughput. | Fake sender → relay → two viewers works |
| **4. Capture app** | 1. Create `CaptureApp/` with AR Foundation. 2. Read depth, confidence, colour and pose. 3. Create and filter points. 4. Send over Wi-Fi. 5. Add connect screen and status. | Moving the phone builds a recognisable room in the viewer |
| **5. Record and replay** | 1. Write streams to files. 2. Store session details in PostgreSQL. 3. Replay with play, pause and seek. | A saved session replays in the viewer |
| **6. Live splats** | 1. Draw points as oriented Gaussian blobs. 2. Handle transparency and ordering. 3. Add a points/splats switch and tune speed. | Smooth splat view of a live scan |
| **7. Measure** | 1. Synchronise clocks. 2. Measure latency, loss, throughput and frame rate. 3. Compare map distances with a tape measure. 4. Run a long stability test. | A results table with real numbers |
| **8. Stretch** | 1. Save colour images with poses. 2. Try trained splats offline. | A trained splat scene of one recorded scan |

**Smallest useful demo:** phases 0 to 4. Phase 2 can start against the fake sender before the relay or app exists.

**Planned folder layout**
```
TerrainX/
  CameraRenderer/   Unity viewer (exists, template only)
  CaptureApp/       Android capture app
  relay/            backend
  protocol/         packet format and test samples
  Diagrams/
  README.md
```

## 7. Targets (goals, not results)

| Metric | Target or measure |
|---|---|
| End-to-end latency | 300–500 ms or less (from README) |
| Packet loss | Percentage of packets missing |
| Reconstruction accuracy | Map distance compared with real distance |
| Frame consistency | Viewer frame rate and its variation |
| Throughput and stability | Sustained data rate; long-run test without failure |

## 8. Risks

| Risk | Mitigation |
|---|---|
| Phone depth is noisy or weak on blank walls | Confidence filtering, textured test areas, good light |
| Position tracking drifts, especially with fast or shaky movement | Move slowly, hold the phone steady, short sessions |
| Too much data | Downsample, send fewer frames, voxel merging |
| UDP packet loss | Self-contained packets; later frames fill gaps |
| Phone cannot reach the relay | Same local network or the laptop's hotspot; check the firewall |
| Splatting too slow or too hard | Points remain the working fallback |
| Limited time | Build the smallest useful demo first |
| Real planetary terrain differs from indoor tests | State that this is a prototype tested on Earth |

## 9. Future scope: rover

The main intended use of TerrainX is **exploring unknown territories**. In future, the phone (or dedicated sensors) could be mounted on a rover that enters places which are unsafe or hard for people to reach, while an operator watches the 3D map build remotely.

Possible extensions: remote or autonomous driving, LiDAR for better accuracy, sensor fusion, onboard computing, and longer-range communication.

The rover is **not part of this project**. It was dropped because of budget.

Open questions: which Android phone is the test device, and what are the actual presentation date and demo deadline?

## 10. Suggested slides

| # | Slide | Source here | Visual |
|---|---|---|---|
| 1 | Title and team | 1, 2 | |
| 2 | Origin and motivation | 1 | |
| 3 | Problem statement | 1 | |
| 4 | Objective and USP | 1 | |
| 5 | System architecture | 4 | Redraw the section 4 diagram |
| 6 | Capture app | 4.1 | Phone → depth → points |
| 7 | Relay and data protocol | 4.2, 4.4 | Packet layout |
| 8 | Viewer and reconstruction | 4.3 | |
| 9 | Gaussian splatting | 5 | Three levels |
| 10 | Use cases | 1, 4 | Redraw with the phone user in place of the rover |
| 11 | Build plan and timeline | 6 | New timeline once dates are agreed |
| 12 | Evaluation | 7 | |
| 13 | Risks | 8 | |
| 14 | Current status and next steps | 0, 6 | |
| 15 | Future scope | 9 | Rover exploring unknown territory |

**Screenshot:** [viewer_synthetic_room.png](Diagrams/viewer_synthetic_room.png) shows the viewer drawing the **synthetic** test room, not a real scan. Label it that way.

**Diagrams:** [DFD0](Diagrams/DFD0.png), [DFD1](Diagrams/DFD1.png), the [use case diagram](Diagrams/use_case.png) and the Gantt chart show the original rover design. Redraw them before using them.

## 11. Glossary

| Term | Meaning |
|---|---|
| Point cloud | A set of 3D points describing surfaces |
| Depth map | An image where each pixel stores distance |
| Pose | The position and orientation of the camera |
| ARCore | Google's Android library for motion tracking and depth |
| AR Foundation | Unity's interface to ARCore and similar libraries |
| Relay | A server that forwards data from senders to viewers |
| UDP | Fast network protocol that may lose packets |
| TCP | Reliable, ordered network protocol |
| Voxel | A small cube in 3D space |
| Gaussian splatting | Rendering a scene with many soft 3D blobs |
