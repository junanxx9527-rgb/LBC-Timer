using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace LbcTimer
{
    internal enum FocusPhase { Ready, Focus, FocusPaused, Break, BreakPaused }

    internal sealed class FocusPlan
    {
        internal int FocusMinutes = 50;
        internal int ShortBreakMinutes = 7;
        internal int LongBreakMinutes = 15;
        internal int LongBreakEvery = 2;
    }

    internal sealed class StudyBaseline
    {
        internal int Days;
        internal int EligibleBlocks;
        internal double MedianSpanMinutes;
        internal double UpperQuartileSpanMinutes;
        internal double LongestSpanMinutes;

        internal static StudyBaseline Calculate(int lookbackDays)
        {
            DateTime end = DateTime.Today;
            DateTime start = end.AddDays(-Math.Max(1, lookbackDays) + 1);
            var learning = new List<ActivityRow>();
            var activeDays = new HashSet<DateTime>();
            for (DateTime date = start; date <= end; date = date.AddDays(1))
            {
                List<ActivityRow> rows = ActivityReader.Read(date, false).Where(row => row.Category == "学习" && row.End > row.Start).OrderBy(row => row.Start).ToList();
                if (rows.Count > 0) activeDays.Add(date.Date);
                learning.AddRange(rows);
            }
            var spans = new List<double>();
            DateTime blockStart = DateTime.MinValue;
            DateTime blockEnd = DateTime.MinValue;
            double activeSeconds = 0;
            foreach (ActivityRow row in learning.OrderBy(row => row.Start))
            {
                bool newBlock = blockStart == DateTime.MinValue || row.Start.Date != blockStart.Date || (row.Start - blockEnd).TotalMinutes > 5;
                if (newBlock)
                {
                    AddBlock(spans, blockStart, blockEnd, activeSeconds);
                    blockStart = row.Start; blockEnd = row.End; activeSeconds = row.Duration.TotalSeconds;
                }
                else
                {
                    if (row.End > blockEnd) blockEnd = row.End;
                    activeSeconds += row.Duration.TotalSeconds;
                }
            }
            AddBlock(spans, blockStart, blockEnd, activeSeconds);
            spans.Sort();
            return new StudyBaseline
            {
                Days = activeDays.Count,
                EligibleBlocks = spans.Count,
                MedianSpanMinutes = Percentile(spans, .50D),
                UpperQuartileSpanMinutes = Percentile(spans, .75D),
                LongestSpanMinutes = spans.Count == 0 ? 0 : spans[spans.Count - 1]
            };
        }

        private static void AddBlock(List<double> spans, DateTime start, DateTime end, double activeSeconds)
        {
            if (start != DateTime.MinValue && activeSeconds >= 10D * 60D) spans.Add(Math.Max(activeSeconds / 60D, (end - start).TotalMinutes));
        }

        private static double Percentile(List<double> values, double percentile)
        {
            if (values.Count == 0) return 0;
            int index = (int)Math.Floor((values.Count - 1) * percentile);
            return values[Math.Max(0, Math.Min(values.Count - 1, index))];
        }

        internal FocusPlan Recommend()
        {
            double upper = UpperQuartileSpanMinutes;
            int focus = upper >= 110 ? 90 : upper >= 85 ? 75 : upper >= 62 ? 60 : upper >= 42 ? 50 : 40;
            int rest = focus >= 85 ? 10 : focus >= 60 ? 8 : focus >= 45 ? 7 : 5;
            return new FocusPlan { FocusMinutes = focus, ShortBreakMinutes = rest, LongBreakMinutes = 15, LongBreakEvery = Math.Max(2, (int)Math.Round(100D / focus)) };
        }
    }

    internal sealed class FocusTimerSnapshot
    {
        internal FocusPhase Phase = FocusPhase.Ready;
        internal FocusPlan Plan = new FocusPlan();
        internal string SessionId = "";
        internal string Task = "";
        internal DateTime StartedUtc = DateTime.MinValue;
        internal DateTime EndsUtc = DateTime.MinValue;
        internal int RemainingSeconds;
        internal int PlannedSeconds;
        internal int CompletedInSet;
        internal bool IsLongBreak;
        internal int EyeCueIndex;
        internal int NoticeVersion;
        internal int ClaimedNoticeVersion;
        internal string NoticeText = "";
        internal DateTime AdaptationCursorUtc = DateTime.MinValue;
        internal int AdaptationCycle;
        internal string LastAdaptationText = "";

        internal bool IsRunning { get { return Phase == FocusPhase.Focus || Phase == FocusPhase.Break; } }
        internal bool IsPaused { get { return Phase == FocusPhase.FocusPaused || Phase == FocusPhase.BreakPaused; } }
        internal bool IsFocus { get { return Phase == FocusPhase.Focus || Phase == FocusPhase.FocusPaused; } }
        internal bool IsBreak { get { return Phase == FocusPhase.Break || Phase == FocusPhase.BreakPaused; } }
        internal int SecondsLeft(DateTime utcNow)
        {
            if (IsRunning) return Math.Max(0, (int)Math.Ceiling((EndsUtc - utcNow).TotalSeconds));
            if (IsPaused) return Math.Max(0, RemainingSeconds);
            return Math.Max(0, Plan.FocusMinutes * 60);
        }
    }

    internal sealed class FocusTimerNotice
    {
        internal readonly string Text;
        internal FocusTimerNotice(string text) { Text = text; }
    }

    internal sealed class FocusAdaptation
    {
        internal const int SampleSize = 8;
        internal const int MinimumActiveDays = 3;
        private const int RecentDays = 21;
        internal readonly string Text;
        internal readonly FocusPlan SuggestedPlan;
        internal readonly bool HasSuggestion;
        internal readonly bool ReadyToCommit;
        internal readonly DateTime EvaluatedThroughUtc;
        internal readonly int FocusCount;
        internal readonly int ActiveDays;
        internal readonly double CompletionRate;
        internal readonly double RealizationRate;
        internal readonly double BreakRate;
        internal readonly string Reason;
        private FocusAdaptation(string text, FocusPlan plan, bool hasSuggestion, bool readyToCommit, DateTime evaluatedThroughUtc, int focusCount, int activeDays, double completionRate, double realizationRate, double breakRate, string reason)
        {
            Text = text; SuggestedPlan = plan; HasSuggestion = hasSuggestion; ReadyToCommit = readyToCommit; EvaluatedThroughUtc = evaluatedThroughUtc; FocusCount = focusCount; ActiveDays = activeDays; CompletionRate = completionRate; RealizationRate = realizationRate; BreakRate = breakRate; Reason = reason;
        }

        internal static FocusAdaptation Evaluate(FocusPlan current, DateTime cursorUtc)
        {
            string path = Path.Combine(Program.DataDirectory, "focus-sessions.tsv");
            var rows = new List<FocusSessionRecord>();
            try
            {
                if (File.Exists(path)) rows = File.ReadLines(path, Encoding.UTF8).Skip(1).Select(Parse).Where(row => row != null).ToList();
            }
            catch (Exception error) { AppLog.Error("Read focus adaptation history", error); }
            return EvaluateSamples(current, cursorUtc, DateTime.UtcNow, rows);
        }

        internal static FocusAdaptation EvaluateSamples(FocusPlan current, DateTime cursorUtc, DateTime nowUtc, IEnumerable<FocusSessionRecord> source)
        {
            DateTime recentCutoff = nowUtc.AddDays(-RecentDays);
            DateTime effectiveCursor = cursorUtc > recentCutoff ? cursorUtc : recentCutoff;
            List<FocusSessionRecord> rows = source.Where(row => row.StartUtc > effectiveCursor && row.StartUtc <= nowUtc).OrderBy(row => row.StartUtc).ToList();
            List<FocusSessionRecord> allFocus = rows.Where(row => row.Phase == "focus").ToList();
            List<FocusSessionRecord> focusRows = allFocus.Skip(Math.Max(0, allFocus.Count - SampleSize)).Take(SampleSize).ToList();
            int activeDays = focusRows.Select(row => row.StartUtc.ToLocalTime().Date).Distinct().Count();
            if (focusRows.Count < SampleSize || activeDays < MinimumActiveDays)
            {
                string waiting = "本轮已记录 " + focusRows.Count + " / " + SampleSize + " 段，覆盖 " + activeDays + " / " + MinimumActiveDays + " 个学习日；样本够后自动评估，只会小步调整。";
                return new FocusAdaptation(waiting, Copy(current), false, false, DateTime.MinValue, focusRows.Count, activeDays, 0, 0, 0, "样本尚未达到固定评估门槛");
            }

            List<FocusSessionRecord> breaks = rows.Where(row => row.Phase == "break" && row.StartUtc >= focusRows[0].StartUtc).Take(SampleSize).ToList();
            DateTime throughUtc = breaks.Count == 0 ? focusRows[focusRows.Count - 1].EndUtc : new DateTime(Math.Max(focusRows[focusRows.Count - 1].EndUtc.Ticks, breaks[breaks.Count - 1].EndUtc.Ticks), DateTimeKind.Utc);
            int completed = focusRows.Count(row => row.Result == "completed");
            double completionRate = completed / (double)SampleSize;
            double realizationRate = focusRows.Average(row => Ratio(row.ActualSeconds, row.PlannedSeconds));
            int meaningfulBreaks = breaks.Count(row => row.Result == "completed" || Ratio(row.ActualSeconds, row.PlannedSeconds) >= .80D);
            double breakRate = meaningfulBreaks / (double)SampleSize;
            FocusPlan next = Copy(current);
            string reason;

            if (current.FocusMinutes > 60)
            {
                next.FocusMinutes = Math.Max(60, current.FocusMinutes - 5);
                reason = "连续专注仍高于 60 分钟，按健康边界下调 5 分钟";
            }
            else if ((completionRate < .70D || realizationRate < .75D) && current.FocusMinutes > 25)
            {
                next.FocusMinutes = Math.Max(25, current.FocusMinutes - 5);
                reason = "完成率或实际坚持比例偏低，下轮把专注缩短 5 分钟";
            }
            else if (breakRate < .70D && current.FocusMinutes > 25)
            {
                next.FocusMinutes = Math.Max(25, current.FocusMinutes - 5);
                reason = "有效离屏休息不足，下轮缩短专注 5 分钟，让恢复出现得更频繁";
            }
            else if (current.ShortBreakMinutes < HealthyBreakFloor(current.FocusMinutes))
            {
                next.ShortBreakMinutes = current.ShortBreakMinutes + 1;
                reason = "短休息低于当前专注长度的恢复下限，下轮增加 1 分钟";
            }
            else if (current.FocusMinutes < 50 && completionRate >= .90D && realizationRate >= .95D && breakRate >= .80D)
            {
                next.FocusMinutes = Math.Min(50, current.FocusMinutes + 5);
                reason = "专注和休息连续稳定，下轮在 50 分钟上限内增加 5 分钟";
            }
            else reason = "完成、坚持与休息均处于稳定区间，下一轮保持不变";

            next.LongBreakMinutes = Math.Max(15, next.LongBreakMinutes);
            next.LongBreakEvery = HealthyLongBreakEvery(next.FocusMinutes);
            bool changed = !Same(current, next);
            string metrics = "完成率 " + completionRate.ToString("P0") + "、实际坚持 " + realizationRate.ToString("P0") + "、有效休息 " + breakRate.ToString("P0");
            string text = changed ? "固定算法已得到下一轮 " + next.FocusMinutes + "+" + next.ShortBreakMinutes + "：" + metrics + "；" + reason + "。" : "本轮 " + metrics + "；方案稳定，下一轮保持 " + current.FocusMinutes + "+" + current.ShortBreakMinutes + "。";
            return new FocusAdaptation(text, next, changed, true, throughUtc, SampleSize, activeDays, completionRate, realizationRate, breakRate, reason);
        }

        private static FocusSessionRecord Parse(string line)
        {
            string[] parts = line.Split('\t'); DateTime start; DateTime end; int planned; int actual;
            if (parts.Length < 7 || !DateTime.TryParse(parts[2], null, DateTimeStyles.RoundtripKind, out start) || !DateTime.TryParse(parts[3], null, DateTimeStyles.RoundtripKind, out end) || !int.TryParse(parts[4], out planned) || !int.TryParse(parts[5], out actual)) return null;
            return new FocusSessionRecord { Phase = parts[1], StartUtc = start.ToUniversalTime(), EndUtc = end.ToUniversalTime(), PlannedSeconds = planned, ActualSeconds = actual, Result = parts[6] };
        }

        private static FocusPlan Copy(FocusPlan plan) { return new FocusPlan { FocusMinutes = plan.FocusMinutes, ShortBreakMinutes = plan.ShortBreakMinutes, LongBreakMinutes = plan.LongBreakMinutes, LongBreakEvery = plan.LongBreakEvery }; }
        private static bool Same(FocusPlan left, FocusPlan right) { return left.FocusMinutes == right.FocusMinutes && left.ShortBreakMinutes == right.ShortBreakMinutes && left.LongBreakMinutes == right.LongBreakMinutes && left.LongBreakEvery == right.LongBreakEvery; }
        private static double Ratio(int actual, int planned) { return Math.Max(0, Math.Min(1D, actual / (double)Math.Max(1, planned))); }
        private static int HealthyBreakFloor(int focusMinutes) { return focusMinutes >= 60 ? 8 : focusMinutes >= 45 ? 7 : 5; }
        private static int HealthyLongBreakEvery(int focusMinutes) { return Math.Max(2, Math.Min(4, 120 / Math.Max(25, focusMinutes))); }
    }

    internal sealed class FocusSessionRecord
    {
        internal string Phase = "";
        internal DateTime StartUtc;
        internal DateTime EndUtc;
        internal int PlannedSeconds;
        internal int ActualSeconds;
        internal string Result = "";
    }

    internal static class FocusTimerService
    {
        private const string MutexName = "Local\\LbcTimer.FocusTimerState";
        private static string StatePath { get { return Path.Combine(Program.DataDirectory, "focus-timer-state.ini"); } }
        private static string HistoryPath { get { return Path.Combine(Program.DataDirectory, "focus-sessions.tsv"); } }

        internal static FocusTimerSnapshot LoadAndAdvance()
        {
            return Locked(delegate
            {
                FocusTimerSnapshot state = LoadUnsafe();
                DateTime now = DateTime.UtcNow; bool changed = AdvanceUnsafe(state, now, true);
                if (state.Phase == FocusPhase.Ready && ApplyAdaptationUnsafe(state, now)) changed = true;
                if (changed) SaveUnsafe(state);
                return state;
            });
        }

        internal static FocusTimerSnapshot StartFocus(string task)
        {
            return Locked(delegate
            {
                FocusTimerSnapshot state = LoadUnsafe();
                DateTime now = DateTime.UtcNow;
                ApplyAdaptationUnsafe(state, now);
                state.Phase = FocusPhase.Focus; state.SessionId = Guid.NewGuid().ToString("N"); state.Task = Clean(task);
                state.StartedUtc = now; state.PlannedSeconds = state.Plan.FocusMinutes * 60; state.RemainingSeconds = state.PlannedSeconds; state.EndsUtc = now.AddSeconds(state.PlannedSeconds);
                state.IsLongBreak = false; state.EyeCueIndex = 0; SetNotice(state, "专注开始 · 下一次护眼提示在 20 分钟后"); SaveUnsafe(state); return state;
            });
        }

        internal static FocusTimerSnapshot TogglePause()
        {
            return Locked(delegate
            {
                FocusTimerSnapshot state = LoadUnsafe(); DateTime now = DateTime.UtcNow;
                if (state.Phase == FocusPhase.Focus) { state.RemainingSeconds = state.SecondsLeft(now); state.Phase = FocusPhase.FocusPaused; }
                else if (state.Phase == FocusPhase.Break) { state.RemainingSeconds = state.SecondsLeft(now); state.Phase = FocusPhase.BreakPaused; }
                else if (state.Phase == FocusPhase.FocusPaused) { state.Phase = FocusPhase.Focus; state.EndsUtc = now.AddSeconds(Math.Max(1, state.RemainingSeconds)); }
                else if (state.Phase == FocusPhase.BreakPaused) { state.Phase = FocusPhase.Break; state.EndsUtc = now.AddSeconds(Math.Max(1, state.RemainingSeconds)); }
                SaveUnsafe(state); return state;
            });
        }

        internal static FocusTimerSnapshot FinishCurrent()
        {
            return Locked(delegate
            {
                FocusTimerSnapshot state = LoadUnsafe(); DateTime now = DateTime.UtcNow;
                if (state.IsFocus)
                {
                    int actual = Math.Max(0, state.PlannedSeconds - state.SecondsLeft(now));
                    AppendHistoryUnsafe(state.SessionId, "focus", state.StartedUtc, now, state.PlannedSeconds, actual, "ended_early", state.Task);
                    StartBreakUnsafe(state, now, false, "已结束本段 · 现在离开屏幕休息一下");
                }
                else if (state.IsBreak)
                {
                    int actual = Math.Max(0, state.PlannedSeconds - state.SecondsLeft(now));
                    AppendHistoryUnsafe(state.SessionId, "break", state.StartedUtc, now, state.PlannedSeconds, actual, "ended_early", state.Task);
                    SetReadyUnsafe(state, "休息已结束 · 准备好后再开始下一段");
                    ApplyAdaptationUnsafe(state, now);
                }
                SaveUnsafe(state); return state;
            });
        }

        internal static FocusTimerSnapshot SavePlan(FocusPlan plan)
        {
            return Locked(delegate
            {
                FocusTimerSnapshot state = LoadUnsafe();
                state.Plan.FocusMinutes = Math.Max(25, Math.Min(90, plan.FocusMinutes));
                state.Plan.ShortBreakMinutes = Math.Max(5, Math.Min(20, plan.ShortBreakMinutes));
                state.Plan.LongBreakMinutes = Math.Max(10, Math.Min(30, plan.LongBreakMinutes));
                state.Plan.LongBreakEvery = Math.Max(2, Math.Min(4, plan.LongBreakEvery));
                state.AdaptationCursorUtc = DateTime.UtcNow; state.LastAdaptationText = "已手动设定当前方案；从现在起收集下一轮 8 段、至少 3 个学习日的数据。";
                if (state.Phase == FocusPhase.Ready) state.RemainingSeconds = state.Plan.FocusMinutes * 60;
                SetNotice(state, "节奏方案已保存 · 后续每轮由固定算法自动小步调整"); SaveUnsafe(state); return state;
            });
        }

        internal static FocusTimerNotice ClaimNotice()
        {
            return Locked(delegate
            {
                FocusTimerSnapshot state = LoadUnsafe();
                DateTime now = DateTime.UtcNow; AdvanceUnsafe(state, now, true);
                if (state.Phase == FocusPhase.Ready) ApplyAdaptationUnsafe(state, now);
                if (state.NoticeVersion <= state.ClaimedNoticeVersion || string.IsNullOrWhiteSpace(state.NoticeText)) { SaveUnsafe(state); return null; }
                state.ClaimedNoticeVersion = state.NoticeVersion; string text = state.NoticeText; SaveUnsafe(state); return new FocusTimerNotice(text);
            });
        }

        private static bool AdvanceUnsafe(FocusTimerSnapshot state, DateTime now, bool writeHistory)
        {
            if (state.IsRunning && now >= state.EndsUtc)
            {
                if (state.Phase == FocusPhase.Focus)
                {
                    if (writeHistory) AppendHistoryUnsafe(state.SessionId, "focus", state.StartedUtc, state.EndsUtc, state.PlannedSeconds, state.PlannedSeconds, "completed", state.Task);
                    state.CompletedInSet++;
                    bool longBreak = state.CompletedInSet >= state.Plan.LongBreakEvery;
                    StartBreakUnsafe(state, now, longBreak, longBreak ? "完成一组专注 · 现在进行长休息" : "专注完成 · 请离开屏幕、起身走动");
                }
                else
                {
                    if (writeHistory) AppendHistoryUnsafe(state.SessionId, "break", state.StartedUtc, state.EndsUtc, state.PlannedSeconds, state.PlannedSeconds, "completed", state.Task);
                    if (state.IsLongBreak) state.CompletedInSet = 0;
                    SetReadyUnsafe(state, "休息完成 · 准备好后再开始，不自动催促");
                }
                return true;
            }
            if (state.Phase == FocusPhase.Focus)
            {
                int elapsedMinutes = Math.Max(0, (int)Math.Floor((now - state.StartedUtc).TotalMinutes));
                int cue = elapsedMinutes / 20;
                if (cue > state.EyeCueIndex && state.SecondsLeft(now) > 30)
                {
                    state.EyeCueIndex = cue;
                    SetNotice(state, "护眼微休息 · 看向约 6 米外 20 秒，并有意识地眨眼");
                    return true;
                }
            }
            return false;
        }

        internal static string ProbeTransitions()
        {
            DateTime now = DateTime.UtcNow;
            var state = new FocusTimerSnapshot { Phase = FocusPhase.Focus, SessionId = "probe", StartedUtc = now.AddMinutes(-50), EndsUtc = now.AddSeconds(-1), PlannedSeconds = 3000, RemainingSeconds = 3000, Plan = new FocusPlan { FocusMinutes = 50, ShortBreakMinutes = 7, LongBreakMinutes = 15, LongBreakEvery = 2 } };
            AdvanceUnsafe(state, now, false); string first = state.Phase + " seconds=" + state.PlannedSeconds + " completed=" + state.CompletedInSet;
            state.EndsUtc = now.AddSeconds(-1); AdvanceUnsafe(state, now, false); string second = state.Phase + " completed=" + state.CompletedInSet;
            return first + Environment.NewLine + second;
        }

        internal static string ProbePersistence()
        {
            return Locked(delegate
            {
                string backupPath = StatePath + ".bak";
                bool stateExisted = File.Exists(StatePath); bool backupExisted = File.Exists(backupPath);
                byte[] originalState = stateExisted ? File.ReadAllBytes(StatePath) : null; byte[] originalBackup = backupExisted ? File.ReadAllBytes(backupPath) : null;
                try
                {
                    DateTime now = DateTime.UtcNow;
                    var test = new FocusTimerSnapshot { Phase = FocusPhase.Focus, SessionId = "persistence-probe", Task = "状态读回", StartedUtc = now.AddMinutes(-50), EndsUtc = now.AddSeconds(-1), PlannedSeconds = 3000, RemainingSeconds = 3000, Plan = new FocusPlan { FocusMinutes = 50, ShortBreakMinutes = 7, LongBreakMinutes = 15, LongBreakEvery = 2 }, AdaptationCursorUtc = now.AddDays(-3), AdaptationCycle = 4, LastAdaptationText = "第 4 轮保持不变" };
                    SaveUnsafe(test); FocusTimerSnapshot readback = LoadUnsafe(); bool persisted = readback.SessionId == test.SessionId && readback.Task == test.Task && readback.Phase == FocusPhase.Focus; bool adaptive = readback.AdaptationCycle == 4 && readback.AdaptationCursorUtc == test.AdaptationCursorUtc && readback.LastAdaptationText == test.LastAdaptationText;
                    AdvanceUnsafe(readback, now, false);
                    return "persisted=" + persisted + " adaptive=" + adaptive + " next=" + readback.Phase + " break_seconds=" + readback.PlannedSeconds;
                }
                finally
                {
                    RestoreProbeFile(StatePath, stateExisted, originalState); RestoreProbeFile(backupPath, backupExisted, originalBackup);
                }
            });
        }

        internal static string ProbeAdaptation()
        {
            DateTime now = new DateTime(2026, 8, 29, 12, 0, 0, DateTimeKind.Utc);
            FocusAdaptation high = FocusAdaptation.EvaluateSamples(new FocusPlan { FocusMinutes = 90, ShortBreakMinutes = 10, LongBreakMinutes = 15, LongBreakEvery = 2 }, DateTime.MinValue, now, ProbeRows(now, 8, 8, 8, 1D));
            FocusAdaptation fragile = FocusAdaptation.EvaluateSamples(new FocusPlan { FocusMinutes = 50, ShortBreakMinutes = 7, LongBreakMinutes = 15, LongBreakEvery = 2 }, DateTime.MinValue, now, ProbeRows(now, 8, 4, 8, .60D));
            FocusAdaptation rested = FocusAdaptation.EvaluateSamples(new FocusPlan { FocusMinutes = 40, ShortBreakMinutes = 5, LongBreakMinutes = 15, LongBreakEvery = 3 }, DateTime.MinValue, now, ProbeRows(now, 8, 8, 8, 1D));
            FocusAdaptation skippedBreaks = FocusAdaptation.EvaluateSamples(new FocusPlan { FocusMinutes = 50, ShortBreakMinutes = 7, LongBreakMinutes = 15, LongBreakEvery = 2 }, DateTime.MinValue, now, ProbeRows(now, 8, 8, 2, 1D));
            FocusAdaptation pending = FocusAdaptation.EvaluateSamples(new FocusPlan(), DateTime.MinValue, now, ProbeRows(now, 7, 7, 7, 1D));
            List<FocusSessionRecord> backlogRows = ProbeRows(now, 16, 16, 16, 1D); foreach (FocusSessionRecord earlyRow in backlogRows.Where(item => item.Phase == "focus").OrderBy(item => item.StartUtc).Take(8)) { earlyRow.Result = "ended_early"; earlyRow.ActualSeconds = 600; }
            FocusAdaptation backlog = FocusAdaptation.EvaluateSamples(new FocusPlan { FocusMinutes = 40, ShortBreakMinutes = 5, LongBreakMinutes = 15, LongBreakEvery = 3 }, DateTime.MinValue, now, backlogRows);
            return "high=" + high.SuggestedPlan.FocusMinutes + "+" + high.SuggestedPlan.ShortBreakMinutes + " ready=" + high.ReadyToCommit + Environment.NewLine +
                "fragile=" + fragile.SuggestedPlan.FocusMinutes + "+" + fragile.SuggestedPlan.ShortBreakMinutes + Environment.NewLine +
                "rested=" + rested.SuggestedPlan.FocusMinutes + "+" + rested.SuggestedPlan.ShortBreakMinutes + Environment.NewLine +
                "skipped_breaks=" + skippedBreaks.SuggestedPlan.FocusMinutes + "+" + skippedBreaks.SuggestedPlan.ShortBreakMinutes + Environment.NewLine +
                "pending=" + pending.FocusCount + " ready=" + pending.ReadyToCommit + Environment.NewLine +
                "backlog_latest=" + backlog.SuggestedPlan.FocusMinutes + "+" + backlog.SuggestedPlan.ShortBreakMinutes;
        }

        internal static string ProbeAutomaticAdaptationPersistence()
        {
            return Locked(delegate
            {
                string adaptationPath = Path.Combine(Program.DataDirectory, "focus-adaptations.tsv");
                string[] paths = { StatePath, StatePath + ".bak", HistoryPath, adaptationPath };
                bool[] existed = paths.Select(File.Exists).ToArray(); byte[][] contents = paths.Select(path => File.Exists(path) ? File.ReadAllBytes(path) : null).ToArray();
                try
                {
                    DateTime now = DateTime.UtcNow;
                    var test = new FocusTimerSnapshot { Phase = FocusPhase.Ready, Plan = new FocusPlan { FocusMinutes = 50, ShortBreakMinutes = 7, LongBreakMinutes = 15, LongBreakEvery = 2 }, RemainingSeconds = 3000, PlannedSeconds = 3000, AdaptationCursorUtc = now.AddDays(-10) };
                    SaveUnsafe(test); WriteAdaptationProbeHistory(now);
                    FocusTimerSnapshot loaded = LoadUnsafe(); bool applied = ApplyAdaptationUnsafe(loaded, now); SaveUnsafe(loaded); FocusTimerSnapshot readback = LoadUnsafe();
                    bool persisted = readback.Plan.FocusMinutes == 45 && readback.Plan.ShortBreakMinutes == 7 && readback.AdaptationCycle == 1 && readback.AdaptationCursorUtc > test.AdaptationCursorUtc;
                    bool audited = File.Exists(adaptationPath) && File.ReadLines(adaptationPath, Encoding.UTF8).Skip(1).Any();
                    return "applied=" + applied + " persisted=" + persisted + " plan=" + readback.Plan.FocusMinutes + "+" + readback.Plan.ShortBreakMinutes + " cycle=" + readback.AdaptationCycle + " audited=" + audited;
                }
                finally
                {
                    for (int i = 0; i < paths.Length; i++) RestoreProbeFile(paths[i], existed[i], contents[i]);
                }
            });
        }

        private static void WriteAdaptationProbeHistory(DateTime now)
        {
            var text = new StringBuilder("id\tphase\tstart\tend\tplanned_seconds\tactual_seconds\tresult\ttask\r\n");
            for (int i = 0; i < 8; i++)
            {
                DateTime start = now.AddDays(-6 + i % 4).AddMinutes(i * 90); bool completed = i < 4;
                text.Append("probe-focus-").Append(i).Append("\tfocus\t").Append(start.ToLocalTime().ToString("o")).Append("\t").Append(start.AddMinutes(50).ToLocalTime().ToString("o")).Append("\t3000\t").Append(completed ? 3000 : 600).Append("\t").Append(completed ? "completed" : "ended_early").Append("\tprobe\r\n");
                text.Append("probe-break-").Append(i).Append("\tbreak\t").Append(start.AddMinutes(50).ToLocalTime().ToString("o")).Append("\t").Append(start.AddMinutes(57).ToLocalTime().ToString("o")).Append("\t420\t420\tcompleted\tprobe\r\n");
            }
            File.WriteAllText(HistoryPath, text.ToString(), new UTF8Encoding(false));
        }

        private static List<FocusSessionRecord> ProbeRows(DateTime now, int focusCount, int completedFocus, int completedBreaks, double actualRatio)
        {
            var rows = new List<FocusSessionRecord>();
            for (int i = 0; i < focusCount; i++)
            {
                DateTime start = now.AddDays(-6 + i % 4).AddMinutes(i * 120);
                rows.Add(new FocusSessionRecord { Phase = "focus", StartUtc = start, EndUtc = start.AddMinutes(50), PlannedSeconds = 3000, ActualSeconds = i < completedFocus ? 3000 : (int)(3000 * actualRatio), Result = i < completedFocus ? "completed" : "ended_early" });
                rows.Add(new FocusSessionRecord { Phase = "break", StartUtc = start.AddMinutes(50), EndUtc = start.AddMinutes(57), PlannedSeconds = 420, ActualSeconds = i < completedBreaks ? 420 : 60, Result = i < completedBreaks ? "completed" : "ended_early" });
            }
            return rows;
        }

        private static void RestoreProbeFile(string path, bool existed, byte[] content)
        {
            if (existed) File.WriteAllBytes(path, content); else if (File.Exists(path)) File.Delete(path);
        }

        private static void StartBreakUnsafe(FocusTimerSnapshot state, DateTime now, bool longBreak, string notice)
        {
            state.Phase = FocusPhase.Break; state.SessionId = Guid.NewGuid().ToString("N"); state.StartedUtc = now; state.IsLongBreak = longBreak;
            state.PlannedSeconds = (longBreak ? state.Plan.LongBreakMinutes : state.Plan.ShortBreakMinutes) * 60; state.RemainingSeconds = state.PlannedSeconds; state.EndsUtc = now.AddSeconds(state.PlannedSeconds); state.EyeCueIndex = 0;
            SetNotice(state, notice);
        }

        private static void SetReadyUnsafe(FocusTimerSnapshot state, string notice)
        {
            state.Phase = FocusPhase.Ready; state.SessionId = ""; state.StartedUtc = DateTime.MinValue; state.EndsUtc = DateTime.MinValue; state.PlannedSeconds = state.Plan.FocusMinutes * 60; state.RemainingSeconds = state.PlannedSeconds; state.IsLongBreak = false; state.EyeCueIndex = 0;
            SetNotice(state, notice);
        }

        private static void SetNotice(FocusTimerSnapshot state, string text) { state.NoticeVersion++; state.NoticeText = text; }

        private static bool ApplyAdaptationUnsafe(FocusTimerSnapshot state, DateTime nowUtc)
        {
            FocusAdaptation adaptation = FocusAdaptation.Evaluate(state.Plan, state.AdaptationCursorUtc);
            if (!adaptation.ReadyToCommit) return false;
            FocusPlan before = new FocusPlan { FocusMinutes = state.Plan.FocusMinutes, ShortBreakMinutes = state.Plan.ShortBreakMinutes, LongBreakMinutes = state.Plan.LongBreakMinutes, LongBreakEvery = state.Plan.LongBreakEvery };
            state.Plan = adaptation.SuggestedPlan; state.AdaptationCursorUtc = adaptation.EvaluatedThroughUtc; state.AdaptationCycle++;
            state.LastAdaptationText = "第 " + state.AdaptationCycle + " 轮：" + adaptation.Text;
            state.RemainingSeconds = state.Plan.FocusMinutes * 60; state.PlannedSeconds = state.RemainingSeconds;
            AppendAdaptationUnsafe(state, before, adaptation, nowUtc);
            SetNotice(state, adaptation.HasSuggestion ? "专注节奏已自动更新 · " + before.FocusMinutes + "+" + before.ShortBreakMinutes + " → " + state.Plan.FocusMinutes + "+" + state.Plan.ShortBreakMinutes : "专注节奏完成一轮评估 · 当前方案保持不变");
            return true;
        }

        private static FocusTimerSnapshot LoadUnsafe()
        {
            var state = new FocusTimerSnapshot();
            if (!File.Exists(StatePath))
            {
                state.Plan = StudyBaseline.Calculate(16).Recommend(); state.RemainingSeconds = state.Plan.FocusMinutes * 60; SaveUnsafe(state); return state;
            }
            try
            {
                var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in File.ReadAllLines(StatePath, Encoding.UTF8)) { int at = line.IndexOf('='); if (at > 0) values[line.Substring(0, at)] = line.Substring(at + 1); }
                FocusPhase phase; if (values.ContainsKey("phase") && Enum.TryParse(values["phase"], out phase)) state.Phase = phase;
                state.Plan.FocusMinutes = ReadInt(values, "focus_minutes", 50); state.Plan.ShortBreakMinutes = ReadInt(values, "short_break_minutes", 7); state.Plan.LongBreakMinutes = ReadInt(values, "long_break_minutes", 15); state.Plan.LongBreakEvery = ReadInt(values, "long_break_every", 2);
                state.SessionId = ReadText(values, "session_id"); state.Task = Decode(ReadText(values, "task")); state.StartedUtc = ReadDate(values, "started_utc"); state.EndsUtc = ReadDate(values, "ends_utc");
                state.RemainingSeconds = ReadInt(values, "remaining_seconds", state.Plan.FocusMinutes * 60); state.PlannedSeconds = ReadInt(values, "planned_seconds", state.Plan.FocusMinutes * 60); state.CompletedInSet = ReadInt(values, "completed_in_set", 0); state.IsLongBreak = ReadInt(values, "is_long_break", 0) == 1; state.EyeCueIndex = ReadInt(values, "eye_cue_index", 0);
                state.NoticeVersion = ReadInt(values, "notice_version", 0); state.ClaimedNoticeVersion = ReadInt(values, "claimed_notice_version", 0); state.NoticeText = Decode(ReadText(values, "notice_text"));
                state.AdaptationCursorUtc = ReadDate(values, "adaptation_cursor_utc"); state.AdaptationCycle = ReadInt(values, "adaptation_cycle", 0); state.LastAdaptationText = Decode(ReadText(values, "last_adaptation_text"));
            }
            catch (Exception error) { AppLog.Error("Load focus timer state", error); }
            return state;
        }

        private static void SaveUnsafe(FocusTimerSnapshot state)
        {
            Directory.CreateDirectory(Program.DataDirectory); string temporary = StatePath + ".tmp";
            string[] lines = {
                "phase=" + state.Phase, "focus_minutes=" + state.Plan.FocusMinutes, "short_break_minutes=" + state.Plan.ShortBreakMinutes, "long_break_minutes=" + state.Plan.LongBreakMinutes, "long_break_every=" + state.Plan.LongBreakEvery,
                "session_id=" + state.SessionId, "task=" + Encode(state.Task), "started_utc=" + FormatDate(state.StartedUtc), "ends_utc=" + FormatDate(state.EndsUtc), "remaining_seconds=" + state.RemainingSeconds, "planned_seconds=" + state.PlannedSeconds,
                "completed_in_set=" + state.CompletedInSet, "is_long_break=" + (state.IsLongBreak ? 1 : 0), "eye_cue_index=" + state.EyeCueIndex, "notice_version=" + state.NoticeVersion, "claimed_notice_version=" + state.ClaimedNoticeVersion, "notice_text=" + Encode(state.NoticeText),
                "adaptation_cursor_utc=" + FormatDate(state.AdaptationCursorUtc), "adaptation_cycle=" + state.AdaptationCycle, "last_adaptation_text=" + Encode(state.LastAdaptationText)
            };
            File.WriteAllLines(temporary, lines, new UTF8Encoding(false));
            if (File.Exists(StatePath)) File.Replace(temporary, StatePath, StatePath + ".bak", true); else File.Move(temporary, StatePath);
        }

        private static void AppendHistoryUnsafe(string id, string phase, DateTime startUtc, DateTime endUtc, int plannedSeconds, int actualSeconds, string result, string task)
        {
            if (string.IsNullOrEmpty(id)) return;
            Directory.CreateDirectory(Program.DataDirectory);
            if (File.Exists(HistoryPath) && File.ReadLines(HistoryPath, Encoding.UTF8).Skip(1).Any(line => line.StartsWith(id + "\t", StringComparison.Ordinal))) return;
            if (!File.Exists(HistoryPath)) File.WriteAllText(HistoryPath, "id\tphase\tstart\tend\tplanned_seconds\tactual_seconds\tresult\ttask\r\n", new UTF8Encoding(false));
            string outputLine = id + "\t" + phase + "\t" + startUtc.ToLocalTime().ToString("o") + "\t" + endUtc.ToLocalTime().ToString("o") + "\t" + plannedSeconds + "\t" + Math.Max(0, actualSeconds) + "\t" + result + "\t" + Clean(task) + "\r\n";
            File.AppendAllText(HistoryPath, outputLine, new UTF8Encoding(false));
        }

        private static void AppendAdaptationUnsafe(FocusTimerSnapshot state, FocusPlan before, FocusAdaptation adaptation, DateTime nowUtc)
        {
            try
            {
                string path = Path.Combine(Program.DataDirectory, "focus-adaptations.tsv"); string id = adaptation.EvaluatedThroughUtc.ToString("o");
                Directory.CreateDirectory(Program.DataDirectory);
                if (File.Exists(path) && File.ReadLines(path, Encoding.UTF8).Skip(1).Any(line => line.StartsWith(id + "\t", StringComparison.Ordinal))) return;
                if (!File.Exists(path)) File.WriteAllText(path, "id\tapplied_at\tcycle\tsamples\tactive_days\tcompletion_rate\trealization_rate\tbreak_rate\tbefore\tafter\treason\r\n", new UTF8Encoding(false));
                string beforeText = before.FocusMinutes + "+" + before.ShortBreakMinutes + "/" + before.LongBreakEvery + "x" + before.LongBreakMinutes;
                string afterText = state.Plan.FocusMinutes + "+" + state.Plan.ShortBreakMinutes + "/" + state.Plan.LongBreakEvery + "x" + state.Plan.LongBreakMinutes;
                string outputLine = id + "\t" + nowUtc.ToLocalTime().ToString("o") + "\t" + state.AdaptationCycle + "\t" + adaptation.FocusCount + "\t" + adaptation.ActiveDays + "\t" + adaptation.CompletionRate.ToString("0.000", CultureInfo.InvariantCulture) + "\t" + adaptation.RealizationRate.ToString("0.000", CultureInfo.InvariantCulture) + "\t" + adaptation.BreakRate.ToString("0.000", CultureInfo.InvariantCulture) + "\t" + beforeText + "\t" + afterText + "\t" + Clean(adaptation.Reason) + "\r\n";
                File.AppendAllText(path, outputLine, new UTF8Encoding(false));
            }
            catch (Exception error) { AppLog.Error("Write focus adaptation history", error); }
        }

        private static T Locked<T>(Func<T> action)
        {
            using (var gate = new Mutex(false, MutexName))
            {
                bool entered = false;
                try { entered = gate.WaitOne(3000); if (!entered) throw new TimeoutException("等待专注计时状态超时。"); return action(); }
                finally { if (entered) gate.ReleaseMutex(); }
            }
        }

        private static int ReadInt(Dictionary<string, string> values, string key, int fallback) { int result; return values.ContainsKey(key) && int.TryParse(values[key], out result) ? result : fallback; }
        private static string ReadText(Dictionary<string, string> values, string key) { return values.ContainsKey(key) ? values[key] : ""; }
        private static DateTime ReadDate(Dictionary<string, string> values, string key) { DateTime result; return values.ContainsKey(key) && DateTime.TryParse(values[key], null, DateTimeStyles.RoundtripKind, out result) ? result : DateTime.MinValue; }
        private static string FormatDate(DateTime value) { return value == DateTime.MinValue ? "" : value.ToString("o"); }
        private static string Encode(string value) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? "")); }
        private static string Decode(string value) { try { return string.IsNullOrEmpty(value) ? "" : Encoding.UTF8.GetString(Convert.FromBase64String(value)); } catch { return ""; } }
        private static string Clean(string value) { return (value ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ").Trim(); }
    }

    internal sealed class FocusTimerPanel : Panel
    {
        private readonly StudyBaseline baseline;
        private FocusTimerSnapshot state;
        private readonly Label baselineText;
        private readonly Label planText;
        private readonly Label phaseText;
        private readonly Label cueText;
        private readonly TextBox task;
        private readonly FocusActionButton primary;
        private readonly FocusActionButton secondary;
        private readonly FocusActionButton settings;
        private readonly FocusDial dial;
        private readonly Panel timerCard;
        private readonly Panel guideCard;
        private readonly System.Windows.Forms.Timer refresh;

        internal FocusTimerPanel()
        {
            BackColor = UiTheme.Canvas; DoubleBuffered = true; Padding = new Padding(18);
            baseline = StudyBaseline.Calculate(16); state = FocusTimerService.LoadAndAdvance();
            var summary = new TableLayoutPanel { Dock = DockStyle.Top, Height = 92, ColumnCount = 2, BackColor = UiTheme.Canvas, Padding = new Padding(0, 0, 0, 12) };
            summary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); summary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            baselineText = Metric("过去 16 天学习基线", BaselineValue(), UiTheme.Blue);
            planText = Metric("当前渐进方案", PlanValue(), Color.FromArgb(76, 152, 126));
            summary.Controls.Add(baselineText, 0, 0); summary.Controls.Add(planText, 1, 0);

            timerCard = Card(); guideCard = Card();
            dial = new FocusDial { Size = new Size(310, 310) };
            phaseText = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Font = UiTheme.Font(9.5F, FontStyle.Bold), ForeColor = UiTheme.InkSoft };
            cueText = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Font = UiTheme.Font(8.3F, FontStyle.Regular), ForeColor = UiTheme.Muted };
            task = new TextBox { Font = UiTheme.Font(10F, FontStyle.Regular), BorderStyle = BorderStyle.FixedSingle, ForeColor = UiTheme.Ink };
            primary = ActionButton("开始专注", true); secondary = ActionButton("结束本段", false); settings = ActionButton("手动设定", false);
            primary.Click += delegate { PrimaryAction(); }; secondary.Click += delegate { FinishCurrent(); }; settings.Click += delegate { EditPlan(); };
            timerCard.Controls.AddRange(new Control[] { dial, phaseText, cueText, task, primary, secondary, settings });

            var guideTitle = new Label { Name = "guideTitle", Text = "这不是硬性打卡", AutoSize = true, Font = UiTheme.Font(13F, FontStyle.Bold), ForeColor = UiTheme.Ink };
            var guideIntro = Body("guideIntro", "这不是 AI 猜测，也不是写死的 25/5。系统每 8 段、至少跨 3 个学习日，用同一套规则自动反馈到下一轮；一次最多改变 5 分钟。", UiTheme.InkSoft);
            var whyTitle = Section("whyTitle", "为什么从这里开始");
            var why = Body("why", WhyText(), UiTheme.InkSoft);
            var restTitle = Section("restTitle", "休息时做什么");
            var rest = Body("rest", "① 离开屏幕并站起来\r\n② 走动、喝水或轻柔伸展\r\n③ 看远处并主动眨眼\r\n休息时不要刷视频。", UiTheme.InkSoft);
            var evidence = Body("evidence", "健康提示用于行为提醒，不是医疗诊断。20-20-20 是常用护眼建议，但精确数字的研究证据有限；若持续眼痛、头痛或背部不适，应咨询专业人员。", UiTheme.Muted);
            guideCard.Controls.AddRange(new Control[] { guideTitle, guideIntro, whyTitle, why, restTitle, rest, evidence });

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, BackColor = UiTheme.Canvas };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 61)); body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 39));
            timerCard.Margin = new Padding(0, 0, 8, 0); guideCard.Margin = new Padding(8, 0, 0, 0); body.Controls.Add(timerCard, 0, 0); body.Controls.Add(guideCard, 1, 0);
            Controls.Add(body); Controls.Add(summary);
            timerCard.Resize += delegate { LayoutTimer(); }; guideCard.Resize += delegate { LayoutGuide(); };
            refresh = new System.Windows.Forms.Timer { Interval = 500 }; refresh.Tick += delegate { RefreshState(); }; refresh.Start();
            RefreshState();
        }

        private static Panel Card() { return new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Surface, Padding = new Padding(22) }; }
        private static Label Metric(string caption, string value, Color accent)
        {
            return new Label { Dock = DockStyle.Fill, Margin = new Padding(5, 0, 5, 0), Padding = new Padding(18, 9, 10, 8), Text = caption + "\r\n" + value, Font = UiTheme.Font(9.3F, FontStyle.Bold), ForeColor = accent, BackColor = UiTheme.Surface, AutoEllipsis = true };
        }
        private static Label Section(string name, string text) { return new Label { Name = name, Text = text, AutoSize = true, Font = UiTheme.Font(9F, FontStyle.Bold), ForeColor = UiTheme.Ink }; }
        private static Label Body(string name, string text, Color color) { return new Label { Name = name, Text = text, AutoSize = false, Font = UiTheme.Font(8.4F, FontStyle.Regular), ForeColor = color }; }
        private static FocusActionButton ActionButton(string text, bool primaryValue)
        {
            return new FocusActionButton(text, primaryValue);
        }

        private void LayoutTimer()
        {
            int width = timerCard.ClientSize.Width; int height = timerCard.ClientSize.Height; int center = width / 2;
            int preferredDial = height < 650 ? height - 250 : (int)Math.Round(height * .42D);
            int maximumDial = Math.Min(460, Math.Max(236, width - 180));
            int dialSize = Math.Max(236, Math.Min(maximumDial, preferredDial));
            int contentHeight = dialSize + 171;
            int contentTop = Math.Max(20, (height - contentHeight) / 2);
            dial.Size = new Size(dialSize, dialSize); dial.Location = new Point(center - dialSize / 2, contentTop);
            phaseText.SetBounds(26, dial.Bottom + 5, width - 52, 28); cueText.SetBounds(26, phaseText.Bottom + 1, width - 52, 42);
            int fieldWidth = Math.Max(300, Math.Min(680, Math.Min(width - 72, (int)Math.Round(width * .62D)))); task.SetBounds(center - fieldWidth / 2, cueText.Bottom + 8, fieldWidth, 31);
            int buttonTop = task.Bottom + 14; int primaryWidth = height >= 800 ? 166 : 150; int buttonGroupWidth = primaryWidth + 12 + 104 + 8 + 96; int buttonLeft = center - buttonGroupWidth / 2;
            primary.SetBounds(buttonLeft, buttonTop, primaryWidth, 44); secondary.SetBounds(primary.Right + 12, buttonTop, 104, 44); settings.SetBounds(secondary.Right + 8, buttonTop, 96, 44);
        }

        private void LayoutGuide()
        {
            int left = 24; int width = Math.Max(180, guideCard.ClientSize.Width - 48); int height = guideCard.ClientSize.Height; Control title = guideCard.Controls["guideTitle"]; Control intro = guideCard.Controls["guideIntro"]; Control whyTitle = guideCard.Controls["whyTitle"]; Control why = guideCard.Controls["why"]; Control restTitle = guideCard.Controls["restTitle"]; Control rest = guideCard.Controls["rest"]; Control evidence = guideCard.Controls["evidence"];
            bool compact = guideCard.ClientSize.Height < 650;
            int sectionGap = compact ? 14 : 20; int textGap = compact ? 7 : 9;
            int introHeight = compact ? 58 : 70; int whyHeight = compact ? 62 : 76; int restHeight = compact ? 86 : 120; int evidenceHeight = compact ? 96 : 92;
            int estimatedTitleHeight = 30; int estimatedSectionTitleHeight = 22;
            int contentHeight = estimatedTitleHeight + 12 + introHeight + sectionGap + estimatedSectionTitleHeight + textGap + whyHeight + sectionGap + estimatedSectionTitleHeight + textGap + restHeight + (compact ? 8 : 14) + evidenceHeight;
            int contentTop = Math.Max(26, (height - contentHeight) / 2);
            title.Location = new Point(left, contentTop); intro.SetBounds(left, title.Bottom + 12, width, introHeight); whyTitle.Location = new Point(left, intro.Bottom + sectionGap); why.SetBounds(left, whyTitle.Bottom + textGap, width, whyHeight); restTitle.Location = new Point(left, why.Bottom + sectionGap); rest.SetBounds(left, restTitle.Bottom + textGap, width, restHeight); evidence.SetBounds(left, rest.Bottom + (compact ? 8 : 14), width, evidenceHeight);
        }

        private void RefreshState()
        {
            try { state = FocusTimerService.LoadAndAdvance(); }
            catch (Exception error) { AppLog.Error("Refresh focus timer", error); return; }
            int left = state.SecondsLeft(DateTime.UtcNow); dial.SetState(state, left);
            planText.Text = "当前渐进方案 · 已评估 " + state.AdaptationCycle + " 轮\r\n" + PlanValue();
            if (!state.IsFocus && !state.IsBreak) task.Enabled = true; else task.Enabled = false;
            if (state.Phase == FocusPhase.Ready) { phaseText.Text = "准备开始 · 第 " + (state.CompletedInSet + 1) + " / " + state.Plan.LongBreakEvery + " 段"; cueText.Text = FocusAdaptation.Evaluate(state.Plan, state.AdaptationCursorUtc).Text; primary.Text = "开始专注"; secondary.Enabled = false; }
            else if (state.IsFocus) { phaseText.Text = state.IsPaused ? "专注已暂停" : "正在专注 · 第 " + (state.CompletedInSet + 1) + " / " + state.Plan.LongBreakEvery + " 段"; cueText.Text = state.IsPaused ? "暂停不会被算作完成；准备好后继续。" : EyeCueText(state); primary.Text = state.IsPaused ? "继续专注" : "暂停"; secondary.Enabled = true; }
            else { phaseText.Text = (state.IsLongBreak ? "长休息" : "短休息") + (state.IsPaused ? "已暂停" : "进行中"); cueText.Text = "离开屏幕、站起走动、看远处；让身体真正切换负荷。"; primary.Text = state.IsPaused ? "继续休息" : "暂停休息"; secondary.Enabled = true; }
        }

        private string EyeCueText(FocusTimerSnapshot value)
        {
            int elapsed = Math.Max(0, value.PlannedSeconds - value.SecondsLeft(DateTime.UtcNow)); int until = 20 * 60 - elapsed % (20 * 60);
            return "下一次护眼微休息约 " + Math.Max(1, (int)Math.Ceiling(until / 60D)) + " 分钟后 · 看远约 20 秒即可，不打断当前任务。";
        }

        private void PrimaryAction()
        {
            try { state = state.Phase == FocusPhase.Ready ? FocusTimerService.StartFocus(task.Text) : FocusTimerService.TogglePause(); RefreshState(); }
            catch (Exception error) { AppLog.Error("Focus timer action", error); MessageBox.Show(this, "专注计时状态未能保存，请查看 data\\errors.log。", "LBC Timer", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private void FinishCurrent()
        {
            try { state = FocusTimerService.FinishCurrent(); RefreshState(); }
            catch (Exception error) { AppLog.Error("Finish focus timer", error); }
        }

        private void EditPlan()
        {
            using (var dialog = new FocusPlanDialog(state.Plan))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try { state = FocusTimerService.SavePlan(dialog.Plan); RefreshState(); }
                catch (Exception error) { AppLog.Error("Save focus plan", error); }
            }
        }

        private string BaselineValue() { return baseline.Days + " 个学习日 · 稳定段中位 " + Math.Round(baseline.MedianSpanMinutes) + " 分 · 上四分位 " + Math.Round(baseline.UpperQuartileSpanMinutes) + " 分"; }
        private string PlanValue() { return state.Plan.FocusMinutes + " 分钟专注 + " + state.Plan.ShortBreakMinutes + " 分钟休息 · 每 " + state.Plan.LongBreakEvery + " 段长休 " + state.Plan.LongBreakMinutes + " 分"; }
        private string WhyText() { return baseline.EligibleBlocks == 0 ? "目前没有足够的学习片段，先从温和的默认节奏开始，积累 8 段后再评估。" : "共识别 " + baseline.EligibleBlocks + " 个不少于 10 分钟的学习段。你较稳定的上四分位跨度约 " + Math.Round(baseline.UpperQuartileSpanMinutes) + " 分钟，所以首档贴近 " + state.Plan.FocusMinutes + " 分钟，而不是直接套用 25 分钟。"; }
    }

    internal sealed class FocusActionButton : Control
    {
        private readonly bool primary;
        private bool hovered;
        private bool pressed;

        internal FocusActionButton(string text, bool isPrimary)
        {
            Text = text;
            primary = isPrimary;
            Cursor = Cursors.Hand;
            Font = UiTheme.Font(9F, FontStyle.Bold);
            TabStop = true;
            AccessibleName = text;
            AccessibleRole = AccessibleRole.PushButton;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        }

        protected override void OnTextChanged(EventArgs e) { AccessibleName = Text; Invalidate(); base.OnTextChanged(e); }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; pressed = false; Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; if (!Capture) pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (Enabled && e.Button == MouseButtons.Left) { Focus(); Capture = true; pressed = true; Invalidate(); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { Capture = false; pressed = false; Invalidate(); }
            base.OnMouseUp(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { pressed = false; Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Enabled && (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)) { pressed = true; Invalidate(); e.Handled = true; }
            base.OnKeyDown(e);
        }
        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (Enabled && pressed && (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)) { pressed = false; Invalidate(); OnClick(EventArgs.Empty); e.Handled = true; }
            base.OnKeyUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle shadow = new Rectangle(2, pressed ? 3 : 5, Math.Max(1, Width - 4), Math.Max(1, Height - 7));
            Rectangle face = new Rectangle(2, pressed ? 3 : 1, Math.Max(1, Width - 4), Math.Max(1, Height - 7));
            Color shadowColor = Enabled ? (primary ? Color.FromArgb(62, 79, 120, 194) : Color.FromArgb(34, 56, 78, 108)) : Color.FromArgb(18, 85, 95, 110);
            using (var shadowBrush = new SolidBrush(shadowColor)) UiTheme.FillRound(g, shadowBrush, shadow, 10);

            Color top;
            Color bottom;
            Color border;
            Color text;
            if (!Enabled)
            {
                top = primary ? Color.FromArgb(190, 202, 226) : Color.FromArgb(247, 248, 250);
                bottom = primary ? Color.FromArgb(181, 194, 220) : Color.FromArgb(241, 243, 246);
                border = Color.FromArgb(222, 226, 233);
                text = primary ? Color.FromArgb(246, 248, 252) : Color.FromArgb(164, 172, 183);
            }
            else if (primary)
            {
                top = hovered ? Color.FromArgb(112, 151, 235) : Color.FromArgb(103, 145, 232);
                bottom = pressed ? Color.FromArgb(70, 112, 201) : Color.FromArgb(78, 121, 213);
                border = Color.FromArgb(70, 111, 201);
                text = Color.White;
            }
            else
            {
                top = hovered ? Color.FromArgb(252, 253, 255) : Color.White;
                bottom = pressed ? Color.FromArgb(233, 238, 246) : Color.FromArgb(245, 248, 252);
                border = hovered ? Color.FromArgb(191, 205, 229) : UiTheme.BorderStrong;
                text = UiTheme.InkSoft;
            }

            using (GraphicsPath path = UiTheme.RoundRect(face, 10))
            using (var fill = new LinearGradientBrush(face, top, bottom, LinearGradientMode.Vertical))
            using (var outline = new Pen(border))
            {
                g.FillPath(fill, path);
                g.DrawPath(outline, path);
            }
            if (Enabled && !pressed)
            {
                Rectangle highlight = new Rectangle(face.Left + 8, face.Top + 3, Math.Max(1, face.Width - 16), 1);
                using (var line = new Pen(primary ? Color.FromArgb(78, 255, 255, 255) : Color.FromArgb(180, 255, 255, 255))) g.DrawLine(line, highlight.Left, highlight.Top, highlight.Right, highlight.Top);
            }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(face.Left + 8, face.Top, Math.Max(1, face.Width - 16), face.Height), text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            if (Focused && ShowFocusCues)
            {
                Rectangle focus = Rectangle.Inflate(face, -4, -4);
                using (GraphicsPath focusPath = UiTheme.RoundRect(focus, 7))
                using (var focusPen = new Pen(primary ? Color.FromArgb(220, 255, 255, 255) : UiTheme.Blue, 1.4F)) g.DrawPath(focusPen, focusPath);
            }
        }
    }

    internal sealed class FocusDial : Control
    {
        private FocusTimerSnapshot state; private int secondsLeft;
        internal FocusDial() { DoubleBuffered = true; BackColor = UiTheme.Surface; AccessibleName = "专注倒计时"; }
        internal void SetState(FocusTimerSnapshot value, int left) { state = value; secondsLeft = left; AccessibleDescription = TimeText(left); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; int size = Math.Min(Width, Height) - 24; Rectangle ring = new Rectangle((Width - size) / 2, (Height - size) / 2, size, size);
            using (var p = new Pen(Color.FromArgb(235, 239, 244), Math.Max(9, size / 26))) g.DrawEllipse(p, ring);
            if (state != null)
            {
                double total = Math.Max(1, state.Phase == FocusPhase.Ready ? state.Plan.FocusMinutes * 60 : state.PlannedSeconds); double progress = state.Phase == FocusPhase.Ready ? 0 : 1D - Math.Max(0, secondsLeft) / total;
                Color accent = state.IsBreak ? Color.FromArgb(76, 152, 126) : UiTheme.Blue;
                using (var p = new Pen(accent, Math.Max(9, size / 26))) { p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; g.DrawArc(p, ring, -90, (float)(Math.Max(0, Math.Min(1, progress)) * 360D)); }
                string phase = state.Phase == FocusPhase.Ready ? "下一段" : state.IsBreak ? (state.IsLongBreak ? "长休息" : "短休息") : "专注";
                float timeFontSize = Math.Min(58F, Math.Max(24F, size / 7F)); int timeHeight = UiTheme.LineHeight(timeFontSize, FontStyle.Bold) + 8; int timeTop = Height / 2 - timeHeight / 2;
                using (var f = UiTheme.Font(9F, FontStyle.Bold)) TextRenderer.DrawText(g, phase, f, new Rectangle(0, timeTop - 32, Width, 24), accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                using (var f = UiTheme.Font(timeFontSize, FontStyle.Bold)) TextRenderer.DrawText(g, TimeText(secondsLeft), f, new Rectangle(0, timeTop, Width, timeHeight), UiTheme.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                string detail = state.Phase == FocusPhase.Ready ? state.Plan.FocusMinutes + " 分钟" : state.IsPaused ? "已暂停" : "按真实时间计时";
                using (var f = UiTheme.Font(8F, FontStyle.Regular)) TextRenderer.DrawText(g, detail, f, new Rectangle(0, timeTop + timeHeight + 2, Width, 24), UiTheme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
        private static string TimeText(int seconds) { seconds = Math.Max(0, seconds); return (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00"); }
    }

    internal sealed class FocusPlanDialog : Form
    {
        private readonly NumericUpDown focus; private readonly NumericUpDown shortBreak; private readonly NumericUpDown longBreak; private readonly NumericUpDown every;
        internal FocusPlan Plan { get { return new FocusPlan { FocusMinutes = (int)focus.Value, ShortBreakMinutes = (int)shortBreak.Value, LongBreakMinutes = (int)longBreak.Value, LongBreakEvery = (int)every.Value }; } }
        internal FocusPlanDialog(FocusPlan current)
        {
            Text = "手动设定专注节奏"; Icon = AppIcon.Load(); StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog; MinimizeBox = false; MaximizeBox = false; ClientSize = new Size(440, 330); BackColor = UiTheme.Surface; Font = UiTheme.Font(9F, FontStyle.Regular);
            var title = new Label { Text = "覆盖当前自动方案", AutoSize = true, Font = UiTheme.Font(14F, FontStyle.Bold), ForeColor = UiTheme.Ink, Location = new Point(28, 24) };
            var note = new Label { Text = "保存后会从零收集下一轮 8 段数据，再由固定算法继续渐进调整。", AutoSize = false, ForeColor = UiTheme.Muted, Location = new Point(29, 58), Size = new Size(380, 38) };
            focus = Number(current.FocusMinutes, 25, 90, 5); shortBreak = Number(current.ShortBreakMinutes, 5, 20, 1); longBreak = Number(current.LongBreakMinutes, 10, 30, 5); every = Number(current.LongBreakEvery, 2, 4, 1);
            AddField("专注（分钟）", focus, 104); AddField("短休息（分钟）", shortBreak, 148); AddField("每几段长休息", every, 192); AddField("长休息（分钟）", longBreak, 236);
            var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, FlatStyle = FlatStyle.Flat, Location = new Point(232, 282), Size = new Size(82, 36) }; cancel.FlatAppearance.BorderColor = UiTheme.Border;
            var save = new Button { Text = "保存方案", DialogResult = DialogResult.OK, FlatStyle = FlatStyle.Flat, BackColor = UiTheme.Blue, ForeColor = Color.White, Location = new Point(324, 282), Size = new Size(88, 36) }; save.FlatAppearance.BorderSize = 0;
            Controls.AddRange(new Control[] { title, note, cancel, save }); AcceptButton = save; CancelButton = cancel;
        }
        private static NumericUpDown Number(int value, int min, int max, int step) { return new NumericUpDown { Minimum = min, Maximum = max, Increment = step, Value = Math.Max(min, Math.Min(max, value)), TextAlign = HorizontalAlignment.Center, Size = new Size(90, 28) }; }
        private void AddField(string text, Control input, int top) { Controls.Add(new Label { Text = text, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, ForeColor = UiTheme.InkSoft, Location = new Point(30, top), Size = new Size(230, 28) }); input.Location = new Point(302, top); Controls.Add(input); }
    }
}
