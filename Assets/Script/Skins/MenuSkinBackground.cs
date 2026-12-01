using System.IO;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;
using YARG.Core.Logging;

namespace YARG.Skins
{
    /// <summary>
    /// Draws the selected menu skin's background over YARG's 3D menu backdrop and under every menu.
    /// Added at runtime by <see cref="YARG.Menu.Main.MainMenuBackground"/> in the menu scene. It is an overlay
    /// canvas with a negative sorting order: overlay canvases draw after cameras, lowest order first, and the
    /// menus' own canvases use 0 and up.
    /// </summary>
    public class MenuSkinBackground : MonoBehaviour
    {
        private const int SORTING_ORDER = -100;

        private GameObject         _root;
        private RawImage           _image;
        private AspectRatioFitter  _fitter;
        private Image              _dim;
        private VideoPlayer        _video;
        private Texture2D          _texture;
        private RenderTexture      _renderTexture;

        private void Awake()
        {
            MenuSkinManager.EnsureExampleSkin();
            MenuSkinManager.SkinChanged += Refresh;
            Refresh();
        }

        private void OnDestroy()
        {
            MenuSkinManager.SkinChanged -= Refresh;
            Clear();
        }

        private void Refresh()
        {
            Clear();

            var skin = MenuSkinManager.Current;
            if (skin?.BackgroundPath == null || !File.Exists(skin.BackgroundPath))
            {
                return;
            }

            BuildCanvas(skin.BackgroundDim);

            if (skin.BackgroundIsVideo)
            {
                PlayVideo(skin.BackgroundPath);
            }
            else
            {
                ShowImage(skin.BackgroundPath);
            }
        }

        private void BuildCanvas(float dim)
        {
            _root = new GameObject("Menu Skin Background", typeof(RectTransform));
            _root.transform.SetParent(transform, false);

            var canvas = _root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SORTING_ORDER;

            // Image: fills the screen, keeping its aspect ratio (cropped, never stretched)
            var imageObject = new GameObject("Image", typeof(RectTransform));
            imageObject.transform.SetParent(_root.transform, false);
            _image = imageObject.AddComponent<RawImage>();
            _image.raycastTarget = false;
            _image.color = Color.black; // until loaded
            _fitter = imageObject.AddComponent<AspectRatioFitter>();
            _fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            _fitter.aspectRatio = 16f / 9f;

            if (dim > 0f)
            {
                var dimObject = new GameObject("Dim", typeof(RectTransform));
                dimObject.transform.SetParent(_root.transform, false);
                var rect = (RectTransform) dimObject.transform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;
                _dim = dimObject.AddComponent<Image>();
                _dim.raycastTarget = false;
                _dim.color = new Color(0f, 0f, 0f, dim);
            }
        }

        private void ShowImage(string path)
        {
            _texture = new Texture2D(2, 2);
            if (!_texture.LoadImage(File.ReadAllBytes(path)))
            {
                YargLogger.LogFormatWarning("Menu skin: could not decode {0}", path);
                Clear();
                return;
            }

            _texture.wrapMode = TextureWrapMode.Clamp;
            SetTexture(_texture, _texture.width, _texture.height);
        }

        private void PlayVideo(string path)
        {
            _video = _root.AddComponent<VideoPlayer>();
            _video.playOnAwake = false;
            _video.isLooping = true;
            _video.source = VideoSource.Url;
            _video.url = path;
            _video.audioOutputMode = VideoAudioOutputMode.None;
            _video.renderMode = VideoRenderMode.RenderTexture;
            _video.errorReceived += (_, message) =>
                YargLogger.LogWarning($"Menu skin video {path}: {message}");
            _video.prepareCompleted += player =>
            {
                int width = (int) Mathf.Max(player.width, 2);
                int height = (int) Mathf.Max(player.height, 2);
                _renderTexture = new RenderTexture(width, height, 0);
                player.targetTexture = _renderTexture;
                SetTexture(_renderTexture, width, height);
                player.Play();
            };
            _video.Prepare();
        }

        private void SetTexture(Texture texture, int width, int height)
        {
            _image.texture = texture;
            _image.color = Color.white;
            _fitter.aspectRatio = width / (float) height;
        }

        private void Clear()
        {
            if (_video != null)
            {
                _video.Stop();
            }

            if (_root != null)
            {
                Destroy(_root);
            }

            if (_texture != null)
            {
                Destroy(_texture);
            }

            if (_renderTexture != null)
            {
                _renderTexture.Release();
                Destroy(_renderTexture);
            }

            _root = null;
            _image = null;
            _fitter = null;
            _dim = null;
            _video = null;
            _texture = null;
            _renderTexture = null;
        }
    }
}
