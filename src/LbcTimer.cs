using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace LbcTimer
{
    internal static class Program
    {
        internal static readonly string BaseDirectory = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        internal static readonly string ProjectDirectory = Directory.GetParent(BaseDirectory).FullName;
        internal static readonly string DataDirectory = Path.Combine(ProjectDirectory, "data");
        internal static readonly string ConfigPath = Path.Combine(ProjectDirectory, "config.ini");
        internal static readonly string TagsPath = Path.Combine(ProjectDirectory, "tags.ini");
        internal static readonly string StatePath = Path.Combine(ProjectDirectory, "data", "recorder-state.ini");
        internal static readonly string ErrorLogPath = Path.Combine(ProjectDirectory, "data", "errors.log");
        internal static readonly string OverridePath = Path.Combine(ProjectDirectory, "data", "label-overrides.tsv");
        internal static readonly string PendingWritesPath = Path.Combine(ProjectDirectory, "data", "pending-writes.tsv");
        internal static readonly string RecorderHealthPath = Path.Combine(ProjectDirectory, "data", "recorder-health.ini");
        internal static readonly string RecorderRestartRequestPath = Path.Combine(ProjectDirectory, "data", "recorder-restart.request");
        internal static readonly string RecorderRestartHelperPath = Path.Combine(ProjectDirectory, "tools", "restart-recorder.ps1");
        internal const string RecorderExitEventName = "Local\\LbcTimer.FlushAndExit";
        internal const string RecorderStoppedEventName = "Local\\LbcTimer.RecorderStopped";
        internal const string RecorderRestartEventName = "Local\\LbcTimer.RestartAfterUpgrade";

        [STAThread]
        private static void Main(string[] args)
        {
            if (Environment.OSVersion.Version.Major >= 6) SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs error) { AppLog.Error("UI thread", error.Exception); };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs error) { AppLog.Error("Unhandled", error.ExceptionObject as Exception); };
            if (args.Any(a => string.Equals(a, "--flush-and-exit", StringComparison.OrdinalIgnoreCase)))
            {
                using (var request = new EventWaitHandle(false, EventResetMode.AutoReset, RecorderExitEventName)) request.Set();
                return;
            }
            int restartIndex = Array.FindIndex(args, a => string.Equals(a, "--restart-and-exit", StringComparison.OrdinalIgnoreCase));
            if (restartIndex >= 0 && restartIndex + 1 < args.Length)
            {
                string token = args[restartIndex + 1].Trim();
                if (token.Length > 0)
                {
                    Directory.CreateDirectory(DataDirectory);
                    File.WriteAllText(RecorderRestartRequestPath, "requested=" + token, new UTF8Encoding(false));
                    using (var request = new EventWaitHandle(false, EventResetMode.AutoReset, RecorderRestartEventName)) request.Set();
                }
                return;
            }
            int waitIndex = Array.FindIndex(args, a => string.Equals(a, "--wait-for-recorder-exit", StringComparison.OrdinalIgnoreCase));
            if (waitIndex >= 0)
            {
                int milliseconds = 5000; if (waitIndex + 1 < args.Length) int.TryParse(args[waitIndex + 1], out milliseconds);
                using (var stopped = new EventWaitHandle(false, EventResetMode.ManualReset, RecorderStoppedEventName))
                {
                    if (!stopped.WaitOne(Math.Max(0, Math.Min(30000, milliseconds)))) Environment.ExitCode = 1;
                }
                return;
            }
            if (args.Any(a => string.Equals(a, "--probe", StringComparison.OrdinalIgnoreCase)))
            {
                ForegroundInfo probe = NativeWindowReader.Read(120);
                Console.WriteLine(probe == null ? "NONE" : probe.ProcessName + "\t" + probe.Title);
                return;
            }
            if (args.Any(a => string.Equals(a, "--background-probe", StringComparison.OrdinalIgnoreCase)))
            {
                Config config = Config.Load(ConfigPath);
                Console.WriteLine(BackgroundActivityMonitor.Probe(config));
                return;
            }
            if (args.Any(a => string.Equals(a, "--visible-window-probe", StringComparison.OrdinalIgnoreCase)))
            {
                Config config = Config.Load(ConfigPath);
                Console.WriteLine(VisibleWindowMonitor.Probe(config));
                return;
            }
            if (args.Any(a => string.Equals(a, "--media-session-probe", StringComparison.OrdinalIgnoreCase)))
            {
                Console.WriteLine(MediaSessionReader.Probe());
                return;
            }
            if (args.Any(a => string.Equals(a, "--media-enrichment-probe", StringComparison.OrdinalIgnoreCase)))
            {
                ForegroundInfo enriched = MediaSessionReader.Enrich(new ForegroundInfo(new IntPtr(1), "哔哩哔哩", "哔哩哔哩客户端"));
                Console.WriteLine(enriched.Title);
                return;
            }
            if (args.Any(a => string.Equals(a, "--classification-probe", StringComparison.OrdinalIgnoreCase)))
            {
                TagClassifier probeClassifier = TagClassifier.Load(TagsPath);
                ActivityLabel learning = probeClassifier.Classify("Bilibili", "哔哩哔哩", "【官方中英】吴恩达机器学习课程 附课件代码及实战项目");
                ActivityLabel drama = probeClassifier.Classify("Bilibili", "哔哩哔哩", "美剧《幸运女神》全7集 蓝光超清未删减reaction");
                ActivityLabel market = probeClassifier.Classify("Google Chrome", "chrome", "BTC/USDT 行情 — OKX");
                ActivityLabel notes = probeClassifier.Classify("Obsidian", "Obsidian", "链表 - 计算机基础 - Obsidian 1.13.7");
                ActivityLabel coding = probeClassifier.Classify("Visual Studio Code", "Code", "DashboardV2.cs - LBC-Timer - Visual Studio Code");
                Console.WriteLine("learning=" + learning.Category + "|" + learning.Activity);
                Console.WriteLine("drama=" + drama.Category + "|" + drama.Activity);
                Console.WriteLine("market=" + market.Category + "|" + market.Activity);
                Console.WriteLine("notes=" + notes.Category + "|" + notes.Activity);
                Console.WriteLine("coding=" + coding.Category + "|" + coding.Activity);
                return;
            }
            if (args.Any(a => string.Equals(a, "--ignore-probe", StringComparison.OrdinalIgnoreCase)))
            {
                Config ignoreConfig = Config.Load(ConfigPath);
                foreach (string[] sample in new[] { new[] { "LBC Timer", "LBC Timer · 柳比歇夫时间账本" }, new[] { "LPMScreenCapture", "PCMScreenCaptureWnd" }, new[] { "LPMPopWindow", "PCMPopWnd" }, new[] { "Obsidian", "链表 - 计算机基础" } })
                    Console.WriteLine(sample[0] + "|" + sample[1] + " ignored=" + ignoreConfig.IsIgnored(sample[0], sample[1]));
                return;
            }
            if (args.Any(a => string.Equals(a, "--data-quality-probe", StringComparison.OrdinalIgnoreCase)))
            {
                List<ActivityRow> qualityRows = ActivityReader.Read(DateTime.Today, true);
                int noise = qualityRows.Count(row => AppClassifier.IsSystemNoise(row.Process, row.Title)); int invalid = qualityRows.Count(row => row.End <= row.Start);
                int foregroundOverlaps = 0; ActivityRow previous = null; foreach (ActivityRow row in qualityRows.Where(row => !row.IsBackground).OrderBy(row => row.Start)) { if (previous != null && row.Start < previous.End) foregroundOverlaps++; if (previous == null || row.End > previous.End) previous = row; }
                Console.WriteLine("rows=" + qualityRows.Count + " noise=" + noise + " invalid=" + invalid + " foreground_overlaps=" + foregroundOverlaps);
                return;
            }
            if (args.Any(a => string.Equals(a, "--recorder-health-probe", StringComparison.OrdinalIgnoreCase)))
            {
                DateTime now = DateTime.Now;
                var healthy = new RecorderHealthSnapshot(1, now, "recording", true);
                var blind = new RecorderHealthSnapshot(1, now, "no-foreground", false);
                var stale = new RecorderHealthSnapshot(1, now.AddMinutes(-1), "recording", true);
                Console.WriteLine("healthy=" + RecorderHealth.ShouldTakeOver(healthy, true, now, 2));
                Console.WriteLine("blind=" + RecorderHealth.ShouldTakeOver(blind, true, now, 2));
                Console.WriteLine("stale=" + RecorderHealth.ShouldTakeOver(stale, false, now, 2));
                return;
            }
            if (args.Any(a => string.Equals(a, "--gap-probe", StringComparison.OrdinalIgnoreCase)))
            {
                DateTime before = DateTime.Today.AddHours(10); DateTime after = before.AddMinutes(1); DateTime cutoff;
                bool gap = RecorderContext.TryGetGapCutoff(before, after, 2, out cutoff); Console.WriteLine("gap=" + gap + " cutoff=" + cutoff.ToString("HH:mm:ss")); return;
            }
            if (args.Any(a => string.Equals(a, "--hour-distribution-probe", StringComparison.OrdinalIgnoreCase)))
            {
                DateTime start = DateTime.Today.AddHours(10).AddMinutes(50);
                double[] distribution = AnalysisDashboard.BuildHourDistribution(new[] { new ActivityRow(start, start.AddMinutes(30), "测试", "test", "跨整点", "学习", "测试", "", false) });
                Console.WriteLine("10=" + distribution[10].ToString("0") + " 11=" + distribution[11].ToString("0")); return;
            }
            if (args.Any(a => string.Equals(a, "--trend-filter-probe", StringComparison.OrdinalIgnoreCase)))
            {
                DateTime start = DateTime.Today.AddDays(-1); var trendRows = new[] { new ActivityRow(start.AddHours(9), start.AddHours(11), "测试", "test", "课程", "学习", "课程", "", false), new ActivityRow(start.AddHours(12), start.AddHours(13), "测试", "test", "视频", "娱乐", "视频", "", false), new ActivityRow(start.AddDays(1).AddHours(9), start.AddDays(1).AddHours(12), "测试", "test", "课程", "学习", "课程", "", false) };
                double[] all = AnalysisDashboard.BuildDailyTrend(trendRows, start, start.AddDays(2), null); double[] learning = AnalysisDashboard.BuildDailyTrend(trendRows, start, start.AddDays(2), "学习");
                Console.WriteLine("all=" + string.Join(",", all.Select(value => value.ToString("0"))) + " learning=" + string.Join(",", learning.Select(value => value.ToString("0"))) + " axis=" + AnalysisDashboard.BuildTrendAxisMaximum(new[] { 7.1D }).ToString("0")); return;
            }
            if (args.Any(a => string.Equals(a, "--pending-journal-probe", StringComparison.OrdinalIgnoreCase)))
            {
                Console.WriteLine(ActivityStore.PendingJournalProbe()); return;
            }
            if (args.Any(a => string.Equals(a, "--sleep-probe", StringComparison.OrdinalIgnoreCase)))
            {
                Config sleepConfig = Config.Load(ConfigPath);
                RecordingState.SetMode("auto");
                Console.WriteLine("02:00 auto=" + RecordingState.GetDecision(DateTime.Today.AddHours(2), sleepConfig).ShouldRecord);
                Console.WriteLine("09:00 auto=" + RecordingState.GetDecision(DateTime.Today.AddHours(9), sleepConfig).ShouldRecord);
                RecordingState.SetMode("forced");
                Console.WriteLine("02:00 forced=" + RecordingState.GetDecision(DateTime.Today.AddHours(2), sleepConfig).ShouldRecord);
                RecordingState.SetMode("paused");
                Console.WriteLine("09:00 paused=" + RecordingState.GetDecision(DateTime.Today.AddHours(9), sleepConfig).ShouldRecord);
                RecordingState.SetMode("auto");
                return;
            }
            if (args.Any(a => string.Equals(a, "--week-aggregation-probe", StringComparison.OrdinalIgnoreCase)))
            {
                DateTime hour = DateTime.Today.AddHours(10);
                var probeRows = new List<ActivityRow>
                {
                    new ActivityRow(hour, hour.AddMinutes(10), "Bilibili", "msedge", "机器学习课程", "学习", "机器学习", "测试片段 1", false),
                    new ActivityRow(hour.AddMinutes(25), hour.AddMinutes(35), "Bilibili", "chrome", "机器学习课程", "学习", "机器学习", "测试片段 2", false),
                    new ActivityRow(hour.AddMinutes(12), hour.AddMinutes(16).AddSeconds(59), "邮件", "outlook", "收件箱", "沟通", "处理邮件", "不足五分钟", false)
                };
                List<TimelineItem> items = TimelineCanvas.BuildWeekItems(probeRows);
                Console.WriteLine("valid_count=" + items.Count);
                foreach (TimelineItem item in items) Console.WriteLine(item.Category + "|" + item.Activity + "|" + item.App + "|" + (int)item.Duration.TotalMinutes + "分钟|片段=" + item.Sources.Count);
                return;
            }
            if (args.Any(a => string.Equals(a, "--category-toggle-probe", StringComparison.OrdinalIgnoreCase)))
            {
                CategoryChangedEventArgs selected = CategoryTabs.ResolveSelection(null, false, "学习");
                CategoryChangedEventArgs cleared = CategoryTabs.ResolveSelection(selected.Category, selected.IsActive, "学习");
                CategoryChangedEventArgs all = CategoryTabs.ResolveSelection(null, false, null);
                CategoryChangedEventArgs allCleared = CategoryTabs.ResolveSelection(all.Category, all.IsActive, null);
                Console.WriteLine("select_active=" + selected.IsActive + " select_category=" + (selected.Category == "学习"));
                Console.WriteLine("clear_active=" + cleared.IsActive + " clear_empty=" + (cleared.Category == null));
                Console.WriteLine("all_active=" + all.IsActive + " all_empty=" + (all.Category == null));
                Console.WriteLine("all_clear_active=" + allCleared.IsActive + " all_clear_empty=" + (allCleared.Category == null));
                return;
            }
            if (args.Any(a => string.Equals(a, "--rolling-week-probe", StringComparison.OrdinalIgnoreCase)))
            {
                DateTime end = new DateTime(2026, 8, 24); DateTime start = DashboardForm.RollingWeekStart(end);
                Console.WriteLine("start=" + start.ToString("yyyy-MM-dd") + " end=" + end.ToString("yyyy-MM-dd") + " days=" + (end - start).Days + " today_index=" + (end - start).Days);
                return;
            }
            if (args.Any(a => string.Equals(a, "--session-bridge-probe", StringComparison.OrdinalIgnoreCase)))
            {
                DateTime start = DateTime.Today.AddHours(10); Func<DateTime, DateTime, string, TimelineItem> item = (from, to, task) => TimelineItem.FromRow(new ActivityRow(from, to, "Obsidian", "Obsidian", task, "学习", task, "测试", false));
                var fragments = new[]
                {
                    item(start, start.AddMinutes(24), "整理笔记：线索二叉树"),
                    item(start.AddMinutes(24), start.AddMinutes(25).AddSeconds(30), "临时页面"),
                    item(start.AddMinutes(25).AddSeconds(30), start.AddMinutes(32).AddSeconds(30), "整理笔记：线索二叉树"),
                    item(start.AddMinutes(32).AddSeconds(30), start.AddMinutes(34).AddSeconds(31), "较长中断"),
                    item(start.AddMinutes(34).AddSeconds(31), start.AddMinutes(45).AddSeconds(31), "整理笔记：线索二叉树")
                };
                List<TimelineItem> sessions = TimelineCanvas.BridgeBriefInterruptions(fragments, TimelineCanvas.BriefInterruptionWindow); TimelineItem first = sessions[0]; TimelineItem last = sessions[sessions.Count - 1];
                Console.WriteLine("items=" + sessions.Count); Console.WriteLine("first_minutes=" + (int)first.Duration.TotalMinutes + " gaps=" + first.BridgedGaps.Count + " gap_seconds=" + (int)first.BridgedGaps.Sum(gap => (gap.End - gap.Start).TotalSeconds)); Console.WriteLine("last_minutes=" + (int)last.Duration.TotalMinutes);
                return;
            }
            if (args.Any(a => string.Equals(a, "--timeline-follow-probe", StringComparison.OrdinalIgnoreCase)))
            {
                const int pixelsPerHour = 172; const int viewport = 600; int maximum = pixelsPerHour * 24 + viewport / 2 - viewport;
                foreach (DateTime moment in new[] { DateTime.Today.AddHours(8), DateTime.Today.AddHours(17).AddMinutes(30), DateTime.Today.AddHours(23).AddMinutes(50) })
                {
                    int offset = TimelineCanvas.CalculateCenteredOffset(moment, pixelsPerHour, viewport, maximum);
                    int lineInViewport = (int)Math.Round(moment.TimeOfDay.TotalHours * pixelsPerHour) - offset;
                    Console.WriteLine(moment.ToString("HH:mm") + " offset=" + offset + " line_y=" + lineInViewport + " center=" + (viewport / 2));
                }
                return;
            }
            if (args.Any(a => string.Equals(a, "--timeline-zoom-probe", StringComparison.OrdinalIgnoreCase)))
            {
                int initial = 172; int zoomedIn = TimelineCanvas.CalculateZoomHourHeight(initial, 120); int zoomedOut = TimelineCanvas.CalculateZoomHourHeight(zoomedIn, -120);
                Console.WriteLine("initial=" + initial + " zoom_in=" + zoomedIn + " zoom_out=" + zoomedOut); return;
            }
            if (args.Any(a => string.Equals(a, "--switch-density-probe", StringComparison.OrdinalIgnoreCase)))
            {
                DateTime start = DateTime.Today.AddHours(9); Func<DateTime, DateTime, string, ActivityRow> row = (from, to, task) => new ActivityRow(from, to, "测试", "test", task, "学习", task, "", false);
                var brief = new[] { row(start, start.AddMinutes(30), "课程"), row(start.AddMinutes(30), start.AddMinutes(30).AddSeconds(40), "后台结果"), row(start.AddMinutes(30).AddSeconds(40), start.AddMinutes(50), "课程") };
                var longBreak = new[] { row(start, start.AddMinutes(30), "课程"), row(start.AddMinutes(30), start.AddMinutes(32).AddSeconds(1), "后台结果"), row(start.AddMinutes(32).AddSeconds(1), start.AddMinutes(50), "课程") };
                Console.WriteLine("brief_interrupt_switches=" + AnalysisDashboard.CountMeaningfulSwitches(brief)); Console.WriteLine("long_interrupt_switches=" + AnalysisDashboard.CountMeaningfulSwitches(longBreak)); return;
            }
            if (args.Any(a => string.Equals(a, "--ai-parser-probe", StringComparison.OrdinalIgnoreCase)))
            {
                string sample = "{\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"第一条建议\"},{\"type\":\"output_text\",\"text\":\"第二条建议\"}]}]}";
                Console.WriteLine(AiImprovementService.ExtractTextFromJson(sample).Replace("\r\n", "|")); return;
            }
            if (args.Any(a => string.Equals(a, "--markdown-render-probe", StringComparison.OrdinalIgnoreCase)))
            {
                Console.WriteLine(ImprovementPanel.ProbeMarkdownRendering()); return;
            }
            if (args.Any(a => string.Equals(a, "--date-rollover-probe", StringComparison.OrdinalIgnoreCase)))
            {
                DateTime oldDay = new DateTime(2026, 8, 23); DateTime newDay = oldDay.AddDays(1);
                Console.WriteLine("follow=" + DashboardForm.ResolveRefreshDate(oldDay, true, newDay).ToString("yyyy-MM-dd"));
                Console.WriteLine("history=" + DashboardForm.ResolveRefreshDate(oldDay, false, newDay).ToString("yyyy-MM-dd"));
                return;
            }
            if (args.Any(a => string.Equals(a, "--focus-baseline-probe", StringComparison.OrdinalIgnoreCase)))
            {
                StudyBaseline baseline = StudyBaseline.Calculate(16); FocusPlan plan = baseline.Recommend();
                Console.WriteLine("days=" + baseline.Days + " blocks=" + baseline.EligibleBlocks + " median=" + Math.Round(baseline.MedianSpanMinutes) + " p75=" + Math.Round(baseline.UpperQuartileSpanMinutes));
                Console.WriteLine("plan=" + plan.FocusMinutes + "+" + plan.ShortBreakMinutes + " long=" + plan.LongBreakMinutes + " every=" + plan.LongBreakEvery);
                return;
            }
            if (args.Any(a => string.Equals(a, "--focus-logic-probe", StringComparison.OrdinalIgnoreCase)))
            {
                Console.WriteLine(FocusTimerService.ProbeTransitions());
                return;
            }
            if (args.Any(a => string.Equals(a, "--focus-persistence-probe", StringComparison.OrdinalIgnoreCase)))
            {
                Console.WriteLine(FocusTimerService.ProbePersistence());
                return;
            }
            if (args.Any(a => string.Equals(a, "--focus-adaptation-probe", StringComparison.OrdinalIgnoreCase)))
            {
                Console.WriteLine(FocusTimerService.ProbeAdaptation());
                return;
            }
            if (args.Any(a => string.Equals(a, "--focus-auto-apply-probe", StringComparison.OrdinalIgnoreCase)))
            {
                Console.WriteLine(FocusTimerService.ProbeAutomaticAdaptationPersistence());
                return;
            }
            if (args.Any(a => string.Equals(a, "--navigation-focus-probe", StringComparison.OrdinalIgnoreCase)))
            {
                using (var form = new DashboardForm())
                {
                    form.Show(); Application.DoEvents(); form.PrepareFocusPreview(); Application.DoEvents();
                    Console.WriteLine(form.FocusNavigationProbe()); form.Close();
                }
                return;
            }
            int stateIndex = Array.FindIndex(args, a => string.Equals(a, "--set-recording", StringComparison.OrdinalIgnoreCase));
            if (stateIndex >= 0 && stateIndex + 1 < args.Length)
            {
                RecordingState.SetMode(args[stateIndex + 1]);
                return;
            }
            int previewIndex = Array.FindIndex(args, a => string.Equals(a, "--render-preview", StringComparison.OrdinalIgnoreCase));
            if (previewIndex >= 0 && previewIndex + 1 < args.Length)
            {
                try
                {
                    string previewPath = Path.GetFullPath(args[previewIndex + 1]);
                    using (var form = new DashboardForm())
                    {
                        form.Show(); form.Refresh(); Application.DoEvents();
                        string previewMode = previewIndex + 2 < args.Length ? args[previewIndex + 2].ToLowerInvariant() : "week";
                        bool detailPreview = previewMode == "detail";
                        bool focusPreview = previewMode.StartsWith("focus", StringComparison.OrdinalIgnoreCase); bool analysisPreview = previewMode.StartsWith("analysis", StringComparison.OrdinalIgnoreCase); bool improvementPreview = previewMode.StartsWith("improvement", StringComparison.OrdinalIgnoreCase);
                        if (previewMode.Contains("compact")) form.Size = form.MinimumSize;
                        else if (previewMode.Contains("fullscreen")) form.Size = new Size(2560, 1528);
                        else if (previewMode.Contains("wide")) form.Size = new Size(1920, 1080);
                        TimelineMode mode = previewMode.Contains("day") ? TimelineMode.Day : previewMode.Contains("month") ? TimelineMode.Month : TimelineMode.Week;
                        if (focusPreview) form.PrepareFocusPreview(); else if (improvementPreview) form.PrepareImprovementPreview(mode); else form.PreparePreview(mode, analysisPreview, detailPreview);
                        if (previewMode.Contains("trendlearning")) form.PrepareAnalysisTrendPreview("学习"); else if (previewMode.Contains("learning")) form.PrepareCategoryPreview("学习");
                        Thread.Sleep(800); Application.DoEvents(); Thread.Sleep(250); Application.DoEvents();
                        using (var bitmap = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height)); bitmap.Save(previewPath, ImageFormat.Png); }
                        form.Close();
                    }
                }
                catch (Exception error) { File.WriteAllText(Path.Combine(ProjectDirectory, "preview-error.txt"), error.ToString()); }
                return;
            }
            bool background = args.Any(a => string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase));
            if (background)
            {
                bool created;
                using (var mutex = new Mutex(true, "Local\\LbcTimer.ForegroundRecorder", out created))
                {
                    if (!created) return;
                    Application.Run(new RecorderContext());
                }
                return;
            }
            EnsureRecorderRunning();
            Application.Run(new DashboardForm());
        }

        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();

        internal static bool EnsureRecorderRunning()
        {
            try
            {
                bool created;
                using (var probe = new Mutex(true, "Local\\LbcTimer.ForegroundRecorder", out created))
                {
                    if (!created)
                    {
                        RecorderHealthSnapshot health = RecorderHealth.Read();
                        if (health != null && health.Status == "starting")
                        {
                            Thread.Sleep(400);
                            health = RecorderHealth.Read();
                        }
                        bool localCanSeeForeground = NativeWindowReader.Read(120) != null;
                        if (!RecorderHealth.ShouldTakeOver(health, localCanSeeForeground, DateTime.Now, Config.Load(ConfigPath).SampleSeconds)) return true;
                        if (!RequestRecorderExit()) return false;
                    }
                }
                Process recorder = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--background") { UseShellExecute = false, CreateNoWindow = true });
                DateTime deadline = DateTime.Now.AddSeconds(4);
                while (DateTime.Now < deadline)
                {
                    Thread.Sleep(100);
                    RecorderHealthSnapshot health = RecorderHealth.Read();
                    if (health != null && health.ProcessId == recorder.Id && health.IsFresh(DateTime.Now, 10)) return true;
                    if (recorder.HasExited) break;
                }
                AppLog.Error("Ensure recorder", new InvalidOperationException("Recorder did not publish a fresh health heartbeat after launch."));
                return false;
            }
            catch (Exception error) { AppLog.Error("Ensure recorder", error); return false; }
        }

        private static bool RequestRecorderExit()
        {
            try
            {
                using (var stopped = new EventWaitHandle(false, EventResetMode.ManualReset, RecorderStoppedEventName))
                using (var request = new EventWaitHandle(false, EventResetMode.AutoReset, RecorderExitEventName))
                {
                    stopped.Reset();
                    request.Set();
                    if (stopped.WaitOne(5000)) return true;
                }
                AppLog.Error("Replace unhealthy recorder", new TimeoutException("The existing recorder did not stop after a safe-exit request."));
            }
            catch (Exception error) { AppLog.Error("Replace unhealthy recorder", error); }
            return false;
        }
    }

    internal sealed class RecorderHealthSnapshot
    {
        internal readonly int ProcessId;
        internal readonly DateTime Updated;
        internal readonly string Status;
        internal readonly bool HasForeground;
        internal RecorderHealthSnapshot(int processId, DateTime updated, string status, bool hasForeground) { ProcessId = processId; Updated = updated; Status = status ?? "unknown"; HasForeground = hasForeground; }
        internal bool IsFresh(DateTime now, int maximumAgeSeconds) { return Updated <= now.AddSeconds(2) && Updated >= now.AddSeconds(-Math.Max(1, maximumAgeSeconds)); }
    }

    internal static class RecorderHealth
    {
        private static readonly object sync = new object();

        internal static void Write(string status, bool hasForeground)
        {
            try
            {
                Directory.CreateDirectory(Program.DataDirectory);
                string temporary = Program.RecorderHealthPath + "." + Process.GetCurrentProcess().Id + ".tmp";
                string text = "version=1\r\npid=" + Process.GetCurrentProcess().Id + "\r\nupdated=" + DateTime.Now.ToString("o") + "\r\nstatus=" + (status ?? "unknown") + "\r\nhas_foreground=" + (hasForeground ? "1" : "0") + "\r\n";
                lock (sync)
                {
                    File.WriteAllText(temporary, text, new UTF8Encoding(false));
                    if (File.Exists(Program.RecorderHealthPath)) File.Replace(temporary, Program.RecorderHealthPath, null);
                    else File.Move(temporary, Program.RecorderHealthPath);
                }
            }
            catch { }
        }

        internal static RecorderHealthSnapshot Read()
        {
            try
            {
                if (!File.Exists(Program.RecorderHealthPath)) return null;
                int processId = 0; DateTime updated = DateTime.MinValue; string status = "unknown"; bool hasForeground = false;
                foreach (string line in File.ReadAllLines(Program.RecorderHealthPath))
                {
                    int split = line.IndexOf('='); if (split <= 0) continue;
                    string key = line.Substring(0, split).Trim(); string value = line.Substring(split + 1).Trim();
                    if (key == "pid") int.TryParse(value, out processId);
                    else if (key == "updated") DateTime.TryParse(value, null, DateTimeStyles.RoundtripKind, out updated);
                    else if (key == "status") status = value;
                    else if (key == "has_foreground") hasForeground = value == "1";
                }
                return processId > 0 && updated != DateTime.MinValue ? new RecorderHealthSnapshot(processId, updated, status, hasForeground) : null;
            }
            catch { return null; }
        }

        internal static bool ShouldTakeOver(RecorderHealthSnapshot health, bool localCanSeeForeground, DateTime now, int sampleSeconds)
        {
            if (health == null || !health.IsFresh(now, Math.Max(10, sampleSeconds * 5)) || health.Status == "stopped") return true;
            return localCanSeeForeground && health.Status == "no-foreground" && !health.HasForeground;
        }

        internal static bool IsResponsive(DateTime now, int sampleSeconds)
        {
            RecorderHealthSnapshot health = Read();
            return health != null && health.Status != "stopped" && health.IsFresh(now, Math.Max(10, sampleSeconds * 5));
        }
    }

    internal static class AppLog
    {
        private static readonly object sync = new object();
        internal static void Error(string context, Exception error)
        {
            try
            {
                Directory.CreateDirectory(Program.DataDirectory); string message = DateTime.Now.ToString("o") + "\t" + context + "\t" + (error == null ? "Unknown error" : error.GetBaseException().ToString()) + Environment.NewLine;
                lock (sync)
                {
                    if (File.Exists(Program.ErrorLogPath) && new FileInfo(Program.ErrorLogPath).Length > 1024 * 1024) { string old = Program.ErrorLogPath + ".old"; if (File.Exists(old)) File.Delete(old); File.Move(Program.ErrorLogPath, old); }
                    File.AppendAllText(Program.ErrorLogPath, message, new UTF8Encoding(false));
                }
            }
            catch { }
        }
    }

    internal sealed class RecorderContext : ApplicationContext
    {
        private readonly Config config;
        private readonly TagClassifier classifier;
        private readonly BackgroundActivityMonitor backgroundMonitor;
        private readonly VisibleWindowMonitor visibleWindowMonitor;
        private readonly NotifyIcon tray;
        private readonly System.Windows.Forms.Timer timer;
        private readonly EventWaitHandle exitRequest;
        private readonly EventWaitHandle restartRequest;
        private readonly EventWaitHandle recorderStopped;
        private Activity current;
        private DateTime checkpointAt;
        private DateTime lastSampleAt = DateTime.MinValue;
        private bool exiting;

        internal RecorderContext()
        {
            Directory.CreateDirectory(Program.DataDirectory);
            config = Config.Load(Program.ConfigPath);
            classifier = TagClassifier.Load(Program.TagsPath);
            backgroundMonitor = new BackgroundActivityMonitor(config);
            visibleWindowMonitor = new VisibleWindowMonitor(config, classifier);
            exitRequest = new EventWaitHandle(false, EventResetMode.AutoReset, Program.RecorderExitEventName);
            restartRequest = new EventWaitHandle(false, EventResetMode.AutoReset, Program.RecorderRestartEventName);
            recorderStopped = new EventWaitHandle(false, EventResetMode.ManualReset, Program.RecorderStoppedEventName);
            recorderStopped.Reset();
            RecorderHealth.Write("starting", false);
            var menu = new ContextMenuStrip();
            menu.Items.Add("打开本周时间账本", null, delegate { OpenDashboard(); });
            menu.Items.Add("打开数据目录", null, delegate { OpenDataDirectory(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出记录器", null, delegate { ExitRecorder(); });
            tray = new NotifyIcon
            {
                Icon = AppIcon.Load(),
                Text = "LBC Timer · 正在记录前台、可见窗口与后台计算",
                Visible = true,
                ContextMenuStrip = menu
            };
            tray.DoubleClick += delegate { OpenDashboard(); };
            timer = new System.Windows.Forms.Timer { Interval = config.SampleSeconds * 1000 };
            timer.Tick += delegate
            {
                if (restartRequest.WaitOne(0)) { ExitRecorder(true); return; }
                if (exitRequest.WaitOne(0)) { ExitRecorder(); return; }
                try { Sample(); } catch (Exception error) { RecorderHealth.Write("error", false); AppLog.Error("Recorder sample", error); }
            };
            checkpointAt = DateTime.Now.AddSeconds(config.CheckpointSeconds);
            timer.Start();
            Sample();
        }

        private void Sample()
        {
            DateTime now = DateTime.Now;
            RecorderHealth.Write("sampling", false);
            ActivityStore.FlushPending();
            CheckFocusTimer();
            DateTime cutoff; if (TryGetGapCutoff(lastSampleAt, now, config.SampleSeconds, out cutoff))
            {
                FinishCurrent(cutoff); backgroundMonitor.Finish(cutoff); visibleWindowMonitor.Finish(cutoff);
            }
            lastSampleAt = now;
            RecordingDecision decision = RecordingState.GetDecision(now, config);
            if (!decision.ShouldRecord)
            {
                FinishCurrent(now);
                backgroundMonitor.Finish(now);
                visibleWindowMonitor.Finish(now);
                tray.Text = decision.IsSleep ? "LBC Timer · 睡眠时段暂停（可手动恢复）" : "LBC Timer · 已手动暂停";
                RecorderHealth.Write(decision.IsSleep ? "sleep" : "paused", false);
                return;
            }
            tray.Text = decision.IsSleepOverride ? "LBC Timer · 睡眠时段已手动恢复" : "LBC Timer · 正在记录前台、可见窗口与后台计算";
            TimeSpan idle = NativeWindowReader.GetIdleTime(); DateTime inactiveAt = idle.TotalMinutes >= config.IdleMinutes ? now - idle : now;
            ForegroundInfo info = NativeWindowReader.Read(config.IdleMinutes);
            if (info == null)
            {
                RecorderHealth.Write("no-foreground", false);
                backgroundMonitor.Finish(inactiveAt);
                visibleWindowMonitor.Finish(inactiveAt);
                FinishCurrent(inactiveAt);
                return;
            }
            RecorderHealth.Write("recording", true);
            backgroundMonitor.Sample(now, info.ProcessName);
            visibleWindowMonitor.Sample(now, info);
            if (config.IsIgnored(info.ProcessName, info.Title))
            {
                FinishCurrent(now);
                return;
            }
            string app = AppClassifier.DisplayName(info.ProcessName, info.Title);
            ActivityLabel label = classifier.Classify(app, info.ProcessName, info.Title);
            if (current == null)
            {
                current = new Activity(now, app, info.ProcessName, info.Title, label.Category, label.Activity);
                checkpointAt = now.AddSeconds(config.CheckpointSeconds);
            }
            else if (!current.SameAs(app, info.ProcessName, info.Title))
            {
                FinishCurrent(now);
                current = new Activity(now, app, info.ProcessName, info.Title, label.Category, label.Activity);
                checkpointAt = now.AddSeconds(config.CheckpointSeconds);
            }
            else if (now >= checkpointAt)
            {
                ActivityStore.WriteForeground(current.Start, now, current);
                current.Start = now;
                checkpointAt = now.AddSeconds(config.CheckpointSeconds);
            }
        }

        private void CheckFocusTimer()
        {
            try
            {
                FocusTimerNotice notice = FocusTimerService.ClaimNotice();
                if (notice == null) return;
                tray.ShowBalloonTip(6000, "LBC Timer · 专注节奏", notice.Text, ToolTipIcon.Info);
            }
            catch (Exception error) { AppLog.Error("Focus timer background", error); }
        }

        internal static bool TryGetGapCutoff(DateTime previous, DateTime current, int sampleSeconds, out DateTime cutoff)
        {
            cutoff = previous == DateTime.MinValue ? current : previous.AddSeconds(sampleSeconds);
            return previous != DateTime.MinValue && (current - previous).TotalSeconds > Math.Max(10, sampleSeconds * 4);
        }

        private void FinishCurrent(DateTime end)
        {
            if (current == null) return;
            ActivityStore.WriteForeground(current.Start, end, current);
            current = null;
        }

        private static void OpenDashboard()
        {
            try { Process.Start(new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = true }); } catch { }
        }

        private static void OpenDataDirectory()
        {
            Directory.CreateDirectory(Program.DataDirectory);
            try { Process.Start("explorer.exe", Program.DataDirectory); } catch { }
        }

        private void ExitRecorder() { ExitRecorder(false); }

        private void ExitRecorder(bool restartAfterUpgrade)
        {
            if (exiting) return;
            exiting = true;
            timer.Stop();
            try
            {
                FinishCurrent(DateTime.Now);
                backgroundMonitor.Finish(DateTime.Now);
                visibleWindowMonitor.Finish(DateTime.Now);
                ActivityStore.FlushPending();
            }
            catch (Exception error) { AppLog.Error("Recorder exit", error); }
            finally
            {
                if (restartAfterUpgrade) LaunchRestartHelper();
                RecorderHealth.Write("stopped", false);
                tray.Visible = false;
                tray.Dispose();
                recorderStopped.Set();
                exitRequest.Dispose();
                restartRequest.Dispose();
                recorderStopped.Dispose();
                ExitThread();
            }
        }

        private static void LaunchRestartHelper()
        {
            try
            {
                if (!File.Exists(Program.RecorderRestartHelperPath) || !File.Exists(Program.RecorderRestartRequestPath)) throw new FileNotFoundException("Recorder restart helper or request was not found.");
                string requested = File.ReadAllLines(Program.RecorderRestartRequestPath).FirstOrDefault(line => line.StartsWith("requested=", StringComparison.OrdinalIgnoreCase));
                string token = requested == null ? "" : requested.Substring(requested.IndexOf('=') + 1).Trim();
                if (token.Length == 0) throw new InvalidDataException("Recorder restart request did not contain a token.");
                string arguments = "-NoLogo -NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File " + Quote(Program.RecorderRestartHelperPath) + " -RequestPath " + Quote(Program.RecorderRestartRequestPath) + " -ExecutablePath " + Quote(Application.ExecutablePath) + " -Token " + Quote(token);
                Process.Start(new ProcessStartInfo("powershell.exe", arguments) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
            }
            catch (Exception error) { AppLog.Error("Launch recorder restart helper", error); }
        }

        private static string Quote(string value) { return "\"" + (value ?? "").Replace("\"", "\"\"") + "\""; }
    }

    internal static class ActivityStore
    {
        private sealed class PendingWrite
        {
            internal readonly DateTime Start; internal readonly DateTime End; internal readonly bool Background;
            internal readonly string App; internal readonly string Process; internal readonly string Title; internal readonly string Category; internal readonly string Activity; internal readonly string Evidence;
            internal PendingWrite(DateTime start, DateTime end, bool background, string app, string process, string title, string category, string activity, string evidence) { Start = start; End = end; Background = background; App = app; Process = process; Title = title; Category = category; Activity = activity; Evidence = evidence; }
        }
        private static readonly object WriteGate = new object();
        private static readonly Queue<PendingWrite> Pending = new Queue<PendingWrite>();
        private static bool pendingLoaded;
        private static bool suppressWriteErrors;

        internal static void WriteForeground(DateTime start, DateTime end, Activity activity)
        {
            WriteSplit(start, end, false, activity.App, activity.Process, activity.Title, activity.Category, activity.ActivityName, "前台窗口获得焦点");
        }

        internal static void WriteBackground(DateTime start, DateTime end, string app, string process, string signal)
        {
            WriteSplit(start, end, true, app, process, "", "并行任务", app + " 后台运行", signal);
        }

        internal static void WriteVisibleWindow(DateTime start, DateTime end, string app, string process, string title, string category, string activity)
        {
            WriteSplit(start, end, true, app, process, title, category, activity, "桌面可见窗口；窗口未最小化；仅表示窗口存在，不代表持续播放或交互。");
        }

        private static void WriteSplit(DateTime start, DateTime end, bool background, string app, string process, string title, string category, string activity, string evidence)
        {
            if (end <= start || (end - start).TotalMilliseconds < 500) return;
            DateTime cursor = start;
            while (cursor.Date < end.Date)
            {
                WriteOrQueue(cursor, cursor.Date.AddDays(1), background, app, process, title, category, activity, evidence);
                cursor = cursor.Date.AddDays(1);
            }
            WriteOrQueue(cursor, end, background, app, process, title, category, activity, evidence);
        }

        internal static void FlushPending()
        {
            lock (WriteGate)
            {
                LoadPendingUnsafe();
                bool changed = false;
                while (Pending.Count > 0 && TryAppend(Pending.Peek(), false)) { Pending.Dequeue(); changed = true; }
                if (changed) PersistPendingUnsafe();
            }
        }

        private static void WriteOrQueue(DateTime start, DateTime end, bool background, string app, string process, string title, string category, string activity, string evidence)
        {
            var write = new PendingWrite(start, end, background, app, process, title, category, activity, evidence);
            lock (WriteGate)
            {
                LoadPendingUnsafe();
                bool changed = false;
                while (Pending.Count > 0 && TryAppend(Pending.Peek(), false)) { Pending.Dequeue(); changed = true; }
                if (changed) PersistPendingUnsafe();
                if (!TryAppend(write, true))
                {
                    Pending.Enqueue(write);
                    PersistPendingUnsafe();
                }
            }
        }

        private static bool TryAppend(PendingWrite write, bool reportFailure)
        {
            try { Append(write.Start, write.End, write.Background, write.App, write.Process, write.Title, write.Category, write.Activity, write.Evidence); return true; }
            catch (Exception error) { if (reportFailure && !suppressWriteErrors) AppLog.Error("Queue activity write", error); return false; }
        }

        internal static string PendingJournalProbe()
        {
            DateTime start = new DateTime(2099, 12, 31, 12, 0, 0, DateTimeKind.Local); string target = Path.Combine(Program.DataDirectory, "2099-12-31.tsv");
            if (File.Exists(target) || File.Exists(Program.PendingWritesPath)) return "SKIPPED";
            bool previous = suppressWriteErrors; suppressWriteErrors = true;
            try
            {
                Directory.CreateDirectory(Program.DataDirectory);
                File.WriteAllText(target, "start\tend\tapp\tprocess\ttitle\tcategory\tactivity\tevidence" + Environment.NewLine, new UTF8Encoding(false));
                bool queued;
                using (new FileStream(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    WriteSplit(start, start.AddSeconds(2), false, "probe", "probe", "锁文件验收", "测试", "待写恢复", "验收数据");
                    queued = File.Exists(Program.PendingWritesPath);
                }
                FlushPending();
                bool recovered = File.ReadAllText(target, Encoding.UTF8).Contains(start.ToString("o")) && !File.Exists(Program.PendingWritesPath);
                return "queued=" + queued + " recovered=" + recovered;
            }
            finally
            {
                suppressWriteErrors = previous;
                if (File.Exists(target)) File.Delete(target);
            }
        }

        private static void LoadPendingUnsafe()
        {
            if (pendingLoaded) return;
            pendingLoaded = true;
            if (!File.Exists(Program.PendingWritesPath)) return;
            try
            {
                foreach (string line in File.ReadLines(Program.PendingWritesPath, Encoding.UTF8).Skip(1))
                {
                    string[] parts = line.Split('\t'); DateTime start; DateTime end;
                    if (parts.Length < 9 || !DateTime.TryParse(parts[0], null, DateTimeStyles.RoundtripKind, out start) || !DateTime.TryParse(parts[1], null, DateTimeStyles.RoundtripKind, out end) || end <= start) continue;
                    Pending.Enqueue(new PendingWrite(start, end, parts[2] == "1", parts[3], parts[4], parts[5], parts[6], parts[7], parts[8]));
                }
            }
            catch (Exception error) { AppLog.Error("Read pending activity writes", error); }
        }

        private static void PersistPendingUnsafe()
        {
            try
            {
                if (Pending.Count == 0)
                {
                    if (File.Exists(Program.PendingWritesPath)) File.Delete(Program.PendingWritesPath);
                    return;
                }
                Directory.CreateDirectory(Program.DataDirectory);
                string temporary = Program.PendingWritesPath + ".tmp";
                var lines = new List<string> { "start\tend\tbackground\tapp\tprocess\ttitle\tcategory\tactivity\tevidence" };
                foreach (PendingWrite write in Pending) lines.Add(string.Join("\t", new[] { write.Start.ToString("o"), write.End.ToString("o"), write.Background ? "1" : "0", Clean(write.App), Clean(write.Process), Clean(write.Title), Clean(write.Category), Clean(write.Activity), Clean(write.Evidence) }));
                File.WriteAllLines(temporary, lines, new UTF8Encoding(false));
                if (File.Exists(Program.PendingWritesPath)) File.Replace(temporary, Program.PendingWritesPath, Program.PendingWritesPath + ".bak", true); else File.Move(temporary, Program.PendingWritesPath);
            }
            catch (Exception error) { AppLog.Error("Persist pending activity writes", error); }
        }

        private static void Append(DateTime start, DateTime end, bool background, string app, string process, string title, string category, string activity, string evidence)
        {
            string prefix = background ? "background-" : "";
            string path = Path.Combine(Program.DataDirectory, prefix + start.ToString("yyyy-MM-dd") + ".tsv");
            const string header = "start\tend\tapp\tprocess\ttitle\tcategory\tactivity\tevidence";
            bool addHeader = !File.Exists(path);
            using (var writer = new StreamWriter(path, true, new UTF8Encoding(false)))
            {
                if (addHeader) writer.WriteLine(header);
                writer.WriteLine(string.Join("\t", new[] { start.ToString("o"), end.ToString("o"), Clean(app), Clean(process), Clean(title), Clean(category), Clean(activity), Clean(evidence) }));
            }
        }

        private static string Clean(string value) { return (value ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '); }
    }

    internal sealed class RecordingDecision
    {
        internal readonly bool ShouldRecord;
        internal readonly bool IsSleep;
        internal readonly bool IsSleepOverride;
        internal RecordingDecision(bool record, bool sleep, bool sleepOverride) { ShouldRecord = record; IsSleep = sleep; IsSleepOverride = sleepOverride; }
    }

    internal static class RecordingState
    {
        internal static string GetMode()
        {
            try
            {
                if (!File.Exists(Program.StatePath)) return "auto";
                string line = File.ReadAllLines(Program.StatePath, Encoding.UTF8).FirstOrDefault(value => value.StartsWith("mode="));
                return line == null ? "auto" : line.Substring(5).Trim().ToLowerInvariant();
            }
            catch { return "auto"; }
        }

        internal static void SetMode(string mode)
        {
            string normalized = (mode ?? "auto").ToLowerInvariant();
            if (normalized != "auto" && normalized != "paused" && normalized != "forced") normalized = "auto";
            Directory.CreateDirectory(Program.DataDirectory);
            File.WriteAllText(Program.StatePath, "mode=" + normalized + Environment.NewLine + "updated=" + DateTime.Now.ToString("o"), new UTF8Encoding(false));
        }

        internal static RecordingDecision GetDecision(DateTime now, Config config)
        {
            bool sleep = IsSleepTime(now, config.SleepStartHour, config.SleepEndHour);
            string mode = GetMode();
            if (mode == "paused") return new RecordingDecision(false, sleep, false);
            if (mode == "forced") return new RecordingDecision(true, sleep, sleep);
            return new RecordingDecision(!sleep, sleep, false);
        }

        internal static bool IsSleepTime(DateTime now, int startHour, int endHour)
        {
            if (startHour == endHour) return false;
            int hour = now.Hour;
            return startHour < endHour ? hour >= startHour && hour < endHour : hour >= startHour || hour < endHour;
        }
    }

    internal sealed class LegacyDashboardForm : Form
    {
        private static readonly Color Navy = Color.FromArgb(24, 58, 105);
        private static readonly Color Blue = Color.FromArgb(45, 111, 214);
        private static readonly Color Pale = Color.FromArgb(238, 245, 255);
        private static readonly Color TextMuted = Color.FromArgb(95, 112, 135);
        private DateTime weekStart;
        private DateTime selectedDate;
        private readonly Label weekLabel;
        private readonly Label focusValue;
        private readonly Label parallelValue;
        private readonly Label classifiedValue;
        private readonly WeekTimeline timeline;
        private readonly ListView details;

        internal LegacyDashboardForm()
        {
            Text = "LBC Timer · 柳比歇夫时间账本";
            Icon = AppIcon.Load();
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(980, 700);
            Size = new Size(1220, 860);
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Color.FromArgb(247, 250, 254);
            selectedDate = DateTime.Today;
            weekStart = StartOfWeek(selectedDate);

            var header = new Panel { Dock = DockStyle.Top, Height = 86, BackColor = Color.White, Padding = new Padding(28, 16, 28, 10) };
            var brand = new Label { Text = "时间账本", AutoSize = true, Font = new Font("Microsoft YaHei UI", 18F, FontStyle.Bold), ForeColor = Navy, Location = new Point(28, 13) };
            var sub = new Label { Text = "前台专注是主线 · 后台活跃是并行线 · 判断证据始终可追溯", AutoSize = true, ForeColor = TextMuted, Location = new Point(31, 51) };
            var prev = MakeButton("‹", 46); var today = MakeButton("回到本周", 88); var next = MakeButton("›", 46);
            weekLabel = new Label { TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold), ForeColor = Navy, Width = 190, Height = 36 };
            header.Controls.AddRange(new Control[] { brand, sub, prev, weekLabel, today, next });
            header.Resize += delegate
            {
                next.Location = new Point(header.ClientSize.Width - 28 - next.Width, 25);
                today.Location = new Point(next.Left - 8 - today.Width, 25);
                weekLabel.Location = new Point(today.Left - 8 - weekLabel.Width, 25);
                prev.Location = new Point(weekLabel.Left - 8 - prev.Width, 25);
            };
            prev.Click += delegate { weekStart = weekStart.AddDays(-7); selectedDate = weekStart; Reload(); };
            next.Click += delegate { weekStart = weekStart.AddDays(7); selectedDate = weekStart; Reload(); };
            today.Click += delegate { selectedDate = DateTime.Today; weekStart = StartOfWeek(selectedDate); Reload(); };

            var cards = new TableLayoutPanel { Dock = DockStyle.Top, Height = 96, BackColor = Color.FromArgb(247, 250, 254), Padding = new Padding(24, 12, 24, 10), ColumnCount = 3, RowCount = 1 };
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F)); cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F)); cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34F));
            focusValue = AddCard(cards, 0, "本周前台专注", Blue);
            parallelValue = AddCard(cards, 1, "本周并行记录", Color.FromArgb(80, 138, 194));
            classifiedValue = AddCard(cards, 2, "已归类占比", Color.FromArgb(25, 149, 126));

            timeline = new WeekTimeline { Dock = DockStyle.Top, Height = 410, Margin = new Padding(24), BackColor = Color.White };
            timeline.DaySelected += delegate(object sender, DateEventArgs e) { selectedDate = e.Date; ReloadDetails(); timeline.SelectedDate = selectedDate; timeline.Invalidate(); };
            var timelineHost = new Panel { Dock = DockStyle.Top, Height = 434, Padding = new Padding(24, 0, 24, 14), BackColor = Color.FromArgb(247, 250, 254) };
            timelineHost.Controls.Add(timeline);

            var detailHeader = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = Color.White, Padding = new Padding(26, 11, 20, 0) };
            var detailTitle = new Label { Name = "detailTitle", AutoSize = true, Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold), ForeColor = Navy };
            detailHeader.Controls.Add(detailTitle);
            details = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, BorderStyle = BorderStyle.None, HideSelection = false, BackColor = Color.White };
            details.Columns.Add("时间", 130); details.Columns.Add("活动", 180); details.Columns.Add("分类", 110); details.Columns.Add("应用", 130); details.Columns.Add("轨道", 90); details.Columns.Add("判断证据", 500);
            var detailHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(24, 0, 24, 22), BackColor = Color.FromArgb(247, 250, 254) };
            var detailInner = new Panel { Dock = DockStyle.Fill, BackColor = Color.White }; detailInner.Controls.Add(details); detailInner.Controls.Add(detailHeader); detailHost.Controls.Add(detailInner);

            Controls.Add(detailHost); Controls.Add(timelineHost); Controls.Add(cards); Controls.Add(header);
            Shown += delegate { Reload(); };
            var refresh = new System.Windows.Forms.Timer { Interval = 15000 }; refresh.Tick += delegate { Reload(); }; refresh.Start();
        }

        private static Button MakeButton(string text, int width)
        {
            return new Button { Text = text, Width = width, Height = 36, FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = Navy, Cursor = Cursors.Hand };
        }

        private static Label AddCard(TableLayoutPanel parent, int column, string caption, Color accent)
        {
            var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = new Padding(6, 0, 6, 0), Padding = new Padding(18, 10, 12, 8) };
            var bar = new Panel { BackColor = accent, Width = 4, Dock = DockStyle.Left };
            var name = new Label { Text = caption, AutoSize = true, ForeColor = TextMuted, Location = new Point(20, 8) };
            var value = new Label { Text = "—", AutoSize = true, Font = new Font("Microsoft YaHei UI", 16F, FontStyle.Bold), ForeColor = Navy, Location = new Point(18, 31) };
            panel.Controls.Add(value); panel.Controls.Add(name); panel.Controls.Add(bar); parent.Controls.Add(panel, column, 0); return value;
        }

        private void Reload()
        {
            var all = new List<ActivityRow>();
            for (int i = 0; i < 7; i++) all.AddRange(ActivityReader.Read(weekStart.AddDays(i), true));
            timeline.WeekStart = weekStart; timeline.SelectedDate = selectedDate; timeline.Rows = all; timeline.Invalidate();
            TimeSpan focus = TimeSpan.FromSeconds(all.Where(r => !r.IsBackground).Sum(r => r.Duration.TotalSeconds));
            TimeSpan parallel = TimeSpan.FromSeconds(all.Where(r => r.IsBackground).Sum(r => r.Duration.TotalSeconds));
            double classified = focus.TotalSeconds <= 0 ? 0 : all.Where(r => !r.IsBackground && r.Category != "待归类").Sum(r => r.Duration.TotalSeconds) / focus.TotalSeconds;
            focusValue.Text = FormatDuration(focus); parallelValue.Text = FormatDuration(parallel); classifiedValue.Text = classified.ToString("P0");
            weekLabel.Text = weekStart.ToString("MM月dd日") + " — " + weekStart.AddDays(6).ToString("MM月dd日");
            ReloadDetails();
        }

        private void ReloadDetails()
        {
            List<ActivityRow> rows = ActivityReader.Read(selectedDate, true);
            var label = Controls.Find("detailTitle", true).FirstOrDefault() as Label;
            if (label != null) label.Text = selectedDate.ToString("MM月dd日 dddd", new CultureInfo("zh-CN")) + " · 活动明细";
            details.BeginUpdate(); details.Items.Clear();
            foreach (ActivityRow row in rows.OrderBy(r => r.Start))
            {
                var item = new ListViewItem(row.Start.ToString("HH:mm") + "–" + row.End.ToString("HH:mm"));
                item.SubItems.Add(row.Activity); item.SubItems.Add(row.Category); item.SubItems.Add(row.App); item.SubItems.Add(row.IsVisibleWindow ? "桌面可见" : row.IsBackground ? "后台计算" : "前台专注"); item.SubItems.Add(row.Evidence); details.Items.Add(item);
            }
            details.EndUpdate();
        }

        private static DateTime StartOfWeek(DateTime date) { int delta = ((int)date.DayOfWeek + 6) % 7; return date.Date.AddDays(-delta); }
        private static string FormatDuration(TimeSpan value) { return value.TotalHours >= 1 ? ((int)value.TotalHours) + "小时" + value.Minutes + "分" : Math.Max(0, (int)Math.Round(value.TotalMinutes)) + "分钟"; }
    }

    internal sealed class DateEventArgs : EventArgs { internal readonly DateTime Date; internal DateEventArgs(DateTime date) { Date = date; } }

    internal sealed class WeekTimeline : Control
    {
        internal DateTime WeekStart;
        internal DateTime SelectedDate;
        internal List<ActivityRow> Rows = new List<ActivityRow>();
        internal event EventHandler<DateEventArgs> DaySelected;
        private const int LeftGutter = 52;
        private const int HeaderHeight = 42;

        internal WeekTimeline() { DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw, true); Cursor = Cursors.Hand; }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e); if (e.X < LeftGutter) return;
            int day = Math.Max(0, Math.Min(6, (int)((e.X - LeftGutter) / ((ClientSize.Width - LeftGutter) / 7.0))));
            if (DaySelected != null) DaySelected(this, new DateEventArgs(WeekStart.AddDays(day)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); Graphics g = e.Graphics; g.Clear(Color.White);
            float dayWidth = (ClientSize.Width - LeftGutter) / 7F; float bodyHeight = ClientSize.Height - HeaderHeight - 8; float hourHeight = bodyHeight / 24F;
            using (var border = new Pen(Color.FromArgb(220, 230, 242))) using (var minor = new Pen(Color.FromArgb(238, 243, 249))) using (var head = new SolidBrush(Color.FromArgb(246, 250, 255)))
            {
                g.FillRectangle(head, LeftGutter, 0, ClientSize.Width - LeftGutter, HeaderHeight);
                for (int d = 0; d < 7; d++)
                {
                    float x = LeftGutter + d * dayWidth; DateTime date = WeekStart.AddDays(d);
                    if (date.Date == SelectedDate.Date) using (var selected = new SolidBrush(Color.FromArgb(232, 242, 255))) g.FillRectangle(selected, x, 0, dayWidth, ClientSize.Height);
                    g.DrawLine(border, x, 0, x, ClientSize.Height);
                    string dayName = date.ToString("ddd", new CultureInfo("zh-CN")); string text = dayName + "  " + date.ToString("MM/dd");
                    TextRenderer.DrawText(g, text, Font, new Rectangle((int)x + 4, 10, (int)dayWidth - 8, 25), date.Date == DateTime.Today ? Color.FromArgb(45, 111, 214) : Color.FromArgb(42, 64, 92), TextFormatFlags.HorizontalCenter);
                }
                for (int h = 0; h <= 24; h++)
                {
                    float y = HeaderHeight + h * hourHeight; g.DrawLine(h % 6 == 0 ? border : minor, LeftGutter, y, ClientSize.Width, y);
                    if (h < 24 && h % 3 == 0) TextRenderer.DrawText(g, h.ToString("00") + ":00", new Font(Font.FontFamily, 7.5F), new Rectangle(2, (int)y - 7, 48, 16), Color.FromArgb(122, 137, 157), TextFormatFlags.Right);
                }
            }
            foreach (ActivityRow row in Rows)
            {
                int day = (row.Start.Date - WeekStart.Date).Days; if (day < 0 || day > 6) continue;
                float x = LeftGutter + day * dayWidth + (row.IsBackground ? dayWidth * .72F : 3F);
                float width = row.IsBackground ? dayWidth * .24F : dayWidth * .68F;
                float y = HeaderHeight + (float)row.Start.TimeOfDay.TotalHours * hourHeight;
                float height = Math.Max(3F, (float)row.Duration.TotalHours * hourHeight);
                Color color = CategoryColor(row.Category, row.IsBackground);
                using (var brush = new SolidBrush(color)) g.FillRectangle(brush, x, y, width, height);
                if (!row.IsBackground && height >= 15) TextRenderer.DrawText(g, row.Activity, new Font(Font.FontFamily, 7.2F), new Rectangle((int)x + 3, (int)y + 1, (int)width - 5, (int)height - 2), Color.White, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            DateTime now = DateTime.Now; int todayIndex = (now.Date - WeekStart.Date).Days;
            if (todayIndex >= 0 && todayIndex < 7)
            {
                float y = HeaderHeight + (float)now.TimeOfDay.TotalHours * hourHeight; float x1 = LeftGutter + todayIndex * dayWidth; using (var pen = new Pen(Color.FromArgb(230, 70, 83), 1.5F)) g.DrawLine(pen, x1, y, x1 + dayWidth, y);
            }
        }

        private static Color CategoryColor(string category, bool background)
        {
            if (background) return Color.FromArgb(125, 167, 211);
            if (category == "学习") return Color.FromArgb(52, 115, 215);
            if (category == "工作") return Color.FromArgb(38, 151, 131);
            if (category == "娱乐") return Color.FromArgb(126, 92, 190);
            if (category == "投资") return Color.FromArgb(228, 143, 48);
            if (category == "沟通") return Color.FromArgb(67, 151, 191);
            return Color.FromArgb(121, 139, 163);
        }
    }

    internal static class ActivityReader
    {
        private sealed class CacheEntry { internal long Stamp; internal List<ActivityRow> Rows; }
        private static readonly object CacheGate = new object(); private static readonly Dictionary<string, CacheEntry> Cache = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);
        internal static List<ActivityRow> Read(DateTime date, bool includeBackground)
        {
            var rows = ReadFile(Path.Combine(Program.DataDirectory, date.ToString("yyyy-MM-dd") + ".tsv"), false);
            if (includeBackground) rows.AddRange(ReadFile(Path.Combine(Program.DataDirectory, "background-" + date.ToString("yyyy-MM-dd") + ".tsv"), true));
            return rows;
        }

        private static List<ActivityRow> ReadFile(string path, bool background)
        {
            var raw = new List<ActivityRow>(); if (!File.Exists(path)) return raw;
            long stamp = Stamp(path) ^ (Stamp(Program.TagsPath) * 397) ^ (Stamp(Program.ConfigPath) * 7919) ^ (Stamp(Program.OverridePath) * 104729);
            lock (CacheGate) { CacheEntry cached; if (Cache.TryGetValue(path, out cached) && cached.Stamp == stamp) return Clone(cached.Rows); }
            TagClassifier classifier = TagClassifier.Load(Program.TagsPath); Config config = Config.Load(Program.ConfigPath);
            try
            {
                foreach (string line in File.ReadLines(path, Encoding.UTF8).Skip(1))
                {
                    string[] p = line.Split('\t'); DateTime start, end;
                    if (p.Length < 5 || !DateTime.TryParse(p[0], null, DateTimeStyles.RoundtripKind, out start) || !DateTime.TryParse(p[1], null, DateTimeStyles.RoundtripKind, out end) || end <= start) continue;
                    if (config.IsIgnored(p[3], p[4])) continue;
                    ActivityLabel fallback = classifier.Classify(p[2], p[3], p[4]);
                    string evidence = p.Length > 7 && p[7].Length > 0 ? p[7] : (background ? "后台资源活动推断" : p[4]);
                    bool visibleWindow = background && evidence.StartsWith("桌面可见窗口", StringComparison.Ordinal);
                    string category = background && !visibleWindow ? (p.Length > 5 && p[5].Length > 0 ? NormalizeLegacyCategory(p[5]) : "并行任务") : fallback.Category;
                    string activity = background && !visibleWindow ? (p.Length > 6 && p[6].Length > 0 ? p[6] : fallback.Activity) : fallback.Activity;
                    raw.Add(new ActivityRow(start, end, p[2], p[3], p[4], category, activity, evidence, background));
                }
            }
            catch (Exception error) { AppLog.Error("Read activity " + path, error); }
            var merged = new List<ActivityRow>();
            foreach (ActivityRow row in raw.OrderBy(r => r.Start))
            {
                ActivityRow last = merged.LastOrDefault();
                if (last != null && last.IsBackground == row.IsBackground && last.App == row.App && last.Title == row.Title && last.Activity == row.Activity && (row.Start - last.End).TotalSeconds <= 2) last.End = row.End;
                else merged.Add(row);
            }
            lock (CacheGate) { Cache[path] = new CacheEntry { Stamp = stamp, Rows = Clone(merged) }; if (Cache.Count > 64) Cache.Clear(); }
            return merged;
        }

        private static long Stamp(string path) { try { var file = new FileInfo(path); return file.Exists ? file.LastWriteTimeUtc.Ticks ^ file.Length : 0; } catch { return DateTime.UtcNow.Ticks; } }
        private static List<ActivityRow> Clone(IEnumerable<ActivityRow> rows) { return rows.Select(row => new ActivityRow(row.Start, row.End, row.App, row.Process, row.Title, row.Category, row.Activity, row.Evidence, row.IsBackground)).ToList(); }

        private static string NormalizeLegacyCategory(string value)
        {
            int split = value.IndexOf('·'); if (split > 0) return value.Substring(0, split).Trim();
            return value == "待归类" ? value : value;
        }
    }

    internal sealed class ActivityRow
    {
        internal DateTime Start; internal DateTime End; internal readonly string App; internal readonly string Process; internal readonly string Title; internal readonly string Category; internal readonly string Activity; internal readonly string Evidence; internal readonly bool IsBackground;
        internal bool IsVisibleWindow { get { return IsBackground && Evidence.StartsWith("桌面可见窗口", StringComparison.Ordinal); } }
        internal TimeSpan Duration { get { return End - Start; } }
        internal ActivityRow(DateTime start, DateTime end, string app, string process, string title, string category, string activity, string evidence, bool background) { Start = start; End = end; App = app; Process = process; Title = title; Category = category; Activity = activity; Evidence = evidence; IsBackground = background; }
    }

    internal sealed class Activity
    {
        internal DateTime Start; internal readonly string App; internal readonly string Process; internal readonly string Title; internal readonly string Category; internal readonly string ActivityName;
        internal Activity(DateTime start, string app, string process, string title, string category, string activity) { Start = start; App = app; Process = process; Title = title; Category = category; ActivityName = activity; }
        internal bool SameAs(string app, string process, string title) { return App == app && Process == process && Title == title; }
    }

    internal sealed class Config
    {
        internal int SampleSeconds = 2; internal int CheckpointSeconds = 30; internal int IdleMinutes = 5; internal int SleepStartHour = 0; internal int SleepEndHour = 8; internal bool VisibleWindowEnabled = true; internal int VisibleWindowSampleSeconds = 2; internal int BackgroundSampleSeconds = 5; internal long BackgroundMinIoBytes = 32768; internal double BackgroundMinCpuMs = 80;
        internal readonly List<string> BackgroundProcesses = new List<string>();
        private readonly HashSet<string> ignoredProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase); private readonly List<string> ignoredTitles = new List<string>();
        internal static Config Load(string path)
        {
            var c = new Config(); if (!File.Exists(path)) return c;
            foreach (string original in File.ReadAllLines(path, Encoding.UTF8))
            {
                string line = original.Trim(); if (line.Length == 0 || line.StartsWith("#")) continue; int at = line.IndexOf('='); if (at < 1) continue;
                string key = line.Substring(0, at).Trim(); string value = line.Substring(at + 1).Trim(); int number; long longNumber;
                if (key == "sample_seconds" && int.TryParse(value, out number)) c.SampleSeconds = Math.Max(1, Math.Min(60, number));
                else if (key == "checkpoint_seconds" && int.TryParse(value, out number)) c.CheckpointSeconds = Math.Max(5, Math.Min(300, number));
                else if (key == "idle_minutes" && int.TryParse(value, out number)) c.IdleMinutes = Math.Max(1, Math.Min(120, number));
                else if (key == "sleep_start_hour" && int.TryParse(value, out number)) c.SleepStartHour = Math.Max(0, Math.Min(23, number));
                else if (key == "sleep_end_hour" && int.TryParse(value, out number)) c.SleepEndHour = Math.Max(0, Math.Min(23, number));
                else if (key == "visible_window_enabled") c.VisibleWindowEnabled = !value.Equals("false", StringComparison.OrdinalIgnoreCase) && value != "0";
                else if (key == "visible_window_sample_seconds" && int.TryParse(value, out number)) c.VisibleWindowSampleSeconds = Math.Max(1, Math.Min(60, number));
                else if (key == "background_sample_seconds" && int.TryParse(value, out number)) c.BackgroundSampleSeconds = Math.Max(2, Math.Min(60, number));
                else if (key == "background_min_io_bytes" && long.TryParse(value, out longNumber)) c.BackgroundMinIoBytes = Math.Max(0, longNumber);
                else if (key == "background_min_cpu_ms" && int.TryParse(value, out number)) c.BackgroundMinCpuMs = Math.Max(0, number);
                else if (key == "background_process") foreach (string itemA in value.Split(';')) if (itemA.Trim().Length > 0) c.BackgroundProcesses.Add(itemA.Trim());
                else if (key == "ignore_process") foreach (string itemB in value.Split(';')) if (itemB.Trim().Length > 0) c.ignoredProcesses.Add(NormalizeProcess(itemB));
                else if (key == "ignore_title") foreach (string itemC in value.Split(';')) if (itemC.Trim().Length > 0) c.ignoredTitles.Add(itemC.Trim());
            }
            return c;
        }
        internal bool IsIgnored(string process, string title) { return AppClassifier.IsSystemNoise(process, title) || ignoredProcesses.Contains(NormalizeProcess(process)) || ignoredTitles.Any(item => (title ?? "").IndexOf(item, StringComparison.OrdinalIgnoreCase) >= 0); }
        internal bool IsBackgroundProcess(string process) { return BackgroundProcesses.Any(target => !string.IsNullOrEmpty(process) && (process.Equals(target, StringComparison.OrdinalIgnoreCase) || process.StartsWith(target + ".", StringComparison.OrdinalIgnoreCase))); }
        private static string NormalizeProcess(string value)
        {
            string text = (value ?? "").Trim(); if (text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) text = text.Substring(0, text.Length - 4);
            return Regex.Replace(text, @"\s+", "").ToLowerInvariant();
        }
    }

    internal sealed class ActivityLabel { internal readonly string Category; internal readonly string Activity; internal ActivityLabel(string category, string activity) { Category = category; Activity = activity; } }
    internal static class LabelOverrides
    {
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, ActivityLabel> Values = new Dictionary<string, ActivityLabel>(StringComparer.OrdinalIgnoreCase);
        private static DateTime loadedWriteTime = DateTime.MinValue; private static long loadedLength = -1;

        internal static bool TryGet(string app, string process, string title, out ActivityLabel label)
        {
            lock (Gate) { ReloadIfNeeded(); return Values.TryGetValue(Key(app, process, title), out label); }
        }

        internal static void Save(IEnumerable<ActivityRow> rows, string category, string activity)
        {
            if (rows == null || string.IsNullOrWhiteSpace(category) || string.IsNullOrWhiteSpace(activity)) return;
            lock (Gate)
            {
                ReloadIfNeeded();
                var next = new Dictionary<string, ActivityLabel>(Values, StringComparer.OrdinalIgnoreCase);
                foreach (ActivityRow row in rows) next[Key(row.App, row.Process, row.Title)] = new ActivityLabel(category.Trim(), activity.Trim());
                Directory.CreateDirectory(Program.DataDirectory); string temporary = Program.OverridePath + ".tmp";
                var lines = new List<string> { "key\tcategory\tactivity" };
                foreach (KeyValuePair<string, ActivityLabel> item in next.OrderBy(item => item.Key)) lines.Add(item.Key + "\t" + Clean(item.Value.Category) + "\t" + Clean(item.Value.Activity));
                File.WriteAllLines(temporary, lines, new UTF8Encoding(false));
                if (File.Exists(Program.OverridePath)) File.Replace(temporary, Program.OverridePath, Program.OverridePath + ".bak", true); else File.Move(temporary, Program.OverridePath);
                Values.Clear(); foreach (KeyValuePair<string, ActivityLabel> item in next) Values[item.Key] = item.Value;
                FileInfo info = new FileInfo(Program.OverridePath); loadedWriteTime = info.LastWriteTimeUtc; loadedLength = info.Length;
            }
        }

        private static void ReloadIfNeeded()
        {
            FileInfo info = new FileInfo(Program.OverridePath); DateTime write = info.Exists ? info.LastWriteTimeUtc : DateTime.MinValue; long length = info.Exists ? info.Length : 0;
            if (write == loadedWriteTime && length == loadedLength) return;
            Values.Clear();
            if (info.Exists)
            {
                try
                {
                    foreach (string line in File.ReadLines(Program.OverridePath, Encoding.UTF8).Skip(1))
                    {
                        string[] parts = line.Split('\t'); if (parts.Length >= 3 && parts[0].Length > 0) Values[parts[0]] = new ActivityLabel(parts[1], parts[2]);
                    }
                }
                catch (Exception error) { AppLog.Error("Read label overrides", error); }
            }
            loadedWriteTime = write; loadedLength = length;
        }

        private static string Key(string app, string process, string title) { return Clean(app).ToLowerInvariant() + "|" + Clean(process).ToLowerInvariant() + "|" + Clean(title).ToLowerInvariant(); }
        private static string Clean(string value) { return Regex.Replace((value ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ").Trim(), @"\s+", " "); }
    }
    internal sealed class TagRule { internal readonly string Category; internal readonly string Activity; internal readonly string[] Keywords; internal TagRule(string category, string activity, string[] keywords) { Category = category; Activity = activity; Keywords = keywords; } }
    internal sealed class TagClassifier
    {
        private readonly List<TagRule> rules = new List<TagRule>();
        internal static TagClassifier Load(string path)
        {
            var c = new TagClassifier(); if (!File.Exists(path)) return c;
            foreach (string original in File.ReadAllLines(path, Encoding.UTF8))
            {
                string line = original.Trim(); if (line.Length == 0 || line.StartsWith("#")) continue; int at = line.IndexOf('='); if (at < 1) continue;
                string label = line.Substring(0, at).Trim(); string[] labels = label.Split('|'); string category = labels[0].Trim(); string activity = labels.Length > 1 ? labels[1].Trim() : category;
                string[] keywords = line.Substring(at + 1).Split(';').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray(); if (keywords.Length > 0) c.rules.Add(new TagRule(category, activity, keywords));
            }
            return c;
        }
        internal ActivityLabel Classify(string app, string process, string title)
        {
            ActivityLabel corrected; if (LabelOverrides.TryGet(app, process, title, out corrected)) return corrected;
            string rawEvidence = (app + " " + process + " " + title).ToLowerInvariant(); string evidence = Normalize(rawEvidence);
            foreach (TagRule rule in rules) if (rule.Keywords.Any(k => KeywordMatches(rawEvidence, evidence, k))) return new ActivityLabel(rule.Category, BuildSpecificActivity(rule.Activity, app, title));
            return new ActivityLabel("待归类", Summarize(app, title));
        }
        private static bool KeywordMatches(string rawEvidence, string normalizedEvidence, string keyword)
        {
            string raw = (keyword ?? "").Trim().ToLowerInvariant(); if (raw.Length == 0) return false;
            if (raw.IndexOf('#') >= 0 || raw.IndexOf('+') >= 0) return rawEvidence.Contains(raw);
            string normalized = Normalize(raw); return normalized.Length >= 2 && normalizedEvidence.Contains(normalized);
        }
        private static string Normalize(string value) { return new string((value ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray()); }
        private static string BuildSpecificActivity(string action, string app, string title)
        {
            string subject = ExtractSubject(app, title); if (!IsUsefulSubject(subject, app)) return action;
            if (action == "观看影视")
            {
                Match named = Regex.Match(subject, "[《“\"](?<name>[^》”\"]{2,40})[》”\"]");
                if (named.Success) return "观看《" + named.Groups["name"].Value.Trim() + "》";
                return "观看：" + Compact(subject, 20);
            }
            if (action == "机器学习" || action == "数据结构") return "学习：" + Compact(subject, 22);
            if (action == "查看行情") return "查看：" + Compact(subject, 22);
            if (action == "编程开发") return "开发：" + Compact(subject, 22);
            if (action == "AI 协作") return "AI 协作：" + Compact(subject, 20);
            if (action == "处理文档") return "编辑：" + Compact(subject, 22);
            if (action == "即时沟通") return "沟通：" + Compact(subject, 22);
            if (action == "文件整理") return "整理：" + Compact(subject, 22);
            return action + "：" + Compact(subject, 22);
        }
        private static string ExtractSubject(string app, string title)
        {
            string text = (title ?? "").Trim(); if (text.Length == 0) return "";
            string[] suffixes = { " - Google Chrome", " - Microsoft Edge", " - Notepad", " — Mozilla Firefox" };
            foreach (string suffix in suffixes) if (text.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) text = text.Substring(0, text.Length - suffix.Length).Trim();
            int dash = text.IndexOf(" — ", StringComparison.Ordinal); if (dash > 0) text = text.Substring(0, dash).Trim();
            if (!string.IsNullOrWhiteSpace(app)) text = Regex.Replace(text, @"\s+[-—]\s+" + Regex.Escape(app) + @"(?:\s+[\d.]+)?$", "", RegexOptions.IgnoreCase).Trim();
            text = Regex.Replace(text, @"^【[^】]{1,30}】\s*", "").Trim();
            if (!Regex.IsMatch(text, "[《“\"]")) text = Regex.Replace(text, @"\s+(?:附|含|全\d+|蓝光|超清|未删减|reaction|更至|更新至).*$", "", RegexOptions.IgnoreCase).Trim();
            return text;
        }
        private static bool IsUsefulSubject(string subject, string app)
        {
            if (string.IsNullOrWhiteSpace(subject) || Normalize(subject) == Normalize(app)) return false;
            string value = subject.ToLowerInvariant();
            if (value.Contains("(゜-゜)つロ") || value == "哔哩哔哩客户端" || value == "bilibili" || value == "chatgpt" || value == "codex") return false;
            return Normalize(subject).Length >= 3;
        }
        private static string Compact(string value, int maximum)
        {
            string text = Regex.Replace((value ?? "").Trim(), @"\s+", " "); return text.Length > maximum ? text.Substring(0, maximum) + "…" : text;
        }
        private static string Summarize(string app, string title)
        {
            string text = ExtractSubject(app, title); if (IsUsefulSubject(text, app)) return Compact(text, 30);
            if (app == "ChatGPT") return "使用 ChatGPT"; if (app == "文件资源管理器") return "文件整理";
            return string.IsNullOrWhiteSpace(app) ? "未命名活动" : app;
        }
    }

    internal sealed class VisibleWindowState
    {
        internal DateTime Start;
        internal ForegroundInfo Window;
        internal string App;
        internal string Category;
        internal string Activity;
        internal VisibleWindowState(DateTime start, ForegroundInfo window, string app, ActivityLabel label) { Start = start; Window = window; App = app; Category = label.Category; Activity = label.Activity; }
    }

    internal sealed class VisibleWindowMonitor
    {
        private readonly Config config;
        private readonly TagClassifier classifier;
        private readonly Dictionary<string, VisibleWindowState> active = new Dictionary<string, VisibleWindowState>(StringComparer.OrdinalIgnoreCase);
        private DateTime nextSample = DateTime.MinValue;

        internal VisibleWindowMonitor(Config config, TagClassifier classifier) { this.config = config; this.classifier = classifier; }

        internal void Sample(DateTime now, ForegroundInfo foreground)
        {
            if (!config.VisibleWindowEnabled) { Finish(now); return; }
            if (now < nextSample) return;
            nextSample = now.AddSeconds(config.VisibleWindowSampleSeconds);
            List<ForegroundInfo> windows = Candidates(config, foreground);
            var present = new HashSet<string>(windows.Select(Key), StringComparer.OrdinalIgnoreCase);
            foreach (var pair in active.ToArray())
            {
                if (!present.Contains(pair.Key)) { Write(pair.Value, now); active.Remove(pair.Key); }
                else if ((now - pair.Value.Start).TotalSeconds >= config.CheckpointSeconds) { Write(pair.Value, now); pair.Value.Start = now; }
            }
            foreach (ForegroundInfo window in windows)
            {
                string key = Key(window); if (active.ContainsKey(key)) continue;
                string app = AppClassifier.DisplayName(window.ProcessName, window.Title);
                active[key] = new VisibleWindowState(now, window, app, classifier.Classify(app, window.ProcessName, window.Title));
            }
        }

        internal void Finish(DateTime now) { foreach (VisibleWindowState state in active.Values.ToArray()) Write(state, now); active.Clear(); }

        internal static string Probe(Config config)
        {
            ForegroundInfo foreground = NativeWindowReader.Read(120);
            List<ForegroundInfo> windows = Candidates(config, foreground);
            if (windows.Count == 0) return "NONE";
            return string.Join(Environment.NewLine, windows.Select(window => AppClassifier.DisplayName(window.ProcessName, window.Title) + "\t" + window.ProcessName + "\t" + window.Title).ToArray());
        }

        private static List<ForegroundInfo> Candidates(Config config, ForegroundInfo foreground)
        {
            return NativeWindowReader.ReadVisibleWindows().Where(window =>
                (foreground == null || window.Handle != foreground.Handle) &&
                !config.IsIgnored(window.ProcessName, window.Title) &&
                !config.IsBackgroundProcess(window.ProcessName) &&
                !window.ProcessName.Equals(Process.GetCurrentProcess().ProcessName, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        private static string Key(ForegroundInfo window) { return window.Handle.ToInt64() + "\u001f" + window.ProcessName + "\u001f" + window.Title; }
        private static void Write(VisibleWindowState state, DateTime end) { ActivityStore.WriteVisibleWindow(state.Start, end, state.App, state.Window.ProcessName, state.Window.Title, state.Category, state.Activity); }
    }

    internal sealed class ResourceSnapshot { internal readonly double CpuMs; internal readonly ulong IoBytes; internal ResourceSnapshot(double cpu, ulong io) { CpuMs = cpu; IoBytes = io; } }
    internal sealed class BackgroundState { internal DateTime Start; internal int QuietSamples; internal string Signal; internal BackgroundState(DateTime start, string signal) { Start = start; Signal = signal; } }
    internal sealed class BackgroundActivityMonitor
    {
        private readonly Config config; private readonly Dictionary<string, ResourceSnapshot> previous = new Dictionary<string, ResourceSnapshot>(StringComparer.OrdinalIgnoreCase); private readonly Dictionary<string, BackgroundState> active = new Dictionary<string, BackgroundState>(StringComparer.OrdinalIgnoreCase); private DateTime nextSample = DateTime.MinValue;
        internal BackgroundActivityMonitor(Config config) { this.config = config; }
        internal void Sample(DateTime now, string foregroundProcess)
        {
            if (now < nextSample) return; nextSample = now.AddSeconds(config.BackgroundSampleSeconds);
            foreach (string target in config.BackgroundProcesses)
            {
                Process[] processes = Process.GetProcesses().Where(p => Matches(p.ProcessName, target)).ToArray();
                int[] pids = processes.Select(p => p.Id).ToArray(); bool connected = ProcessNetwork.HasEstablishedConnection(pids); double cpu = 0; ulong io = 0;
                foreach (Process p in processes) { try { cpu += p.TotalProcessorTime.TotalMilliseconds; ulong value; if (ProcessResource.TryGetIoBytes(p.Id, out value)) io += value; } catch { } finally { p.Dispose(); } }
                ResourceSnapshot old; previous.TryGetValue(target, out old); previous[target] = new ResourceSnapshot(cpu, io);
                double cpuDelta = old == null ? 0 : Math.Max(0, cpu - old.CpuMs); ulong ioDelta = old == null || io < old.IoBytes ? 0 : io - old.IoBytes;
                bool sameAsForeground = Matches(foregroundProcess, target); bool isActive = !sameAsForeground && connected && old != null && (cpuDelta >= config.BackgroundMinCpuMs || ioDelta >= (ulong)config.BackgroundMinIoBytes);
                string signal = "已建立连接；CPU +" + cpuDelta.ToString("0") + "ms；I/O +" + FormatBytes(ioDelta) + " / " + config.BackgroundSampleSeconds + "秒（推断）";
                BackgroundState state; active.TryGetValue(target, out state);
                if (isActive)
                {
                    if (state == null) active[target] = new BackgroundState(now.AddSeconds(-config.BackgroundSampleSeconds), signal); else { state.QuietSamples = 0; state.Signal = signal; }
                }
                else if (state != null)
                {
                    state.QuietSamples++; if (state.QuietSamples >= 2) { ActivityStore.WriteBackground(state.Start, now, target, target, state.Signal); active.Remove(target); }
                }
            }
        }
        internal void Finish(DateTime now) { foreach (var pair in active.ToArray()) ActivityStore.WriteBackground(pair.Value.Start, now, pair.Key, pair.Key, pair.Value.Signal); active.Clear(); }
        internal static string Probe(Config config)
        {
            var parts = new List<string>(); foreach (string target in config.BackgroundProcesses) { Process[] ps = Process.GetProcesses().Where(p => Matches(p.ProcessName, target)).ToArray(); parts.Add(target + ": processes=" + ps.Length + ", established=" + ProcessNetwork.HasEstablishedConnection(ps.Select(p => p.Id).ToArray())); foreach (Process p in ps) p.Dispose(); } return string.Join(Environment.NewLine, parts.ToArray());
        }
        private static bool Matches(string process, string target) { return !string.IsNullOrEmpty(process) && (process.Equals(target, StringComparison.OrdinalIgnoreCase) || process.StartsWith(target + ".", StringComparison.OrdinalIgnoreCase)); }
        private static string FormatBytes(ulong value) { return value >= 1048576 ? (value / 1048576D).ToString("0.0") + "MB" : value >= 1024 ? (value / 1024D).ToString("0.0") + "KB" : value + "B"; }
    }

    internal static class ProcessResource
    {
        [StructLayout(LayoutKind.Sequential)] private struct IO_COUNTERS { internal ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount; }
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessIoCounters(IntPtr process, out IO_COUNTERS counters);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        internal static bool TryGetIoBytes(int pid, out ulong bytes)
        {
            bytes = 0; IntPtr handle = OpenProcess(0x1000, false, pid); if (handle == IntPtr.Zero) return false;
            try { IO_COUNTERS c; if (!GetProcessIoCounters(handle, out c)) return false; bytes = c.ReadTransferCount + c.WriteTransferCount + c.OtherTransferCount; return true; } finally { CloseHandle(handle); }
        }
    }

    internal static class ProcessNetwork
    {
        [DllImport("iphlpapi.dll", SetLastError = true)] private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int family, int tableClass, uint reserved);
        internal static bool HasEstablishedConnection(int[] pids) { if (pids.Length == 0) return false; var set = new HashSet<int>(pids); return Scan(set, 2, 24, 0, 20) || Scan(set, 23, 56, 48, 52); }
        private static bool Scan(HashSet<int> pids, int family, int rowSize, int stateOffset, int pidOffset)
        {
            int size = 0; GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, 5, 0); if (size <= 4) return false; IntPtr buffer = Marshal.AllocHGlobal(size);
            try { if (GetExtendedTcpTable(buffer, ref size, false, family, 5, 0) != 0) return false; int count = Marshal.ReadInt32(buffer); long first = buffer.ToInt64() + 4; for (int i = 0; i < count; i++) { IntPtr row = new IntPtr(first + (long)i * rowSize); if (Marshal.ReadInt32(row, stateOffset) == 5 && pids.Contains(Marshal.ReadInt32(row, pidOffset))) return true; } return false; } catch { return false; } finally { Marshal.FreeHGlobal(buffer); }
        }
    }

    internal static class AppClassifier
    {
        internal static bool IsSystemNoise(string process, string title)
        {
            string normalized = new string((process ?? "").Where(char.IsLetterOrDigit).ToArray());
            if (normalized.Equals("LBCTimer", StringComparison.OrdinalIgnoreCase) || normalized.Equals("LPMScreenCapture", StringComparison.OrdinalIgnoreCase) || normalized.Equals("LPMPopWindow", StringComparison.OrdinalIgnoreCase) || normalized.Equals("XLAUI", StringComparison.OrdinalIgnoreCase)) return true;
            string caption = title ?? ""; string[] internalWindows = { "PCMScreenCaptureWnd", "CaptureMenuWnd", "PCMPopWnd" };
            return internalWindows.Any(value => caption.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0);
        }
        internal static string DisplayName(string process, string title)
        {
            if ((process + title).IndexOf("bilibili", StringComparison.OrdinalIgnoreCase) >= 0 || (process + title).IndexOf("哔哩哔哩", StringComparison.OrdinalIgnoreCase) >= 0) return "Bilibili";
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { "chrome", "Google Chrome" }, { "msedge", "Microsoft Edge" }, { "firefox", "Firefox" }, { "Code", "Visual Studio Code" }, { "devenv", "Visual Studio" }, { "explorer", "文件资源管理器" }, { "WINWORD", "Microsoft Word" }, { "EXCEL", "Microsoft Excel" }, { "POWERPNT", "Microsoft PowerPoint" }, { "Notepad", "记事本" }, { "WindowsTerminal", "Windows Terminal" }, { "powershell", "PowerShell" }, { "pwsh", "PowerShell" } };
            string value; return names.TryGetValue(process, out value) ? value : process;
        }
        internal static bool IsPassiveMedia(string process, string title) { string value = process + " " + title; string[] markers = { "bilibili", "哔哩哔哩", "youtube", "netflix", "腾讯视频", "爱奇艺", "优酷", "vlc", "potplayer", "mpv" }; return markers.Any(x => value.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0); }
    }

    internal sealed class MediaSessionEntry
    {
        internal readonly string Source; internal readonly string Title; internal readonly string Artist; internal readonly string PlaybackStatus;
        internal MediaSessionEntry(string source, string title, string artist, string playbackStatus) { Source = source ?? ""; Title = title ?? ""; Artist = artist ?? ""; PlaybackStatus = playbackStatus ?? ""; }
    }

    internal static class MediaSessionReader
    {
        private static DateTime cacheUntil = DateTime.MinValue;
        private static List<MediaSessionEntry> cache = new List<MediaSessionEntry>();
        private static string lastError = "";

        internal static ForegroundInfo Enrich(ForegroundInfo window)
        {
            if (window == null || !AppClassifier.IsPassiveMedia(window.ProcessName, window.Title)) return window;
            string app = AppClassifier.DisplayName(window.ProcessName, window.Title); string mediaTitle = FindTitle(window.ProcessName, app);
            if (string.IsNullOrWhiteSpace(mediaTitle) || window.Title.IndexOf(mediaTitle, StringComparison.OrdinalIgnoreCase) >= 0) return window;
            return new ForegroundInfo(window.Handle, window.ProcessName, mediaTitle + " — " + window.Title);
        }

        internal static string Probe()
        {
            List<MediaSessionEntry> sessions = ReadSessions(true); if (sessions.Count == 0) return lastError.Length == 0 ? "NONE" : "ERROR\t" + lastError;
            return string.Join(Environment.NewLine, sessions.Select(item => item.Source + "\t" + item.PlaybackStatus + "\t" + item.Title + (item.Artist.Length == 0 ? "" : "\t" + item.Artist)).ToArray());
        }

        internal static bool IsPlaying(string process, string app)
        {
            MediaSessionEntry match = FindMatch(process, app); return match != null && match.PlaybackStatus.Equals("Playing", StringComparison.OrdinalIgnoreCase);
        }

        private static string FindTitle(string process, string app)
        {
            MediaSessionEntry match = FindMatch(process, app);
            if (match == null || string.IsNullOrWhiteSpace(match.Title)) return "";
            return string.IsNullOrWhiteSpace(match.Artist) || match.Title.IndexOf(match.Artist, StringComparison.OrdinalIgnoreCase) >= 0 ? match.Title.Trim() : match.Title.Trim() + " · " + match.Artist.Trim();
        }

        private static MediaSessionEntry FindMatch(string process, string app)
        {
            List<MediaSessionEntry> sessions = ReadSessions(false); string[] needles = { process ?? "", app ?? "", app == "Bilibili" ? "bilibili" : "" };
            return sessions.FirstOrDefault(item => needles.Where(value => value.Length > 1).Any(value => item.Source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0));
        }

        private static List<MediaSessionEntry> ReadSessions(bool force)
        {
            if (!force && DateTime.Now < cacheUntil) return cache;
            var result = new List<MediaSessionEntry>(); lastError = "";
            try
            {
                Type managerType = Type.GetType("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager, Windows.Media, ContentType=WindowsRuntime");
                if (managerType == null) throw new InvalidOperationException("Windows media session API is unavailable.");
                MethodInfo request = managerType.GetMethod("RequestAsync", BindingFlags.Public | BindingFlags.Static);
                object manager = AwaitOperation(request.Invoke(null, null), request.ReturnType);
                object sessions = manager.GetType().GetMethod("GetSessions").Invoke(manager, null);
                foreach (object session in (System.Collections.IEnumerable)sessions)
                {
                    try
                    {
                        MethodInfo mediaRequest = session.GetType().GetMethod("TryGetMediaPropertiesAsync");
                        object properties = AwaitOperation(mediaRequest.Invoke(session, null), mediaRequest.ReturnType);
                        string title = ReadString(properties, "Title"); string artist = ReadString(properties, "Artist");
                        object playback = session.GetType().GetMethod("GetPlaybackInfo").Invoke(session, null); string status = ReadString(playback, "PlaybackStatus");
                        if (!string.IsNullOrWhiteSpace(title)) result.Add(new MediaSessionEntry(ReadString(session, "SourceAppUserModelId"), title, artist, status));
                    }
                    catch (Exception error) { AppLog.Error("Read media session", error); }
                }
            }
            catch (Exception error) { lastError = error.GetBaseException().Message; }
            cache = result; cacheUntil = DateTime.Now.AddSeconds(5); return cache;
        }

        private static object AwaitOperation(object operation, Type asyncInterface)
        {
            if (operation == null) return null;
            if (asyncInterface == null || !asyncInterface.IsGenericType) throw new InvalidOperationException("Unknown Windows async operation.");
            string runtimePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.Is64BitProcess ? "Microsoft.NET\\Framework64\\v4.0.30319\\System.Runtime.WindowsRuntime.dll" : "Microsoft.NET\\Framework\\v4.0.30319\\System.Runtime.WindowsRuntime.dll");
            Assembly runtime = Assembly.LoadFrom(runtimePath); Type extensions = runtime.GetType("System.WindowsRuntimeSystemExtensions");
            MethodInfo asTask = extensions.GetMethods(BindingFlags.Public | BindingFlags.Static).First(method => method.Name == "AsTask" && method.IsGenericMethodDefinition && method.GetParameters().Length == 1 && method.GetParameters()[0].ParameterType.IsGenericType && method.GetParameters()[0].ParameterType.GetGenericTypeDefinition().FullName == "Windows.Foundation.IAsyncOperation`1");
            object taskObject = asTask.MakeGenericMethod(asyncInterface.GetGenericArguments()[0]).Invoke(null, new[] { operation });
            var task = taskObject as System.Threading.Tasks.Task; if (task == null || !task.Wait(2000)) throw new TimeoutException("Windows media session request did not complete.");
            return taskObject.GetType().GetProperty("Result").GetValue(taskObject, null);
        }

        private static string ReadString(object value, string property) { if (value == null) return ""; object result = value.GetType().GetProperty(property).GetValue(value, null); return result == null ? "" : result.ToString(); }
    }

    internal sealed class ForegroundInfo
    {
        internal readonly IntPtr Handle; internal readonly string ProcessName; internal readonly string Title;
        internal ForegroundInfo(IntPtr handle, string process, string title) { Handle = handle; ProcessName = process; Title = title; }
    }
    internal static class NativeWindowReader
    {
        [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { internal uint cbSize; internal uint dwTime; }
        [StructLayout(LayoutKind.Sequential)] private struct RECT { internal int Left, Top, Right, Bottom; }
        private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int count);
        [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out RECT rectangle);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
        internal static ForegroundInfo Read(int idleMinutes)
        {
            IntPtr window = GetForegroundWindow(); ForegroundInfo result = MediaSessionReader.Enrich(ReadWindow(window)); if (result == null) return null;
            if (GetIdleTime().TotalMinutes >= idleMinutes && !(AppClassifier.IsPassiveMedia(result.ProcessName, result.Title) && MediaSessionReader.IsPlaying(result.ProcessName, AppClassifier.DisplayName(result.ProcessName, result.Title)))) return null;
            return result;
        }

        internal static List<ForegroundInfo> ReadVisibleWindows()
        {
            var result = new List<ForegroundInfo>();
            EnumWindows(delegate(IntPtr window, IntPtr parameter)
            {
                if (!IsWindowVisible(window) || IsIconic(window) || (GetWindowLong(window, -20) & 0x80) != 0) return true;
                RECT rectangle; if (!GetWindowRect(window, out rectangle) || rectangle.Right - rectangle.Left < 100 || rectangle.Bottom - rectangle.Top < 60) return true;
                try { int cloaked; if (DwmGetWindowAttribute(window, 14, out cloaked, 4) == 0 && cloaked != 0) return true; } catch { }
                ForegroundInfo info = MediaSessionReader.Enrich(ReadWindow(window)); if (info != null) result.Add(info); return true;
            }, IntPtr.Zero);
            return result;
        }

        private static ForegroundInfo ReadWindow(IntPtr window)
        {
            if (window == IntPtr.Zero) return null; int length = Math.Max(1, Math.Min(4095, GetWindowTextLength(window))); var title = new StringBuilder(length + 1); GetWindowText(window, title, title.Capacity); string text = title.ToString().Trim(); if (text.Length == 0) return null;
            uint pid; GetWindowThreadProcessId(window, out pid); if (pid == 0) return null;
            try { using (Process p = Process.GetProcessById((int)pid)) return new ForegroundInfo(window, p.ProcessName, text); } catch { return null; }
        }
        internal static TimeSpan GetIdleTime() { var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO)) }; if (!GetLastInputInfo(ref info)) return TimeSpan.Zero; return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime)); }
    }
}
