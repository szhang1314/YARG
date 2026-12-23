using UnityEngine;
using UnityEngine.AddressableAssets;
using YARG.Core.Engine.Vocals;
using YARG.Helpers.Extensions;

namespace YARG.Menu.ScoreScreen
{
    public class VocalsScoreCard : ScoreCard<VocalsStats>
    {
        public override void SetCardContents()
        {
            base.SetCardContents();

            // Set background icon
            _instrumentIcon.sprite = Addressables
                .LoadAssetAsync<Sprite>($"InstrumentIcons[{Player.Profile.CurrentInstrument.ToResourceName()}]")
                .WaitForCompletion();
        }

        // Vocals only has advanced stats with combo scoring
        public override bool HasAdvancedStats => Scorer != null;

        public override void SetAdvancedStatsShown(bool showAdvanced)
        {
            if (HasAdvancedStats)
            {
                base.SetAdvancedStatsShown(showAdvanced);
            }
        }
    }
}