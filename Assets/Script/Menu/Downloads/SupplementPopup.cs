using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.Navigation;
using YARG.Menu.QolKit;

namespace YARG.Menu.Downloads
{
    /// <summary>
    /// The "Download + Supplement" popup of the downloads menu: an optional YouTube URL and optional lyrics, then
    /// Start. Built in code with the QoL kit over the whole menu (a dimmed backdrop catches clicks), with its own
    /// navigation scheme: Green = Start, Red = Cancel, Yellow = type the URL, Blue = type the lyrics. While a
    /// field has focus, menu inputs are off (as for the search box); Esc or a click outside ends typing.
    /// </summary>
    public sealed class SupplementPopup : MonoBehaviour
    {
        private const string KEY = "Menu.Downloads.Supplement.";

        private TextMeshProUGUI _title;
        private TMP_InputField _url;
        private TMP_InputField _lyrics;
        private Action<string, string> _onStart;

        private bool _schemePushed;
        private bool _typingSchemePushed;
        private int _typingEndedFrame = -1;

        public bool IsOpen => gameObject.activeSelf;

        public static SupplementPopup Create(Transform parent)
        {
            var root = QolLayout.Rect("Supplement Popup", parent).Fill();
            root.gameObject.SetActive(false);
            var popup = root.gameObject.AddComponent<SupplementPopup>();
            popup.Build(root);
            return popup;
        }

        private void Build(RectTransform root)
        {
            // Dim everything behind, and keep clicks off it
            var backdrop = root.gameObject.AddComponent<Image>();
            backdrop.color = new Color(0f, 0f, 0f, 0.7f);
            backdrop.raycastTarget = true;

            var box = QolLayout.Rect("Box", root);
            box.anchorMin = box.anchorMax = new Vector2(0.5f, 0.5f);
            box.pivot = new Vector2(0.5f, 0.5f);
            box.sizeDelta = new Vector2(1000f, 700f);
            box.anchoredPosition = Vector2.zero;

            var panel = QolPanel.Create("Panel", box, true, 80f);
            _title = panel.Title;
            var body = panel.Body;

            var intro = QolText.Create("Intro", body, QolTextStyle.Body, TextAlignmentOptions.TopLeft, 19);
            intro.rectTransform.TopStrip(16, 84, 30, 30);
            intro.textWrappingMode = TextWrappingModes.Normal;
            intro.text = Localize.Key(KEY + "Intro");

            var urlLabel = QolText.Create("URL Label", body, QolTextStyle.Caption, size: 18);
            urlLabel.rectTransform.TopStrip(104, 28, 30, 30);
            urlLabel.text = Localize.Key(KEY + "UrlLabel");

            _url = QolInput.Create("URL Field", body, Localize.Key(KEY + "UrlPlaceholder"), 20);
            ((RectTransform) _url.transform).TopStrip(134, 56, 30, 30);
            _url.characterLimit = 500;
            _url.onSubmit.AddListener(_ => FocusNextFrame(_lyrics));

            var lyricsLabel = QolText.Create("Lyrics Label", body, QolTextStyle.Caption, size: 18);
            lyricsLabel.rectTransform.TopStrip(204, 28, 30, 30);
            lyricsLabel.text = Localize.Key(KEY + "LyricsLabel");

            _lyrics = QolInput.Create("Lyrics Field", body, Localize.Key(KEY + "LyricsPlaceholder"), 18);
            ((RectTransform) _lyrics.transform).TopStrip(234, 270, 30, 30);
            _lyrics.lineType = TMP_InputField.LineType.MultiLineNewline;
            _lyrics.characterLimit = 0;
            if (_lyrics.textComponent != null)
            {
                _lyrics.textComponent.textWrappingMode = TextWrappingModes.Normal;
                _lyrics.textComponent.alignment = TextAlignmentOptions.TopLeft;
            }
            if (_lyrics.placeholder is TMP_Text placeholder)
            {
                placeholder.textWrappingMode = TextWrappingModes.Normal;
                placeholder.alignment = TextAlignmentOptions.TopLeft;
            }

            var cancel = QolButton.Create("Cancel", body, QolColors.ButtonCancel, Close, out var cancelLabel);
            ((RectTransform) cancel.transform).BottomLeft(30, 24, 220, 56);
            cancelLabel.text = Localize.Key("Menu.Common.Cancel");

            var start = QolButton.Create("Start", body, QolColors.ButtonPrimary, Submit, out var startLabel);
            var startRect = (RectTransform) start.transform;
            startRect.anchorMin = startRect.anchorMax = new Vector2(1f, 0f);
            startRect.pivot = new Vector2(1f, 0f);
            startRect.sizeDelta = new Vector2(260f, 56f);
            startRect.anchoredPosition = new Vector2(-30f, 24f);
            startLabel.text = Localize.Key(KEY + "Start");
        }

        /// <param name="title">The popup's heading (the song, or "Download + Supplement").</param>
        /// <param name="onStart">Gets the trimmed URL and lyrics (either may be empty).</param>
        public void Show(string title, Action<string, string> onStart)
        {
            _title.text = title;
            _onStart = onStart;
            _url.text = string.Empty;
            _lyrics.text = string.Empty;

            gameObject.SetActive(true);
            transform.SetAsLastSibling();

            Navigator.Instance.PushScheme(BuildScheme());
            _schemePushed = true;
        }

        public void Close()
        {
            if (!IsOpen) return;

            EndTyping();
            if (_schemePushed)
            {
                Navigator.Instance?.PopScheme();
                _schemePushed = false;
            }

            _onStart = null;
            gameObject.SetActive(false);
        }

        private void Submit()
        {
            var onStart = _onStart;
            string url = _url.text.Trim();
            string lyrics = _lyrics.text.Trim();
            Close();
            onStart?.Invoke(url, lyrics);
        }

        private NavigationScheme BuildScheme()
        {
            return new NavigationScheme(new List<NavigationScheme.Entry>
            {
                new(MenuAction.Green, KEY + "Start", Submit),
                new(MenuAction.Red, "Menu.Common.Cancel", Close),
                new(MenuAction.Yellow, KEY + "TypeUrl", () => FocusNextFrame(_url)),
                new(MenuAction.Blue, KEY + "TypeLyrics", () => FocusNextFrame(_lyrics)),
            }, false);
        }

        private void OnDisable()
        {
            // The menu was left (or destroyed) with the popup open
            EndTyping();
            if (_schemePushed)
            {
                Navigator.Instance?.PopScheme();
                _schemePushed = false;
            }
        }

        private void Update()
        {
            // Menu inputs are off while typing, so "1"-"5", Enter or Backspace don't also press buttons
            if (_url.isFocused || _lyrics.isFocused)
            {
                _typingEndedFrame = -1;
                if (!_typingSchemePushed)
                {
                    Navigator.Instance.PushScheme(NavigationScheme.Empty);
                    _typingSchemePushed = true;
                }
                return;
            }

            if (!_typingSchemePushed) return;

            // Wait a frame so the key that ended typing isn't also seen as a menu action
            if (_typingEndedFrame < 0)
            {
                _typingEndedFrame = Time.frameCount;
                return;
            }

            if (Time.frameCount > _typingEndedFrame + 1)
            {
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
                EndTyping();
            }
        }

        private void EndTyping()
        {
            if (!_typingSchemePushed) return;
            Navigator.Instance?.PopScheme();
            _typingSchemePushed = false;
            _typingEndedFrame = -1;
        }

        private async void FocusNextFrame(TMP_InputField field)
        {
            // Let the key press that asked for this pass first, so it isn't typed into the box
            await Cysharp.Threading.Tasks.UniTask.NextFrame();
            if (this == null || !IsOpen) return;

            field.Select();
            field.ActivateInputField();
        }
    }
}
