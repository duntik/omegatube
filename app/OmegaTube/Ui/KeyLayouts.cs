using System.Collections.Generic;
using OmegaTube.Config;

namespace OmegaTube.Ui
{
    // Layouts of the on-screen keyboard (OnScreenKeyboard.cs) and the choice between them.
    // A layout is four rows of keys in the language's own shape (a row may be shorter than another: the keyboard
    // centres it), written as space-separated keys. Letters with accents are not keys of their own: holding OK on a
    // letter offers them (é è ê… on e), the layout's own language first, then the other Latin or Cyrillic ones.
    // The user picks a main layout and, optionally, a second one in Settings > General; with two, the keyboard shows
    // a key that switches between them.
    public static class KeyLayouts
    {
        public class Layout
        {
            public string Id;       // stored in config.json
            public string Name;     // shown in Settings, in its own language
            public string Short;    // label of the switch key when this layout is the one it leads to
            public string Letters;  // label of the key that leaves the symbols page
            public string[][] Rows;
            public int Widest;      // keys in the longest row: sets the key width
            internal Dictionary<string, string> Own;      // the language's variants, offered first
            internal Dictionary<string, string> Common;   // then the script's other ones

            // Variants of a key held down, without the key itself; empty when it has none.
            public string[] Variants(string key)
            {
                var list = new List<string>();
                foreach (Dictionary<string, string> table in new[] { Own, Common })
                {
                    if (table != null && table.TryGetValue(key, out string v))
                    {
                        foreach (string s in v.Split(' '))
                        {
                            if (s.Length > 0 && s != key && !list.Contains(s))
                            {
                                list.Add(s);
                            }
                        }
                    }
                }
                return list.ToArray();
            }
        }

        // Longest row of any layout: the keyboards create this many keys per row and hide the unused ones.
        public const int MaxColumns = 12;
        public const int MaxVariants = 10;

        private const string Digits = "1 2 3 4 5 6 7 8 9 0";

        // Accents of the Latin languages, and the punctuation kept on the letter pages.
        private static readonly Dictionary<string, string> Latin = new Dictionary<string, string>
        {
            ["a"] = "á à â ä ã å ą ā æ", ["c"] = "ç č ć", ["d"] = "ď", ["e"] = "é è ê ë ě ę ē", ["g"] = "ğ",
            ["i"] = "í ì î ï ı", ["l"] = "ł", ["n"] = "ñ ň ń", ["o"] = "ó ò ô ö õ ø ő œ", ["r"] = "ř",
            ["s"] = "š ś ş ß", ["t"] = "ť", ["u"] = "ú ù û ü ů ű ū", ["y"] = "ý ÿ", ["z"] = "ž ź ż",
            [","] = "' ; :", ["."] = "… ! ?", ["-"] = "_ – —", ["'"] = "\" ’ « »",
        };
        private static readonly Dictionary<string, string> Cyrillic = new Dictionary<string, string>
        {
            ["е"] = "ё є", ["ь"] = "ъ", ["и"] = "і ї", ["г"] = "ґ", ["у"] = "ў", ["э"] = "є", ["і"] = "ї",
            [","] = "; :", ["."] = "… ! ?", ["-"] = "_ – —", ["'"] = "ʼ ’ « » \"",
        };
        private static readonly Dictionary<string, string> Greek = new Dictionary<string, string>
        {
            ["α"] = "ά", ["ε"] = "έ", ["η"] = "ή", ["ι"] = "ί ϊ ΐ", ["ο"] = "ό", ["υ"] = "ύ ϋ ΰ", ["ω"] = "ώ",
            [","] = "; :", ["."] = "… ! ;", ["-"] = "_ – —",
        };

        private static Layout Make(string id, string name, string shortName, string letters, Dictionary<string, string> common,
                                   Dictionary<string, string> own, params string[] rows)
        {
            var layout = new Layout { Id = id, Name = name, Short = shortName, Letters = letters, Common = common, Own = own };
            layout.Rows = new string[rows.Length][];
            for (int r = 0; r < rows.Length; r++)
            {
                layout.Rows[r] = rows[r].Split(' ');
                layout.Widest = System.Math.Max(layout.Widest, layout.Rows[r].Length);
            }
            return layout;
        }

        private static Dictionary<string, string> Own(params string[] pairs)
        {
            var d = new Dictionary<string, string>();
            for (int i = 0; i + 1 < pairs.Length; i += 2)
            {
                d[pairs[i]] = pairs[i + 1];
            }
            return d;
        }

        // As on a phone keyboard, the apostrophe is held on the comma.
        public static readonly Layout Qwerty = Make("qwerty", "English (QWERTY)", "EN", "abc", Latin, null,
            Digits, "q w e r t y u i o p", "a s d f g h j k l", "z x c v b n m , . -");
        public static readonly Layout Azerty = Make("azerty", "Français (AZERTY)", "FR", "abc", Latin,
            Own("e", "é è ê ë", "a", "à â æ", "c", "ç", "u", "ù û ü", "i", "î ï", "o", "ô œ", "y", "ÿ"),
            Digits, "a z e r t y u i o p", "q s d f g h j k l m", "w x c v b n é ' . -");
        public static readonly Layout QwertySpanish = Make("qwerty-es", "Español (QWERTY)", "ES", "abc", Latin,
            Own("a", "á", "e", "é", "i", "í", "o", "ó", "u", "ú ü", "n", "ñ", ".", "¿ ¡ … ! ?"),
            Digits, "q w e r t y u i o p", "a s d f g h j k l ñ", "z x c v b n m , . -");
        public static readonly Layout German = Make("qwertz-de", "Deutsch (QWERTZ)", "DE", "abc", Latin,
            Own("a", "ä", "o", "ö", "u", "ü", "s", "ß"),
            Digits, "q w e r t z u i o p ü", "a s d f g h j k l ö ä", "y x c v b n m , . -");
        public static readonly Layout Italian = Make("qwerty-it", "Italiano (QWERTY)", "IT", "abc", Latin,
            Own("a", "à", "e", "è é", "i", "ì", "o", "ò", "u", "ù"),
            Digits, "q w e r t y u i o p", "a s d f g h j k l '", "z x c v b n m , . -");
        public static readonly Layout Portuguese = Make("qwerty-pt", "Português (QWERTY)", "PT", "abc", Latin,
            Own("a", "ã á â à", "e", "é ê", "i", "í", "o", "õ ó ô", "u", "ú ü"),
            Digits, "q w e r t y u i o p", "a s d f g h j k l ç", "z x c v b n m , . -");
        public static readonly Layout Polish = Make("qwerty-pl", "Polski (QWERTY)", "PL", "abc", Latin,
            Own("a", "ą", "c", "ć", "e", "ę", "l", "ł", "n", "ń", "o", "ó", "s", "ś", "z", "ż ź"),
            Digits, "q w e r t y u i o p", "a s d f g h j k l", "z x c v b n m , . -");
        public static readonly Layout Czech = Make("qwertz-cs", "Čeština (QWERTZ)", "CS", "abc", Latin,
            Own("e", "ě é", "s", "š", "c", "č", "r", "ř", "z", "ž", "y", "ý", "a", "á", "i", "í", "u", "ú ů",
                "d", "ď", "t", "ť", "n", "ň", "o", "ó"),
            Digits, "q w e r t z u i o p ú", "a s d f g h j k l ů", "y x c v b n m , . -");
        public static readonly Layout Turkish = Make("q-tr", "Türkçe (Q)", "TR", "abc", Latin, null,
            Digits, "q w e r t y u ı o p ğ ü", "a s d f g h j k l ş i", "z x c v b n m ö ç , .");
        // ЙЦУКЕН; ё (apart on a physical keyboard) is held on е.
        public static readonly Layout Russian = Make("ru", "Русский (ЙЦУКЕН)", "РУ", "абв", Cyrillic, Own("е", "ё"),
            Digits, "й ц у к е н г ш щ з х ъ", "ф ы в а п р о л д ж э", "я ч с м и т ь б ю , . -");
        public static readonly Layout Ukrainian = Make("uk", "Українська (ЙЦУКЕН)", "УК", "абв", Cyrillic,
            Own("г", "ґ", "'", "ʼ ’"),
            Digits, "й ц у к е н г ш щ з х ї", "ф і в а п р о л д ж є", "я ч с м и т ь б ю ' , .");
        public static readonly Layout GreekLayout = Make("el", "Ελληνικά", "ΕΛ", "αβγ", Greek, null,
            Digits, "; ς ε ρ τ υ θ ι ο π", "α σ δ φ γ η ξ κ λ", "ζ χ ψ ω β ν μ , . -");

        // Second page of every layout: punctuation and symbols (the accents are held on the letters).
        public static readonly Layout Symbols = Make("symbols", "", "", "", null,
            Own("?", "¿", "!", "¡", "-", "– —", "\"", "„ “ ” « »", "'", "‘ ’ ‚ `", "$", "¢ ¥ ₽ ₴ ₺", "%", "‰",
                ".", "…", "*", "•", "/", "\\", "=", "≠ ≈", "+", "±"),
            Digits, "! ? @ # & % * + = /", "( ) \" ' : ; _ - ~ |", ", . € $ £ « » ° ^ \\");

        // Layouts offered in Settings, in this order.
        public static readonly Layout[] All =
        {
            Qwerty, Azerty, QwertySpanish, German, Italian, Portuguese, Polish, Czech, Turkish, Russian, Ukrainian, GreekLayout,
        };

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
            switch (uiLanguage)
            {
                case "fr": return Azerty;
                case "es": return QwertySpanish;
                case "cs": return Czech;
                case "ru": return Russian;
                default: return Qwerty;
            }
        }

        // The user's layouts: the main one, then the second one when it is set and different.
        // A non-Latin main layout with no second one gets QWERTY, since most channel and brand names are Latin.
        public static List<Layout> Active(AppConfig config)
        {
            Layout main = Find(config.KeyboardLayout) ?? DefaultFor(config.UiLanguage);
            var list = new List<Layout> { main };
            Layout second = Find(config.KeyboardLayout2);
            if (second == null && config.KeyboardLayout2 != "none" && main.Common != Latin)
            {
                second = Qwerty;
            }
            if (second != null && second != main)
            {
                list.Add(second);
            }
            return list;
        }
    }
}
