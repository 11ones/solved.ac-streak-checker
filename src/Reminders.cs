using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace SolvedStreak
{
    public sealed class ReminderProgress
    {
        public bool Finished { get; set; }
        public long LastSlotTicks { get; set; }
    }

    internal enum ReminderResult { None, StopForDay, Notify }

    public sealed class Reminders
    {
        public bool Enabled { get; set; }
        public int StartMinute { get; set; }
        public int IntervalMinutes { get; set; }
        public long DayStartTicks { get; set; }
        public Dictionary<string, ReminderProgress> Accounts { get; set; }

        public Reminders()
        {
            StartMinute = 23 * 60;
            IntervalMinutes = 30;
            Accounts = new Dictionary<string, ReminderProgress>();
        }

        internal void Normalize()
        {
            if (StartMinute < 0 || StartMinute >= 1440) StartMinute = 23 * 60;
            if (IntervalMinutes < 1 || IntervalMinutes > 1440) IntervalMinutes = 30;
            if (Accounts == null) Accounts = new Dictionary<string, ReminderProgress>();
        }

        // 06:00 KST is 21:00 UTC on the preceding calendar date.
        static DateTime DayStartUtc(DateTime utc)
        {
            return utc.AddHours(3).Date.AddHours(-3);
        }

        ReminderProgress FindProgress(DateTime day, string handle)
        {
            ReminderProgress progress;
            if (DayStartTicks == day.Ticks && Accounts.TryGetValue(handle.ToLowerInvariant(), out progress))
                return progress;
            return null;
        }

        internal DateTime? DueSlotUtc(DateTime utc, string handle)
        {
            if (!Enabled) return null;
            DateTime day = DayStartUtc(utc);
            int startOffset = (StartMinute - 6 * 60 + 1440) % 1440;
            DateTime start = day.AddMinutes(startOffset);
            if (utc < start) return null;
            int minutes = (int)(utc - start).TotalMinutes;
            if (minutes % IntervalMinutes != 0) return null;
            DateTime slot = start.AddMinutes(minutes);
            var progress = FindProgress(day, handle);
            if (progress != null && (progress.Finished || progress.LastSlotTicks >= slot.Ticks)) return null;
            return slot;
        }

        internal ReminderResult Observe(string handle, State state, DateTime queryUtc, DateTime resultUtc)
        {
            DateTime day = DayStartUtc(resultUtc);
            if (DayStartUtc(queryUtc) != day || resultUtc < queryUtc) return ReminderResult.None;
            var progress = FindProgress(day, handle);
            if (progress != null && progress.Finished) return ReminderResult.None;

            bool finished = state == State.Done || state == State.Vacation;
            DateTime? slot = null;
            if (!finished)
            {
                if (state != State.Pending) return ReminderResult.None;
                slot = DueSlotUtc(queryUtc, handle);
                // A suspended PC can resume with an old lookup still in flight.
                if (!slot.HasValue || resultUtc - queryUtc >= TimeSpan.FromMinutes(1) ||
                    resultUtc >= slot.Value.AddMinutes(IntervalMinutes)) return ReminderResult.None;
            }

            if (day.Ticks != DayStartTicks)
            {
                Accounts.Clear();
                DayStartTicks = day.Ticks;
            }
            if (progress == null)
            {
                progress = new ReminderProgress();
                Accounts[handle.ToLowerInvariant()] = progress;
            }
            if (finished)
            {
                progress.Finished = true;
                return ReminderResult.StopForDay;
            }
            progress.LastSlotTicks = slot.Value.Ticks;
            return ReminderResult.Notify;
        }

        internal bool Edit()
        {
            using (var dialog = new Form { Text = "알림 설정", ClientSize = new Size(330, 210),
                StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, TopMost = true, Font = new Font("Malgun Gothic", 10),
                AutoScaleMode = AutoScaleMode.Dpi })
            {
                var enabled = new CheckBox { Text = "스트릭 미완료 알림 켜기", AutoSize = true, Location = new Point(18, 14), Checked = Enabled };
                var startLabel = new Label { Text = "시작 시각 (한국 시간)", AutoSize = true, Location = new Point(18, 55) };
                var start = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true,
                    Location = new Point(195, 50), Width = 110, Value = DateTime.Today.AddMinutes(StartMinute) };
                var intervalLabel = new Label { Text = "반복 간격 (분)", AutoSize = true, Location = new Point(18, 92) };
                var interval = new NumericUpDown { Minimum = 1, Maximum = 1440, Value = IntervalMinutes, Location = new Point(195, 88), Width = 110 };
                var endLabel = new Label { Text = "오전 6시가 되거나 완료·휴가가 확인되면 멈춥니다.", AutoSize = true,
                    Font = SystemFonts.MessageBoxFont, Location = new Point(18, 132) };
                var save = new Button { Text = "저장", Location = new Point(225, 165), Size = new Size(80, 31), DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "취소", Location = new Point(136, 165), Size = new Size(80, 31), DialogResult = DialogResult.Cancel };
                start.Enabled = interval.Enabled = enabled.Checked;
                enabled.CheckedChanged += (s,e) => start.Enabled = interval.Enabled = enabled.Checked;
                dialog.Controls.AddRange(new Control[] { enabled, startLabel, start, intervalLabel, interval, endLabel, save, cancel });
                dialog.AcceptButton = save;
                dialog.CancelButton = cancel;
                if (dialog.ShowDialog() != DialogResult.OK) return false;
                Enabled = enabled.Checked;
                StartMinute = start.Value.Hour * 60 + start.Value.Minute;
                IntervalMinutes = (int)interval.Value;
                return true;
            }
        }
    }
}
