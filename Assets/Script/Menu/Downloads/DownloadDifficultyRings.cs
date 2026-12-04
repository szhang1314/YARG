using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Song;
using YARG.Downloads;
using YARG.Core.Logging;
using YARG.Menu.MusicLibrary;
using YARG.Menu.QolKit;

namespace YARG.Menu.Downloads
{
    /// <summary>
    /// QoL: a downloadable chart's difficulties drawn with Quickplay's own difficulty rings, in the same ten slots
    /// as the Quickplay sidebar (missing parts dimmed). Parts Quickplay has no ring for (GHL) are returned as text.
    /// </summary>
    public sealed class DownloadDifficultyRings
    {
        private const int SLOTS = 10;
        private const float RING_SIZE = 48f;

        private readonly List<DifficultyRing> _rings = new();

        public bool Available => _rings.Count == SLOTS;

        /// <summary>Two rows of five rings filling <paramref name="parent"/>; does nothing without the stock ring.</summary>
        public static DownloadDifficultyRings Create(RectTransform parent)
        {
            var rings = new DownloadDifficultyRings();
            var prefab = FindRingPrefab();
            if (prefab == null)
            {
                return rings;
            }

            for (int row = 0; row < 2; row++)
            {
                var rowRect = QolLayout.Rect(row == 0 ? "Top Rings" : "Bottom Rings", parent);
                rowRect.anchorMin = new Vector2(0f, row == 0 ? 0.5f : 0f);
                rowRect.anchorMax = new Vector2(1f, row == 0 ? 1f : 0.5f);
                rowRect.offsetMin = rowRect.offsetMax = Vector2.zero;

                var layout = rowRect.gameObject.AddComponent<HorizontalLayoutGroup>();
                layout.childAlignment = TextAnchor.MiddleLeft;
                layout.spacing = 8f;
                layout.childControlWidth = layout.childControlHeight = false;
                layout.childForceExpandWidth = layout.childForceExpandHeight = false;

                for (int i = 0; i < 5; i++)
                {
                    // A fixed-size slot; the stock ring is scaled to fit it (layout groups ignore scale)
                    var holder = QolLayout.Rect("Ring Slot", rowRect);
                    holder.sizeDelta = new Vector2(RING_SIZE, RING_SIZE);

                    var clone = QolStock.Clone(prefab, holder, "Difficulty Ring",
                        c => QolStock.KeepUi(c) || c is DifficultyRing);
                    var ring = (RectTransform) clone.transform;
                    ring.anchorMin = ring.anchorMax = ring.pivot = new Vector2(0.5f, 0.5f);
                    ring.anchoredPosition = Vector2.zero;
                    float size = Mathf.Max(ring.rect.width, ring.rect.height);
                    if (size > 0f) ring.localScale = Vector3.one * (RING_SIZE / size);
                    rings._rings.Add(clone.GetComponent<DifficultyRing>());
                }
            }

            return rings;
        }

        /// <summary>Fills the rings from <paramref name="chart"/>; returns the parts that have no ring.</summary>
        public List<ChartPartDifficulty> Show(RemoteChart chart)
        {
            var byPart = new Dictionary<string, int>();
            foreach (var part in chart.Parts)
            {
                byPart[part.Part] = part.Difficulty;
            }

            var used = new HashSet<string>();

            PartValues Values(string part)
            {
                used.Add(part);
                return byPart.TryGetValue(part, out int difficulty) && difficulty >= 0
                    ? new PartValues { SubTracks = 0xFF, Intensity = (sbyte) Mathf.Clamp(difficulty, 0, 127) }
                    : PartValues.Default;
            }

            bool Has(string part) => byPart.TryGetValue(part, out int d) && d >= 0;

            // Same slots and icons as the Quickplay sidebar (Sidebar.UpdateDifficulties)
            Set(0, "guitar", Instrument.FiveFretGuitar, Values("guitar"));
            Set(1, "bass", Instrument.FiveFretBass, Values("bass"));
            if (Has("drums_real")) Set(2, "realDrums", Instrument.ProDrums, Values("drums_real"));
            else Set(2, "drums", Instrument.FourLaneDrums, Values("drums"));
            used.Add("drums");
            used.Add("drums_real");
            Set(3, "keys", Instrument.Keys, Values("keys"));
            Set(4, "vocals", Instrument.Vocals, Values("vocals"));
            if (Has("proguitar")) Set(5, "realGuitar", Instrument.ProGuitar_17Fret, Values("proguitar"));
            else Set(5, "guitarCoop", Instrument.FiveFretCoopGuitar, Values("guitar_coop"));
            used.Add("proguitar");
            used.Add("guitar_coop");
            if (Has("probass")) Set(6, "realBass", Instrument.ProBass_17Fret, Values("probass"));
            else Set(6, "rhythm", Instrument.FiveFretRhythm, Values("rhythm"));
            used.Add("probass");
            used.Add("rhythm");
            Set(7, "eliteDrums", Instrument.EliteDrums, PartValues.Default);
            Set(8, "realKeys", Instrument.ProKeys, Values("prokeys"));
            Set(9, "band", Instrument.Band, Values("band"));

            return chart.Parts.Where(p => p.Difficulty >= 0 && !used.Contains(p.Part)).ToList();
        }

        private void Set(int slot, string icon, Instrument instrument, PartValues values)
        {
            _rings[slot].SetInfo(icon, instrument, values);
        }

        private static GameObject FindRingPrefab()
        {
            foreach (var sidebar in Resources.FindObjectsOfTypeAll<Sidebar>())
            {
                if (!sidebar.gameObject.scene.IsValid()) continue;
                var prefab = QolStock.Field<GameObject>(sidebar, "_difficultyRingPrefab");
                if (prefab != null) return prefab;
            }

            YargLogger.LogWarning("QoL kit: stock difficulty ring not found (downloads fall back to text)");
            return null;
        }
    }
}
