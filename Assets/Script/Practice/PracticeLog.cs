using System;
using System.Collections.Generic;
using System.IO;
using SQLite;
using YARG.Core.Logging;
using YARG.Helpers;

namespace YARG.Practice
{
    /// <summary>
    /// The practice log (QoL): every practice loop of every player, read by Practice Improvement. It is the
    /// table <c>PracticeAttempts</c> of <c>&lt;persistent data&gt;/profiles.db</c>, the file of the profiles this
    /// fork once had (qol/profiles). That file stays as it is: its other tables (Profiles, Seeds, Picks,
    /// Performances, ConnectionProfiles, Meta) are no longer written, and nothing in it is deleted. Only Picks is
    /// still read, by the library's Recommended sort (<see cref="YARG.Song.Recommendations.OldPicks"/>).
    /// Attempts are logged without a person, and the ones logged for a profile before count like the others.
    /// Separate from <c>scores.db</c>. Main thread only.
    /// </summary>
    public static class PracticeLog
    {
        private const string FILE_NAME = "profiles.db";

        private static SQLiteConnection _db;

        public static bool IsReady => _db != null;

        public static void Init()
        {
            try
            {
                _db = new SQLiteConnection(Path.Combine(PathHelper.PersistentDataPath, FILE_NAME));
                _db.CreateTable<PracticeAttemptRecord>();
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Practice log: could not open profiles.db.");
                _db = null;
            }
        }

        public static void Destroy()
        {
            _db?.Dispose();
            _db = null;
        }

        public static void Record(IReadOnlyCollection<PracticeAttemptRecord> attempts)
        {
            if (_db == null || attempts == null || attempts.Count == 0) return;

            _db.InsertAll(attempts);
        }

        /// <summary>Every practice attempt, oldest first, whoever played.</summary>
        public static List<PracticeAttemptRecord> GetAttempts()
        {
            if (_db == null) return new List<PracticeAttemptRecord>();

            return _db.Query<PracticeAttemptRecord>("SELECT * FROM PracticeAttempts ORDER BY Date, Id");
        }
    }
}
