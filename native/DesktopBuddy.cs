using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Speech.Synthesis;
using System.Threading;
using System.Windows.Forms;
using System.Runtime.InteropServices;

namespace DesktopBuddy
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main()
        {
            SetProcessDPIAware();
            bool firstInstance;
            using (var mutex = new Mutex(true, "Local\\DesktopBuddyNative", out firstInstance))
            {
                if (!firstInstance)
                {
                    MessageBox.Show("桌面搭子已经在运行。请把鼠标移到原来的桌面图标上；右下角托盘可以静音或退出。", "桌面搭子", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var overlay = new BuddyOverlay()) Application.Run(overlay);
            }
        }
    }

    internal sealed class Persona
    {
        public string Tag;
        public string Line;
        public Color Body;
        public Color Edge;
        public int Shape;
        public int Rate;
        public string Glyph;
    }

    internal sealed class BuddyOverlay : Form
    {
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();
        private readonly NotifyIcon _tray = new NotifyIcon();
        private SpeechSynthesizer _voice;
        private List<DesktopIcon> _icons = new List<DesktopIcon>();
        private readonly Dictionary<string, DateTime> _lastSpoken = new Dictionary<string, DateTime>();
        private DesktopIcon _active;
        private Persona _activePersona;
        private DateTime _hoverStart;
        private DateTime _lastRefresh = DateTime.MinValue;
        private bool _muted;
        private bool _spokeThisHover;

        private static readonly Color[] Colors = {
            Color.FromArgb(142, 228, 196), Color.FromArgb(255, 180, 156),
            Color.FromArgb(200, 182, 255), Color.FromArgb(255, 220, 131),
            Color.FromArgb(157, 216, 255), Color.FromArgb(243, 168, 202),
            Color.FromArgb(198, 230, 143), Color.FromArgb(168, 184, 247)
        };

        public BuddyOverlay()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Bounds = SystemInformation.VirtualScreen;
            BackColor = Color.Magenta;
            TransparencyKey = Color.Magenta;
            TopMost = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);

            try
            {
                _voice = new SpeechSynthesizer();
                _voice.SetOutputToDefaultAudioDevice();
                foreach (InstalledVoice voice in _voice.GetInstalledVoices())
                {
                    if (voice.VoiceInfo.Culture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
                    {
                        _voice.SelectVoice(voice.VoiceInfo.Name);
                        break;
                    }
                }
                _voice.Volume = 100;
            }
            catch (Exception) { _voice = null; }

            var menu = new ContextMenuStrip();
            menu.Items.Add("桌面搭子 · 正在陪你上班").Enabled = false;
            var muteItem = new ToolStripMenuItem("静音") { CheckOnClick = true };
            muteItem.CheckedChanged += delegate { _muted = muteItem.Checked; if (_muted && _voice != null) _voice.SpeakAsyncCancelAll(); };
            menu.Items.Add(muteItem);
            menu.Items.Add("测试声音", null, delegate { Speak("桌面搭子来了。今天辛苦啦，先喝口水。", 0); });
            menu.Items.Add("刷新图标位置", null, delegate { RefreshIcons(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出桌面搭子", null, delegate { Close(); });
            _tray.Icon = SystemIcons.Information;
            _tray.Text = "桌面搭子 · 悬停原桌面图标会变身和说话";
            _tray.ContextMenuStrip = menu;
            _tray.Visible = true;
            _tray.DoubleClick += delegate { _tray.ShowBalloonTip(3000, "桌面搭子正在运行", "把鼠标移到桌面原图标上试试。右键托盘可以静音或退出。", ToolTipIcon.Info); };

            RefreshIcons();
            _timer.Interval = 90;
            _timer.Tick += delegate { Tick(); };
            _timer.Start();
            Shown += delegate {
                _tray.ShowBalloonTip(4000, "桌面搭子已启动", "移到原来的桌面图标上，角色会变身并开口说话。", ToolTipIcon.Info);
            };
            FormClosed += delegate {
                _timer.Stop();
                _timer.Dispose();
                _tray.Visible = false;
                _tray.Dispose();
                if (_voice != null) { _voice.SpeakAsyncCancelAll(); _voice.Dispose(); }
            };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.ExStyle |= 0x20 | 0x80 | 0x08000000;
                return parameters;
            }
        }

        private void RefreshIcons()
        {
            _icons = DesktopIcons.Read();
            _lastRefresh = DateTime.UtcNow;
        }

        private void Tick()
        {
            if ((DateTime.UtcNow - _lastRefresh).TotalSeconds > 3) RefreshIcons();
            Rectangle virtualScreen = SystemInformation.VirtualScreen;
            if (Bounds != virtualScreen) Bounds = virtualScreen;

            Point cursor = DesktopIcons.CursorPosition();
            DesktopIcon next = null;
            if (DesktopIcons.IsDesktopAtCursor(cursor))
            {
                foreach (DesktopIcon icon in _icons)
                {
                    if (icon.Bounds.Contains(cursor)) { next = icon; break; }
                }
            }

            if (next == null || _active == null || next.Name != _active.Name || next.Bounds != _active.Bounds)
            {
                _active = next;
                _activePersona = next == null ? null : PersonaFor(next.Name);
                _hoverStart = DateTime.UtcNow;
                _spokeThisHover = false;
                Invalidate();
            }

            if (_active != null && !_spokeThisHover && (DateTime.UtcNow - _hoverStart).TotalMilliseconds > 330)
            {
                _spokeThisHover = true;
                DateTime previous;
                if (!_lastSpoken.TryGetValue(_active.Name, out previous) || (DateTime.UtcNow - previous).TotalSeconds > 5)
                {
                    _lastSpoken[_active.Name] = DateTime.UtcNow;
                    Speak(_activePersona.Line, _activePersona.Rate);
                }
            }
        }

        private void Speak(string text, int rate)
        {
            if (_muted || _voice == null) return;
            try
            {
                _voice.SpeakAsyncCancelAll();
                _voice.Rate = rate;
                _voice.SpeakAsync(text);
            }
            catch (Exception) { /* The overlay stays usable if audio output is unavailable. */ }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_active == null || _activePersona == null) return;

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.TranslateTransform(-Bounds.X, -Bounds.Y);

            Rectangle icon = _active.IconBounds;
            Rectangle mascot = new Rectangle(icon.X + (icon.Width - 66) / 2, icon.Y + (icon.Height - 66) / 2, 66, 66);
            DrawMascot(g, mascot, _activePersona);

            const int bubbleWidth = 242;
            const int bubbleHeight = 102;
            int bubbleX = icon.Right + 12;
            if (bubbleX + bubbleWidth > Bounds.Right - 8) bubbleX = icon.Left - bubbleWidth - 12;
            bubbleX = Math.Max(Bounds.Left + 8, bubbleX);
            int bubbleY = Math.Max(Bounds.Top + 8, Math.Min(icon.Top - 4, Bounds.Bottom - bubbleHeight - 8));
            var bubble = new Rectangle(bubbleX, bubbleY, bubbleWidth, bubbleHeight);
            using (var path = RoundedRect(bubble, 15))
            using (var background = new SolidBrush(Color.FromArgb(24, 37, 61)))
            using (var border = new Pen(Color.FromArgb(143, 215, 224), 1.4f))
            {
                g.FillPath(background, path);
                g.DrawPath(border, path);
            }
            using (var tagFont = new Font("Microsoft YaHei UI", 8, FontStyle.Bold))
            using (var lineFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular))
            using (var tagBrush = new SolidBrush(Color.FromArgb(143, 231, 203)))
            using (var lineBrush = new SolidBrush(Color.White))
            {
                g.DrawString(_active.Name + " · " + _activePersona.Tag, tagFont, tagBrush, bubbleX + 14, bubbleY + 9);
                g.DrawString(_activePersona.Line, lineFont, lineBrush, new RectangleF(bubbleX + 14, bubbleY + 34, bubbleWidth - 28, bubbleHeight - 40));
            }
        }

        private static void DrawMascot(Graphics g, Rectangle rect, Persona persona)
        {
            using (var edge = new Pen(persona.Edge, 2.5f))
            using (var body = new SolidBrush(persona.Body))
            using (var dark = new SolidBrush(Color.FromArgb(30, 42, 58)))
            using (var cheek = new SolidBrush(Color.FromArgb(240, 123, 142)))
            {
                var leftEar = new[] { new Point(rect.X + 12, rect.Y + 19), new Point(rect.X + 10, rect.Y + 2), new Point(rect.X + 28, rect.Y + 13) };
                var rightEar = new[] { new Point(rect.Right - 12, rect.Y + 19), new Point(rect.Right - 10, rect.Y + 2), new Point(rect.Right - 28, rect.Y + 13) };
                g.FillPolygon(body, leftEar);
                g.FillPolygon(body, rightEar);
                g.DrawPolygon(edge, leftEar);
                g.DrawPolygon(edge, rightEar);
                if (persona.Shape == 0)
                {
                    using (var path = RoundedRect(rect, 20)) { g.FillPath(body, path); g.DrawPath(edge, path); }
                }
                else if (persona.Shape == 1)
                {
                    g.FillEllipse(body, rect);
                    g.DrawEllipse(edge, rect);
                }
                else
                {
                    var points = new[] { new Point(rect.X + 8, rect.Y + 8), new Point(rect.Right - 8, rect.Y + 8), new Point(rect.Right - 3, rect.Y + 37), new Point(rect.X + rect.Width / 2, rect.Bottom - 2), new Point(rect.X + 3, rect.Y + 37) };
                    g.FillPolygon(body, points);
                    g.DrawPolygon(edge, points);
                }
                int eyeY = rect.Y + 31;
                g.FillEllipse(dark, rect.X + 19, eyeY, 5, 5);
                g.FillEllipse(dark, rect.Right - 24, eyeY, 5, 5);
                g.FillEllipse(cheek, rect.X + 13, eyeY + 10, 7, 3);
                g.FillEllipse(cheek, rect.Right - 20, eyeY + 10, 7, 3);
                using (var smile = new Pen(Color.FromArgb(45, 53, 65), 2))
                    g.DrawArc(smile, rect.X + 26, eyeY + 6, 14, 9, 5, 170);
                using (var glyphFont = new Font("Microsoft YaHei UI", 11, FontStyle.Bold))
                using (var glyphBrush = new SolidBrush(persona.Edge))
                using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    var layout = new RectangleF(rect.X + 16, rect.Y + 7, rect.Width - 32, 19);
                    g.DrawString(persona.Glyph, glyphFont, glyphBrush, layout, format);
                }
            }
        }

        private static GraphicsPath RoundedRect(Rectangle rect, int radius)
        {
            var path = new GraphicsPath();
            int d = radius * 2;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static Persona PersonaFor(string name)
        {
            int hash = StableHash(name);
            string tag = "摸鱼搭子";
            string line;
            string glyph = "✦";
            if (Has(name, "微信", "WeChat")) { tag = "东北话"; line = "哎呀妈呀，消息先晾一会儿，咱先喝口水。"; glyph = "聊"; }
            else if (Has(name, "钉钉", "DingTalk")) { tag = "打工人"; line = "叮！你的认真已送达，老板暂时没看见。"; glyph = "叮"; }
            else if (Has(name, "飞书", "Feishu")) { tag = "四川话"; line = "莫慌嘛，文档它自己会长出来的。"; glyph = "飞"; }
            else if (Has(name, "豆包", "千问")) { tag = "AI 搭子"; line = Has(name, "豆包") ? "让我猜猜，你又要我帮你把周报写得像没摸鱼。" : "这个问题我会，怎么早点下班我还在学。"; glyph = "问"; }
            else if (Has(name, "剪映", "剪辑")) { tag = "创作人"; line = "这个镜头再剪三秒，烦恼就只剩两秒。"; glyph = "剪"; }
            else if (Has(name, "AdsPower")) { tag = "多开选手"; line = "窗口可以开很多个，快乐先留一个给自己。"; glyph = "多"; }
            else if (Has(name, "浏览器", "Chrome", "Edge", "Firefox")) { tag = "搜索派"; line = "我只是打开了一个标签页，真的就一个。"; glyph = "搜"; }
            else if (Has(name, "回收站")) { tag = "佛系"; line = "删都删了，别回头，往前看。"; glyph = "空"; }
            else if (Has(name, "音乐", "Music", "Spotify")) { tag = "耳朵放假"; line = "戴上耳机，假装正在参加一个很重要的会。"; glyph = "乐"; }
            else if (Has(name, "Recordly")) { tag = "录屏导演"; line = "这一段先录下来，明天的我再来接班。"; glyph = "录"; }
            else if (Has(name, "OBS", "录屏")) { tag = "主播"; line = "各位观众朋友，今天这份工作先播到这里。"; glyph = "播"; }
            else if (Has(name, "ToDesk")) { tag = "远程打工"; line = "远程连接成功，灵魂仍在通勤。"; glyph = "远"; }
            else if (Has(name, "远程", "FinalShell")) { tag = "远程打工"; line = "人可以远程，疲惫怎么还要到场。"; glyph = "连"; }
            else if (Has(name, "夸克")) { tag = "云端"; line = "云盘装得下文件，装不下今天的委屈。"; glyph = "盘"; }
            else if (Has(name, "OneDrive", "网盘")) { tag = "云端"; line = "文件上云了，烦恼能不能也传上去。"; glyph = "云"; }
            else if (Has(name, "迅雷")) { tag = "冲浪"; line = "下载速度挺快，下班怎么还要等。"; glyph = "快"; }
            else if (Has(name, "元气桌面")) { tag = "桌面居民"; line = "今天的桌面很可爱，你也是。"; glyph = "萌"; }
            else if (Has(name, "桌面搭子")) { tag = "自我介绍"; line = "我就在这儿，陪你把班上得轻松一点。"; glyph = "搭"; }
            else if (Has(name, "此电脑")) { tag = "系统老友"; line = "稳住，电脑能重启，心情也能。"; glyph = "稳"; }
            else if (Has(name, "控制面板")) { tag = "设置专家"; line = "设置能调，周一的心情怎么调？"; glyph = "调"; }
            else if (Has(name, "Code", "Studio", "终端")) { tag = "程序员"; line = "这不是 bug，是一个需要被理解的特性。"; glyph = "码"; }
            else
            {
                string[] lines = {
                    "别急，云都飘得比你慢，照样到目的地。",
                    "工作先放半拍，肩膀也该歇一下。",
                    "今天辛苦啦，允许自己偷偷开心一分钟。",
                    "这个图标看着很忙，其实也想早点下班。",
                    "来，深呼吸，班味淡一点了没有？"
                };
                line = name + "说：" + lines[hash % lines.Length];
                glyph = name.Length > 0 && char.IsLetterOrDigit(name[0]) ? name.Substring(0, 1) : "✦";
            }
            return new Persona {
                Tag = tag,
                Line = line,
                Body = Colors[hash % Colors.Length],
                Edge = Color.FromArgb(45 + hash % 45, 63 + hash % 55, 82 + hash % 55),
                Shape = hash % 3,
                Rate = (hash % 5) - 2,
                Glyph = glyph
            };
        }

        private static bool Has(string value, params string[] needles)
        {
            foreach (string needle in needles)
                if (value.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static int StableHash(string value)
        {
            unchecked
            {
                uint hash = 2166136261;
                foreach (char ch in value) hash = (hash ^ ch) * 16777619;
                return (int)(hash & 0x7fffffff);
            }
        }
    }
}
