using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using OmegaTube.Config;
using OmegaTube.Data;
using Tizen.NUI;

namespace OmegaTube.Ui
{
    // DeArrow (dearrow.ajay.app): titles and thumbnails chosen by the community in place of clickbait ones, when
    // turned on (Settings > SponsorBlock). A card shows YouTube's title and thumbnail, asks for its video and swaps
    // them when the answer comes. Cards that ask together share a batch, one batch at a time: the core asks over one
    // kept-alive connection and decodes the thumbnails (WebP, which the TV does not draw) to small BMPs in the cache
    // folder. Newest requests go first and the oldest waiting ones are dropped, so a fast scroll does not queue the
    // whole feed; a card asks again when it is shown or focused. UI thread only.
    internal static class DeArrow
    {
        private const int GatherMs = 150;            // cards asking within this share a batch
        private const int BatchSize = 12;
        private const int MaxWanted = 48;            // beyond this the oldest requests are dropped
        private const int KeptAnswers = 3000;        // a few hundred bytes each
        private const int KeptPictures = 150;        // 170 KB each
        private const int RetryAfterFailureS = 60;
        private const int PictureRetryS = 300;   // the thumbnail server renders on demand, and declines when busy

        private static readonly Dictionary<string, Branding> known = new Dictionary<string, Branding>();
        private static readonly Queue<string> knownOrder = new Queue<string>();   // oldest answer first
        private static readonly List<string> wanted = new List<string>();         // newest last
        private static readonly Dictionary<string, List<Action>> waiting = new Dictionary<string, List<Action>>();
        private static List<string> asking;   // the batch in flight
        private static AppConfig config;
        private static Timer gather;
        private static DateTime pausedUntil;

        private static string CacheDir => Tizen.Applications.Application.Current.DirectoryInfo.Cache;

        public static void Init(AppConfig appConfig)
        {
            config = appConfig;
            // The previous session's pictures are not reused (the votes may have changed since): deleted off the UI
            // thread, sparing any this session has already written.
            DateTime start = DateTime.UtcNow;
            string dir = CacheDir;
            Task.Run(() =>
            {
                try
                {
                    foreach (FileInfo f in new DirectoryInfo(dir).GetFiles("dearrow-*"))
                    {
                        if (f.LastWriteTimeUtc < start)
                        {
                            f.Delete();
                        }
                    }
                }
                catch (Exception e)
                {
                    Tizen.Log.Warn("OmegaTube", "dearrow clean-up: " + e.Message);
                }
            });
        }

        private static bool Titles => config != null && config.DeArrowTitles;
        private static bool Thumbnails => config != null && config.DeArrowThumbnails;

        // A plain video: playlists and mixes show the list (their id is a video's), songs keep YouTube Music's
        // titles, chapter entries have made-up ids.
        private static bool Applies(VideoItem item) =>
            item != null && item.Kind == "video" && !item.Music && item.Id != null && item.Id.Length == 11;

        // The community's title when titles are on and it has one, else YouTube's.
        public static string Title(VideoItem item)
        {
            return Titles && Applies(item) && known.TryGetValue(item.Id, out Branding b) && b.Title.Length > 0
                   ? b.Title : item?.Title;
        }

        // The community's thumbnail (a local file) when thumbnails are on and it has one, else YouTube's.
        public static string Thumbnail(VideoItem item)
        {
            return Thumbnails && Applies(item) && known.TryGetValue(item.Id, out Branding b)
                   && !string.IsNullOrEmpty(b.Picture) ? b.Picture : item?.Thumbnail;
        }

        // Asks for the video unless DeArrow is off, paused after a failure, or has answered (a known answer is asked
        // again for a picture it misses). `ready` runs on the UI thread when the answer comes, not at all if the
        // request fails or is dropped. The same `ready` again only moves the video up the queue.
        public static void Request(VideoItem item, Action ready)
        {
            if (!(Titles || Thumbnails) || !Applies(item) || DateTime.Now < pausedUntil
                || (known.TryGetValue(item.Id, out Branding b)
                    && (b.Picture != null || !Thumbnails || DateTime.Now < b.RetryAt)))
            {
                return;
            }
            string id = item.Id;
            if (!waiting.TryGetValue(id, out List<Action> list))
            {
                waiting[id] = list = new List<Action>();
            }
            if (!list.Contains(ready))
            {
                list.Add(ready);
            }
            if (asking != null && asking.Contains(id))
            {
                return;   // its answer is on the way
            }
            wanted.Remove(id);
            wanted.Add(id);
            if (wanted.Count > MaxWanted)
            {
                waiting.Remove(wanted[0]);   // scrolled far past it
                wanted.RemoveAt(0);
            }
            Schedule();
        }

        private static void Schedule()
        {
            if (asking != null || gather != null || wanted.Count == 0)
            {
                return;
            }
            gather = new Timer(GatherMs);
            gather.Tick += (s, e) => UiGuard.Tick("DeArrow.gather", () =>
            {
                gather = null;
                UiGuard.Fire("DeArrow.load", Load);
                return false;   // one-shot
            });
            gather.Start();
        }

        private static async Task Load()
        {
            int n = Math.Min(BatchSize, wanted.Count);
            List<string> ids = wanted.GetRange(wanted.Count - n, n);
            wanted.RemoveRange(wanted.Count - n, n);
            bool pictures = Thumbnails;
            List<Branding> found;
            asking = ids;
            try
            {
                found = await YouTube.DeArrow(ids, pictures ? System.IO.Path.Combine(CacheDir, "dearrow-") : null);
            }
            finally
            {
                asking = null;
            }
            if (found == null)
            {
                // Network or DeArrow down: YouTube's titles for a while rather than a failing request per card.
                pausedUntil = DateTime.Now.AddSeconds(RetryAfterFailureS);
                waiting.Clear();
                wanted.Clear();
                return;
            }
            bool written = false;
            foreach (Branding b in found)
            {
                if (!known.ContainsKey(b.Id))
                {
                    knownOrder.Enqueue(b.Id);
                }
                known[b.Id] = b;
                written |= !string.IsNullOrEmpty(b.Picture);
                if (pictures && b.Picture == null)
                {
                    b.RetryAt = DateTime.Now.AddSeconds(PictureRetryS);
                }
            }
            while (knownOrder.Count > KeptAnswers)
            {
                known.Remove(knownOrder.Dequeue());
            }
            if (written)
            {
                Prune();
            }
            foreach (string id in ids)
            {
                if (waiting.TryGetValue(id, out List<Action> list))
                {
                    waiting.Remove(id);
                    foreach (Action ready in list)
                    {
                        UiGuard.Run("DeArrow.ready", ready);
                    }
                }
            }
            Schedule();
        }

        // Keeps the newest pictures in the cache folder. A card already showing a deleted one keeps its texture; the
        // video is asked again the next time a card of it is shown.
        private static void Prune()
        {
            try
            {
                FileInfo[] files = new DirectoryInfo(CacheDir).GetFiles("dearrow-*.bmp");
                Array.Sort(files, (a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
                for (int i = KeptPictures; i < files.Length; i++)
                {
                    files[i].Delete();
                    string id = System.IO.Path.GetFileNameWithoutExtension(files[i].Name).Substring("dearrow-".Length);
                    if (known.TryGetValue(id, out Branding b))
                    {
                        b.Picture = null;
                    }
                }
            }
            catch (Exception e)
            {
                Tizen.Log.Warn("OmegaTube", "dearrow prune: " + e.Message);
            }
        }
    }
}
