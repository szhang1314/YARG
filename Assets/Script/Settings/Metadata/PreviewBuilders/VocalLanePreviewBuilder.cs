using Cysharp.Threading.Tasks;
using UnityEngine;
using YARG.Settings.Preview;

namespace YARG.Settings.Metadata
{
    /// <summary>
    /// Adds a live preview of the vocal lane (<see cref="VocalLanePreview"/>) across the top of another
    /// preview, matching where the vocal lane sits above the highways in game.
    /// </summary>
    public class VocalLanePreviewBuilder : IPreviewBuilder
    {
        private readonly IPreviewBuilder _inner;

        public VocalLanePreviewBuilder(IPreviewBuilder inner = null)
        {
            _inner = inner;
        }

        public UniTask BuildPreviewWorld(Transform worldContainer)
        {
            return _inner?.BuildPreviewWorld(worldContainer) ?? UniTask.CompletedTask;
        }

        public async UniTask BuildPreviewUI(Transform uiContainer)
        {
            if (_inner is not null)
            {
                await _inner.BuildPreviewUI(uiContainer);
            }

            // The preview may have been destroyed while the inner preview was waiting
            if (uiContainer == null)
            {
                return;
            }

            VocalLanePreview.Create(uiContainer);
        }
    }
}
