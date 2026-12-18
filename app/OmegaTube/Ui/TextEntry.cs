using System;
using System.Collections.Generic;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static OmegaTube.I18n;

namespace OmegaTube.Ui
{
    // Full-screen text input over the current screen (the player keeps playing under it): the on-screen keyboard
    // (OnScreenKeyboard.cs), a growing text box, and Cancel / Send keys. The owner forwards keys to Key() and
    // removes the view when Done is called.
    public class TextEntry : View
    {
        private const int KeyW = 104, KeyH = 76, KeyGap = 10;
        // The keyboard's width: ten keys of KeyW (a layout with longer rows gets narrower keys).
        private const int KbW = 10 * (KeyW + KeyGap) - KeyGap;
        private const int PanelW = 1240, BoxW = PanelW - 120, BoxLines = 5;
        private static float BoxSize => Theme.BodySize + 4;

        // (text) on Send, null on Cancel / Back.
        public Action<string> Done;

        private readonly TextLabel box;
        private readonly TextLabel counter;
        private readonly OnScreenKeyboard keyboard;
        private readonly string placeholder;
        private readonly int maxLength;
        private readonly string sendLabel;   // the confirm key ("Send" by default)
        private string text;
        private bool busy;

        public string Text => text;

        // sendLabel: the confirm key's text (null: "Send").
        public TextEntry(string title, string placeholder, string initial, int maxLength, string sendLabel = null)
        {
            this.sendLabel = sendLabel;
            this.placeholder = placeholder;
            this.maxLength = maxLength;
            text = initial ?? "";
            Size = new Size(1920, 1080);
            BackgroundColor = new Color(0, 0, 0, 0.6f);

            int panelH = 110 + (int)(BoxLines * BoxSize * 1.35f) + 70 + 5 * (KeyH + KeyGap) + 40;
            var panel = Widgets.Rounded(new Color(Theme.Panel.R, Theme.Panel.G, Theme.Panel.B, 0.98f), PanelW, panelH, Theme.PanelRadius);
            panel.Position = new Position((1920 - PanelW) / 2, (1080 - panelH) / 2);
            Add(panel);

            var heading = Widgets.Label(title, Theme.TitleSize, Theme.Text, PanelW - 120);
            heading.Position = new Position(60, 36);
            Widgets.Bold(heading);
            panel.Add(heading);

            int boxH = (int)(BoxLines * BoxSize * 1.35f) + 20;
            var frame = Widgets.Rounded(Theme.Surface, BoxW, boxH, 12);
            frame.Position = new Position(60, 100);
            panel.Add(frame);
            box = Widgets.Label("", BoxSize, Theme.Text, BoxW - 40, boxH - 20);
            box.MultiLine = true;
            box.Ellipsis = false;
            box.VerticalAlignment = VerticalAlignment.Top;
            box.Position = new Position(20, 10);
            frame.Add(box);
            counter = Widgets.Label("", Theme.SmallSize, Theme.TextDim, 300);
            counter.HorizontalAlignment = HorizontalAlignment.End;
            counter.Position = new Position(60 + BoxW - 300, 100 + boxH + 6);
            panel.Add(counter);

            keyboard = new OnScreenKeyboard(KbW, KeyH, KeyGap, Theme.BodySize + 4, Theme.BodySize, 10f, new List<OnScreenKeyboard.HostKey>
            {
                new OnScreenKeyboard.HostKey { Id = "space", Label = () => T("Space"), Weight = 1.4f },
                new OnScreenKeyboard.HostKey { Id = "delete", Label = () => "← " + T("Delete"), Weight = 1.2f },
                new OnScreenKeyboard.HostKey { Id = "cancel", Label = () => T("Cancel") },
                new OnScreenKeyboard.HostKey { Id = "send", Label = () => busy ? T("Sending…") : sendLabel ?? T("Send"), Weight = 1.2f, Strong = true },
            });
            keyboard.Position = new Position((PanelW - KbW) / 2, 100 + boxH + 50);
            keyboard.Typed = s =>
            {
                Type(s);
                Refresh();
            };
            keyboard.Pressed = Press;
            panel.Add(keyboard);
            Refresh();
        }

        // While sending: keys ignored, the Send key says so.
        public void SetBusy(bool value)
        {
            busy = value;
            keyboard.RelabelHostKeys();
        }

        private void Refresh()
        {
            int perLine = Math.Max(10, (int)((BoxW - 40) / (BoxSize * 0.55f)));
            if (text.Length == 0)
            {
                box.Text = placeholder;
                box.TextColor = Theme.TextDim;
            }
            else
            {
                // Last lines only, so the cursor stays in view.
                string[] lines = Widgets.Wrap(text, perLine).Split('\n');
                int from = Math.Max(0, lines.Length - BoxLines);
                box.Text = string.Join("\n", lines, from, lines.Length - from) + "_";
                box.TextColor = Theme.Text;
            }
            counter.Text = text.Length + " / " + maxLength;
        }

        public void Key(string key)
        {
            if (busy)
            {
                return;
            }
            // Moves that leave the keyboard stay on it: there is nothing else to focus.
            if (keyboard.Key(key) == OnScreenKeyboard.Result.Ignored && (key == "XF86Back" || key == "Escape"))
            {
                Done?.Invoke(null);
                return;
            }
            Refresh();
        }

        private void Type(string s)
        {
            if (text.Length + s.Length <= maxLength)
            {
                text += s;
            }
        }

        private void Press(string id)
        {
            switch (id)
            {
                case "space":
                    if (text.Length > 0 && !text.EndsWith(" "))
                    {
                        Type(" ");
                    }
                    break;
                case "delete":
                    if (text.Length > 0)
                    {
                        text = text.Substring(0, text.Length - 1);
                    }
                    break;
                case "cancel":
                    Done?.Invoke(null);
                    return;
                case "send":
                    if (text.Trim().Length > 0)
                    {
                        Done?.Invoke(text.Trim());
                        return;
                    }
                    break;
            }
            Refresh();
        }
    }
}
