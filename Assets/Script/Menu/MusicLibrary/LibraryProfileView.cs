using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Song;
using YARG.Localization;
using YARG.Profiles;
using YARG.Settings;
using YARG.Song.Recommendations;

namespace YARG.Menu.MusicLibrary
{
    /// <summary>
    /// Quickplay's Profile overlay (QoL): the current (picking) profile, None or a profile, and the view
    /// (All Songs / Recommended / Played / Not Played). Songs started from Quickplay are the current profile's
    /// picks. Both choices are remembered in settings.json. With None the library is stock.
    /// </summary>
    public static class LibraryProfileView
    {
        public static readonly ProfileView[] Views =
        {
            ProfileView.AllSongs, ProfileView.Recommended, ProfileView.Played, ProfileView.NotPlayed,
        };

        private const string KEY = "Menu.MusicLibrary.ProfileControl.";

        /// <summary>The chosen profile, or null for None (also when the saved profile was deleted).</summary>
        public static ProfileRecord Who =>
            Guid.TryParse(SettingsManager.Settings.LibraryProfileId, out var id) ? ProfileStore.Get(id) : null;

        public static Guid? WhoId => Who?.Id;

        public static ProfileView View =>
            Enum.TryParse(SettingsManager.Settings.LibraryProfileView, out ProfileView view) &&
            Views.Contains(view)
                ? view
                : ProfileView.AllSongs;

        /// <summary>Played and Recommended keep their own order; the others use the library's sort.</summary>
        public static bool HasOwnOrder => Who != null && View is ProfileView.Played or ProfileView.Recommended;

        /// <summary>A profile is current and its view changes the list (not All Songs).</summary>
        public static bool IsFiltering => Who != null && View != ProfileView.AllSongs;

        public static void SetWho(Guid? profileId)
        {
            SettingsManager.Settings.LibraryProfileId = profileId?.ToString();
            SettingsManager.SaveSettings();
        }

        public static void SetView(ProfileView view)
        {
            SettingsManager.Settings.LibraryProfileView = view.ToString();
            SettingsManager.SaveSettings();
        }

        public static string WhoName(ProfileRecord profile) => profile?.Name ?? Localize.Key(KEY + "None");

        public static string ViewName(ProfileView view) => Localize.Key(KEY + "View." + view);

        /// <summary>"Sam · Recommended", or "None".</summary>
        public static string Summary
        {
            get
            {
                var who = Who;
                return who == null
                    ? WhoName(null)
                    : Localize.KeyFormat(KEY + "Summary", who.Name, ViewName(View));
            }
        }

        /// <summary>Changes whenever the view's content could change.</summary>
        public static string Stamp =>
            string.Concat(WhoId?.ToString() ?? "-", "|", View, "|", ProfileStore.Version, "|",
                SimilarityStore.LoadCount);

        #region Played set

        private static Guid?             _playedFor;
        private static int               _playedVersion = -1;
        private static List<PlayedSong>  _played = new();
        private static readonly HashSet<HashWrapper> _playedHashes = new();
        private static readonly HashSet<string>      _playedKeys = new(StringComparer.Ordinal);

        /// <summary>Songs Who picked or has a performance for, newest first.</summary>
        public static IReadOnlyList<PlayedSong> PlayedSongs
        {
            get
            {
                EnsurePlayed();
                return _played;
            }
        }

        /// <summary>Picked or performed by Who: this exact chart, or another chart of the same song.</summary>
        public static bool IsPlayed(SongEntry song)
        {
            EnsurePlayed();
            return _playedHashes.Contains(song.Hash) || _playedKeys.Contains(LibrarySongKeys.KeyOf(song));
        }

        private static void EnsurePlayed()
        {
            var who = WhoId;
            if (who == _playedFor && ProfileStore.Version == _playedVersion) return;

            _playedFor = who;
            _playedVersion = ProfileStore.Version;
            _played = who.HasValue ? ProfileStore.GetPlayedSongs(who.Value) : new List<PlayedSong>();
            _playedHashes.Clear();
            _playedKeys.Clear();
            foreach (var played in _played)
            {
                _playedKeys.Add(played.SongKey);
                _playedHashes.UnionWith(played.Checksums);
            }
        }

        #endregion
    }
}
