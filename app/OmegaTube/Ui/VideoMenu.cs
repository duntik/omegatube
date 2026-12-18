using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OmegaTube.Config;
using OmegaTube.Data;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static OmegaTube.I18n;

namespace OmegaTube.Ui
{
    // What a video card offers besides playing, opened by holding OK on it (App.PressCard): play from the start,
    // go to the channel, save to a playlist, mark as watched / unwatched (on this TV: the bar and the resume point),
    // block / unblock the channel (its videos leave the feeds, see FeedFilter). Back closes it.
    public class VideoMenu : View, IModal
    {
        private const int ListW = 820;

        private readonly App app;
        private readonly VideoItem video;
        private readonly Action changed;   // the watched state changed or the channel is blocked: the screen redraws
        private readonly ListPanel list;
        private readonly TextLabel note;   // what the menu waits for: the video's details ("Opening the channel…")
        private readonly List<Action> actions = new List<Action>();
        private int channelLine = -1, blockLine = -1;   // these stay open (busy) until the video's details come
        private bool busy, closed;

        public event Action Closed;

        // channel: offer "Go to channel" (not on the channel's own page).
        public VideoMenu(App app, VideoItem video, Action changed, bool channel)
        {
            this.app = app;
            this.video = video;
            this.changed = changed;
            Size = new Size(1920, 1080);
            BackgroundColor = Theme.Scrim;

            var items = new List<ListPanel.Item>();
            // Only where the player would resume (the music player starts every song at its beginning).
            if (!(video.Music && app.Config.Player.MusicPlayer) && PlayerScreen.ResumePoint(video) > 0)
            {
                Offer(items, T("Play from the start"), "restart", () => app.Play(video, 0));
            }
            if (channel)
            {
                channelLine = items.Count;
                Offer(items, T("Go to channel"), "person", () => UiGuard.Fire("VideoMenu.channel", OpenChannel));
            }
            Offer(items, T("Save to…"), "playlist_add", () => app.SaveToPlaylist(video, app.Toast));
            if (FeedFilter.Watched(video))
            {
                Offer(items, T("Mark as unwatched"), "history", () => SetWatched(false));
            }
            else
            {
                Offer(items, T("Mark as watched"), "check", () => SetWatched(true));
            }
            BlockedChannel blocked = FeedFilter.Find(video.ChannelId, video.Channel);
            if (blocked != null)
            {
                Offer(items, T("Unblock channel"), "block", () => Unblock(blocked));
            }
            else
            {
                blockLine = items.Count;
                Offer(items, T("Block channel"), "block", () => UiGuard.Fire("VideoMenu.block", Block));
            }

            list = new ListPanel();
            Add(list);
            // ListPanel places itself by its bottom-right corner: centre it from its height.
            int height = 84 + items.Count * 66 + 14;
            int bottom = (1080 + height) / 2;
            list.Open(video.Title, items, (1920 + ListW) / 2, bottom, ListW, 0);
            note = Widgets.Label("", Theme.BodySize + 2, Color.White, 1400, 60);
            note.HorizontalAlignment = HorizontalAlignment.Center;
            note.VerticalAlignment = VerticalAlignment.Center;
            note.Position = new Position(260, bottom + 20);
            Add(note);
        }

        private void Offer(List<ListPanel.Item> items, string text, string icon, Action action)
        {
            items.Add(new ListPanel.Item { Text = text, Icon = icon });
            actions.Add(action);
        }

        private void SetWatched(bool watched)
        {
            if (watched)
            {
                LocalStore.MarkWatched(video.Id);
            }
            else
            {
                LocalStore.ForgetPosition(video.Id);
            }
            // YouTube's progress too, on this card: no resume from it either way (the account keeps its own).
            video.WatchedPercent = watched ? 100 : 0;
            changed?.Invoke();
        }

        // Through the video's details (the player's own request), even when the card has the channel id: they also
        // say whether the account is subscribed, which the channel page does not.
        private async Task OpenChannel()
        {
            busy = true;
            note.Text = T("Opening the channel…");
            VideoDetails d = await YouTube.Details(video.Id);
            if (closed)
            {
                return;   // Back while it loaded
            }
            Close();
            if (d.Error != null || d.ChannelId.Length == 0)
            {
                app.Toast(T("Channel unavailable"));
                return;
            }
            string name = d.Channel.Length > 0 ? d.Channel : video.Channel;
            app.Push(new ChannelScreen(app, d.ChannelId, name, d.ChannelAvatar, d.Subscribed));
        }

        // Its videos leave the feeds: the screen's own at once (changed), Home's others when next shown. A card
        // without the channel id (mixes, YouTube Music) waits for the video's details.
        private async Task Block()
        {
            string id = video.ChannelId, name = video.Channel;
            if (id.Length == 0)
            {
                busy = true;
                note.Text = T("Loading…");
                VideoDetails d = await YouTube.Details(video.Id);
                if (closed)
                {
                    return;   // Back while it loaded
                }
                id = d.Error == null ? d.ChannelId : "";
                name = d.Channel.Length > 0 ? d.Channel : name;
            }
            Close();
            if (id.Length == 0)
            {
                app.Toast(T("Channel unavailable"));
                return;
            }
            BlockedChannel channel = FeedFilter.Find(id, name);
            if (channel == null)
            {
                channel = new BlockedChannel { Id = id, Name = name.Length > 0 ? name : id };
                app.Config.BlockedChannels.Add(channel);
                app.Config.Save();
            }
            changed?.Invoke();
            app.Toast(T("Channel blocked: {0}", channel.Name));
        }

        private void Unblock(BlockedChannel channel)
        {
            app.Config.BlockedChannels.Remove(channel);
            app.Config.Save();
            app.Home.InvalidateFeeds();   // its videos come back as the feeds reload
            app.Toast(T("Channel unblocked: {0}", channel.Name));
        }

        // ---------------------------------------------------------------- IModal

        public bool OnKey(string key)
        {
            if (key == "XF86Back" || key == "Escape")
            {
                Close();
                return true;
            }
            if (busy)
            {
                return true;
            }
            switch (key)
            {
                case "Up":
                    list.Move(-1);
                    break;
                case "Down":
                    list.Move(1);
                    break;
                case "Return":
                    Action action = actions[list.Index];
                    if (list.Index != channelLine && list.Index != blockLine)
                    {
                        Close();   // first: "Save to…" opens a modal of its own
                    }
                    action();
                    break;
            }
            return true;
        }

        private void Close()
        {
            if (closed)
            {
                return;
            }
            closed = true;
            Unparent();
            Closed?.Invoke();
            Dispose();
        }
    }
}
