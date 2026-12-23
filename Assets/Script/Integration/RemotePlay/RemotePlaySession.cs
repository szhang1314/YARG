using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;
using YARG.Core.Logging;
using YARG.Settings;
using Debug = UnityEngine.Debug;

namespace YARG.Integration.RemotePlay
{
    /// <summary>
    /// Starts and stops a Remote Play session from inside the game: runs the remote-play host
    /// (tools/remote-play/host.py) as a hidden child process, turns on
    /// <see cref="RemotePlayController"/> (the "Enable Remote Play" setting), and reads the
    /// host's status and join QR code for the main menu's Remote Play dialog.
    /// A host the user started by hand is reused rather than started twice.
    /// </summary>
    public static class RemotePlaySession
    {
        public const int HOST_PORT = 8642;
        public const string HOST_DIR_ENV = "YARG_REMOTE_PLAY_DIR";

        private const float START_TIMEOUT_S = 10f;
        private const int REQUEST_TIMEOUT_S = 1;

        private static readonly string HostUrl = $"http://127.0.0.1:{HOST_PORT}";

        private static Process _host;
        private static bool _quitHooked;
        private static readonly Queue<string> _hostOutput = new();

        public readonly struct PlayerInfo
        {
            public readonly string Name;
            public readonly string Instrument;
            public readonly bool Connected;

            public PlayerInfo(string name, string instrument, bool connected)
            {
                Name = name;
                Instrument = instrument;
                Connected = connected;
            }
        }

        public sealed class Status
        {
            public IReadOnlyList<string> JoinUrls = Array.Empty<string>();
            public bool GameConnected;
            public IReadOnlyList<PlayerInfo> Players = Array.Empty<PlayerInfo>();
            /// <summary>Host events, oldest first, as "HH:MM:SS message".</summary>
            public IReadOnlyList<string> Events = Array.Empty<string>();
        }

        /// <summary>
        /// Starts the session: turns Remote Play on and starts the host unless one is already
        /// running. Returns null on success, otherwise a message for the user.
        /// </summary>
        public static async UniTask<string> Start()
        {
            string error = await StartCore();
            if (error != null)
            {
                YargLogger.LogFormatWarning("Remote Play: session not started: {0}", error);
                KillHost();
                SetEnabled(false);
            }

            return error;
        }

        private static async UniTask<string> StartCore()
        {
            SetEnabled(true);

            if (await GetStatus() != null) return null;   // already running (ours or the user's)

            string dir = FindHostDir();
            if (dir == null)
            {
                return "Couldn't find the Remote Play host (tools/remote-play/host.py). Set the " +
                    $"{HOST_DIR_ENV} environment variable to that folder.";
            }

            string python = PythonPath(dir);
            if (!File.Exists(python))
            {
                return "The Remote Play host isn't set up yet. One time, in a terminal:\n" +
                    $"<noparse>cd \"{dir}\"\npython -m venv .venv\n" +
                    ".venv\\Scripts\\python -m pip install -r requirements.txt</noparse>";
            }

            try
            {
                StartHostProcess(python, dir);
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Remote Play: could not start the host");
                return $"Couldn't start the Remote Play host: {ex.Message}";
            }

            float deadline = Time.realtimeSinceStartup + START_TIMEOUT_S;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (await GetStatus() != null) return null;
                if (_host == null || _host.HasExited)
                {
                    string tail;
                    lock (_hostOutput) tail = string.Join("\n", _hostOutput);
                    return "The Remote Play host stopped while starting:\n" +
                        $"<noparse>{tail}</noparse>";
                }

                await UniTask.Delay(TimeSpan.FromMilliseconds(250), ignoreTimeScale: true);
            }

            return "The Remote Play host didn't answer within 10 seconds.";
        }

        /// <summary>
        /// Ends the session: asks the host to exit (whoever started it), kills our own host if
        /// it doesn't, and turns Remote Play off.
        /// </summary>
        public static async UniTask Stop()
        {
            try
            {
                using var request = UnityWebRequest.Post($"{HostUrl}/api/shutdown", "", "application/json");
                request.timeout = REQUEST_TIMEOUT_S;
                await request.SendWebRequest();
            }
            catch (Exception)
            {
                // Not running, or already gone
            }

            if (_host != null)
            {
                float deadline = Time.realtimeSinceStartup + 2f;
                while (!_host.HasExited && Time.realtimeSinceStartup < deadline)
                {
                    await UniTask.Delay(TimeSpan.FromMilliseconds(100), ignoreTimeScale: true);
                }

                KillHost();
            }

            SetEnabled(false);
        }

        /// <summary>The host's status, or null if no host is answering.</summary>
        public static async UniTask<Status> GetStatus()
        {
            try
            {
                using var request = UnityWebRequest.Get($"{HostUrl}/api/status");
                request.timeout = REQUEST_TIMEOUT_S;
                await request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success) return null;

                var json = JObject.Parse(request.downloadHandler.text);
                return new Status
                {
                    JoinUrls = json["urls"]?.Values<string>().ToList() ?? new List<string>(),
                    GameConnected = json["yarg"]?["connected"]?.Value<bool>() ?? false,
                    Players = (json["players"] as JArray ?? new JArray())
                        .Select(p => new PlayerInfo(
                            p["name"]?.Value<string>() ?? "?",
                            p["inst"]?.Value<string>() ?? "",
                            p["connected"]?.Value<bool>() ?? false))
                        .ToList(),
                    Events = (json["events"] as JArray ?? new JArray())
                        .Select(e => $"{e["t"]?.Value<string>()} {e["msg"]?.Value<string>()}")
                        .ToList(),
                };
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The join link as a QR code texture, or null if the host isn't answering.</summary>
        public static async UniTask<Texture2D> GetJoinQr()
        {
            try
            {
                using var request = UnityWebRequestTexture.GetTexture($"{HostUrl}/qr.png", true);
                request.timeout = REQUEST_TIMEOUT_S;
                await request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success) return null;

                var texture = DownloadHandlerTexture.GetContent(request);
                texture.filterMode = FilterMode.Point;   // keep the modules sharp when scaled
                return texture;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void SetEnabled(bool enabled)
        {
            var setting = SettingsManager.Settings.RemotePlayEnable;
            if (setting.Value == enabled) return;

            setting.Value = enabled;
            SettingsManager.SaveSettings();
        }

        /// <summary>
        /// tools/remote-play next to the game: the env override, else the first ancestor of the
        /// game's data folder (Builds/YARG_Data in a build, Assets in the editor) that has it.
        /// </summary>
        private static string FindHostDir()
        {
            string fromEnv = Environment.GetEnvironmentVariable(HOST_DIR_ENV);
            if (!string.IsNullOrEmpty(fromEnv) && File.Exists(Path.Combine(fromEnv, "host.py")))
            {
                return fromEnv;
            }

            var dir = new DirectoryInfo(Application.dataPath);
            for (int i = 0; i < 5 && dir != null; i++, dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "tools", "remote-play");
                if (File.Exists(Path.Combine(candidate, "host.py"))) return candidate;
            }

            return null;
        }

        private static string PythonPath(string dir)
        {
            return Application.platform == RuntimePlatform.WindowsPlayer ||
                Application.platform == RuntimePlatform.WindowsEditor
                    ? Path.Combine(dir, ".venv", "Scripts", "python.exe")
                    : Path.Combine(dir, ".venv", "bin", "python");
        }

        private static void StartHostProcess(string python, string dir)
        {
            var info = new ProcessStartInfo
            {
                FileName = python,
                Arguments = $"\"{Path.Combine(dir, "host.py")}\" --no-browser --port {HOST_PORT}",
                WorkingDirectory = dir,
                UseShellExecute = false,
                CreateNoWindow = true,
                // Drained below; an undrained pipe would eventually block the host
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            info.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";
            info.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";

            lock (_hostOutput) _hostOutput.Clear();
            _host = new Process { StartInfo = info, EnableRaisingEvents = true };
            _host.OutputDataReceived += (_, e) => OnHostOutput(e.Data);
            _host.ErrorDataReceived += (_, e) => OnHostOutput(e.Data);
            _host.Start();
            _host.BeginOutputReadLine();
            _host.BeginErrorReadLine();
            YargLogger.LogFormatInfo("Remote Play: started host (pid {0})", _host.Id);

            if (!_quitHooked)
            {
                Application.quitting += KillHost;
                _quitHooked = true;
            }
        }

        private static void OnHostOutput(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;

            lock (_hostOutput)
            {
                _hostOutput.Enqueue(line);
                while (_hostOutput.Count > 8) _hostOutput.Dequeue();
            }

            Debug.Log($"[Remote Play host] {line}");
        }

        private static void KillHost()
        {
            if (_host == null) return;

            try
            {
                if (!_host.HasExited) _host.Kill();
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Remote Play: could not stop the host");
            }

            _host.Dispose();
            _host = null;
        }
    }
}
