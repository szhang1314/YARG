# YARG Remote Play

Friends join a YARG session from their phones (or any browser) by scanning a QR code, pick
**Keys** (5-lane, strumless) or **Drums** (4 pads + kick), and play on your screen. Phones show
only the controller; everyone watches the YARG window.

```
phone (controller page) --Wi-Fi WebSocket--> host.py (this laptop) --localhost UDP--> YARG
```

## Running a session

1. One-time setup:
   ```
   cd tools/remote-play
   python -m venv .venv
   .venv\Scripts\python -m pip install -r requirements.txt
   ```
2. In YARG's main menu choose **Remote Play**. The game starts the host itself (hidden, no
   terminal) and shows the QR code, the join link and who has joined. **Close** keeps the
   session running, so you can reopen the dialog from the menu. **Stop Session** ends it.
   The game finds this folder by walking up from its own install folder (it works for
   `Builds\YARG.exe` and the editor). Elsewhere, set `YARG_REMOTE_PLAY_DIR` to this folder.
3. Or by hand: run `.venv\Scripts\python host.py`, which prints the join link and opens the
   dashboard (`http://127.0.0.1:8642/host`), then turn on **Settings > Other > Enable Remote
   Play**. The dashboard shows "Connected". If a host is already running, the menu entry
   reuses it.
4. Players scan the QR code, type a name, and tap Keys or Drums. Each player appears as a profile
   called "*name* (remote)". They choose their difficulty in the normal difficulty screen using
   the menu pad on their phone.
5. Open `/?demo=keys` (or `drums`, `menu`) to preview a layout without joining.

On a laptop keyboard: Keys use `A S D F G` with space for star power. Drums use space for kick
and `D F J K` for the pads. In menus, use the arrows, Enter, and Esc.

## When phones can't connect

| Symptom | Cause | Fix |
|---|---|---|
| Page never loads | Windows Firewall | Allow Python on **Private** networks when Windows asks, or run in an admin terminal: `netsh advfirewall firewall add rule name="YARG Remote Play" dir=in action=allow protocol=TCP localport=8642 profile=private` |
| Page never loads, firewall is fine | Wi-Fi set to Public, or the router isolates clients (guest networks, many hotels/dorms) | Set the network to Private. Otherwise turn on **Windows Mobile hotspot** and have players join it. A direct hotspot also has the lowest latency. |
| Wrong address in the QR code | Several network adapters (VPN, WSL, Hyper-V) | The dashboard lists every address; use the one on your Wi-Fi (usually `192.168.x.x`). |
| "wrong or expired session link" | Each host run has a new code | Rescan, or start with `--token ABC234` to keep a fixed code. |

## How the timing works

The usual problem with phone controllers is that Wi-Fi delay varies from press to press (often
5-80 ms with spikes), so hits feel random. Remote Play removes that variation:

1. The phone stamps each press with the moment it happened (`event.timeStamp`), minus this
   phone's touch-screen delay (the "Timing offset" in settings). The timing check sets it: on
   a phone's first join (and from Settings) the player taps along to 16 metronome clicks
   played by the phone, timed at the moment each click leaves the speaker; stray taps are
   dropped and uneven runs are refused rather than saved.
2. The host keeps the phone's clock and YARG's input clock aligned by exchanging pings. It
   trusts the fastest round trip, because that is the most accurate sample. It then converts each
   press to YARG's clock.
3. YARG queues the press **at that time**. The remote player's engine runs a few tens of ms
   behind the song (`YargPlayer.RemoteEngineLag`, the "margin"). So a press that spent up to the
   margin in transit still arrives before the engine reaches it, and it is judged at the moment
   it was pressed.

The margin adapts between songs to each phone's measured 99th-percentile delay plus two frames,
clamped to 20-150 ms. Its only visible cost is that this player's hit effects appear that much
late on screen. The dashboard counts **late** presses, the ones that took longer than the
margin. Those are judged on arrival, which is what a normal wireless controller does every time.

For steady timing, plug the laptop in, use the best-performance power mode, and don't run heavy
jobs during a session. Hitches on the laptop delay every player.

## Pieces

| File | What |
|---|---|
| `host.py` | entry point |
| `remote_play/server.py` | web server, WebSocket per phone, timing conversion, dashboard API |
| `remote_play/clock.py` | clock alignment and margin rule |
| `remote_play/yarg_link.py` | UDP link to YARG and its clock sync |
| `remote_play/protocol.py` | every message and button number |
| `static/` | controller page, host dashboard |
| `Assets/Script/Integration/RemotePlay/RemotePlayController.cs` | YARG side: UDP listener, virtual devices, players, timestamped input injection |
| `Assets/Script/Input/Devices/RemoteController.cs` | the virtual input device (one per player slot, serial `remote-N`) |
| `Assets/Script/Input/Bindings/Defaults/BindingCollection.RemoteController.cs` | its default bindings (keys mode, drums mode, menus) |
| `Assets/Script/Player/YargPlayer.cs`, `Gameplay/Player/BasePlayer.cs` | the `RemoteEngineLag` hook (two lines) |

Tests: `.venv\Scripts\python -m pytest tests`. The pipeline test runs a simulated phone and a
fake YARG, each with its own clock, through the real host. Injected delays of 0-90 ms are checked
to reach YARG stamped within 3 ms of the true press time.

## Not in this version

Video or audio on the phones, play over the internet (would need a tunnel or TURN), MIDI kits
and keyboards on the phone (Web MIDI needs https), guitar strumming, pro-drums cymbals, vocals.
