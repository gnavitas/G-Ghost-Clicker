using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace GhostClick
{
    public class PlaybackStoppedEventArgs : EventArgs
    {
        public string Reason { get; set; }
        public bool IsError { get; set; }
    }

    public class PlaybackEngine : IDisposable
    {
        [DllImport("winmm.dll")]
        private static extern uint timeBeginPeriod(uint uPeriod);

        [DllImport("winmm.dll")]
        private static extern uint timeEndPeriod(uint uPeriod);

        private readonly BackgroundSender _sender = new BackgroundSender();
        private readonly ManualResetEventSlim _stopEvent = new ManualResetEventSlim(false);
        private readonly object _sync = new object();

        private Thread _worker;
        private volatile bool _isRunning;
        private long _cycleCount;

        public event EventHandler<PlaybackStoppedEventArgs> Stopped;
        public event Action<long> ProgressChanged;

        public bool IsRunning
        {
            get { return _isRunning; }
        }

        public bool StartAutoClick(TargetWindowInfo target, AutoClickSettings settings)
        {
            if (_isRunning || settings == null) return false;
            if (target == null || target.TargetHwnd == IntPtr.Zero || !NativeMethods.IsWindow(target.TargetHwnd)) return false;

            _stopEvent.Reset();
            _sender.ResetStatus();
            _sender.UseForegroundKeyboard = false;
            _cycleCount = 0;
            _isRunning = true;

            int interval = Math.Max(5, settings.IntervalMs);
            int maxRepeats = settings.InfiniteLoop ? 0 : Math.Max(1, settings.RepeatCount);
            bool isKeyMode = settings.IsKeyMode;
            uint vkCode = settings.VkCode;
            uint scanCode = settings.ScanCode;
            bool isExtended = settings.IsExtended;
            int clickX = settings.PointX;
            int clickY = settings.PointY;
            MouseButtonType button = settings.Button;
            bool useArea = settings.UseArea;
            bool hasArea = settings.HasArea;
            int areaLeft = Math.Min(settings.AreaLeft, settings.AreaRight);
            int areaTop = Math.Min(settings.AreaTop, settings.AreaBottom);
            int areaRight = Math.Max(settings.AreaLeft, settings.AreaRight);
            int areaBottom = Math.Max(settings.AreaTop, settings.AreaBottom);
            List<ClickPoint> points = settings.Points == null ? new List<ClickPoint>() : new List<ClickPoint>(settings.Points);

            if (!isKeyMode && !settings.UsePinnedPoint)
            {
                NativeMethods.RECT rect;
                if (NativeMethods.GetClientRect(target.TargetHwnd, out rect))
                {
                    clickX = rect.Width / 2;
                    clickY = rect.Height / 2;
                }
            }

            lock (_sync)
            {
                _worker = new Thread(delegate()
                {
                    RunAutoClickLoop(target, isKeyMode, vkCode, scanCode, isExtended, clickX, clickY, button, interval, maxRepeats, points, useArea && hasArea, areaLeft, areaTop, areaRight, areaBottom);
                });
                _worker.IsBackground = true;
                _worker.Name = "G+ Ghost Clicker-AutoClick";
                _worker.Start();
            }

            return true;
        }

        public bool StartMacro(TargetWindowInfo target, IList<MacroEvent> events, double speed, bool loop, int loopCount, bool useForegroundKeyboard)
        {
            if (_isRunning || target == null || events == null || events.Count == 0) return false;
            if (target.TargetHwnd == IntPtr.Zero || !NativeMethods.IsWindow(target.TargetHwnd)) return false;

            List<MacroEvent> snapshot = new List<MacroEvent>(events);
            double clampedSpeed = Math.Max(0.1, Math.Min(20.0, speed));
            int maxLoops = loop ? 0 : Math.Max(1, loopCount);

            _stopEvent.Reset();
            _sender.ResetStatus();
            _sender.UseForegroundKeyboard = useForegroundKeyboard;
            _cycleCount = 0;
            _isRunning = true;

            lock (_sync)
            {
                _worker = new Thread(delegate()
                {
                    RunMacroLoop(target, snapshot, clampedSpeed, maxLoops);
                });
                _worker.IsBackground = true;
                _worker.Name = "G+ Ghost Clicker-Macro";
                _worker.Start();
            }

            return true;
        }

        public void Stop()
        {
            _stopEvent.Set();
        }

        private void RunAutoClickLoop(
            TargetWindowInfo target,
            bool isKeyMode,
            uint vkCode,
            uint scanCode,
            bool isExtended,
            int x,
            int y,
            MouseButtonType button,
            int intervalMs,
            int maxRepeats,
            List<ClickPoint> points,
            bool useSquareArea,
            int areaLeft,
            int areaTop,
            int areaRight,
            int areaBottom)
        {
            string reason = "Stopped";
            bool isError = false;
            timeBeginPeriod(1);
            try
            {
                Stopwatch sw = Stopwatch.StartNew();
                long lastUiUpdateMs = 0;
                Random random = new Random();
                while (!_stopEvent.IsSet)
                {
                    if (target == null || !NativeMethods.IsWindow(target.TargetHwnd))
                    {
                        reason = "Target closed";
                        isError = true;
                        break;
                    }

                    long iterStart = sw.ElapsedMilliseconds;
                    int clickX = x;
                    int clickY = y;
                    if (!isKeyMode && useSquareArea)
                    {
                        clickX = areaLeft + random.Next(areaRight - areaLeft + 1);
                        clickY = areaTop + random.Next(areaBottom - areaTop + 1);
                    }
                    else if (!isKeyMode && points.Count > 0)
                    {
                        ClickPoint point = points[(int)(_cycleCount % points.Count)];
                        clickX = point.X;
                        clickY = point.Y;
                    }

                    bool ok = isKeyMode
                        ? _sender.SendKeyTap(target, vkCode, scanCode, isExtended)
                        : _sender.SendClick(target, clickX, clickY, button);

                    if (_sender.LastTargetInvalid)
                    {
                        reason = "Target closed";
                        isError = true;
                        break;
                    }
                    if (_sender.LastAccessDenied)
                    {
                        reason = "Blocked (target may run as Admin)";
                        isError = true;
                        break;
                    }

                    if (ok)
                    {
                        _cycleCount++;
                        long nowMs = sw.ElapsedMilliseconds;
                        if (_cycleCount == 1 || (nowMs - lastUiUpdateMs >= 80))
                        {
                            lastUiUpdateMs = nowMs;
                            Action<long> prog = ProgressChanged;
                            if (prog != null) prog(_cycleCount);
                        }
                    }

                    if (maxRepeats > 0 && _cycleCount >= maxRepeats)
                    {
                        reason = string.Format("Done ({0})", _cycleCount);
                        break;
                    }

                    long elapsed = sw.ElapsedMilliseconds - iterStart;
                    int waitMs = (int)Math.Max(1, intervalMs - elapsed);
                    if (_stopEvent.Wait(waitMs))
                    {
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                reason = "Error: " + ex.Message;
                isError = true;
            }
            finally
            {
                timeEndPeriod(1);
                _sender.ReleaseAll(target);
                _isRunning = false;
                RaiseStopped(reason, isError);
            }
        }

        private void RunMacroLoop(
            TargetWindowInfo target,
            List<MacroEvent> events,
            double speed,
            int maxLoops)
        {
            string reason = "Stopped";
            bool isError = false;
            timeBeginPeriod(1);
            try
            {
                bool abort = false;
                while (!_stopEvent.IsSet && !abort)
                {
                    if (!NativeMethods.IsWindow(target.TargetHwnd))
                    {
                        reason = "Target window closed";
                        isError = true;
                        break;
                    }

                    for (int i = 0; i < events.Count; i++)
                    {
                        if (_stopEvent.IsSet) break;

                        MacroEvent ev = events[i];
                        if (ev.DelayMs > 0)
                        {
                            int scaled = (int)Math.Round(ev.DelayMs / speed);
                            if (scaled > 0 && _stopEvent.Wait(scaled))
                            {
                                break;
                            }
                        }

                        if (!NativeMethods.IsWindow(target.TargetHwnd))
                        {
                            reason = "Target window closed";
                            isError = true;
                            abort = true;
                            break;
                        }

                        _sender.SendEvent(target, ev);

                        if (_sender.LastTargetInvalid)
                        {
                            reason = "Target window closed";
                            isError = true;
                            abort = true;
                            break;
                        }
                        if (_sender.LastAccessDenied)
                        {
                            reason = "Blocked (run G+ Ghost Clicker as Admin if target is elevated)";
                            isError = true;
                            abort = true;
                            break;
                        }
                    }

                    if (_stopEvent.IsSet || abort) break;

                    // Ensure nothing stays held across loop iterations
                    _sender.ReleaseAll(target);

                    _cycleCount++;
                    Action<long> prog = ProgressChanged;
                    if (prog != null) prog(_cycleCount);

                    if (maxLoops > 0 && _cycleCount >= maxLoops)
                    {
                        reason = string.Format("Done ({0}x)", _cycleCount);
                        break;
                    }

                    // Small breathing room on tight loops with 0ms total duration
                    if (_stopEvent.Wait(15))
                    {
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                reason = "Error: " + ex.Message;
                isError = true;
            }
            finally
            {
                timeEndPeriod(1);
                _sender.ReleaseAll(target);
                _isRunning = false;
                RaiseStopped(reason, isError);
            }
        }

        private void RaiseStopped(string reason, bool isError)
        {
            EventHandler<PlaybackStoppedEventArgs> handler = Stopped;
            if (handler != null)
            {
                PlaybackStoppedEventArgs args = new PlaybackStoppedEventArgs();
                args.Reason = reason;
                args.IsError = isError;
                handler(this, args);
            }
        }

        public void Dispose()
        {
            _stopEvent.Set();
            _stopEvent.Dispose();
        }
    }
}
