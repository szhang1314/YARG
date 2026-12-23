using System;
using UnityEngine;
using YARG.Core.Engine;
using YARG.Gameplay.Visuals;
using YARG.Helpers.Extensions;
using YARG.Player;

namespace YARG.Gameplay.HUD
{
    public class TrackView : MonoBehaviour
    {

        [SerializeField]
        private RectTransform _highwayEditContainer;
        [SerializeField]
        private RectTransform _topElementContainer;
        [SerializeField]
        private RectTransform _centerElementContainer;
        [SerializeField]
        private RectTransform _scaleContainer;

        [Space]
        [SerializeField]
        private SoloBox _soloBox;
        [SerializeField]
        private TextNotifications _textNotifications;
        [SerializeField]
        private CountdownDisplay _countdownDisplay;
        [SerializeField]
        private PlayerNameDisplay _playerNameDisplay;


        private HighwayCameraRendering _highwayRenderer;
        private Vector3 _lastTrackPlayerPosition;
        private HitTimingDisplay _hitTiming;
        private ComboPanel _comboPanel;
        private int _highwayIndex;

        /// <summary>Early/late feedback under the strike line, created on first use.</summary>
        public HitTimingDisplay HitTiming
        {
            get
            {
                if (_hitTiming == null)
                {
                    var font = GetComponentInChildren<TMPro.TextMeshProUGUI>(true)?.font;
                    _hitTiming = HitTimingDisplay.Create(_centerElementContainer.parent, font);
                    UpdateHitTimingPosition(_highwayIndex);
                }

                return _hitTiming;
            }
        }

        /// <summary>Combo scoring's panel under the strike line, created on first use.</summary>
        public ComboPanel ComboPanel
        {
            get
            {
                if (_comboPanel == null)
                {
                    HitTiming.UseScoringStyle();
                    _comboPanel = ComboPanel.Create(_centerElementContainer.parent, "Gameplay.Scoring.Combo");
                    UpdateHitTimingPosition(_highwayIndex);
                }

                return _comboPanel;
            }
        }

        private const float CENTER_ELEMENT_DEPTH = 0.35f;

        // Where the rail in front of the strike line ends, in world units
        private const float RAIL_DISTANCE = 0.5f;

        // From there down, in HUD units: the middle of the judgement word, then the middle of the combo panel
        private const float WORD_BELOW_RAIL = 19.5f;
        private const float PANEL_BELOW_WORD = 57f;

        private DraggableHudElement _topDraggable;
        private DraggableHudElement _highwayDraggable;
        private RectTransform _topElementParentRect;
        private Canvas _highwayEditCanvas;
        private RectTransform _highwayEditParentRect;
        private bool _defaultsInitialized;

        private readonly Vector3 _hiddenPosition = new(-10000f, -10000f, 0f);
        private float ExtraTopElementOffset => 8f * Screen.height / 1000f;

        public void Initialize(HighwayCameraRendering highwayRenderer)
        {
            _highwayRenderer = highwayRenderer;
            _topDraggable = _topElementContainer.GetComponent<DraggableHudElement>();
            _highwayDraggable = _highwayEditContainer.GetComponent<DraggableHudElement>();
            _topElementParentRect = _topElementContainer.parent as RectTransform;
            _highwayEditCanvas = _highwayEditContainer.GetComponentInParent<Canvas>();
            _highwayEditParentRect = _highwayEditContainer.parent as RectTransform;
            _defaultsInitialized = false;
            _highwayDraggable.PositionChanged += OnHighwayDraggablePositionChanged;
            _highwayDraggable.ScaleChanged += OnHighwayDraggableScaleChanged;
            _highwayRenderer.SetScaleMultiplier(_highwayDraggable.CurrentScale);

            _centerElementContainer.position = _hiddenPosition;
        }

        public void UpdateHUDPosition(int highwayIndex, int highwayCount)
        {
            // Scale ui according to number of highways,
            // 1 highway = 1.0 scale, 2 highways = 0.9 scale, 3 highways = 0.8 scale, etc, minimum of 0.5
            var newScale = Math.Max(0.5f, 1.1f - (0.1f * highwayCount));
            _scaleContainer.localScale = _scaleContainer.localScale.WithX(newScale).WithY(newScale);

            if (!_defaultsInitialized)
            {
                SetupDefaultHudPositions();
                _defaultsInitialized = true;
            }

            UpdateHudElements(highwayIndex);
        }

        private void UpdateHudElements(int highwayIndex)
        {
            // Apply highway offset first so top/center positions are calculated from the current track position.
            UpdateTrackPosition(highwayIndex);
            UpdateTopHud(highwayIndex);
            UpdateCenterHud(highwayIndex);
        }

        private void SetupDefaultHudPositions()
        {
            // Compute highway default at center (offset 0)
            _highwayRenderer.SetHorizontalOffsetPx(0);
            _highwayDraggable.SetDefaultPosition(GetHighwayDefaultPosition());

            SetHighwayOffsetX(_highwayDraggable.CurrentPosition.x);
            UpdateTopDefaultPosition();
        }

        private void UpdateTopDefaultPosition()
        {
            _topDraggable.SetDefaultPosition(GetTopDefaultPosition());
        }

        private Vector2 GetTopDefaultPosition()
        {
            var topScreenPosition =
                _highwayRenderer.GetTrackPositionScreenSpaceRaised(0, 0.5f, 1.0f)?.AddY(ExtraTopElementOffset)
                ?? _hiddenPosition;
            return _topElementParentRect.ScreenPointToLocalPoint(topScreenPosition) ?? _hiddenPosition;
        }

        private Vector2 GetHighwayDefaultPosition()
        {
            var trackBounds = _highwayRenderer.GetTrackBoundsScreenSpaceRaised(0);
            return _highwayEditParentRect.ScreenPointToLocalPoint(trackBounds.center) ?? _hiddenPosition;
        }

        private void UpdateTopHud(int highwayIndex)
        {
            if (_topDraggable.HasCustomPosition)
            {
                return;
            }

            // Place top elements at 100% depth of the track, plus some extra amount above the track.
            var topPosition =
                _highwayRenderer.GetTrackPositionScreenSpace(highwayIndex, 0.5f, 1.0f)?.AddY(ExtraTopElementOffset)
                ?? _hiddenPosition;
            _topElementContainer.position = topPosition;
        }

        private void UpdateCenterHud(int highwayIndex)
        {
            var trackPositionScreenSpace =
                _highwayRenderer.GetTrackPositionScreenSpace(highwayIndex, 0.5f, CENTER_ELEMENT_DEPTH);
            var centerPosition = trackPositionScreenSpace ?? _hiddenPosition;
            _centerElementContainer.transform.position = centerPosition;
            UpdateHitTimingPosition(highwayIndex);
        }

        private void UpdateHitTimingPosition(int highwayIndex)
        {
            _highwayIndex = highwayIndex;
            if (_hitTiming == null || _highwayRenderer == null) return;

            if (_comboPanel != null)
            {
                UpdateComboPanelPosition();
                return;
            }

            // Under the pads/frets: below the strike line, but kept on screen
            var strike = _highwayRenderer.GetTrackPositionScreenSpace(highwayIndex, 0.5f, 0f);
            if (strike == null)
            {
                _hitTiming.transform.position = _hiddenPosition;
                return;
            }

            float y = Mathf.Max(strike.Value.y - HitTimingDisplay.BELOW_STRIKE_LINE * Screen.height,
                0.03f * Screen.height);
            _hitTiming.transform.position = new Vector2(strike.Value.x, y);
        }

        // The judgement word and the combo panel hang under the rail and follow the highway's animations
        private void UpdateComboPanelPosition()
        {
            var rail = _highwayRenderer.GetPositionInFrontOfStrikeline(_highwayIndex, RAIL_DISTANCE, raised: false);
            var restingRail = _highwayRenderer.GetPositionInFrontOfStrikeline(_highwayIndex, RAIL_DISTANCE, raised: true);
            if (rail == null || restingRail == null)
            {
                _hitTiming.transform.position = _hiddenPosition;
                _comboPanel.transform.position = _hiddenPosition;
                return;
            }

            float unit = _comboPanel.transform.lossyScale.y;
            float belowRail = (WORD_BELOW_RAIL + PANEL_BELOW_WORD) * unit;

            // Some cameras leave too little room under the rail: keep the whole panel on screen
            float lowest = (ComboPanel.HEIGHT / 2f + 2f) * unit;
            float lift = Mathf.Max(0f, lowest - (restingRail.Value.y - belowRail));

            var position = new Vector2(rail.Value.x, rail.Value.y - belowRail + lift);
            _comboPanel.transform.position = position;
            _hitTiming.transform.position = position.AddY(PANEL_BELOW_WORD * unit);
        }

        // Keep the edit box sized to the track bounds and vertically centered to the track.
        private void UpdateTrackPosition(int highwayIndex)
        {
            bool hasCustomPosition = _highwayDraggable.HasCustomPosition;
            SetHighwayOffsetX(hasCustomPosition ? _highwayDraggable.CurrentPosition.x : 0f);

            var trackBounds = _highwayRenderer.GetTrackBoundsScreenSpace(highwayIndex);
            if (trackBounds == null)
            {
                _highwayEditContainer.position = _hiddenPosition;
                return;
            }

            //Set highway edit box size in canvas units
            float width = trackBounds.Value.width / _highwayEditCanvas.scaleFactor;
            float height = trackBounds.Value.height / _highwayEditCanvas.scaleFactor;
            _highwayEditContainer.sizeDelta = new Vector2(width, height);

            //Center the highway edit box on the highway
            var trackCenterScreenSpace = trackBounds.Value.center;
            var localCenter = _highwayEditParentRect.ScreenPointToLocalPoint(trackCenterScreenSpace);
            if (localCenter == null)
            {
                _highwayEditContainer.position = _hiddenPosition;
                return;
            }

            float targetX = hasCustomPosition
                ? _highwayDraggable.CurrentPosition.x
                : localCenter.Value.x;
            _highwayEditContainer.anchoredPosition = new Vector2(targetX, localCenter.Value.y);
        }

        private void OnHighwayDraggablePositionChanged(Vector2 position)
        {
            UpdateHudElements(0);
            UpdateTopDefaultPosition();
        }

        private void OnHighwayDraggableScaleChanged(float scale)
        {
            _highwayRenderer.SetScaleMultiplier(scale);
            UpdateTopHud(0);
            UpdateCenterHud(0);
            UpdateTrackPosition(0);
            UpdateTopDefaultPosition();
        }

        private void SetHighwayOffsetX(float xOffsetLocal)
        {
            float offsetPx = xOffsetLocal * _highwayEditCanvas.scaleFactor;
            _highwayRenderer.SetHorizontalOffsetPx(offsetPx);
        }

        public void UpdateCountdown(double countdownLength, double endTime)
        {
            _countdownDisplay.UpdateCountdown(countdownLength, endTime);
        }

        public void StartSolo(SoloSection solo)
        {
            _soloBox.StartSolo(solo);

            // No text notifications during the solo
            _textNotifications.SetActive(false);
        }

        public void EndSolo(int soloBonus)
        {
            _soloBox.EndSolo(soloBonus, () =>
            {
                // Show text notifications again
                _textNotifications.SetActive(true);
            });
        }

        public void UpdateNoteStreak(int streak)
        {
            _textNotifications.UpdateNoteStreak(streak);
        }

        public void ShowNewHighScore()
        {
            _textNotifications.ShowNewHighScore();
        }

        public void ShowFullCombo()
        {
            _textNotifications.ShowFullCombo();
        }

        public void ShowHotStart()
        {
            _textNotifications.ShowHotStart();
        }

        public void ShowBassGroove()
        {
            _textNotifications.ShowBassGroove();
        }

        public void ShowStarPowerReady()
        {
            _textNotifications.ShowStarPowerReady();
        }

        public void ShowStrongFinish()
        {
            _textNotifications.ShowStrongFinish();
        }

        public void ShowPlayerName(YargPlayer player)
        {
            _playerNameDisplay.ShowPlayer(player);
        }

        public void ForceReset()
        {
            _textNotifications.SetActive(true);

            _soloBox.ForceReset();
            _textNotifications.ForceReset();
            _countdownDisplay.ForceReset();
            if (_hitTiming != null) _hitTiming.Hide();
        }

        private void OnDestroy()
        {
            _highwayDraggable.PositionChanged -= OnHighwayDraggablePositionChanged;
            _highwayDraggable.ScaleChanged -= OnHighwayDraggableScaleChanged;
        }
    }
}
