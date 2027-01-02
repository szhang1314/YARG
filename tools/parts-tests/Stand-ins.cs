// What the tested files need from the parts of the game that only run inside Unity: the same names, as little as possible.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using YARG.Downloads;

namespace YARG.Downloads
{
    public interface IChartSource
    {
        string Name { get; }
    }

    public sealed class TestSource : IChartSource
    {
        public string Name { get; set; }
    }

    public enum SupplementState { Queued, Running, Done, Failed, Cancelled }

    public sealed class SupplementJob
    {
        public SupplementState State;
        public SupplementOutcome Outcome;
    }

    /// <summary>The members of the real job (ChartDownloadQueue.cs) that ChartPartsText reads, for an installed chart.</summary>
    public sealed class ChartDownloadJob
    {
        public RemoteChart Chart;
        public bool IsPlayable = true;
        public bool CanSupplement;
        public SupplementJob Supplement;
        public IReadOnlyDictionary<string, int> Found;
        public IReadOnlyList<string> NotThere => ChartPartsCheck.NotThere(Chart.Parts, Found);
        public IReadOnlyList<string> NotListed => ChartPartsCheck.NotListed(Chart.Parts, Found);
    }
}

namespace YARG.Localization
{
    /// <summary>The texts of the real en-US.json; an unknown key is an error here.</summary>
    public static class Localize
    {
        public static JObject Texts;

        public static string Key(string key)
        {
            return (string) Texts.SelectToken(key) ?? throw new InvalidDataException("No text for " + key);
        }

        public static string KeyFormat(string key, params object[] values) => string.Format(Key(key), values);

        public static string List(IEnumerable<string> elements)
        {
            var all = elements.ToArray();
            if (all.Length < 2) return string.Concat(all);
            return string.Join(Key("Language.ListDelimiter.Default"), all.Take(all.Length - 1)) +
                Key("Language.ListDelimiter." + (all.Length == 2 ? "TwoItem" : "Last")) + all[^1];
        }
    }
}
