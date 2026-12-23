using System;
using System.Text;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Dialogs;
using YARG.Menu.Persistent;

namespace YARG.Integration.RemotePlay
{
    /// <summary>
    /// The main menu's Remote Play dialog: starts the session, then shows the join QR code,
    /// link and who has joined, refreshed every second. "Close" leaves the session running
    /// (reopen it from the menu); "Stop Session" ends it.
    /// </summary>
    public static class RemotePlayDialog
    {
        private const float QR_SIZE = 260f;
        private const float REFRESH_S = 1f;

        private static bool _busy;

        public static void Open()
        {
            if (_busy || DialogManager.Instance.IsDialogShowing) return;

            OpenAsync().Forget();
        }

        private static async UniTaskVoid OpenAsync()
        {
            _busy = true;
            try
            {
                var dialog = DialogManager.Instance.ShowMessage(
                    Localize.Key("Menu.Dialog.RemotePlay.Title"),
                    Localize.Key("Menu.Dialog.RemotePlay.Starting"));

                string error = await RemotePlaySession.Start();
                if (dialog == null) return;   // closed while starting

                if (error != null)
                {
                    dialog.Message.text = error;
                    dialog.Message.color = MenuData.Colors.NavigationRed;
                    return;
                }

                AddStopButton(dialog);
                var qr = AddQrImage(dialog);
                var texture = await RemotePlaySession.GetJoinQr();
                if (dialog != null) qr.texture = texture;

                while (dialog != null)
                {
                    var status = await RemotePlaySession.GetStatus();
                    if (dialog == null) break;

                    dialog.Message.text = status != null
                        ? Describe(status)
                        : Localize.Key("Menu.Dialog.RemotePlay.HostGone");

                    await UniTask.Delay(TimeSpan.FromSeconds(REFRESH_S), ignoreTimeScale: true);
                }

                if (texture != null) UnityEngine.Object.Destroy(texture);
            }
            finally
            {
                _busy = false;
            }
        }

        private static void AddStopButton(MessageDialog dialog)
        {
            dialog.AddDialogButton("Menu.Dialog.RemotePlay.Stop", MenuData.Colors.BrightButton, () =>
            {
                DialogManager.Instance.ClearDialog();
                RemotePlaySession.Stop().Forget();
            });
        }

        /// <summary>
        /// The QR code sits at the right edge of the message, which gets a matching right margin
        /// and minimum height, so it works whatever layout the message prefab uses.
        /// </summary>
        private static RawImage AddQrImage(MessageDialog dialog)
        {
            var message = dialog.Message;
            var go = new GameObject("Remote Play QR", typeof(RectTransform), typeof(RawImage));
            var rect = (RectTransform) go.transform;
            rect.SetParent(message.rectTransform, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 0.5f);
            rect.sizeDelta = new Vector2(QR_SIZE, QR_SIZE);
            rect.anchoredPosition = Vector2.zero;

            message.margin = new Vector4(0f, 0f, QR_SIZE + 24f, 0f);
            if (!message.TryGetComponent<LayoutElement>(out var layout))
            {
                layout = message.gameObject.AddComponent<LayoutElement>();
            }
            layout.minHeight = Mathf.Max(layout.minHeight, QR_SIZE);
            message.alignment = TextAlignmentOptions.MidlineLeft;

            return go.GetComponent<RawImage>();
        }

        private static string Describe(RemotePlaySession.Status status)
        {
            var sb = new StringBuilder();
            sb.AppendLine(Localize.Key("Menu.Dialog.RemotePlay.ScanToJoin"));
            // Only the address the QR code encodes (the host's default-route one); the others
            // are usually virtual adapters (WSL, Hyper-V, VPN) that phones can't reach.
            if (status.JoinUrls.Count > 0)
            {
                sb.Append("<b><noparse>").Append(status.JoinUrls[0]).AppendLine("</noparse></b>");
            }

            sb.AppendLine();
            if (status.Players.Count == 0)
            {
                sb.AppendLine(Localize.Key("Menu.Dialog.RemotePlay.NoPlayers"));
            }
            else
            {
                sb.AppendLine(Localize.Key("Menu.Dialog.RemotePlay.Players"));
                foreach (var p in status.Players)
                {
                    sb.Append("  ").Append("<noparse>").Append(p.Name).Append("</noparse>")
                        .Append(" - ").Append(p.Instrument == "drums" ? "Drums" : "Keys");
                    if (!p.Connected) sb.Append(" <alpha=#80>(reconnecting)");
                    sb.AppendLine("<alpha=#FF>");
                }
            }

            if (!status.GameConnected)
            {
                sb.AppendLine().AppendLine(Localize.Key("Menu.Dialog.RemotePlay.Linking"));
            }

            // What phones last did (page opened, refused, disconnected...): the first place to
            // look when someone can't join. Full history: dashboard / logs/host.log.
            if (status.Events.Count > 0)
            {
                sb.AppendLine().Append("<size=75%><alpha=#99>");
                for (int i = Math.Max(0, status.Events.Count - 3); i < status.Events.Count; i++)
                {
                    sb.Append("<noparse>").Append(status.Events[i]).AppendLine("</noparse>");
                }

                sb.Append("<alpha=#FF></size>");
            }

            return sb.ToString().TrimEnd();
        }
    }
}
