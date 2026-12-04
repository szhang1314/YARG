using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Input;
using YARG.Localization;
using YARG.Menu.Navigation;
using YARG.Menu.QolKit;
using YARG.Player;

namespace YARG.Menu.PitchPractice
{
    /// <summary>
    /// Pitch practice: sing target pitches and learn to stay inside the vocal scoring band.
    /// Built entirely in code as an overlay canvas on top of the menu scene, so no scene or prefab is touched.
    /// Mic input comes from the profile's bound <see cref="MicDevice"/> through the same
    /// <see cref="MicInputContext"/> that <c>VocalsPlayer</c> uses in a song, and the band and credit come from
    /// the profile's engine preset with the rule of <c>YargVocalsEngine</c>.
    /// </summary>
    public class PitchPracticeMenu : MonoBehaviour
    {
        private enum State
        {
            Setup,
            Practice,
            Summary,
        }

        private enum Phase
        {
            Listen,
            Sing,
            Cleared,
        }

        private const string KEY = "Menu.PitchPractice.";

        private const float TONE_SECONDS = 1.0f;

        // Mic frames are ignored this long after the tone ends, so the speaker's own tail (and the audio output
        // latency) can't be picked up by the mic and counted as singing.
        private const float TONE_TAIL_SECONDS = 0.3f;

        private const float CLEARED_SECONDS = 0.7f;

        // A frame older than this means the mic stopped hearing a voice (frames arrive every 40 ms while singing)
        private const float LIVE_TIMEOUT = 0.15f;

        /// <summary>Each mic frame covers one engine update, exactly as the engine credits it.</summary>
        private const float FRAME_SECONDS = 1f / MicDevice.UPDATES_PER_SECOND;

        // Menu palette (skinned): selection = the navigation yellow, secondary text = dim
        private static Color SelectedColor => QolColors.Highlight;
        private static Color DimTextColor => QolColors.Dim;
        private static Color TextColor => QolColors.Text;

        private static PitchPracticeMenu _instance;

        // Choices are remembered for the rest of the session
        private static Guid _lastProfileId;
        private static int _difficultyIndex = -1;
        private static PitchExerciseType _exercise = PitchExerciseType.RandomNotes;
        private static int _rangeIndex = 1;
        private static int _root = 60;
        private static int _intervalIndex = 6;
        private static int _countIndex = 1;
        private static int _holdIndex = 1;
        private static bool _referenceTone = true;

        public static bool IsOpen => _instance != null;

        private RectTransform _canvasRoot;
        private QolHeader _header;
        /// <summary>What Red does on the current screen (the header's back button does the same).</summary>
        private Action _back;
        private RectTransform _screen;
        private State _state;
        private bool _schemePushed;

        private readonly PitchPracticeTone _tone = new();
        private readonly System.Random _random = new();

        // Setup
        private List<YargPlayer> _singers = new();
        private int _singerIndex;
        private readonly List<SetupRow> _rows = new();
        private int _selectedRow;
        private TextMeshProUGUI _setupMessage;

        // Practice
        private YargPlayer _player;
        private MicInputContext _mic;
        private Difficulty _difficulty;
        private float _window;
        private float _windowPerfect;
        private float _holdSeconds;
        private bool _toneEnabled;
        private List<int> _targets;
        private int _noteIndex;
        private Phase _phase;
        private float _phaseEnd;
        private float _ignoreMicUntil;
        private float _noteProgress;
        private float _lastFrameTime = float.NegativeInfinity;
        private float _lastSigned;
        private float _lastCredit;

        private PitchPracticeLane _lane;
        private TextMeshProUGUI _noteCounterText;
        private TextMeshProUGUI _targetText;
        private TextMeshProUGUI _statusText;
        private TextMeshProUGUI _centsText;
        private TextMeshProUGUI _zoneText;
        private TextMeshProUGUI _holdText;
        private RectTransform _holdFill;

        // Session stats
        private int _cleared;
        private int _skipped;
        private int _attempted;
        private int _voicedFrames;
        private double _sumAbsCents;
        private float _fullSeconds;
        private float _partialSeconds;
        private float _outSeconds;
        private float _sessionStart;

        private class SetupRow
        {
            public string LabelKey;
            public Func<string> Value;
            public Action<int> Change;
            public Func<bool> Visible = () => true;
            public bool IsStart;

            public RectTransform Rect;
            public Image Highlight;
            public TextMeshProUGUI Label;
            public TextMeshProUGUI ValueText;
            public GameObject Arrows;
        }

        #region Open / close

        public static void Open()
        {
            if (_instance != null)
            {
                return;
            }

            // Hide the menu below (this also pops its navigation scheme), like a pushed menu would
            MenuManager.Instance.DisableCurrentMenu();

            // A kit screen (stock canvas and scaler, stock header; the persistent help bar sorts above it).
            // Not a MenuObject: it overlays the disabled menu below and closes itself.
            var screen = QolScreen.Create("Pitch Practice", null);
            var menu = screen.gameObject.AddComponent<PitchPracticeMenu>();
            menu._canvasRoot = screen.Body;
            menu._header = screen.Header;
            menu._header.SetTitle(Localize.Key(KEY + "Title"));
            menu._header.Back = () => menu._back?.Invoke();
            screen.gameObject.SetActive(true);
            _instance = menu;
        }

        private void Start()
        {
            ShowSetup();
        }

        private void Close()
        {
            Cleanup();
            Destroy(gameObject);

            if (MenuManager.Instance != null)
            {
                MenuManager.Instance.ReactivateCurrentMenu();
            }
        }

        private void OnDestroy()
        {
            Cleanup();
            if (_instance == this)
            {
                _instance = null;
            }
        }

        /// <summary>Releases the mic and the tone and removes our navigation scheme. Safe to call twice.</summary>
        private void Cleanup()
        {
            StopMic();
            _tone.Dispose();

            if (_schemePushed)
            {
                _schemePushed = false;
                if (Navigator.Instance != null)
                {
                    Navigator.Instance.PopScheme();
                }
            }
        }

        private void SetScheme(List<NavigationScheme.Entry> entries)
        {
            if (_schemePushed)
            {
                Navigator.Instance.PopScheme();
            }

            Navigator.Instance.PushScheme(new NavigationScheme(entries, false));
            _schemePushed = true;
        }

        private void NewScreen(string name)
        {
            if (_screen != null)
            {
                Destroy(_screen.gameObject);
            }

            _screen = PitchPracticeLane.NewRect(name, _canvasRoot);
            PitchPracticeLane.Stretch(_screen);

            // The stock list panel art behind the content (the title is in the stock header above)
            var background = QolPanel.ListBackground("Background", _screen);
            background.SetAsFirstSibling();
            var blocker = background.gameObject.AddComponent<Image>();
            blocker.color = Color.clear;
            blocker.raycastTarget = true;
        }

        #endregion

        #region Setup

        private void ShowSetup()
        {
            StopMic();
            _tone.Stop();
            _state = State.Setup;
            NewScreen("Setup");

            _singers = PlayerContainer.Players.Where(p => p.Bindings.Microphone != null).ToList();
            _singerIndex = Math.Max(0, _singers.FindIndex(p => p.Profile.Id == _lastProfileId));

            if (_difficultyIndex < 0)
            {
                var profileDifficulty = _singers.Count > 0 ? _singers[_singerIndex].Profile.CurrentDifficulty
                    : Difficulty.Expert;
                _difficultyIndex = Array.IndexOf(PitchPracticeExercise.Difficulties, profileDifficulty);
                if (_difficultyIndex < 0)
                {
                    _difficultyIndex = profileDifficulty < Difficulty.Easy ? 0
                        : PitchPracticeExercise.Difficulties.Length - 1;
                }
            }

            BuildRows();

            _setupMessage = AddText(_screen, string.Empty, 26f, DimTextColor, TextAlignmentOptions.Top);
            _setupMessage.textWrappingMode = TextWrappingModes.Normal;
            Anchor(_setupMessage.rectTransform, 0.2f, 0.02f, 0.8f, 0.16f);

            _selectedRow = 0;
            RefreshSetup();

            _back = Close;
            SetScheme(new()
            {
                new(MenuAction.Up, "Menu.Common.Up", ctx => MoveSelection(-1)),
                new(MenuAction.Down, "Menu.Common.Down", ctx => MoveSelection(1)),
                new(MenuAction.Left, "Menu.Common.Left", ctx => ChangeSelected(-1)),
                new(MenuAction.Right, "Menu.Common.Right", ctx => ChangeSelected(1)),
                new(MenuAction.Green, "Menu.Common.Start", StartSession),
                new(MenuAction.Red, "Menu.Common.Back", Close),
            });
        }

        private void BuildRows()
        {
            _rows.Clear();

            _rows.Add(new SetupRow
            {
                LabelKey = "Singer",
                Value = () => _singers.Count == 0
                    ? Localize.Key(KEY + "NoSinger")
                    : $"{_singers[_singerIndex].Profile.Name}  <size=70%><alpha=#99>({_singers[_singerIndex].Bindings.Microphone.DisplayName})",
                Change = d => _singerIndex = Wrap(_singerIndex + d, Math.Max(1, _singers.Count)),
            });
            _rows.Add(new SetupRow
            {
                LabelKey = "Difficulty",
                Value = DifficultyText,
                Change = d => _difficultyIndex = Wrap(_difficultyIndex + d, PitchPracticeExercise.Difficulties.Length),
            });
            _rows.Add(new SetupRow
            {
                LabelKey = "Exercise",
                Value = () => Localize.Key(KEY + "Exercises." + _exercise),
                Change = d => _exercise = (PitchExerciseType) Wrap((int) _exercise + d, 3),
            });
            _rows.Add(new SetupRow
            {
                LabelKey = "Range",
                Value = () => Localize.Key(KEY + "Ranges." + PitchPracticeExercise.RandomRanges[_rangeIndex].Key),
                Change = d => _rangeIndex = Wrap(_rangeIndex + d, PitchPracticeExercise.RandomRanges.Length),
                Visible = () => _exercise == PitchExerciseType.RandomNotes,
            });
            _rows.Add(new SetupRow
            {
                LabelKey = "Root",
                Value = () => PitchPracticeExercise.NoteName(_root),
                Change = d => _root = Mathf.Clamp(_root + d, PitchPracticeExercise.MIN_ROOT, PitchPracticeExercise.MAX_ROOT),
                Visible = () => _exercise != PitchExerciseType.RandomNotes,
            });
            _rows.Add(new SetupRow
            {
                LabelKey = "Interval",
                Value = () => Localize.Key(KEY + "IntervalNames." +
                    PitchPracticeExercise.Intervals[_intervalIndex].Key),
                Change = d => _intervalIndex = Wrap(_intervalIndex + d, PitchPracticeExercise.Intervals.Length),
                Visible = () => _exercise == PitchExerciseType.Intervals,
            });
            _rows.Add(new SetupRow
            {
                LabelKey = "Notes",
                Value = () => PitchPracticeExercise.NoteCounts[_countIndex].ToString(),
                Change = d => _countIndex = Wrap(_countIndex + d, PitchPracticeExercise.NoteCounts.Length),
                Visible = () => _exercise != PitchExerciseType.ScaleWalk,
            });
            _rows.Add(new SetupRow
            {
                LabelKey = "HoldTime",
                Value = () => string.Format(Localize.Key(KEY + "Seconds"),
                    PitchPracticeExercise.HoldSeconds[_holdIndex]),
                Change = d => _holdIndex = Wrap(_holdIndex + d, PitchPracticeExercise.HoldSeconds.Length),
            });
            _rows.Add(new SetupRow
            {
                LabelKey = "ReferenceTone",
                Value = () => Localize.Key(_referenceTone ? "Menu.Common.On" : "Menu.Common.Off"),
                Change = _ => _referenceTone = !_referenceTone,
            });
            _rows.Add(new SetupRow
            {
                LabelKey = "Start",
                Value = () => string.Empty,
                Change = _ => { },
                IsStart = true,
            });

            for (int i = 0; i < _rows.Count; i++)
            {
                CreateRowObjects(_rows[i], i);
            }
        }

        private void CreateRowObjects(SetupRow row, int index)
        {
            row.Rect = PitchPracticeLane.NewRect("Row " + row.LabelKey, _screen);
            row.Rect.anchorMin = row.Rect.anchorMax = new Vector2(0.5f, 1f);
            row.Rect.pivot = new Vector2(0.5f, 0.5f);
            row.Rect.sizeDelta = new Vector2(1100f, 58f);

            row.Highlight = PitchPracticeLane.AddImage("Highlight", row.Rect, new Color(1f, 1f, 1f, 0f), stretch: true);
            row.Highlight.raycastTarget = true;
            var rowButton = row.Highlight.gameObject.AddComponent<Button>();
            rowButton.transition = Selectable.Transition.None;
            rowButton.onClick.AddListener(() =>
            {
                _selectedRow = index;
                if (row.IsStart)
                {
                    StartSession();
                }
                else
                {
                    RefreshSetup();
                }
            });

            if (row.IsStart)
            {
                row.Label = AddText(row.Rect, Localize.Key("Menu.Common.Start"), 36f, TextColor,
                    TextAlignmentOptions.Center, FontStyles.Bold);
                PitchPracticeLane.Stretch(row.Label.rectTransform);
                return;
            }

            row.Label = AddText(row.Rect, Localize.Key(KEY + "Rows." + row.LabelKey), 30f, TextColor,
                TextAlignmentOptions.MidlineLeft);
            Anchor(row.Label.rectTransform, 0.03f, 0f, 0.4f, 1f);

            row.ValueText = AddText(row.Rect, string.Empty, 30f, TextColor, TextAlignmentOptions.Center);
            Anchor(row.ValueText.rectTransform, 0.45f, 0f, 0.92f, 1f);

            row.Arrows = new GameObject("Arrows", typeof(RectTransform));
            var arrows = (RectTransform) row.Arrows.transform;
            arrows.SetParent(row.Rect, false);
            PitchPracticeLane.Stretch(arrows);
            AddArrowButton(arrows, "<", 0.4f, () => { _selectedRow = index; ChangeSelected(-1); });
            AddArrowButton(arrows, ">", 0.92f, () => { _selectedRow = index; ChangeSelected(1); });
        }

        private void AddArrowButton(RectTransform parent, string text, float anchorX, Action onClick)
        {
            var label = AddText(parent, text, 34f, TextColor, TextAlignmentOptions.Center, FontStyles.Bold);
            Anchor(label.rectTransform, anchorX, 0f, anchorX + 0.05f, 1f);
            label.raycastTarget = true;
            var button = label.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => onClick());
        }

        private string DifficultyText()
        {
            var difficulty = PitchPracticeExercise.Difficulties[_difficultyIndex];
            if (_singers.Count == 0)
            {
                return difficulty.ToLocalizedName();
            }

            var (window, perfect) = PitchPracticeExercise.GetPitchWindow(_singers[_singerIndex].EnginePreset, difficulty);
            return string.Format(Localize.Key(KEY + "DifficultyWindow"), difficulty.ToLocalizedName(), window, perfect);
        }

        private void MoveSelection(int direction)
        {
            if (_state != State.Setup)
            {
                return;
            }

            int index = _selectedRow;
            for (int i = 0; i < _rows.Count; i++)
            {
                index = Wrap(index + direction, _rows.Count);
                if (_rows[index].Visible())
                {
                    break;
                }
            }

            _selectedRow = index;
            RefreshSetup();
        }

        private void ChangeSelected(int direction)
        {
            if (_state != State.Setup)
            {
                return;
            }

            _rows[_selectedRow].Change(direction);
            RefreshSetup();
        }

        private void RefreshSetup()
        {
            if (!_rows[_selectedRow].Visible())
            {
                _selectedRow = 0;
            }

            const float firstRowY = -80f; // below the stock header (the body starts under it)
            const float rowSpacing = 66f;

            float y = firstRowY;
            for (int i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                bool visible = row.Visible();
                row.Rect.gameObject.SetActive(visible);
                if (!visible)
                {
                    continue;
                }

                if (row.IsStart)
                {
                    y -= rowSpacing * 0.4f;
                }

                row.Rect.anchoredPosition = new Vector2(0f, y);
                y -= rowSpacing;

                bool selected = i == _selectedRow;
                row.Highlight.color = selected ? QolColors.Faint(0.08f) : Color.clear;
                row.Label.color = selected ? SelectedColor : TextColor;
                if (row.ValueText != null)
                {
                    row.ValueText.text = row.Value();
                    row.ValueText.color = selected ? SelectedColor : TextColor;
                }
            }

            string message = _singers.Count == 0
                ? Localize.Key(KEY + "NoMicrophone")
                : Localize.Key(KEY + "Descriptions." + _exercise) + "\n" + Localize.Key(KEY + "OctaveNote");
            _setupMessage.text = message;
        }

        #endregion

        #region Practice

        private void StartSession()
        {
            if (_state == State.Practice)
            {
                return;
            }

            if (_singers.Count == 0)
            {
                if (_state == State.Setup)
                {
                    _setupMessage.text = Localize.Key(KEY + "NoMicrophone");
                }
                return;
            }

            _player = _singers[Mathf.Clamp(_singerIndex, 0, _singers.Count - 1)];
            if (_player.Bindings.Microphone == null)
            {
                ShowSetup();
                return;
            }

            _lastProfileId = _player.Profile.Id;
            _difficulty = PitchPracticeExercise.Difficulties[_difficultyIndex];
            (_window, _windowPerfect) = PitchPracticeExercise.GetPitchWindow(_player.EnginePreset, _difficulty);
            _holdSeconds = PitchPracticeExercise.HoldSeconds[_holdIndex];
            _toneEnabled = _referenceTone;
            _targets = PitchPracticeExercise.BuildTargets(_exercise, _rangeIndex, _root, _intervalIndex,
                PitchPracticeExercise.NoteCounts[_countIndex], _random);

            _cleared = 0;
            _skipped = 0;
            _attempted = 0;
            _voicedFrames = 0;
            _sumAbsCents = 0;
            _fullSeconds = 0f;
            _partialSeconds = 0f;
            _outSeconds = 0f;
            _sessionStart = Time.unscaledTime;

            _state = State.Practice;
            BuildPracticeScreen();

            // The same input path a song uses: MicInputContext starts the device's pitch output queue
            _mic = new MicInputContext(_player.Bindings.Microphone, null);
            _mic.Start();

            _back = ShowSummary;
            SetScheme(new()
            {
                new(MenuAction.Yellow, KEY + "Actions.ReplayTone", ReplayTone),
                new(MenuAction.Blue, KEY + "Actions.Skip", SkipNote),
                new(MenuAction.Red, KEY + "Actions.End", ShowSummary),
            });

            BeginNote(0);
        }

        private void BuildPracticeScreen()
        {
            NewScreen("Practice");

            var laneArea = PitchPracticeLane.NewRect("Lane Area", _screen);
            Anchor(laneArea, 0.05f, 0.12f, 0.6f, 0.86f);
            _lane = PitchPracticeLane.Create(laneArea);
            PitchPracticeLane.Stretch((RectTransform) _lane.transform);

            var info = PitchPracticeLane.NewRect("Info", _screen);
            Anchor(info, 0.63f, 0.12f, 0.95f, 0.86f);

            _noteCounterText = AddText(info, string.Empty, 32f, DimTextColor, TextAlignmentOptions.Center);
            Anchor(_noteCounterText.rectTransform, 0f, 0.9f, 1f, 1f);

            _targetText = AddText(info, string.Empty, 110f, TextColor, TextAlignmentOptions.Center, FontStyles.Bold);
            Anchor(_targetText.rectTransform, 0f, 0.7f, 1f, 0.9f);

            _statusText = AddText(info, string.Empty, 38f, TextColor, TextAlignmentOptions.Center);
            Anchor(_statusText.rectTransform, 0f, 0.62f, 1f, 0.7f);

            _centsText = AddText(info, string.Empty, 90f, TextColor, TextAlignmentOptions.Center, FontStyles.Bold);
            Anchor(_centsText.rectTransform, 0f, 0.44f, 1f, 0.62f);

            _zoneText = AddText(info, string.Empty, 36f, TextColor, TextAlignmentOptions.Center);
            Anchor(_zoneText.rectTransform, 0f, 0.36f, 1f, 0.44f);

            var holdBack = PitchPracticeLane.AddImage("Hold Bar", info, QolColors.Faint());
            Anchor(holdBack.rectTransform, 0.1f, 0.27f, 0.9f, 0.31f);
            var fill = PitchPracticeLane.AddImage("Hold Fill", holdBack.rectTransform, PitchPracticeLane.FullColor);
            _holdFill = fill.rectTransform;
            Anchor(_holdFill, 0f, 0f, 0f, 1f);

            _holdText = AddText(info, string.Empty, 28f, DimTextColor, TextAlignmentOptions.Center);
            Anchor(_holdText.rectTransform, 0f, 0.2f, 1f, 0.27f);

            var windowText = AddText(info, string.Format(Localize.Key(KEY + "WindowInfo"),
                    _difficulty.ToLocalizedName(), _window, _windowPerfect), 24f, DimTextColor,
                TextAlignmentOptions.Center);
            windowText.textWrappingMode = TextWrappingModes.Normal;
            Anchor(windowText.rectTransform, 0f, 0.07f, 1f, 0.17f);

            var micText = AddText(info, string.Format(Localize.Key(KEY + "MicInfo"), _player.Profile.Name,
                _player.Bindings.Microphone.DisplayName), 22f, DimTextColor, TextAlignmentOptions.Center);
            Anchor(micText.rectTransform, 0f, 0f, 1f, 0.06f);
        }

        private void BeginNote(int index)
        {
            _noteIndex = index;
            _noteProgress = 0f;
            _lastFrameTime = float.NegativeInfinity;
            _attempted = Math.Max(_attempted, index + 1);

            int target = _targets[index];
            _lane.SetTarget(target, _window, _windowPerfect);
            _targetText.text = PitchPracticeExercise.NoteName(target);
            _noteCounterText.text = string.Format(Localize.Key(KEY + "NoteCounter"), index + 1, _targets.Count);

            if (_toneEnabled)
            {
                PlayTone();
            }
            else
            {
                _phase = Phase.Sing;
            }
        }

        private void PlayTone()
        {
            float now = Time.unscaledTime;
            _tone.Play(_targets[_noteIndex], TONE_SECONDS);
            _phase = Phase.Listen;
            _phaseEnd = now + TONE_SECONDS;
            _ignoreMicUntil = _phaseEnd + TONE_TAIL_SECONDS;
        }

        private void ReplayTone()
        {
            if (_state == State.Practice && _phase != Phase.Cleared)
            {
                PlayTone();
            }
        }

        private void SkipNote()
        {
            if (_state != State.Practice || _phase == Phase.Cleared)
            {
                return;
            }

            _skipped++;
            NextNote();
        }

        private void NextNote()
        {
            _tone.Stop();
            if (_noteIndex + 1 >= _targets.Count)
            {
                ShowSummary();
                return;
            }

            BeginNote(_noteIndex + 1);
        }

        private void Update()
        {
            if (_state != State.Practice)
            {
                return;
            }

            float now = Time.unscaledTime;

            if (_phase == Phase.Listen && now >= _phaseEnd)
            {
                _phase = Phase.Sing;
            }
            else if (_phase == Phase.Cleared && now >= _phaseEnd)
            {
                NextNote();
                if (_state != State.Practice)
                {
                    return;
                }
            }

            // Always drain the queue so stale frames never pile up; only score them while singing
            if (_mic != null)
            {
                foreach (var input in _mic.GetInputsFromMic())
                {
                    if (input.GetAction<VocalsAction>() != VocalsAction.Pitch)
                    {
                        continue;
                    }

                    float pitch = input.Axis;
                    if (float.IsNaN(pitch) || float.IsInfinity(pitch))
                    {
                        continue;
                    }

                    if (_phase == Phase.Sing && now >= _ignoreMicUntil)
                    {
                        ProcessFrame(pitch, now);
                    }
                }
            }

            UpdatePracticeDisplay(now);
        }

        private void ProcessFrame(float pitch, float now)
        {
            int target = _targets[_noteIndex];
            float signed = PitchPracticeExercise.SignedDistanceIgnoringOctave(pitch, target);
            float distance = Mathf.Abs(signed);
            float credit = PitchPracticeExercise.GetCredit(distance, _window, _windowPerfect);

            _lastFrameTime = now;
            _lastSigned = signed;
            _lastCredit = credit;
            _lane.AddSample(target + signed, ZoneColor(credit));

            _voicedFrames++;
            _sumAbsCents += distance * 100.0;
            if (credit >= 1f)
            {
                _fullSeconds += FRAME_SECONDS;
            }
            else if (credit > 0f)
            {
                _partialSeconds += FRAME_SECONDS;
            }
            else
            {
                _outSeconds += FRAME_SECONDS;
            }

            _noteProgress += credit * FRAME_SECONDS;
            if (_noteProgress >= _holdSeconds)
            {
                _noteProgress = _holdSeconds;
                _cleared++;
                _phase = Phase.Cleared;
                _phaseEnd = now + CLEARED_SECONDS;
            }
        }

        private void UpdatePracticeDisplay(float now)
        {
            bool live = now - _lastFrameTime <= LIVE_TIMEOUT && _phase != Phase.Listen;
            var color = ZoneColor(_lastCredit);
            _lane.SetLivePitch(live ? _targets[_noteIndex] + _lastSigned : (float?) null, color);

            _statusText.text = _phase switch
            {
                Phase.Listen  => Localize.Key(KEY + "Listen"),
                Phase.Cleared => Localize.Key(KEY + "Cleared"),
                _             => Localize.Key(KEY + "Sing"),
            };
            _statusText.color = _phase == Phase.Cleared ? PitchPracticeLane.FullColor : TextColor;

            if (live)
            {
                int cents = Mathf.RoundToInt(_lastSigned * 100f);
                _centsText.text = cents.ToString("+0;-0;0") + "¢";
                _centsText.color = color;

                if (_lastCredit >= 1f)
                {
                    _zoneText.text = Localize.Key(KEY + "Zones.Full");
                }
                else if (_lastCredit > 0f)
                {
                    _zoneText.text = string.Format(Localize.Key(KEY + "Zones.Partial"), _lastCredit * 100f);
                }
                else
                {
                    _zoneText.text = Localize.Key(KEY + "Zones.Out");
                }

                _zoneText.color = color;
            }
            else
            {
                _centsText.text = "–";
                _centsText.color = DimTextColor;
                _zoneText.text = _phase == Phase.Listen ? string.Empty : Localize.Key(KEY + "Zones.Silent");
                _zoneText.color = DimTextColor;
            }

            float fraction = _holdSeconds > 0f ? Mathf.Clamp01(_noteProgress / _holdSeconds) : 1f;
            _holdFill.anchorMax = new Vector2(fraction, 1f);
            _holdFill.offsetMin = Vector2.zero;
            _holdFill.offsetMax = Vector2.zero;
            _holdText.text = string.Format(Localize.Key(KEY + "Hold"), _noteProgress, _holdSeconds);
        }

        private static Color ZoneColor(float credit)
        {
            if (credit >= 1f)
            {
                return PitchPracticeLane.FullColor;
            }

            return credit > 0f ? PitchPracticeLane.PartialColor : PitchPracticeLane.OutColor;
        }

        private void StopMic()
        {
            if (_mic == null)
            {
                return;
            }

            try
            {
                _mic.Stop();
                _mic.Device.ClearOutputQueue();
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to stop the pitch practice microphone");
            }

            _mic = null;
        }

        #endregion

        #region Summary

        private void ShowSummary()
        {
            if (_state != State.Practice)
            {
                return;
            }

            StopMic();
            _tone.Stop();
            _state = State.Summary;
            NewScreen("Summary");

            var lines = new List<string>
            {
                $"<size=130%><b>{Localize.Key(KEY + "Summary.Title")}</b></size>",
                string.Empty,
                string.Format(Localize.Key(KEY + "Summary.Cleared"), _cleared, _targets.Count),
            };

            if (_skipped > 0)
            {
                lines.Add(string.Format(Localize.Key(KEY + "Summary.Skipped"), _skipped));
            }

            lines.Add(_voicedFrames > 0
                ? string.Format(Localize.Key(KEY + "Summary.AverageError"), _sumAbsCents / _voicedFrames)
                : Localize.Key(KEY + "Summary.NoVoice"));
            lines.Add(string.Format(Localize.Key(KEY + "Summary.FullTime"), _fullSeconds));
            lines.Add(string.Format(Localize.Key(KEY + "Summary.PartialTime"), _partialSeconds));
            lines.Add(string.Format(Localize.Key(KEY + "Summary.OutTime"), _outSeconds));
            lines.Add(string.Format(Localize.Key(KEY + "Summary.SessionTime"), Time.unscaledTime - _sessionStart));
            lines.Add(string.Empty);
            lines.Add($"<size=80%><alpha=#99>{string.Format(Localize.Key(KEY + "WindowInfo"), _difficulty.ToLocalizedName(), _window, _windowPerfect)}");

            var text = AddText(_screen, string.Join("\n", lines), 36f, TextColor, TextAlignmentOptions.Center);
            text.textWrappingMode = TextWrappingModes.Normal;
            Anchor(text.rectTransform, 0.2f, 0.15f, 0.8f, 0.85f);

            _back = ShowSetup;
            SetScheme(new()
            {
                new(MenuAction.Green, KEY + "Actions.Again", StartSession),
                new(MenuAction.Red, "Menu.Common.Back", ShowSetup),
            });
        }

        #endregion

        #region Helpers

        private static int Wrap(int value, int count)
        {
            return ((value % count) + count) % count;
        }

        private static void Anchor(RectTransform rect, float minX, float minY, float maxX, float maxY)
        {
            rect.anchorMin = new Vector2(minX, minY);
            rect.anchorMax = new Vector2(maxX, maxY);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static TextMeshProUGUI AddText(Transform parent, string text, float size, Color color,
            TextAlignmentOptions alignment, FontStyles style = FontStyles.Normal)
        {
            // Kit body text (YARG's menu font); the sizes stay the screen's own
            var label = QolText.Create("Text", parent, QolTextStyle.Body, alignment, size);
            label.text = text;
            label.color = color;
            label.fontStyle = style;
            label.overflowMode = TextOverflowModes.Overflow;
            return label;
        }

        #endregion
    }
}
