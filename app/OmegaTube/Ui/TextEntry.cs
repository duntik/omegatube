using System;
using System.Collections.Generic;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static OmegaTube.I18n;

namespace OmegaTube.Ui
{
    // Full-screen text input over the current screen (the player keeps playing under it): the search screen's
    // keyboard layouts, a growing text box, and Cancel / Send keys. The owner forwards keys to Key() and
    // removes the view when Done is called.
    public class TextEntry : View
    {
        private enum KeyAction { Page, Lang, Space, Delete, Cancel, Send }
        private const int CharRows = 4, ActionRow = 4, MaxActions = 6;
        private const int KeyW = 104, KeyH = 76, KeyGap = 10;
        // Same width for every layout: 10 keys of KeyW, or 12 narrower ones.
        private const int KbW = 10 * (KeyW + KeyGap) - KeyGap;
        private const int PanelW = 1240, BoxW = PanelW - 120, BoxLines = 5;
        private static float BoxSize => Theme.BodySize + 4;

        // (text) on Send, null on Cancel / Back.
        public Action<string> Done;

        private readonly TextLabel box;
        private readonly TextLabel counter;
        private readonly List<List<TextLabel>> keys = new List<List<TextLabel>>();
        // Keys of the action row, left to right; Lang is there only with two layouts.
        private readonly List<KeyAction> actions = new List<KeyAction>();
        private int kbX, kbY;
        private readonly string placeholder;
        private readonly int maxLength;
        private readonly string sendLabel;   // the confirm key ("Send" by default)
        private string text;
        private int row = 1, col;
        private bool symbols;
        private bool busy;

        private KeyLayouts.Layout KeyLayout => symbols ? KeyLayouts.Symbols : KeyLayouts.CurrentLayout;
        private int RowKeys(int r) => r == ActionRow ? actions.Count : KeyLayout.Columns;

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

            kbX = (PanelW - KbW) / 2;
            kbY = 100 + boxH + 50;
            for (int r = 0; r <= ActionRow; r++)
            {
                var line = new List<TextLabel>();
                // Created for the widest case; LabelKeys sizes, places and hides them for the current layout.
                int count = r == ActionRow ? MaxActions : KeyLayouts.MaxColumns;
                for (int c = 0; c < count; c++)
                {
                    var key = Widgets.Label("", r == ActionRow ? Theme.BodySize : Theme.BodySize + 4, Theme.Text, KeyW, KeyH);
                    key.HorizontalAlignment = HorizontalAlignment.Center;
                    key.VerticalAlignment = VerticalAlignment.Center;
                    Widgets.Round(key, 10);
                    panel.Add(key);
                    line.Add(key);
                }
                keys.Add(line);
            }
            LabelKeys();
            Refresh();
        }

        // While sending: keys ignored, the Send key says so.
        public void SetBusy(bool value)
        {
            busy = value;
            keys[ActionRow][actions.IndexOf(KeyAction.Send)].Text = ActionLabel(KeyAction.Send);
        }

        // Texts, sizes and positions of the keys for the current layout and page.
        private void LabelKeys()
        {
            KeyLayouts.Layout layout = KeyLayout;
            int n = layout.Columns;
            int w = KeyLayouts.KeyWidth(KbW, KeyGap, n);
            for (int r = 0; r < CharRows; r++)
            {
                PlaceRow(keys[r], n, w, r, c => layout.Rows[r][c]);
            }
            actions.Clear();
            actions.Add(KeyAction.Page);
            if (KeyLayouts.Layouts.Count > 1)
            {
                actions.Add(KeyAction.Lang);
            }
            actions.Add(KeyAction.Space);
            actions.Add(KeyAction.Delete);
            actions.Add(KeyAction.Cancel);
            actions.Add(KeyAction.Send);
            PlaceRow(keys[ActionRow], actions.Count, KeyLayouts.KeyWidth(KbW, KeyGap, actions.Count), ActionRow,
                     c => ActionLabel(actions[c]));
            col = Math.Min(col, RowKeys(row) - 1);
        }

        private void PlaceRow(List<TextLabel> line, int count, int width, int r, Func<int, string> label)
        {
            for (int c = 0; c < line.Count; c++)
            {
                TextLabel key = line[c];
                if (c >= count)
                {
                    key.Hide();
                    continue;
                }
                key.Text = label(c);
                key.Size = new Size(width, KeyH);
                key.Position = new Position(kbX + c * (width + KeyGap), kbY + r * (KeyH + KeyGap));
                key.Show();
            }
        }

        private string ActionLabel(KeyAction action)
        {
            switch (action)
            {
                case KeyAction.Page: return symbols ? KeyLayouts.CurrentLayout.Letters : "àç?#";
                case KeyAction.Lang: return KeyLayouts.NextLayout.Short;   // names where the key leads
                case KeyAction.Space: return T("Space");
                case KeyAction.Delete: return "← " + T("Delete");
                case KeyAction.Cancel: return T("Cancel");
                default: return busy ? T("Sending…") : sendLabel ?? T("Send");
            }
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
            for (int r = 0; r < keys.Count; r++)
            {
                for (int c = 0; c < keys[r].Count; c++)
                {
                    bool f = r == row && c == col;
                    bool send = r == ActionRow && c == actions.IndexOf(KeyAction.Send);
                    keys[r][c].BackgroundColor = f ? Theme.Accent : send ? Theme.SurfaceHigh : Theme.Surface;
                }
            }
        }

        public void Key(string key)
        {
            if (busy)
            {
                return;
            }
            switch (key)
            {
                case "Up":
                    if (row > 0)
                    {
                        col = row == ActionRow ? KeyLayouts.MapColumn(col, actions.Count, KeyLayout.Columns) : col;
                        row--;
                    }
                    break;
                case "Down":
                    if (row < ActionRow)
                    {
                        row++;
                        col = row == ActionRow ? KeyLayouts.MapColumn(col, KeyLayout.Columns, actions.Count) : col;
                    }
                    break;
                case "Left":
                    col = Math.Max(0, col - 1);
                    break;
                case "Right":
                    col = Math.Min(RowKeys(row) - 1, col + 1);
                    break;
                case "Return":
                    if (row == ActionRow)
                    {
                        Press(actions[col]);
                        return;
                    }
                    Type(KeyLayout.Rows[row][col]);
                    break;
                case "XF86Back":
                case "Escape":
                    Done?.Invoke(null);
                    return;
                default:
                    // Number keys of the remote.
                    if (key.Length == 1 && char.IsDigit(key[0]))
                    {
                        Type(key);
                    }
                    break;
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

        private void Press(KeyAction action)
        {
            switch (action)
            {
                case KeyAction.Page:
                    symbols = !symbols;
                    LabelKeys();
                    break;
                case KeyAction.Lang:
                    symbols = false;
                    KeyLayouts.Switch();
                    LabelKeys();
                    break;
                case KeyAction.Space:
                    if (text.Length > 0 && !text.EndsWith(" "))
                    {
                        Type(" ");
                    }
                    break;
                case KeyAction.Delete:
                    if (text.Length > 0)
                    {
                        text = text.Substring(0, text.Length - 1);
                    }
                    break;
                case KeyAction.Cancel:
                    Done?.Invoke(null);
                    return;
                case KeyAction.Send:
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
