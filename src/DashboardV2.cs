using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace LbcTimer
{
    internal static class UiTheme
    {
        internal static readonly Color Canvas = Color.FromArgb(246, 248, 251);
        internal static readonly Color Surface = Color.White;
        internal static readonly Color Ink = Color.FromArgb(31, 38, 49);
        internal static readonly Color InkSoft = Color.FromArgb(91, 103, 120);
        internal static readonly Color Muted = Color.FromArgb(133, 144, 159);
        internal static readonly Color Blue = Color.FromArgb(91, 135, 226);
        internal static readonly Color BluePale = Color.FromArgb(229, 237, 253);
        internal static readonly Color Border = Color.FromArgb(226, 231, 238);
        internal static readonly Color BorderStrong = Color.FromArgb(211, 219, 230);
        internal static readonly Color Input = Color.FromArgb(243, 246, 250);
        internal static readonly Color Grid = Color.FromArgb(235, 239, 244);
        internal static readonly Color GridStrong = Color.FromArgb(216, 222, 230);
        internal static readonly Color Sleep = Color.FromArgb(248, 249, 251);

        internal static Font Font(float size, FontStyle style) { return new Font("Microsoft YaHei UI", size, style, GraphicsUnit.Point); }
        internal static int LineHeight(float size, FontStyle style)
        {
            using (Font font = Font(size, style)) return TextRenderer.MeasureText("时间Hg", font, new Size(2000, 200), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Height;
        }
        internal static void DrawFittedText(Graphics g, string text, Rectangle bounds, Color color, float preferredSize, float minimumSize, FontStyle style, TextFormatFlags flags)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            string value = text ?? string.Empty;
            for (float size = preferredSize; size >= minimumSize; size -= .5F)
            {
                using (Font font = Font(size, style))
                {
                    Size measured = TextRenderer.MeasureText(g, value, font, new Size(4096, bounds.Height), flags | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                    if (measured.Width <= bounds.Width && measured.Height <= bounds.Height)
                    {
                        TextRenderer.DrawText(g, value, font, bounds, color, flags | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                        return;
                    }
                }
            }
            using (Font font = Font(minimumSize, style)) TextRenderer.DrawText(g, value, font, bounds, color, flags | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
        internal static GraphicsPath RoundRect(Rectangle rectangle, int radius)
        {
            var path = new GraphicsPath();
            int diameter = Math.Max(2, radius * 2);
            path.AddArc(rectangle.Left, rectangle.Top, diameter, diameter, 180, 90);
            path.AddArc(rectangle.Right - diameter, rectangle.Top, diameter, diameter, 270, 90);
            path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(rectangle.Left, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure(); return path;
        }
        internal static void FillRound(Graphics g, Brush brush, Rectangle rectangle, int radius)
        {
            if (rectangle.Width <= radius * 2 || rectangle.Height <= radius * 2) { g.FillRectangle(brush, rectangle); return; }
            using (GraphicsPath path = RoundRect(rectangle, radius)) g.FillPath(brush, path);
        }
    }

    internal enum TimelineMode { Day, Week, Month }
    internal enum DashboardPage { Record, Focus, Analysis, Improvement }
    internal enum ToolbarGlyph { Day, Week, Month, Previous, Today, Next }
    internal enum NavGlyph { Record, Focus, Analysis, Improvement }

    internal static class DurationMath
    {
        internal static TimeSpan UniqueDuration(IEnumerable<ActivityRow> source)
        {
            List<ActivityRow> rows = source.Where(row => row.End > row.Start).OrderBy(row => row.Start).ToList(); if (rows.Count == 0) return TimeSpan.Zero;
            DateTime start = rows[0].Start; DateTime end = rows[0].End; double seconds = 0;
            foreach (ActivityRow row in rows.Skip(1))
            {
                if (row.Start <= end) { if (row.End > end) end = row.End; }
                else { seconds += (end - start).TotalSeconds; start = row.Start; end = row.End; }
            }
            seconds += (end - start).TotalSeconds; return TimeSpan.FromSeconds(seconds);
        }
    }

    internal sealed class DashboardForm : Form
    {
        private readonly Config config;
        private DateTime selectedDate;
        private DateTime weekEndDate;
        private TimelineMode viewMode = TimelineMode.Week;
        private TimelineItem selectedItem;
        private readonly Label pageTitle;
        private readonly Label pageSubtitle;
        private readonly Label periodLabel;
        private readonly NavButton recordNav;
        private readonly NavButton focusNav;
        private readonly NavButton analysisNav;
        private readonly NavButton improvementNav;
        private readonly Panel recordPage;
        private readonly Panel focusPage;
        private readonly Panel analysisPage;
        private readonly Panel improvementPage;
        private readonly Panel header;
        private readonly TimelineCanvas timeline;
        private readonly EventDetailsPanel details;
        private readonly SummaryCard focusMetric;
        private readonly SummaryCard parallelMetric;
        private readonly SummaryCard classifiedMetric;
        private readonly AnalysisDashboard analysisDashboard;
        private readonly ImprovementPanel improvementPanel;
        private readonly FocusTimerPanel focusTimerPanel;
        private readonly ViewModeSelector viewSelector;
        private readonly GlyphButton previousButton;
        private readonly GlyphButton todayButton;
        private readonly GlyphButton nextButton;
        private readonly CategoryTabs categoryTabs;
        private readonly SplitContainer shellSplit;
        private readonly SplitContainer contentSplit;
        private bool sidebarSizingProgrammatically;
        private bool sidebarUserSized;
        private bool followToday;
        private string selectedCategory;
        private bool categoryFilterActive;

        internal DashboardForm()
        {
            config = Config.Load(Program.ConfigPath);
            selectedDate = DateTime.Today;
            weekEndDate = selectedDate;
            followToday = true;
            Text = "LBC Timer · 柳比歇夫时间账本";
            Icon = AppIcon.Load();
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(1280, 760);
            Size = new Size(1480, 940);
            BackColor = UiTheme.Canvas;
            Font = UiTheme.Font(9.5F, FontStyle.Regular);

            shellSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, SplitterWidth = 7, Size = new Size(1200, 800), BackColor = UiTheme.Border };
            shellSplit.FixedPanel = FixedPanel.None; shellSplit.Panel1MinSize = 224; shellSplit.Panel2MinSize = 760; shellSplit.SplitterDistance = 248;
            shellSplit.Panel1.BackColor = Color.FromArgb(251, 252, 254);
            shellSplit.Panel2.BackColor = UiTheme.Canvas;
            var sidebar = shellSplit.Panel1;
            var brand = new Label { Text = "LBC TIMER", AutoSize = true, Font = UiTheme.Font(16F, FontStyle.Bold), ForeColor = UiTheme.Ink, Location = new Point(22, 24) };
            var brandSub = new Label { Text = "本地时间使用账本", AutoSize = true, Font = UiTheme.Font(9F, FontStyle.Regular), ForeColor = UiTheme.Muted, Location = new Point(23, 59) };
            recordNav = new NavButton("时间记录", NavGlyph.Record) { Location = new Point(12, 102), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            focusNav = new NavButton("专注节奏", NavGlyph.Focus) { Location = new Point(12, 158), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            analysisNav = new NavButton("数据分析", NavGlyph.Analysis) { Location = new Point(12, 214), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            improvementNav = new NavButton("改进", NavGlyph.Improvement) { Location = new Point(12, 270), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            recordNav.Click += delegate { ShowPage(DashboardPage.Record); };
            focusNav.Click += delegate { ShowPage(DashboardPage.Focus); };
            analysisNav.Click += delegate { ShowPage(DashboardPage.Analysis); };
            improvementNav.Click += delegate { ShowPage(DashboardPage.Improvement); };
            var sourceTitle = new Label { Text = "数据源", AutoSize = true, ForeColor = UiTheme.Muted, Font = UiTheme.Font(8.5F, FontStyle.Regular) };
            var sourceNote = new Label { Text = "●  Windows 本机\n○  手机（预留）\n○  平板（预留）", AutoSize = false, Height = 76, ForeColor = UiTheme.InkSoft, Font = UiTheme.Font(8.5F, FontStyle.Regular) };
            var privacy = new Label { Text = "仅保存在本机", AutoSize = true, ForeColor = UiTheme.Muted, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
            sidebar.Controls.AddRange(new Control[] { brand, brandSub, recordNav, focusNav, analysisNav, improvementNav, sourceTitle, sourceNote, privacy });
            sidebar.Resize += delegate
            {
                int navWidth = Math.Max(180, sidebar.ClientSize.Width - 24);
                int navHeight = Math.Max(44, Math.Min(62, 44 + (sidebar.ClientSize.Width - 220) / 7));
                recordNav.Size = new Size(navWidth, navHeight);
                focusNav.Size = new Size(navWidth, navHeight);
                analysisNav.Size = new Size(navWidth, navHeight);
                improvementNav.Size = new Size(navWidth, navHeight);
                focusNav.Top = recordNav.Bottom + 8;
                analysisNav.Top = focusNav.Bottom + 8;
                improvementNav.Top = analysisNav.Bottom + 8;
                sourceTitle.Location = new Point(23, Math.Max(improvementNav.Bottom + 28, sidebar.ClientSize.Height - 172));
                sourceNote.Location = new Point(23, sourceTitle.Bottom + 10); sourceNote.Width = Math.Max(150, sidebar.ClientSize.Width - 38);
                privacy.Location = new Point(23, sidebar.ClientSize.Height - 34);
            };

            header = new Panel { Dock = DockStyle.Top, Height = 136, BackColor = UiTheme.Surface };
            var headerRule = new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = UiTheme.Border };
            pageTitle = new Label { Text = "时间账本", AutoSize = true, Font = UiTheme.Font(17F, FontStyle.Bold), ForeColor = UiTheme.Ink };
            pageSubtitle = new Label { Text = "自动记录 · 本地分析", AutoSize = true, Font = UiTheme.Font(8.3F, FontStyle.Regular), ForeColor = UiTheme.Muted };
            viewSelector = new ViewModeSelector();
            previousButton = new GlyphButton(ToolbarGlyph.Previous, "上一周期");
            todayButton = new GlyphButton(ToolbarGlyph.Today, "今天");
            nextButton = new GlyphButton(ToolbarGlyph.Next, "下一周期");
            periodLabel = new Label { Width = 290, Height = 40, TextAlign = ContentAlignment.MiddleRight, Font = UiTheme.Font(10.5F, FontStyle.Bold), ForeColor = UiTheme.Ink, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            header.Controls.AddRange(new Control[] { pageTitle, pageSubtitle, viewSelector, previousButton, todayButton, nextButton, periodLabel, headerRule });
            header.Resize += delegate { LayoutHeader(); };
            LayoutHeader();
            viewSelector.ModeChanged += delegate(object sender, TimelineModeEventArgs e) { SetView(e.Mode); };
            previousButton.Click += delegate { MovePeriod(-1); };
            todayButton.Click += delegate { selectedDate = DateTime.Today; weekEndDate = selectedDate; followToday = true; Reload(true); };
            nextButton.Click += delegate { MovePeriod(1); };

            recordPage = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Canvas };
            var categoryBar = new Panel { Dock = DockStyle.Top, Height = 62, Padding = new Padding(18, 8, 18, 6), BackColor = UiTheme.Canvas };
            categoryTabs = new CategoryTabs { Dock = DockStyle.Fill };
            categoryTabs.CategoryChanged += delegate(object sender, CategoryChangedEventArgs e) { categoryFilterActive = e.IsActive; selectedCategory = e.IsActive ? e.Category : null; selectedItem = null; Reload(false); };
            categoryBar.Controls.Add(categoryTabs);
            var metrics = new TableLayoutPanel { Dock = DockStyle.Top, Height = 108, Padding = new Padding(18, 13, 18, 11), ColumnCount = 3, BackColor = UiTheme.Canvas };
            metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34F));
            focusMetric = new SummaryCard("本周前台专注", UiTheme.Blue);
            parallelMetric = new SummaryCard("本周并行记录", Color.FromArgb(129, 112, 198));
            classifiedMetric = new SummaryCard("已归类占比", Color.FromArgb(65, 151, 126));
            metrics.Controls.Add(focusMetric, 0, 0); metrics.Controls.Add(parallelMetric, 1, 0); metrics.Controls.Add(classifiedMetric, 2, 0);

            var contentHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 0, 18, 18), BackColor = UiTheme.Canvas };
            contentSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, SplitterWidth = 6, Size = new Size(1000, 700), BackColor = UiTheme.Border };
            contentSplit.FixedPanel = FixedPanel.Panel2; contentSplit.SplitterDistance = 650; contentSplit.Panel1MinSize = 620; contentSplit.Panel2MinSize = 320;
            contentSplit.Panel1.Padding = new Padding(0, 0, 6, 0); contentSplit.Panel2.Padding = new Padding(6, 0, 0, 0);
            var timelineCard = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Surface };
            timeline = new TimelineCanvas { Dock = DockStyle.Fill };
            timeline.ItemSelected += delegate(object sender, TimelineItemEventArgs e) { selectedItem = e.Item; details.ShowItem(e.Item); };
            timeline.DaySelected += delegate(object sender, DateEventArgs e)
            {
                selectedDate = e.Date; followToday = selectedDate.Date == DateTime.Today; selectedItem = null; List<ActivityRow> dayRows = ActivityReader.Read(selectedDate, true); if (categoryFilterActive && !string.IsNullOrEmpty(selectedCategory)) dayRows = dayRows.Where(row => string.Equals(row.Category, selectedCategory, StringComparison.Ordinal)).ToList(); details.ShowDay(selectedDate, dayRows); timeline.SelectedDate = selectedDate;
                timeline.FollowCurrentTime = RecordingState.GetDecision(DateTime.Now, config).ShouldRecord;
                if (selectedDate.Date == DateTime.Today) timeline.RefreshData(true); else timeline.Invalidate();
            };
            timelineCard.Controls.Add(timeline);
            details = new EventDetailsPanel { Dock = DockStyle.Fill };
            details.ToggleRequested += delegate { ToggleRecording(); };
            details.CorrectionRequested += delegate(object sender, TimelineItemEventArgs e) { CorrectLabel(e.Item); };
            contentSplit.Panel1.Controls.Add(timelineCard); contentSplit.Panel2.Controls.Add(details); contentHost.Controls.Add(contentSplit);
            bool detailSplitReady = false;
            contentHost.Resize += delegate
            {
                if (!detailSplitReady && contentSplit.ClientSize.Width > 920)
                {
                    contentSplit.SplitterDistance = Math.Max(contentSplit.Panel1MinSize, contentSplit.ClientSize.Width - 380); detailSplitReady = true;
                }
            };
            recordPage.Controls.Add(contentHost); recordPage.Controls.Add(metrics); recordPage.Controls.Add(categoryBar);

            focusPage = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Canvas, Visible = false };
            focusTimerPanel = new FocusTimerPanel { Dock = DockStyle.Fill };
            focusPage.Controls.Add(focusTimerPanel);

            analysisPage = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Canvas, Visible = false, Padding = new Padding(18), AutoScroll = true };
            analysisDashboard = new AnalysisDashboard { Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            analysisDashboard.PendingClassificationRequested += delegate(object sender, TimelineItemEventArgs e) { CorrectLabel(e.Item); };
            analysisPage.Controls.Add(analysisDashboard);

            improvementPage = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Canvas, Visible = false, Padding = new Padding(18) };
            improvementPanel = new ImprovementPanel { Dock = DockStyle.Fill };
            improvementPage.Controls.Add(improvementPanel);
            analysisPage.Resize += delegate
            {
                int available = Math.Max(640, analysisPage.ClientSize.Height - analysisPage.Padding.Vertical);
                analysisDashboard.Location = new Point(analysisPage.Padding.Left, analysisPage.Padding.Top);
                analysisDashboard.Size = new Size(Math.Max(760, analysisPage.ClientSize.Width - analysisPage.Padding.Horizontal), Math.Max(AnalysisDashboard.MinimumContentHeight, available));
            };

            var main = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Canvas };
            main.Controls.Add(recordPage); main.Controls.Add(focusPage); main.Controls.Add(analysisPage); main.Controls.Add(improvementPage); main.Controls.Add(header);
            shellSplit.Panel2.Controls.Add(main); Controls.Add(shellSplit);

            shellSplit.SplitterMoved += delegate { if (!sidebarSizingProgrammatically) sidebarUserSized = true; };
            Resize += delegate { if (!sidebarUserSized) ResizeSidebarForWindow(); };
            Shown += delegate { ResizeSidebarForWindow(); ShowPage(DashboardPage.Record); Reload(true); UpdateToggle(); };
            var refresh = new System.Windows.Forms.Timer { Interval = 5000 };
            refresh.Tick += delegate { Reload(false); UpdateToggle(); };
            refresh.Start();
        }

        private void SetView(TimelineMode mode)
        {
            if (viewMode == mode) return;
            if (mode == TimelineMode.Week) weekEndDate = selectedDate.Date;
            viewMode = mode; selectedItem = null; Reload(true);
        }

        private void ResizeSidebarForWindow()
        {
            if (shellSplit == null || shellSplit.ClientSize.Width <= 0) return;
            int maximum = shellSplit.ClientSize.Width - shellSplit.Panel2MinSize - shellSplit.SplitterWidth;
            int desired = Math.Max(240, Math.Min(340, ClientSize.Width / 7));
            desired = Math.Max(shellSplit.Panel1MinSize, Math.Min(maximum, desired));
            if (desired <= 0 || shellSplit.SplitterDistance == desired) return;
            sidebarSizingProgrammatically = true;
            try { shellSplit.SplitterDistance = desired; }
            finally { sidebarSizingProgrammatically = false; }
        }

        private void LayoutHeader()
        {
            pageTitle.Location = new Point(24, 13);
            pageSubtitle.Location = new Point(25, pageTitle.Bottom + 2);
            int toolbarTop = pageSubtitle.Bottom + 10;
            viewSelector.Location = new Point(24, toolbarTop);
            previousButton.Location = new Point(218, toolbarTop);
            todayButton.Location = new Point(260, toolbarTop);
            nextButton.Location = new Point(302, toolbarTop);
            periodLabel.Location = new Point(Math.Max(360, header.ClientSize.Width - periodLabel.Width - 24), toolbarTop - 1);
            int requiredHeight = viewSelector.Visible ? toolbarTop + viewSelector.Height + 12 : pageSubtitle.Bottom + 14;
            if (header.Height != requiredHeight) header.Height = requiredHeight;
        }

        internal void PreparePreview(TimelineMode mode, bool analysis, bool showSelectedDetail)
        {
            viewMode = mode; selectedDate = DateTime.Today; weekEndDate = selectedDate; selectedItem = null; ShowPage(analysis ? DashboardPage.Analysis : DashboardPage.Record); Reload(true);
            if (showSelectedDetail) ShowPreviewSelection();
            Refresh();
        }

        internal void PrepareImprovementPreview(TimelineMode mode)
        {
            viewMode = mode; selectedDate = DateTime.Today; weekEndDate = selectedDate; selectedItem = null; ShowPage(DashboardPage.Improvement); Reload(true); Refresh();
        }

        internal void PrepareAnalysisTrendPreview(string category)
        {
            ShowPage(DashboardPage.Analysis); analysisDashboard.SelectTrendCategory(category); Refresh();
        }

        internal void PrepareFocusPreview()
        {
            ShowPage(DashboardPage.Focus); Refresh();
        }

        internal string FocusNavigationProbe()
        {
            return "record_selected=" + recordNav.Selected + " record_focused=" + recordNav.Focused + " focus_selected=" + focusNav.Selected + " focus_focused=" + focusNav.Focused;
        }

        internal void PrepareCategoryPreview(string category)
        {
            categoryFilterActive = true; selectedCategory = category; selectedItem = null; ShowPage(DashboardPage.Record); Reload(false); Refresh();
        }

        private void ShowPreviewSelection()
        {
            List<ActivityRow> rows = ActivityReader.Read(selectedDate, true).Where(r => !r.IsBackground).ToList();
            List<TimelineItem> valid = TimelineCanvas.BuildWeekItems(rows).Where(candidate => !candidate.IsBackground).ToList();
            TimelineItem selectedPreview = valid.FirstOrDefault(value => value.Activity != null && value.Activity.Contains("观看")) ?? valid.FirstOrDefault();
            if (selectedPreview == null) return;
            selectedItem = selectedPreview; details.ShowItem(selectedPreview);
        }

        private void MovePeriod(int direction)
        {
            if (viewMode == TimelineMode.Day) selectedDate = selectedDate.AddDays(direction);
            else if (viewMode == TimelineMode.Week) { weekEndDate = weekEndDate.AddDays(direction * 7); selectedDate = weekEndDate; }
            else selectedDate = selectedDate.AddMonths(direction);
            followToday = selectedDate.Date == DateTime.Today;
            selectedItem = null; Reload(true);
        }

        private void ShowPage(DashboardPage page)
        {
            bool record = page == DashboardPage.Record; bool focus = page == DashboardPage.Focus; bool analysis = page == DashboardPage.Analysis; bool improvement = page == DashboardPage.Improvement;
            recordPage.Visible = record; focusPage.Visible = focus; analysisPage.Visible = analysis; improvementPage.Visible = improvement;
            recordNav.Selected = record; focusNav.Selected = focus; analysisNav.Selected = analysis; improvementNav.Selected = improvement;
            bool navigationHadFocus = recordNav.Focused || focusNav.Focused || analysisNav.Focused || improvementNav.Focused;
            if (navigationHadFocus)
            {
                NavButton selectedNavigation = record ? recordNav : focus ? focusNav : analysis ? analysisNav : improvementNav;
                selectedNavigation.Focus();
            }
            pageTitle.Text = record ? "时间账本" : focus ? "专注节奏" : analysis ? "时间分析" : "改进建议";
            pageSubtitle.Text = focus ? "基于真实学习记录 · 渐进调整" : record ? "自动记录 · 本地分析" : analysis ? "看见节奏 · 不评判自己" : "把数据变成下一步";
            viewSelector.Visible = !focus; previousButton.Visible = !focus; todayButton.Visible = !focus; nextButton.Visible = !focus; periodLabel.Visible = !focus;
            LayoutHeader();
            if (analysis) analysisDashboard.BeginReveal();
            if (!focus) Reload(false);
        }

        private void Reload(bool resetScroll)
        {
            DateTime currentToday = DateTime.Today;
            DateTime refreshedDate = ResolveRefreshDate(selectedDate, followToday, currentToday);
            if (refreshedDate != selectedDate) { selectedDate = refreshedDate; selectedItem = null; resetScroll = true; }
            if (viewMode == TimelineMode.Week && followToday) weekEndDate = refreshedDate.Date;
            DateTime start; DateTime end;
            if (viewMode == TimelineMode.Day) { start = selectedDate.Date; end = start.AddDays(1); }
            else if (viewMode == TimelineMode.Week) { start = RollingWeekStart(weekEndDate); end = weekEndDate.Date.AddDays(1); }
            else { start = new DateTime(selectedDate.Year, selectedDate.Month, 1); end = start.AddMonths(1); }
            var rows = new List<ActivityRow>();
            for (DateTime date = start; date < end; date = date.AddDays(1)) rows.AddRange(ActivityReader.Read(date, true));

            categoryTabs.SetData(rows.Where(row => !row.IsBackground), selectedCategory, categoryFilterActive);
            List<ActivityRow> visibleRows = !categoryFilterActive || string.IsNullOrEmpty(selectedCategory) ? rows : rows.Where(row => string.Equals(row.Category, selectedCategory, StringComparison.Ordinal)).ToList();

            timeline.Mode = viewMode; timeline.PeriodStart = start; timeline.SelectedDate = selectedDate; timeline.Rows = visibleRows;
            timeline.FollowCurrentTime = RecordingState.GetDecision(DateTime.Now, config).ShouldRecord;
            timeline.RefreshData(resetScroll);
            analysisDashboard.SetData(viewMode, start, end, rows);
            improvementPanel.SetPeriod(viewMode, start, end, rows);

            TimeSpan focus = TimeSpan.FromSeconds(rows.Where(r => !r.IsBackground).Sum(r => r.Duration.TotalSeconds));
            List<ActivityRow> backgroundRows = rows.Where(r => r.IsBackground).ToList(); TimeSpan parallel = DurationMath.UniqueDuration(backgroundRows); TimeSpan parallelAccumulated = TimeSpan.FromSeconds(backgroundRows.Sum(r => r.Duration.TotalSeconds));
            double classified = focus.TotalSeconds <= 0 ? 0 : rows.Where(r => !r.IsBackground && r.Category != "待归类").Sum(r => r.Duration.TotalSeconds) / focus.TotalSeconds;
            string prefix = viewMode == TimelineMode.Day ? "当日" : viewMode == TimelineMode.Week ? "近7天" : "本月";
            if (!categoryFilterActive || string.IsNullOrEmpty(selectedCategory))
            {
                focusMetric.Caption = prefix + "前台专注"; focusMetric.Value = FormatDuration(focus);
                parallelMetric.Caption = prefix + "后台覆盖"; parallelMetric.Value = FormatDuration(parallel) + " · 累计" + FormatDuration(parallelAccumulated);
                classifiedMetric.Caption = "已归类占比"; classifiedMetric.Value = classified.ToString("P0");
            }
            else
            {
                List<ActivityRow> categoryRows = visibleRows.Where(row => !row.IsBackground).ToList(); TimeSpan categoryTotal = TimeSpan.FromSeconds(categoryRows.Sum(row => row.Duration.TotalSeconds));
                List<ActivityRow> categoryBackground = visibleRows.Where(row => row.IsBackground).ToList(); TimeSpan categoryParallel = DurationMath.UniqueDuration(categoryBackground);
                focusMetric.Caption = selectedCategory + " · " + prefix + "累计"; focusMetric.Value = FormatDuration(categoryTotal);
                parallelMetric.Caption = selectedCategory + " · 后台覆盖"; parallelMetric.Value = FormatDuration(categoryParallel);
                classifiedMetric.Caption = "占全部专注"; classifiedMetric.Value = (focus.TotalSeconds <= 0 ? 0 : categoryTotal.TotalSeconds / focus.TotalSeconds).ToString("P0");
            }
            if (viewMode == TimelineMode.Day) periodLabel.Text = selectedDate.ToString("yyyy年MM月dd日 dddd", new CultureInfo("zh-CN"));
            else if (viewMode == TimelineMode.Week) periodLabel.Text = start.ToString("MM月dd日") + " — " + end.AddDays(-1).ToString("MM月dd日");
            else periodLabel.Text = start.ToString("yyyy年MM月");
            viewSelector.SelectedMode = viewMode;
            if (selectedItem == null)
            {
                List<ActivityRow> dayRows = ActivityReader.Read(selectedDate, true);
                if (categoryFilterActive && !string.IsNullOrEmpty(selectedCategory)) dayRows = dayRows.Where(row => string.Equals(row.Category, selectedCategory, StringComparison.Ordinal)).ToList();
                details.ShowDay(selectedDate, dayRows);
            }
        }

        internal static DateTime ResolveRefreshDate(DateTime selected, bool shouldFollowToday, DateTime currentToday)
        {
            return shouldFollowToday ? currentToday.Date : selected;
        }

        private void ToggleRecording()
        {
            RecordingDecision decision = RecordingState.GetDecision(DateTime.Now, config);
            if (decision.ShouldRecord && !RecorderHealth.IsResponsive(DateTime.Now, config.SampleSeconds))
            {
                Program.EnsureRecorderRunning(); UpdateToggle(); return;
            }
            RecordingState.SetMode(decision.ShouldRecord ? "paused" : (decision.IsSleep ? "forced" : "auto"));
            UpdateToggle();
        }

        private void CorrectLabel(TimelineItem item)
        {
            if (item == null || item.Sources.Count == 0) return;
            using (var dialog = new LabelCorrectionDialog(item.Category, item.Activity))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try { LabelOverrides.Save(item.Sources, dialog.SelectedCategory, dialog.ActivityName); selectedItem = null; Reload(false); }
                catch (Exception error) { AppLog.Error("Save label correction", error); MessageBox.Show(this, "更正未保存，请查看 data\\errors.log。", "LBC Timer", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            }
        }

        private void UpdateToggle() { details.SetRecordingState(RecordingState.GetDecision(DateTime.Now, config), RecorderHealth.IsResponsive(DateTime.Now, config.SampleSeconds)); }
        internal static DateTime RollingWeekStart(DateTime endDate) { return endDate.Date.AddDays(-6); }
        internal static string FormatDuration(TimeSpan value)
        {
            if (value.TotalHours >= 1) return ((int)value.TotalHours) + "小时" + value.Minutes + "分";
            if (value.TotalMinutes >= 1) return Math.Max(1, (int)Math.Round(value.TotalMinutes)) + "分钟";
            return Math.Max(0, (int)Math.Round(value.TotalSeconds)) + "秒";
        }
    }

    internal sealed class NavButton : Control
    {
        private readonly string caption; private readonly NavGlyph glyph; private bool selected; private bool hover;
        internal bool Selected { get { return selected; } set { selected = value; Invalidate(); } }
        internal NavButton(string text, NavGlyph icon) { caption = text; glyph = icon; Size = new Size(188, 46); Cursor = Cursors.Hand; TabStop = true; AccessibleName = text; }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) Focus(); base.OnMouseDown(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { OnClick(EventArgs.Empty); e.Handled = true; }
            base.OnKeyDown(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle box = new Rectangle(0, 0, Width - 1, Height - 1);
            if (selected || hover) using (var b = new SolidBrush(selected ? UiTheme.BluePale : Color.FromArgb(246, 248, 251))) UiTheme.FillRound(g, b, box, 7);
            Color color = selected ? UiTheme.Blue : UiTheme.InkSoft;
            float scale = Math.Max(0F, Math.Min(1F, (Width - 210F) / 130F));
            int iconSize = (int)Math.Round(16 + scale * 5); int iconLeft = 16 + (int)(scale * 3); int iconTop = (Height - iconSize) / 2;
            using (var p = new Pen(color, 1.6F))
            {
                Rectangle icon = new Rectangle(iconLeft, iconTop, iconSize, iconSize);
                if (glyph == NavGlyph.Analysis)
                {
                    g.DrawLine(p, icon.Left + 2, icon.Bottom - 2, icon.Left + 2, icon.Top + iconSize * 3 / 5);
                    g.DrawLine(p, icon.Left + iconSize / 2, icon.Bottom - 2, icon.Left + iconSize / 2, icon.Top + iconSize / 3);
                    g.DrawLine(p, icon.Right - 2, icon.Bottom - 2, icon.Right - 2, icon.Top + 1);
                }
                else if (glyph == NavGlyph.Focus)
                {
                    g.DrawEllipse(p, icon.Left + 2, icon.Top + 4, iconSize - 4, iconSize - 5);
                    g.DrawLine(p, icon.Left + iconSize / 2, icon.Top + 4, icon.Left + iconSize / 2 - 3, icon.Top + 1);
                    g.DrawLine(p, icon.Left + iconSize / 2, icon.Top + 4, icon.Left + iconSize / 2 + 4, icon.Top + 1);
                    g.DrawLine(p, icon.Left + iconSize / 2, icon.Top + iconSize / 2 + 2, icon.Left + iconSize / 2, icon.Top + 7);
                    g.DrawLine(p, icon.Left + iconSize / 2, icon.Top + iconSize / 2 + 2, icon.Right - 5, icon.Top + iconSize / 2 + 2);
                }
                else if (glyph == NavGlyph.Improvement)
                {
                    g.DrawEllipse(p, icon.Left + 3, icon.Top + 1, iconSize - 6, iconSize - 6);
                    g.DrawLine(p, icon.Left + iconSize / 2, icon.Bottom - 5, icon.Left + iconSize / 2, icon.Bottom - 1);
                    g.DrawLine(p, icon.Left + iconSize / 2 - 3, icon.Bottom - 1, icon.Left + iconSize / 2 + 3, icon.Bottom - 1);
                }
                else
                {
                    Rectangle clock = Rectangle.Inflate(icon, -1, -1);
                    float centerX = clock.Left + clock.Width / 2F;
                    float centerY = clock.Top + clock.Height / 2F;
                    g.DrawEllipse(p, clock);
                    g.DrawLine(p, centerX, centerY, centerX, clock.Top + clock.Height * .25F);
                    g.DrawLine(p, centerX, centerY, clock.Left + clock.Width * .72F, clock.Top + clock.Height * .62F);
                }
            }
            float fontSize = 9.4F + scale * 3.4F + Math.Max(0, Height - 46) * .035F;
            using (var f = UiTheme.Font(fontSize, selected ? FontStyle.Bold : FontStyle.Regular)) TextRenderer.DrawText(g, caption, f, new Rectangle(iconLeft + iconSize + 14, 0, Width - iconLeft - iconSize - 22, Height), color, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(box, -3, -3));
        }
    }

    internal sealed class GlyphButton : Control
    {
        private readonly ToolbarGlyph glyph; private readonly ToolTip tip; private bool hover; private bool selected;
        internal bool Selected { get { return selected; } set { selected = value; Invalidate(); } }
        internal GlyphButton(ToolbarGlyph glyphValue, string accessible)
        {
            glyph = glyphValue; Size = new Size(40, 38); Cursor = Cursors.Hand; AccessibleName = accessible; TabStop = true;
            tip = new ToolTip(); tip.SetToolTip(this, accessible);
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; Rectangle box = new Rectangle(1, 1, Width - 3, Height - 3);
            if (selected || hover) using (var b = new SolidBrush(selected ? UiTheme.Blue : Color.FromArgb(242, 245, 249))) UiTheme.FillRound(g, b, box, 7);
            Color color = selected ? Color.White : UiTheme.Ink;
            using (var p = new Pen(color, 1.7F))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                if (glyph == ToolbarGlyph.Previous || glyph == ToolbarGlyph.Next)
                {
                    int cx = Width / 2;
                    if (glyph == ToolbarGlyph.Previous) { g.DrawLine(p, cx + 3, 11, cx - 3, 19); g.DrawLine(p, cx - 3, 19, cx + 3, 27); }
                    else { g.DrawLine(p, cx - 3, 11, cx + 3, 19); g.DrawLine(p, cx + 3, 19, cx - 3, 27); }
                }
                else if (glyph == ToolbarGlyph.Today)
                {
                    g.DrawEllipse(p, 14, 13, 12, 12);
                    for (int i = 0; i < 8; i++) { double a = i * Math.PI / 4; g.DrawLine(p, 20 + (int)(Math.Cos(a) * 9), 19 + (int)(Math.Sin(a) * 9), 20 + (int)(Math.Cos(a) * 12), 19 + (int)(Math.Sin(a) * 12)); }
                }
                else
                {
                    Rectangle icon = new Rectangle(11, 9, 18, 20); g.DrawRectangle(p, icon);
                    if (glyph == ToolbarGlyph.Day) { g.DrawLine(p, 12, 14, 28, 14); g.DrawLine(p, 14, 24, 26, 24); }
                    else if (glyph == ToolbarGlyph.Week) { g.DrawLine(p, 17, 10, 17, 28); g.DrawLine(p, 23, 10, 23, 28); }
                    else { g.DrawLine(p, 12, 15, 28, 15); g.DrawLine(p, 17, 16, 17, 28); g.DrawLine(p, 23, 16, 23, 28); g.DrawLine(p, 12, 21, 28, 21); }
                }
            }
        }
    }

    internal sealed class TimelineModeEventArgs : EventArgs
    {
        internal readonly TimelineMode Mode;
        internal TimelineModeEventArgs(TimelineMode mode) { Mode = mode; }
    }

    internal sealed class ViewModeSelector : Control
    {
        private TimelineMode selectedMode = TimelineMode.Week;
        private int hoverIndex = -1;
        internal event EventHandler<TimelineModeEventArgs> ModeChanged;
        internal TimelineMode SelectedMode { get { return selectedMode; } set { selectedMode = value; Invalidate(); } }
        internal ViewModeSelector() { Size = new Size(180, 38); Cursor = Cursors.Hand; TabStop = true; AccessibleName = "时间视图"; DoubleBuffered = true; }
        protected override void OnMouseMove(MouseEventArgs e) { hoverIndex = Math.Max(0, Math.Min(2, e.X / 60)); Invalidate(); base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hoverIndex = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e); TimelineMode next = (TimelineMode)Math.Max(0, Math.Min(2, e.X / 60));
            if (next != selectedMode) { selectedMode = next; Invalidate(); if (ModeChanged != null) ModeChanged(this, new TimelineModeEventArgs(next)); }
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right)
            {
                int next = Math.Max(0, Math.Min(2, (int)selectedMode + (e.KeyCode == Keys.Left ? -1 : 1)));
                selectedMode = (TimelineMode)next; Invalidate(); if (ModeChanged != null) ModeChanged(this, new TimelineModeEventArgs(selectedMode)); e.Handled = true;
            }
            base.OnKeyDown(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; Rectangle outer = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var b = new SolidBrush(Color.FromArgb(247, 249, 252))) UiTheme.FillRound(g, b, outer, 9);
            using (var p = new Pen(UiTheme.Border)) using (var path = UiTheme.RoundRect(outer, 9)) g.DrawPath(p, path);
            string[] labels = { "日", "周", "月" };
            for (int i = 0; i < 3; i++)
            {
                Rectangle cell = new Rectangle(i * 60 + 3, 3, 54, Height - 7); bool chosen = i == (int)selectedMode;
                if (chosen || hoverIndex == i) using (var b = new SolidBrush(chosen ? UiTheme.BluePale : Color.FromArgb(241, 244, 248))) UiTheme.FillRound(g, b, cell, 7);
                using (var f = UiTheme.Font(9F, chosen ? FontStyle.Bold : FontStyle.Regular)) TextRenderer.DrawText(g, labels[i], f, cell, chosen ? UiTheme.Blue : UiTheme.InkSoft, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(outer, -3, -3));
        }
    }

    internal sealed class CategoryChangedEventArgs : EventArgs
    {
        internal readonly string Category; internal readonly bool IsActive;
        internal CategoryChangedEventArgs(string category, bool isActive) { Category = category; IsActive = isActive; }
    }

    internal sealed class CategoryTab
    {
        internal string Name; internal TimeSpan Duration;
        internal CategoryTab(string name, TimeSpan duration) { Name = name; Duration = duration; }
    }

    internal sealed class CategoryTabs : Control
    {
        private readonly List<CategoryTab> tabs = new List<CategoryTab>();
        private readonly List<KeyValuePair<Rectangle, string>> hitRegions = new List<KeyValuePair<Rectangle, string>>();
        private string selectedCategory; private bool selectionActive; private int hoverIndex = -1;
        internal event EventHandler<CategoryChangedEventArgs> CategoryChanged;
        internal CategoryTabs() { Height = 48; BackColor = UiTheme.Surface; DoubleBuffered = true; Cursor = Cursors.Hand; TabStop = true; AccessibleName = "标签导航"; AccessibleDescription = "点击标签筛选时间记录，再次点击已选标签可取消筛选"; }

        internal void SetData(IEnumerable<ActivityRow> source, string selected, bool isActive)
        {
            selectedCategory = selected; selectionActive = isActive;
            List<ActivityRow> rows = source == null ? new List<ActivityRow>() : source.Where(row => row.End > row.Start).ToList();
            tabs.Clear(); tabs.Add(new CategoryTab(null, TimeSpan.FromSeconds(rows.Sum(row => row.Duration.TotalSeconds))));
            var groups = rows.GroupBy(row => row.Category ?? "待归类").Select(group => new CategoryTab(group.Key, TimeSpan.FromSeconds(group.Sum(row => row.Duration.TotalSeconds)))).ToList();
            if (!string.IsNullOrEmpty(selectedCategory) && !groups.Any(tab => tab.Name == selectedCategory)) groups.Add(new CategoryTab(selectedCategory, TimeSpan.Zero));
            string[] order = { "学习", "生产", "工作", "娱乐", "投资", "沟通", "整理", "待归类" };
            groups = groups.OrderBy(tab => { int index = Array.IndexOf(order, tab.Name); return index < 0 ? 100 : index; }).ThenBy(tab => tab.Name).ToList();
            tabs.AddRange(groups); Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int next = hitRegions.FindIndex(region => region.Key.Contains(e.Location)); if (next != hoverIndex) { hoverIndex = next; Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { hoverIndex = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e); KeyValuePair<Rectangle, string> region = hitRegions.FirstOrDefault(value => value.Key.Contains(e.Location));
            if (region.Key.Width > 0) SelectCategory(region.Value);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (tabs.Count == 0) return;
            int current = selectionActive ? Math.Max(0, tabs.FindIndex(tab => tab.Name == selectedCategory)) : 0;
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right)
            {
                int next = Math.Max(0, Math.Min(tabs.Count - 1, current + (e.KeyCode == Keys.Left ? -1 : 1))); SelectCategory(tabs[next].Name); e.Handled = true;
            }
            else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { SelectCategory(tabs[current].Name); e.Handled = true; }
            else if (e.KeyCode == Keys.Escape && selectionActive) { SelectCategory(selectedCategory); e.Handled = true; }
            base.OnKeyDown(e);
        }
        private void SelectCategory(string category)
        {
            CategoryChangedEventArgs next = ResolveSelection(selectedCategory, selectionActive, category); selectedCategory = next.Category; selectionActive = next.IsActive; Invalidate();
            if (CategoryChanged != null) CategoryChanged(this, next);
        }
        internal static CategoryChangedEventArgs ResolveSelection(string currentCategory, bool isActive, string clickedCategory)
        {
            bool same = isActive && string.Equals(currentCategory, clickedCategory, StringComparison.Ordinal); return same ? new CategoryChangedEventArgs(null, false) : new CategoryChangedEventArgs(clickedCategory, true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; Rectangle outer = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var b = new SolidBrush(UiTheme.Surface)) UiTheme.FillRound(g, b, outer, 9);
            using (var p = new Pen(UiTheme.Border)) using (GraphicsPath path = UiTheme.RoundRect(outer, 9)) g.DrawPath(p, path);
            hitRegions.Clear(); if (tabs.Count == 0) return;
            int gap = 5; int available = Math.Max(1, Width - 16 - gap * (tabs.Count - 1)); int preferred = 94; int tabWidth = Math.Max(62, Math.Min(preferred, available / tabs.Count));
            int x = 8; int height = Height - 10;
            for (int i = 0; i < tabs.Count && x + 54 < Width; i++)
            {
                CategoryTab tab = tabs[i]; int width = Math.Min(tabWidth, Width - x - 7); Rectangle cell = new Rectangle(x, 5, width, height); bool chosen = selectionActive && tab.Name == selectedCategory; bool hover = i == hoverIndex;
                CategoryPalette palette = string.IsNullOrEmpty(tab.Name) ? CategoryPalette.For("全部", false) : CategoryPalette.For(tab.Name, false);
                if (chosen || hover) using (var b = new SolidBrush(chosen ? palette.Fill : Color.FromArgb(247, 249, 252))) UiTheme.FillRound(g, b, cell, 7);
                using (var dot = new SolidBrush(string.IsNullOrEmpty(tab.Name) ? UiTheme.Blue : palette.Accent)) g.FillEllipse(dot, cell.Left + 9, cell.Top + 11, 6, 6);
                string label = string.IsNullOrEmpty(tab.Name) ? "全部" : tab.Name;
                UiTheme.DrawFittedText(g, label, new Rectangle(cell.Left + 20, cell.Top + 5, cell.Width - 25, 18), chosen ? palette.Text : UiTheme.Ink, 8.6F, 7F, chosen ? FontStyle.Bold : FontStyle.Regular, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                using (var f = UiTheme.Font(7F, FontStyle.Regular)) TextRenderer.DrawText(g, ShortDuration(tab.Duration), f, new Rectangle(cell.Left + 20, cell.Top + 22, cell.Width - 25, 14), chosen ? palette.Text : UiTheme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                hitRegions.Add(new KeyValuePair<Rectangle, string>(cell, tab.Name)); x += width + gap;
            }
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(outer, -3, -3));
        }
        private static string ShortDuration(TimeSpan value)
        {
            if (value.TotalHours >= 10) return ((int)value.TotalHours) + "小时"; if (value.TotalHours >= 1) return ((int)value.TotalHours) + "时" + value.Minutes + "分"; return Math.Max(0, (int)Math.Round(value.TotalMinutes)) + "分钟";
        }
    }

    internal sealed class SummaryCard : Panel
    {
        private string caption; private string value = "—"; private readonly Color accent;
        internal string Caption { get { return caption; } set { caption = value; Invalidate(); } }
        internal string Value { get { return value; } set { this.value = value; Invalidate(); } }
        internal SummaryCard(string text, Color color) { caption = text; accent = color; Dock = DockStyle.Fill; Margin = new Padding(5, 0, 5, 0); DoubleBuffered = true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var b = new SolidBrush(UiTheme.Surface)) UiTheme.FillRound(g, b, r, 7);
            using (var p = new Pen(UiTheme.Border)) using (var path = UiTheme.RoundRect(r, 8)) g.DrawPath(p, path);
            using (var b = new SolidBrush(accent)) UiTheme.FillRound(g, b, new Rectangle(14, 14, 3, Height - 28), 2);
            using (var f = UiTheme.Font(8.3F, FontStyle.Regular)) TextRenderer.DrawText(g, caption, f, new Rectangle(29, 12, Width - 42, 22), UiTheme.InkSoft, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            UiTheme.DrawFittedText(g, value, new Rectangle(28, 36, Width - 40, Height - 45), UiTheme.Ink, 15.5F, 10.5F, FontStyle.Bold, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class TimelineItem
    {
        internal DateTime Start; internal DateTime End; internal TimeSpan Duration; internal string Category; internal string Activity; internal string App; internal bool IsBackground; internal bool IsVisibleWindow; internal bool IsAggregate; internal string AggregationNote; internal readonly List<ActivityRow> Sources = new List<ActivityRow>();
        internal readonly List<TimelineGap> BridgedGaps = new List<TimelineGap>();
        internal static TimelineItem FromRow(ActivityRow row)
        {
            var item = new TimelineItem { Start = row.Start, End = row.End, Duration = row.Duration, Category = row.Category, Activity = row.Activity, App = row.App, IsBackground = row.IsBackground, IsVisibleWindow = row.IsVisibleWindow, IsAggregate = false }; item.Sources.Add(row); return item;
        }
    }
    internal sealed class TimelineGap { internal readonly DateTime Start; internal readonly DateTime End; internal TimelineGap(DateTime start, DateTime end) { Start = start; End = end; } }
    internal sealed class TimelineItemEventArgs : EventArgs { internal readonly TimelineItem Item; internal TimelineItemEventArgs(TimelineItem item) { Item = item; } }

    internal sealed class TimelineCanvas : Control
    {
        internal TimelineMode Mode;
        internal DateTime PeriodStart;
        internal DateTime SelectedDate;
        internal bool FollowCurrentTime;
        internal List<ActivityRow> Rows = new List<ActivityRow>();
        internal event EventHandler<DateEventArgs> DaySelected;
        internal event EventHandler<TimelineItemEventArgs> ItemSelected;
        private readonly VScrollBar scrollBar;
        private readonly List<KeyValuePair<Rectangle, TimelineItem>> hitRegions = new List<KeyValuePair<Rectangle, TimelineItem>>();
        private readonly List<KeyValuePair<Rectangle, DateTime>> dayRegions = new List<KeyValuePair<Rectangle, DateTime>>();
        private const int Gutter = 64;
        private const int Header = 58;
        private const double WeekMinimumTaskSeconds = 5D * 60D;
        internal static readonly TimeSpan BriefInterruptionWindow = TimeSpan.FromMinutes(2);
        private int hourHeight = 92;
        private TimelineMode configuredMode = (TimelineMode)(-1);
        private const int MinimumHourHeight = 72;
        private const int MaximumHourHeight = 420;

        internal TimelineCanvas()
        {
            DoubleBuffered = true; Cursor = Cursors.Hand; BackColor = UiTheme.Surface; SetStyle(ControlStyles.ResizeRedraw, true);
            scrollBar = new VScrollBar { Dock = DockStyle.Right, SmallChange = 46 };
            scrollBar.ValueChanged += delegate { Invalidate(); };
            Controls.Add(scrollBar);
            Resize += delegate { ConfigureScroll(false); };
        }

        internal void RefreshData(bool resetScroll)
        {
            if (configuredMode != Mode)
            {
                configuredMode = Mode;
                hourHeight = Mode == TimelineMode.Day ? 172 : 156;
            }
            ConfigureScroll(resetScroll); Invalidate();
        }

        private void ConfigureScroll(bool reset)
        {
            if (Mode == TimelineMode.Month) { scrollBar.Visible = false; scrollBar.Value = 0; return; }
            scrollBar.Visible = true; int viewport = Math.Max(1, ClientSize.Height - Header); bool centerNow = FollowCurrentTime && SelectedDate.Date == DateTime.Today; int virtualHeight = hourHeight * 24 + (centerNow ? viewport / 2 : 0);
            scrollBar.Minimum = 0; scrollBar.Maximum = Math.Max(0, virtualHeight - 1); scrollBar.LargeChange = Math.Min(virtualHeight, viewport); scrollBar.SmallChange = Math.Max(24, hourHeight / 2);
            int maximumValue = Math.Max(0, scrollBar.Maximum - scrollBar.LargeChange + 1);
            if (reset)
            {
                if (centerNow) scrollBar.Value = CalculateCenteredOffset(DateTime.Now, hourHeight, viewport, maximumValue);
                else
                {
                    int desiredHour = SelectedDate.Date == DateTime.Today ? Math.Max(0, DateTime.Now.Hour - 3) : 8;
                    scrollBar.Value = Math.Min(maximumValue, desiredHour * hourHeight);
                }
            }
            else if (scrollBar.Value > maximumValue) scrollBar.Value = maximumValue;
        }

        internal static int CalculateCenteredOffset(DateTime moment, int pixelsPerHour, int viewport, int maximumValue)
        {
            int currentY = (int)Math.Round(moment.TimeOfDay.TotalHours * pixelsPerHour); int desired = currentY - viewport / 2;
            return Math.Max(0, Math.Min(maximumValue, desired));
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (!scrollBar.Visible) { base.OnMouseWheel(e); return; }
            if ((Control.ModifierKeys & Keys.Control) == Keys.Control)
            {
                int oldHeight = hourHeight;
                int nextHeight = CalculateZoomHourHeight(oldHeight, e.Delta);
                if (nextHeight == oldHeight) return;
                double hourAtPointer = Math.Max(0, scrollBar.Value + e.Y - Header) / (double)oldHeight;
                hourHeight = nextHeight;
                ConfigureScroll(false);
                int maximum = Math.Max(0, scrollBar.Maximum - scrollBar.LargeChange + 1);
                int anchored = (int)Math.Round(hourAtPointer * hourHeight - (e.Y - Header));
                scrollBar.Value = Math.Max(0, Math.Min(maximum, anchored));
                Invalidate();
                return;
            }
            base.OnMouseWheel(e);
            int max = Math.Max(0, scrollBar.Maximum - scrollBar.LargeChange + 1); int desired = scrollBar.Value - Math.Sign(e.Delta) * scrollBar.SmallChange;
            scrollBar.Value = Math.Max(0, Math.Min(max, desired));
        }

        internal static int CalculateZoomHourHeight(int current, int wheelDelta)
        {
            double factor = wheelDelta > 0 ? 1.18D : 1D / 1.18D;
            return Math.Max(MinimumHourHeight, Math.Min(MaximumHourHeight, (int)Math.Round(current * factor)));
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            foreach (var hit in hitRegions) if (hit.Key.Contains(e.Location)) { if (ItemSelected != null) ItemSelected(this, new TimelineItemEventArgs(hit.Value)); return; }
            foreach (var day in dayRegions) if (day.Key.Contains(e.Location)) { if (DaySelected != null) DaySelected(this, new DateEventArgs(day.Value)); return; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; hitRegions.Clear(); dayRegions.Clear();
            if (Mode == TimelineMode.Month) PaintMonth(e.Graphics); else PaintTimeGrid(e.Graphics);
        }

        private void PaintTimeGrid(Graphics g)
        {
            int offset = scrollBar.Value; int bodyTop = Header; int right = ClientSize.Width - scrollBar.Width; int usableWidth = right - Gutter; int dayCount = Mode == TimelineMode.Day ? 1 : 7; float dayWidth = usableWidth / (float)dayCount;
            g.Clear(UiTheme.Surface); g.SetClip(new Rectangle(0, bodyTop, right, Math.Max(0, Height - bodyTop)));
            int dayDivider = Gutter + (int)(usableWidth * .68F);
            if (Mode == TimelineMode.Day) using (var b = new SolidBrush(Color.FromArgb(250, 248, 253))) g.FillRectangle(b, dayDivider, bodyTop, right - dayDivider, Height - bodyTop);
            for (int day = 0; day < dayCount; day++)
            {
                float x = Gutter + day * dayWidth; DateTime date = PeriodStart.AddDays(day);
                if (date.Date == SelectedDate.Date) using (var b = new SolidBrush(Color.FromArgb(247, 250, 255))) g.FillRectangle(b, x, bodyTop, dayWidth, Height - bodyTop);
                using (var b = new SolidBrush(UiTheme.Sleep)) g.FillRectangle(b, x, Header - offset, dayWidth, hourHeight * 8);
                using (var p = new Pen(UiTheme.GridStrong)) g.DrawLine(p, x, bodyTop, x, Height);
            }
            for (int hour = 0; hour <= 24; hour++)
            {
                int y = Header + hour * hourHeight - offset;
                if (y < Header - 1 || y > Height + 1) continue;
                using (var p = new Pen(hour % 3 == 0 ? UiTheme.GridStrong : UiTheme.Grid)) g.DrawLine(p, Gutter, y, right, y);
                string label = hour == 24 ? "24:00" : hour.ToString("00") + ":00";
                using (var f = UiTheme.Font(7.7F, FontStyle.Regular)) TextRenderer.DrawText(g, label, f, new Rectangle(4, y - (hour == 24 ? 17 : 9), 53, 18), UiTheme.Muted, TextFormatFlags.Right);
            }
            if (Mode == TimelineMode.Day) using (var p = new Pen(Color.FromArgb(177, 167, 196), 1.5F)) g.DrawLine(p, dayDivider, bodyTop, dayDivider, Height);
            if (Mode == TimelineMode.Day) PaintDayItems(g, offset, right - Gutter); else PaintWeekItems(g, offset, dayWidth);
            PaintNowLine(g, offset, dayWidth, dayCount);
            g.ResetClip();
            using (var b = new SolidBrush(UiTheme.Surface)) g.FillRectangle(b, 0, 0, right, Header);
            using (var p = new Pen(UiTheme.Border)) g.DrawLine(p, 0, Header - 1, right, Header - 1);
            using (var dayFont = UiTheme.Font(8.5F, FontStyle.Bold)) using (var dateFont = UiTheme.Font(7.6F, FontStyle.Regular))
            {
                for (int day = 0; day < dayCount; day++)
                {
                    float x = Gutter + day * dayWidth; DateTime date = PeriodStart.AddDays(day); Color c = date.Date == DateTime.Today ? UiTheme.Blue : UiTheme.Ink;
                    if (Mode == TimelineMode.Day) TextRenderer.DrawText(g, date.ToString("MM月dd日 dddd", new CultureInfo("zh-CN")), dayFont, new Rectangle((int)x + 4, 12, (int)dayWidth - 8, 24), c, TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
                    else
                    {
                        TextRenderer.DrawText(g, date.ToString("ddd", new CultureInfo("zh-CN")), dayFont, new Rectangle((int)x + 3, 8, (int)dayWidth - 6, 20), c, TextFormatFlags.HorizontalCenter);
                        TextRenderer.DrawText(g, date.ToString("MM/dd"), dateFont, new Rectangle((int)x + 3, 29, (int)dayWidth - 6, 18), UiTheme.Muted, TextFormatFlags.HorizontalCenter);
                    }
                    dayRegions.Add(new KeyValuePair<Rectangle, DateTime>(new Rectangle((int)x, 0, (int)dayWidth, Header), date));
                }
            }
            if (Mode == TimelineMode.Day)
            {
                using (var f = UiTheme.Font(7.5F, FontStyle.Regular))
                {
                    int foregroundWidth = dayDivider - Gutter; int backgroundWidth = right - dayDivider;
                    TextRenderer.DrawText(g, "前台专注", f, new Rectangle(Gutter + 6, 38, foregroundWidth - 12, 18), UiTheme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine);
                    TextRenderer.DrawText(g, "后台：可见窗口 / 计算任务", f, new Rectangle(dayDivider + 6, 38, backgroundWidth - 12, 18), Color.FromArgb(104, 88, 132), TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
                }
                using (var p = new Pen(Color.FromArgb(177, 167, 196), 1.5F)) g.DrawLine(p, dayDivider, 34, dayDivider, Header);
            }
            string zoomHint = "Ctrl\n滚轮缩放";
            using (var f = UiTheme.Font(7.2F, FontStyle.Regular)) TextRenderer.DrawText(g, zoomHint, f, new Rectangle(8, 7, Math.Max(40, Gutter - 12), 42), UiTheme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }

        private void PaintDayItems(Graphics g, int offset, int usableWidth)
        {
            List<TimelineItem> foreground = BuildMinuteItems(Rows.Where(r => !r.IsBackground).ToList(), false);
            List<TimelineItem> background = BuildMinuteItems(Rows.Where(r => r.IsBackground).ToList(), true);
            string[] lanes = background.Select(LaneKey).Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToArray();
            int foregroundWidth = (int)(usableWidth * .68F); int backgroundWidth = usableWidth - foregroundWidth;
            foreach (TimelineItem item in foreground)
            {
                DrawExactItem(g, item, Gutter + 10, Math.Max(24, foregroundWidth - 20), offset, false);
            }
            if (lanes.Length > 0)
            {
                int laneWidth = Math.Max(42, (backgroundWidth - 12) / lanes.Length);
                foreach (TimelineItem item in background)
                {
                    int lane = Array.FindIndex(lanes, key => string.Equals(key, LaneKey(item), StringComparison.OrdinalIgnoreCase)); if (lane < 0) lane = lanes.Length - 1;
                    int laneX = Gutter + foregroundWidth + lane * laneWidth + 5;
                    DrawExactItem(g, item, laneX, laneWidth - 6, offset, true);
                }
            }
        }

        private static string LaneKey(TimelineItem item) { return (item.IsVisibleWindow ? "visible" : "compute") + "\u001f" + item.App; }

        private static List<TimelineItem> BuildMinuteItems(List<ActivityRow> rows, bool background)
        {
            var result = new List<TimelineItem>(); if (rows.Count == 0) return result;
            DateTime day = rows.Min(r => r.Start).Date; var buckets = new List<ActivityRow>[24 * 60];
            foreach (ActivityRow row in rows)
            {
                int first = Math.Max(0, (int)Math.Floor((row.Start - day).TotalMinutes)); int last = Math.Min(24 * 60 - 1, (int)Math.Ceiling((row.End - day).TotalMinutes) - 1);
                for (int minuteIndex = first; minuteIndex <= last; minuteIndex++) { if (buckets[minuteIndex] == null) buckets[minuteIndex] = new List<ActivityRow>(); buckets[minuteIndex].Add(row); }
            }
            for (int minuteIndex = 0; minuteIndex < 24 * 60; minuteIndex++)
            {
                DateTime minute = day.AddMinutes(minuteIndex); DateTime next = minute.AddMinutes(1);
                IEnumerable<ActivityRow> candidates = buckets[minuteIndex] ?? Enumerable.Empty<ActivityRow>();
                if (background)
                {
                    foreach (IGrouping<string, ActivityRow> appGroup in candidates.GroupBy(r => (r.IsVisibleWindow ? "visible" : "compute") + "\u001f" + r.App, StringComparer.OrdinalIgnoreCase)) AddMinuteChoice(result, appGroup, minute, next, true);
                }
                else AddMinuteChoice(result, candidates, minute, next, false);
            }
            return background ? result : BridgeBriefInterruptions(result, BriefInterruptionWindow);
        }

        internal static List<TimelineItem> BridgeBriefInterruptions(IEnumerable<TimelineItem> source, TimeSpan maximumGap)
        {
            List<TimelineItem> items = source.OrderBy(item => item.Start).ToList(); var result = new List<TimelineItem>();
            for (int index = 0; index < items.Count; index++)
            {
                TimelineItem current = items[index];
                while (index + 1 < items.Count)
                {
                    int returnedAt = -1;
                    for (int look = index + 1; look < items.Count; look++)
                    {
                        TimelineItem candidate = items[look]; TimeSpan gap = candidate.Start - current.End;
                        if (candidate.Start.Date != current.Start.Date || gap > maximumGap) break;
                        if (gap < TimeSpan.Zero || !SameTask(current, candidate)) continue;
                        returnedAt = look; break;
                    }
                    if (returnedAt < 0) break;
                    TimelineItem resumed = items[returnedAt];
                    if (resumed.Start > current.End) current.BridgedGaps.Add(new TimelineGap(current.End, resumed.Start));
                    current.End = resumed.End; current.Duration += resumed.Duration; current.IsAggregate = true;
                    foreach (ActivityRow row in resumed.Sources) if (!current.Sources.Contains(row)) current.Sources.Add(row);
                    foreach (TimelineGap gap in resumed.BridgedGaps) current.BridgedGaps.Add(gap);
                    current.AggregationNote = BridgeNote(current); index = returnedAt;
                }
                result.Add(current);
            }
            return result;
        }

        private static bool SameTask(TimelineItem left, TimelineItem right)
        {
            return left.IsBackground == right.IsBackground && left.IsVisibleWindow == right.IsVisibleWindow && string.Equals(left.Category, right.Category, StringComparison.OrdinalIgnoreCase) && string.Equals(left.Activity, right.Activity, StringComparison.OrdinalIgnoreCase) && string.Equals(left.App, right.App, StringComparison.OrdinalIgnoreCase);
        }

        private static string BridgeNote(TimelineItem item)
        {
            double seconds = item.BridgedGaps.Sum(gap => Math.Max(0, (gap.End - gap.Start).TotalSeconds));
            return "日视图会话合并：离开后 2 分钟内回到相同活动与软件，仍视为同一任务。本会话合并了 " + item.BridgedGaps.Count + " 次短暂中断，共 " + DashboardForm.FormatDuration(TimeSpan.FromSeconds(seconds)) + "；中断未计入任务累计，原始秒级记录未修改。";
        }

        private static void AddMinuteChoice(List<TimelineItem> result, IEnumerable<ActivityRow> candidates, DateTime minute, DateTime next, bool background)
        {
            var weighted = candidates.GroupBy(r => Tuple.Create(r.Category, r.Activity, r.App, r.IsVisibleWindow)).Select(group => new { Group = group, Seconds = group.Sum(row => Math.Max(0, ((row.End < next ? row.End : next) - (row.Start > minute ? row.Start : minute)).TotalSeconds)) }).OrderByDescending(x => x.Seconds).FirstOrDefault();
            if (weighted == null || weighted.Seconds <= 0) return;
            ActivityRow first = weighted.Group.First();
            TimelineItem last = result.LastOrDefault(item => item.IsBackground == background && item.IsVisibleWindow == first.IsVisibleWindow && item.End == minute && item.Category == first.Category && item.Activity == first.Activity && item.App == first.App);
            if (last != null)
            {
                last.End = next; last.Duration = last.End - last.Start;
                foreach (ActivityRow source in weighted.Group) if (!last.Sources.Contains(source)) last.Sources.Add(source);
            }
            else
            {
                var item = new TimelineItem { Start = minute, End = next, Duration = TimeSpan.FromMinutes(1), Category = first.Category, Activity = first.Activity, App = first.App, IsBackground = background, IsVisibleWindow = first.IsVisibleWindow, IsAggregate = true, AggregationNote = "日视图按分钟汇总：每分钟采用占用时间最长的活动；原始秒级记录未被修改。" };
                foreach (ActivityRow source in weighted.Group) item.Sources.Add(source); result.Add(item);
            }
        }

        private void DrawExactItem(Graphics g, TimelineItem item, int x, int width, int offset, bool compact)
        {
            int y = Header + (int)(item.Start.TimeOfDay.TotalHours * hourHeight) - offset;
            TimeSpan displaySpan = item.BridgedGaps.Count > 0 ? item.End - item.Start : item.Duration;
            int height = Math.Max(2, (int)(displaySpan.TotalHours * hourHeight));
            Rectangle rect = new Rectangle(x, y, Math.Max(8, width), height); if (rect.Bottom < Header || rect.Top > Height) return;
            DrawItem(g, item, rect, compact);
            if (item.BridgedGaps.Count > 0)
            {
                using (var brush = new HatchBrush(HatchStyle.LightDownwardDiagonal, Color.FromArgb(178, 194, 215), Color.FromArgb(239, 244, 250)))
                using (var pen = new Pen(Color.FromArgb(150, 169, 195), 1F) { DashStyle = DashStyle.Dot })
                {
                    foreach (TimelineGap gap in item.BridgedGaps)
                    {
                        int gapTop = Header + (int)(gap.Start.TimeOfDay.TotalHours * hourHeight) - offset;
                        int gapBottom = Header + (int)(gap.End.TimeOfDay.TotalHours * hourHeight) - offset;
                        Rectangle marker = Rectangle.Intersect(rect, new Rectangle(rect.Left + 4, gapTop, Math.Max(1, rect.Width - 8), Math.Max(2, gapBottom - gapTop)));
                        if (marker.Width <= 0 || marker.Height <= 0) continue;
                        g.FillRectangle(brush, marker); g.DrawLine(pen, marker.Left, marker.Top, marker.Right, marker.Top); g.DrawLine(pen, marker.Left, marker.Bottom - 1, marker.Right, marker.Bottom - 1);
                    }
                }
            }
            hitRegions.Add(new KeyValuePair<Rectangle, TimelineItem>(rect, item));
        }

        private void PaintWeekItems(Graphics g, int offset, float dayWidth)
        {
            List<TimelineItem> items = BuildWeekItems(Rows);
            foreach (IGrouping<Tuple<DateTime, int, bool>, TimelineItem> hourGroup in items.GroupBy(item => Tuple.Create(item.Start.Date, item.Start.Hour, item.IsBackground)))
            {
                TimelineItem firstHour = hourGroup.First(); DateTime hour = firstHour.Start; bool background = firstHour.IsBackground;
                int day = (hour.Date - PeriodStart.Date).Days; if (day < 0 || day > 6) continue;
                bool hasBackground = items.Any(item => item.Start == hour && item.IsBackground);
                double laneTotal = hourGroup.Sum(item => item.Duration.TotalSeconds); double occupied = Math.Min(3600D, laneTotal) / 3600D * hourHeight; double before = 0;
                int hourTop = Header + hour.Hour * hourHeight - offset; int hourBottom = hourTop + hourHeight;
                foreach (TimelineItem item in hourGroup.OrderBy(value => value.Sources.Count == 0 ? value.Start : value.Sources.Min(source => source.Start)))
                {
                    int itemX = (int)(Gutter + day * dayWidth + (background ? dayWidth * .76F : 5));
                    int width = Math.Max(8, (int)(background ? dayWidth * .20F : hasBackground ? dayWidth * .68F : dayWidth - 10));
                    int y = hourTop + (int)(laneTotal <= 0 ? 0 : occupied * before / laneTotal);
                    int height = Math.Max(14, (int)Math.Round(laneTotal <= 0 ? 3 : occupied * item.Duration.TotalSeconds / laneTotal));
                    if (y + height > hourBottom - 2) height = Math.Max(3, hourBottom - 2 - y);
                    Rectangle rect = new Rectangle(itemX, y, width, height); before += item.Duration.TotalSeconds; if (rect.Bottom < Header || rect.Top > Height) continue;
                    DrawItem(g, item, rect, background); hitRegions.Add(new KeyValuePair<Rectangle, TimelineItem>(rect, item));
                }
            }
        }

        internal static List<TimelineItem> BuildWeekItems(IEnumerable<ActivityRow> rows)
        {
            var result = new List<TimelineItem>(); List<ActivitySlice> slices = BuildSlices(rows).ToList();
            foreach (IGrouping<Tuple<DateTime, int, bool>, ActivitySlice> hourGroup in slices.GroupBy(slice => Tuple.Create(slice.Hour.Date, slice.Hour.Hour, slice.Row.IsBackground)))
            {
                DateTime hour = hourGroup.First().Hour; bool background = hourGroup.First().Row.IsBackground;
                IEnumerable<IGrouping<string, ActivitySlice>> tasks = hourGroup.GroupBy(slice => (slice.Row.IsVisibleWindow ? "visible" : "compute") + "\u001f" + (slice.Row.Category ?? string.Empty) + "\u001f" + (slice.Row.Activity ?? string.Empty), StringComparer.OrdinalIgnoreCase);
                foreach (IGrouping<string, ActivitySlice> task in tasks)
                {
                    double seconds = task.Sum(slice => slice.Seconds); if (seconds + .001D < WeekMinimumTaskSeconds) continue;
                    ActivityRow first = task.OrderBy(slice => slice.Row.Start).First().Row;
                    string[] apps = task.Select(slice => slice.Row.App).Where(appName => !string.IsNullOrWhiteSpace(appName)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    string appLabel = apps.Length == 0 ? "未知应用" : apps.Length == 1 ? apps[0] : "多应用";
                    var item = new TimelineItem { Start = hour, End = hour.AddHours(1), Duration = TimeSpan.FromSeconds(seconds), Category = first.Category, Activity = first.Activity, App = appLabel, IsBackground = background, IsVisibleWindow = first.IsVisibleWindow, IsAggregate = true, AggregationNote = "周视图按小时汇总：同一小时内相同任务已合并；累计不足 5 分钟的任务已隐藏；原始秒级记录未被修改。" };
                    foreach (ActivityRow source in task.Select(slice => slice.Row).Distinct().OrderBy(source => source.Start)) item.Sources.Add(source);
                    result.Add(item);
                }
            }
            return result.OrderBy(item => item.Start).ThenBy(item => item.IsBackground).ThenBy(item => item.Sources.Count == 0 ? item.Start : item.Sources.Min(source => source.Start)).ToList();
        }

        private static IEnumerable<ActivitySlice> BuildSlices(IEnumerable<ActivityRow> rows)
        {
            foreach (ActivityRow row in rows)
            {
                DateTime cursor = new DateTime(row.Start.Year, row.Start.Month, row.Start.Day, row.Start.Hour, 0, 0, row.Start.Kind);
                while (cursor < row.End)
                {
                    DateTime next = cursor.AddHours(1); DateTime from = row.Start > cursor ? row.Start : cursor; DateTime to = row.End < next ? row.End : next;
                    if (to > from) yield return new ActivitySlice { Hour = cursor, Row = row, Seconds = (to - from).TotalSeconds };
                    cursor = next;
                }
            }
        }

        private void DrawItem(Graphics g, TimelineItem item, Rectangle rect, bool compact)
        {
            CategoryPalette palette = item.IsVisibleWindow ? CategoryPalette.ForVisible(item.Category) : CategoryPalette.For(item.Category, item.IsBackground);
            using (var b = new SolidBrush(palette.Fill)) UiTheme.FillRound(g, b, rect, 5);
            using (var b = new SolidBrush(palette.Accent)) UiTheme.FillRound(g, b, new Rectangle(rect.Left, rect.Top, Math.Min(4, rect.Width), rect.Height), 3);
            if (rect.Height >= 14 && rect.Width >= 46)
            {
                string track = item.IsVisibleWindow ? "可见 · " : item.IsBackground ? "计算 · " : "";
                string bridge = item.BridgedGaps.Count > 0 ? " · 连续会话" : "";
                string text = track + item.Activity + (item.IsAggregate ? " · " + DashboardForm.FormatDuration(item.Duration) : "") + bridge;
                UiTheme.DrawFittedText(g, text, new Rectangle(rect.Left + 7, rect.Top + 1, rect.Width - 10, rect.Height - 2), palette.Text, compact ? 7.1F : 7.7F, 6.2F, FontStyle.Bold, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        private void PaintNowLine(Graphics g, int offset, float dayWidth, int dayCount)
        {
            DateTime now = DateTime.Now; int day = (now.Date - PeriodStart.Date).Days; if (day < 0 || day >= dayCount) return;
            int y = Header + (int)(now.TimeOfDay.TotalHours * hourHeight) - offset; if (y < Header || y > Height) return;
            int x = (int)(Gutter + day * dayWidth); using (var p = new Pen(Color.FromArgb(233, 91, 108), 1.5F)) g.DrawLine(p, x, y, x + dayWidth, y);
            using (var b = new SolidBrush(Color.FromArgb(233, 91, 108))) g.FillEllipse(b, x - 3, y - 3, 6, 6);
        }

        private void PaintMonth(Graphics g)
        {
            g.Clear(UiTheme.Surface); int right = ClientSize.Width; int top = 44; int columns = 7; int rowsCount = 6; float cellWidth = right / 7F; float cellHeight = Math.Max(50, (Height - top) / 6F);
            string[] days = { "周一", "周二", "周三", "周四", "周五", "周六", "周日" };
            using (var f = UiTheme.Font(8.5F, FontStyle.Bold)) for (int i = 0; i < 7; i++) TextRenderer.DrawText(g, days[i], f, new Rectangle((int)(i * cellWidth), 12, (int)cellWidth, 22), UiTheme.InkSoft, TextFormatFlags.HorizontalCenter);
            DateTime first = new DateTime(PeriodStart.Year, PeriodStart.Month, 1); int leading = ((int)first.DayOfWeek + 6) % 7; DateTime gridStart = first.AddDays(-leading);
            double maxSeconds = 1; var totals = Rows.Where(r => !r.IsBackground).GroupBy(r => r.Start.Date).ToDictionary(x => x.Key, x => x.Sum(r => r.Duration.TotalSeconds)); if (totals.Count > 0) maxSeconds = Math.Max(1, totals.Values.Max());
            for (int index = 0; index < columns * rowsCount; index++)
            {
                DateTime date = gridStart.AddDays(index); int column = index % 7; int row = index / 7; Rectangle cell = new Rectangle((int)(column * cellWidth), (int)(top + row * cellHeight), (int)Math.Ceiling(cellWidth), (int)Math.Ceiling(cellHeight));
                double seconds; totals.TryGetValue(date.Date, out seconds); bool inMonth = date.Month == first.Month;
                Color fill = inMonth ? Blend(Color.White, UiTheme.BluePale, Math.Min(.72, seconds / maxSeconds * .72)) : Color.FromArgb(249, 250, 252);
                using (var b = new SolidBrush(fill)) g.FillRectangle(b, cell);
                using (var p = new Pen(UiTheme.Grid)) g.DrawRectangle(p, cell);
                if (date.Date == SelectedDate.Date) using (var p = new Pen(UiTheme.Blue, 2F)) g.DrawRectangle(p, Rectangle.Inflate(cell, -2, -2));
                using (var f = UiTheme.Font(9F, inMonth ? FontStyle.Bold : FontStyle.Regular)) TextRenderer.DrawText(g, date.Day.ToString(), f, new Rectangle(cell.Left + 10, cell.Top + 8, 36, 22), inMonth ? UiTheme.Ink : UiTheme.Muted);
                if (seconds > 0)
                {
                    using (var f = UiTheme.Font(8F, FontStyle.Regular)) TextRenderer.DrawText(g, DashboardForm.FormatDuration(TimeSpan.FromSeconds(seconds)), f, new Rectangle(cell.Left + 10, cell.Top + 31, cell.Width - 20, 20), UiTheme.InkSoft, TextFormatFlags.EndEllipsis);
                    var cats = Rows.Where(r => !r.IsBackground && r.Start.Date == date.Date).GroupBy(r => r.Category).OrderByDescending(x => x.Sum(v => v.Duration.TotalSeconds)).Take(2).ToArray();
                    int y = cell.Bottom - 14; foreach (var cat in cats) { CategoryPalette p = CategoryPalette.For(cat.Key, false); using (var b = new SolidBrush(p.Accent)) UiTheme.FillRound(g, b, new Rectangle(cell.Left + 10, y, Math.Max(16, (int)((cell.Width - 22) * cat.Sum(v => v.Duration.TotalSeconds) / seconds)), 4), 2); y -= 8; }
                }
                dayRegions.Add(new KeyValuePair<Rectangle, DateTime>(cell, date));
            }
        }

        private static Color Blend(Color a, Color b, double amount)
        {
            amount = Math.Max(0, Math.Min(1, amount)); return Color.FromArgb((int)(a.R + (b.R - a.R) * amount), (int)(a.G + (b.G - a.G) * amount), (int)(a.B + (b.B - a.B) * amount));
        }
        private sealed class ActivitySlice { internal DateTime Hour; internal ActivityRow Row; internal double Seconds; }
    }

    internal sealed class CategoryPalette
    {
        internal readonly Color Fill; internal readonly Color Accent; internal readonly Color Text;
        private CategoryPalette(Color fill, Color accent, Color text) { Fill = fill; Accent = accent; Text = text; }
        internal static CategoryPalette For(string category, bool background)
        {
            if (background || category == "并行任务") return new CategoryPalette(Color.FromArgb(241, 236, 255), Color.FromArgb(142, 103, 226), Color.FromArgb(90, 60, 154));
            if (category == "学习") return new CategoryPalette(Color.FromArgb(232, 239, 255), Color.FromArgb(82, 126, 226), Color.FromArgb(49, 83, 157));
            if (category == "娱乐") return new CategoryPalette(Color.FromArgb(255, 237, 228), Color.FromArgb(235, 132, 82), Color.FromArgb(151, 75, 40));
            if (category == "生产" || category == "工作") return new CategoryPalette(Color.FromArgb(235, 240, 255), Color.FromArgb(104, 115, 211), Color.FromArgb(62, 70, 145));
            if (category == "投资") return new CategoryPalette(Color.FromArgb(255, 245, 218), Color.FromArgb(213, 158, 35), Color.FromArgb(135, 96, 20));
            if (category == "沟通") return new CategoryPalette(Color.FromArgb(222, 248, 241), Color.FromArgb(49, 172, 143), Color.FromArgb(27, 111, 94));
            if (category == "整理") return new CategoryPalette(Color.FromArgb(228, 244, 250), Color.FromArgb(77, 156, 184), Color.FromArgb(41, 103, 127));
            return new CategoryPalette(Color.FromArgb(238, 242, 247), Color.FromArgb(129, 145, 166), Color.FromArgb(76, 90, 109));
        }
        internal static CategoryPalette ForVisible(string category) { return new CategoryPalette(Color.FromArgb(225, 241, 250), Color.FromArgb(65, 144, 181), Color.FromArgb(34, 91, 118)); }
    }

    internal sealed class EventDetailsPanel : Panel
    {
        private readonly Label title; private readonly PillBadge categoryBadge; private readonly HeroDurationCard hero;
        private readonly DetailTile appTile; private readonly DetailTile trackTile; private readonly TextBox evidence;
        private readonly Label evidenceLabel; private readonly RecordToggleButton toggleButton; private readonly Label stateHint; private readonly Button correctionButton;
        private TimelineItem currentItem;
        internal event EventHandler ToggleRequested;
        internal event EventHandler<TimelineItemEventArgs> CorrectionRequested;
        internal EventDetailsPanel()
        {
            BackColor = UiTheme.Surface;
            var eyebrow = new Label { Text = "活动详情", AutoSize = true, ForeColor = UiTheme.Muted, Location = new Point(22, 19), Font = UiTheme.Font(8.3F, FontStyle.Regular) };
            title = new Label { Text = "选择一个时间块", AutoSize = false, Font = UiTheme.Font(16F, FontStyle.Bold), ForeColor = UiTheme.Ink, Location = new Point(22, 45) };
            categoryBadge = new PillBadge { Location = new Point(22, 92) };
            hero = new HeroDurationCard { Location = new Point(22, 126) };
            appTile = new DetailTile("应用") { Location = new Point(22, 224) };
            trackTile = new DetailTile("轨道") { Location = new Point(164, 224) };
            evidenceLabel = new Label { Text = "判断依据", AutoSize = true, ForeColor = UiTheme.Ink, Location = new Point(22, 304), Font = UiTheme.Font(9F, FontStyle.Bold) };
            evidence = new TextBox { Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(248, 250, 252), ForeColor = UiTheme.InkSoft, Location = new Point(22, 329), ScrollBars = ScrollBars.Vertical, Font = UiTheme.Font(8.5F, FontStyle.Regular) };
            toggleButton = new RecordToggleButton { Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
            toggleButton.Click += delegate { if (ToggleRequested != null) ToggleRequested(this, EventArgs.Empty); };
            stateHint = new Label { AutoSize = true, BackColor = UiTheme.Surface, ForeColor = UiTheme.Muted, Anchor = AnchorStyles.Right | AnchorStyles.Bottom, Font = UiTheme.Font(8.3F, FontStyle.Regular) };
            correctionButton = new Button { Text = "更正标签", Size = new Size(96, 36), FlatStyle = FlatStyle.Flat, BackColor = UiTheme.BluePale, ForeColor = UiTheme.Blue, Font = UiTheme.Font(8.5F, FontStyle.Bold), Cursor = Cursors.Hand, Anchor = AnchorStyles.Left | AnchorStyles.Bottom, Visible = false };
            correctionButton.FlatAppearance.BorderColor = Color.FromArgb(205, 220, 248); correctionButton.Click += delegate { if (currentItem != null && CorrectionRequested != null) CorrectionRequested(this, new TimelineItemEventArgs(currentItem)); };
            Controls.AddRange(new Control[] { eyebrow, title, categoryBadge, hero, appTile, trackTile, evidenceLabel, evidence, correctionButton, stateHint, toggleButton });
            Resize += delegate { LayoutContent(); }; LayoutContent(); ShowEmpty();
        }
        private void LayoutContent()
        {
            int inner = Math.Max(236, ClientSize.Width - 44);
            Size measuredTitle = TextRenderer.MeasureText(title.Text ?? string.Empty, title.Font, new Size(inner, 90), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
            title.Size = new Size(inner, Math.Max(44, Math.Min(74, measuredTitle.Height + 4)));
            categoryBadge.MaximumWidth = inner; categoryBadge.Location = new Point(22, title.Bottom + 4);
            hero.Location = new Point(22, categoryBadge.Bottom + 10); hero.Size = new Size(inner, 104);
            int tileGap = 10; int tileTop = hero.Bottom + 10; bool stackTiles = inner < 300 && ClientSize.Height >= 600; int tilesBottom;
            if (stackTiles)
            {
                appTile.Location = new Point(22, tileTop); appTile.Size = new Size(inner, 66);
                trackTile.Location = new Point(22, appTile.Bottom + 8); trackTile.Size = new Size(inner, 66);
                tilesBottom = trackTile.Bottom;
            }
            else
            {
                int tileWidth = Math.Max(108, (inner - tileGap) / 2);
                appTile.Location = new Point(22, tileTop); appTile.Size = new Size(tileWidth, 68);
                trackTile.Location = new Point(22 + tileWidth + tileGap, tileTop); trackTile.Size = new Size(inner - tileWidth - tileGap, 68);
                tilesBottom = Math.Max(appTile.Bottom, trackTile.Bottom);
            }
            evidenceLabel.Location = new Point(22, tilesBottom + 16);
            evidence.Location = new Point(22, evidenceLabel.Bottom + 8);
            toggleButton.Location = new Point(ClientSize.Width - toggleButton.Width - 22, ClientSize.Height - toggleButton.Height - 18);
            correctionButton.Location = new Point(22, toggleButton.Top + 10);
            evidence.Size = new Size(inner, Math.Max(36, toggleButton.Top - evidence.Top - 14));
            stateHint.Location = new Point(Math.Max(14, toggleButton.Left - stateHint.Width - 12), toggleButton.Top + 17);
            toggleButton.BringToFront(); stateHint.BringToFront();
        }
        private void ShowEmpty()
        {
            currentItem = null; correctionButton.Visible = false;
            title.Text = "选择一个时间块"; categoryBadge.SetValue("等待选择", "待归类");
            hero.Caption = "持续时间"; hero.Value = "—"; hero.TimeRange = "点击时间轴中的活动查看";
            appTile.Value = "—"; trackTile.Value = "—"; evidence.Text = "这里会展示窗口标题、聚合方式和对应的原始片段，帮助你核对自动判断是否准确。";
            LayoutContent();
        }
        internal void ShowItem(TimelineItem item)
        {
            currentItem = item; correctionButton.Visible = item != null && item.Sources.Count > 0;
            title.Text = string.IsNullOrWhiteSpace(item.Activity) ? "未命名活动" : item.Activity;
            categoryBadge.SetValue(item.Category, item.Category); hero.Caption = "持续时间"; hero.Value = DashboardForm.FormatDuration(item.Duration);
            hero.TimeRange = item.IsAggregate && item.AggregationNote != null && item.AggregationNote.StartsWith("周视图", StringComparison.Ordinal) ? item.Start.ToString("MM月dd日  HH:00") + " 这一小时内累计" : item.Start.ToString("MM月dd日  HH:mm") + " — " + item.End.ToString("HH:mm");
            appTile.Value = string.IsNullOrWhiteSpace(item.App) ? "未知应用" : item.App;
            trackTile.Value = item.IsVisibleWindow ? "桌面可见 · 未最小化" : item.IsBackground ? "后台计算 · 流量推断" : "前台专注";
            if (item.IsAggregate)
            {
                string[] fragments = item.Sources.OrderBy(x => x.Start).Take(8).Select(x => x.Start.ToString("HH:mm:ss") + " — " + x.End.ToString("HH:mm:ss")).ToArray();
                evidence.Text = item.AggregationNote + "\r\n\r\n原始片段  " + item.Sources.Count + " 段\r\n" + string.Join("\r\n", fragments) + (item.Sources.Count > 8 ? "\r\n…" : "");
            }
            else if (item.Sources.Count > 0)
            {
                ActivityRow row = item.Sources[0]; evidence.Text = row.Evidence + (string.IsNullOrEmpty(row.Title) ? "" : "\r\n\r\n窗口标题\r\n" + row.Title);
            }
            else evidence.Text = "暂无可核对的原始记录。";
            LayoutContent(); hero.Invalidate(); appTile.Invalidate(); trackTile.Invalidate();
        }
        internal void ShowDay(DateTime date, List<ActivityRow> rows)
        {
            currentItem = null; correctionButton.Visible = false;
            TimeSpan focus = TimeSpan.FromSeconds(rows.Where(r => !r.IsBackground).Sum(r => r.Duration.TotalSeconds));
            List<ActivityRow> visibleRows = rows.Where(r => r.IsVisibleWindow).ToList(); List<ActivityRow> computeRows = rows.Where(r => r.IsBackground && !r.IsVisibleWindow).ToList(); List<ActivityRow> backgroundRows = rows.Where(r => r.IsBackground).ToList();
            TimeSpan visible = DurationMath.UniqueDuration(visibleRows); TimeSpan compute = DurationMath.UniqueDuration(computeRows); TimeSpan parallel = DurationMath.UniqueDuration(backgroundRows); TimeSpan accumulated = TimeSpan.FromSeconds(backgroundRows.Sum(r => r.Duration.TotalSeconds));
            title.Text = date.ToString("MM月dd日 dddd", new CultureInfo("zh-CN")); categoryBadge.SetValue("日概览", "学习");
            hero.Caption = "前台专注"; hero.Value = DashboardForm.FormatDuration(focus); hero.TimeRange = "后台覆盖 " + DashboardForm.FormatDuration(parallel) + " · 任务累计 " + DashboardForm.FormatDuration(accumulated);
            appTile.Value = rows.Count + " 个原始片段"; trackTile.Value = "点击活动查看";
            evidence.Text = "日视图左侧固定显示前台专注，右侧显示未最小化的桌面可见窗口与后台计算任务。后台覆盖按重叠时间去重；任务累计允许多个后台任务同时计时。\r\n\r\n可见覆盖 " + DashboardForm.FormatDuration(visible) + " · 计算覆盖 " + DashboardForm.FormatDuration(compute);
            LayoutContent(); hero.Invalidate(); appTile.Invalidate(); trackTile.Invalidate();
        }
        internal void SetRecordingState(RecordingDecision decision, bool recorderResponsive)
        {
            bool activelyRecording = decision.ShouldRecord && recorderResponsive;
            toggleButton.IsRecording = activelyRecording; toggleButton.AccessibleName = activelyRecording ? "暂停记录" : recorderResponsive ? "恢复记录" : "恢复记录器";
            stateHint.Text = !recorderResponsive && decision.ShouldRecord ? "记录器未响应" : decision.ShouldRecord ? (decision.IsSleepOverride ? "睡眠时段 · 强制记录" : "记录中") : (decision.IsSleep ? "睡眠状态" : "已暂停"); LayoutContent();
        }
    }

    internal sealed class LabelCorrectionDialog : Form
    {
        private readonly ComboBox category; private readonly TextBox activity;
        internal string SelectedCategory { get { return category.Text.Trim(); } }
        internal string ActivityName { get { return activity.Text.Trim(); } }
        internal LabelCorrectionDialog(string currentCategory, string currentActivity)
        {
            Text = "更正活动标签"; StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false; ClientSize = new Size(420, 226); BackColor = UiTheme.Surface; Font = UiTheme.Font(9F, FontStyle.Regular);
            var hint = new Label { Text = "这次更正会应用到标题完全相同的记录。", Location = new Point(24, 20), Size = new Size(372, 24), ForeColor = UiTheme.InkSoft };
            var categoryLabel = new Label { Text = "类别", Location = new Point(24, 58), AutoSize = true, ForeColor = UiTheme.Ink };
            category = new ComboBox { Location = new Point(24, 82), Size = new Size(372, 30), DropDownStyle = ComboBoxStyle.DropDown };
            category.Items.AddRange(new object[] { "学习", "生产", "工作", "娱乐", "投资", "沟通", "整理", "待归类" }); category.Text = currentCategory ?? "待归类";
            var activityLabel = new Label { Text = "具体活动名称", Location = new Point(24, 122), AutoSize = true, ForeColor = UiTheme.Ink };
            activity = new TextBox { Location = new Point(24, 146), Size = new Size(372, 28), Text = currentActivity ?? "" };
            var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Location = new Point(222, 186), Size = new Size(82, 30), FlatStyle = FlatStyle.Flat };
            var save = new Button { Text = "保存更正", DialogResult = DialogResult.OK, Location = new Point(314, 186), Size = new Size(82, 30), BackColor = UiTheme.Blue, ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            save.FlatAppearance.BorderSize = 0; cancel.FlatAppearance.BorderColor = UiTheme.Border; Controls.AddRange(new Control[] { hint, categoryLabel, category, activityLabel, activity, cancel, save }); AcceptButton = save; CancelButton = cancel;
            FormClosing += delegate(object sender, FormClosingEventArgs e) { if (DialogResult == DialogResult.OK && (SelectedCategory.Length == 0 || ActivityName.Length == 0)) { e.Cancel = true; MessageBox.Show(this, "类别和活动名称都不能为空。", "LBC Timer", MessageBoxButtons.OK, MessageBoxIcon.Information); } };
        }
    }

    internal sealed class PillBadge : Control
    {
        private string value = "待归类"; private Color fill = UiTheme.BluePale; private Color text = UiTheme.Blue;
        internal int MaximumWidth = 240;
        internal PillBadge() { Size = new Size(74, 26); DoubleBuffered = true; }
        internal void SetValue(string label, string category)
        {
            value = string.IsNullOrWhiteSpace(label) ? "待归类" : label; CategoryPalette p = CategoryPalette.For(category, false); fill = p.Fill; text = p.Text;
            using (Font f = UiTheme.Font(8.2F, FontStyle.Bold)) Width = Math.Min(MaximumWidth, Math.Max(64, TextRenderer.MeasureText(value, f).Width + 24)); Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e) { e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; using (var b = new SolidBrush(fill)) UiTheme.FillRound(e.Graphics, b, new Rectangle(0, 0, Width - 1, Height - 1), 12); using (var f = UiTheme.Font(8.2F, FontStyle.Bold)) TextRenderer.DrawText(e.Graphics, value, f, ClientRectangle, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis); }
    }

    internal sealed class HeroDurationCard : Control
    {
        internal string Caption = "持续时间"; internal string Value = "—"; internal string TimeRange = "—";
        internal HeroDurationCard() { DoubleBuffered = true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var b = new SolidBrush(Color.FromArgb(247, 250, 255))) UiTheme.FillRound(g, b, r, 10); using (var p = new Pen(Color.FromArgb(213, 225, 248))) using (var path = UiTheme.RoundRect(r, 10)) g.DrawPath(p, path);
            int captionHeight = UiTheme.LineHeight(8.2F, FontStyle.Regular) + 2;
            Rectangle captionBounds = new Rectangle(16, 10, Width - 32, captionHeight);
            using (var f = UiTheme.Font(8.2F, FontStyle.Regular)) TextRenderer.DrawText(g, Caption, f, captionBounds, UiTheme.InkSoft, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            int rangeHeight = UiTheme.LineHeight(8.2F, FontStyle.Regular) + 4;
            Rectangle rangeBounds = new Rectangle(17, Height - rangeHeight - 9, Width - 34, rangeHeight);
            Rectangle valueBounds = new Rectangle(15, captionBounds.Bottom + 3, Width - 30, Math.Max(30, rangeBounds.Top - captionBounds.Bottom - 7));
            UiTheme.DrawFittedText(g, Value, valueBounds, UiTheme.Ink, 20F, 12F, FontStyle.Bold, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            UiTheme.DrawFittedText(g, TimeRange, rangeBounds, UiTheme.Blue, 8.2F, 7F, FontStyle.Regular, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class DetailTile : Control
    {
        private readonly string caption; internal string Value = "—";
        internal DetailTile(string label) { caption = label; DoubleBuffered = true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var b = new SolidBrush(Color.FromArgb(249, 250, 252))) UiTheme.FillRound(g, b, r, 8); using (var p = new Pen(UiTheme.Border)) using (var path = UiTheme.RoundRect(r, 8)) g.DrawPath(p, path);
            using (var f = UiTheme.Font(7.8F, FontStyle.Regular)) TextRenderer.DrawText(g, caption, f, new Rectangle(13, 8, Width - 26, 20), UiTheme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            UiTheme.DrawFittedText(g, Value, new Rectangle(13, 30, Width - 26, Height - 36), UiTheme.Ink, 9F, 7.3F, FontStyle.Bold, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class RecordToggleButton : Control
    {
        private bool recording; private bool hover;
        internal bool IsRecording { get { return recording; } set { recording = value; Invalidate(); } }
        internal RecordToggleButton() { Size = new Size(56, 56); Cursor = Cursors.Hand; TabStop = true; }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; Rectangle r = new Rectangle(1, 1, 53, 53);
            using (var b = new SolidBrush(hover ? Color.FromArgb(72, 118, 213) : UiTheme.Blue)) UiTheme.FillRound(g, b, r, 16);
            using (var b = new SolidBrush(Color.White))
            {
                if (recording) { g.FillRectangle(b, 21, 18, 5, 20); g.FillRectangle(b, 31, 18, 5, 20); }
                else { Point[] triangle = { new Point(22, 17), new Point(39, 28), new Point(22, 39) }; g.FillPolygon(b, triangle); }
            }
        }
    }

    internal sealed class TrendCategorySelector : Control
    {
        private const int HeaderHeight = 32;
        private const int ItemHeight = 30;
        private readonly List<string> items = new List<string>();
        private Rectangle anchorBounds;
        private string selectedCategory;
        private bool expanded;
        private bool pressed;
        private int hoverIndex = -1;

        internal event EventHandler SelectionChanged;
        internal string SelectedCategory { get { return selectedCategory; } }
        internal bool Expanded { get { return expanded; } }

        internal TrendCategorySelector()
        {
            Font = UiTheme.Font(8F, FontStyle.Regular);
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleName = "每日趋势标签";
            AccessibleDescription = "选择要查看每日趋势的活动标签";
            AccessibleRole = AccessibleRole.ComboBox;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        internal void SetItems(IEnumerable<string> categories, string selected)
        {
            items.Clear();
            items.Add("全部标签");
            if (categories != null) items.AddRange(categories.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct().Where(value => value != "全部标签"));
            selectedCategory = !string.IsNullOrEmpty(selected) && items.Contains(selected) ? selected : null;
            AccessibleDescription = "选择要查看每日趋势的活动标签；当前选择：" + (selectedCategory ?? "全部标签");
            ApplyBounds();
            Invalidate();
        }

        internal void SetAnchorBounds(Rectangle bounds)
        {
            anchorBounds = new Rectangle(bounds.X, bounds.Y, Math.Max(132, bounds.Width), HeaderHeight);
            ApplyBounds();
        }

        internal void SelectCategory(string category, bool notify)
        {
            string next = string.IsNullOrEmpty(category) || category == "全部标签" || !items.Contains(category) ? null : category;
            if (string.Equals(selectedCategory, next, StringComparison.Ordinal)) { Collapse(); return; }
            selectedCategory = next;
            AccessibleDescription = "选择要查看每日趋势的活动标签；当前选择：" + (selectedCategory ?? "全部标签");
            Collapse();
            Invalidate();
            if (notify && SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }

        internal Point ItemCenterForProbe(string category)
        {
            int index = string.IsNullOrEmpty(category) ? 0 : items.IndexOf(category);
            return new Point(Math.Max(8, Width / 2), HeaderHeight + 5 + Math.Max(0, index) * ItemHeight + ItemHeight / 2);
        }

        internal void ClickForProbe(Point location) { HandleClick(location); }

        private void ApplyBounds()
        {
            if (anchorBounds.Width <= 0) return;
            int height = expanded ? HeaderHeight + 8 + items.Count * ItemHeight : HeaderHeight;
            Rectangle next = new Rectangle(anchorBounds.Location, new Size(anchorBounds.Width, height));
            if (Bounds != next) Bounds = next;
        }

        private void ToggleExpanded()
        {
            if (!Enabled || items.Count == 0) return;
            expanded = !expanded;
            hoverIndex = expanded ? SelectedIndex() : -1;
            ApplyBounds();
            if (expanded) BringToFront();
            Invalidate();
        }

        private void Collapse()
        {
            if (!expanded) return;
            expanded = false;
            pressed = false;
            hoverIndex = -1;
            ApplyBounds();
            Invalidate();
        }

        private int SelectedIndex()
        {
            int index = string.IsNullOrEmpty(selectedCategory) ? 0 : items.IndexOf(selectedCategory);
            return Math.Max(0, index);
        }

        private int HitItem(Point location)
        {
            if (!expanded || location.Y < HeaderHeight + 5) return -1;
            int index = (location.Y - HeaderHeight - 5) / ItemHeight;
            return index >= 0 && index < items.Count ? index : -1;
        }

        private void HandleClick(Point location)
        {
            if (!Enabled) return;
            Focus();
            if (location.Y < HeaderHeight) { ToggleExpanded(); return; }
            int index = HitItem(location);
            if (index >= 0) SelectCategory(index == 0 ? null : items[index], true);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int next = HitItem(e.Location);
            if (next != hoverIndex) { hoverIndex = next; Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { hoverIndex = -1; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left && e.Y < HeaderHeight) { pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnMouseClick(MouseEventArgs e) { base.OnMouseClick(e); if (e.Button == MouseButtons.Left) HandleClick(e.Location); }
        protected override void OnLostFocus(EventArgs e) { Collapse(); Invalidate(); base.OnLostFocus(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape && expanded) { Collapse(); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                if (expanded && hoverIndex >= 0) SelectCategory(hoverIndex == 0 ? null : items[hoverIndex], true); else ToggleExpanded();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
            {
                int direction = e.KeyCode == Keys.Up ? -1 : 1;
                if (expanded) { hoverIndex = Math.Max(0, Math.Min(items.Count - 1, (hoverIndex < 0 ? SelectedIndex() : hoverIndex) + direction)); Invalidate(); }
                else if (items.Count > 0)
                {
                    int next = Math.Max(0, Math.Min(items.Count - 1, SelectedIndex() + direction));
                    SelectCategory(next == 0 ? null : items[next], true);
                }
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle shadow = new Rectangle(1, pressed ? 3 : 4, Math.Max(1, Width - 3), HeaderHeight - 5);
            Rectangle header = new Rectangle(1, pressed ? 2 : 0, Math.Max(1, Width - 3), HeaderHeight - 4);
            using (var b = new SolidBrush(Color.FromArgb(30, 52, 75, 112))) UiTheme.FillRound(g, b, shadow, 8);
            using (var b = new LinearGradientBrush(header, Color.White, Color.FromArgb(244, 247, 251), LinearGradientMode.Vertical))
            using (GraphicsPath path = UiTheme.RoundRect(header, 8)) g.FillPath(b, path);
            using (var p = new Pen(Focused ? Color.FromArgb(156, 181, 232) : UiTheme.BorderStrong))
            using (GraphicsPath path = UiTheme.RoundRect(header, 8)) g.DrawPath(p, path);

            string value = selectedCategory ?? "全部标签";
            Color accent = string.IsNullOrEmpty(selectedCategory) ? UiTheme.Blue : CategoryPalette.For(selectedCategory, false).Accent;
            using (var b = new SolidBrush(accent)) g.FillEllipse(b, 11, header.Top + 11, 7, 7);
            TextRenderer.DrawText(g, value, Font, new Rectangle(24, header.Top, Math.Max(20, Width - 52), header.Height), UiTheme.InkSoft, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            using (var p = new Pen(UiTheme.InkSoft, 1.5F))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                int centerX = Width - 17; int centerY = header.Top + header.Height / 2;
                if (expanded) { g.DrawLine(p, centerX - 4, centerY + 2, centerX, centerY - 2); g.DrawLine(p, centerX, centerY - 2, centerX + 4, centerY + 2); }
                else { g.DrawLine(p, centerX - 4, centerY - 2, centerX, centerY + 2); g.DrawLine(p, centerX, centerY + 2, centerX + 4, centerY - 2); }
            }

            if (!expanded) return;
            Rectangle menuShadow = new Rectangle(1, HeaderHeight + 7, Math.Max(1, Width - 3), Math.Max(1, items.Count * ItemHeight + 1));
            Rectangle menu = new Rectangle(1, HeaderHeight + 4, Math.Max(1, Width - 3), Math.Max(1, items.Count * ItemHeight));
            using (var b = new SolidBrush(Color.FromArgb(40, 51, 72, 105))) UiTheme.FillRound(g, b, menuShadow, 9);
            using (var b = new SolidBrush(Color.White)) UiTheme.FillRound(g, b, menu, 9);
            using (var p = new Pen(UiTheme.BorderStrong)) using (GraphicsPath path = UiTheme.RoundRect(menu, 9)) g.DrawPath(p, path);
            int selectedIndex = SelectedIndex();
            for (int i = 0; i < items.Count; i++)
            {
                Rectangle row = new Rectangle(menu.Left + 4, menu.Top + i * ItemHeight + 3, menu.Width - 8, ItemHeight - 5);
                string item = items[i];
                bool chosen = i == selectedIndex;
                if (chosen || i == hoverIndex)
                {
                    using (var b = new SolidBrush(chosen ? UiTheme.BluePale : Color.FromArgb(244, 247, 251))) UiTheme.FillRound(g, b, row, 6);
                }
                Color itemAccent = i == 0 ? UiTheme.Blue : CategoryPalette.For(item, false).Accent;
                using (var b = new SolidBrush(itemAccent)) g.FillEllipse(b, row.Left + 8, row.Top + 9, 7, 7);
                TextRenderer.DrawText(g, item, Font, new Rectangle(row.Left + 22, row.Top, row.Width - 28, row.Height), chosen ? UiTheme.Ink : UiTheme.InkSoft, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
        }
    }

    internal sealed class AnalysisDashboard : Control
    {
        // The final panel can contain four 42px rows plus gaps. Keeping the full
        // dashboard in the scroll extent prevents the lower rows from being clipped.
        internal const int MinimumContentHeight = 940;
        internal TimelineMode Mode; internal DateTime PeriodStart; internal DateTime PeriodEnd; internal List<ActivityRow> Rows = new List<ActivityRow>();
        internal event EventHandler<TimelineItemEventArgs> PendingClassificationRequested;
        private readonly List<KeyValuePair<Rectangle, TimelineItem>> pendingRegions = new List<KeyValuePair<Rectangle, TimelineItem>>();
        private readonly System.Windows.Forms.Timer revealTimer;
        private readonly TrendCategorySelector trendCategory;
        private int revealStarted;
        private float revealProgress = 1F;
        private int hoveredPending = -1;
        private bool syncingTrendCategory;
        private string selectedTrendCategory;

        internal AnalysisDashboard()
        {
            DoubleBuffered = true; BackColor = UiTheme.Canvas; SetStyle(ControlStyles.ResizeRedraw, true);
            trendCategory = new TrendCategorySelector();
            trendCategory.SelectionChanged += delegate
            {
                if (syncingTrendCategory) return;
                selectedTrendCategory = trendCategory.SelectedCategory;
                Invalidate();
            };
            Controls.Add(trendCategory);
            revealTimer = new System.Windows.Forms.Timer { Interval = 16 };
            revealTimer.Tick += delegate
            {
                float raw = Math.Min(1F, (Environment.TickCount - revealStarted) / 280F);
                revealProgress = 1F - (float)Math.Pow(1F - raw, 3);
                Invalidate();
                if (raw >= 1F) revealTimer.Stop();
            };
        }

        internal void BeginReveal()
        {
            revealProgress = 0F; revealStarted = Environment.TickCount; revealTimer.Stop(); revealTimer.Start(); Invalidate();
        }

        internal void SetData(TimelineMode mode, DateTime start, DateTime end, List<ActivityRow> rows)
        {
            Mode = mode; PeriodStart = start; PeriodEnd = end; Rows = rows == null ? new List<ActivityRow>() : rows;
            string[] categories = Rows.Where(row => !row.IsBackground && !string.IsNullOrWhiteSpace(row.Category)).GroupBy(row => row.Category).OrderByDescending(group => group.Sum(row => row.Duration.TotalSeconds)).Select(group => group.Key).ToArray();
            if (!string.IsNullOrEmpty(selectedTrendCategory) && !categories.Contains(selectedTrendCategory)) selectedTrendCategory = null;
            syncingTrendCategory = true;
            trendCategory.SetItems(categories, selectedTrendCategory);
            syncingTrendCategory = false;
            trendCategory.Visible = Mode != TimelineMode.Day;
            PerformLayout();
            Invalidate();
        }

        internal void SelectTrendCategory(string category)
        {
            trendCategory.SelectCategory(category, false); selectedTrendCategory = trendCategory.SelectedCategory; Invalidate();
        }

        internal void OpenTrendCategoryPreview() { if (trendCategory.Visible && !trendCategory.Expanded) trendCategory.ClickForProbe(new Point(10, 10)); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int pad = ClientSize.Width >= 1400 ? 30 : 22; int width = Math.Max(1, ClientSize.Width - pad * 2); int top = 18;
            int titleHeight = UiTheme.LineHeight(16F, FontStyle.Bold) + 4; int periodHeight = UiTheme.LineHeight(8.5F, FontStyle.Regular) + 3;
            int cardTop = top + titleHeight + periodHeight + 14; int cardHeight = 76;
            int chartTop = cardTop + cardHeight + 14; int leftWidth = Math.Max(360, (int)(width * .45F)); int rightX = pad + leftWidth + 14; int rightWidth = Math.Max(360, width - leftWidth - 14);
            trendCategory.SetAnchorBounds(new Rectangle(rightX + rightWidth - 176, chartTop + 10, 158, 32));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int next = -1; for (int i = 0; i < pendingRegions.Count; i++) if (pendingRegions[i].Key.Contains(e.Location)) { next = i; break; }
            if (next != hoveredPending) { hoveredPending = next; Cursor = next >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hoveredPending = -1; Cursor = Cursors.Default; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            foreach (KeyValuePair<Rectangle, TimelineItem> hit in pendingRegions) if (hit.Key.Contains(e.Location)) { if (PendingClassificationRequested != null) PendingClassificationRequested(this, new TimelineItemEventArgs(hit.Value)); return; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(UiTheme.Canvas); pendingRegions.Clear();
            int pad = ClientSize.Width >= 1400 ? 30 : 22; int width = Math.Max(1, ClientSize.Width - pad * 2); int top = 18;
            int titleHeight = UiTheme.LineHeight(16F, FontStyle.Bold) + 4; int periodHeight = UiTheme.LineHeight(8.5F, FontStyle.Regular) + 3;
            using (var f = UiTheme.Font(16F, FontStyle.Bold)) TextRenderer.DrawText(g, "时间使用概览", f, new Rectangle(pad, top, width, titleHeight), UiTheme.Ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            using (var f = UiTheme.Font(8.5F, FontStyle.Regular)) TextRenderer.DrawText(g, PeriodText() + "  ·  数据只负责呈现，行动建议请前往左侧“改进”", f, new Rectangle(pad, top + titleHeight + 1, width, periodHeight), UiTheme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            List<ActivityRow> foreground = Rows.Where(r => !r.IsBackground).ToList(); List<ActivityRow> background = Rows.Where(r => r.IsBackground).ToList();
            double focus = foreground.Sum(r => r.Duration.TotalSeconds); double parallel = DurationMath.UniqueDuration(background).TotalSeconds; double classified = focus <= 0 ? 0 : foreground.Where(r => r.Category != "待归类").Sum(r => r.Duration.TotalSeconds) / focus;
            int switches = CountMeaningfulSwitches(foreground); double focusHours = Math.Max(1.0 / 60, focus / 3600D); double switchesPerHour = switches / focusHours;
            int cardTop = top + titleHeight + periodHeight + 14; int gap = 12; int cardWidth = Math.Max(116, (width - gap * 3) / 4); int cardHeight = 76;
            DrawKpi(g, new Rectangle(pad, cardTop, cardWidth, cardHeight), "前台专注", DashboardForm.FormatDuration(TimeSpan.FromSeconds(focus)), UiTheme.Blue);
            DrawKpi(g, new Rectangle(pad + (cardWidth + gap), cardTop, cardWidth, cardHeight), "后台覆盖", DashboardForm.FormatDuration(TimeSpan.FromSeconds(parallel)), Color.FromArgb(133, 112, 194));
            DrawKpi(g, new Rectangle(pad + (cardWidth + gap) * 2, cardTop, cardWidth, cardHeight), "已归类", classified.ToString("P0"), Color.FromArgb(57, 151, 132));
            DrawKpi(g, new Rectangle(pad + (cardWidth + gap) * 3, cardTop, Math.Max(116, width - (cardWidth + gap) * 3), cardHeight), "有效切换", switchesPerHour.ToString("0.0") + " 次/小时", Color.FromArgb(230, 145, 60));
            int chartTop = cardTop + cardHeight + 14; int leftWidth = Math.Max(360, (int)(width * .45F)); int rightX = pad + leftWidth + 14; int rightWidth = Math.Max(360, width - leftWidth - 14); int chartHeight = 296;
            Rectangle categoryChart = new Rectangle(pad, chartTop, leftWidth, chartHeight); Rectangle dailyChart = new Rectangle(rightX, chartTop, rightWidth, chartHeight);
            DrawCategoryChart(g, categoryChart, foreground, focus, revealProgress);
            trendCategory.Visible = Mode != TimelineMode.Day;
            DrawDailyChart(g, dailyChart, foreground, revealProgress);
            int hourTop = chartTop + chartHeight + 14; int hourHeight = 174;
            DrawHourDistribution(g, new Rectangle(pad, hourTop, width, hourHeight), foreground, revealProgress);
            int pendingTop = hourTop + hourHeight + 14;
            DrawPendingClassification(g, new Rectangle(pad, pendingTop, width, Math.Max(154, ClientSize.Height - pendingTop - 16)), foreground);
        }

        internal static int CountMeaningfulSwitches(IEnumerable<ActivityRow> source)
        {
            List<ActivityRow> rows = source.Where(row => row.End > row.Start && row.Duration.TotalSeconds >= 10).OrderBy(row => row.Start).ToList();
            if (rows.Count < 2) return 0;
            const double bridgeSeconds = 120D; int switches = 0; int index = 1; string active = TaskKey(rows[0]); DateTime activeEnd = rows[0].End;
            while (index < rows.Count)
            {
                ActivityRow row = rows[index]; string key = TaskKey(row);
                if (key == active) { if (row.End > activeEnd) activeEnd = row.End; index++; continue; }
                bool bridged = false;
                for (int look = index + 1; look < rows.Count && (rows[look].Start - activeEnd).TotalSeconds <= bridgeSeconds; look++)
                {
                    if (TaskKey(rows[look]) != active) continue;
                    activeEnd = rows[look].End > activeEnd ? rows[look].End : activeEnd; index = look + 1; bridged = true; break;
                }
                if (bridged) continue;
                switches++; active = key; activeEnd = row.End; index++;
            }
            return switches;
        }

        private static string TaskKey(ActivityRow row) { return (row.Category ?? "") + "\u001f" + (row.Activity ?? "") + "\u001f" + (row.App ?? ""); }
        private string PeriodText() { if (Mode == TimelineMode.Day) return PeriodStart.ToString("yyyy年MM月dd日"); if (Mode == TimelineMode.Week) return PeriodStart.ToString("MM月dd日") + " — " + PeriodEnd.AddDays(-1).ToString("MM月dd日"); return PeriodStart.ToString("yyyy年MM月"); }
        private static void DrawKpi(Graphics g, Rectangle r, string label, string value, Color accent)
        {
            using (var shadow = new SolidBrush(Color.FromArgb(238, 242, 247))) UiTheme.FillRound(g, shadow, new Rectangle(r.Left, r.Top + 2, r.Width, r.Height), 9);
            using (var b = new SolidBrush(UiTheme.Surface)) UiTheme.FillRound(g, b, r, 9); using (var p = new Pen(UiTheme.Border)) using (var path = UiTheme.RoundRect(r, 9)) g.DrawPath(p, path); using (var b = new SolidBrush(accent)) UiTheme.FillRound(g, b, new Rectangle(r.Left + 13, r.Top + 14, 4, r.Height - 28), 2);
            int labelHeight = UiTheme.LineHeight(8F, FontStyle.Regular) + 2;
            Rectangle labelBounds = new Rectangle(r.Left + 27, r.Top + 10, r.Width - 38, labelHeight);
            using (var f = UiTheme.Font(8F, FontStyle.Regular)) TextRenderer.DrawText(g, label, f, labelBounds, UiTheme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            UiTheme.DrawFittedText(g, value, new Rectangle(r.Left + 26, labelBounds.Bottom + 3, r.Width - 36, r.Bottom - labelBounds.Bottom - 10), UiTheme.Ink, 13F, 8.5F, FontStyle.Bold, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        private static int DrawPanel(Graphics g, Rectangle r, string title)
        {
            using (var shadow = new SolidBrush(Color.FromArgb(237, 241, 246))) UiTheme.FillRound(g, shadow, new Rectangle(r.Left, r.Top + 2, r.Width, r.Height), 10);
            using (var b = new SolidBrush(UiTheme.Surface)) UiTheme.FillRound(g, b, r, 10); using (var p = new Pen(UiTheme.Border)) { using (var path = UiTheme.RoundRect(r, 10)) g.DrawPath(p, path); }
            int titleHeight = UiTheme.LineHeight(10F, FontStyle.Bold) + 4;
            using (var f = UiTheme.Font(10F, FontStyle.Bold)) TextRenderer.DrawText(g, title, f, new Rectangle(r.Left + 18, r.Top + 12, r.Width - 36, titleHeight), UiTheme.Ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            return r.Top + 12 + titleHeight + 8;
        }
        private sealed class CategoryTotal
        {
            internal readonly string Name; internal readonly double Seconds;
            internal CategoryTotal(string name, double seconds) { Name = name; Seconds = seconds; }
        }

        private static void DrawCategoryChart(Graphics g, Rectangle r, List<ActivityRow> rows, double total, float reveal)
        {
            int contentTop = DrawPanel(g, r, "时间花在哪里"); List<CategoryTotal> groups = rows.GroupBy(x => x.Category).Select(group => new CategoryTotal(group.Key, group.Sum(value => value.Duration.TotalSeconds))).OrderByDescending(group => group.Seconds).ToList();
            if (groups.Count > 8) { double other = groups.Skip(7).Sum(group => group.Seconds); groups = groups.Take(7).Concat(new[] { new CategoryTotal("其他", other) }).ToList(); }
            int availableHeight = Math.Max(120, r.Bottom - contentTop - 14); int legendWidth = r.Width < 520 ? 132 : 176; int columnGap = r.Width < 520 ? 22 : 32;
            int diameter = Math.Max(124, Math.Min(Math.Min(210, availableHeight - 16), r.Width - 44 - legendWidth - columnGap));
            int compositionWidth = diameter + columnGap + legendWidth; int compositionLeft = r.Left + Math.Max(20, (r.Width - compositionWidth) / 2);
            Rectangle pie = new Rectangle(compositionLeft, contentTop + Math.Max(4, (availableHeight - diameter) / 2), diameter, diameter); int stroke = Math.Max(16, Math.Min(24, diameter / 10));
            using (var track = new Pen(Color.FromArgb(233, 236, 240), stroke)) { track.StartCap = LineCap.Flat; track.EndCap = LineCap.Flat; g.DrawArc(track, pie, 0, 359.9F); }
            float angle = -90;
            foreach (var group in groups)
            {
                double seconds = group.Seconds; float fullSweep = (float)(seconds / Math.Max(1, total) * 360); float sweep = Math.Max(0, fullSweep * reveal);
                CategoryPalette palette = CategoryPalette.For(group.Name, false);
                using (var p = new Pen(palette.Accent, stroke)) { p.StartCap = LineCap.Flat; p.EndCap = LineCap.Flat; if (total > 0 && sweep > .1F) g.DrawArc(p, pie, angle - .45F, sweep + .9F); }
                angle += fullSweep;
            }
            Rectangle center = Rectangle.Inflate(pie, -stroke - 5, -stroke - 5); int centerY = center.Top + center.Height / 2;
            using (var f = UiTheme.Font(7.2F, FontStyle.Regular)) TextRenderer.DrawText(g, "总专注", f, new Rectangle(center.Left, centerY - 31, center.Width, 18), UiTheme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            string duration = DashboardForm.FormatDuration(TimeSpan.FromSeconds(total));
            UiTheme.DrawFittedText(g, duration, new Rectangle(center.Left + 2, centerY - 10, center.Width - 4, 30), UiTheme.Ink, Math.Min(13.5F, diameter / 14F), 8.5F, FontStyle.Bold, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            int legendLeft = pie.Right + columnGap; int legendRight = legendLeft + legendWidth; int rowHeight = Math.Max(24, Math.Min(31, availableHeight / Math.Max(1, groups.Count))); int y = contentTop + Math.Max(4, (availableHeight - rowHeight * groups.Count) / 2);
            foreach (var group in groups)
            {
                double seconds = group.Seconds; float share = (float)(seconds / Math.Max(1, total)); CategoryPalette palette = CategoryPalette.For(group.Name, false);
                using (var f = UiTheme.Font(8.1F, FontStyle.Regular))
                {
                    TextRenderer.DrawText(g, group.Name, f, new Rectangle(legendLeft, y, legendWidth - 48, 18), UiTheme.InkSoft, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                    TextRenderer.DrawText(g, share.ToString("P0"), f, new Rectangle(legendRight - 44, y, 44, 18), UiTheme.Ink, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                }
                Rectangle track = new Rectangle(legendLeft, y + 21, legendWidth, 3); using (var b = new SolidBrush(Color.FromArgb(230, 234, 239))) UiTheme.FillRound(g, b, track, 2);
                Rectangle fill = new Rectangle(track.Left, track.Top, Math.Max(3, (int)Math.Round(track.Width * share * reveal)), track.Height); using (var b = new SolidBrush(palette.Accent)) UiTheme.FillRound(g, b, fill, 2);
                y += rowHeight; if (y > r.Bottom - 18) break;
            }
        }
        private void DrawDailyChart(Graphics g, Rectangle r, List<ActivityRow> rows, float reveal)
        {
            if (Mode == TimelineMode.Day) { DrawDayRhythm(g, r, rows, reveal); return; }
            string title = string.IsNullOrEmpty(selectedTrendCategory) ? "每日专注趋势" : selectedTrendCategory + " · 每日趋势"; int contentTop = DrawPanel(g, r, title);
            List<ActivityRow> trendRows = string.IsNullOrEmpty(selectedTrendCategory) ? rows : rows.Where(row => string.Equals(row.Category, selectedTrendCategory, StringComparison.Ordinal)).ToList();
            int plotLeft = r.Left + 58; int plotTop = contentTop + 2; int plotBottom = r.Bottom - 38; int plotWidth = r.Right - plotLeft - 20; int plotHeight = Math.Max(30, plotBottom - plotTop);
            double[] values = BuildDailyTrend(trendRows, PeriodStart, PeriodEnd, null); int days = values.Length; double axisMaximum = BuildTrendAxisMaximum(values);
            using (var p = new Pen(UiTheme.GridStrong)) for (double tick = 0; tick <= axisMaximum + .01D; tick += 2D) { int y = plotBottom - (int)Math.Round(tick / axisMaximum * plotHeight); g.DrawLine(p, plotLeft, y, r.Right - 20, y); using (var f = UiTheme.Font(6.9F, FontStyle.Regular)) TextRenderer.DrawText(g, tick == 0 ? "0" : tick.ToString("0") + "小时", f, new Rectangle(r.Left + 5, y - 9, 47, 18), UiTheme.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix); }
            Color barColor = string.IsNullOrEmpty(selectedTrendCategory) ? UiTheme.Blue : CategoryPalette.For(selectedTrendCategory, false).Accent;
            float slot = plotWidth / (float)days; for (int i = 0; i < days; i++) { int height = (int)(values[i] / axisMaximum * (plotHeight - 4) * reveal); Rectangle bar = new Rectangle((int)(plotLeft + i * slot + Math.Max(2, slot * .16F)), plotBottom - height, Math.Max(3, (int)(slot * .68F)), height); using (var b = new SolidBrush(barColor)) UiTheme.FillRound(g, b, bar, Math.Min(4, bar.Width / 2)); if (days <= 14 || i % 5 == 0) using (var f = UiTheme.Font(7F, FontStyle.Regular)) TextRenderer.DrawText(g, PeriodStart.AddDays(i).ToString("MM/dd"), f, new Rectangle((int)(plotLeft + i * slot - 8), plotBottom + 7, (int)slot + 16, 18), UiTheme.Muted, TextFormatFlags.HorizontalCenter); }
        }

        internal static double BuildTrendAxisMaximum(IEnumerable<double> values)
        {
            double maximum = values == null || !values.Any() ? 0 : values.Max(); return Math.Max(6D, Math.Ceiling(maximum / 2D) * 2D);
        }

        internal static double[] BuildDailyTrend(IEnumerable<ActivityRow> source, DateTime start, DateTime end, string category)
        {
            List<ActivityRow> rows = source == null ? new List<ActivityRow>() : source.Where(row => !row.IsBackground && (string.IsNullOrEmpty(category) || string.Equals(row.Category, category, StringComparison.Ordinal))).ToList();
            int days = Math.Max(1, (end.Date - start.Date).Days); double[] values = new double[days];
            for (int i = 0; i < days; i++) values[i] = rows.Where(row => row.Start.Date == start.Date.AddDays(i)).Sum(row => row.Duration.TotalHours);
            return values;
        }

        private static void DrawDayRhythm(Graphics g, Rectangle r, List<ActivityRow> rows, float reveal)
        {
            int contentTop = DrawPanel(g, r, "当天活动轨迹"); var categories = rows.GroupBy(x => x.Category).OrderByDescending(x => x.Sum(v => v.Duration.TotalSeconds)).Take(5).Select(x => x.Key).ToArray();
            int labelWidth = 58; int left = r.Left + 18 + labelWidth; int right = r.Right - 18; int top = contentTop + 8; int laneHeight = Math.Max(23, (r.Bottom - top - 30) / Math.Max(1, categories.Length));
            using (var p = new Pen(UiTheme.Grid)) for (int hour = 0; hour <= 24; hour += 3) { int x = left + (right - left) * hour / 24; g.DrawLine(p, x, top, x, r.Bottom - 26); using (var f = UiTheme.Font(6.8F, FontStyle.Regular)) TextRenderer.DrawText(g, hour.ToString("00"), f, new Rectangle(x - 13, r.Bottom - 23, 26, 16), UiTheme.Muted, TextFormatFlags.HorizontalCenter); }
            if (categories.Length == 0) { using (var f = UiTheme.Font(8.5F, FontStyle.Regular)) TextRenderer.DrawText(g, "这一天还没有前台专注记录", f, new Rectangle(left, top + 42, right - left, 28), UiTheme.Muted, TextFormatFlags.HorizontalCenter); return; }
            for (int lane = 0; lane < categories.Length; lane++)
            {
                string category = categories[lane]; int y = top + lane * laneHeight;
                using (var f = UiTheme.Font(7.5F, FontStyle.Regular)) TextRenderer.DrawText(g, category, f, new Rectangle(r.Left + 16, y, labelWidth - 7, laneHeight), UiTheme.InkSoft, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                foreach (ActivityRow row in rows.Where(x => x.Category == category))
                {
                    double startHour = Math.Max(0, row.Start.TimeOfDay.TotalHours); double endHour = Math.Min(24, row.End.TimeOfDay.TotalHours); if (row.End.Date > row.Start.Date) endHour = 24;
                    int x = left + (int)((right - left) * startHour / 24D); int w = Math.Max(2, (int)((right - left) * Math.Max(0, endHour - startHour) / 24D * reveal)); CategoryPalette palette = CategoryPalette.For(category, false);
                    using (var b = new SolidBrush(palette.Accent)) UiTheme.FillRound(g, b, new Rectangle(x, y + 5, w, Math.Max(8, laneHeight - 10)), 4);
                }
            }
        }
        internal static double[] BuildHourDistribution(IEnumerable<ActivityRow> rows)
        {
            double[] values = new double[24];
            foreach (ActivityRow row in rows.Where(row => row.End > row.Start))
            {
                DateTime cursor = new DateTime(row.Start.Year, row.Start.Month, row.Start.Day, row.Start.Hour, 0, 0, row.Start.Kind);
                while (cursor < row.End)
                {
                    DateTime next = cursor.AddHours(1); DateTime from = row.Start > cursor ? row.Start : cursor; DateTime to = row.End < next ? row.End : next;
                    if (to > from) values[cursor.Hour] += (to - from).TotalSeconds;
                    cursor = next;
                }
            }
            return values;
        }

        private void DrawHourDistribution(Graphics g, Rectangle r, List<ActivityRow> rows, float reveal)
        {
            int contentTop = DrawPanel(g, r, "一天中的专注分布 · 每个记录日平均分钟"); double[] values = BuildHourDistribution(rows); int days = Math.Max(1, rows.Select(row => row.Start.Date).Distinct().Count()); double[] minutes = values.Select(v => v / 60D / days).ToArray(); double max = Math.Max(15, Math.Ceiling(minutes.Max() / 15D) * 15D);
            int plotLeft = r.Left + 48; int plotRight = r.Right - 18; int plotTop = contentTop + 2; int plotBottom = r.Bottom - 29; int plotHeight = Math.Max(30, plotBottom - plotTop); float slot = (plotRight - plotLeft) / 24F;
            using (var p = new Pen(UiTheme.Grid)) for (int line = 0; line <= 2; line++) { int y = plotBottom - line * plotHeight / 2; g.DrawLine(p, plotLeft, y, plotRight, y); using (var f = UiTheme.Font(6.7F, FontStyle.Regular)) TextRenderer.DrawText(g, (max * line / 2D).ToString("0") + "m", f, new Rectangle(r.Left + 4, y - 8, 39, 16), UiTheme.Muted, TextFormatFlags.Right); }
            for (int i = 0; i < 24; i++)
            {
                int h = (int)(minutes[i] / max * (plotHeight - 4) * reveal); Rectangle bar = new Rectangle((int)(plotLeft + i * slot + 2), plotBottom - h, Math.Max(3, (int)slot - 4), h); int alpha = 75 + (int)(Math.Min(1, minutes[i] / max) * 155); using (var b = new SolidBrush(Color.FromArgb(alpha, UiTheme.Blue))) UiTheme.FillRound(g, b, bar, 3);
                if (i % 3 == 0) using (var f = UiTheme.Font(6.8F, FontStyle.Regular)) TextRenderer.DrawText(g, i.ToString("00"), f, new Rectangle((int)(plotLeft + i * slot - 5), plotBottom + 7, (int)slot + 10, 16), UiTheme.Muted, TextFormatFlags.HorizontalCenter);
                if (minutes[i] >= max * .72D && h > 14) using (var f = UiTheme.Font(6.5F, FontStyle.Bold)) TextRenderer.DrawText(g, minutes[i].ToString("0"), f, new Rectangle(bar.Left - 5, Math.Max(plotTop, bar.Top - 16), bar.Width + 10, 15), UiTheme.InkSoft, TextFormatFlags.HorizontalCenter);
            }
        }

        private void DrawPendingClassification(Graphics g, Rectangle r, List<ActivityRow> rows)
        {
            int contentTop = DrawPanel(g, r, "待归类队列"); var groups = rows.Where(row => row.Category == "待归类").GroupBy(row => (row.Process ?? "") + "\u001f" + (row.Title ?? ""), StringComparer.OrdinalIgnoreCase).OrderByDescending(group => group.Sum(row => row.Duration.TotalSeconds)).Take(4).ToArray();
            if (groups.Length == 0) { using (var f = UiTheme.Font(8.5F, FontStyle.Regular)) TextRenderer.DrawText(g, "当前周期没有待归类记录。", f, new Rectangle(r.Left + 18, contentTop + 10, r.Width - 36, 30), UiTheme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter); return; }
            int gap = 8; int rowHeight = Math.Max(42, Math.Min(56, (r.Bottom - contentTop - 12 - gap * (groups.Length - 1)) / groups.Length)); int y = contentTop;
            for (int i = 0; i < groups.Length; i++)
            {
                IGrouping<string, ActivityRow> group = groups[i]; ActivityRow first = group.First(); List<ActivityRow> sources = group.OrderBy(row => row.Start).ToList(); TimeSpan duration = TimeSpan.FromSeconds(sources.Sum(row => row.Duration.TotalSeconds)); Rectangle rowRect = new Rectangle(r.Left + 14, y, r.Width - 28, rowHeight); bool hover = pendingRegions.Count == hoveredPending;
                using (var b = new SolidBrush(hover ? UiTheme.BluePale : Color.White)) UiTheme.FillRound(g, b, rowRect, 7); using (var p = new Pen(hover ? Color.FromArgb(194, 211, 246) : UiTheme.Border)) using (var path = UiTheme.RoundRect(rowRect, 7)) g.DrawPath(p, path);
                string main = string.IsNullOrWhiteSpace(first.Activity) ? "未识别活动" : first.Activity; string sub = (string.IsNullOrWhiteSpace(first.App) ? "未知应用" : first.App) + " · " + sources.Count + " 段 · " + DashboardForm.FormatDuration(duration);
                using (var f = UiTheme.Font(8.5F, FontStyle.Bold)) TextRenderer.DrawText(g, main, f, new Rectangle(rowRect.Left + 14, rowRect.Top + 6, rowRect.Width - 154, 21), UiTheme.Ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                using (var f = UiTheme.Font(7.3F, FontStyle.Regular)) TextRenderer.DrawText(g, sub, f, new Rectangle(rowRect.Left + 14, rowRect.Top + 26, rowRect.Width - 154, 18), UiTheme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                Rectangle action = new Rectangle(rowRect.Right - 122, rowRect.Top + (rowRect.Height - 30) / 2, 108, 30); using (var b = new SolidBrush(UiTheme.Blue)) UiTheme.FillRound(g, b, action, 7); using (var f = UiTheme.Font(7.8F, FontStyle.Bold)) TextRenderer.DrawText(g, "选择分类", f, action, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                var item = new TimelineItem { Start = sources.Min(row => row.Start), End = sources.Max(row => row.End), Duration = duration, Category = first.Category, Activity = first.Activity, App = first.App, IsAggregate = true, AggregationNote = "待归类队列按相同窗口标题汇总。" }; foreach (ActivityRow source in sources) item.Sources.Add(source);
                pendingRegions.Add(new KeyValuePair<Rectangle, TimelineItem>(rowRect, item)); y += rowHeight + gap;
            }
        }
    }

    internal sealed class SectionCardPanel : Panel
    {
        internal SectionCardPanel() { BackColor = UiTheme.Surface; DoubleBuffered = true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); using (var p = new Pen(UiTheme.BorderStrong)) e.Graphics.DrawRectangle(p, 0, 0, Math.Max(0, Width - 1), Math.Max(0, Height - 1));
        }
    }

    internal sealed class ImprovementPanel : Panel
    {
        private readonly Label title;
        private readonly Label subtitle;
        private readonly Label periodSummary;
        private readonly SectionCardPanel connectionCard;
        private readonly SectionCardPanel adviceCard;
        private readonly Label connectionTitle;
        private readonly Label connectionNote;
        private readonly Label endpointLabel;
        private readonly Label modelLabel;
        private readonly Label keyLabel;
        private readonly Label promptLabel;
        private readonly Label adviceTitle;
        private readonly Label adviceNote;
        private readonly Panel endpointShell;
        private readonly Panel modelShell;
        private readonly Panel keyShell;
        private readonly Panel promptShell;
        private readonly Panel resultShell;
        private readonly TextBox endpoint;
        private readonly TextBox model;
        private readonly TextBox apiKey;
        private readonly TextBox systemPrompt;
        private readonly RichTextBox result;
        private readonly Label status;
        private readonly Button generate;
        private readonly Button saveSettings;
        private TimelineMode mode;
        private DateTime periodStart;
        private DateTime periodEnd;
        private List<ActivityRow> rows = new List<ActivityRow>();

        internal ImprovementPanel()
        {
            BackColor = UiTheme.Canvas; AutoScroll = true; DoubleBuffered = true;
            title = new Label { Text = "把数据变成下一步", AutoSize = true, Font = UiTheme.Font(17F, FontStyle.Bold), ForeColor = UiTheme.Ink };
            subtitle = new Label { Text = "先连接模型，再把当前周期的数据整理成可执行建议。AI 可能出错，结论仍需回到原始记录核对。", AutoSize = false, Font = UiTheme.Font(8.5F, FontStyle.Regular), ForeColor = UiTheme.Muted };
            periodSummary = new Label { AutoSize = false, BackColor = UiTheme.BluePale, ForeColor = UiTheme.InkSoft, Font = UiTheme.Font(8.8F, FontStyle.Regular), Padding = new Padding(16, 9, 16, 9) };
            connectionCard = new SectionCardPanel(); adviceCard = new SectionCardPanel();
            connectionTitle = SectionTitle("模型接入"); connectionNote = SectionNote("API Key 只保留在当前窗口；地址、模型和系统提示词可保存到本机。");
            endpointLabel = FieldLabel("API 地址"); modelLabel = FieldLabel("模型类型"); keyLabel = FieldLabel("API Key · 不保存"); promptLabel = FieldLabel("系统提示词");
            endpoint = FieldBox(false); model = FieldBox(false); apiKey = FieldBox(true); systemPrompt = FieldBox(false); systemPrompt.Multiline = true; systemPrompt.ScrollBars = ScrollBars.Vertical;
            endpointShell = FieldShell(endpoint, 8); modelShell = FieldShell(model, 8); keyShell = FieldShell(apiKey, 8); promptShell = FieldShell(systemPrompt, 9);
            adviceTitle = SectionTitle("AI 改进建议"); adviceNote = SectionNote("按 Markdown 排版呈现；建议不会修改任何原始时间记录。");
            result = new RichTextBox { BorderStyle = BorderStyle.None, ReadOnly = true, DetectUrls = true, BackColor = Color.FromArgb(249, 251, 254), ForeColor = UiTheme.InkSoft, Font = UiTheme.Font(9F, FontStyle.Regular), ScrollBars = RichTextBoxScrollBars.Vertical };
            resultShell = FieldShell(result, 14);
            status = new Label { AutoSize = false, Font = UiTheme.Font(8F, FontStyle.Regular), ForeColor = UiTheme.Muted, TextAlign = ContentAlignment.MiddleLeft };
            saveSettings = ActionButton("保存设置", false); generate = ActionButton("生成改进建议", true);
            saveSettings.Click += delegate { SaveSettings(); }; generate.Click += delegate { GenerateAdvice(); };
            connectionCard.Controls.AddRange(new Control[] { connectionTitle, connectionNote, endpointLabel, endpointShell, modelLabel, modelShell, keyLabel, keyShell, promptLabel, promptShell, saveSettings, generate, status });
            adviceCard.Controls.AddRange(new Control[] { adviceTitle, adviceNote, resultShell });
            Controls.AddRange(new Control[] { title, subtitle, periodSummary, connectionCard, adviceCard });
            AiSettings settings = AiSettings.Load(); endpoint.Text = settings.Endpoint; model.Text = settings.Model; systemPrompt.Text = settings.SystemPrompt;
            RenderMarkdown("## 等待生成\n\n配置上方模型接入信息后，点击 **生成改进建议**。\n\n- 将发送当前周期总量、分类占比、每日趋势与 24 小时分布\n- 不会发送 API Key\n- 不会修改原始记录");
            Resize += delegate { LayoutContent(); }; LayoutContent();
        }

        private static Label SectionTitle(string text) { return new Label { Text = text, AutoSize = false, Font = UiTheme.Font(11F, FontStyle.Bold), ForeColor = UiTheme.Ink }; }
        private static Label SectionNote(string text) { return new Label { Text = text, AutoSize = false, Font = UiTheme.Font(7.8F, FontStyle.Regular), ForeColor = UiTheme.Muted }; }
        private static Label FieldLabel(string text) { return new Label { Text = text, AutoSize = false, Font = UiTheme.Font(8F, FontStyle.Bold), ForeColor = UiTheme.InkSoft }; }
        private static TextBox FieldBox(bool password) { return new TextBox { BorderStyle = BorderStyle.None, Font = UiTheme.Font(8.7F, FontStyle.Regular), ForeColor = UiTheme.Ink, BackColor = UiTheme.Input, UseSystemPasswordChar = password }; }
        private static Panel FieldShell(Control field, int padding)
        {
            var shell = new Panel { BackColor = UiTheme.Input, Padding = new Padding(11, padding, 11, padding) }; field.Dock = DockStyle.Fill; shell.Controls.Add(field); return shell;
        }
        private static Button ActionButton(string text, bool primary)
        {
            var button = new Button { Text = text, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Font = UiTheme.Font(8.5F, FontStyle.Bold), BackColor = primary ? UiTheme.Blue : Color.FromArgb(246, 248, 251), ForeColor = primary ? Color.White : UiTheme.InkSoft };
            button.FlatAppearance.BorderColor = primary ? UiTheme.Blue : UiTheme.BorderStrong; if (primary) button.FlatAppearance.BorderSize = 0; return button;
        }

        private void LayoutContent()
        {
            int pad = 22; int usable = Math.Max(760, ClientSize.Width - pad * 2);
            title.Location = new Point(pad, 16); subtitle.Location = new Point(pad, 54); subtitle.Size = new Size(usable, 30); periodSummary.Location = new Point(pad, 92); periodSummary.Size = new Size(usable, 48);
            connectionCard.Location = new Point(pad, 156); connectionCard.Size = new Size(usable, 338);
            connectionTitle.Location = new Point(20, 15); connectionTitle.Size = new Size(220, 26); connectionNote.Location = new Point(20, 42); connectionNote.Size = new Size(usable - 40, 22);
            int gap = 14; int innerWidth = usable - 40; int modelWidth = Math.Max(190, (int)(innerWidth * .28F)); int endpointWidth = innerWidth - modelWidth - gap;
            endpointLabel.Location = new Point(20, 69); endpointLabel.Size = new Size(endpointWidth, 18); endpointShell.Location = new Point(20, 88); endpointShell.Size = new Size(endpointWidth, 38);
            modelLabel.Location = new Point(20 + endpointWidth + gap, 69); modelLabel.Size = new Size(modelWidth, 18); modelShell.Location = new Point(modelLabel.Left, 88); modelShell.Size = new Size(modelWidth, 38);
            keyLabel.Location = new Point(20, 137); keyLabel.Size = new Size(innerWidth, 18); keyShell.Location = new Point(20, 156); keyShell.Size = new Size(innerWidth, 38);
            promptLabel.Location = new Point(20, 205); promptLabel.Size = new Size(innerWidth, 18); promptShell.Location = new Point(20, 224); promptShell.Size = new Size(innerWidth, 62);
            saveSettings.Location = new Point(20, 298); saveSettings.Size = new Size(104, 30); generate.Location = new Point(136, 298); generate.Size = new Size(148, 30); status.Location = new Point(298, 296); status.Size = new Size(Math.Max(120, innerWidth - 298), 34);
            int adviceTop = connectionCard.Bottom + 16; adviceCard.Location = new Point(pad, adviceTop); adviceCard.Size = new Size(usable, Math.Max(230, ClientSize.Height - adviceTop - 18));
            adviceTitle.Location = new Point(20, 15); adviceTitle.Size = new Size(260, 26); adviceNote.Location = new Point(20, 42); adviceNote.Size = new Size(usable - 40, 22); resultShell.Location = new Point(20, 70); resultShell.Size = new Size(usable - 40, Math.Max(140, adviceCard.Height - 88));
            AutoScrollMinSize = new Size(820, adviceCard.Bottom + 18);
        }

        private void RenderMarkdown(string markdown)
        {
            result.SuspendLayout(); result.Clear(); string[] lines = (markdown ?? string.Empty).Replace("\r\n", "\n").Split('\n');
            foreach (string raw in lines)
            {
                string line = raw.TrimEnd(); if (line.Length == 0) { result.AppendText("\n"); continue; }
                string prefix = ""; string content = line; float size = 9F; FontStyle style = FontStyle.Regular; Color color = UiTheme.InkSoft;
                if (line.StartsWith("### ")) { content = line.Substring(4); size = 10F; style = FontStyle.Bold; color = UiTheme.Ink; }
                else if (line.StartsWith("## ")) { content = line.Substring(3); size = 12F; style = FontStyle.Bold; color = UiTheme.Ink; }
                else if (line.StartsWith("# ")) { content = line.Substring(2); size = 14F; style = FontStyle.Bold; color = UiTheme.Ink; }
                else if (line.StartsWith("- ") || line.StartsWith("* ")) { prefix = "  •  "; content = line.Substring(2); color = UiTheme.InkSoft; }
                else if (line.StartsWith("> ")) { prefix = "  │  "; content = line.Substring(2); color = UiTheme.Muted; }
                AppendMarkdownLine(prefix, content, size, style, color);
            }
            result.SelectionStart = 0; result.ScrollToCaret(); result.ResumeLayout();
        }

        private void AppendMarkdownLine(string prefix, string content, float size, FontStyle style, Color color)
        {
            result.SelectionColor = color; using (var font = UiTheme.Font(size, style)) result.SelectionFont = font; result.AppendText(prefix);
            int cursor = 0; bool bold = false;
            while (cursor < content.Length)
            {
                int marker = content.IndexOf("**", cursor, StringComparison.Ordinal); int end = marker < 0 ? content.Length : marker;
                if (end > cursor) { result.SelectionColor = color; using (var font = UiTheme.Font(size, bold ? style | FontStyle.Bold : style)) result.SelectionFont = font; result.AppendText(content.Substring(cursor, end - cursor)); }
                if (marker < 0) break; bold = !bold; cursor = marker + 2;
            }
            result.AppendText("\n");
        }

        internal static string ProbeMarkdownRendering()
        {
            using (var panel = new ImprovementPanel())
            {
                int index = panel.result.Text.IndexOf("生成改进建议", StringComparison.Ordinal); bool bold = false;
                if (index >= 0) { panel.result.Select(index, 2); Font selected = panel.result.SelectionFont; bold = selected != null && selected.Bold; }
                return "text=" + (panel.result.Text.Contains("等待生成") && panel.result.Text.Contains("不会发送 API Key")) + " bold=" + bold;
            }
        }

        internal void SetPeriod(TimelineMode value, DateTime start, DateTime end, List<ActivityRow> source)
        {
            mode = value; periodStart = start; periodEnd = end; rows = source == null ? new List<ActivityRow>() : source.ToList();
            List<ActivityRow> foreground = rows.Where(row => !row.IsBackground).ToList(); double seconds = foreground.Sum(row => row.Duration.TotalSeconds); int pending = foreground.Count(row => row.Category == "待归类");
            periodSummary.Text = PeriodText() + "    前台专注 " + DashboardForm.FormatDuration(TimeSpan.FromSeconds(seconds)) + "    有效切换 " + AnalysisDashboard.CountMeaningfulSwitches(foreground) + " 次    待归类 " + pending + " 段";
        }

        private string PeriodText() { if (mode == TimelineMode.Day) return periodStart.ToString("yyyy年MM月dd日"); if (mode == TimelineMode.Week) return periodStart.ToString("MM月dd日") + " — " + periodEnd.AddDays(-1).ToString("MM月dd日"); return periodStart.ToString("yyyy年MM月"); }

        private void SaveSettings()
        {
            try { AiSettings.Save(new AiSettings { Endpoint = endpoint.Text.Trim(), Model = model.Text.Trim(), SystemPrompt = systemPrompt.Text.Trim() }); status.ForeColor = Color.FromArgb(57, 151, 132); status.Text = "设置已保存（不含 Key）"; }
            catch (Exception error) { AppLog.Error("Save AI settings", error); status.ForeColor = Color.FromArgb(185, 74, 74); status.Text = "保存失败，请查看 errors.log"; }
        }

        private void GenerateAdvice()
        {
            string endpointValue = endpoint.Text.Trim(); string modelValue = model.Text.Trim(); string promptValue = systemPrompt.Text.Trim(); string keyValue = apiKey.Text.Trim();
            if (keyValue.Length == 0) keyValue = Environment.GetEnvironmentVariable("LBC_AI_API_KEY") ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? "";
            Uri uri; if (!Uri.TryCreate(endpointValue, UriKind.Absolute, out uri) || (uri.Scheme != Uri.UriSchemeHttps && !uri.IsLoopback)) { status.ForeColor = Color.FromArgb(185, 74, 74); status.Text = "请填写 HTTPS 地址（本机接口可用 HTTP）"; return; }
            if (modelValue.Length == 0 || promptValue.Length == 0 || keyValue.Length == 0) { status.ForeColor = Color.FromArgb(185, 74, 74); status.Text = "模型、提示词和 API Key 都不能为空"; return; }
            SaveSettings(); string input = BuildAnalysisInput(); generate.Enabled = false; generate.Text = "生成中…"; status.ForeColor = UiTheme.Muted; status.Text = "正在发送汇总数据";
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string advice = AiImprovementService.Generate(endpointValue, modelValue, keyValue, promptValue, input);
                    if (!IsDisposed) BeginInvoke((MethodInvoker)delegate { RenderMarkdown(advice); status.ForeColor = Color.FromArgb(57, 151, 132); status.Text = "已生成 · 请结合原始记录判断"; generate.Enabled = true; generate.Text = "重新生成"; });
                }
                catch (Exception error)
                {
                    AppLog.Error("Generate AI improvement", error); if (!IsDisposed) BeginInvoke((MethodInvoker)delegate { status.ForeColor = Color.FromArgb(185, 74, 74); status.Text = "生成失败：" + ShortError(error.Message); generate.Enabled = true; generate.Text = "重试"; });
                }
            });
        }

        private string BuildAnalysisInput()
        {
            List<ActivityRow> foreground = rows.Where(row => !row.IsBackground).ToList(); List<ActivityRow> background = rows.Where(row => row.IsBackground).ToList(); var text = new StringBuilder();
            text.AppendLine("请基于下面的本地时间使用汇总，给出具体、可验证的改进建议。"); text.AppendLine("周期：" + PeriodText());
            text.AppendLine("前台专注：" + DashboardForm.FormatDuration(TimeSpan.FromSeconds(foreground.Sum(row => row.Duration.TotalSeconds)))); text.AppendLine("后台覆盖：" + DashboardForm.FormatDuration(DurationMath.UniqueDuration(background))); text.AppendLine("有效切换：" + AnalysisDashboard.CountMeaningfulSwitches(foreground) + " 次（2 分钟内回到同一任务的短暂中断已合并）");
            text.AppendLine("分类占比："); foreach (var group in foreground.GroupBy(row => row.Category).OrderByDescending(group => group.Sum(row => row.Duration.TotalSeconds)).Take(10)) text.AppendLine("- " + group.Key + "：" + DashboardForm.FormatDuration(TimeSpan.FromSeconds(group.Sum(row => row.Duration.TotalSeconds))));
            text.AppendLine("每日专注："); foreach (var group in foreground.GroupBy(row => row.Start.Date).OrderBy(group => group.Key)) text.AppendLine("- " + group.Key.ToString("yyyy-MM-dd") + "：" + DashboardForm.FormatDuration(TimeSpan.FromSeconds(group.Sum(row => row.Duration.TotalSeconds))));
            double[] hours = AnalysisDashboard.BuildHourDistribution(foreground); text.AppendLine("24 小时分布（总分钟，00-23 时）："); text.AppendLine(string.Join(", ", hours.Select((seconds, hour) => hour.ToString("00") + "=" + Math.Round(seconds / 60D).ToString("0"))));
            text.AppendLine("主要活动："); foreach (var group in foreground.GroupBy(row => (row.Category ?? "") + " / " + (row.Activity ?? "")).OrderByDescending(group => group.Sum(row => row.Duration.TotalSeconds)).Take(12)) text.AppendLine("- " + group.Key + "：" + DashboardForm.FormatDuration(TimeSpan.FromSeconds(group.Sum(row => row.Duration.TotalSeconds))));
            int pending = foreground.Count(row => row.Category == "待归类"); text.AppendLine("待归类片段：" + pending + "。请区分数据质量问题与真实行为，不要把查看后台结果等短暂中断夸大为注意力切换。");
            return text.ToString();
        }

        private static string ShortError(string value) { string text = (value ?? "未知错误").Replace("\r", " ").Replace("\n", " "); return text.Length <= 72 ? text : text.Substring(0, 72) + "…"; }
    }

    internal sealed class AiSettings
    {
        internal string Endpoint = "https://api.openai.com/v1/responses";
        internal string Model = "gpt-5.4";
        internal string SystemPrompt = "你是一名克制、重证据的时间使用教练。只根据给出的数据判断，不虚构原因。先指出数据质量限制，再给出最多三条按优先级排序的改进建议；每条必须包含数据依据、下一周期的具体行动和可量化验收指标。把2分钟内回到同一任务的短暂中断视为连续工作，不据此批评用户频繁切换。使用简洁中文。";
        private static string PathValue { get { return Path.Combine(Program.DataDirectory, "ai-settings.ini"); } }
        internal static AiSettings Load()
        {
            var value = new AiSettings(); if (!File.Exists(PathValue)) return value;
            try { foreach (string line in File.ReadAllLines(PathValue, Encoding.UTF8)) { int at = line.IndexOf('='); if (at < 1) continue; string key = line.Substring(0, at); string decoded = Encoding.UTF8.GetString(Convert.FromBase64String(line.Substring(at + 1))); if (key == "endpoint") value.Endpoint = decoded; else if (key == "model") value.Model = decoded; else if (key == "prompt") value.SystemPrompt = decoded; } } catch (Exception error) { AppLog.Error("Load AI settings", error); }
            return value;
        }
        internal static void Save(AiSettings value)
        {
            Directory.CreateDirectory(Program.DataDirectory); string temporary = PathValue + ".tmp"; Func<string, string> encode = text => Convert.ToBase64String(Encoding.UTF8.GetBytes(text ?? ""));
            File.WriteAllLines(temporary, new[] { "endpoint=" + encode(value.Endpoint), "model=" + encode(value.Model), "prompt=" + encode(value.SystemPrompt) }, new UTF8Encoding(false));
            if (File.Exists(PathValue)) File.Replace(temporary, PathValue, PathValue + ".bak", true); else File.Move(temporary, PathValue);
        }
    }

    internal static class AiImprovementService
    {
        internal static string Generate(string endpoint, string model, string apiKey, string instructions, string input)
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 };
            var payload = new Dictionary<string, object> { { "model", model }, { "instructions", instructions }, { "input", input }, { "max_output_tokens", 1200 }, { "store", false } };
            byte[] body = Encoding.UTF8.GetBytes(serializer.Serialize(payload)); var request = (HttpWebRequest)WebRequest.Create(endpoint); request.Method = "POST"; request.ContentType = "application/json"; request.Accept = "application/json"; request.Headers[HttpRequestHeader.Authorization] = "Bearer " + apiKey; request.Timeout = 60000; request.ReadWriteTimeout = 60000; request.ContentLength = body.Length;
            try
            {
                using (Stream stream = request.GetRequestStream()) stream.Write(body, 0, body.Length);
                using (var response = (HttpWebResponse)request.GetResponse()) using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8)) return ExtractText(serializer.DeserializeObject(reader.ReadToEnd()));
            }
            catch (WebException error)
            {
                string detail = ""; if (error.Response != null) using (var reader = new StreamReader(error.Response.GetResponseStream(), Encoding.UTF8)) detail = reader.ReadToEnd();
                throw new InvalidOperationException(ExtractApiError(serializer, detail, error.Message));
            }
        }

        internal static string ExtractTextFromJson(string json) { return ExtractText(new JavaScriptSerializer().DeserializeObject(json)); }

        private static string ExtractText(object root)
        {
            var pieces = new List<string>(); CollectText(root, pieces); string text = string.Join("\r\n", pieces.Where(piece => !string.IsNullOrWhiteSpace(piece)).Distinct()); if (text.Length == 0) throw new InvalidOperationException("接口返回成功，但没有找到 output_text。请确认它兼容 Responses API。"); return text;
        }
        private static void CollectText(object value, List<string> pieces)
        {
            var dictionary = value as IDictionary<string, object>; if (dictionary != null) { object type; object text; if (dictionary.TryGetValue("type", out type) && Convert.ToString(type) == "output_text" && dictionary.TryGetValue("text", out text)) pieces.Add(Convert.ToString(text)); foreach (object child in dictionary.Values) CollectText(child, pieces); return; }
            var sequence = value as System.Collections.IEnumerable; if (sequence != null && !(value is string)) foreach (object child in sequence) CollectText(child, pieces);
        }
        private static string ExtractApiError(JavaScriptSerializer serializer, string json, string fallback)
        {
            try { var root = serializer.DeserializeObject(json) as IDictionary<string, object>; object error; if (root != null && root.TryGetValue("error", out error)) { var detail = error as IDictionary<string, object>; object message; if (detail != null && detail.TryGetValue("message", out message)) return Convert.ToString(message); } } catch { }
            return string.IsNullOrWhiteSpace(json) ? fallback : json;
        }
    }
}
