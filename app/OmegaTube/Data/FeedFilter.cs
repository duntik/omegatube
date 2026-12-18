using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OmegaTube.Config;

namespace OmegaTube.Data
{
    // What the browsing feeds leave out: the videos of blocked channels ("Block channel" in a video's menu) and, with
    // "Hide watched videos" on, the ones watched to the end. Home, Subscriptions, the menu sections and the player's
    // suggestions take both out, search results only the blocked channels (a search is often for a video already
    // seen). A channel's own page, History and the playlists show everything: what is there was chosen.
    public static class FeedFilter
    {
        public static AppConfig Config;   // set at start-up

        // The loader's pages without the videos of blocked channels; watched: without the watched ones too while the
        // setting is on. Read for each page, so a change in Settings applies from the next one.
        public static Func<string, Task<FeedPage>> Wrap(Func<string, Task<FeedPage>> loader, bool watched)
        {
            return async continuation => Apply(await loader(continuation), watched);
        }

        private static FeedPage Apply(FeedPage page, bool watched)
        {
            Predicate<VideoItem> hidden = v => Hidden(v, watched);
            page.Items.RemoveAll(hidden);
            page.Highlights.RemoveAll(hidden);
            foreach (Shelf s in page.Shelves)
            {
                s.Items.RemoveAll(hidden);
                // More of a home row: the same browse call as ShelfList's, filtered alike.
                s.Loader = s.Loader ?? Wrap(c => YouTube.Browse("", c), watched);
            }
            page.Shelves.RemoveAll(s => s.Items.Count == 0);   // a row of nothing but hidden videos
            return page;
        }

        // Songs stay however often they were played to the end (lists have no single video to have watched).
        public static bool Hidden(VideoItem v, bool watched) =>
            Blocked(v) || (watched && Config.HideWatched && !v.IsList && !v.Music && Watched(v));

        // Watched to the end: on this TV (or marked so in its menu), or as the account's progress on YouTube says.
        public static bool Watched(VideoItem v) => Math.Max(LocalStore.Progress(v.Id), v.WatchedPercent / 100.0) >= 0.95;

        public static bool Blocked(VideoItem v) => Find(v.ChannelId, v.Channel) != null;

        // The blocked entry of a channel: by its id, or by its name for a card that comes without the id.
        public static BlockedChannel Find(string id, string name)
        {
            id = id ?? "";
            name = name ?? "";
            foreach (BlockedChannel b in Config.BlockedChannels)
            {
                if (id.Length > 0 ? b.Id == id : name.Length > 0 && b.Name == name)
                {
                    return b;
                }
            }
            return null;
        }

        // Where the item at `index` of a feed on display is once the hidden ones are out (the next kept one when it
        // goes too): the focus stays in place.
        public static int Kept(List<VideoItem> list, int index, Predicate<VideoItem> hidden)
        {
            int kept = 0;
            for (int i = 0; i < index && i < list.Count; i++)
            {
                if (!hidden(list[i]))
                {
                    kept++;
                }
            }
            return kept;
        }
    }
}
