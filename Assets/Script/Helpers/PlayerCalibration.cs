using YARG.Core;
using YARG.Core.Game;
using YARG.Player;
using YARG.Settings;

namespace YARG.Helpers
{
    /// <summary>
    /// Where a calibration result is kept. Drum kits lag differently from guitars, so a drum profile has an offset of its
    /// own (<see cref="YargProfile.InputCalibrationMilliseconds"/>) on top of the shared audio calibration, which every
    /// other instrument sets. Calibrating one never changes the timing of the other.
    /// </summary>
    public static class PlayerCalibration
    {
        public static bool HasOwnOffset(YargProfile profile) =>
            profile?.GameMode is GameMode.FourLaneDrums or GameMode.FiveLaneDrums or GameMode.EliteDrums;

        /// <summary>
        /// Saves how late this player's hits arrive after the sound was sent out.
        /// </summary>
        /// <param name="profile">The player's profile, or null for a keyboard without one.</param>
        /// <param name="latencyMs">The delay, on the same scale as the audio calibration setting.</param>
        /// <returns>The value that was stored.</returns>
        public static int SetLatency(YargProfile profile, int latencyMs)
        {
            if (HasOwnOffset(profile))
            {
                profile.InputCalibrationMilliseconds = latencyMs - SettingsManager.Settings.AudioCalibration.Value;
                return (int) profile.InputCalibrationMilliseconds;
            }

            int audio = latencyMs - (int) (profile?.InputCalibrationMilliseconds ?? 0);
            SetAudioCalibration(audio);
            return audio;
        }

        /// <summary>
        /// Moves this player's calibration by the given amount.
        /// </summary>
        /// <returns>The new value.</returns>
        public static int Adjust(YargProfile profile, int changeMs)
        {
            if (HasOwnOffset(profile))
            {
                profile.InputCalibrationMilliseconds += changeMs;
                return (int) profile.InputCalibrationMilliseconds;
            }

            int audio = SettingsManager.Settings.AudioCalibration.Value + changeMs;
            SetAudioCalibration(audio);
            return audio;
        }

        /// <summary>
        /// Sets the shared audio calibration. Calibrated drum profiles are moved the other way, so they stay where they
        /// are; those that were never calibrated (offset 0) keep following the shared value.
        /// </summary>
        private static void SetAudioCalibration(int value)
        {
            int change = value - SettingsManager.Settings.AudioCalibration.Value;
            SettingsManager.Settings.AudioCalibration.Value = value;

            foreach (var profile in PlayerContainer.Profiles)
            {
                if (HasOwnOffset(profile) && profile.InputCalibrationMilliseconds != 0)
                {
                    profile.InputCalibrationMilliseconds -= change;
                }
            }
        }
    }
}
