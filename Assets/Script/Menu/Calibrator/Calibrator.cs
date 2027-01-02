using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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

    /// <summary>
    /// QoL fork: the calibrator sets one number at a time, and the player chooses which. The list on its first screen
    /// shows every number there is: the sound (Audio Calibration, for everybody), then each connected control with
    /// its own number (Input Calibration, on top of the sound). The chosen row is the only number the tap test
    /// changes; the rule is in <see cref="CalibrationRules"/> and <see cref="PlayerCalibration"/>.
    /// The whole screen is the scene's one text and the help bar, so the scene is stock.
    /// </summary>
    public class Calibrator : MonoBehaviour
    {
        private const float SECONDS_PER_BEAT = 1f / 80f * 60f;

        // Without a first tap the calibrator goes back to the list by itself: while it listens, any button is a tap,
        // so there is no Back button
        private const float WAIT_FOR_TAP_SECONDS = 20f;

        private const float LIST_FONT_SIZE = 34f;
        private const float MESSAGE_FONT_SIZE = 44f;
        private const string DIM = "<color=#FFFFFF80>";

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

        // The list: the sound (null) first, then every connected control
        private readonly List<YargPlayer> _rows = new();
        private int _selected;
        private string _notice;

        // Who is tapping. A keyboard nobody plays on has no player, hence the flag.
        private YargPlayer _player;
        private bool _hasTapper;

        // Buttons are listened to one by one, so that a whammy bar or a touch strip is not taken for a tap
        private readonly List<(ControlBinding Binding, GameInputProcessed Handler)> _buttons = new();
#nullable enable
        private StemMixer? _mixer;
        private double _time;
#nullable disable

        private bool _wasWhammyEnabled;
        private bool _hasNavigationScheme;
        private float _beatFontSize;
        private float _waitingSince;

        private YargPlayer SelectedPlayer => _rows[_selected];
        private CalibrationTarget Target => SelectedPlayer is null ? CalibrationTarget.Sound : CalibrationTarget.Control;

        private void Awake()
        {
            _wasWhammyEnabled = SettingsManager.Settings.UseWhammyFx.Value;
            _beatFontSize = _audioCalibrateText.fontSize;
        }

        private void Start()
        {
            PlayerContainer.PlayerAdded += OnPlayersChanged;
            PlayerContainer.PlayerRemoved += OnPlayersChanged;
            UpdateForState();
        }

        private void OnDestroy()
        {
            PlayerContainer.PlayerAdded -= OnPlayersChanged;
            PlayerContainer.PlayerRemoved -= OnPlayersChanged;
            StopListening();
            ClearNavigation();
            _mixer?.Dispose();

            // The test switches whammy off; give it back when the scene goes away in the middle of one
            SettingsManager.Settings.UseWhammyFx.Value = _wasWhammyEnabled;
        }

        private void OnMenuInput(YargPlayer player, ref GameInput input)
        {
            // Only detect button downs
            if (!input.Button) return;

            OnPress(player, input.Time);
        }

        private void OnPress(YargPlayer player, double time)
        {
            // The sound can be measured on anything, also on a keyboard nobody plays on. A control only on itself.
            if (SelectedPlayer is not null && SelectedPlayer != player) return;

            switch (_state)
            {
                case State.AudioWaiting:
                    _state = State.Audio;
                    UpdateForState();
                    break;
                case State.Audio:
                    // The tap that started the ticks comes in a second time when its button has both a menu and a
                    // game binding; it was made before the first tick
                    if (time < _time) return;

                    // Only allow inputs from one player at a time: whoever taps first is the one that is measured
                    if (!_hasTapper)
                    {
                        _hasTapper = true;
                        _player = player;
                    }
                    else if (_player != player)
                    {
                        return;
                    }

                    ShowBeat(Localize.Key("Menu.Calibrator.Detected"), Color.green);

                    // One tap can come in as several presses (a fret and the strum, the menu and the game binding
                    // of one button): CalibrationRules merges them
                    _calibrationTimes.Add(time - _time);
                    break;
            }
        }

        private void Update()
        {
            switch (_state)
            {
                case State.AudioWaiting:
                    if (Time.unscaledTime - _waitingSince > WAIT_FOR_TAP_SECONDS)
                    {
                        _notice = SelectedPlayer is null
                            ? Localize.Key("Menu.Calibrator.NothingHeardSound")
                            : Localize.KeyFormat("Menu.Calibrator.NothingHeard", SelectedPlayer.Profile.Name);
                        _state = State.Starting;
                        UpdateForState();
                    }
                    break;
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

            // The scene's one button ("Calibrate Audio") has made way for the list
            _startingStateContainer.SetActive(false);
            _audioCalibrateContainer.SetActive(true);

            switch (_state)
            {
                case State.Starting:
                    StopListening();
                    BuildRows();
                    ShowList();
                    SetListNavigation();
                    break;
                case State.AudioWaiting:
                    _player = null;
                    _hasTapper = false;
                    _waitingSince = Time.unscaledTime;

                    ShowMessage(Color.white,
                        (SelectedPlayer is null
                            ? Localize.Key("Menu.Calibrator.WaitSound")
                            : Localize.KeyFormat("Menu.Calibrator.WaitControl", SelectedPlayer.Profile.Name)) +
                        $"\n<size=60%>{DIM}{Localize.KeyFormat("Menu.Calibrator.WaitBack", (int) WAIT_FOR_TAP_SECONDS)}</color></size>");
                    SetEmptyNavigation();
                    StartCoroutine(EnableInputAfterDelay());
                    break;
                case State.Audio:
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

                    CalculateAudioLatency();
                    SetBackNavigation();
                    StopListening();
                    break;
            }
        }

        #region The list

        private void BuildRows()
        {
            var selected = _rows.Count > 0 ? SelectedPlayer : null;

            _rows.Clear();
            _rows.Add(null);
            _rows.AddRange(PlayerContainer.Players.Where(player => !player.Profile.IsBot));

            _selected = Mathf.Max(0, _rows.IndexOf(selected));
        }

        private void OnPlayersChanged(YargPlayer _)
        {
            if (_state == State.Starting)
            {
                BuildRows();
                ShowList();
            }
        }

        private void MoveSelection(int by)
        {
            _selected = (_selected + by + _rows.Count) % _rows.Count;
            _notice = null;
            ShowList();
        }

        private void ShowList()
        {
            var text = new StringBuilder();
            text.Append("<b>").Append(Localize.Key("Menu.Calibrator.Question")).Append("</b>\n\n");

            for (int i = 0; i < _rows.Count; i++)
            {
                var profile = _rows[i]?.Profile;
                string row = profile is null
                    ? Localize.KeyFormat("Menu.Calibrator.SoundRow", PlayerCalibration.Sound)
                    : Localize.KeyFormat("Menu.Calibrator.ControlRow", profile.Name, profile.GameMode.ToLocalizedName(),
                        CalibrationRules.Signed(PlayerCalibration.Own(profile)));

                text.Append(i == _selected ? $"<b>»  {row}  «</b>\n" : $"{DIM}{row}</color>\n");
            }

            // What the chosen row does, in the place where a wrong choice is still free
            var chosen = SelectedPlayer?.Profile;
            text.Append('\n').Append(
                chosen is null                       ? Localize.Key("Menu.Calibrator.SoundHelp")
                : chosen.GameMode is GameMode.Vocals ? Localize.KeyFormat("Menu.Calibrator.MicrophoneHelp", chosen.Name)
                                                       : Localize.KeyFormat("Menu.Calibrator.ControlHelp", chosen.Name));

            text.Append("\n\n<size=80%>").Append(DIM)
                .Append(Localize.KeyFormat("Menu.Calibrator.Picture", PlayerCalibration.Picture));

            // No number stays out of sight: a control that is switched off keeps its own
            var away = PlayerContainer.Profiles
                .Where(profile => !profile.IsBot && PlayerCalibration.HasOwnNumber(profile) &&
                    _rows.All(row => row?.Profile != profile))
                .Select(profile => $"{profile.Name} {CalibrationRules.Signed(PlayerCalibration.Own(profile))} ms")
                .ToList();
            if (away.Count > 0)
            {
                text.Append('\n').Append(Localize.KeyFormat("Menu.Calibrator.NotConnected", string.Join(", ", away)));
            }

            text.Append("</color></size>");

            if (!string.IsNullOrEmpty(_notice))
            {
                text.Append("\n\n<color=#FFD54A>").Append(_notice).Append("</color>");
            }

            _audioCalibrateText.fontSize = LIST_FONT_SIZE;
            _audioCalibrateText.color = Color.white;
            _audioCalibrateText.text = text.ToString();
        }

        #endregion

        private void ShowMessage(Color color, string text)
        {
            _audioCalibrateText.fontSize = MESSAGE_FONT_SIZE;
            _audioCalibrateText.color = color;
            _audioCalibrateText.text = text;
        }

        /// <summary>
        /// The big count or "Detected" of the test itself, with who is being listened to under it.
        /// </summary>
        private void ShowBeat(string beat, Color color)
        {
            _audioCalibrateText.fontSize = _beatFontSize;
            _audioCalibrateText.color = color;
            _audioCalibrateText.text = _hasTapper || SelectedPlayer is not null
                ? $"{beat}\n<size=40%>{Localize.KeyFormat("Menu.Calibrator.ListeningTo", TapperName(_hasTapper ? _player : SelectedPlayer))}</size>"
                : beat;
        }

        private static string TapperName(YargPlayer player)
        {
            return player is null ? Localize.Key("Menu.Calibrator.NoControl") : player.Profile.Name;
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
            foreach (var player in PlayerContainer.Players)
            {
                ListenToButtons(player);
            }
        }

        private void StopListening()
        {
            InputManager.MenuInput -= OnMenuInput;
            foreach (var (binding, handler) in _buttons)
            {
                binding.InputProcessed -= handler;
            }

            _buttons.Clear();
        }

        /// <summary>
        /// Frets, keys and pads are often not bound to any menu action (a MIDI kit has none), so every control is
        /// listened to on the buttons it plays with as well.
        /// </summary>
        private void ListenToButtons(YargPlayer player)
        {
            if (player.Bindings is null || player.Profile.IsBot)
            {
                return;
            }

            foreach (var binding in player.Bindings[player.Profile.GameMode])
            {
                GameInputProcessed handler;
                if (binding is DrumPadButtonBinding)
                {
                    // Pads send how hard they were hit, and 0 when they are let go
                    handler = (ref GameInput input) =>
                    {
                        if (input.Axis > 0)
                        {
                            OnPress(player, input.Time);
                        }
                    };
                }
                else if (binding is ButtonBinding)
                {
                    handler = (ref GameInput input) =>
                    {
                        if (input.Button)
                        {
                            OnPress(player, input.Time);
                        }
                    };
                }
                else
                {
                    // A whammy bar, a touch strip, the fret number of a Pro Guitar string: not taps
                    continue;
                }

                binding.InputProcessed += handler;
                _buttons.Add((binding, handler));
            }
        }

        private void SetListNavigation()
        {
            SetNavigation(new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Start", () => StartAudioMode()),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", () => BackButton()),
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Up", () => MoveSelection(-1)),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Down", () => MoveSelection(1)),
            }, true));
        }

        private void SetBackNavigation()
        {
            // Green as well: whoever just tapped on a kit may have no Red at hand
            SetNavigation(new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Continue", () => BackButton()),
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
            // If there isn't enough data, RIP
            int? latency = CalibrationRules.TapLatencyMs(_calibrationTimes, SECONDS_PER_BEAT, out int taps);
            if (latency is null)
            {
                ShowMessage(Color.red, Localize.Key("Menu.Calibrator.NotEnoughData"));
                return;
            }

            // Set calibration
            int calibration = latency.Value;
            if (SettingsManager.Settings.AccountForHardwareLatency.Value)
                calibration -= GlobalAudioHandler.PlaybackLatency;

            // The buttons of a microphone's control say nothing about the microphone: they are a device of their own
            var profile = _player?.Profile;
            if (profile is { GameMode: GameMode.Vocals })
            {
                profile = null;
            }

            int soundBefore = PlayerCalibration.Sound;
            int ownBefore = PlayerCalibration.Own(profile);
            var (sound, own) = PlayerCalibration.SetFromTapTest(Target, profile, calibration);

            SettingsManager.SaveSettings();
            PlayerContainer.SaveProfiles(false);

            // Set text
            string result;
            if (Target == CalibrationTarget.Control)
            {
                result = Localize.KeyFormat("Menu.Calibrator.ResultControl", profile.Name,
                    CalibrationRules.Signed(own), CalibrationRules.Signed(ownBefore), sound);
            }
            else if (profile is not null)
            {
                result = Localize.KeyFormat("Menu.Calibrator.ResultSound", sound, soundBefore, profile.Name,
                    CalibrationRules.Signed(own));
            }
            else
            {
                result = Localize.KeyFormat("Menu.Calibrator.ResultSoundNoControl", sound, soundBefore);
            }

            ShowMessage(Color.green,
                $"{result}\n<size=60%>{DIM}{Localize.KeyFormat("Menu.Calibrator.Taps", taps)}</color></size>");
        }

        private IEnumerator AudioCalibrateCoroutine()
        {
            ShowBeat("1", Color.white);

            yield return new WaitUntil(() => _mixer.GetPosition() >= SECONDS_PER_BEAT * 1f);
            ShowBeat("2", Color.white);

            yield return new WaitUntil(() => _mixer.GetPosition() >= SECONDS_PER_BEAT * 2f);
            ShowBeat("3", Color.white);

            yield return new WaitUntil(() => _mixer.GetPosition() >= SECONDS_PER_BEAT * 3f);
            ShowBeat("4", Color.white);
        }

        /// <summary>
        /// Starts the tap test for the chosen row.
        /// </summary>
        public void StartAudioMode()
        {
            if (_state != State.Starting)
            {
                return;
            }

            if (SelectedPlayer is { Profile: { GameMode: GameMode.Vocals } })
            {
                // Nothing to tap on; the list says what to do instead
                return;
            }

            _notice = null;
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
