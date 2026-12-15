using System;
using UnityEngine;

namespace Game.Foundation.UI
{
    /// <summary>
    /// Lets one confirm sheet (<see cref="UiModal"/>) ask different questions: each <see cref="Ask"/> carries what the
    /// confirm button does this time (delete everything, open the sign-in screen, close a notice).
    /// </summary>
    public sealed class UiConfirmPrompt
    {
        private readonly UiModal modal;
        private Action onConfirm;

        public UiConfirmPrompt(UiModal modal)
        {
            this.modal = modal;
            if (modal != null)
            {
                modal.Confirmed += HandleConfirmed;
                modal.Cancelled += () => onConfirm = null;
            }
        }

        public bool IsVisible => modal != null && modal.IsVisible;

        /// <summary>Shows the sheet; a null <paramref name="cancelText"/> makes it a one-button notice.</summary>
        public void Ask(string title, string message, string confirmText, string cancelText, Action confirmed, Color? titleColor = null)
        {
            if (modal == null)
            {
                return;
            }

            onConfirm = confirmed;
            modal.SetTitleColor(titleColor);
            modal.Show(title, message, confirmText, cancelText);
        }

        public void Hide()
        {
            onConfirm = null;
            if (modal != null && modal.gameObject.activeSelf)
            {
                modal.Hide();
            }
        }

        private void HandleConfirmed()
        {
            Action action = onConfirm;
            onConfirm = null;
            action?.Invoke();
        }
    }
}
