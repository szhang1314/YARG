using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using YARG.Core;
using YARG.Core.Game;
using YARG.Core.Logging;
using YARG.Input.Devices;
using YARG.Player;
using YARG.Settings;
using YARG.Settings.Customization;

namespace YARG.Integration.RemotePlay
{
    /// <summary>
    /// Remote Play: phones/browsers play Keys or Drums through the remote-play host
    /// (tools/remote-play), which talks to this class over localhost UDP.
    ///
    /// Each remote player gets a virtual <see cref="RemoteController"/>, a profile, and an
    /// engine margin (<see cref="YargPlayer.RemoteEngineLag"/>): that player's engine runs that
    /// many ms behind the song while their presses keep the time they happened on the phone,
    /// so a press that spent up to that long on Wi-Fi still reaches the engine before its own
    /// timestamp and is judged at the moment it was pressed. (Inputs queued for a time the
    /// engine has already passed get clamped to "now" by BaseEngine.QueueInput; profile input
    /// calibration cannot help, because it moves engine time and input times together.)
    ///
    /// Protocol: tools/remote-play/remote_play/protocol.py.
    /// </summary>
    public class RemotePlayController : MonoBehaviour
    {
        public const int PORT = 36110;

        private const double STATE_RESEND_SECONDS = 2.0;

        private class Slot
        {
            public RemoteController Device;
            public YargProfile Profile;
            public YargPlayer Player;
            public uint Buttons;
            public double LastEventTime;
            public bool Connected;
            public int MarginMs = 60;

            // Join/instrument/margin changes that wait until we are out of gameplay
            public JObject PendingJoin;
            public int PendingMarginMs = -1;
        }

        private struct RemoteInput
        {
            public int Slot;
            public int Button;
            public bool Pressed;
            public double? Time;
        }

        // Pairs a Stopwatch reading with InputState.currentTime, taken together on the main
        // thread, so the network thread can answer clock syncs in the input clock instantly.
        private sealed class ClockAnchor
        {
            public long Ticks;
            public double InputTime;
        }

        private static RemotePlayController _instance;

        private readonly ConcurrentQueue<JObject> _commands = new();
        private readonly ConcurrentQueue<RemoteInput> _inputs = new();
        private readonly Dictionary<int, Slot> _slots = new();

        private UdpClient _udp;
        private Thread _thread;
        private volatile bool _running;
        private bool _listenFailed;
        private IPEndPoint _host;
        private ClockAnchor _anchor = new();

        private SceneIndex _scene = SceneIndex.Persistent;
        private bool _paused;
        private string _song;
        private double _lastStateSent;

        private bool InGameplay => _scene == SceneIndex.Gameplay;

        /// <summary>
        /// The player list must not be reordered or shrunk: during a song, and while difficulty
        /// select is open (it walks <see cref="PlayerContainer.Players"/> by index, so a leave
        /// or an instrument switch there indexes past the end or skips a player).
        /// </summary>
        private static bool PlayersLocked(bool inGameplay) =>
            inGameplay ||
            FindAnyObjectByType<YARG.Menu.DifficultySelect.DifficultySelectMenu>() != null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null) return;

            var go = new GameObject("Remote Play");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<RemotePlayController>();
        }

        private void OnEnable()
        {
            GameStateFetcher.GameStateChange += OnGameStateChange;
        }

        private void OnDisable()
        {
            GameStateFetcher.GameStateChange -= OnGameStateChange;
            Stop();
        }

        private void Update()
        {
            bool wanted = SettingsManager.Settings?.RemotePlayEnable.Value ?? false;
            if (!wanted) _listenFailed = false;
            if (wanted && !_running && !_listenFailed) Begin();
            else if (!wanted && _running) Stop();
            if (!_running) return;

            UpdateAnchor();

            while (_commands.TryDequeue(out var cmd))
            {
                try
                {
                    HandleCommand(cmd);
                }
                catch (Exception ex)
                {
                    YargLogger.LogException(ex, "Remote Play: command failed");
                }
            }

            if (!PlayersLocked(InGameplay)) ApplyPending();

            if (Time.realtimeSinceStartupAsDouble - _lastStateSent > STATE_RESEND_SECONDS) SendState();
        }

        // ---------------------------------------------------------------- lifecycle

        private void Begin()
        {
            try
            {
                _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, PORT));
            }
            catch (SocketException ex)
            {
                YargLogger.LogException(ex, $"Remote Play: could not listen on 127.0.0.1:{PORT}");
                _listenFailed = true;   // retried when the setting is toggled off and on
                return;
            }

            UpdateAnchor();
            InputSystem.onBeforeUpdate += InjectInputs;
            _running = true;
            var udp = _udp;
            _thread = new Thread(() => ReceiveLoop(udp)) { IsBackground = true, Name = "Remote Play" };
            _thread.Start();
            YargLogger.LogFormatInfo("Remote Play: listening on 127.0.0.1:{0}", PORT);
        }

        private void Stop()
        {
            if (!_running) return;

            _running = false;
            InputSystem.onBeforeUpdate -= InjectInputs;
            _udp?.Close();
            _udp = null;
            _thread = null;

            foreach (var slot in _slots.Values) RemoveSlot(slot);
            _slots.Clear();
            YargLogger.LogInfo("Remote Play: stopped");
        }

        private void OnGameStateChange(GameStateFetcher.State state)
        {
            _scene = state.CurrentScene;
            _paused = state.Paused;
            _song = state.SongEntry?.Name.Original;
            if (_running) SendState();
        }

        // ---------------------------------------------------------------- network thread

        private void ReceiveLoop(UdpClient udp)
        {
            try
            {
                ReceiveMessages(udp);
            }
            catch (Exception ex)
            {
                // Never let an exception escape a background thread
                if (_running) YargLogger.LogException(ex, "Remote Play: receive thread failed");
            }
        }

        private void ReceiveMessages(UdpClient udp)
        {
            var from = new IPEndPoint(IPAddress.Any, 0);
            while (_running)
            {
                byte[] data;
                try
                {
                    data = udp.Receive(ref from);
                }
                catch (SocketException)
                {
                    // Windows reports ICMP "port unreachable" from an earlier send as a receive
                    // error when the host has gone away; keep listening.
                    if (_running) continue;
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                if (!IPAddress.IsLoopback(from.Address)) continue;
                _host = from;

                JObject msg;
                try
                {
                    msg = JObject.Parse(Encoding.UTF8.GetString(data));
                }
                catch (JsonException)
                {
                    continue;
                }

                switch ((string) msg["t"])
                {
                    case "sync":
                        // Answer at once, from this thread: the reply's accuracy is the point.
                        Send(new JObject { ["t"] = "sync", ["h"] = msg["h"], ["y"] = InputClockNow() });
                        break;
                    case "in":
                        _inputs.Enqueue(new RemoteInput
                        {
                            Slot = (int?) msg["s"] ?? 0,
                            Button = (int?) msg["b"] ?? -1,
                            Pressed = ((int?) msg["p"] ?? 0) != 0,
                            Time = (double?) msg["y"],
                        });
                        break;
                    default:
                        _commands.Enqueue(msg);
                        break;
                }
            }
        }

        private double InputClockNow()
        {
            var a = Volatile.Read(ref _anchor);
            return a.InputTime + (double) (Stopwatch.GetTimestamp() - a.Ticks) / Stopwatch.Frequency;
        }

        private void UpdateAnchor()
        {
            Volatile.Write(ref _anchor, new ClockAnchor
            {
                Ticks = Stopwatch.GetTimestamp(),
                InputTime = InputState.currentTime,
            });
        }

        private void Send(JObject msg)
        {
            var host = _host;
            var udp = _udp;
            if (host == null || udp == null) return;

            var bytes = Encoding.UTF8.GetBytes(msg.ToString(Formatting.None));
            try
            {
                udp.Send(bytes, bytes.Length, host);
            }
            catch (Exception)
            {
                // Host not running; it will hear the next state message when it is.
            }
        }

        // ---------------------------------------------------------------- inputs

        /// <summary>
        /// Runs at the start of every input update, so state events queued here are processed
        /// in that same update. Each event carries the press time converted to the input clock;
        /// YARG's bindings stamp the GameInput with that event time.
        /// </summary>
        private void InjectInputs()
        {
            UpdateAnchor();
            double now = InputState.currentTime;

            while (_inputs.TryDequeue(out var input))
            {
                if (!_slots.TryGetValue(input.Slot, out var slot) || slot.Device == null) continue;
                if (input.Button < 0 || input.Button > 31) continue;

                uint bit = 1u << input.Button;
                slot.Buttons = input.Pressed ? slot.Buttons | bit : slot.Buttons & ~bit;

                // Never in the future, and strictly increasing per device: the input system
                // drops events older than the device's last one, and a clock-offset update can
                // move a mapped time back by a fraction of a millisecond.
                double t = Math.Min(input.Time ?? now, now);
                t = Math.Max(t, slot.LastEventTime + 1e-6);
                slot.LastEventTime = t;

                InputSystem.QueueStateEvent(slot.Device, new RemoteControllerState { buttons = slot.Buttons }, t);
            }
        }

        private void ReleaseAll(Slot slot)
        {
            if (slot.Device == null || slot.Buttons == 0) return;

            slot.Buttons = 0;
            double t = Math.Max(InputState.currentTime, slot.LastEventTime + 1e-6);
            slot.LastEventTime = t;
            InputSystem.QueueStateEvent(slot.Device, new RemoteControllerState(), t);
        }

        // ---------------------------------------------------------------- players

        private void HandleCommand(JObject cmd)
        {
            int s = (int?) cmd["s"] ?? 0;
            if (s <= 0) return;

            switch ((string) cmd["t"])
            {
                case "join":
                {
                    var slot = GetSlot(s);
                    slot.Connected = true;
                    // Changing a player's game mode mid-song would break their track (and
                    // re-adds them at the end of the list), so wait. Brand-new players are
                    // only appended, which is safe.
                    if (slot.Player != null && PlayersLocked(InGameplay)) slot.PendingJoin = cmd;
                    else Join(s, slot, cmd);
                    break;
                }
                case "leave":
                    if (_slots.TryGetValue(s, out var leaving))
                    {
                        leaving.Connected = false;
                        leaving.PendingJoin = null;
                        ReleaseAll(leaving);
                        if (!PlayersLocked(InGameplay)) Leave(leaving);
                    }
                    break;
                case "margin":
                    if (_slots.TryGetValue(s, out var target))
                    {
                        target.PendingMarginMs = Math.Clamp((int?) cmd["ms"] ?? 0, 0, 500);
                    }
                    break;
            }
        }

        private void ApplyPending()
        {
            foreach (var kv in _slots)
            {
                int s = kv.Key;
                var slot = kv.Value;
                if (slot.PendingJoin != null)
                {
                    var join = slot.PendingJoin;
                    slot.PendingJoin = null;
                    Join(s, slot, join);
                }

                if (!slot.Connected && slot.Player != null)
                {
                    Leave(slot);
                }

                // Margin changes shift the engine clock, so only between songs.
                if (slot.PendingMarginMs >= 0)
                {
                    slot.MarginMs = slot.PendingMarginMs;
                    slot.PendingMarginMs = -1;
                    if (slot.Player != null) slot.Player.RemoteEngineLag = slot.MarginMs / 1000.0;
                }
            }
        }

        private Slot GetSlot(int s)
        {
            if (!_slots.TryGetValue(s, out var slot))
            {
                slot = new Slot();
                _slots[s] = slot;
            }

            return slot;
        }

        private void Join(int s, Slot slot, JObject cmd)
        {
            bool drums = (string) cmd["inst"] == "drums";
            string name = (string) cmd["name"] ?? "Player";
            slot.MarginMs = Math.Clamp((int?) cmd["margin_ms"] ?? slot.MarginMs, 0, 500);
            slot.PendingMarginMs = -1;

            if (slot.Device == null)
            {
                slot.Device = (RemoteController) InputSystem.AddDevice(new UnityEngine.InputSystem.Layouts.InputDeviceDescription
                {
                    interfaceName = RemoteController.INTERFACE_NAME,
                    product = "Remote Play Controller",
                    serial = $"remote-{s}",
                });
            }

            // One profile per slot, found again by a fixed id across sessions.
            var id = SlotProfileId(s);
            var profile = PlayerContainer.GetProfileById(id);
            bool isNew = profile == null;
            if (isNew)
            {
                profile = new YargProfile(id);
                PlayerContainer.AddProfile(profile);
            }

            // Bindings are built per game mode, so re-create the player when the mode changes.
            var existing = PlayerContainer.GetPlayerFromProfile(profile);
            if (existing != null) PlayerContainer.DisposePlayer(existing);

            var instrument = drums ? Instrument.FourLaneDrums : Instrument.Keys;
            profile.Name = $"{name} (remote)";
            profile.GameMode = drums ? GameMode.FourLaneDrums : GameMode.ProKeys;
            profile.CurrentInstrument = instrument;
            profile.PreferredInstrument = instrument;
            if (isNew) profile.CurrentDifficulty = Difficulty.Medium;
            // Forgiving drums for touch screens, unless the player picked another preset
            if (profile.EnginePreset == Guid.Empty || profile.EnginePreset == EnginePreset.Default.Id)
            {
                profile.EnginePreset = RemoteEnginePreset().Id;
            }

            var player = PlayerContainer.CreatePlayerFromProfile(profile, false);
            if (player == null)
            {
                YargLogger.LogFormatWarning("Remote Play: could not create a player for slot {0}", s);
                return;
            }

            player.RemoteEngineLag = slot.MarginMs / 1000.0;
            player.ShowHitTiming = true;   // EARLY/LATE on the highway: glass gives no feel for timing
            player.Bindings.AddDevice(slot.Device);
            player.Bindings.ClearBindingsForDevice(slot.Device);
            player.Bindings.SetDefaultBinds(slot.Device);

            slot.Profile = profile;
            slot.Player = player;
            YargLogger.LogFormatInfo<string, int, string>("Remote Play: {0} joined slot {1} on {2}",
                name, s, drums ? "drums" : "keys");
            SendState();
        }

        private static readonly Guid RemotePresetId = new("6d1f4c1e-7a52-4b8e-9c3a-52e0a1b7d001");

        /// <summary>
        /// The "Remote Play" engine preset remote players get: Default, except drums. Tapping
        /// glass gives no feel for where a pad is or when it was struck, and the press also
        /// carries Wi-Fi jitter, so the drum hit window is ±120 ms instead of ±70 ms, with
        /// Casual's lane leniency. Saved like any custom preset, so it can be tuned in
        /// YARG's preset editor (later changes there are kept).
        /// </summary>
        private static EnginePreset RemoteEnginePreset()
        {
            var presets = CustomContentManager.EnginePresets;
            if (presets.TryGetPresetById(RemotePresetId, out var existing)) return existing;

            var preset = new EnginePreset("Remote Play (forgiving drums)") { Id = RemotePresetId };
            var window = preset.Drums.HitWindow;
            window.IsDynamic = false;
            window.MaxWindow = window.MinWindow = 0.24;
            window.FrontToBackRatio = 1.0;
            window.LaneAutohitWindow = EnginePreset.Casual.Drums.HitWindow.LaneAutohitWindow;
            window.LaneProximityProtectionWindow =
                EnginePreset.Casual.Drums.HitWindow.LaneProximityProtectionWindow;
            presets.AddPreset(preset);
            YargLogger.LogInfo("Remote Play: added the \"Remote Play (forgiving drums)\" engine preset");
            return preset;
        }

        private void Leave(Slot slot)
        {
            if (slot.Player != null)
            {
                PlayerContainer.DisposePlayer(slot.Player);
                slot.Player = null;
            }
        }

        private void RemoveSlot(Slot slot)
        {
            ReleaseAll(slot);
            Leave(slot);
            if (slot.Device != null)
            {
                InputSystem.RemoveDevice(slot.Device);
                slot.Device = null;
            }
        }

        private static Guid SlotProfileId(int s)
        {
            // Fixed, recognisable ids: 52454d4f-5445-504c-4159-0000000000NN ("REMOTEPLAY")
            return new Guid($"52454d4f-5445-504c-4159-{s:x12}");
        }

        private void SendState()
        {
            _lastStateSent = Time.realtimeSinceStartupAsDouble;
            Send(new JObject
            {
                ["t"] = "state",
                ["mode"] = InGameplay ? "play" : "menu",
                ["song"] = _song,
                ["paused"] = _paused,
            });
        }
    }
}
