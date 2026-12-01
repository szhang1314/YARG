using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using YARG.Core.Logging;
using YARG.Helpers;

namespace YARG.Downloads
{
    /// <summary>
    /// The community packs list: the public Google Sheet "Clone Hero Songs, Setlists, and Backgrounds/Highways
    /// Master List", read without an API key from its HTML view (the CSV export drops the links; the xlsx/html
    /// exports and pubhtml need a sign-in). Browse-only: packs are mostly Google Drive folders, which can't be
    /// downloaded without an API key (and hit quota limits), so each one opens in the browser.
    /// The parsed sheet is cached for a day under the persistent data path (3 requests per day at most).
    /// </summary>
    public sealed class PackSheetSource
    {
        public const string SHEET_ID = "13B823ukxdVMocowo1s5XnT3tzciOfruhUVePENKc01o";
        public const string SHEET_URL = "https://docs.google.com/spreadsheets/d/" + SHEET_ID + "/htmlview";

        private const string SITE = "Google Sheets";
        private static readonly TimeSpan CacheLifetime = TimeSpan.FromDays(1);

        /// <summary>Used when the tab list can't be read from the sheet page.</summary>
        private static readonly (string Name, string Gid)[] KnownTabs =
        {
            ("Games, Setlists, & Charter Drives", "1870223413"),
            ("Discographies, Albums, & Misc. Content", "522565498"),
        };

        private static string CachePath =>
            Path.Combine(PathHelper.PersistentDataPath, "chart_downloads", "packs_sheet.json");

        public sealed class Result
        {
            public PackSheet Sheet;
            /// <summary>The sheet couldn't be fetched, so this is an older cached copy.</summary>
            public bool Stale;
            /// <summary>Why the fetch failed, when <see cref="Stale"/>.</summary>
            public string Error;
        }

        /// <param name="refresh">Fetch even if the cache is less than a day old.</param>
        /// <exception cref="ChartSourceException">Nothing cached and the sheet can't be fetched or read.</exception>
        public async UniTask<Result> LoadAsync(bool refresh, CancellationToken cancellationToken)
        {
            var cached = await UniTask.RunOnThreadPool(ReadCache, cancellationToken: cancellationToken);
            if (!refresh && cached != null && DateTime.UtcNow - cached.FetchedUtc < CacheLifetime)
            {
                return new Result { Sheet = cached };
            }

            try
            {
                var sheet = await Fetch(cancellationToken);
                await UniTask.RunOnThreadPool(() => WriteCache(sheet), cancellationToken: cancellationToken);
                return new Result { Sheet = sheet };
            }
            catch (Exception ex) when (ex is not OperationCanceledException && cached != null)
            {
                YargLogger.LogFormatWarning("Could not refresh the packs sheet ({0}); using the cached copy.", ex.Message);
                return new Result { Sheet = cached, Stale = true, Error = ex.Message };
            }
        }

        private static async UniTask<PackSheet> Fetch(CancellationToken cancellationToken)
        {
            List<(string Name, string Gid)> tabs;
            try
            {
                string page = await ChartHttp.WithRetries(() => ChartHttp.GetTextAsync(SHEET_URL, SITE, cancellationToken),
                    SITE, cancellationToken);
                tabs = PackSheetParser.ParseTabs(page);
            }
            catch (ChartSourceException ex)
            {
                YargLogger.LogFormatWarning("Could not read the packs sheet's tab list ({0}).", ex.Message);
                tabs = new List<(string, string)>();
            }

            if (tabs.Count == 0)
            {
                tabs.AddRange(KnownTabs);
            }

            var sheet = new PackSheet { FetchedUtc = DateTime.UtcNow };
            foreach (var (name, gid) in tabs)
            {
                string url = $"https://docs.google.com/spreadsheets/d/{SHEET_ID}/htmlview/sheet?headers=false&gid={gid}";
                string html = await ChartHttp.WithRetries(() => ChartHttp.GetTextAsync(url, SITE, cancellationToken),
                    SITE, cancellationToken);

                var sections = await UniTask.RunOnThreadPool(() => PackSheetParser.ParseTab(html, name),
                    cancellationToken: cancellationToken);
                sheet.Sections.AddRange(sections);
            }

            PackSheetParser.DedupeLoose(sheet.Sections);
            if (sheet.PackCount == 0)
            {
                throw new ChartSourceException("No packs were found on the sheet (its layout may have changed).");
            }

            return sheet;
        }

        private static PackSheet ReadCache()
        {
            try
            {
                string path = CachePath;
                if (!File.Exists(path)) return null;

                var sheet = JsonConvert.DeserializeObject<PackSheet>(File.ReadAllText(path));
                return sheet is { Sections: { Count: > 0 } } ? sheet : null;
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Could not read the cached packs sheet");
                return null;
            }
        }

        private static void WriteCache(PackSheet sheet)
        {
            try
            {
                string path = CachePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temp = path + ".tmp";
                File.WriteAllText(temp, JsonConvert.SerializeObject(sheet, Formatting.Indented));
                if (File.Exists(path)) File.Delete(path);
                File.Move(temp, path);
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Could not cache the packs sheet");
            }
        }
    }
}
