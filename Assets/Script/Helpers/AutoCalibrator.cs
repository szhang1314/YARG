using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Game;
using YARG.Settings;

using YARG.Gameplay;
using YARG.Menu.Persistent;
using YARG.Settings.Types;

namespace YARG.Helpers
{
    public class AutoCalibrator : IDisposable
    {
        // Number of notes to collect before each adjustment
        private const int SAMPLE_SIZE = 20;

        // Fraction of the measured error to apply as correction (0-1).
        private const double DAMPING = 0.5;

        // Median error (ms) below which calibration is considered stable.
        private const double STABLE_THRESHOLD_MS = 5.0;

        private readonly List<double> _accuracyList = new();
        private readonly GameManager _gameManager;
        private readonly YargProfile _profile;

        private int _calibration;

        private bool IsCalibratingAudio => CalibrationMode == CalibrationType.AUDIO;
        private bool IsCalibratingVideo => CalibrationMode == CalibrationType.VIDEO;
        private IntSetting AudioCalibrationSetting => SettingsManager.Settings.AudioCalibration;
        private IntSetting VideoCalibrationSetting => SettingsManager.Settings.VideoCalibration;
        private ToggleSetting AutoAudioSetting => SettingsManager.Settings.AutoCalibrateAudio;
        private ToggleSetting AutoVideoSetting => SettingsManager.Settings.AutoCalibrateVideo;

        private enum CalibrationType
        {
            DISABLED,
            AUDIO,
            VIDEO
        }

        private CalibrationType CalibrationMode =>
            AutoAudioSetting.Value   ? CalibrationType.AUDIO
            : AutoVideoSetting.Value ? CalibrationType.VIDEO
                                       : CalibrationType.DISABLED;

        // Every player has an AutoCalibrator, so in a band each one may only move their own number
        private bool IsAlone =>
            _gameManager.YargPlayers.Count(player => !player.SittingOut && !player.Profile.IsBot) <= 1;

        // Whether the player's own number is the one that changes, and not the shared audio calibration
        private bool MovesOwnNumber =>
            IsCalibratingAudio && CalibrationRules.AutoMovesOwn(PlayerCalibration.Own(_profile), IsAlone);

        private string CalibrationName =>
            !IsCalibratingAudio ? "Video"
            : MovesOwnNumber    ? _profile.Name
                                : "Audio";

        // The number as it is shown: a control's own number has a sign, since it comes on top of the audio calibration
        private string CalibrationValue =>
            !IsCalibratingAudio ? VideoCalibrationSetting.Value.ToString()
            : MovesOwnNumber    ? CalibrationRules.Signed(PlayerCalibration.Own(_profile))
                                : AudioCalibrationSetting.Value.ToString();

        public AutoCalibrator(GameManager gameManager, YargProfile profile)
        {
            _gameManager = gameManager;
            _profile = profile;
            AutoAudioSetting.OnChange += OnAutoCalibrateAudioChanged;
            AutoVideoSetting.OnChange += OnAutoCalibrateVideoChanged;
        }

        private void OnAutoCalibrateAudioChanged(bool enabled)
        {
            if (enabled)
            {
                _gameManager.InvalidateScores("Menu.Toast.AutoCalibrationScore");
                AutoVideoSetting.Value = false;
            }

            Reset();
        }

        private void OnAutoCalibrateVideoChanged(bool enabled)
        {
            if (enabled)
            {
                _gameManager.InvalidateScores("Menu.Toast.AutoCalibrationScore");
                AutoAudioSetting.Value = false;
            }

            Reset();
        }

        public void Dispose()
        {
            AutoAudioSetting.OnChange -= OnAutoCalibrateAudioChanged;
            AutoVideoSetting.OnChange -= OnAutoCalibrateVideoChanged;
        }

        private void Reset()
        {
            _accuracyList.Clear();
            if (IsCalibratingAudio)
            {
                _calibration = MovesOwnNumber
                    ? PlayerCalibration.Own(_profile)
                    : AudioCalibrationSetting.Value;
            }
            else if (IsCalibratingVideo)
            {
                _calibration = VideoCalibrationSetting.Value;
            }
        }

        public void RecordAccuracy(double noteTime)
        {
            if (CalibrationMode == CalibrationType.DISABLED)
            {
                return;
            }

            // What the player's own offset already corrects is not an error
            double accuracy = (_gameManager.InputTime - noteTime) * 1000 - _profile.InputCalibrationMilliseconds;
            _accuracyList.Add(accuracy);

            if (_accuracyList.Count < SAMPLE_SIZE)
            {
                return;
            }

            var filtered = RemoveOutliers(_accuracyList);
            double median = CalculateMedian(filtered);
            int adjustment = (int) Math.Round(median * DAMPING);

            if (Math.Abs(median) <= STABLE_THRESHOLD_MS)
            {
                NotifyCalibrationStable();
            }
            else
            {
                // The name before the step: a control whose own number lands on 0 is still the one that moved
                string name = CalibrationName;
                bool own = MovesOwnNumber;
                ApplyAdjustment(adjustment);
                NotifyCalibrationUpdated(name, own ? CalibrationRules.Signed(_calibration) : _calibration.ToString());
            }

            _accuracyList.Clear();
        }

        private void ApplyAdjustment(int adjustment)
        {
            if (CalibrationMode == CalibrationType.AUDIO)
            {
                _calibration = PlayerCalibration.AutoAdjust(_profile, adjustment, IsAlone);
            } else if (CalibrationMode == CalibrationType.VIDEO)
            {
                _calibration += adjustment;
                VideoCalibrationSetting.Value = _calibration;
            }
            _gameManager.UpdateCalibration();
        }

        private void NotifyCalibrationUpdated(string name, string value)
        {
            ToastManager.ToastMessage($"{name} calibration updated: {value} ms");
        }

        private void NotifyCalibrationStable()
        {
            ToastManager.ToastSuccess($"{CalibrationName} calibration stable ({CalibrationValue} ms)");
        }

        // Removes hits near the edges of the hit window.  We find the "middle 50%" of the data (Q1 to Q3),
        // measure how spread out that last range is (IQR), then toss anything more than 1.5x of the range.
        private static List<double> RemoveOutliers(List<double> values)
        {
            var sorted = values.OrderBy(x => x).ToList();
            int count = sorted.Count;

            double q1 = sorted[count / 4];
            double q3 = sorted[count * 3 / 4];
            double iqr = q3 - q1;

            double lowerBound = q1 - 1.5 * iqr;
            double upperBound = q3 + 1.5 * iqr;

            return sorted.Where(x => x >= lowerBound && x <= upperBound).ToList();
        }

        private static double CalculateMedian(List<double> values)
        {
            var sortedValues = values.OrderBy(x => x).ToList();
            int count = sortedValues.Count;
            int middleIndex = count / 2;
            if (count % 2 == 0)
            {
                return (sortedValues[middleIndex - 1] + sortedValues[middleIndex]) / 2.0;
            }
            return sortedValues[middleIndex];
        }
    }
}
