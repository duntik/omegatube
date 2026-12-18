using System.Collections.Generic;
using System.Threading.Tasks;
using OmegaTube.Config;
using OmegaTube.Data;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static OmegaTube.I18n;

namespace OmegaTube.Ui
{
    // On-screen keyboard (OnScreenKeyboard.cs, in the user's layouts) + live suggestions + one row of results.
    // The recent searches (LocalStore) fill the suggestions while nothing is typed; while typing, up to three that
    // start with the text come before YouTube's. OK held on one offers to remove it.
    public class SearchScreen : Screen
    {
        private enum KeyAction { Space, Delete, Clear, Search }
        private const int KeyW = 86, KeyH = 72, KeyGap = 8;
        private const int KbX = 80, KbY = 190;
        private const int HistoryMatches = 3;   // recent searches above YouTube's suggestions while typing

        private enum Zone { Keyboard, Suggestions, AddButton, Results }

        private readonly TextLabel queryLabel;
        private readonly TextLabel addButton;
        private readonly OnScreenKeyboard keyboard;
        private readonly TextLabel suggestionsTitle;
        private readonly List<View> suggestionRows = new List<View>();
        private readonly List<ImageView> suggestionIcons = new List<ImageView>();
        private readonly List<TextLabel> suggestionLabels = new List<TextLabel>();
        private readonly View resultsHost;
        private List<string> suggestions = new List<string>();
        private List<string> youTubeSuggestions = new List<string>();
        private int historyCount;           // the first suggestions are recent searches
        private string held;                // the recent search OK is down on (null once the hold went off)
        private Timer holdTimer;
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

            // The action keys' labels, in KeyAction's order.
            keyboard = new OnScreenKeyboard(KeyW, KeyH, KeyGap, new System.Func<string>[]
            {
                () => T("Space"), () => "← " + T("Delete"), () => T("Clear"), () => T("Search"),
            }, repeatAction: (int)KeyAction.Delete, litAction: (int)KeyAction.Search);
            keyboard.Position = new Position(KbX, KbY);
            keyboard.Typed = s =>
            {
                query += s;
                QueryChanged();
            };
            keyboard.Pressed = i => PressAction((KeyAction)i);
            Root.Add(keyboard);

            suggestionsTitle = Widgets.Label("", Theme.BodySize, Theme.TextDim, 700);
            suggestionsTitle.Position = new Position(1060, 190);
            Root.Add(suggestionsTitle);
            // A clock before a recent search, a magnifier before YouTube's suggestions (as in the YouTube TV app).
            for (int i = 0; i < 7; i++)
            {
                var row = new View { Position = new Position(1060, 240 + i * 54), Size = new Size(780, 50) };
                var icon = Widgets.Icon("search", 30);
                icon.Position = new Position(14, 10);
                row.Add(icon);
                var s = Widgets.Label("", Theme.BodySize + 2, Theme.Text, 710, 50);
                s.Position = new Position(58, 0);
                s.VerticalAlignment = VerticalAlignment.Center;
                row.Add(s);
                Root.Add(row);
                suggestionRows.Add(row);
                suggestionIcons.Add(icon);
                suggestionLabels.Add(s);
            }

            resultsHost = new View { Position = new Position(KbX - Theme.FocusMargin, 610), Size = new Size(1920 - KbX + Theme.FocusMargin, 470),
                                     ClippingMode = ClippingModeType.ClipChildren };
            Root.Add(resultsHost);
            ShowSuggestions();
        }

        // The user may have changed the layouts, or cleared or turned off the search history, in Settings since
        // the last visit.
        public override void OnShow()
        {
            base.OnShow();
            keyboard.Relabel();
            ShowSuggestions();
        }

        // OK held down on a letter or a recent search must not act later on a hidden screen.
        public override void OnHide()
        {
            base.OnHide();
            keyboard.Focused = false;
            StopHolding();
        }

        private int SuggestionCount => System.Math.Min(suggestions.Count, suggestionLabels.Count);

        private void UpdateFocus()
        {
            queryLabel.Text = query.Length > 0 ? query + "_" : T("Search YouTube…");
            queryLabel.TextColor = query.Length > 0 ? Theme.Text : Theme.TextDim;
            keyboard.Focused = zone == Zone.Keyboard;
            for (int i = 0; i < suggestionRows.Count; i++)
            {
                bool focused = zone == Zone.Suggestions && i == suggestionIndex;
                suggestionRows[i].BackgroundColor = focused ? Theme.SurfaceFocused : Color.Transparent;
                suggestionIcons[i].Color = focused ? Theme.IconTint : Theme.IconDim;
            }
            addButton.BackgroundColor = zone == Zone.AddButton ? Theme.Accent : Theme.Surface;
            results?.SetFocused(zone == Zone.Results);
        }

        public override bool OnKey(string key)
        {
            // Typing on a keyboard edits the query from anywhere on the screen (to refine the search from the results).
            if (zone != Zone.Keyboard && (App.KeyText.Length > 0 || key == "BackSpace"))
            {
                zone = Zone.Keyboard;
            }
            switch (zone)
            {
                case Zone.Keyboard:
                    return KeyboardKey(key);
                case Zone.Suggestions:
                    if (key != "Return")
                    {
                        StopHolding();   // another key while OK is held on a recent search: neither search nor remove it
                    }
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
                    else if (key == "Return" && suggestionIndex < historyCount)
                    {
                        Hold(suggestions[suggestionIndex]);
                    }
                    else if (key == "Return" && suggestionIndex < suggestions.Count)
                    {
                        SearchFor(suggestions[suggestionIndex]);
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
                        keyboard.FocusActionRow();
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
                        Data.VideoItem item = results.FocusedItem;
                        App.PressCard(item, () => App.Play(item), CardsChanged);
                    }
                    break;
            }
            UpdateFocus();
            return true;
        }

        // The keyboard paints itself, and Typed / Pressed refresh the screen: only a move out of it is left here.
        private bool KeyboardKey(string key)
        {
            if (keyboard.Key(key))
            {
                return true;
            }
            switch (key)
            {
                case "Up":
                    if (results != null)
                    {
                        zone = Zone.AddButton;
                    }
                    break;
                case "Down":
                    if (results != null && results.Count > 0)
                    {
                        zone = Zone.Results;
                    }
                    break;
                case "Right":
                    if (SuggestionCount > 0)
                    {
                        zone = Zone.Suggestions;
                        suggestionIndex = 0;
                    }
                    break;
                case "Left":   // back to the home rail
                case "XF86Back":
                case "Escape":
                    return false;
            }
            UpdateFocus();
            return true;
        }

        private void PressAction(KeyAction action)
        {
            switch (action)
            {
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
            QueryChanged();
        }

        // Also called for a letter typed when OK comes up, outside OnKey: the screen updates itself.
        private void QueryChanged()
        {
            UiGuard.Fire("SearchScreen.RefreshSuggestions", RefreshSuggestions);
            ShowSuggestions();   // the recent searches follow the text at once, without waiting for YouTube
        }

        // Debounced: only the latest keystroke's request updates the list. Nothing typed: the recent searches
        // right away.
        private async Task RefreshSuggestions()
        {
            int generation = ++suggestGeneration;
            List<string> list = new List<string>();
            if (query.Trim().Length > 0)
            {
                await Task.Delay(250);
                if (generation != suggestGeneration)
                {
                    return;
                }
                list = await YouTubeSuggest(query);
                if (generation != suggestGeneration)
                {
                    return;
                }
            }
            youTubeSuggestions = list;
            ShowSuggestions();
        }

        // The recent searches starting with the text (all of them while nothing is typed), then YouTube's
        // suggestions that are not among them. Only the list is drawn here: UpdateFocus runs on every key.
        private void ShowSuggestions()
        {
            string q = query.Trim();
            var list = new List<string>();
            if (App.Config.SearchHistory)
            {
                int max = q.Length == 0 ? suggestionLabels.Count : HistoryMatches;
                foreach (string s in LocalStore.Searches)
                {
                    if (list.Count == max)
                    {
                        break;
                    }
                    if (s.StartsWith(q, System.StringComparison.OrdinalIgnoreCase))
                    {
                        list.Add(s);
                    }
                }
            }
            int recent = list.Count;
            foreach (string s in youTubeSuggestions)
            {
                if (!list.Exists(h => string.Equals(h, s, System.StringComparison.OrdinalIgnoreCase)))
                {
                    list.Add(s);
                }
            }
            suggestionsTitle.Text = q.Length == 0 && recent > 0 ? T("Recent searches") : T("Suggestions");
            for (int i = 0; i < suggestionLabels.Count; i++)
            {
                suggestionLabels[i].Text = i < list.Count ? list[i] : "";
                if ((i < recent) != (i < historyCount))
                {
                    suggestionIcons[i].ResourceUrl = Theme.Icon(i < recent ? "history" : "search");
                }
                Widgets.SetVisible(suggestionIcons[i], i < list.Count);
            }
            suggestions = list;
            historyCount = recent;
            suggestionIndex = System.Math.Max(0, System.Math.Min(suggestionIndex, SuggestionCount - 1));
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
            if (App.Config.SearchHistory)
            {
                LocalStore.AddSearch(q);
                ShowSuggestions();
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

        // The menu of a result marked it watched or blocked its channel: the bars are redrawn and the channel's
        // videos taken out (the results keep the watched ones, see FeedFilter).
        private void CardsChanged()
        {
            results.RefreshProgress();
            results.Drop(Data.FeedFilter.Blocked);
            if (results.Count == 0)
            {
                zone = Zone.Keyboard;
                keyboard.FocusActionRow();
            }
            UpdateFocus();
        }

        // A suggestion or a recent search picked: it becomes the text, and the list follows it as when typing.
        private void SearchFor(string text)
        {
            query = text;
            RunSearch();
            QueryChanged();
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

        // ---- OK held on a recent search ----
        // As on the keyboard, OK sends one press and one release however long it is down (App.KeyReleased): a tap
        // searches it again, a hold offers to remove it.

        private void Hold(string search)
        {
            if (holdTimer != null)
            {
                return;   // OK repeating while held (a PC keyboard)
            }
            held = search;
            App.KeyReleased += OnReleased;
            holdTimer = new Timer(OnScreenKeyboard.HoldMs);
            holdTimer.Tick += (s, e) => UiGuard.Tick("SearchScreen.hold", OnHeld);
            holdTimer.Start();
        }

        private bool OnHeld()
        {
            AskRemove(held);
            held = null;   // the release has nothing left to do
            return false;
        }

        private void OnReleased(string key, uint heldMs)
        {
            if (key != "Return")
            {
                return;
            }
            string search = held;
            StopHolding();
            if (search == null)
            {
                return;
            }
            // Timed from the key events, so a timer running late on a busy TV changes nothing (0: the events carry
            // no time, a tap).
            if (heldMs >= OnScreenKeyboard.HoldMs)
            {
                AskRemove(search);
            }
            else
            {
                SearchFor(search);
            }
        }

        private void StopHolding()
        {
            if (holdTimer == null)
            {
                return;
            }
            App.KeyReleased -= OnReleased;
            holdTimer.Stop();
            holdTimer.Dispose();
            holdTimer = null;
            held = null;
        }

        private void AskRemove(string search)
        {
            App.Confirm(T("Remove “{0}” from your search history?", search), () => UiGuard.Run("SearchScreen.RemoveSearch", () =>
            {
                LocalStore.RemoveSearch(search);
                ShowSuggestions();
            }), null, T("Remove"), T("Cancel"));
        }
    }
}
