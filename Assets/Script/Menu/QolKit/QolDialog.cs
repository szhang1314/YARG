using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace YARG.Menu.QolKit
{
    /// <summary>
    /// QoL kit: the game's own dialog (a clone of the message dialog: the tint over the menu, the rounded frame, the
    /// centred upper-case title and the row of buttons), emptied, for popups with fields no stock dialog has.
    /// </summary>
    public sealed class QolDialog
    {
        private const string TITLE = "Title";
        private const string CONTENT = "Content";
        private const string BUTTONS = "Dialog Button Container";

        private RectTransform _buttons;

        /// <summary>A long title gets smaller, then ends with an ellipsis; it keeps to one line.</summary>
        public TextMeshProUGUI Title { get; private set; }

        /// <summary>The area between the title and the buttons, 1220 x 405 on a full screen.</summary>
        public RectTransform Content { get; private set; }

        /// <summary>A dialog filling <paramref name="parent"/>. Its tint keeps clicks off what is behind it.</summary>
        public static QolDialog Create(string name, Transform parent)
        {
            var clone = QolStock.CloneInactive(QolStock.Dialog, name);
            var root = clone != null ? (RectTransform) clone.transform : Plain(name);
            var frame = root.Find("Base");
            var dialog = new QolDialog
            {
                Title = frame.Find(TITLE).GetComponent<TextMeshProUGUI>(),
                Content = (RectTransform) frame.Find(CONTENT),
                _buttons = (RectTransform) frame.Find(BUTTONS),
            };

            QolStock.DestroyChildren(dialog.Content);
            QolStock.DestroyChildren(dialog._buttons);

            var title = dialog.Title;
            title.textWrappingMode = TextWrappingModes.NoWrap;
            title.overflowMode = TextOverflowModes.Ellipsis;
            title.enableAutoSizing = true;
            title.fontSizeMax = title.fontSize;
            title.fontSizeMin = title.fontSize * 0.6f;
            title.parseCtrlCharacters = false;

            QolStock.Place(root.gameObject, parent);
            root.Fill();
            return dialog;
        }

        /// <summary>Adds a button to the row (all are equally wide), in the order they are added.</summary>
        public Button AddButton(string name, string text, Color color, UnityAction onClick)
        {
            var button = QolButton.Create(name, _buttons, color, onClick, out var label);
            label.text = text;
            return button;
        }

        /// <summary>The same parts at the stock places, without the stock art.</summary>
        private static RectTransform Plain(string name)
        {
            var root = QolLayout.Rect(name, QolStock.Staging).Fill();
            root.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.5f);

            var frame = QolLayout.Rect("Base", root).Fill(300, 200, 300, 200);
            frame.gameObject.AddComponent<Image>().color = QolColors.ButtonDark;
            QolText.Create(TITLE, frame, QolTextStyle.PanelTitle, TextAlignmentOptions.Center).rectTransform
                .TopStrip(50, 50, 50, 50);
            QolLayout.Rect(CONTENT, frame).Fill(50, 125, 50, 150);
            QolLayout.Row(QolLayout.Rect(BUTTONS, frame).BottomStrip(50, 50, 50, 50), 25, true);
            return root;
        }
    }
}
