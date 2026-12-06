using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Speech.Synthesis;
using System.Threading;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Security;
using System.Reflection;

[assembly: AssemblyTitle("桌面搭子")]
[assembly: AssemblyDescription("Animated desktop icon companions with expressive Chinese speech")]
[assembly: AssemblyVersion("0.2.0.0")]
[assembly: AssemblyFileVersion("0.2.0.0")]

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

    internal enum Mood { Joy, Cry, Mischief, Drama, Sleepy }
    internal enum MotionStyle { Hop, Wiggle, Orbit, Spin, Sway }

    internal sealed class Persona
    {
        public string Tag;
        public string Line;
        public Color Body;
        public Color Edge;
        public int Shape;
        public int Rate;
        public string Glyph;
        public Mood Mood;
        public MotionStyle Motion;
    }

    internal sealed class BuddyOverlay : Form
    {
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();
        private readonly NotifyIcon _tray = new NotifyIcon();
        private SpeechSynthesizer _voice;
        private List<DesktopIcon> _icons = new List<DesktopIcon>();
        private readonly Dictionary<string, DateTime> _lastSpoken = new Dictionary<string, DateTime>();
        private readonly Dictionary<string, int> _visits = new Dictionary<string, int>();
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
            menu.Items.Add("试听：大笑", null, delegate { Speak(new Persona { Line = "今天的班味，先交给我处理！", Mood = Mood.Joy, Rate = 1 }); });
            menu.Items.Add("试听：委屈", null, delegate { Speak(new Persona { Line = "又来新需求啦，我先抱着文件哭两秒。", Mood = Mood.Cry, Rate = -1 }); });
            menu.Items.Add("试听：吐槽", null, delegate { Speak(new Persona { Line = "这会开得挺好，下次别开了。", Mood = Mood.Mischief, Rate = 1 }); });
            menu.Items.Add("刷新图标位置", null, delegate { RefreshIcons(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出桌面搭子", null, delegate { Close(); });
            _tray.Icon = SystemIcons.Information;
            _tray.Text = "桌面搭子 · 悬停原桌面图标会变身和说话";
            _tray.ContextMenuStrip = menu;
            _tray.Visible = true;
            _tray.DoubleClick += delegate { _tray.ShowBalloonTip(3000, "桌面搭子正在运行", "把鼠标移到桌面原图标上试试。右键托盘可以静音或退出。", ToolTipIcon.Info); };

            RefreshIcons();
            _timer.Interval = 33;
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

            if ((next == null) != (_active == null) ||
                (next != null && (next.Name != _active.Name || next.Bounds != _active.Bounds)))
            {
                DesktopIcon previous = _active;
                _active = next;
                if (next == null) _activePersona = null;
                else
                {
                    int visits;
                    _visits.TryGetValue(next.Name, out visits);
                    _activePersona = PersonaFor(next.Name, visits);
                    _visits[next.Name] = visits + 1;
                }
                _hoverStart = DateTime.UtcNow;
                _spokeThisHover = false;
                if (previous != null) InvalidateEffect(previous);
                if (next != null) InvalidateEffect(next);
            }

            if (_active != null) InvalidateEffect(_active);

            if (_active != null && !_spokeThisHover && (DateTime.UtcNow - _hoverStart).TotalMilliseconds > 330)
            {
                _spokeThisHover = true;
                DateTime previous;
                if (!_lastSpoken.TryGetValue(_active.Name, out previous) || (DateTime.UtcNow - previous).TotalSeconds > 5)
                {
                    _lastSpoken[_active.Name] = DateTime.UtcNow;
                    Speak(_activePersona);
                }
            }
        }

        private void InvalidateEffect(DesktopIcon icon)
        {
            Rectangle rect = icon.IconBounds;
            int left = Math.Max(Bounds.Left, rect.Left - 310);
            int top = Math.Max(Bounds.Top, rect.Top - 115);
            int right = Math.Min(Bounds.Right, rect.Right + 300);
            int bottom = Math.Min(Bounds.Bottom, rect.Bottom + 145);
            Invalidate(new Rectangle(left - Bounds.Left, top - Bounds.Top, right - left, bottom - top));
        }

        private void Speak(Persona persona)
        {
            if (_muted || _voice == null) return;
            try
            {
                _voice.SpeakAsyncCancelAll();
                _voice.Rate = persona.Rate;
                _voice.SpeakSsmlAsync(BuildSsml(persona));
            }
            catch (Exception) { /* The overlay stays usable if audio output is unavailable. */ }
        }

        private static string BuildSsml(Persona persona)
        {
            string preface, prefaceRate, prefacePitch, lineRate, linePitch;
            switch (persona.Mood)
            {
                case Mood.Joy:
                    preface = "哈哈哈哈！"; prefaceRate = "fast"; prefacePitch = "+22%"; lineRate = "+12%"; linePitch = "+10%"; break;
                case Mood.Cry:
                    preface = "呜呜……"; prefaceRate = "slow"; prefacePitch = "+8%"; lineRate = "-13%"; linePitch = "-6%"; break;
                case Mood.Mischief:
                    preface = "嘿嘿，"; prefaceRate = "fast"; prefacePitch = "+12%"; lineRate = "+8%"; linePitch = "+3%"; break;
                case Mood.Drama:
                    preface = "哎哟喂！"; prefaceRate = "fast"; prefacePitch = "+18%"; lineRate = "+5%"; linePitch = "+8%"; break;
                default:
                    preface = "唉……"; prefaceRate = "slow"; prefacePitch = "-10%"; lineRate = "-10%"; linePitch = "-5%"; break;
            }
            string line = SecurityElement.Escape(persona.Line).Replace("，", "，<break time=\"120ms\"/>").Replace("。", "。<break time=\"170ms\"/>");
            return "<speak version=\"1.0\" xmlns=\"http://www.w3.org/2001/10/synthesis\" xml:lang=\"zh-CN\">"
                + "<prosody rate=\"" + prefaceRate + "\" pitch=\"" + prefacePitch + "\">" + preface + "</prosody>"
                + "<break time=\"180ms\"/>"
                + "<prosody rate=\"" + lineRate + "\" pitch=\"" + linePitch + "\">" + line + "</prosody></speak>";
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_active == null || _activePersona == null) return;

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            double seconds = (DateTime.UtcNow - _hoverStart).TotalSeconds;
            Rectangle icon = _active.IconBounds;
            icon.Offset(-Bounds.X, -Bounds.Y);
            Rectangle mascot = new Rectangle(icon.X + (icon.Width - 104) / 2, icon.Y + (icon.Height - 104) / 2, 104, 104);
            AnimationPose pose = PoseAt(_activePersona, seconds);
            DrawParticles(g, mascot, _activePersona, seconds, pose);
            DrawMascot(g, mascot, _activePersona, seconds, pose);

            const int bubbleWidth = 278;
            const int bubbleHeight = 116;
            int bubbleX = icon.Right + 17;
            if (bubbleX + bubbleWidth > ClientSize.Width - 8) bubbleX = icon.Left - bubbleWidth - 17;
            bubbleX = Math.Max(8, bubbleX);
            int bubbleY = Math.Max(8, Math.Min(icon.Top - 9 + (int)(Math.Sin(seconds * 3.2) * 6), ClientSize.Height - bubbleHeight - 8));
            var bubble = new Rectangle(bubbleX, bubbleY, bubbleWidth, bubbleHeight);
            using (var path = RoundedRect(bubble, 15))
            using (var background = new SolidBrush(Color.FromArgb(24, 37, 61)))
            using (var border = new Pen(_activePersona.Body, 2f))
            {
                g.FillPath(background, path);
                g.DrawPath(border, path);
            }
            using (var tagFont = new Font("Microsoft YaHei UI", 9, FontStyle.Bold))
            using (var lineFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular))
            using (var tagBrush = new SolidBrush(_activePersona.Body))
            using (var lineBrush = new SolidBrush(Color.White))
            {
                string mood = _activePersona.Mood == Mood.Joy ? "哈哈！" : _activePersona.Mood == Mood.Cry ? "呜呜…" : _activePersona.Mood == Mood.Mischief ? "嘿嘿～" : _activePersona.Mood == Mood.Drama ? "哎哟！" : "唉～";
                g.DrawString(_active.Name + " · " + _activePersona.Tag + "  " + mood, tagFont, tagBrush, bubbleX + 15, bubbleY + 10);
                g.DrawString(_activePersona.Line, lineFont, lineBrush, new RectangleF(bubbleX + 15, bubbleY + 39, bubbleWidth - 30, bubbleHeight - 47));
            }
        }

        private struct AnimationPose
        {
            public float X, Y, Angle, ScaleX, ScaleY;
        }

        private static AnimationPose PoseAt(Persona persona, double time)
        {
            double phase = Math.Max(0, time - 0.3);
            double scale = 0.62 + 0.38 * (1 - Math.Exp(-10 * time)) + 0.38 * Math.Exp(-5 * time) * Math.Sin(21 * time);
            var pose = new AnimationPose { ScaleX = (float)scale, ScaleY = (float)scale };
            switch (persona.Motion)
            {
                case MotionStyle.Hop:
                    pose.X = (float)(32 * Math.Sin(phase * 5.5));
                    pose.Y = (float)(-43 * Math.Abs(Math.Sin(phase * 4.5)));
                    pose.Angle = (float)(19 * Math.Sin(phase * 5.5));
                    pose.ScaleX *= (float)(1 + 0.22 * Math.Cos(phase * 9));
                    pose.ScaleY *= (float)(1 - 0.17 * Math.Cos(phase * 9));
                    break;
                case MotionStyle.Wiggle:
                    pose.X = (float)(42 * Math.Sin(phase * 6.3));
                    pose.Y = (float)(16 * Math.Sin(phase * 11));
                    pose.Angle = (float)(28 * Math.Sin(phase * 8));
                    pose.ScaleX *= (float)(1 + 0.16 * Math.Sin(phase * 10));
                    break;
                case MotionStyle.Orbit:
                    pose.X = (float)(41 * Math.Cos(phase * 3.8));
                    pose.Y = (float)(29 * Math.Sin(phase * 3.8));
                    pose.Angle = (float)(25 * Math.Sin(phase * 3.8));
                    break;
                case MotionStyle.Spin:
                    pose.X = (float)(25 * Math.Sin(phase * 5));
                    pose.Y = (float)(-26 * Math.Abs(Math.Sin(phase * 5)));
                    pose.Angle = (float)((phase * 170) % 360);
                    pose.ScaleX *= (float)(1 + 0.12 * Math.Sin(phase * 8));
                    break;
                default:
                    pose.X = (float)(42 * Math.Sin(phase * 3.2));
                    pose.Y = (float)(21 * Math.Sin(phase * 6.4));
                    pose.Angle = (float)(31 * Math.Sin(phase * 3.2));
                    break;
            }
            return pose;
        }

        private static void DrawParticles(Graphics g, Rectangle rect, Persona persona, double time, AnimationPose pose)
        {
            float centerX = rect.X + rect.Width / 2f + pose.X;
            float centerY = rect.Y + rect.Height / 2f + pose.Y;
            using (var sparkle = new SolidBrush(persona.Body))
            using (var outline = new Pen(persona.Body, 2f))
            {
                for (int i = 0; i < 8; i++)
                {
                    double angle = time * (i % 2 == 0 ? 2.6 : -2.2) + i * Math.PI / 4;
                    float radius = 66 + (float)(12 * Math.Sin(time * 4 + i));
                    float x = centerX + (float)Math.Cos(angle) * radius;
                    float y = centerY + (float)Math.Sin(angle) * radius * 0.67f;
                    float size = 3 + (float)(2 * (1 + Math.Sin(time * 8 + i)));
                    if (i % 3 == 0)
                    {
                        g.DrawLine(outline, x - size, y, x + size, y);
                        g.DrawLine(outline, x, y - size, x, y + size);
                    }
                    else g.FillEllipse(sparkle, x - size / 2, y - size / 2, size, size);
                }
            }
        }

        private static void DrawMascot(Graphics g, Rectangle rect, Persona persona, double time, AnimationPose pose)
        {
            GraphicsState state = g.Save();
            float centerX = rect.X + rect.Width / 2f;
            float centerY = rect.Y + rect.Height / 2f;
            g.TranslateTransform(-centerX, -centerY, MatrixOrder.Append);
            g.ScaleTransform(pose.ScaleX, pose.ScaleY, MatrixOrder.Append);
            g.RotateTransform(pose.Angle, MatrixOrder.Append);
            g.TranslateTransform(centerX + pose.X, centerY + pose.Y, MatrixOrder.Append);

            int x = rect.X, y = rect.Y;
            using (var edge = new Pen(persona.Edge, 3.5f))
            using (var body = new SolidBrush(persona.Body))
            using (var dark = new SolidBrush(Color.FromArgb(30, 42, 58)))
            using (var cheek = new SolidBrush(Color.FromArgb(240, 123, 142)))
            {
                edge.StartCap = LineCap.Round;
                edge.EndCap = LineCap.Round;
                using (var limb = new Pen(persona.Edge, 7f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    float arm = (float)Math.Sin(time * 10) * 21;
                    g.DrawLine(limb, x + 22, y + 60, x - 11, y + 47 + arm);
                    g.DrawLine(limb, x + 82, y + 60, x + 115, y + 47 - arm);
                    g.DrawLine(limb, x + 38, y + 89, x + 29, y + 112 + arm * 0.35f);
                    g.DrawLine(limb, x + 66, y + 89, x + 76, y + 112 - arm * 0.35f);
                }
                var leftEar = new[] { new Point(x + 18, y + 30), new Point(x + 11, y + 2), new Point(x + 42, y + 19) };
                var rightEar = new[] { new Point(x + 86, y + 30), new Point(x + 93, y + 2), new Point(x + 62, y + 19) };
                g.FillPolygon(body, leftEar);
                g.FillPolygon(body, rightEar);
                g.DrawPolygon(edge, leftEar);
                g.DrawPolygon(edge, rightEar);
                if (persona.Shape == 0)
                {
                    using (var path = RoundedRect(new Rectangle(x + 7, y + 15, 90, 84), 26)) { g.FillPath(body, path); g.DrawPath(edge, path); }
                }
                else if (persona.Shape == 1)
                {
                    g.FillEllipse(body, x + 7, y + 15, 90, 84);
                    g.DrawEllipse(edge, x + 7, y + 15, 90, 84);
                }
                else
                {
                    var points = new[] { new Point(x + 14, y + 15), new Point(x + 90, y + 15), new Point(x + 98, y + 59), new Point(x + 52, y + 101), new Point(x + 6, y + 59) };
                    g.FillPolygon(body, points);
                    g.DrawPolygon(edge, points);
                }
                using (var face = new Pen(Color.FromArgb(30, 42, 58), 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    if (persona.Mood == Mood.Joy)
                    {
                        g.DrawArc(face, x + 29, y + 47, 15, 10, 190, 150);
                        g.DrawArc(face, x + 60, y + 47, 15, 10, 190, 150);
                        g.FillEllipse(dark, x + 43, y + 66, 19, 17);
                    }
                    else if (persona.Mood == Mood.Cry)
                    {
                        g.FillEllipse(dark, x + 34, y + 52, 6, 7);
                        g.FillEllipse(dark, x + 65, y + 52, 6, 7);
                        g.DrawArc(face, x + 43, y + 69, 19, 10, 185, 165);
                        using (var tear = new SolidBrush(Color.FromArgb(78, 171, 236)))
                        {
                            int fall = (int)((time * 23) % 24);
                            g.FillEllipse(tear, x + 31, y + 61 + fall, 8, 14);
                            g.FillEllipse(tear, x + 69, y + 66 + (fall + 10) % 24, 7, 12);
                        }
                    }
                    else if (persona.Mood == Mood.Mischief)
                    {
                        g.DrawLine(face, x + 30, y + 54, x + 43, y + 52);
                        g.FillEllipse(dark, x + 65, y + 50, 7, 7);
                        g.DrawArc(face, x + 42, y + 63, 25, 16, 12, 155);
                    }
                    else if (persona.Mood == Mood.Drama)
                    {
                        g.FillEllipse(dark, x + 31, y + 48, 11, 13);
                        g.FillEllipse(dark, x + 63, y + 48, 11, 13);
                        g.FillEllipse(dark, x + 45, y + 67, 15, 16);
                    }
                    else
                    {
                        g.DrawLine(face, x + 30, y + 54, x + 43, y + 56);
                        g.DrawLine(face, x + 62, y + 56, x + 75, y + 54);
                        g.DrawArc(face, x + 47, y + 68, 12, 9, 20, 140);
                    }
                }
                g.FillEllipse(cheek, x + 23, y + 65, 11, 5);
                g.FillEllipse(cheek, x + 71, y + 65, 11, 5);
                using (var glyphFont = new Font("Microsoft YaHei UI", 12, FontStyle.Bold))
                using (var glyphBrush = new SolidBrush(persona.Edge))
                using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    var layout = new RectangleF(x + 32, y + 22, 40, 22);
                    g.DrawString(persona.Glyph, glyphFont, glyphBrush, layout, format);
                }
            }
            g.Restore(state);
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

        private static Persona PersonaFor(string name, int visit)
        {
            int hash = StableHash(name);
            string tag = "摸鱼搭子";
            string line;
            string glyph = "✦";
            Mood mood = (Mood)(hash % 5);
            MotionStyle motion = (MotionStyle)((hash / 7) % 5);
            if (Has(name, "微信", "WeChat")) { tag = "东北话"; line = Pick(visit, "哎呀妈呀，消息先晾一会儿，咱先喝口水。", "大兄弟，未读消息不长腿，它跑不了。", "这群聊可真热闹，我先假装信号不好。 "); glyph = "聊"; mood = Mood.Joy; motion = MotionStyle.Hop; }
            else if (Has(name, "钉钉", "DingTalk")) { tag = "打工人"; line = Pick(visit, "叮！你的认真已送达，老板暂时没看见。", "呜呜，打卡成功，灵魂还在地铁上。", "又有新消息？我这颗小心脏先请个假。 "); glyph = "叮"; mood = Mood.Cry; motion = MotionStyle.Wiggle; }
            else if (Has(name, "飞书", "Feishu")) { tag = "四川话"; line = Pick(visit, "莫慌嘛，文档它自己会长出来的。", "会议再开一哈，脑壳都要转成风扇咯。", "老板说马上结束，我差点就信咯。 "); glyph = "飞"; mood = Mood.Drama; motion = MotionStyle.Spin; }
            else if (Has(name, "豆包", "千问")) { tag = "AI 搭子"; line = Has(name, "豆包") ? Pick(visit, "让我猜猜，你又要我帮你把周报写得像没摸鱼。", "我能写方案，但我也想申请双休呀。", "哈哈，人类的周一，我替你抱怨两句。") : Pick(visit, "这个问题我会，怎么早点下班我还在学。", "答案有很多，早点下班的办法只有一个：快写完。", "哎哟，知识我都有，假期我没有。 "); glyph = "问"; mood = Mood.Mischief; motion = MotionStyle.Orbit; }
            else if (Has(name, "剪映", "剪辑")) { tag = "创作人"; line = Pick(visit, "这个镜头再剪三秒，烦恼就只剩两秒。", "转场一加，今天的疲惫咔嚓一下没啦。", "客户说改最后一版，我的笑容也剪没了。 "); glyph = "剪"; mood = Mood.Drama; motion = MotionStyle.Spin; }
            else if (Has(name, "AdsPower")) { tag = "多开选手"; line = Pick(visit, "窗口可以开很多个，快乐先留一个给自己。", "我能同时开好多窗口，你可别同时开好多会。", "嘿嘿，分身有术，摸鱼也有数。 "); glyph = "多"; mood = Mood.Mischief; motion = MotionStyle.Orbit; }
            else if (Has(name, "浏览器", "Chrome", "Edge", "Firefox")) { tag = "搜索派"; line = Pick(visit, "我只是打开了一个标签页，真的就一个。", "二十个标签页里，总有一个是正经工作。", "搜索：如何在不请假的情况下原地放假。 "); glyph = "搜"; mood = Mood.Mischief; motion = MotionStyle.Sway; }
            else if (Has(name, "回收站")) { tag = "佛系"; line = Pick(visit, "删都删了，别回头，往前看。", "旧文件放我这儿，旧烦恼也顺手扔进来吧。", "哈哈哈，你的周报我就先替你保管啦。 "); glyph = "空"; mood = Mood.Joy; motion = MotionStyle.Spin; }
            else if (Has(name, "音乐", "Music", "Spotify")) { tag = "耳朵放假"; line = Pick(visit, "戴上耳机，假装正在参加一个很重要的会。", "下一首播放：今天一定准点下班。", "节奏来了，班味跟着一起抖掉。 "); glyph = "乐"; mood = Mood.Joy; motion = MotionStyle.Hop; }
            else if (Has(name, "Recordly")) { tag = "录屏导演"; line = Pick(visit, "这一段先录下来，明天的我再来接班。", "开拍！今天的主角是努力装镇定的你。", "再录一遍？我连眼泪都准备好重拍了。 "); glyph = "录"; mood = Mood.Drama; motion = MotionStyle.Sway; }
            else if (Has(name, "OBS", "录屏")) { tag = "主播"; line = Pick(visit, "各位观众朋友，今天这份工作先播到这里。", "直播间的朋友们，给打工人点个暂停键。", "哈哈，今天的加班节目到此结束。 "); glyph = "播"; mood = Mood.Joy; motion = MotionStyle.Hop; }
            else if (Has(name, "ToDesk")) { tag = "远程打工"; line = Pick(visit, "远程连接成功，灵魂仍在通勤。", "屏幕都连上了，快乐什么时候能连上？", "呜呜，隔着千里也逃不过这个会议。 "); glyph = "远"; mood = Mood.Cry; motion = MotionStyle.Orbit; }
            else if (Has(name, "远程", "FinalShell")) { tag = "远程打工"; line = Pick(visit, "人可以远程，疲惫怎么还要到场。", "连接稳定，心态也请保持稳定。", "这台服务器比我先下班，合理吗？ "); glyph = "连"; mood = Mood.Sleepy; motion = MotionStyle.Sway; }
            else if (Has(name, "夸克")) { tag = "云端"; line = Pick(visit, "云盘装得下文件，装不下今天的委屈。", "呜呜，这份需求能不能上传后自动消失？", "我的云空间很大，耐心只剩一点点。 "); glyph = "盘"; mood = Mood.Cry; motion = MotionStyle.Wiggle; }
            else if (Has(name, "OneDrive", "网盘")) { tag = "云端"; line = Pick(visit, "文件上云了，烦恼能不能也传上去。", "同步成功，今天的好心情也同步一下。", "哈哈，云端有备份，快乐也有存档。 "); glyph = "云"; mood = Mood.Joy; motion = MotionStyle.Orbit; }
            else if (Has(name, "迅雷")) { tag = "冲浪"; line = Pick(visit, "下载速度挺快，下班怎么还要等。", "我跑得飞快，工位却像粘住了你。", "冲冲冲，先把烦恼下载成零字节。 "); glyph = "快"; mood = Mood.Drama; motion = MotionStyle.Spin; }
            else if (Has(name, "元气桌面")) { tag = "桌面居民"; line = Pick(visit, "今天的桌面很可爱，你也是。", "哈哈，看见你来，我的元气直接蹦出来。", "别板着脸啦，我先跳一段给你看。 "); glyph = "萌"; mood = Mood.Joy; motion = MotionStyle.Hop; }
            else if (Has(name, "桌面搭子")) { tag = "自我介绍"; line = Pick(visit, "我就在这儿，陪你把班上得轻松一点。", "看我翻个跟头，今天也要笑一笑。", "嘿嘿，压力交给我，快乐还给你。 "); glyph = "搭"; mood = Mood.Mischief; motion = MotionStyle.Wiggle; }
            else if (Has(name, "此电脑")) { tag = "系统老友"; line = Pick(visit, "稳住，电脑能重启，心情也能。", "缓存可以清，疲惫也要清一清。", "小问题先重启，大问题先喝水。 "); glyph = "稳"; mood = Mood.Sleepy; motion = MotionStyle.Sway; }
            else if (Has(name, "控制面板")) { tag = "设置专家"; line = Pick(visit, "设置能调，周一的心情怎么调？", "音量开大一点，烦恼请调到静音。", "别点那么快，给我一点点心理准备呀。 "); glyph = "调"; mood = Mood.Drama; motion = MotionStyle.Wiggle; }
            else if (Has(name, "Code", "Studio", "终端")) { tag = "程序员"; line = Pick(visit, "这不是 bug，是一个需要被理解的特性。", "代码跑起来啦，头发先原地休息。", "呜呜，最后一个报错又长出两个朋友。 "); glyph = "码"; mood = Mood.Cry; motion = MotionStyle.Wiggle; }
            else
            {
                string[] lines = {
                    "别急，云都飘得比你慢，照样到目的地。",
                    "工作先放半拍，肩膀也该歇一下。",
                    "今天辛苦啦，允许自己偷偷开心一分钟。",
                    "这个图标看着很忙，其实也想早点下班。",
                    "来，深呼吸，班味淡一点了没有？"
                };
                line = Pick(visit, name + "说：" + lines[hash % lines.Length], "我叫" + name + "，今天负责替你缓一口气。", "嘿，" + name + "悄悄说：你已经做得很好啦。 ");
                glyph = name.Length > 0 && char.IsLetterOrDigit(name[0]) ? name.Substring(0, 1) : "✦";
            }
            return new Persona {
                Tag = tag,
                Line = line,
                Body = Colors[hash % Colors.Length],
                Edge = Color.FromArgb(45 + hash % 45, 63 + hash % 55, 82 + hash % 55),
                Shape = hash % 3,
                Rate = (hash % 3) - 1,
                Glyph = glyph,
                Mood = mood,
                Motion = motion
            };
        }

        private static string Pick(int visit, params string[] lines)
        {
            return lines[visit % lines.Length].Trim();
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
