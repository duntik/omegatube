using System;
using System.Globalization;
using OmegaTube.Data;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace OmegaTube.Ui
{
    // The still of the seek target above the player's seek bar, from the video's storyboard (YouTube's sheets of small
    // frames). A sheet is one image in an ImageView whose PixelArea picks the frame, as in CardPreviews. The last few
    // sheets stay loaded, so seeking back and forth fetches nothing again, and a held key racing across the video asks
    // for a new sheet at most every LoadGapMs (the frame shown last stays up meanwhile). A sheet that fails to load
    // shows nothing rather than a broken picture. Position is where its bottom centre goes. UI thread only.
    internal class SeekPreview : View
    {
        private const int FrameHeight = 180;   // on screen: YouTube's 160 x 90 frames at twice their size
        private const int Border = 3;
        private const int KeptSheets = 4;      // a 5 x 5 sheet of 160 x 90 frames is an 800 x 450 texture
        private const int LoadGapMs = 300;

        private class Sheet
        {
            public int Index = -1;   // sheet number, -1: none
            public bool Ready;
            public bool Failed;      // not loaded (network): tried again on the next seek
            public long Used;        // the higher, the more recently wanted
            public ImageView View;
        }

        private readonly Sheet[] sheets = new Sheet[KeptSheets];
        private readonly RelativeVector4 cell = new RelativeVector4(0f, 0f, 1f, 1f);   // reused: one per key press otherwise
        private Storyboard board;
        private Sheet shown;          // the sheet on screen (null: nothing yet for this seek)
        private int wanted = -1;      // frame of the seek target, -1: not seeking
        private long uses;
        private int lastLoad;         // Environment.TickCount: a wall clock set back would stall the loads
        private Timer loadTimer;

        public SeekPreview()
        {
            ParentOrigin = Tizen.NUI.ParentOrigin.TopLeft;
            PivotPoint = Tizen.NUI.PivotPoint.BottomCenter;
            PositionUsesPivotPoint = true;
            BackgroundColor = Theme.Player.Text;   // the border, round the frame
            Opacity = 0f;
            for (int i = 0; i < KeptSheets; i++)
            {
                var sheet = new Sheet { View = new ImageView { Position = new Position(Border, Border), Opacity = 0f } };
                sheet.View.ResourceReady += (s, e) => UiGuard.Run("SeekPreview.ready", () => OnReady(sheet));
                sheets[i] = sheet;
                Add(sheet.View);
            }
        }

        // The playing video's frames (null: it has none, nothing shows). The sheets of another video are let go.
        public void SetStoryboard(Storyboard storyboard)
        {
            if (storyboard != null && board != null && storyboard.Url == board.Url)
            {
                return;   // the same video again (quality or audio track change)
            }
            Release();
            board = storyboard;
            if (board != null)
            {
                var frame = new Size(FrameHeight * board.Width / board.Height, FrameHeight);
                foreach (Sheet sheet in sheets)
                {
                    sheet.View.Size = frame;
                }
                Size = new Size(frame.Width + 2 * Border, frame.Height + 2 * Border);
            }
        }

        // Shows the frame at `ms`, once its sheet is in; until then the frame shown last stays (nothing at first).
        public void ShowAt(long ms)
        {
            if (board == null)
            {
                return;
            }
            wanted = (int)Math.Max(0, Math.Min(board.Count - 1, ms / board.IntervalMs));
            Present();
        }

        // The seek is over: hidden until the next one, which starts without the old frame.
        public void End()
        {
            if (wanted < 0)
            {
                return;   // already over (asked on every tick of the controls)
            }
            loadTimer?.Stop();
            loadTimer = null;
            wanted = -1;
            if (shown != null)
            {
                shown.View.Opacity = 0f;
                shown = null;
            }
            Opacity = 0f;
            foreach (Sheet sheet in sheets)
            {
                if (!sheet.Ready)
                {
                    sheet.Index = -1;   // still loading or failed: asked again when wanted
                    sheet.Failed = false;
                    sheet.Used = 0;
                }
            }
        }

        // Gives the sheets' textures back (the player closes, or another video).
        public void Release()
        {
            End();
            foreach (Sheet sheet in sheets)
            {
                sheet.Index = -1;
                sheet.Ready = false;
                sheet.Failed = false;
                sheet.Used = 0;
                sheet.View.Opacity = 0f;
                sheet.View.ResourceUrl = "";
            }
        }

        private void Present()
        {
            if (board == null || wanted < 0)
            {
                return;
            }
            int perSheet = board.Cols * board.Rows;
            int index = wanted / perSheet;
            Sheet sheet = Array.Find(sheets, s => s.Index == index);
            if (sheet == null)
            {
                Load(index);
                return;
            }
            sheet.Used = ++uses;
            if (sheet.Failed)
            {
                Opacity = 0f;   // rather than a frame of another part of the video
                return;
            }
            if (!sheet.Ready)
            {
                return;   // shown by OnReady
            }
            // The frame's cell, half a pixel in: drawn twice its size, it would otherwise pick up its neighbours' edges.
            Grid(index, out int cols, out int rows);
            int at = wanted % perSheet;
            float w = cols * board.Width, h = rows * board.Height;
            cell.X = (at % board.Cols * board.Width + 0.5f) / w;
            cell.Y = (at / board.Cols * board.Height + 0.5f) / h;
            cell.Z = (board.Width - 1f) / w;
            cell.W = (board.Height - 1f) / h;
            sheet.View.PixelArea = cell;
            if (shown != sheet)
            {
                if (shown != null)
                {
                    shown.View.Opacity = 0f;
                }
                sheet.View.Opacity = 1f;
                shown = sheet;
            }
            Opacity = 1f;
        }

        // Asks for a sheet in place of the one least recently used, at most one every LoadGapMs: a held key that only
        // passes through sheets does not fetch them all.
        private void Load(int index)
        {
            int since = unchecked(Environment.TickCount - lastLoad);
            if (since >= 0 && since < LoadGapMs)
            {
                if (loadTimer == null)
                {
                    loadTimer = new Timer((uint)(LoadGapMs - since) + 1);
                    loadTimer.Tick += (s, e) => UiGuard.Tick("SeekPreview.load", () =>
                    {
                        loadTimer = null;
                        Present();   // the sheet wanted by then
                        return false;   // one-shot
                    });
                    loadTimer.Start();
                }
                return;
            }
            lastLoad = Environment.TickCount;
            Sheet sheet = null;
            foreach (Sheet s in sheets)
            {
                if (s != shown && (sheet == null || s.Used < sheet.Used))
                {
                    sheet = s;
                }
            }
            sheet.Index = index;
            sheet.Ready = false;
            sheet.Failed = false;
            sheet.Used = ++uses;
            sheet.View.Opacity = 0f;
            // At its real size (as CardPreviews' sheets), or PixelArea would not fall on the frames.
            Grid(index, out int cols, out int rows);
            var map = new PropertyMap();
            map.Add((int)Visual.Property.Type, new PropertyValue((int)Visual.Type.Image));
            map.Add((int)ImageVisualProperty.URL, new PropertyValue(board.Url.Replace("$M", index.ToString(CultureInfo.InvariantCulture))));
            map.Add((int)ImageVisualProperty.DesiredWidth, new PropertyValue(cols * board.Width));
            map.Add((int)ImageVisualProperty.DesiredHeight, new PropertyValue(rows * board.Height));
            sheet.View.Image = map;
        }

        private void OnReady(Sheet sheet)
        {
            if (sheet.Index < 0)
            {
                return;   // let go meanwhile
            }
            if (sheet.View.LoadingStatus == ImageView.LoadingStatusType.Failed)
            {
                sheet.Failed = true;
            }
            else
            {
                sheet.Ready = true;
            }
            Present();   // on screen if it holds the wanted frame
        }

        // Frames across and down in a sheet: full ones are Cols x Rows, the last one is cut to the frames it holds.
        private void Grid(int index, out int cols, out int rows)
        {
            int frames = Math.Min(board.Cols * board.Rows, board.Count - index * board.Cols * board.Rows);
            cols = Math.Min(board.Cols, frames);
            rows = (frames + board.Cols - 1) / board.Cols;
        }
    }
}
