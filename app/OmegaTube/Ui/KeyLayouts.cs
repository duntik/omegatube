using System.Collections.Generic;
using OmegaTube.Config;

namespace OmegaTube.Ui
{
    // Layouts of the on-screen keyboard (search screen and text entry) and the choice between them.
    // A layout is four rows of the same length: 10 keys for the Latin ones, 12 for Russian (33 letters).
    // The user picks a main layout and, optionally, a second one in Settings > General; with two, the
    // keyboard shows a key that switches between them.
    public static class KeyLayouts
    {
        public class Layout
        {
            public string Id;       // stored in config.json
            public string Name;     // shown in Settings, in its own language
            public string Short;    // label of the switch key when this layout is the one it leads to
            public string Letters = "abc";   // label of the key that leaves the symbols page
            public string[][] Rows;
            public int Columns => Rows[0].Length;
        }

        // Widest layout: the screens create this many keys per row and hide the unused ones.
        public const int MaxColumns = 12;

        public static readonly Layout Qwerty = new Layout
        {
            Id = "qwerty", Name = "English (QWERTY)", Short = "EN",
            Rows = new[]
            {
                new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" },
                new[] { "q", "w", "e", "r", "t", "y", "u", "i", "o", "p" },
                new[] { "a", "s", "d", "f", "g", "h", "j", "k", "l", "'" },
                new[] { "z", "x", "c", "v", "b", "n", "m", ",", ".", "-" },
            },
        };
        public static readonly Layout Azerty = new Layout
        {
            Id = "azerty", Name = "Français (AZERTY)", Short = "FR",
            Rows = new[]
            {
                new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" },
                new[] { "a", "z", "e", "r", "t", "y", "u", "i", "o", "p" },
                new[] { "q", "s", "d", "f", "g", "h", "j", "k", "l", "m" },
                new[] { "w", "x", "c", "v", "b", "n", "é", "'", ".", "-" },
            },
        };
        public static readonly Layout QwertySpanish = new Layout
        {
            Id = "qwerty-es", Name = "Español (QWERTY)", Short = "ES",
            Rows = new[]
            {
                new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" },
                new[] { "q", "w", "e", "r", "t", "y", "u", "i", "o", "p" },
                new[] { "a", "s", "d", "f", "g", "h", "j", "k", "l", "ñ" },
                new[] { "z", "x", "c", "v", "b", "n", "m", ",", ".", "-" },
            },
        };
        // Standard ЙЦУКЕН order; ё, which sits apart on a physical keyboard, ends the second letter row.
        public static readonly Layout Russian = new Layout
        {
            Id = "ru", Name = "Русский (ЙЦУКЕН)", Short = "РУ", Letters = "абв",
            Rows = new[]
            {
                new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "." },
                new[] { "й", "ц", "у", "к", "е", "н", "г", "ш", "щ", "з", "х", "ъ" },
                new[] { "ф", "ы", "в", "а", "п", "р", "о", "л", "д", "ж", "э", "ё" },
                new[] { "я", "ч", "с", "м", "и", "т", "ь", "б", "ю", ",", "'", "?" },
            },
        };
        // Second page of every layout: accents and symbols.
        public static readonly Layout Symbols = new Layout
        {
            Id = "symbols", Name = "", Short = "",
            Rows = new[]
            {
                new[] { "à", "â", "ä", "á", "é", "è", "ê", "ë", "í", "î" },
                new[] { "ï", "ó", "ô", "ö", "ú", "ù", "û", "ü", "ç", "ñ" },
                new[] { "œ", "æ", "ß", "¿", "¡", "?", "!", "&", "#", "@" },
                new[] { ":", ";", "/", "+", "=", "(", ")", "\"", "'", "_" },
            },
        };

        // Layouts offered in Settings, in this order.
        public static readonly Layout[] All = { Qwerty, Azerty, QwertySpanish, Russian };

        // The app's settings, set once at startup.
        public static AppConfig Config;

        // The user's layouts (one or two); never empty.
        public static List<Layout> Layouts => Config != null ? Active(Config) : new List<Layout> { Qwerty };

        // The layout a keyboard shows now, and the one the switch key leads to.
        public static Layout CurrentLayout
        {
            get
            {
                List<Layout> l = Layouts;
                return l[Current < l.Count ? Current : 0];
            }
        }
        public static Layout NextLayout
        {
            get
            {
                List<Layout> l = Layouts;
                return l[((Current < l.Count ? Current : 0) + 1) % l.Count];
            }
        }
        public static void Switch()
        {
            int n = Layouts.Count;
            Current = ((Current < n ? Current : 0) + 1) % n;
        }

        // Index, in Active(), of the layout shown when a keyboard opens. Kept for the session, so the
        // keyboard reopens on the layout used last; starts on the main one.
        public static int Current;

        public static Layout Find(string id)
        {
            foreach (Layout l in All)
            {
                if (l.Id == id)
                {
                    return l;
                }
            }
            return null;
        }

        // The layout matching an app language, used until the user picks one.
        public static Layout DefaultFor(string uiLanguage)
        {
            return uiLanguage == "fr" ? Azerty : uiLanguage == "es" ? QwertySpanish : uiLanguage == "ru" ? Russian : Qwerty;
        }

        // The user's layouts: the main one, then the second one when it is set and different.
        // A Russian main layout with no second one gets QWERTY, since most channel and brand names are Latin.
        public static List<Layout> Active(AppConfig config)
        {
            Layout main = Find(config.KeyboardLayout) ?? DefaultFor(config.UiLanguage);
            var list = new List<Layout> { main };
            Layout second = Find(config.KeyboardLayout2);
            if (second == null && config.KeyboardLayout2 != "none" && main == Russian)
            {
                second = Qwerty;
            }
            if (second != null && second != main)
            {
                list.Add(second);
            }
            return list;
        }

        // Width of one of n keys sharing `total` pixels with `gap` between them.
        public static int KeyWidth(int total, int gap, int n) => (total - (n - 1) * gap) / n;

        // Column reached when moving between two rows that hold a different number of keys.
        public static int MapColumn(int col, int from, int to)
        {
            int c = col * to / from;
            return c < 0 ? 0 : c > to - 1 ? to - 1 : c;
        }
    }
}
