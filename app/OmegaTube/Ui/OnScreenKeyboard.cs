using System;
using System.Collections.Generic;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace OmegaTube.Ui
{
    // The on-screen keyboard of the search screen and the text entry: four rows in the user's layout
    // (KeyLayouts.cs), each centred, so a shorter row sits between the keys of the one above as on a phone keyboard,
    // then a bottom row with the symbols page key, the layout switch key (two layouts) and the host's own keys.
    // Holding OK on a letter opens its variants above it (é è ê… on e, ё on е); a small one in the key's corner says
    // which letters have some. The remote's number keys type digits.
    // The host forwards remote keys to Key(), and moves its own focus when Key() reports that a move left the keyboard.
    public class OnScreenKeyboard : View
    {
        // A key of the bottom row that the host handles (Space, Delete, Search…). Weight: its width against the others.
        public class HostKey
        {
            public string Id;
            public Func<string> Label;
            public float Weight = 1f;
            public bool Strong;   // drawn lighter than the other keys (the host's confirm key)
        }

        public enum Result { Handled, Ignored, LeftEdge, RightEdge, TopEdge, BottomEdge }

        public Action<string> Typed;     // a character to add
        public Action<string> Pressed;   // the Id of a host key

        private const int CharRows = 4, BottomRow = 4;
        private const uint HoldMs = 450;   // OK held this long on a key with variants opens them (a tap lasts ~100 ms)
        private const string PageId = "page", LangId = "lang";

        private readonly int width, keyH, gap;
        private readonly float radius;
        private readonly List<HostKey> hostKeys;
        private readonly List<List<TextLabel>> keys = new List<List<TextLabel>>();
        private readonly List<TextLabel> corners = new List<TextLabel>();   // hint of the first variant, per char key
        private readonly List<HostKey> bottom = new List<HostKey>();        // the bottom row as shown
        private readonly Dictionary<TextLabel, Color> painted = new Dictionary<TextLabel, Color>();
        private readonly View popup;
        private readonly List<TextLabel> popupKeys = new List<TextLabel>();
        private int[][] centres = new int[BottomRow + 1][];   // x of the middle of each shown key, per row
        private int row = 1, col;
        private int wantedX = -1;     // the column kept while moving up and down through rows of other lengths
        private bool symbols;
        private bool focused = true;
        private string[] variants;    // shown in the popup, the held key first; null when closed
        private int variantIndex;
        private string held;          // key under OK while it is down, until it is typed or its variants open
        private Timer holdTimer;

        private KeyLayouts.Layout Keys => symbols ? KeyLayouts.Symbols : KeyLayouts.CurrentLayout;

        public int KeyboardHeight => (BottomRow + 1) * (keyH + gap) - gap;

        public OnScreenKeyboard(int width, int keyH, int gap, float charSize, float bottomSize, float radius, List<HostKey> hostKeys)
        {
            this.width = width;
            this.keyH = keyH;
            this.gap = gap;
            this.radius = radius;
            this.hostKeys = hostKeys;
            Size = new Size(width, KeyboardHeight);

            for (int r = 0; r <= BottomRow; r++)
            {
                var line = new List<TextLabel>();
                // Created for the widest case; Relabel sizes, places and hides them for the current layout.
                int count = r == BottomRow ? hostKeys.Count + 2 : KeyLayouts.MaxColumns;
                for (int c = 0; c < count; c++)
                {
                    TextLabel key = NewKey(r == BottomRow ? bottomSize : charSize);
                    if (r < BottomRow)
                    {
                        var corner = Widgets.Label("", Theme.SmallSize - 4, Theme.TextDim, 24, 26);
                        corner.HorizontalAlignment = HorizontalAlignment.Center;
                        key.Add(corner);
                        corners.Add(corner);
                    }
                    Add(key);
                    line.Add(key);
                }
                keys.Add(line);
            }

            popup = new View();
            for (int i = 0; i <= KeyLayouts.MaxVariants; i++)
            {
                TextLabel key = NewKey(charSize);
                popup.Add(key);
                popupKeys.Add(key);
            }
            popup.Hide();
            Add(popup);
            Relabel();
        }

        private TextLabel NewKey(float size)
        {
            var key = Widgets.Label("", size, Theme.Text, 10, keyH);
            key.HorizontalAlignment = HorizontalAlignment.Center;
            key.VerticalAlignment = VerticalAlignment.Center;
            return key;
        }

        // Shows the focus (the host's focus may be elsewhere).
        public bool Focused
        {
            get => focused;
            set
            {
                focused = value;
                Paint();
            }
        }

        // Puts the focus on the bottom row (coming back from below the keyboard).
        public void FocusBottomRow()
        {
            CloseVariants();
            row = BottomRow;
            col = Nearest(BottomRow, wantedX >= 0 ? wantedX : centres[BottomRow][0]);
            Paint();
        }

        // Texts, sizes and positions of every key, for the current layout and page; also after a change in Settings.
        public void Relabel()
        {
            CloseVariants();
            KeyLayouts.Layout layout = Keys;
            int w = (width - (layout.Widest - 1) * gap) / layout.Widest;
            int ci = 0;
            for (int r = 0; r < CharRows; r++)
            {
                string[] line = layout.Rows[r];
                int x = (width - (line.Length * (w + gap) - gap)) / 2;
                centres[r] = new int[line.Length];
                for (int c = 0; c < keys[r].Count; c++, ci++)
                {
                    TextLabel key = keys[r][c];
                    if (c >= line.Length)
                    {
                        key.Hide();
                        continue;
                    }
                    key.Text = line[c];
                    Place(key, x + c * (w + gap), r, w);
                    centres[r][c] = x + c * (w + gap) + w / 2;
                    string[] v = layout.Variants(line[c]);
                    corners[ci].Text = v.Length > 0 ? v[0] : "";
                    corners[ci].Position = new Position(w - 26, 2);
                    key.Show();
                }
            }

            bottom.Clear();
            bottom.Add(new HostKey { Id = PageId, Label = () => symbols ? KeyLayouts.CurrentLayout.Letters : "!?#" });
            if (KeyLayouts.Layouts.Count > 1)
            {
                bottom.Add(new HostKey { Id = LangId, Label = () => KeyLayouts.NextLayout.Short });   // names where it leads
            }
            bottom.AddRange(hostKeys);
            float weights = 0f;
            foreach (HostKey k in bottom)
            {
                weights += k.Weight;
            }
            float unit = (width - (bottom.Count - 1) * gap) / weights;
            centres[BottomRow] = new int[bottom.Count];
            float bx = 0f;
            for (int c = 0; c < keys[BottomRow].Count; c++)
            {
                TextLabel key = keys[BottomRow][c];
                if (c >= bottom.Count)
                {
                    key.Hide();
                    continue;
                }
                int kw = (int)(unit * bottom[c].Weight);
                key.Text = bottom[c].Label();
                Place(key, (int)bx, BottomRow, kw);
                centres[BottomRow][c] = (int)bx + kw / 2;
                key.Show();
                bx += kw + gap;
            }
            col = Math.Min(col, centres[row].Length - 1);
            painted.Clear();
            Paint();
        }

        // New texts of the host keys (a key that says "Sending…" for a while).
        public void RelabelHostKeys()
        {
            for (int c = 0; c < bottom.Count; c++)
            {
                keys[BottomRow][c].Text = bottom[c].Label();
            }
        }

        private void Place(TextLabel key, int x, int r, int w)
        {
            key.Size = new Size(w, keyH);
            key.Position = new Position(x, r * (keyH + gap));
        }

        private void Paint()
        {
            for (int r = 0; r <= BottomRow; r++)
            {
                for (int c = 0; c < keys[r].Count; c++)
                {
                    bool f = focused && variants == null && r == row && c == col;
                    bool strong = r == BottomRow && c < bottom.Count && bottom[c].Strong;
                    Fill(keys[r][c], f ? Theme.Accent : strong ? Theme.SurfaceHigh : Theme.Surface);
                }
            }
            if (variants != null)
            {
                for (int i = 0; i < variants.Length; i++)
                {
                    Fill(popupKeys[i], i == variantIndex ? Theme.Accent : Theme.Surface);
                }
            }
        }

        // Only the keys whose colour changes (a rounded fill is a new visual each time).
        private void Fill(TextLabel key, Color color)
        {
            if (painted.TryGetValue(key, out Color was) && was.R == color.R && was.G == color.G && was.B == color.B && was.A == color.A)
            {
                return;
            }
            painted[key] = color;
            if (radius > 0f)
            {
                Widgets.FillRounded(key, color, radius);
            }
            else
            {
                key.BackgroundColor = color;
            }
        }

        public Result Key(string key)
        {
            if (held != null && key != "Return")
            {
                TypeHeld();   // another key while OK is still down: it was a tap
            }
            if (variants != null)
            {
                return VariantKey(key);
            }
            Result result = Result.Handled;
            switch (key)
            {
                case "Up":
                    if (row == 0)
                    {
                        return Result.TopEdge;
                    }
                    MoveToRow(row - 1);
                    break;
                case "Down":
                    if (row == BottomRow)
                    {
                        return Result.BottomEdge;
                    }
                    MoveToRow(row + 1);
                    break;
                case "Left":
                    if (col == 0)
                    {
                        return Result.LeftEdge;
                    }
                    col--;
                    wantedX = centres[row][col];
                    break;
                case "Right":
                    if (col >= centres[row].Length - 1)
                    {
                        return Result.RightEdge;
                    }
                    col++;
                    wantedX = centres[row][col];
                    break;
                case "Return":
                    if (row == BottomRow)
                    {
                        PressBottom(bottom[col].Id);
                        return Result.Handled;
                    }
                    if (held == null)
                    {
                        string s = Keys.Rows[row][col];
                        if (Keys.Variants(s).Length > 0)
                        {
                            Hold(s);
                        }
                        else
                        {
                            Typed?.Invoke(s);
                        }
                    }
                    break;
                default:
                    if (key.Length == 1 && char.IsDigit(key[0]))
                    {
                        Typed?.Invoke(key);   // the remote's number keys
                    }
                    else
                    {
                        result = Result.Ignored;
                    }
                    break;
            }
            Paint();
            return result;
        }

        private void MoveToRow(int r)
        {
            if (wantedX < 0)
            {
                wantedX = centres[row][col];
            }
            row = r;
            col = Nearest(r, wantedX);
        }

        // The key of row r whose middle is closest to x.
        private int Nearest(int r, int x)
        {
            int best = 0;
            for (int c = 1; c < centres[r].Length; c++)
            {
                if (Math.Abs(centres[r][c] - x) < Math.Abs(centres[r][best] - x))
                {
                    best = c;
                }
            }
            return best;
        }

        private void PressBottom(string id)
        {
            switch (id)
            {
                case PageId:
                    symbols = !symbols;
                    Relabel();
                    break;
                case LangId:
                    symbols = false;
                    KeyLayouts.Switch();
                    Relabel();
                    break;
                default:
                    Pressed?.Invoke(id);
                    break;
            }
        }

        // ---- holding OK: a tap types the key when OK comes up, a hold opens its variants.
        // Only key presses reach the screens; App.KeyReleased tells when OK comes up.

        private void Hold(string s)
        {
            held = s;
            App.KeyReleased += OnReleased;
            holdTimer = new Timer(HoldMs);
            holdTimer.Tick += (sender, e) => UiGuard.Tick("OnScreenKeyboard.hold", () =>
            {
                if (held != null)
                {
                    string key = held;
                    EndHold();
                    OpenVariants(key);
                }
                return false;   // one-shot
            });
            holdTimer.Start();
        }

        private void OnReleased(string key)
        {
            if (key == "Return" && held != null)
            {
                TypeHeld();
                Paint();
            }
        }

        private void TypeHeld()
        {
            string s = held;
            EndHold();
            Typed?.Invoke(s);
        }

        private void EndHold()
        {
            held = null;
            App.KeyReleased -= OnReleased;
            holdTimer?.Stop();
            holdTimer = null;
        }

        private void OpenVariants(string key)
        {
            var list = new List<string> { key };
            list.AddRange(Keys.Variants(key));
            if (list.Count > KeyLayouts.MaxVariants + 1)
            {
                list.RemoveRange(KeyLayouts.MaxVariants + 1, list.Count - KeyLayouts.MaxVariants - 1);
            }
            variants = list.ToArray();
            variantIndex = 1;   // the first variant: the key itself is there to type it after all

            TextLabel source = keys[row][col];
            int w = (int)source.SizeWidth;
            int pw = variants.Length * (w + gap) + gap;
            int px = Math.Max(0, Math.Min(width - pw, centres[row][col] - pw / 2));
            popup.Size = new Size(pw, keyH + 2 * gap);
            popup.Position = new Position(px, row * (keyH + gap) - keyH - gap);   // over the row above
            Widgets.FillRounded(popup, Theme.SurfaceHigh, radius + gap / 2f);
            for (int i = 0; i < popupKeys.Count; i++)
            {
                TextLabel k = popupKeys[i];
                if (i >= variants.Length)
                {
                    k.Hide();
                    continue;
                }
                k.Text = variants[i];
                k.Size = new Size(w, keyH);
                k.Position = new Position(gap + i * (w + gap), gap);
                painted.Remove(k);
                k.Show();
            }
            popup.Show();
            popup.RaiseToTop();
            Paint();
        }

        private void CloseVariants()
        {
            if (held != null)
            {
                EndHold();
            }
            variants = null;
            popup.Hide();
        }

        private Result VariantKey(string key)
        {
            switch (key)
            {
                case "Left":
                    variantIndex = Math.Max(0, variantIndex - 1);
                    break;
                case "Right":
                    variantIndex = Math.Min(variants.Length - 1, variantIndex + 1);
                    break;
                case "Return":
                    string s = variants[variantIndex];
                    CloseVariants();
                    Typed?.Invoke(s);
                    break;
                default:
                    CloseVariants();   // Up, Down, Back: closed, nothing typed
                    break;
            }
            Paint();
            return Result.Handled;
        }
    }
}
