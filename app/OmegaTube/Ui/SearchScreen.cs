using System.Collections.Generic;
using System.Threading.Tasks;
using OmegaTube.Config;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static OmegaTube.I18n;

namespace OmegaTube.Ui
{
    // On-screen keyboard in the user's layout (KeyLayouts.cs: QWERTY, AZERTY, Spanish QWERTY, Russian), with a
    // key to switch to the second layout when there is one, a page of accents and symbols, + live suggestions
    // + one row of results.
    public class SearchScreen : Screen
    {
        private enum KeyAction { Page, Lang, Space, Delete, Clear, Search }
        private const int CharRows = 4, ActionRow = 4, MaxActions = 6;
        private const int KeyW = 86, KeyH = 72, KeyGap = 8;
        // The keyboard keeps this width whatever the layout: 10 keys of KeyW, or 12 narrower ones.
        private const int KbW = 10 * (KeyW + KeyGap) - KeyGap;
        private const int KbX = 80, KbY = 190;

        private enum Zone { Keyboard, Suggestions, AddButton, Results }

        private readonly TextLabel queryLabel;
        private readonly TextLabel addButton;
        private readonly List<List<TextLabel>> keyLabels = new List<List<TextLabel>>();
        // Keys of the action row, left to right; Lang is there only with two layouts.
        private readonly List<KeyAction> actions = new List<KeyAction>();
        private readonly List<TextLabel> suggestionLabels = new List<TextLabel>();
        private readonly View resultsHost;
        private List<string> suggestions = new List<string>();
        private FeedRow results;
        private string query = "";
        private Zone zone = Zone.Keyboard;
        private int keyRow = 1, keyCol;
        private int suggestionIndex;
        private int suggestGeneration;
        private bool symbolPage;
        private KeyLayouts.Layout Layout => symbolPage ? KeyLayouts.Symbols : KeyLayouts.CurrentLayout;
        private int RowKeys(int row) => row == ActionRow ? actions.Count : Layout.Columns;

        public SearchScreen(App app) : base(app)
        {
            Root.BackgroundColor = Theme.Background;

            var box = Widgets.Box(Theme.Surface, 900, 80);
            box.Position = new Position(KbX, 70);
            Root.Add(box);
            queryLabel = Widgets.Label("", Theme.TitleSize, Theme.Text, 860, 80);
            queryLabel.Position = new Position(20, 0);
            queryLabel.VerticalAlignment = VerticalAlignment.Center;
            box.Add(queryLabel);

            addButton = Widgets.Label("  + " + T("Add to menu") + "  ", Theme.BodySize, Theme.Text, 0, 0);
            addButton.Position = new Position(KbX + 930, 86);
            addButton.BackgroundColor = Theme.Surface;
            addButton.Hide();
            Root.Add(addButton);

            for (int r = 0; r <= ActionRow; r++)
            {
                var line = new List<TextLabel>();
                // Created for the widest case; LabelKeys sizes, places and hides them for the current layout.
                int count = r == ActionRow ? MaxActions : KeyLayouts.MaxColumns;
                for (int c = 0; c < count; c++)
                {
                    var key = Widgets.Label("", r == ActionRow ? Theme.BodySize + 1 : Theme.BodySize + 4, Theme.Text, KeyW, KeyH);
                    key.HorizontalAlignment = HorizontalAlignment.Center;
                    key.VerticalAlignment = VerticalAlignment.Center;
                    key.BackgroundColor = Theme.Surface;
                    Root.Add(key);
                    line.Add(key);
                }
                keyLabels.Add(line);
            }
            LabelKeys();

            var sugTitle = Widgets.Label(T("Suggestions"), Theme.BodySize, Theme.TextDim, 700);
            sugTitle.Position = new Position(1060, 190);
            Root.Add(sugTitle);
            for (int i = 0; i < 7; i++)
            {
                var s = Widgets.Label("", Theme.BodySize + 2, Theme.Text, 780, 50);
                s.Position = new Position(1060, 240 + i * 54);
                s.VerticalAlignment = VerticalAlignment.Center;
                Root.Add(s);
                suggestionLabels.Add(s);
            }

            resultsHost = new View { Position = new Position(KbX - Theme.FocusMargin, 610), Size = new Size(1920 - KbX + Theme.FocusMargin, 470),
                                     ClippingMode = ClippingModeType.ClipChildren };
            Root.Add(resultsHost);
            UpdateFocus();
        }

        // The user may have changed the layouts in Settings since the last visit.
        public override void OnShow()
        {
            base.OnShow();
            LabelKeys();
            UpdateFocus();
        }

        // Texts, sizes and positions of the keys for the current layout and page.
        private void LabelKeys()
        {
            KeyLayouts.Layout layout = Layout;
            int n = layout.Columns;
            int w = KeyLayouts.KeyWidth(KbW, KeyGap, n);
            for (int r = 0; r < CharRows; r++)
            {
                PlaceRow(keyLabels[r], n, w, r, c => layout.Rows[r][c]);
            }
            actions.Clear();
            actions.Add(KeyAction.Page);
            if (KeyLayouts.Layouts.Count > 1)
            {
                actions.Add(KeyAction.Lang);
            }
            actions.Add(KeyAction.Space);
            actions.Add(KeyAction.Delete);
            actions.Add(KeyAction.Clear);
            actions.Add(KeyAction.Search);
            PlaceRow(keyLabels[ActionRow], actions.Count, KeyLayouts.KeyWidth(KbW, KeyGap, actions.Count), ActionRow,
                     c => ActionLabel(actions[c]));
            keyCol = System.Math.Min(keyCol, RowKeys(keyRow) - 1);
        }

        private static void PlaceRow(List<TextLabel> row, int count, int width, int r, System.Func<int, string> text)
        {
            for (int c = 0; c < row.Count; c++)
            {
                TextLabel key = row[c];
                if (c >= count)
                {
                    key.Hide();
                    continue;
                }
                key.Text = text(c);
                key.Size = new Size(width, KeyH);
                key.Position = new Position(KbX + c * (width + KeyGap), KbY + r * (KeyH + KeyGap));
                key.Show();
            }
        }

        private string ActionLabel(KeyAction action)
        {
            switch (action)
            {
                case KeyAction.Page: return symbolPage ? KeyLayouts.CurrentLayout.Letters : "àç?#";
                case KeyAction.Lang: return KeyLayouts.NextLayout.Short;   // names where the key leads
                case KeyAction.Space: return T("Space");
                case KeyAction.Delete: return "← " + T("Delete");
                case KeyAction.Clear: return T("Clear");
                default: return T("Search");
            }
        }

        private int SuggestionCount => System.Math.Min(suggestions.Count, suggestionLabels.Count);

        private void UpdateFocus()
        {
            queryLabel.Text = query.Length > 0 ? query + "_" : T("Search YouTube…");
            queryLabel.TextColor = query.Length > 0 ? Theme.Text : Theme.TextDim;
            for (int r = 0; r < keyLabels.Count; r++)
            {
                for (int c = 0; c < keyLabels[r].Count; c++)
                {
                    bool f = zone == Zone.Keyboard && r == keyRow && c == keyCol;
                    keyLabels[r][c].BackgroundColor = f ? Theme.Accent : Theme.Surface;
                }
            }
            for (int i = 0; i < suggestionLabels.Count; i++)
            {
                suggestionLabels[i].Text = i < suggestions.Count ? "  " + suggestions[i] : "";
                suggestionLabels[i].BackgroundColor = zone == Zone.Suggestions && i == suggestionIndex
                    ? Theme.SurfaceFocused : Color.Transparent;
            }
            addButton.BackgroundColor = zone == Zone.AddButton ? Theme.Accent : Theme.Surface;
            results?.SetFocused(zone == Zone.Results);
        }

        public override bool OnKey(string key)
        {
            switch (zone)
            {
                case Zone.Keyboard:
                    if (!KeyboardKey(key))
                    {
                        return false;
                    }
                    break;
                case Zone.Suggestions:
                    if (key == "Up")
                    {
                        suggestionIndex--;
                        if (suggestionIndex < 0)
                        {
                            suggestionIndex = 0;
                        }
                    }
                    else if (key == "Down")
                    {
                        suggestionIndex = System.Math.Min(SuggestionCount - 1, suggestionIndex + 1);
                    }
                    else if (key == "Left")
                    {
                        zone = Zone.Keyboard;
                    }
                    else if (key == "Return" && suggestionIndex < suggestions.Count)
                    {
                        query = suggestions[suggestionIndex];
                        RunSearch();
                    }
                    else if (key == "XF86Back" || key == "Escape")
                    {
                        zone = Zone.Keyboard;
                    }
                    break;
                case Zone.AddButton:
                    if (key == "Down" || key == "XF86Back" || key == "Escape")
                    {
                        zone = Zone.Keyboard;
                    }
                    else if (key == "Return")
                    {
                        AddToHome();
                    }
                    break;
                case Zone.Results:
                    if (key == "Up" || key == "XF86Back" || key == "Escape")
                    {
                        zone = Zone.Keyboard;
                        keyRow = ActionRow;
                        // Results may have been reached from a suggestion, with keyCol on a wider character row.
                        keyCol = System.Math.Min(keyCol, RowKeys(ActionRow) - 1);
                    }
                    else if (key == "Left")
                    {
                        results.Move(-1);
                    }
                    else if (key == "Right")
                    {
                        results.Move(1);
                    }
                    else if (key == "Return" && results.FocusedItem != null)
                    {
                        App.Play(results.FocusedItem);
                    }
                    break;
            }
            UpdateFocus();
            return true;
        }

        private bool KeyboardKey(string key)
        {
            switch (key)
            {
                case "Up":
                    if (keyRow == 0)
                    {
                        if (results != null)
                        {
                            zone = Zone.AddButton;
                        }
                    }
                    else
                    {
                        // From the action row, back onto the character columns under the wide key.
                        keyCol = keyRow == ActionRow ? KeyLayouts.MapColumn(keyCol, actions.Count, Layout.Columns) : keyCol;
                        keyRow--;
                    }
                    break;
                case "Down":
                    if (keyRow == ActionRow)
                    {
                        if (results != null && results.Count > 0)
                        {
                            zone = Zone.Results;
                        }
                    }
                    else
                    {
                        keyRow++;
                        // Map the character columns onto the wide keys of the action row.
                        keyCol = keyRow == ActionRow ? KeyLayouts.MapColumn(keyCol, Layout.Columns, actions.Count) : keyCol;
                    }
                    break;
                case "Left":
                    if (keyCol == 0)
                    {
                        return false;   // back to the home rail
                    }
                    keyCol--;
                    break;
                case "Right":
                    if (keyCol >= RowKeys(keyRow) - 1)
                    {
                        if (SuggestionCount > 0)
                        {
                            zone = Zone.Suggestions;
                            suggestionIndex = 0;
                        }
                    }
                    else
                    {
                        keyCol++;
                    }
                    break;
                case "Return":
                    if (keyRow == ActionRow)
                    {
                        PressAction(actions[keyCol]);
                    }
                    else
                    {
                        query += Layout.Rows[keyRow][keyCol];
                        UiGuard.Fire("SearchScreen.RefreshSuggestions", RefreshSuggestions);
                    }
                    break;
                case "XF86Back":
                case "Escape":
                    return false;
            }
            return true;
        }

        private void PressAction(KeyAction action)
        {
            switch (action)
            {
                case KeyAction.Page:
                    symbolPage = !symbolPage;
                    LabelKeys();
                    return;
                case KeyAction.Lang:
                    symbolPage = false;
                    KeyLayouts.Switch();
                    LabelKeys();
                    return;
                case KeyAction.Space:
                    query += " ";
                    break;
                case KeyAction.Delete:
                    if (query.Length > 0)
                    {
                        query = query.Substring(0, query.Length - 1);
                    }
                    break;
                case KeyAction.Clear:
                    query = "";
                    break;
                case KeyAction.Search:
                    RunSearch();
                    return;
            }
            UiGuard.Fire("SearchScreen.RefreshSuggestions", RefreshSuggestions);
        }

        // Debounced: only the latest keystroke's request updates the list.
        private async Task RefreshSuggestions()
        {
            int generation = ++suggestGeneration;
            await Task.Delay(250);
            if (generation != suggestGeneration)
            {
                return;
            }
            List<string> list = query.Trim().Length == 0 ? new List<string>() : await YouTubeSuggest(query);
            if (generation != suggestGeneration)
            {
                return;
            }
            suggestions = list;
            if (zone == Zone.Suggestions && SuggestionCount == 0)
            {
                zone = Zone.Keyboard;
            }
            UpdateFocus();
        }

        private static Task<List<string>> YouTubeSuggest(string q) => Data.YouTube.Suggest(q);

        private void RunSearch()
        {
            string q = query.Trim();
            if (q.Length == 0)
            {
                return;
            }
            if (results != null)
            {
                resultsHost.Remove(results);
                results.Dispose();
            }
            results = new FeedRow(T("Results for “{0}”", q), q, 1920 - KbX);
            resultsHost.Add(results);
            addButton.Show();
            zone = Zone.Keyboard;
            UiGuard.Fire("SearchScreen.LoadResults", LoadResults);
        }

        private async Task LoadResults()
        {
            FeedRow row = results;
            await row.Load();
            if (row == results && row.Count > 0 && zone == Zone.Keyboard)
            {
                zone = Zone.Results;
                UpdateFocus();
            }
        }

        private void AddToHome()
        {
            string q = results?.Query;
            if (string.IsNullOrEmpty(q))
            {
                return;
            }
            App.Config.HomeRows.Add(new HomeRow { Title = q, Query = q, Icon = HomeRow.GuessIcon(q) });
            App.Config.Save();
            App.Home.InvalidateRows();
            addButton.Text = "  ✓ " + T("Added to menu") + "  ";
        }
    }
}
