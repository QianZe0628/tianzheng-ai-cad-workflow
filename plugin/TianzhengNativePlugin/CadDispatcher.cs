using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Autodesk.AutoCAD.ApplicationServices;

namespace TianzhengNativePlugin
{
    /// <summary>
    /// Marshals HTTP background thread requests cleanly onto AutoCAD's main UI thread:
    ///   - IdleWork: fast DB/COM/Property work executed in Application.Idle with DocumentLock (<5ms).
    ///   - CommandWork: synchronous Editor.Command() work executed inside our registered _TZAI_EXEC command.
    /// </summary>
    public static class CadDispatcher
    {
        private const uint WM_NULL = 0x0000;

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        private class WorkItem
        {
            public Func<object> Func;
            public TaskCompletionSource<object> Tcs;
        }

        private static readonly ConcurrentQueue<WorkItem> _idleQueue = new ConcurrentQueue<WorkItem>();
        private static readonly ConcurrentQueue<WorkItem> _cmdQueue = new ConcurrentQueue<WorkItem>();
        private static int _initialized = 0;
        private static int _cmdPending = 0;

        public static void Initialize()
        {
            if (Interlocked.Exchange(ref _initialized, 1) == 0)
            {
                Application.Idle += OnApplicationIdle;
            }
        }

        public static void Shutdown()
        {
            if (Interlocked.Exchange(ref _initialized, 0) == 1)
            {
                Application.Idle -= OnApplicationIdle;
            }
        }

        private static void WakeAutoCad()
        {
            try
            {
                IntPtr hwnd = Application.MainWindow.Handle;
                if (hwnd != IntPtr.Zero)
                {
                    PostMessage(hwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);
                }
            }
            catch
            {
            }
        }

        private static void OnApplicationIdle(object sender, EventArgs e)
        {
            WorkItem item;
            while (_idleQueue.TryDequeue(out item))
            {
                try
                {
                    object result = item.Func();
                    item.Tcs.TrySetResult(result);
                }
                catch (Exception ex)
                {
                    item.Tcs.TrySetException(ex);
                }
            }

            // If command-context work is queued and not yet triggered, trigger _TZAI_EXEC cleanly
            if (!_cmdQueue.IsEmpty && Interlocked.CompareExchange(ref _cmdPending, 1, 0) == 0)
            {
                try
                {
                    Document doc = Application.DocumentManager.MdiActiveDocument;
                    if (doc != null)
                    {
                        doc.SendStringToExecute("_TZAI_EXEC\n", true, false, false);
                    }
                    else
                    {
                        Interlocked.Exchange(ref _cmdPending, 0);
                        WorkItem failed;
                        while (_cmdQueue.TryDequeue(out failed))
                        {
                            failed.Tcs.TrySetException(new InvalidOperationException("No active AutoCAD document."));
                        }
                    }
                }
                catch (Exception ex)
                {
                    Interlocked.Exchange(ref _cmdPending, 0);
                    WorkItem failed;
                    while (_cmdQueue.TryDequeue(out failed))
                    {
                        failed.Tcs.TrySetException(ex);
                    }
                }
            }
        }

        /// <summary>Called by [CommandMethod("_TZAI_EXEC")] inside Document command context.</summary>
        public static void DrainCommandQueue()
        {
            try
            {
                WorkItem item;
                while (_cmdQueue.TryDequeue(out item))
                {
                    try
                    {
                        object result = item.Func();
                        item.Tcs.TrySetResult(result);
                    }
                    catch (Exception ex)
                    {
                        item.Tcs.TrySetException(ex);
                    }
                }
            }
            finally
            {
                Interlocked.Exchange(ref _cmdPending, 0);
            }
        }

        public static object InvokeOnIdle(Func<object> func, int timeoutMs)
        {
            var item = new WorkItem
            {
                Func = func,
                Tcs = new TaskCompletionSource<object>()
            };
            _idleQueue.Enqueue(item);
            WakeAutoCad();

            if (!item.Tcs.Task.Wait(timeoutMs))
                throw new TimeoutException("AutoCAD main thread (Idle) timed out after " + timeoutMs + "ms.");
            if (item.Tcs.Task.IsFaulted && item.Tcs.Task.Exception != null)
                throw item.Tcs.Task.Exception.InnerException;
            return item.Tcs.Task.Result;
        }

        public static object InvokeInCommand(Func<object> func, int timeoutMs)
        {
            var item = new WorkItem
            {
                Func = func,
                Tcs = new TaskCompletionSource<object>()
            };
            _cmdQueue.Enqueue(item);
            WakeAutoCad();

            if (!item.Tcs.Task.Wait(timeoutMs))
                throw new TimeoutException("AutoCAD command execution (_TZAI_EXEC) timed out after " + timeoutMs + "ms.");
            if (item.Tcs.Task.IsFaulted && item.Tcs.Task.Exception != null)
                throw item.Tcs.Task.Exception.InnerException;
            return item.Tcs.Task.Result;
        }
    }
}
