using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace YARG.Menu.QolKit
{
    /// <summary>
    /// QoL kit: the stock round button (a clone of the Profiles sidebar's "Edit Profile": Button.png art, its
    /// selection outline, Barlow Bold upper-case label). Colours follow <see cref="ColoredButton"/>'s rule: the
    /// art takes the background colour, the label the best text colour for it.
    /// <para>The button art is the clone's root, so callers position <c>button.transform</c> directly.</para>
    /// </summary>
    public static class QolButton
    {
        /// <param name="parent">Null leaves the button in the kit's inactive staging object.</param>
        public static Button Create(string name, Transform parent, Color background, UnityAction onClick,
            out TextMeshProUGUI label, float? fontSize = null)
        {
            Button button = null;
            label = null;

            var clone = QolStock.CloneInactive(QolStock.RoundButton != null ? QolStock.RoundButton.gameObject : null,
                name);
            if (clone != null)
            {
                var art = clone.transform.Find("Button");
                label = clone.GetComponentInChildren<TextMeshProUGUI>(true);
                button = art != null ? art.GetComponent<Button>() : null;
                if (button != null && label != null)
                {
                    // Lift the art out of the wrapper so the button is the root, the label inside it
                    art.SetParent(QolStock.Staging, false);
                    art.name = name;
                    label.transform.SetParent(art, false);
                    label.rectTransform.Fill(8, 0, 8, 0);
                    Object.DestroyImmediate(clone);
                }
                else
                {
                    Object.DestroyImmediate(clone);
                    button = null;
                }
            }

            if (button == null)
            {
                var rect = QolLayout.Rect(name, QolStock.Staging);
                var image = rect.gameObject.AddComponent<Image>();
                button = rect.gameObject.AddComponent<Button>();
                button.targetGraphic = image;
                label = QolText.Create("Text", rect, QolTextStyle.Button, TextAlignmentOptions.Center);
                label.rectTransform.Fill(8, 0, 8, 0);
            }

            var buttonRect = (RectTransform) button.transform;
            buttonRect.anchorMin = buttonRect.anchorMax = new Vector2(0.5f, 0.5f);
            buttonRect.sizeDelta = new Vector2(300f, 50f);

            QolText.Apply(label, QolTextStyle.Button, fontSize);
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;

            button.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
            button.onClick.AddListener(() =>
            {
                // A clicked button stays "selected" and the UI submit action (Enter) would click it again;
                // menu navigation handles Enter instead
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            });
            if (onClick != null) button.onClick.AddListener(onClick);

            SetColor(button, label, background);
            if (parent != null) QolStock.Place(button.gameObject, parent);
            return button;
        }

        /// <summary>
        /// A navigatable chip (filter, option) in the round button style: dark art, and the stock button selection
        /// outline as its selection highlight. Left/Right and clicks go through the returned item.
        /// </summary>
        public static QolNavItem CreateChip(string name, Transform parent, out TextMeshProUGUI label,
            float? fontSize = null)
        {
            // Built in staging: the navigatable needs its selected visual before it wakes up
            var button = Create(name, null, QolColors.ButtonDark, null, out label, fontSize);
            var outline = button.transform.Find("Selection Outline");
            GameObject selected;
            if (outline != null)
            {
                selected = outline.gameObject;
                selected.GetComponent<Image>().color = QolColors.ButtonSecondary;
            }
            else
            {
                var rect = QolLayout.Rect("Selection Outline", button.transform).Fill(-4, -4, -4, -4);
                rect.gameObject.AddComponent<Image>().color = QolColors.Faint(0.25f);
                selected = rect.gameObject;
            }

            selected.SetActive(false);
            var item = button.gameObject.AddComponent<QolNavItem>();
            item.SetSelectedVisual(selected);
            QolStock.Place(button.gameObject, parent);
            return item;
        }

        /// <summary>Recolours the button (and its selection outline) and its label (stock rule).</summary>
        public static void SetColor(Button button, TextMeshProUGUI label, Color background)
        {
            foreach (var image in button.GetComponentsInChildren<Image>(true))
            {
                image.color = background;
            }

            if (label != null) label.color = QolColors.TextOn(background);
        }
    }
}
