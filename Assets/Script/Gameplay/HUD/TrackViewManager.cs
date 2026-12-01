using System.Collections.Generic;
using UnityEngine;
using YARG.Core;
using YARG.Gameplay.Player;
using YARG.Gameplay.Visuals;
using YARG.Helpers.Extensions;
using YARG.Settings;

namespace YARG.Gameplay.HUD
{
    public class TrackViewManager : GameplayBehaviour
    {
        [Header("Prefabs")]
        [SerializeField]
        private GameObject _trackViewPrefab;
        [SerializeField]
        private GameObject _vocalHudPrefab;
        [SerializeField]
        private HighwayCameraRendering _highwayCameraRendering;

        [Header("References")]
        [SerializeField]
        private RectTransform _vocalImage;
        [SerializeField]
        private Transform _vocalHudParent;

        private readonly List<TrackView> _trackViews = new();

        public TrackView CreateTrackView()
        {
            // Create a track view
            var trackView = Instantiate(_trackViewPrefab, transform).GetComponent<TrackView>();
            trackView.Initialize(_highwayCameraRendering);
            _trackViews.Add(trackView);
            return trackView;
        }

        protected override void GameplayAwake()
        {
        }

        public void CreateVocalTrackView(int highwayIndex)
        {
            _vocalImage.gameObject.SetActive(true);
            float laneHeight = ApplyVocalLaneHeight();
            GameManager.VocalTrack.InitializeCamera(_vocalImage, laneHeight);
            _highwayCameraRendering.AddVocalTrack(GameManager.VocalTrack, highwayIndex);
        }

        /// <summary>
        /// Grows the vocal image downwards by the Vocal Lane Height setting. The vocal HUD is anchored under the
        /// image, so it moves down with it. The growth is capped so the lane and its HUD stay above the other
        /// highways (which use at most the bottom 55% of the screen), or above most of the screen with vocals only.
        /// </summary>
        /// <returns>The height multiplier actually applied.</returns>
        private float ApplyVocalLaneHeight()
        {
            const float MAX_BOTTOM_WITH_HIGHWAYS = 0.5f;
            const float MAX_BOTTOM_VOCALS_ONLY = 0.85f;

            float requested = SettingsManager.Settings.VocalLaneHeight.Value;
            if (requested <= 1f)
            {
                return 1f;
            }

            bool otherHighways = false;
            foreach (var player in GameManager.YargPlayers)
            {
                otherHighways |= !player.SittingOut && player.Profile.GameMode != GameMode.Vocals;
            }

            // Screen-space rects (y up from the bottom of the screen)
            var imageRect = _vocalImage.ToScreenSpace();
            var hudRect = ((RectTransform) _vocalHudParent).ToScreenSpace();
            if (imageRect.height <= 0f)
            {
                return 1f;
            }

            float lowest = Mathf.Min(imageRect.yMin, hudRect.yMin);
            float lowestAllowed = Screen.height *
                (1f - (otherHighways ? MAX_BOTTOM_WITH_HIGHWAYS : MAX_BOTTOM_VOCALS_ONLY));

            // Growing the image by (m - 1) * height moves everything under it down by the same amount
            float maxMultiplier = 1f + (lowest - lowestAllowed) / imageRect.height;
            float multiplier = Mathf.Clamp(requested, 1f, Mathf.Max(1f, maxMultiplier));

            _vocalImage.sizeDelta = _vocalImage.sizeDelta.WithY(_vocalImage.sizeDelta.y * multiplier);
            return multiplier;
        }

        public VocalsPlayerHUD CreateVocalsPlayerHUD()
        {
            var go = Instantiate(_vocalHudPrefab, _vocalHudParent);
            return go.GetComponent<VocalsPlayerHUD>();
        }

        public void AddTrackPlayer(TrackPlayer trackPlayer)
        {
            _highwayCameraRendering.AddTrackPlayer(trackPlayer);
        }

        protected override void GameplayDestroy()
        {
        }
    }
}
