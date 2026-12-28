using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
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
            return (int)Math.Round(v * cardWidth / 344.0);
        }

        public UsageCard(int width, int height, Action<int> onTab)
        {
            cardWidth = width;
            Size = new Size(width, height);

            tab7 = MakeTab("近 7 天", P(12), onTab, 0);
            tab30 = MakeTab("近 30 天", P(92), onTab, 1);
            Controls.Add(tab7);
            Controls.Add(tab30);

            sub = new Label();
            sub.Text = "0 次请求";
            sub.ForeColor = Muted;
            sub.Font = new Font(FontName, 8.5F);
            sub.AutoSize = false;
            sub.Size = new Size(P(110), P(20));
            sub.Location = new Point(width - P(12) - P(110), P(10));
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
            value.Size = new Size(P(110), P(22));
            value.Location = new Point(cardWidth - P(12) - P(110), y);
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

    public class MainForm : Form
    {
        const string FontName = "Microsoft YaHei UI";
        static readonly Color Bg = Color.FromArgb(22, 23, 29);
        static readonly Color Muted = Color.FromArgb(163, 168, 188);
        static readonly Color Fore = Color.FromArgb(232, 234, 241);

        Label statusLabel, priceLabel;
        UsageCard card;
        Totals[] totals = new Totals[2];
        int activeIndex = 0;
        NotifyIcon trayIcon;
        bool exiting = false;

        public MainForm()
        {
            Text = "Kimi Code 用量";
            BackColor = Bg;
            float scale = 1F;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96F;
            Func<int, int> S = delegate(int v) { return (int)Math.Round(v * scale); };
            ClientSize = new Size(S(380), S(204));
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

            Label title = new Label();
            title.Text = "Kimi Code 用量";
            title.ForeColor = Fore;
            title.Font = new Font(FontName, 12.5F, FontStyle.Bold);
            title.AutoSize = true;
            title.Location = new Point(S(18), S(10));
            Controls.Add(title);

            statusLabel = new Label();
            statusLabel.Text = "";
            statusLabel.ForeColor = Muted;
            statusLabel.Font = new Font(FontName, 9.5F);
            statusLabel.AutoSize = true;
            statusLabel.Location = new Point(S(160), S(14));
            Controls.Add(statusLabel);

            Button refreshButton = new Button();
            refreshButton.Text = "刷新";
            refreshButton.FlatStyle = FlatStyle.Flat;
            refreshButton.FlatAppearance.BorderSize = 0;
            refreshButton.BackColor = Color.FromArgb(43, 46, 58);
            refreshButton.ForeColor = Fore;
            refreshButton.Font = new Font(FontName, 9.5F);
            refreshButton.Size = new Size(S(58), S(26));
            refreshButton.Location = new Point(S(304), S(7));
            refreshButton.Click += delegate { RefreshData(); };
            Controls.Add(refreshButton);

            card = new UsageCard(S(344), S(116), SelectWindow);
            card.Location = new Point(S(18), S(44));
            Controls.Add(card);

            priceLabel = new Label();
            priceLabel.Text = "等效DSF：—";
            priceLabel.ForeColor = Muted;
            priceLabel.Font = new Font(FontName, 9.5F);
            priceLabel.AutoSize = true;
            priceLabel.Location = new Point(S(18), S(171));
            Controls.Add(priceLabel);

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
            menu.Items.Add("显示窗口", null, delegate { ShowWindow(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate
            {
                exiting = true;
                trayIcon.Visible = false;
                Close();
                Application.Exit();
            });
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

            RefreshData();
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
            statusLabel.Text = "更新于 " + DateTime.Now.ToString("HH:mm");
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
