using System;
using System.IO;
using System.Threading.Tasks;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Settings;

namespace YARG.Song.Recommendations
{
    /// <summary>
    /// Loads <see cref="SimilarityData"/> in the background and reloads it when the file changes.
    /// Default location: <c>&lt;persistent data&gt;/recommendations/similarity.json</c>; the hidden setting
    /// <c>RecommendationsDataPath</c> in settings.json overrides it. A missing or broken file just means
    /// <see cref="Current"/> stays null, and recommendations use their offline fallback.
    /// </summary>
    public static class SimilarityStore
    {
        public const string FOLDER_NAME = "recommendations";
        public const string FILE_NAME   = "similarity.json";

        private static volatile SimilarityData _current;
        private static volatile bool _loading;
        private static volatile int _loadCount;

        private static string   _lastAttemptPath;
        private static DateTime _lastAttemptWrite;

        public static SimilarityData Current => _current;
        public static bool IsLoading => _loading;

        /// <summary>Incremented each time a load finishes (successfully or not).</summary>
        public static int LoadCount => _loadCount;

        public static string DefaultPath => Path.Combine(PathHelper.PersistentDataPath, FOLDER_NAME, FILE_NAME);

        public static string ResolvePath()
        {
            string custom = SettingsManager.Settings?.RecommendationsDataPath;
            if (!string.IsNullOrWhiteSpace(custom))
            {
                custom = custom.Trim().Trim('"');
                // A folder works too
                return Directory.Exists(custom) ? Path.Combine(custom, FILE_NAME) : custom;
            }

            return DefaultPath;
        }

        /// <summary>
        /// Starts a background (re)load if the file appeared, changed or moved since the last attempt.
        /// Cheap enough to call every time the library opens.
        /// </summary>
        public static void EnsureLoaded()
        {
            if (_loading) return;

            string path;
            DateTime lastWrite;
            try
            {
                path = ResolvePath();
                if (!File.Exists(path))
                {
                    if (_current != null || _lastAttemptPath != path)
                    {
                        YargLogger.LogFormatInfo("Recommendations: no similarity data at {0}; using the offline fallback.", path);
                    }
                    _current = null;
                    _lastAttemptPath = path;
                    _lastAttemptWrite = default;
                    return;
                }
                lastWrite = File.GetLastWriteTimeUtc(path);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Recommendations: could not check the similarity data path.");
                return;
            }

            if (path == _lastAttemptPath && lastWrite == _lastAttemptWrite)
            {
                return;
            }

            _lastAttemptPath = path;
            _lastAttemptWrite = lastWrite;
            _loading = true;

            Task.Run(() =>
            {
                try
                {
                    var data = SimilarityData.Load(path);
                    if (data.Version > SimilarityData.SUPPORTED_VERSION)
                    {
                        YargLogger.LogFormatWarning(
                            "Recommendations: similarity.json version {0} is newer than {1}; reading it anyway.",
                            data.Version, SimilarityData.SUPPORTED_VERSION);
                    }

                    _current = data;
                    YargLogger.LogFormatInfo<int, string>("Recommendations: loaded {0} songs from {1}.",
                        data.Songs.Count, path);
                }
                catch (Exception e)
                {
                    _current = null;
                    YargLogger.LogException(e, $"Recommendations: failed to read {path}; using the offline fallback.");
                }
                finally
                {
                    _loadCount++;
                    _loading = false;
                }
            });
        }
    }
}
