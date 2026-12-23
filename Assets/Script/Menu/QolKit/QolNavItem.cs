using System;
using UnityEngine.EventSystems;
using YARG.Menu.Navigation;

namespace YARG.Menu.QolKit
{
    /// <summary>
    /// QoL kit: a navigatable element built in code (a list row, a filter chip).
    /// Green/Enter calls <see cref="Confirmed"/>; Left/Right (and right-click) call <see cref="Adjusted"/>.
    /// </summary>
    public sealed class QolNavItem : NavigatableBehaviour
    {
        public Action Confirmed;
        public Action<int> Adjusted;
        public Action<bool> SelectedChanged;

        /// <summary>
        /// When true a left click also confirms (filter chips); when false it only selects (result rows,
        /// which have their own Download button).
        /// </summary>
        public bool ConfirmOnClick;

        public override void OnPointerDown(PointerEventData eventData)
        {
            base.OnPointerDown(eventData);

            if (!ConfirmOnClick) return;

            if (eventData.button == PointerEventData.InputButton.Right && Adjusted != null)
            {
                Adjusted(-1);
            }
            else if (eventData.button == PointerEventData.InputButton.Left)
            {
                Confirm();
            }
        }

        public override void Confirm()
        {
            Confirmed?.Invoke();
        }

        public void Adjust(int direction)
        {
            Adjusted?.Invoke(direction);
        }

        protected override void OnSelectionChanged(bool selected)
        {
            base.OnSelectionChanged(selected);
            SelectedChanged?.Invoke(selected);
        }
    }
}
