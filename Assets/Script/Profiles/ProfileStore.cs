using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using SQLite;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Song.Recommendations;

namespace YARG.Profiles
{
    /// <summary>
    /// <c>&lt;persistent data&gt;/profiles.db</c> (QoL fork): profiles (people), their onboarding answers, picks,
    /// performances and practice attempts. Separate from <c>scores.db</c>, whose schema is untouched.
    /// Main thread only. Every write bumps <see cref="Version"/> so views can tell their caches are stale.
    /// </summary>
    public static class ProfileStore
    {
        private const string FILE_NAME = "profiles.db";
        private const string PEOPLE_FILE = "people.json";
        private const string PEOPLE_LAST_VIEW_FILE = "peopleLastViewed.json";
        private const string MIGRATED_SUFFIX = ".migrated";

        private static SQLiteConnection _db;
        private static List<ProfileRecord> _profiles = new();

        /// <summary>Bumped on every write.</summary>
        public static int Version { get; private set; }

        public static bool IsReady => _db != null;

        /// <summary>All profiles, by name.</summary>
        public static IReadOnlyList<ProfileRecord> Profiles => _profiles;

        public static void Init()
        {
            try
            {
                _db = new SQLiteConnection(Path.Combine(PathHelper.PersistentDataPath, FILE_NAME));
                _db.CreateTable<ProfileRecord>();
                _db.CreateTable<SeedRecord>();
                _db.CreateTable<PickRecord>();
                _db.CreateTable<PerformanceRecord>();
                _db.CreateTable<PracticeAttemptRecord>();
                _db.CreateTable<ConnectionProfileRecord>();
                _db.CreateTable<MetaRecord>();

                MigratePeopleJson();
                ReloadProfiles();
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Profiles: could not open profiles.db.");
                _db = null;
            }
        }

        public static void Destroy()
        {
            _db?.Dispose();
            _db = null;
        }

        private static void Changed() => Version++;

        private static void ReloadProfiles()
        {
            _profiles = _db.Table<ProfileRecord>().ToList()
                .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            Changed();
        }

        #region Profiles

        public static ProfileRecord Get(Guid id) => _profiles.FirstOrDefault(p => p.Id == id);

        public static ProfileRecord Get(Guid? id) => id.HasValue ? Get(id.Value) : null;

        private static IEnumerable<string> NamesExcept(Guid id) =>
            _profiles.Where(p => p.Id != id).Select(p => p.Name);

        /// <summary>Creates a profile with its onboarding answers, after the same checks the form makes.</summary>
        public static ProfileFormError Create(string name, IEnumerable<SeedEntry> seeds, out ProfileRecord profile)
        {
            profile = null;
            if (_db == null) return ProfileFormError.NameMissing;

            var list = seeds?.ToList() ?? new List<SeedEntry>();
            var error = ProfileRules.Validate(name, NamesExcept(Guid.Empty), list);
            if (error != ProfileFormError.None) return error;

            var record = new ProfileRecord
            {
                Id = Guid.NewGuid(),
                Name = ProfileRules.CleanName(name),
                CreatedAt = DateTime.Now,
            };

            _db.RunInTransaction(() =>
            {
                _db.Insert(record);
                int position = 0;
                foreach (var seed in list)
                {
                    _db.Insert(new SeedRecord
                    {
                        ProfileId = record.Id,
                        Kind = (int) seed.Kind,
                        Display = seed.Display,
                        Key = seed.Key,
                        SongChecksum = seed.SongChecksum,
                        Position = position++,
                    });
                }
            });

            profile = record;
            ReloadProfiles();
            return ProfileFormError.None;
        }

        public static ProfileFormError Rename(Guid id, string name)
        {
            var profile = Get(id);
            if (_db == null || profile == null) return ProfileFormError.NameMissing;

            var error = ProfileRules.ValidateName(name, NamesExcept(id));
            if (error != ProfileFormError.None) return error;

            profile.Name = ProfileRules.CleanName(name);
            _db.Update(profile);
            ReloadProfiles();
            return ProfileFormError.None;
        }

        /// <summary>Deletes the profile and everything recorded for it. Scores in scores.db are untouched.</summary>
        public static void Delete(Guid id)
        {
            if (_db == null) return;

            _db.RunInTransaction(() =>
            {
                _db.Execute("DELETE FROM Seeds WHERE ProfileId = ?", id);
                _db.Execute("DELETE FROM Picks WHERE ProfileId = ?", id);
                _db.Execute("DELETE FROM Performances WHERE ProfileId = ?", id);
                _db.Execute("DELETE FROM PracticeAttempts WHERE ProfileId = ?", id);
                _db.Execute("DELETE FROM ConnectionProfiles WHERE ProfileId = ?", id);
                _db.Execute("DELETE FROM Profiles WHERE Id = ?", id);
            });
            ReloadProfiles();
        }

        public static List<SeedEntry> GetSeeds(Guid id)
        {
            if (_db == null) return new List<SeedEntry>();

            return _db.Table<SeedRecord>()
                .Where(s => s.ProfileId == id)
                .OrderBy(s => s.Position)
                .ToList()
                .Select(s => new SeedEntry
                {
                    Kind = (SeedKind) s.Kind,
                    Display = s.Display,
                    Key = s.Key,
                    SongChecksum = s.SongChecksum,
                })
                .ToList();
        }

        #endregion

        #region Picks, performances and practice

        public static void RecordPick(Guid profileId, SongEntry song)
        {
            if (_db == null || song == null || Get(profileId) == null) return;

            _db.Insert(new PickRecord
            {
                ProfileId = profileId,
                Date = DateTime.Now,
                SongChecksum = song.Hash.HashBytes,
                SongKey = LibrarySongKeys.KeyOf(song),
                SongName = song.Name.Original,
                SongArtist = song.Artist.Original,
                Genre = song.Genre.Original,
            });
            Changed();
        }

        /// <summary>Picks, newest first.</summary>
        public static List<PickRecord> GetPicks(Guid profileId, int limit = int.MaxValue)
        {
            if (_db == null) return new List<PickRecord>();

            return _db.Query<PickRecord>(
                "SELECT * FROM Picks WHERE ProfileId = ? ORDER BY Date DESC LIMIT ?", profileId, limit);
        }

        public static int PickCount(Guid profileId) =>
            _db == null ? 0 : _db.ExecuteScalar<int>("SELECT COUNT(*) FROM Picks WHERE ProfileId = ?", profileId);

        public static void RecordPerformances(IReadOnlyCollection<PerformanceRecord> records)
        {
            if (_db == null || records == null || records.Count == 0) return;

            _db.InsertAll(records);
            Changed();
        }

        /// <summary>Performances, oldest first.</summary>
        public static List<PerformanceRecord> GetPerformances(Guid profileId)
        {
            if (_db == null) return new List<PerformanceRecord>();

            return _db.Query<PerformanceRecord>(
                "SELECT * FROM Performances WHERE ProfileId = ? ORDER BY Date", profileId);
        }

        public static void RecordPracticeAttempts(IReadOnlyCollection<PracticeAttemptRecord> records)
        {
            if (_db == null || records == null || records.Count == 0) return;

            _db.InsertAll(records);
            Changed();
        }

        /// <summary>Practice attempts, oldest first.</summary>
        public static List<PracticeAttemptRecord> GetPracticeAttempts(Guid profileId)
        {
            if (_db == null) return new List<PracticeAttemptRecord>();

            return _db.Query<PracticeAttemptRecord>(
                "SELECT * FROM PracticeAttempts WHERE ProfileId = ? ORDER BY Date", profileId);
        }

        /// <summary>
        /// Every song the profile has played: picked, or has a performance for. Newest first, one entry per
        /// song key (several charts of one song count as one).
        /// </summary>
        public static List<PlayedSong> GetPlayedSongs(Guid profileId)
        {
            var result = new Dictionary<string, PlayedSong>(StringComparer.Ordinal);
            if (_db == null) return new List<PlayedSong>();

            void Add(string key, byte[] checksum, DateTime date)
            {
                if (string.IsNullOrEmpty(key)) return;
                if (!result.TryGetValue(key, out var played))
                {
                    result.Add(key, played = new PlayedSong { SongKey = key, LastPlayed = date });
                }

                if (date > played.LastPlayed) played.LastPlayed = date;
                if (checksum != null) played.Checksums.Add(HashWrapper.Create(checksum));
            }

            foreach (var pick in GetPicks(profileId)) Add(pick.SongKey, pick.SongChecksum, pick.Date);
            foreach (var row in _db.Query<PerformanceRecord>(
                "SELECT SongKey, SongChecksum, Date FROM Performances WHERE ProfileId = ?", profileId))
            {
                Add(row.SongKey, row.SongChecksum, row.Date);
            }

            return result.Values.OrderByDescending(p => p.LastPlayed).ToList();
        }

        #endregion

        #region Who's playing (per instrument connection)

        /// <summary>The profile last used on this instrument connection, if it still exists.</summary>
        public static Guid? GetConnectionProfile(Guid connectionId)
        {
            if (_db == null) return null;

            var row = _db.Find<ConnectionProfileRecord>(connectionId);
            return row != null && Get(row.ProfileId) != null ? row.ProfileId : null;
        }

        /// <summary>Remembers (or, with null, forgets) the profile playing through this connection.</summary>
        public static void SetConnectionProfile(Guid connectionId, Guid? profileId)
        {
            if (_db == null) return;

            if (profileId.HasValue)
            {
                _db.InsertOrReplace(new ConnectionProfileRecord { ConnectionId = connectionId, ProfileId = profileId.Value });
            }
            else
            {
                _db.Delete<ConnectionProfileRecord>(connectionId);
            }

            Changed();
        }

        #endregion

        #region people.json migration (qol/people, 3626a121)

        private sealed class LegacyPerson
        {
            [JsonProperty("id")]
            public Guid Id;
            [JsonProperty("name")]
            public string Name;
            [JsonProperty("connections")]
            public List<Guid> Connections;
        }

        /// <summary>
        /// One time: the people of the earlier people↔connection design become profiles (same id and name, no
        /// onboarding answers), and each person's connections default to them in "Who's playing?". The files
        /// are renamed to *.migrated so this runs once.
        /// </summary>
        private static void MigratePeopleJson()
        {
            string path = Path.Combine(PathHelper.PersistentDataPath, PEOPLE_FILE);
            if (!File.Exists(path)) return;

            try
            {
                var people = JsonConvert.DeserializeObject<List<LegacyPerson>>(File.ReadAllText(path)) ??
                    new List<LegacyPerson>();
                var names = _db.Table<ProfileRecord>().ToList().Select(p => p.Name).ToList();
                int migrated = 0;

                _db.RunInTransaction(() =>
                {
                    foreach (var person in people)
                    {
                        string name = ProfileRules.CleanName(person.Name);
                        if (person.Id == Guid.Empty || _db.Find<ProfileRecord>(person.Id) != null ||
                            ProfileRules.ValidateName(name, names) != ProfileFormError.None)
                        {
                            continue;
                        }

                        _db.Insert(new ProfileRecord { Id = person.Id, Name = name, CreatedAt = DateTime.Now });
                        names.Add(name);
                        migrated++;

                        foreach (var connection in person.Connections ?? new List<Guid>())
                        {
                            _db.InsertOrReplace(new ConnectionProfileRecord
                            {
                                ConnectionId = connection,
                                ProfileId = person.Id,
                            });
                        }
                    }
                });

                MoveAside(path);
                MoveAside(Path.Combine(PathHelper.PersistentDataPath, PEOPLE_LAST_VIEW_FILE));

                YargLogger.LogFormatInfo("Profiles: migrated {0} people from people.json.", migrated);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Profiles: could not migrate people.json (left in place).");
            }
        }

        private static void MoveAside(string path)
        {
            if (!File.Exists(path)) return;
            string target = path + MIGRATED_SUFFIX;
            if (File.Exists(target)) File.Delete(target);
            File.Move(path, target);
        }

        #endregion
    }

    /// <summary>A song a profile has picked or played (one per song key).</summary>
    public sealed class PlayedSong
    {
        public string   SongKey;
        public DateTime LastPlayed;
        public readonly HashSet<HashWrapper> Checksums = new();
    }
}
