using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using YARG.Core.Logging;

namespace YARG.Downloads
{
    /// <summary>
    /// The outside programs the download queue runs (the chart generator, Onyx, bsdtar): started below the game's
    /// priority, stopped together with everything they started, and never left running when the game closes or crashes.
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

            StopWithGame(process);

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

        #region A crashed game

        // Nobody calls KillAll when the game crashes or is ended in the Task Manager. Windows stops the processes of a job
        // object once its last handle is closed, which happens however the game ends.
        private const int EXTENDED_LIMIT_INFORMATION = 9;
        private const uint LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

        private static IntPtr _job;

        private static void StopWithGame(Process process)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;

            try
            {
                if (_job == IntPtr.Zero)
                {
                    var job = CreateJobObject(IntPtr.Zero, null);
                    var limits = new ExtendedLimits { Basic = { LimitFlags = LIMIT_KILL_ON_JOB_CLOSE } };
                    if (job == IntPtr.Zero ||
                        !SetInformationJobObject(job, EXTENDED_LIMIT_INFORMATION, ref limits, Marshal.SizeOf(limits)))
                    {
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                    }
                    _job = job;
                }

                if (!AssignProcessToJobObject(_job, process.Handle) && !process.HasExited)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
            }
            catch (Exception ex)
            {
                // The run still works, and closing the game still stops it
                YargLogger.LogException(ex, "A background program would go on if the game crashed");
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BasicLimits
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ExtendedLimits
        {
            public BasicLimits Basic;
            // IO_COUNTERS
            public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr attributes, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimits info, int length);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        #endregion
    }
}
