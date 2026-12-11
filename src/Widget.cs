using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace SolvedStreak
{
    public sealed class Preferences
    {
        public string Handle { get; set; }
        public int? Left { get; set; }
        public int? Top { get; set; }
        public string StartupExecutable { get; set; }
        public Reminders Reminders { get; set; }
        public const int MinimumOpacity = 30;
        public int OpacityPercent { get; set; }
        public Preferences() { Handle = "11one"; Reminders = new Reminders(); OpacityPercent = 100; }
        public static bool Valid(string s)
        {
            return !String.IsNullOrWhiteSpace(s) && s.Length <= 64 &&
                !s.Any(c => Char.IsControl(c) || Char.IsWhiteSpace(c) || "/\\?#%".Contains(c)) &&
                s != "." && s != "..";
        }
        public static Preferences Load(string path)
        {
            try {
                var value = new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(path));
                if (value != null && Valid(value.Handle))
                {
                    if (value.Reminders == null) value.Reminders = new Reminders();
                    value.Reminders.Normalize();
                    value.OpacityPercent = Math.Max(MinimumOpacity, Math.Min(100, value.OpacityPercent));
                    return value;
                }
            } catch (Exception) { }
            return new Preferences();
        }
        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            File.WriteAllText(temp, new JavaScriptSerializer().Serialize(this));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
    }

    internal enum State { Loading, Done, Pending, Vacation, Error }
    internal sealed class Indicator : Control
    {
        public State State;
        public Color Accent;
        public Indicator() { DoubleBuffered = true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            Draw(e.Graphics);
        }
        internal void Draw(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(Width / 48f, Height / 48f);
            using (var shade = new SolidBrush(Color.FromArgb(242, 236, 220)))
            using (var pen = new Pen(Accent, 2.7f))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                g.FillEllipse(shade, 1, 1, 46, 46);
                if (State == State.Done) g.DrawLines(pen, new[] { new Point(13, 24), new Point(21, 32), new Point(35, 17) });
                else if (State == State.Vacation) { g.DrawLine(pen, 19, 16, 19, 32); g.DrawLine(pen, 29, 16, 29, 32); }
                else if (State == State.Error) { g.DrawLine(pen, 24, 14, 24, 26); g.DrawLine(pen, 24, 32, 24, 32.5f); }
                else { g.DrawEllipse(pen, 13, 13, 22, 22); g.DrawLines(pen, new[] { new Point(24, 17), new Point(24, 24), new Point(30, 27) }); }
            }
        }
    }

    internal sealed class Widget : Form
    {
        static readonly Color Surface = Color.FromArgb(235, 230, 218), Muted = Color.FromArgb(60, 58, 52);
        static readonly Color Mint = Color.FromArgb(24, 100, 72);
        readonly string config;
        readonly Preferences prefs;
        readonly ProfileReader reader;
        readonly Label account, headline, detail, timestamp;
        readonly Button refresh;
        readonly Indicator indicator = new Indicator();
        readonly System.Windows.Forms.Timer clock = new System.Windows.Forms.Timer { Interval = 1000 };
        readonly NotifyIcon tray;
        IntPtr desktop;
        Point dragOffset;
        bool dragging, closing;
        CancellationTokenSource active;
        DateTime next, lastTick;
        DateTime? lastReminderCheck;
        string nextExecutable;
        int backgroundOpacity;
        readonly WallpaperBackdrop wallpaper = new WallpaperBackdrop();
        DateTime nextWallpaperCheck;
        bool surfaceReady, paintQueued;

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80000; return cp; } // WS_EX_LAYERED
        }

        public Widget(string folder)
        {
            config = Path.Combine(folder, "widget.json");
            prefs = Preferences.Load(config);
            backgroundOpacity = prefs.OpacityPercent;
            reader = new ProfileReader(this, Path.Combine(folder, "WebView2"));
            Text = "solved.ac 스트릭";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            BackColor = Surface;
            ForeColor = Color.White;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(364, 186);
            var brand = LabelAt("solved.ac", 18, 9, 92, 29, 12, Mint, true);
            var title = LabelAt("스트릭", 104, 11, 75, 26, 9, Muted, false);
            var options = ButtonAt("옵션", 289, 9, 58, 29);
            var optionsMenu = new ContextMenuStrip();
            optionsMenu.Items.Add("닉네임 선택", null, (s,e) => SelectNickname());
            optionsMenu.Items.Add("알림 설정", null, (s,e) => EditReminders());
            optionsMenu.Items.Add("배경 불투명도", null, (s,e) => EditOpacity());
            optionsMenu.Items.Add("종료", null, (s,e) => Close());
            options.Click += (s,e) => optionsMenu.Show(options, new Point(0, options.Height));
            options.Disposed += (s,e) => optionsMenu.Dispose();
            account = LabelAt("", 83, 51, 257, 23, 10, Muted, false);
            headline = LabelAt("", 81, 75, 268, 38, 17, Color.White, true);
            detail = LabelAt("", 19, 117, 326, 27, 10, Muted, false);
            timestamp = LabelAt("", 18, 151, 236, 28, 9, Muted, false);
            refresh = ButtonAt("새로고침", 266, 150, 81, 29);
            refresh.Click += async (s,e) => await Reload();
            indicator.SetBounds(19, 60, 48, 48);
            Controls.Add(indicator);
            foreach (Control item in new Control[] { this, brand, title, account, headline, indicator, detail, timestamp })
                AllowDrag(item);
            var menu = new ContextMenuStrip();
            menu.Items.Add("닉네임 선택", null, (s,e) => SelectNickname());
            menu.Items.Add("알림 설정", null, (s,e) => EditReminders());
            menu.Items.Add("배경 불투명도", null, (s,e) => EditOpacity());
            menu.Items.Add("프로필 열기", null, (s,e) => OpenProfile());
            menu.Items.Add("종료", null, (s,e) => Close());
            ContextMenuStrip = menu;
            tray = new NotifyIcon { Icon = SystemIcons.Application, Text = "solved.ac 스트릭", ContextMenuStrip = menu, Visible = true };
            tray.DoubleClick += (s,e) => SelectNickname();
            Render(State.Loading, "확인 중", "공개 프로필에서 활동 기록을 읽고 있습니다.");
            Shown += async (s,e) =>
            {
                try
                {
                    if (!Updates.IsCached(Path.Combine(folder, "versions"), Application.ExecutablePath))
                        RegisterStartup(prefs, config, Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                            Application.ExecutablePath);
                }
                catch (Exception)
                {
                    tray.ShowBalloonTip(5000, Text, "시작 프로그램 등록을 완료하지 못했습니다. 다음 실행 때 다시 시도합니다.", ToolTipIcon.Warning);
                }
                desktop = Desktop.Attach(this);
                var area = Screen.PrimaryScreen.WorkingArea;
                var p = new Point(area.Right - Width - 24, area.Top + 24);
                if (prefs.Left.HasValue && prefs.Top.HasValue)
                    p = new Point(prefs.Left.Value, prefs.Top.Value);
                Desktop.Move(this, desktop, Clamp(p));
                wallpaper.Refresh();
                nextWallpaperCheck = DateTime.UtcNow.AddSeconds(15);
                surfaceReady = true;
                SetBackgroundOpacity(prefs.OpacityPercent);
                lastTick = DateTime.UtcNow;
                clock.Start();
                await Reload();
            };
            clock.Tick += async (s,e) =>
            {
                DateTime now = DateTime.UtcNow;
                if (now >= nextWallpaperCheck)
                {
                    nextWallpaperCheck = now.AddSeconds(15);
                    if (wallpaper.Refresh()) QueueSurfacePaint(this, EventArgs.Empty);
                }
                // Refresh at both KST calendar midnight and the traditional 06:00 boundary.
                // The site itself decides what counts as today.
                bool boundary = now.AddHours(9).Date != lastTick.AddHours(9).Date ||
                    now.AddHours(3).Date != lastTick.AddHours(3).Date;
                lastTick = now;
                DateTime? slot = prefs.Reminders.DueSlotUtc(now, prefs.Handle);
                bool reminderDue = slot.HasValue && slot != lastReminderCheck;
                if (boundary || (active == null && (now >= next || reminderDue))) await Reload();
            };
        }

        bool SetBackgroundOpacity(int percent)
        {
            if (!PaperSurface.Present(this, percent, wallpaper)) return false;
            backgroundOpacity = percent;
            return true;
        }
        void QueueSurfacePaint(object sender, EventArgs e)
        {
            if (!surfaceReady || closing || paintQueued || !IsHandleCreated) return;
            paintQueued = true;
            BeginInvoke(new Action(() => {
                paintQueued = false;
                if (!closing) PaperSurface.Present(this, backgroundOpacity, wallpaper);
            }));
        }
        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            QueueSurfacePaint(this, e);
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            QueueSurfacePaint(this, e);
        }
        Label LabelAt(string value,int x,int y,int width,int height,float size,Color color,bool bold)
        {
            var label = new Label { Text = value, ForeColor = color, TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true, Font = new Font("Malgun Gothic", size, bold ? FontStyle.Bold : FontStyle.Regular) };
            label.SetBounds(x,y,width,height);
            label.TextChanged += QueueSurfacePaint;
            label.ForeColorChanged += QueueSurfacePaint;
            Controls.Add(label);
            return label;
        }
        Button ButtonAt(string value,int x,int y,int width,int height)
        {
            var b = new Button { Text = value, FlatStyle = FlatStyle.Flat, ForeColor = Color.White,
                BackColor = Color.FromArgb(65, 65, 57), Font = new Font("Malgun Gothic", 9), Cursor = Cursors.Hand };
            b.FlatAppearance.BorderSize = 0;
            b.SetBounds(x,y,width,height);
            b.EnabledChanged += QueueSurfacePaint;
            b.MouseEnter += QueueSurfacePaint;
            b.MouseLeave += QueueSurfacePaint;
            b.MouseDown += QueueSurfacePaint;
            b.MouseUp += QueueSurfacePaint;
            b.GotFocus += QueueSurfacePaint;
            b.LostFocus += QueueSurfacePaint;
            b.KeyDown += QueueSurfacePaint;
            b.KeyUp += QueueSurfacePaint;
            Controls.Add(b);
            return b;
        }
        Point Clamp(Point p)
        {
            Rectangle r = Screen.FromPoint(p).WorkingArea;
            return new Point(Math.Max(r.Left, Math.Min(p.X, r.Right - Width)), Math.Max(r.Top, Math.Min(p.Y, r.Bottom - Height)));
        }
        void AllowDrag(Control control)
        {
            control.MouseDown += (s,e) => {
                if (e.Button != MouseButtons.Left) return;
                dragging = true;
                dragOffset = PointToClient(Cursor.Position);
                control.Capture = true;
            };
            control.MouseMove += (s,e) => {
                if (!dragging || !control.Capture) return;
                Desktop.Move(this, desktop, Clamp(new Point(Cursor.Position.X - dragOffset.X, Cursor.Position.Y - dragOffset.Y)));
            };
            control.MouseUp += (s,e) => {
                if (!dragging) return;
                dragging = false;
                control.Capture = false;
                Point p = PointToScreen(Point.Empty);
                prefs.Left = p.X; prefs.Top = p.Y;
                Save();
            };
        }
        void Save()
        {
            try { prefs.Save(config); }
            catch (Exception) { timestamp.Text = "설정을 저장할 수 없습니다."; }
        }
        void OpenProfile()
        {
            try { Process.Start(new ProcessStartInfo(ProfileReader.Profile(prefs.Handle)) { UseShellExecute = true }); }
            catch (Exception) { timestamp.Text = "기본 브라우저를 확인하세요."; }
        }
        static void RegisterStartup(Preferences settings, string configPath, string startupFolder, string executable)
        {
            if (String.Equals(settings.StartupExecutable, executable, StringComparison.OrdinalIgnoreCase)) return;
            Directory.CreateDirectory(startupFolder);
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            dynamic shortcut = shell.CreateShortcut(Path.Combine(startupFolder, "SolvedStreak.lnk"));
            shortcut.TargetPath = executable;
            shortcut.WorkingDirectory = Path.GetDirectoryName(executable);
            shortcut.Save();
            settings.StartupExecutable = executable;
            settings.Save(configPath);
        }
        void SelectNickname()
        {
            using (var f = new Form { Text = "닉네임 선택", ClientSize = new Size(312, 150),
                StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, TopMost = true, Font = new Font("Malgun Gothic", 10),
                AutoScaleMode = AutoScaleMode.Dpi })
            {
                var label = new Label { Text = "solved.ac 닉네임", AutoSize = true, Location = new Point(17,15) };
                var input = new TextBox { Text = prefs.Handle, MaxLength = 64, Location = new Point(20, 45), Width = 270 };
                var save = new Button { Text = "저장", Location = new Point(210, 99), Size = new Size(80,31) };
                var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, Location = new Point(122,99), Size = new Size(80,31) };
                f.Controls.AddRange(new Control[] { label, input, cancel, save });
                f.AcceptButton = save; f.CancelButton = cancel;
                save.Click += (s,e) => {
                    if (Preferences.Valid(input.Text.Trim())) f.DialogResult = DialogResult.OK;
                    else { label.Text = "올바른 닉네임을 입력하세요."; input.Focus(); }
                };
                f.Shown += (s,e) => { input.Focus(); input.SelectAll(); };
                if (f.ShowDialog() == DialogResult.OK)
                {
                    prefs.Handle = input.Text.Trim();
                    Save();
                    RequestRefresh();
                }
            }
        }
        async void RequestRefresh() { await Reload(); }
        void EditReminders()
        {
            if (!prefs.Reminders.Edit()) return;
            lastReminderCheck = null;
            Save();
        }
        void EditOpacity()
        {
            using (var dialog = new Form { Text = "배경 불투명도", ClientSize = new Size(312, 145),
                StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, TopMost = true, Font = new Font("Malgun Gothic", 10),
                AutoScaleMode = AutoScaleMode.Dpi })
            {
                var value = new Label { Text = "배경 불투명도 " + prefs.OpacityPercent + "%", AutoSize = true, Location = new Point(18, 15) };
                var slider = new TrackBar { Minimum = Preferences.MinimumOpacity, Maximum = 100, Value = prefs.OpacityPercent,
                    TickFrequency = 10, Location = new Point(15, 42), Width = 280, AccessibleName = "배경 불투명도" };
                var save = new Button { Text = "저장", Location = new Point(213, 98), Size = new Size(80, 31), DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "취소", Location = new Point(124, 98), Size = new Size(80, 31), DialogResult = DialogResult.Cancel };
                slider.ValueChanged += (s,e) => {
                    save.Enabled = SetBackgroundOpacity(slider.Value);
                    value.Text = save.Enabled ? "배경 불투명도 " + slider.Value + "%" : "불투명도를 적용할 수 없습니다.";
                };
                dialog.Controls.AddRange(new Control[] { value, slider, save, cancel });
                dialog.AcceptButton = save;
                dialog.CancelButton = cancel;
                if (dialog.ShowDialog() == DialogResult.OK)
                {
                    prefs.OpacityPercent = slider.Value;
                    Save();
                }
                else SetBackgroundOpacity(prefs.OpacityPercent);
            }
        }
        void Render(State state, string text, string sub)
        {
            var accent = state == State.Done ? Mint : state == State.Pending ? Color.FromArgb(135, 78, 18) :
                state == State.Vacation ? Color.FromArgb(43, 93, 124) : state == State.Error ? Color.FromArgb(149, 62, 43) : Muted;
            account.Text = "@" + prefs.Handle;
            headline.Text = text; headline.ForeColor = accent;
            detail.Text = sub;
            indicator.State = state; indicator.Accent = accent; indicator.Invalidate();
            QueueSurfacePaint(this, EventArgs.Empty);
        }
        async Task Reload()
        {
            if (closing) return;
            DateTime queryUtc = DateTime.UtcNow;
            string handle = prefs.Handle;
            lastReminderCheck = prefs.Reminders.DueSlotUtc(queryUtc, handle);
            var previous = active;
            var request = new CancellationTokenSource();
            active = request;
            if (previous != null) previous.Cancel();
            request.CancelAfter(TimeSpan.FromSeconds(40));
            refresh.Enabled = false;
            timestamp.Text = "조회 중…";
            Render(State.Loading, "확인 중", "공개 프로필에서 활동 기록을 읽고 있습니다.");
            try
            {
                var a = await reader.Fetch(handle, request.Token);
                if (active != request || closing) return;
                if (a.countedToday.Value)
                    Render(State.Done, "오늘 스트릭 완료", "현재 " + a.currentStreak + "일 연속 문제해결");
                else if (a.vacation != null)
                    Render(State.Vacation, "스트릭 휴가 중", "오늘 풀이 기록 없음 · 현재 " + a.currentStreak + "일 연속");
                else
                    Render(State.Pending, "오늘 아직 미완료", "현재 " + a.currentStreak + "일 연속 · 오늘 반영된 풀이 없음");
                var reminder = prefs.Reminders.Observe(handle, indicator.State, queryUtc, DateTime.UtcNow);
                if (reminder != ReminderResult.None) Save();
                if (reminder == ReminderResult.Notify)
                    tray.ShowBalloonTip(8000, "solved.ac 스트릭 미완료",
                        "@" + handle + " · 오늘 풀이 기록이 없습니다. 오전 6시 전에 스트릭을 이어가세요.", ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                if (active != request || closing) return;
                string message = ex is InvalidDataException || ex is IOException ? ex.Message :
                    ex is OperationCanceledException ? "응답 시간이 초과되었습니다. 다시 조회하세요." :
                    ex is Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException ? "Microsoft Edge WebView2 런타임을 설치하세요." :
                    "프로필을 불러올 수 없습니다. 다시 조회하세요.";
                Render(State.Error, "확인할 수 없음", message);
            }
            finally
            {
                if (active == request && !closing)
                {
                    active = null;
                    bool failed = indicator.State == State.Error;
                    next = DateTime.UtcNow.AddMinutes(failed ? 2 : 10);
                    timestamp.Text = DateTime.UtcNow.AddHours(9).ToString("HH:mm", CultureInfo.InvariantCulture) +
                        (failed ? " 조회 실패 · 2분 후 재시도" : " 확인 · KST");
                    refresh.Enabled = true;
                }
                request.Dispose();
            }
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            closing = true; clock.Stop();
            wallpaper.Dispose();
            if (active != null) active.Cancel();
            tray.Visible = false; tray.Dispose();
            base.OnFormClosing(e);
        }
        async void CheckForUpdate(string versions)
        {
            try
            {
                string exe = await Task.Run(() => Updates.DownloadNewer(versions));
                if (exe == null || closing) return;
                // Let an open settings dialog finish saving before restarting.
                while (!closing && Application.OpenForms.Cast<Form>().Any(f => f.Modal)) await Task.Delay(300);
                if (closing) return;
                nextExecutable = exe;
                Close();
            }
            catch (Exception ex) { Trace.WriteLine("업데이트 확인 실패: " + ex.Message); }
        }

        static bool Acquire(Mutex single, int milliseconds)
        {
            try { return single.WaitOne(milliseconds); }
            catch (AbandonedMutexException) { return true; }
        }

        static string RunWidget(string folder, string versions, bool check, EventWaitHandle ready)
        {
            using (var widget = new Widget(folder))
            {
                widget.Shown += (s,e) => {
                    try { Updates.Activate(versions, Application.ExecutablePath); }
                    catch (Exception ex)
                    {
                        Trace.WriteLine(ex.Message);
                        if (ready != null) { widget.BeginInvoke(new Action(widget.Close)); return; }
                    }
                    if (ready != null) ready.Set();
                    if (check) widget.CheckForUpdate(versions);
                };
                Application.Run(widget);
                return widget.nextExecutable;
            }
        }

        [STAThread]
        static void Main(string[] args)
        {
            Desktop.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SolvedAcStreakDesktop");
            string versions = Path.Combine(folder, "versions");
            Guid ticket;
            bool handoff = args.Length == 2 && (args[0] == "--updated" || args[0] == "--installed")
                && Guid.TryParseExact(args[1], "N", out ticket);
            using (var single = new Mutex(false, "Local\\SolvedAcStreakDesktop_1"))
            using (var ready = handoff ? new EventWaitHandle(false, EventResetMode.ManualReset, "Local\\SolvedStreakReady-" + args[1]) : null)
            {
                if (!Acquire(single, handoff ? 15000 : 0))
                {
                    if (!handoff) MessageBox.Show("이미 실행 중입니다. 작업 표시줄 알림 영역에서 옵션을 열 수 있습니다.", "solved.ac 스트릭");
                    return;
                }
                string next = null;
                string mode = "--installed";
                try
                {
                    if (!handoff && !Updates.IsCached(versions, Application.ExecutablePath))
                    {
                        try
                        {
                            next = Updates.Installed(versions);
                            if (next != null)
                            {
                                var path = Path.Combine(folder, "widget.json");
                                RegisterStartup(Preferences.Load(path), path, Environment.GetFolderPath(Environment.SpecialFolder.Startup), Application.ExecutablePath);
                            }
                        }
                        catch (Exception ex) { Trace.WriteLine(ex.Message); }
                    }
                    if (next == null)
                    {
                        next = RunWidget(folder, versions, !handoff || args[0] != "--updated", ready);
                        mode = "--updated";
                    }
                }
                finally { single.ReleaseMutex(); }
                if (next == null) return;
                string id = Guid.NewGuid().ToString("N");
                try
                {
                    using (var started = new EventWaitHandle(false, EventResetMode.ManualReset, "Local\\SolvedStreakReady-" + id))
                    using (var child = Updates.Launch(next, mode + " " + id))
                    {
                        var timer = Stopwatch.StartNew();
                        while (!child.HasExited && timer.ElapsedMilliseconds < 20000)
                            if (started.WaitOne(150)) return;
                    }
                }
                catch (Exception ex) { Trace.WriteLine(ex.Message); }
                // If the candidate could not open a widget, resume this known-working copy.
                if (Acquire(single, 0))
                {
                    try { RunWidget(folder, versions, false, null); }
                    finally { single.ReleaseMutex(); }
                }
            }
        }
    }
}
