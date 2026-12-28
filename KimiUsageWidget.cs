using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace KimiUsageWidget
{
    internal static class UsageData
    {
        public static readonly string[] DayLabels = new string[] { "近 7 天", "近 30 天" };
        public static readonly int[] DayWindows = new int[] { 7, 30 };

        public static string BaseDir()
        {
            string env = Environment.GetEnvironmentVariable("KIMI_CODE_HOME");
            if (!string.IsNullOrEmpty(env)) return env;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".kimi-code");
        }

        public static List<UsageEvent> LoadEvents()
        {
            List<UsageEvent> list = new List<UsageEvent>();
            string sessions = Path.Combine(BaseDir(), "sessions");
            if (!Directory.Exists(sessions)) return list;
            string[] files;
            try { files = Directory.GetFiles(sessions, "wire.jsonl", SearchOption.AllDirectories); }
            catch { return list; }

            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            foreach (string file in files)
            {
                if (file.IndexOf("agents", StringComparison.OrdinalIgnoreCase) < 0) continue;
                try
                {
                    using (StreamReader sr = new StreamReader(file, Encoding.UTF8))
                    {
                        string line;
                        while ((line = sr.ReadLine()) != null)
                        {
                            if (line.IndexOf("usage.record", StringComparison.Ordinal) < 0) continue;
                            try
                            {
                                Dictionary<string, object> d = ser.Deserialize<Dictionary<string, object>>(line);
                                if (d == null) continue;
                                object typeObj;
                                if (!d.TryGetValue("type", out typeObj) || !"usage.record".Equals(typeObj as string)) continue;
                                object timeObj;
                                if (!d.TryGetValue("time", out timeObj) || timeObj == null) continue;
                                object usageObj;
                                if (!d.TryGetValue("usage", out usageObj)) continue;
                                Dictionary<string, object> u = usageObj as Dictionary<string, object>;
                                if (u == null) continue;
                                list.Add(new UsageEvent
                                {
                                    Time = Convert.ToInt64(timeObj, CultureInfo.InvariantCulture),
                                    Other = GetLong(u, "inputOther"),
                                    Cache = GetLong(u, "inputCacheRead"),
                                    Create = GetLong(u, "inputCacheCreation"),
                                    Out = GetLong(u, "output")
                                });
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }
            return list;
        }

        static long GetLong(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return 0;
            try { return Convert.ToInt64(v, CultureInfo.InvariantCulture); }
            catch { return 0; }
        }

        static bool IsPeak(long ms)
        {
            DateTimeOffset dt = DateTimeOffset.FromUnixTimeMilliseconds(ms).ToOffset(TimeSpan.FromHours(8));
            if (dt.DayOfWeek == DayOfWeek.Saturday || dt.DayOfWeek == DayOfWeek.Sunday) return false;
            int mins = dt.Hour * 60 + dt.Minute;
            return (mins >= 9 * 60 && mins < 12 * 60) || (mins >= 14 * 60 && mins < 18 * 60);
        }

        public static Totals Summarize(List<UsageEvent> events, int days)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long cutoff = now - (long)days * 86400000L;
            Totals t = new Totals();
            foreach (UsageEvent ev in events)
            {
                if (ev.Time < cutoff) continue;
                t.Other += ev.Other;
                t.Cache += ev.Cache;
                t.Create += ev.Create;
                t.Output += ev.Out;
                t.Calls++;
                bool peak = IsPeak(ev.Time);
                double miss = peak ? 2.0 : 1.0;
                double cache = peak ? 0.04 : 0.02;
                double output = peak ? 8.0 : 4.0;
                t.Cost += (ev.Other + ev.Create) * miss / 1000000.0
                          + ev.Cache * cache / 1000000.0
                          + ev.Out * output / 1000000.0;
            }
            t.Input = t.Other + t.Cache + t.Create;
            t.Hit = t.Input > 0 ? (double)t.Cache / (double)t.Input * 100.0 : 0.0;
            return t;
        }

        static string HttpGetJson(string url, string key, string workspace)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Accept = "application/json";
            req.UserAgent = "KimiUsageWidget/1.1";
            req.Proxy = null;
            req.Timeout = 12000;
            req.ReadWriteTimeout = 12000;
            req.Headers["Authorization"] = "Bearer " + key;
            if (workspace != null) req.Headers["x-vela-workspace-id"] = workspace;
            using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(res.GetResponseStream(), Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        static string FormatReset(object value)
        {
            string s = value as string;
            if (string.IsNullOrEmpty(s)) return "";
            DateTimeOffset dto;
            if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out dto))
            {
                return dto.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
            }
            return "";
        }

        public static OpenDesignQuota FetchOpenDesignQuota()
        {
            OpenDesignQuota q = new OpenDesignQuota();
            q.Text = "ODG：未登录";
            q.Tooltip = "";
            string key = null;
            string api = "https://amr-api.open-design.ai";
            try
            {
                string configPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".amr", "config.json");
                if (!File.Exists(configPath)) return q;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = int.MaxValue;
                Dictionary<string, object> cfg = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(configPath, Encoding.UTF8));
                Dictionary<string, object> profiles = cfg.ContainsKey("profiles") ? cfg["profiles"] as Dictionary<string, object> : null;
                Dictionary<string, object> prod = profiles != null && profiles.ContainsKey("prod") ? profiles["prod"] as Dictionary<string, object> : null;
                if (prod == null) return q;
                key = prod.ContainsKey("controlKey") ? prod["controlKey"] as string : null;
                string apiUrl = prod.ContainsKey("apiUrl") ? prod["apiUrl"] as string : null;
                if (!string.IsNullOrEmpty(apiUrl)) api = apiUrl.TrimEnd('/');
            }
            catch
            {
                return q;
            }
            if (string.IsNullOrEmpty(key))
            {
                q.Text = "ODG：未授权";
                return q;
            }
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = int.MaxValue;
                Dictionary<string, object> cur = ser.Deserialize<Dictionary<string, object>>(
                    HttpGetJson(api + "/api/v1/workspaces/current", key, null));
                string ws = cur.ContainsKey("workspaceId") ? cur["workspaceId"] as string : null;
                if (string.IsNullOrEmpty(ws))
                {
                    q.Text = "ODG：读取失败";
                    return q;
                }
                Dictionary<string, object> pre = ser.Deserialize<Dictionary<string, object>>(
                    HttpGetJson(api + "/api/v1/workspaces/" + Uri.EscapeDataString(ws) + "/billing/preflight", key, ws));

                double? five = null, week = null, balance = null;
                string fiveReset = "", weekReset = "";
                object balObj;
                if (pre.TryGetValue("balanceUsd", out balObj) && balObj != null)
                {
                    try { balance = Convert.ToDouble(balObj, CultureInfo.InvariantCulture); } catch { }
                }
                Dictionary<string, object> cp = pre.ContainsKey("codingPlan") ? pre["codingPlan"] as Dictionary<string, object> : null;
                bool eligible = false;
                object eligObj;
                if (cp != null && cp.TryGetValue("eligible", out eligObj) && eligObj is bool) eligible = (bool)eligObj;
                object windowsObj;
                if (eligible && cp.TryGetValue("windows", out windowsObj) && windowsObj is System.Collections.IEnumerable)
                {
                    foreach (object item in (System.Collections.IEnumerable)windowsObj)
                    {
                        Dictionary<string, object> w = item as Dictionary<string, object>;
                        if (w == null) continue;
                        int duration = 0;
                        if (w.ContainsKey("durationSeconds")) try { duration = Convert.ToInt32(w["durationSeconds"], CultureInfo.InvariantCulture); } catch { }
                        if (duration != 18000 && duration != 604800) continue;
                        decimal rem = 0, lim = 0;
                        try
                        {
                            rem = w.ContainsKey("remainingCredits") ? Convert.ToDecimal(w["remainingCredits"], CultureInfo.InvariantCulture) : 0;
                            lim = w.ContainsKey("limitCredits") ? Convert.ToDecimal(w["limitCredits"], CultureInfo.InvariantCulture) : 0;
                        }
                        catch { continue; }
                        if (lim <= 0) continue;
                        double pct = (double)(rem / lim * 100m);
                        if (duration == 18000) { five = pct; fiveReset = FormatReset(w.ContainsKey("resetsAt") ? w["resetsAt"] : null); }
                        else { week = pct; weekReset = FormatReset(w.ContainsKey("resetsAt") ? w["resetsAt"] : null); }
                    }
                }
                if (five == null && week == null)
                {
                    q.Text = "ODG：无套餐";
                    q.Tooltip = "";
                    return q;
                }
                List<string> parts = new List<string>();
                parts.Add("ODG");
                if (five.HasValue) parts.Add(string.Format(CultureInfo.InvariantCulture, "5h {0:0.0}%", five.Value));
                if (week.HasValue) parts.Add(string.Format(CultureInfo.InvariantCulture, "7d {0:0.0}%", week.Value));
                q.Text = string.Join(" · ", parts.ToArray()).Replace("ODG · ", "ODG：");
                List<string> tips = new List<string>();
                if (five.HasValue) tips.Add("5h 重置 " + fiveReset);
                if (week.HasValue) tips.Add("7天重置 " + weekReset);
                q.Tooltip = string.Join("\n", tips.ToArray());
            }
            catch
            {
                q.Text = "ODG：读取失败";
            }
            return q;
        }

        public static string Format(long n)
        {
            double d = (double)n;
            if (n >= 1000000) return (d / 1000000.0).ToString("0.00", CultureInfo.InvariantCulture) + "M";
            if (n >= 1000) return (d / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "k";
            return n.ToString(CultureInfo.InvariantCulture);
        }
    }

    internal class UsageEvent
    {
        public long Time, Other, Cache, Create, Out;
    }

    internal class Totals
    {
        public long Input, Other, Cache, Create, Output, Calls;
        public double Hit, Cost;
    }

    internal class OpenDesignQuota
    {
        public string Text;
        public string Tooltip;
    }

    internal class CardPanel : Panel
    {
        public CardPanel()
        {
            BackColor = Color.FromArgb(32, 34, 43);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen pen = new Pen(Color.FromArgb(43, 46, 58)))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            }
        }
    }

    internal class UsageCard : CardPanel
    {
        public Label InputValue, OutputValue, HitValue;
        Label tab7, tab30, sub;
        readonly int cardWidth;
        static readonly Color Muted = Color.FromArgb(163, 168, 188);
        static readonly Color Fore = Color.FromArgb(232, 234, 241);
        static readonly Color Accent = Color.FromArgb(122, 162, 247);
        const string FontName = "Microsoft YaHei UI";

        int P(int v)
        {
            return (int)Math.Round(v * cardWidth / 264.0);
        }

        public UsageCard(int width, int height, Action<int> onTab)
        {
            cardWidth = width;
            Size = new Size(width, height);

            tab7 = MakeTab("近 7 天", P(12), onTab, 0);
            tab30 = MakeTab("近 30 天", P(82), onTab, 1);
            Controls.Add(tab7);
            Controls.Add(tab30);

            sub = new Label();
            sub.Text = "0 次请求";
            sub.ForeColor = Muted;
            sub.Font = new Font(FontName, 8.5F);
            sub.AutoSize = false;
            sub.Size = new Size(P(100), P(20));
            sub.Location = new Point(width - P(12) - P(100), P(10));
            sub.TextAlign = ContentAlignment.MiddleRight;
            Controls.Add(sub);

            InputValue = AddMetric(P(36), "输入 tokens");
            OutputValue = AddMetric(P(62), "输出 tokens");
            HitValue = AddMetric(P(88), "缓存命中率");
        }

        Label MakeTab(string text, int x, Action<int> onTab, int index)
        {
            Label tab = new Label();
            tab.Text = text;
            tab.ForeColor = Muted;
            tab.Font = new Font(FontName, 11F, FontStyle.Bold);
            tab.AutoSize = true;
            tab.Location = new Point(x, P(8));
            tab.Cursor = Cursors.Hand;
            tab.Click += delegate { onTab(index); };
            return tab;
        }

        Label AddMetric(int y, string label)
        {
            Label name = new Label();
            name.Text = label;
            name.ForeColor = Muted;
            name.Font = new Font(FontName, 10F);
            name.AutoSize = true;
            name.Location = new Point(P(12), y + P(3));
            Controls.Add(name);

            Label value = new Label();
            value.Text = "—";
            value.ForeColor = Fore;
            value.Font = new Font(FontName, 11.5F, FontStyle.Bold);
            value.AutoSize = false;
            value.Size = new Size(P(92), P(22));
            value.Location = new Point(cardWidth - P(12) - P(92), y);
            value.TextAlign = ContentAlignment.MiddleRight;
            Controls.Add(value);
            return value;
        }

        public void SetActive(int active)
        {
            tab7.ForeColor = active == 0 ? Accent : Muted;
            tab30.ForeColor = active == 1 ? Accent : Muted;
        }

        public void SetValues(Totals t)
        {
            InputValue.Text = UsageData.Format(t.Input);
            OutputValue.Text = UsageData.Format(t.Output);
            HitValue.Text = t.Hit.ToString("0.0", CultureInfo.InvariantCulture) + "%";
            sub.Text = t.Calls.ToString(CultureInfo.InvariantCulture) + " 次请求";
        }
    }



    internal class DarkColorTable : ProfessionalColorTable
    {
        static readonly Color MenuBg = Color.FromArgb(32, 34, 43);
        static readonly Color Border = Color.FromArgb(60, 64, 82);
        static readonly Color Hover = Color.FromArgb(50, 55, 74);
        static readonly Color Pressed = Color.FromArgb(42, 46, 62);

        public override Color ToolStripDropDownBackground { get { return MenuBg; } }
        public override Color MenuBorder { get { return Border; } }
        public override Color MenuItemBorder { get { return Border; } }
        public override Color MenuItemSelected { get { return Hover; } }
        public override Color MenuItemSelectedGradientBegin { get { return Hover; } }
        public override Color MenuItemSelectedGradientEnd { get { return Hover; } }
        public override Color MenuItemPressedGradientBegin { get { return Pressed; } }
        public override Color MenuItemPressedGradientEnd { get { return Pressed; } }
        public override Color ImageMarginGradientBegin { get { return MenuBg; } }
        public override Color ImageMarginGradientMiddle { get { return MenuBg; } }
        public override Color ImageMarginGradientEnd { get { return MenuBg; } }
    }

    internal class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        static readonly Color MenuBg = Color.FromArgb(32, 34, 43);
        static readonly Color Border = Color.FromArgb(60, 64, 82);
        static readonly Color Hover = Color.FromArgb(50, 55, 74);

        public DarkMenuRenderer() : base(new DarkColorTable()) { RoundedEdges = false; }

        internal static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            int d = radius * 2;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(MenuBg))
                e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            using (GraphicsPath path = RoundRect(r, 8))
            using (Pen p = new Pen(Border))
                e.Graphics.DrawPath(p, path);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int width = Math.Max(10, e.ToolStrip.Width - 9);
            Rectangle r = new Rectangle(4, 1, width - 4, Math.Max(1, e.Item.Height - 2));
            using (GraphicsPath path = RoundRect(r, 5))
            using (SolidBrush b = new SolidBrush(Hover))
                e.Graphics.FillPath(b, path);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            Color color = e.Item.Selected ? Color.White : e.Item.ForeColor;
            int left = e.Item.Padding.Left;
            int width = Math.Max(1, e.Item.Width - left - e.Item.Padding.Right);
            Rectangle r = new Rectangle(left, 0, width, e.Item.Height);
            TextRenderer.DrawText(e.Graphics, e.Item.Text, e.Item.Font, r, color,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (Pen p = new Pen(Color.FromArgb(54, 58, 74)))
                e.Graphics.DrawLine(p, 10, y, e.Item.Width - 10, y);
        }
    }

    internal class RefreshIcon : Control
    {
        bool hover = false;
        static readonly Color Fore = Color.FromArgb(232, 234, 241);
        static readonly Color Accent = Color.FromArgb(122, 162, 247);
        static readonly Color HoverBg = Color.FromArgb(43, 46, 58);

        public RefreshIcon()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor |
                     ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = false;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = Width / 2F, cy = Height / 2F;
            float r = Math.Min(Width, Height) / 2F - 4.5F;
            if (hover)
            {
                using (SolidBrush bg = new SolidBrush(HoverBg))
                    g.FillEllipse(bg, cx - r - 3F, cy - r - 3F, 2F * (r + 3F), 2F * (r + 3F));
            }
            using (Pen pen = new Pen(hover ? Accent : Fore, 1.9F))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawArc(pen, cx - r, cy - r, 2F * r, 2F * r, 45F, 280F);
            }
            double theta = (45.0 + 280.0) * Math.PI / 180.0;
            float ex = cx + r * (float)Math.Cos(theta);
            float ey = cy + r * (float)Math.Sin(theta);
            float tx = -(float)Math.Sin(theta), ty = (float)Math.Cos(theta);
            float nx = (float)Math.Cos(theta), ny = (float)Math.Sin(theta);
            PointF tip = new PointF(ex + tx * 4.2F, ey + ty * 4.2F);
            PointF b1 = new PointF(ex - tx * 0.6F + nx * 3.3F, ey - ty * 0.6F + ny * 3.3F);
            PointF b2 = new PointF(ex - tx * 0.6F - nx * 3.3F, ey - ty * 0.6F - ny * 3.3F);
            using (SolidBrush brush = new SolidBrush(hover ? Accent : Fore))
                g.FillPolygon(brush, new PointF[] { tip, b1, b2 });
        }
    }

    public class MainForm : Form
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int round = 2;
                DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));
                int dark = 1;
                DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
                DwmSetWindowAttribute(Handle, 19, ref dark, sizeof(int));
            }
            catch { }
        }

        const string FontName = "Microsoft YaHei UI";
        static readonly Color Bg = Color.FromArgb(22, 23, 29);
        static readonly Color Muted = Color.FromArgb(163, 168, 188);
        static readonly Color Fore = Color.FromArgb(232, 234, 241);

        Label statusLabel, priceLabel, quotaLabel;
        ToolTip toolTip;
        UsageCard card;
        Totals[] totals = new Totals[2];
        int activeIndex = 0;
        NotifyIcon trayIcon;
        bool exiting = false;
        volatile bool quotaBusy = false;

        public MainForm()
        {
            Text = "Kimi Code 用量";
            BackColor = Bg;
            float scale = 1F;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96F;
            Func<int, int> S = delegate(int v) { return (int)Math.Round(v * scale); };
            ClientSize = new Size(S(300), S(204));
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font(FontName, 9F);

            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("kimi_usage.ico"))
                {
                    if (s != null) Icon = new Icon(s);
                }
            }
            catch { }

            priceLabel = new Label();
            priceLabel.Text = "等效DSF：—";
            priceLabel.ForeColor = Muted;
            priceLabel.Font = new Font(FontName, 9.5F);
            priceLabel.AutoSize = true;
            priceLabel.Location = new Point(S(18), S(14));
            Controls.Add(priceLabel);

            statusLabel = new Label();
            statusLabel.Text = "";
            statusLabel.ForeColor = Muted;
            statusLabel.Font = new Font(FontName, 9.5F);
            statusLabel.AutoSize = true;
            statusLabel.Location = new Point(S(132), S(14));
            Controls.Add(statusLabel);

            RefreshIcon refreshButton = new RefreshIcon();
            refreshButton.AccessibleName = "刷新";
            refreshButton.Size = new Size(S(24), S(24));
            refreshButton.Location = new Point(S(258), S(10));
            refreshButton.Click += delegate { RefreshData(); };
            Controls.Add(refreshButton);

            card = new UsageCard(S(264), S(116), SelectWindow);
            card.Location = new Point(S(18), S(44));
            Controls.Add(card);

            quotaLabel = new Label();
            quotaLabel.Text = "ODG：读取中…";
            quotaLabel.ForeColor = Muted;
            quotaLabel.Font = new Font(FontName, 9.5F);
            quotaLabel.AutoSize = true;
            quotaLabel.Location = new Point(S(18), S(170));
            Controls.Add(quotaLabel);
            toolTip = new ToolTip();

            trayIcon = new NotifyIcon();
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("kimi_usage.ico"))
                {
                    if (s != null) trayIcon.Icon = new Icon(s);
                }
            }
            catch { }
            if (trayIcon.Icon == null) trayIcon.Icon = SystemIcons.Application;
            trayIcon.Text = "Kimi Code 用量（右键退出）";
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Renderer = new DarkMenuRenderer();
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = false;
            menu.BackColor = Color.FromArgb(32, 34, 43);
            menu.ForeColor = Fore;
            menu.Font = new Font(FontName, 10F);
            menu.Padding = new Padding(0, 4, 0, 4);
            ToolStripMenuItem showItem = new ToolStripMenuItem("显示窗口");
            showItem.ForeColor = Fore;
            showItem.Font = new Font(FontName, 10F);
            showItem.Padding = new Padding(S(8), 0, S(8), 0);
            showItem.AutoSize = false;
            showItem.Size = new Size(S(80), S(28));
            showItem.TextAlign = ContentAlignment.MiddleLeft;
            showItem.Click += delegate { ShowWindow(); };
            ToolStripSeparator sepItem = new ToolStripSeparator();
            sepItem.Margin = new Padding(6, 2, 6, 2);
            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出");
            exitItem.ForeColor = Color.FromArgb(244, 168, 168);
            exitItem.Font = new Font(FontName, 10F);
            exitItem.Padding = new Padding(S(8), 0, S(8), 0);
            exitItem.AutoSize = false;
            exitItem.Size = new Size(S(80), S(28));
            exitItem.TextAlign = ContentAlignment.MiddleLeft;
            exitItem.Click += delegate
            {
                exiting = true;
                trayIcon.Visible = false;
                Close();
                Application.Exit();
            };
            menu.Items.Add(showItem);
            menu.Items.Add(sepItem);
            menu.Items.Add(exitItem);
            menu.Opened += delegate
            {
                Size textSize = TextRenderer.MeasureText(showItem.Text, showItem.Font, Size.Empty, TextFormatFlags.NoPadding);
                int leftGap = menu.Padding.Left + showItem.Padding.Left;
                int targetWidth = leftGap * 2 + textSize.Width;
                if (menu.Width > targetWidth)
                {
                    menu.AutoSize = false;
                    menu.Width = targetWidth;
                }
                ApplyMenuRegion(menu);
            };
            menu.SizeChanged += delegate { ApplyMenuRegion(menu); };
            trayIcon.ContextMenuStrip = menu;
            trayIcon.DoubleClick += delegate { ShowWindow(); };
            trayIcon.Visible = true;

            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (!exiting && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    Hide();
                }
            };

            Timer timer = new Timer();
            timer.Interval = 60000;
            timer.Tick += delegate { RefreshData(); };
            timer.Start();

            Load += delegate { RefreshData(); };
        }

        void SelectWindow(int index)
        {
            activeIndex = index;
            ApplySelection();
        }

        void ApplySelection()
        {
            Totals t = totals[activeIndex];
            card.SetActive(activeIndex);
            card.SetValues(t);
            priceLabel.Text = string.Format(CultureInfo.InvariantCulture, "等效DSF：¥{0:0.00}", t.Cost);
        }

        static void ApplyMenuRegion(ContextMenuStrip menu)
        {
            if (menu.Width < 4 || menu.Height < 4) return;
            using (GraphicsPath path = DarkMenuRenderer.RoundRect(
                new Rectangle(0, 0, menu.Width, menu.Height), 8))
            {
                Region old = menu.Region;
                menu.Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        void ShowWindow()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            TopMost = true;
            BringToFront();
        }

        void RefreshData()
        {
            List<UsageEvent> events = UsageData.LoadEvents();
            for (int i = 0; i < 2; i++)
            {
                totals[i] = UsageData.Summarize(events, UsageData.DayWindows[i]);
            }
            ApplySelection();
            statusLabel.Text = "更新于 " + DateTime.Now.ToString("HH:mm:ss");
            if (!quotaBusy)
            {
                quotaBusy = true;
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    OpenDesignQuota q = UsageData.FetchOpenDesignQuota();
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            quotaLabel.Text = q.Text;
                            if (toolTip != null) toolTip.SetToolTip(quotaLabel, q.Tooltip ?? "");
                            quotaBusy = false;
                        });
                    }
                    catch
                    {
                        quotaBusy = false;
                    }
                });
            }
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--dump")
            {
                List<UsageEvent> ev = UsageData.LoadEvents();
                for (int i = 0; i < 2; i++)
                {
                    Totals t = UsageData.Summarize(ev, UsageData.DayWindows[i]);
                    Console.WriteLine("{0}: input={1} other={2} cache={3} output={4} hit={5:0.00}% calls={6} cost={7:0.0000}",
                        UsageData.DayWindows[i], t.Input, t.Other, t.Cache, t.Output, t.Hit, t.Calls, t.Cost);
                }
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
