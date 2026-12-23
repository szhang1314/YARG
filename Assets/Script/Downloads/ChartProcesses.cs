using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace YARG.Downloads
{
    /// <summary>
    /// The outside programs the download queue runs (the chart generator, Onyx, bsdtar): started below the game's
    /// priority, stopped together with everything they started, and never left running when the game closes.
    /// Pure C# (no Unity).
    /// </summary>
    internal static class ChartProcesses
    {
        private const int KILL_TIMEOUT_MS = 5000;

        private static readonly List<Process> Running = new();
        private static bool _closing;

        /// <summary>Starts <paramref name="process"/>. Call <see cref="Ended"/> before disposing it.</summary>
        /// <exception cref="OperationCanceledException">The game is closing.</exception>
        public static void Start(Process process)
        {
            lock (Running)
            {
                if (_closing) throw new OperationCanceledException();
                process.Start();
                Running.Add(process);
            }

            try
            {
                // The game comes first: a heavy background job must not steal its frames
                process.PriorityClass = ProcessPriorityClass.BelowNormal;
            }
            catch (Exception)
            {
                // Already over, or not allowed on this system; the run still works
            }
        }

        public static void Ended(Process process)
        {
            lock (Running) Running.Remove(process);
        }

        /// <summary>Stops the process and its children (the generator runs every part in a Python of its own).</summary>
        public static void KillTree(Process process)
        {
            try
            {
                if (process.HasExited) return;

                if (Environment.OSVersion.Platform == PlatformID.Win32NT)
                {
                    using var taskkill = Process.Start(new ProcessStartInfo("taskkill", $"/PID {process.Id} /T /F")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden,
                    });
                    taskkill?.WaitForExit(KILL_TIMEOUT_MS);
                }

                if (!process.HasExited) process.Kill();
                process.WaitForExit(KILL_TIMEOUT_MS);
            }
            catch (Exception)
            {
                // Already gone
            }
        }

        /// <summary>The game is closing: stops whatever still runs and starts nothing more.</summary>
        public static void KillAll()
        {
            lock (Running)
            {
                _closing = true;
                foreach (var process in Running)
                {
                    KillTree(process);
                }
                Running.Clear();
            }
        }
    }
}
