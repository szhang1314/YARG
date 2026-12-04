using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Text;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Persistent;
using YARG.Profiles;
using YARG.Song;
using YARG.Song.Recommendations;

namespace YARG.Menu.MusicLibrary
{
    /// <summary>
    /// Quickplay's Profile overlay (QoL): narrows the library to what the current profile has played, has not
    /// played, or is recommended (All Songs leaves it alone). Composes with search, Sort and Filters: the view
    /// narrows the song set first and the filters apply on top. Played (newest first) and Recommended keep their
    /// own order; Not Played keeps the current sort. With no current profile nothing here runs.
    /// </summary>
    public partial class MusicLibraryMenu
    {
        /// <summary>Size of the Recommended view.</summary>
        public const int PROFILE_RECOMMEND_COUNT = 30;

        private static readonly Dictionary<SongEntry, string> _recommendationReasons = new();
        private static string _profileViewStamp;
        private static int    _seenSimilarityLoadCount = -1;

        private const string PROFILE_KEY = "Menu.MusicLibrary.ProfileControl.";

        /// <summary>
        /// Applies the Profile view to the searched/sorted song list. Recommended applies the filters itself
        /// (it recommends within the filtered set); the caller's filter pass on top changes nothing then.
        /// </summary>
        private SongCategory[] ApplyProfileView(SongCategory[] sorted, Func<SongEntry, bool> filter)
        {
            _profileViewStamp = LibraryProfileView.Stamp;
            _seenSimilarityLoadCount = SimilarityStore.LoadCount;
            _recommendationReasons.Clear();

            var who = LibraryProfileView.Who;
            if (who == null) return sorted;

            switch (LibraryProfileView.View)
            {
                case ProfileView.AllSongs:
                    return sorted;

                case ProfileView.NotPlayed:
                    return ApplyFilterPredicate(sorted, song => !LibraryProfileView.IsPlayed(song));

                case ProfileView.Played:
                {
                    // Newest pick/play first: one row per song, the version in the searched set
                    var inSet = SongsIn(sorted);
                    var songs = new List<SongEntry>();
                    foreach (var played in LibraryProfileView.PlayedSongs)
                    {
                        var song = LibrarySongKeys.SongsFor(played.SongKey).FirstOrDefault(inSet.Contains) ??
                            inSet.FirstOrDefault(s => played.Checksums.Contains(s.Hash));
                        if (song != null) songs.Add(song);
                    }

                    return new[]
                    {
                        new SongCategory(Localize.KeyFormat(PROFILE_KEY + "PlayedBy", who.Name.ToUpperInvariant()),
                            songs.ToArray(), null)
                    };
                }

                case ProfileView.Recommended:
                default:
                {
                    SimilarityStore.EnsureLoaded();
                    var inSet = SongsIn(sorted);
                    var recommendations = SongRecommender.Recommend(who.Id, PROFILE_RECOMMEND_COUNT, false,
                        song => inSet.Contains(song) && (filter == null || filter(song)));
                    foreach (var r in recommendations) _recommendationReasons[r.Song] = r.Reason;

                    return new[]
                    {
                        new SongCategory(Localize.KeyFormat(PROFILE_KEY + "RecommendedFor", who.Name.ToUpperInvariant()),
                            recommendations.Select(r => r.Song).ToArray(), null)
                    };
                }
            }
        }

        private static HashSet<SongEntry> SongsIn(SongCategory[] categories)
        {
            var set = new HashSet<SongEntry>();
            foreach (var category in categories) set.UnionWith(category.Songs);
            return set;
        }

        /// <summary>Why a song is in the Recommended view; null elsewhere.</summary>
        public string GetRecommendationReason(SongEntry song)
        {
            return song != null && _recommendationReasons.TryGetValue(song, out var reason) ? reason : null;
        }

        /// <summary>A pick, a performance, a profile change or new similarity data since the list was built.</summary>
        private static bool ProfileViewIsStale() => LibraryProfileView.Stamp != _profileViewStamp;

        /// <summary>Rebuild the list for a new Who/View (or new data), keeping the search and the selection.</summary>
        public void RefreshProfileView()
        {
            UpdateSubHeader();
            if (MenuState != MenuState.Library || PlaylistMode)
            {
                _profileViewStamp = null;
                return;
            }

            var snapshot = CaptureSelectionSnapshot();
            UpdateSearch(true);
            RestoreSelectionSnapshot(snapshot);
        }

        /// <summary>Called every frame: the similarity data finished loading after the Recommended view was built.</summary>
        private void UpdateProfileViewForNewData()
        {
            if (SimilarityStore.IsLoading || SimilarityStore.LoadCount == _seenSimilarityLoadCount) return;

            _seenSimilarityLoadCount = SimilarityStore.LoadCount;
            if (LibraryProfileView.Who != null && LibraryProfileView.View == ProfileView.Recommended &&
                !IsNavigationSchemeBlocked() && !IsFiltersMenuOpen())
            {
                RefreshProfileView();
            }
        }

        /// <summary>Select: opens the Profile overlay (the More Options popup in its profile mode).</summary>
        private void OpenProfileOverlay()
        {
            if (IsNavigationSchemeBlocked() || IsFiltersMenuOpen()) return;
            _popupMenu.OpenProfile();
        }

        /// <summary>"QUICKPLAY · SAM · RECOMMENDED" (mode only when None; mode · name for All Songs).</summary>
        private void UpdateSubHeader()
        {
            string mode = LibraryMode switch
            {
                MusicLibraryMode.QuickPlay => Localize.Key("Menu.Main.Options.Quickplay"),
                MusicLibraryMode.Practice  => Localize.Key("Menu.Main.Options.Practice"),
                _                          => throw new Exception("Unreachable.")
            };

            var who = LibraryProfileView.Who;
            if (who == null)
            {
                _subHeader.text = mode;
            }
            else if (LibraryProfileView.View == ProfileView.AllSongs)
            {
                _subHeader.text = Localize.KeyFormat(PROFILE_KEY + "HeaderNoView", mode, who.Name);
            }
            else
            {
                _subHeader.text = Localize.KeyFormat(PROFILE_KEY + "Header", mode, who.Name,
                    LibraryProfileView.ViewName(LibraryProfileView.View));
            }
        }

        /// <summary>The sort-info banner for Played and Recommended, which ignore the sort.</summary>
        private bool TrySetProfileViewSortHeader()
        {
            var who = LibraryProfileView.Who;
            if (who == null || !LibraryProfileView.HasOwnOrder) return false;

            string key = LibraryProfileView.View == ProfileView.Recommended ? "RecommendedFor" : "PlayedBy";
            _sortInfoHeaderPrimaryText.text = ZString.Concat(
                TextColorer.StyleString(Localize.Key(PROFILE_KEY + "Showing"), MenuData.Colors.HeaderTertiary, 600),
                TextColorer.StyleString(Localize.KeyFormat(PROFILE_KEY + key, who.Name.ToUpperInvariant()),
                    MenuData.Colors.HeaderSecondary, 700));
            return true;
        }
    }
}
