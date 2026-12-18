using System.Collections.Generic;
using System.Threading.Tasks;
using OmegaTube.Config;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static OmegaTube.I18n;

namespace OmegaTube.Ui
{
    // On-screen keyboard (OnScreenKeyboard.cs, in the user's layouts) + live suggestions + one row of results.
    public class SearchScreen : Screen
    {
        private const int KeyW = 86, KeyH = 72, KeyGap = 8;
        // The keyboard's width: ten keys of KeyW (a layout with longer rows gets narrower keys).
        private const int KbW = 10 * (KeyW + KeyGap) - KeyGap;
        private const int KbX = 80, KbY = 190;

        private enum Zone { Keyboard, Suggestions, AddButton, Results }

        private readonly TextLabel queryLabel;
        private readonly TextLabel addButton;
        private readonly OnScreenKeyboard keyboard;
        private readonly List<TextLabel> suggestionLabels = new List<TextLabel>();
        private readonly View resultsHost;
        private List<string> suggestions = new List<string>();
        private FeedRow results;
        private string query = "";
        private Zone zone = Zone.Keyboard;
        private int suggestionIndex;
        private int suggestGeneration;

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

            keyboard = new OnScreenKeyboard(KbW, KeyH, KeyGap, Theme.BodySize + 4, Theme.BodySize + 1, 0f, new List<OnScreenKeyboard.HostKey>
            {
                new OnScreenKeyboard.HostKey { Id = "space", Label = () => T("Space"), Weight = 1.4f },
                new OnScreenKeyboard.HostKey { Id = "delete", Label = () => "← " + T("Delete"), Weight = 1.2f },
                new OnScreenKeyboard.HostKey { Id = "clear", Label = () => T("Clear") },
                new OnScreenKeyboard.HostKey { Id = "search", Label = () => T("Search"), Weight = 1.2f },
            });
            keyboard.Position = new Position(KbX, KbY);
            keyboard.Typed = s =>
            {
                query += s;
                QueryChanged();
            };
            keyboard.Pressed = PressAction;
            Root.Add(keyboard);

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
            keyboard.Relabel();
            UpdateFocus();
        }

        private int SuggestionCount => System.Math.Min(suggestions.Count, suggestionLabels.Count);

        private void UpdateFocus()
        {
            queryLabel.Text = query.Length > 0 ? query + "_" : T("Search YouTube…");
            queryLabel.TextColor = query.Length > 0 ? Theme.Text : Theme.TextDim;
            keyboard.Focused = zone == Zone.Keyboard;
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
                        keyboard.FocusBottomRow();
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
            switch (keyboard.Key(key))
            {
                case OnScreenKeyboard.Result.TopEdge:
                    if (results != null)
                    {
                        zone = Zone.AddButton;
                    }
                    break;
                case OnScreenKeyboard.Result.BottomEdge:
                    if (results != null && results.Count > 0)
                    {
                        zone = Zone.Results;
                    }
                    break;
                case OnScreenKeyboard.Result.LeftEdge:
                    return false;   // back to the home rail
                case OnScreenKeyboard.Result.RightEdge:
                    if (SuggestionCount > 0)
                    {
                        zone = Zone.Suggestions;
                        suggestionIndex = 0;
                    }
                    break;
                case OnScreenKeyboard.Result.Ignored:
                    return key != "XF86Back" && key != "Escape";
            }
            return true;
        }

        private void PressAction(string id)
        {
            switch (id)
            {
                case "space":
                    query += " ";
                    break;
                case "delete":
                    if (query.Length > 0)
                    {
                        query = query.Substring(0, query.Length - 1);
                    }
                    break;
                case "clear":
                    query = "";
                    break;
                case "search":
                    RunSearch();
                    return;
            }
            QueryChanged();
        }

        // Also called for a letter typed when OK comes up, outside OnKey: the screen updates itself.
        private void QueryChanged()
        {
            UiGuard.Fire("SearchScreen.RefreshSuggestions", RefreshSuggestions);
            UpdateFocus();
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
