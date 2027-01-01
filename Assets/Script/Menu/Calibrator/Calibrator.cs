using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using YARG.Audio;
using YARG.Core.Audio;
using YARG.Core;
using YARG.Core.Input;
using YARG.Helpers;
using YARG.Input;
using YARG.Localization;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Player;
using YARG.Settings;

namespace YARG.Menu.Calibrator
{
    // TODO: Redo this

    public class Calibrator : MonoBehaviour
    {
        private const float SECONDS_PER_BEAT = 1f / 80f * 60f;
        private const float DROP_THRESH = 0.05f;

        private enum State
        {
            Starting,
            AudioWaiting,
            Audio,
            AudioDone
        }

        [SerializeField]
        private GameObject _startingStateContainer;

        [SerializeField]
        private GameObject _audioCalibrateContainer;

        [Space]
        [SerializeField]
        private TextMeshProUGUI _audioCalibrateText;

        private State _state = State.Starting;
        private readonly List<double> _calibrationTimes = new();

        private YargPlayer _player;

        // Drum pads are often not bound to any menu action, so the kits are listened to directly
        private readonly List<(ProfileBindings Bindings, GameMode Mode, GameInputProcessed Handler)> _drumKits = new();
#nullable enable
        private StemMixer? _mixer;
        private double _time;
#nullable disable

        private bool _wasWhammyEnabled;
        private bool _hasNavigationScheme;

        private void Awake()
        {
            _wasWhammyEnabled = SettingsManager.Settings.UseWhammyFx.Value;
        }

        private void Start()
        {
            UpdateForState();
        }

        private void OnDestroy()
        {
            StopListening();
            ClearNavigation();
            _mixer?.Dispose();
        }

        private void OnMenuInput(YargPlayer player, ref GameInput input)
        {
            // Only detect button downs
            if (!input.Button) return;

            // A kit with menu bindings would count every hit twice
            if (player is not null && PlayerCalibration.HasOwnOffset(player.Profile)) return;

            OnPress(player, input.Time);
        }

        private void OnPress(YargPlayer player, double time)
        {
            switch (_state)
            {
                case State.AudioWaiting:
                    // Anyone can start; whoever plays along is the one being calibrated
                    _state = State.Audio;
                    UpdateForState();
                    break;
                case State.Audio:
                    // Only allow inputs from one player at a time
                    if (_player is null)
                    {
                        _player = player;
                        if (player is not null)
                        {
                            _calibrationTimes.Clear();
                        }
                    }
                    else if (_player != player)
                    {
                        return;
                    }

                    _audioCalibrateText.color = Color.green;
                    _audioCalibrateText.text = Localize.Key("Menu.Calibrator.Detected");

                    _calibrationTimes.Add(time - _time);
                    break;
            }
        }

        private void Update()
        {
            switch (_state)
            {
                case State.Audio:
                    // Fade out text
                    var color = _audioCalibrateText.color;
                    color.a -= Time.deltaTime * 3f;
                    _audioCalibrateText.color = color;
                    break;
            }
        }

        private void UpdateForState()
        {
            _mixer?.Dispose();
            _mixer = null;

            StopAllCoroutines();

            _startingStateContainer.SetActive(false);
            _audioCalibrateContainer.SetActive(false);

            switch (_state)
            {
                case State.Starting:
                    _startingStateContainer.SetActive(true);
                    SetConfirmNavigation();
                    break;
                case State.AudioWaiting:
                    _audioCalibrateContainer.SetActive(true);
                    _player = null;

                    _audioCalibrateText.color = Color.white;
                    _audioCalibrateText.text =
                        "Press any button (drums: hit any pad) on each tick you hear.\n" +
                        "Press any button or hit a pad when you are ready.";
                    SetEmptyNavigation();
                    StartCoroutine(EnableInputAfterDelay());
                    break;
                case State.Audio:
                    _audioCalibrateContainer.SetActive(true);
                    _calibrationTimes.Clear();

                    const float SPEED = 1f;
                    const double VOLUME = 1.0;
                    var file = Path.Combine(Application.streamingAssetsPath, "calibration_music.ogg");

                    //Temporarily disable whammy so we don't have to deal with pitch shift delay
                    SettingsManager.Settings.UseWhammyFx.Value = false;

                    _mixer = GlobalAudioHandler.LoadCustomFile(file, SPEED, VOLUME);
                    _mixer.SongEnd += OnAudioEnd;
                    _mixer.Play();
                    // The clock the inputs are stamped with, as during a song
                    _time = InputManager.CurrentInputTime;
                    StartCoroutine(AudioCalibrateCoroutine());
                    break;
                case State.AudioDone:
                    //Restore whammy settings
                    SettingsManager.Settings.UseWhammyFx.Value = _wasWhammyEnabled;

                    _audioCalibrateContainer.SetActive(true);
                    CalculateAudioLatency();
                    SetBackNavigation();
                    StopListening();
                    break;
            }
        }

        private IEnumerator EnableInputAfterDelay()
        {
            yield return new WaitForSeconds(0.5f);
            StartListening();
        }

        private void StartListening()
        {
            StopListening();

            InputManager.MenuInput += OnMenuInput;
            PlayerContainer.PlayerAdded += ListenToDrums;
            foreach (var player in PlayerContainer.Players)
            {
                ListenToDrums(player);
            }
        }

        private void StopListening()
        {
            InputManager.MenuInput -= OnMenuInput;
            PlayerContainer.PlayerAdded -= ListenToDrums;
            foreach (var (bindings, mode, handler) in _drumKits)
            {
                bindings.UnsubscribeFromGameplayInputs(mode, handler);
            }

            _drumKits.Clear();
        }

        private void ListenToDrums(YargPlayer player)
        {
            if (player.Bindings is null || !PlayerCalibration.HasOwnOffset(player.Profile))
            {
                return;
            }

            // Pads send how hard they were hit, and 0 when they are let go
            GameInputProcessed handler = (ref GameInput input) =>
            {
                if (input.Axis > 0)
                {
                    OnPress(player, input.Time);
                }
            };

            var mode = player.Profile.GameMode;
            player.Bindings.SubscribeToGameplayInputs(mode, handler);
            _drumKits.Add((player.Bindings, mode, handler));
        }

        private void SetConfirmNavigation()
        {
            SetNavigation(new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm", () => StartAudioMode()),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", () => BackButton()),
            }, true));
        }

        private void SetBackNavigation()
        {
            SetNavigation(new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", () => BackButton()),
            }, true));
        }

        private void SetEmptyNavigation()
        {
            SetNavigation(NavigationScheme.Empty);
        }

        private void SetNavigation(NavigationScheme scheme)
        {
            ClearNavigation();
            Navigator.Instance.PushScheme(scheme);
            _hasNavigationScheme = true;
        }

        private void ClearNavigation()
        {
            if (!_hasNavigationScheme || Navigator.Instance == null)
            {
                return;
            }

            Navigator.Instance.PopScheme();
            _hasNavigationScheme = false;
        }

        private void CalculateAudioLatency()
        {
            // Drop all discrepancies
            for (int i = _calibrationTimes.Count - 1; i > 1; i--)
            {
                if (Math.Abs(_calibrationTimes[i] - (_calibrationTimes[i - 1] + SECONDS_PER_BEAT)) > DROP_THRESH)
                {
                    _calibrationTimes.RemoveAt(i);
                }
            }

            // If there isn't enough data, RIP
            if (_calibrationTimes.Count <= 8)
            {
                _audioCalibrateText.color = Color.red;
                _audioCalibrateText.text = Localize.Key("Menu.Calibrator.NotEnoughData");
                return;
            }

            // Get the deviations
            var diffs = new List<double>();
            for (int i = 0; i < _calibrationTimes.Count; i++)
            {
                // Our goal is to get as close to 0 as possible
                double diff = Math.Abs(_calibrationTimes[i] - SECONDS_PER_BEAT * i);

                // Look forwards
                for (int j = 1;; j++)
                {
                    double newDiff = Math.Abs(_calibrationTimes[i] - SECONDS_PER_BEAT * (i + j));
                    if (newDiff < diff)
                    {
                        diff = newDiff;
                    }
                    else
                    {
                        break;
                    }
                }

                // Look backwards
                for (int j = 1;; j++)
                {
                    double newDiff = Math.Abs(_calibrationTimes[i] - SECONDS_PER_BEAT * (i - j));
                    if (newDiff < diff)
                    {
                        diff = newDiff;
                    }
                    else
                    {
                        break;
                    }
                }

                diffs.Add(diff);
            }

            // Get the median
            diffs.Sort();
            int mid = diffs.Count / 2;
            double median = diffs.Count % 2 != 0 ? diffs[mid] : (diffs[mid] + diffs[mid - 1]) / 2f;

            // Set calibration
            int calibration = (int)Math.Round(median * 1000);
            if (SettingsManager.Settings.AccountForHardwareLatency.Value)
                calibration -= GlobalAudioHandler.PlaybackLatency;
            calibration = PlayerCalibration.SetLatency(_player?.Profile, calibration);
            PlayerContainer.SaveProfiles(false);

            // Set text
            _audioCalibrateText.color = Color.green;
            _audioCalibrateText.text =
                (PlayerCalibration.HasOwnOffset(_player?.Profile)
                    ? $"Drum calibration of {_player.Profile.Name} set to {calibration}ms!\nOther instruments stay as they are.\n"
                    : $"Calibration set to {calibration}ms!\n") +
                "Press back to exit.";
        }

        private IEnumerator AudioCalibrateCoroutine()
        {
            _audioCalibrateText.color = Color.white;
            _audioCalibrateText.text = "1";

            yield return new WaitUntil(() => _mixer.GetPosition() >= SECONDS_PER_BEAT * 1f);
            _audioCalibrateText.color = Color.white;
            _audioCalibrateText.text = "2";

            yield return new WaitUntil(() => _mixer.GetPosition() >= SECONDS_PER_BEAT * 2f);
            _audioCalibrateText.color = Color.white;
            _audioCalibrateText.text = "3";

            yield return new WaitUntil(() => _mixer.GetPosition() >= SECONDS_PER_BEAT * 3f);
            _audioCalibrateText.color = Color.white;
            _audioCalibrateText.text = "4";
        }

        public void StartAudioMode()
        {
            _state = State.AudioWaiting;
            UpdateForState();
        }

        public void BackButton()
        {
            if (_state == State.Starting)
            {
                GlobalVariables.Instance.LoadScene(SceneIndex.Menu);
            }
            else
            {
                _state = State.Starting;
                UpdateForState();
            }
        }

        private void OnAudioEnd()
        {
            _state = State.AudioDone;
            UpdateForState();
        }
    }
}
