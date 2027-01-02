using System.Collections.Generic;
using YARG.Core.Game;
using YARG.Player;
using YARG.Settings;

namespace YARG.Helpers
{
    /// <summary>
    /// The calibration numbers and the two things that change them: the calibrator's tap test and auto calibration
    /// during a song. Every control (a stock YARG profile: a guitar, a kit, a keyboard, a microphone) is judged
    /// <c>sound + own</c> milliseconds late: the sound is the Audio Calibration setting, shared by everybody, and own
    /// is the control's Input Calibration (<see cref="YargProfile.InputCalibrationMilliseconds"/>). The arithmetic is
    /// in <see cref="CalibrationRules"/>.
    /// </summary>
    public static class PlayerCalibration
    {
        /// <summary>The number everybody shares: the Audio Calibration setting.</summary>
        public static int Sound => SettingsManager.Settings.AudioCalibration.Value;

        /// <summary>The Video Calibration setting. Nothing here changes it.</summary>
        public static int Picture => SettingsManager.Settings.VideoCalibration.Value;

        /// <summary>The control's own number, on top of the sound.</summary>
        public static int Own(YargProfile profile) => (int) (profile?.InputCalibrationMilliseconds ?? 0);

        /// <summary>
        /// Whether the control has a number of its own. At 0 it follows the sound.
        /// </summary>
        public static bool HasOwnNumber(YargProfile profile) => Own(profile) != 0;

        /// <summary>
        /// Stores the result of a tap test.
        /// </summary>
        /// <param name="target">The number the player chose to set. A device without a control (a keyboard nobody
        /// plays on) can only set the sound.</param>
        /// <param name="profile">The control that tapped, or null for a device without one.</param>
        /// <param name="measuredMs">How late the taps were behind the ticks, on the scale of the Audio Calibration
        /// setting.</param>
        /// <returns>The shared number and the control's own number afterwards.</returns>
        public static (int Sound, int Own) SetFromTapTest(CalibrationTarget target, YargProfile profile, int measuredMs)
        {
            if (profile is null)
            {
                target = CalibrationTarget.Sound;
            }

            var (sound, own) = CalibrationRules.FromTapTest(target, measuredMs, Sound, Own(profile));

            SettingsManager.Settings.AudioCalibration.Value = sound;
            if (profile is not null)
            {
                profile.InputCalibrationMilliseconds = own;
            }

            return (sound, own);
        }

        /// <summary>
        /// Auto calibration: moves the timing of the player it listened to by the given amount, and nobody else's
        /// (<see cref="CalibrationRules.AutoStep"/>).
        /// </summary>
        /// <param name="alone">Whether nobody else plays this song (bots do not count).</param>
        /// <returns>The number that moved: the control's own, or the sound for a lone player without one.</returns>
        public static int AutoAdjust(YargProfile profile, int changeMs, bool alone)
        {
            // Every control there is, connected or not: one that is not playing now must stay where it is as well
            var profiles = new List<YargProfile>(PlayerContainer.Profiles);
            int player = profiles.IndexOf(profile);
            if (player < 0)
            {
                // The player of a replay is not one of ours
                player = profiles.Count;
                profiles.Add(profile);
            }

            var owns = new long[profiles.Count];
            for (int i = 0; i < owns.Length; i++)
            {
                owns[i] = profiles[i].InputCalibrationMilliseconds;
            }

            bool movesOwn = CalibrationRules.AutoMovesOwn(owns[player], alone);
            int sound = CalibrationRules.AutoStep(changeMs, Sound, owns, player, alone);

            SettingsManager.Settings.AudioCalibration.Value = sound;
            for (int i = 0; i < owns.Length; i++)
            {
                profiles[i].InputCalibrationMilliseconds = owns[i];
            }

            return movesOwn ? (int) owns[player] : sound;
        }
    }
}
