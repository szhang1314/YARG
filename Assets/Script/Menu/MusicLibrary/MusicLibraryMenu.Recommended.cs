using System;
using System.Collections.Generic;
using Cysharp.Text;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Input;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Navigation;
using YARG.Menu.QolKit;
using YARG.Settings;
using YARG.Song;
using YARG.Song.Recommendations;

namespace YARG.Menu.MusicLibrary
{
    /// <summary>
    /// The Recommended sort (QoL): songs like the last ones played on this machine, best first, each with its
    /// reason. It is chosen like any other sort (More Options > Sort By, the Filters menu, or clicks on
    /// the sort banner). The list shows
    /// 30 songs and 30 more for every "Show More": the red button beside the banner, Select, or the last row of
    /// the list (Red is Back here, so the button is red only in colour).
    /// <para>
    /// Filters narrow what can be recommended. A search is left alone: it lists every match, as in the other
    /// sorts, and the recommendations are back when it is cleared. The ranking is
    /// <see cref="RecommendedRanking"/>; <see cref="SongRecommender"/> feeds it.
    /// </para>
    /// </summary>
    public partial class MusicLibraryMenu
    {
        private const string RECOMMENDED_KEY = "Menu.MusicLibrary.RecommendedSort.";

        private const float SHOW_MORE_WIDTH     = 170f;
        private const float SHOW_MORE_HEIGHT    = 40f;
        private const float SHOW_MORE_GAP       = 22f;
        private const float SHOW_MORE_FONT_SIZE = 20f;

        private static readonly Dictionary<SongEntry, string> _recommendationReasons = new();

        /// <summary>
        /// Pages of 30 that are shown. Back to one when the sort is chosen or left, when a song was played, and
        /// when the game starts.
        /// </summary>
        private static int    _recommendedPages = 1;
        private static string _recommendedHistoryStamp;
        private static int    _seenSimilarityLoadCount = -1;

        private int _recommendedTotal;
        private int _recommendedShown;

        /// <summary>What the list says instead of songs (nothing played yet, still loading); null with songs.</summary>
        private string _recommendedMessage;

        /// <summary>The list has a heading that says what it is made without (no similarity data).</summary>
        private bool _recommendedHasNote;

        private Button _showMoreButton;
        private bool   _showMoreInScheme;
        private bool   _showMoreSchemeStale;

        private static bool IsRecommendedSort => SettingsManager.Settings.LibrarySort == SortAttribute.Recommended;

        /// <summary>The library itself (no playlist, no show) lists the recommendations: nothing is searched.</summary>
        private bool ShowsRecommended =>
            MenuState == MenuState.Library && !PlaylistMode && IsRecommendedSort && !_searchField.IsSearching;

        private bool CanShowMore => ShowsRecommended && _recommendedShown < _recommendedTotal;

        /// <summary>
        /// With the Recommended sort, swaps the library's songs for the first pages of the ranking. Only songs
        /// that pass the filters are ranked, so the caller's filter pass changes nothing afterwards.
        /// </summary>
        private SongCategory[] ApplyRecommendedSort(SongCategory[] sorted, Func<SongEntry, bool> filter)
        {
            _recommendationReasons.Clear();
            _recommendedMessage = null;
            _recommendedHasNote = false;
            _recommendedTotal = 0;
            _recommendedShown = 0;
            _seenSimilarityLoadCount = SimilarityStore.LoadCount;

            if (!ShowsRecommended) return sorted;

            SimilarityStore.EnsureLoaded();
            if (SimilarityStore.IsLoading)
            {
                // Listed again when the data is there (UpdateRecommendedForNewData)
                _recommendedMessage = Localize.Key(RECOMMENDED_KEY + "Loading");
                return RecommendedCategory(null, Array.Empty<SongEntry>());
            }

            var recommended = SongRecommender.Recommend(filter);
            if (recommended.HistoryStamp != _recommendedHistoryStamp)
            {
                // A song was played: another ranking, from its start
                _recommendedHistoryStamp = recommended.HistoryStamp;
                _recommendedPages = 1;
            }

            _recommendedTotal = recommended.Songs.Count;
            _recommendedShown = RecommendedPaging.Shown(_recommendedPages, _recommendedTotal);

            var songs = new SongEntry[_recommendedShown];
            for (int i = 0; i < songs.Length; i++)
            {
                songs[i] = recommended.Songs[i].Song;
                _recommendationReasons[songs[i]] = recommended.Songs[i].Reason;
            }

            if (songs.Length == 0)
            {
                string message = recommended.State switch
                {
                    RankingState.NoHistory => "NoHistory",
                    RankingState.NoSeeds   => "NoSeeds",
                    _                      => filter != null ? "NothingFiltered" : "Nothing",
                };
                _recommendedMessage = Localize.Key(RECOMMENDED_KEY + message);
                return RecommendedCategory(null, songs);
            }

            _recommendedHasNote = recommended.NoSimilarityData;
            return RecommendedCategory(_recommendedHasNote ? "NoData" : null, songs);
        }

        private static SongCategory[] RecommendedCategory(string noteKey, SongEntry[] songs)
        {
            return new[] { new SongCategory(Localize.Key(RECOMMENDED_KEY + (noteKey ?? "Title")), songs, null) };
        }

        /// <summary>Why a song is recommended, shown after its artist; null outside the Recommended sort.</summary>
        public string GetRecommendationReason(SongEntry song)
        {
            return song != null && _recommendationReasons.TryGetValue(song, out var reason) ? reason : null;
        }

        /// <summary>The last row of the list: 30 more of the ranking (Green on it, or a click).</summary>
        private void AddShowMoreRow(List<ViewType> list)
        {
            if (!CanShowMore) return;

            list.Add(new ButtonViewType(
                Localize.KeyFormat(RECOMMENDED_KEY + "ShowMoreRow",
                    RecommendedPaging.NextStep(_recommendedPages, _recommendedTotal)),
                "MusicLibraryIcons[Down]",
                ShowMoreRecommended,
                SHOW_MORE_ID,
                Localize.KeyFormat(RECOMMENDED_KEY + "ShowMoreHelp", _recommendedShown, _recommendedTotal)));
        }

        /// <summary>"Show More": the red button, Select, or the list's last row.</summary>
        public void ShowMoreRecommended()
        {
            if (!CanShowMore || IsNavigationSchemeBlocked() || IsFiltersMenuOpen()) return;

            // The songs that come in start where the "show more" row is now: the end of the list
            int firstNew = ViewList.Count - 1;

            _recommendedPages++;
            UpdateSearch(true);
            SelectedIndex = Mathf.Clamp(firstNew, 0, Mathf.Max(0, ViewList.Count - 1));
        }

        private static void ResetRecommendedPages()
        {
            _recommendedPages = 1;
        }

        /// <summary>The best recommendation (the top of the list when it has no songs).</summary>
        private void SelectFirstRecommended()
        {
            if (!SetIndexTo(i => i is SongViewType)) SelectedIndex = 0;
        }

        /// <summary>Called every frame.</summary>
        private void UpdateRecommended()
        {
            // The similarity data finished loading after the list was made
            if (!SimilarityStore.IsLoading && SimilarityStore.LoadCount != _seenSimilarityLoadCount)
            {
                if (!ShowsRecommended)
                {
                    _seenSimilarityLoadCount = SimilarityStore.LoadCount;
                }
                else if (!IsNavigationSchemeBlocked() && !IsFiltersMenuOpen())
                {
                    bool onlyMessage = _recommendedMessage != null;
                    var snapshot = CaptureSelectionSnapshot();
                    UpdateSearch(true);
                    if (onlyMessage)
                    {
                        SelectFirstRecommended();
                    }
                    else
                    {
                        RestoreSelectionSnapshot(snapshot);
                    }
                }
            }

            // "Show More" came or went: the help bar (Select) follows, once the library's own scheme is on top
            if (_showMoreSchemeStale && MenuState != MenuState.Show && !IsNavigationSchemeBlocked() &&
                !IsFiltersMenuOpen())
            {
                _showMoreSchemeStale = false;
                if (CanShowMore != _showMoreInScheme) SetNavigationScheme(true);
            }
        }

        /// <summary>Select shows 30 more while there are more (an entry of the library's navigation scheme).</summary>
        private void AddShowMoreEntry(List<NavigationScheme.Entry> entries)
        {
            _showMoreInScheme = CanShowMore;
            if (!_showMoreInScheme) return;

            entries.Add(new NavigationScheme.Entry(MenuAction.Select, RECOMMENDED_KEY + "ShowMore",
                ShowMoreRecommended));
        }

        /// <summary>The sort banner: "SHOWING RECOMMENDED" (this sort has no name to be "sorted by").</summary>
        private bool TrySetRecommendedSortHeader()
        {
            if (!IsRecommendedSort) return false;

            _sortInfoHeaderPrimaryText.text = ZString.Concat(
                TextColorer.StyleString(Localize.Key(RECOMMENDED_KEY + "Showing"), MenuData.Colors.HeaderTertiary, 600),
                TextColorer.StyleString(Localize.Key(RECOMMENDED_KEY + "Title"), MenuData.Colors.HeaderSecondary, 700));
            return true;
        }

        /// <summary>
        /// The red SHOW MORE button, right after the banner's words. Made when it is first needed, from the
        /// stock round button (no prefab change); it is there only while the ranking has more to show.
        /// </summary>
        private void UpdateShowMoreButton()
        {
            bool show = CanShowMore;
            if (show != _showMoreInScheme) _showMoreSchemeStale = true;

            if (_showMoreButton == null)
            {
                if (!show) return;

                _showMoreButton = QolButton.Create("Show More", _sortInfoHeaderPrimaryText.transform,
                    QolColors.ButtonCancel, ShowMoreRecommended, out var label, SHOW_MORE_FONT_SIZE);
                label.text = Localize.Key(RECOMMENDED_KEY + "ShowMore");

                var rect = (RectTransform) _showMoreButton.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
                rect.pivot = new Vector2(0f, 0.5f);
                rect.sizeDelta = new Vector2(SHOW_MORE_WIDTH, SHOW_MORE_HEIGHT);
            }

            _showMoreButton.gameObject.SetActive(show);
            if (show)
            {
                var rect = (RectTransform) _showMoreButton.transform;
                rect.anchoredPosition = new Vector2(_sortInfoHeaderPrimaryText.preferredWidth + SHOW_MORE_GAP, 0f);
            }
        }
    }
}
