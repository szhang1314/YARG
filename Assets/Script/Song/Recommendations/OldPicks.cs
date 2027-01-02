using System;
using System.Collections.Generic;
using System.IO;
using SQLite;
using YARG.Core.Logging;
using YARG.Helpers;

namespace YARG.Song.Recommendations
{
    /// <summary>
    /// The songs picked while this fork had profiles (qol/profiles), whoever picked them: the table <c>Picks</c>
    /// of <c>&lt;persistent data&gt;/profiles.db</c>. Nothing is added to it any more, so it is read once, and
    /// only read. <see cref="PlayedHistory"/> says which of them count as played.
    /// </summary>
    public static class OldPicks
    {
        public sealed class Row
        {
            public DateTime Date         { get; set; }
            public byte[]   SongChecksum { get; set; }
            public string   SongName     { get; set; }
            public string   SongArtist   { get; set; }
        }

        private static List<Row> _rows;

        /// <summary>Newest first; empty without a profiles.db or without picks in it.</summary>
        public static IReadOnlyList<Row> All => _rows ??= Load();

        private static List<Row> Load()
        {
            try
            {
                string path = Path.Combine(PathHelper.PersistentDataPath, "profiles.db");
                if (!File.Exists(path)) return new List<Row>();

                using var db = new SQLiteConnection(path, SQLiteOpenFlags.ReadOnly);
                // A profiles.db made after the profiles went only has the practice log
                if (db.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'Picks'") == 0)
                {
                    return new List<Row>();
                }

                return db.Query<Row>(
                    "SELECT Date, SongChecksum, SongName, SongArtist FROM Picks ORDER BY Date DESC, Id DESC");
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Recommendations: could not read the old picks in profiles.db.");
                return new List<Row>();
            }
        }
    }
}
