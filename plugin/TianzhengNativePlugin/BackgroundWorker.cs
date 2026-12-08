using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Autodesk.AutoCAD.ApplicationServices;

namespace TianzhengNativePlugin
{
    /// <summary>
    /// Manages a dedicated HIDDEN background Tianzheng T30 / AutoCAD 2024 worker process (default port 18925).
    /// Allows 100% full native Tianzheng commands (TGWALL, TOpening, EXTRUDE, HATCH, etc.) to execute
    /// on another CPU core in a completely hidden window with ZERO interference to the user's foreground GUI!
    /// </summary>
    public static class BackgroundWorker
    {
        public const int DEFAULT_WORKER_PORT = 18925;

        private const int SW_HIDE = 0;
        private const int SW_SHOW = 5;
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_APPWINDOW = 0x00040000;

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        private static Process _workerProc;
        private static int _workerPort = DEFAULT_WORKER_PORT;
        private static System.Threading.Timer _hideGuardTimer;
        private static int _hideGuardTicks = 0;

        public static bool IsThisProcessBackground
        {
            get { return string.Equals(Environment.GetEnvironmentVariable("TZAI_BACKGROUND"), "1", StringComparison.OrdinalIgnoreCase); }
        }

        public static int WorkerPort { get { return _workerPort; } }
        public static string WorkerBaseUrl { get { return string.Format("http://127.0.0.1:{0}", _workerPort); } }

        /// <summary>Called inside the BACKGROUND worker acad.exe on startup to hide its main window cleanly.</summary>
        public static void ApplyBackgroundWindowCloak()
        {
            if (!IsThisProcessBackground) return;
            HideCurrentAutoCadWindow();

            // Guard for the first 15 seconds while Tianzheng T30 initializes its UI panels so nothing pops up
            _hideGuardTicks = 0;
            _hideGuardTimer = new System.Threading.Timer(_ =>
            {
                try
                {
                    HideCurrentAutoCadWindow();
                    if (Interlocked.Increment(ref _hideGuardTicks) >= 35)
                    {
                        var t = _hideGuardTimer;
                        _hideGuardTimer = null;
                        if (t != null) t.Dispose();
                    }
                }
                catch { }
            }, null, 300, 450);
        }

        public static void HideCurrentAutoCadWindow()
        {
            try
            {
                IntPtr hwnd = Application.MainWindow.Handle;
                if (hwnd == IntPtr.Zero) return;
                int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
                int newEx = (ex & ~WS_EX_APPWINDOW) | WS_EX_TOOLWINDOW;
                if (newEx != ex) SetWindowLong(hwnd, GWL_EXSTYLE, newEx);
                ShowWindow(hwnd, SW_HIDE);
            }
            catch { }
        }

        public static void ShowCurrentAutoCadWindow()
        {
            try
            {
                IntPtr hwnd = Application.MainWindow.Handle;
                if (hwnd == IntPtr.Zero) return;
                int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
                int newEx = (ex & ~WS_EX_TOOLWINDOW) | WS_EX_APPWINDOW;
                if (newEx != ex) SetWindowLong(hwnd, GWL_EXSTYLE, newEx);
                ShowWindow(hwnd, SW_SHOW);
            }
            catch { }
        }

        public static bool IsWorkerAlive()
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(WorkerBaseUrl + "/health");
                req.Method = "GET";
                req.Timeout = 1500;
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    return (int)resp.StatusCode == 200;
                }
            }
            catch
            {
                return false;
            }
        }

        public static string DetectTianzhengEdition()
        {
            try
            {
                string prof = Convert.ToString(Application.GetSystemVariable("CPROFILE") ?? "");
                if (prof.IndexOf("T20", StringComparison.OrdinalIgnoreCase) >= 0) return "T20 (" + prof + ")";
                if (prof.IndexOf("30", StringComparison.OrdinalIgnoreCase) >= 0) return "T30 (" + prof + ")";
                return string.IsNullOrWhiteSpace(prof) ? "AutoCAD" : prof;
            }
            catch { return "AutoCAD"; }
        }

        /// <summary>Builds exact acad.exe + Tianzheng T20/T30 profile/loader args from our own running process!</summary>
        private static string BuildCloneArguments()
        {
            string[] argv = Environment.GetCommandLineArgs();
            var kept = new List<string>();
            bool hasNoLogo = false;
            bool hasProfile = false;

            for (int i = 1; i < argv.Length; i++)
            {
                string a = argv[i] ?? "";
                string low = a.ToLowerInvariant();
                if (low == "/nologo") { hasNoLogo = true; kept.Add(a); continue; }
                if (low == "/p" || low == "/ld" || low == "/product" || low == "/language" || low == "/t" || low == "/s")
                {
                    if (low == "/p") hasProfile = true;
                    kept.Add(a);
                    if (i + 1 < argv.Length)
                    {
                        i++;
                        kept.Add(QuoteArg(argv[i]));
                    }
                    continue;
                }
                if (low.EndsWith(".dwg") || low.EndsWith(".dxf")) continue;
                kept.Add(QuoteArg(a));
            }

            if (!hasNoLogo) kept.Add("/nologo");
            if (!hasProfile)
            {
                string prof = Environment.GetEnvironmentVariable("TZAI_PROFILE");
                if (string.IsNullOrWhiteSpace(prof))
                {
                    try { prof = Convert.ToString(Application.GetSystemVariable("CPROFILE") ?? ""); } catch { }
                }
                if (!string.IsNullOrWhiteSpace(prof))
                {
                    kept.Add("/p");
                    kept.Add(QuoteArg(prof));
                }
            }
            return string.Join(" ", kept.ToArray());
        }

        private static string QuoteArg(string s)
        {
            if (string.IsNullOrEmpty(s)) return "\"\"";
            if (s.IndexOf(' ') >= 0 && !s.StartsWith("\"")) return "\"" + s + "\"";
            return s;
        }

        public static Dictionary<string, object> StartWorker(Dictionary<string, object> args)
        {
            if (IsThisProcessBackground)
                throw new InvalidOperationException("Already inside a background worker; do not spawn nested workers.");

            int port = JsonHelper.GetInt(args, "port", DEFAULT_WORKER_PORT);
            int waitSec = JsonHelper.GetInt(args, "wait_seconds", 80);
            bool startHidden = JsonHelper.GetBool(args, "hidden", true);
            _workerPort = port;

            if (IsWorkerAlive())
            {
                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "status", "already_running" },
                    { "worker_url", WorkerBaseUrl + "/mcp" },
                    { "worker_port", _workerPort }
                };
            }

            string exePath = Process.GetCurrentProcess().MainModule.FileName;
            string cliArgs = BuildCloneArguments();

            var psi = new ProcessStartInfo();
            psi.FileName = exePath;
            psi.Arguments = cliArgs;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = startHidden;
            psi.WindowStyle = startHidden ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Minimized;
            psi.EnvironmentVariables["TZAI_PORT"] = port.ToString();
            psi.EnvironmentVariables["TZAI_BACKGROUND"] = startHidden ? "1" : "0";

            _workerProc = Process.Start(psi);
            int pid = _workerProc != null ? _workerProc.Id : 0;

            bool ready = false;
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < waitSec)
            {
                if (_workerProc != null && _workerProc.HasExited)
                    break;
                if (IsWorkerAlive())
                {
                    ready = true;
                    break;
                }
                Thread.Sleep(500);
            }

            return new Dictionary<string, object>
            {
                { "ok", ready },
                { "status", ready ? "ready" : "starting_timeout" },
                { "pid", pid },
                { "worker_port", _workerPort },
                { "worker_url", WorkerBaseUrl + "/mcp" },
                { "elapsed_sec", Math.Round(sw.Elapsed.TotalSeconds, 2) },
                { "launch_exe", exePath },
                { "launch_args", cliArgs }
            };
        }

        public static Dictionary<string, object> StopWorker()
        {
            bool stopped = false;
            int pid = 0;

            // Try to fetch PID from live worker health endpoint if _workerProc was lost across reloads
            if (_workerProc == null || _workerProc.HasExited)
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(WorkerBaseUrl + "/health");
                    req.Timeout = 1500;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        var d = JsonHelper.DeserializeDict(sr.ReadToEnd());
                        pid = JsonHelper.GetInt(d, "pid", 0);
                    }
                    if (pid > 0 && pid != Process.GetCurrentProcess().Id)
                    {
                        var p = Process.GetProcessById(pid);
                        p.Kill();
                        stopped = true;
                    }
                }
                catch { }
            }
            else
            {
                try
                {
                    pid = _workerProc.Id;
                    _workerProc.Kill();
                    _workerProc.WaitForExit(3000);
                    stopped = true;
                }
                catch { }
                _workerProc = null;
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "stopped", stopped },
                { "pid", pid }
            };
        }

        public static Dictionary<string, object> GetStatus()
        {
            bool alive = IsWorkerAlive();
            return new Dictionary<string, object>
            {
                { "ok", true },
                { "this_process_mode", IsThisProcessBackground ? "background" : "foreground" },
                { "this_pid", Process.GetCurrentProcess().Id },
                { "worker_running", alive },
                { "worker_port", _workerPort },
                { "worker_url", WorkerBaseUrl + "/mcp" },
                { "side_db_sessions", SideDbEngine.ActiveCount }
            };
        }

        /// <summary>Transparently forwards any MCP tool call to the hidden background worker on port 18925!</summary>
        public static Dictionary<string, object> ProxyToolToWorker(string toolName, Dictionary<string, object> originalArgs)
        {
            if (!IsWorkerAlive())
            {
                var startRes = StartWorker(new Dictionary<string, object> { { "wait_seconds", 80 }, { "hidden", true } });
                if (!JsonHelper.GetBool(startRes, "ok", false))
                    throw new InvalidOperationException("Failed to auto-start hidden background Tianzheng worker: " + JsonHelper.Serialize(startRes));
            }

            // Clone args without "background" flag to avoid recursive proxy
            var fwdArgs = new Dictionary<string, object>();
            foreach (var kv in originalArgs)
            {
                if (!string.Equals(kv.Key, "background", StringComparison.OrdinalIgnoreCase))
                    fwdArgs[kv.Key] = kv.Value;
            }

            var rpcReq = new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" },
                { "id", 1 },
                { "method", "tools/call" },
                { "params", new Dictionary<string, object> { { "name", toolName }, { "arguments", fwdArgs } } }
            };

            byte[] payload = Encoding.UTF8.GetBytes(JsonHelper.Serialize(rpcReq));
            var req = (HttpWebRequest)WebRequest.Create(WorkerBaseUrl + "/mcp");
            req.Method = "POST";
            req.ContentType = "application/json; charset=utf-8";
            req.Timeout = 120000;
            req.ContentLength = payload.Length;
            using (var os = req.GetRequestStream())
                os.Write(payload, 0, payload.Length);

            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                string raw = sr.ReadToEnd();
                var rpcResp = JsonHelper.DeserializeDict(raw);
                if (rpcResp.ContainsKey("error"))
                    throw new InvalidOperationException("Background worker RPC error: " + JsonHelper.Serialize(rpcResp["error"]));
                var resultDict = JsonHelper.GetDict(rpcResp, "result");
                var contentList = JsonHelper.GetList(resultDict, "content");
                if (contentList.Count > 0)
                {
                    var item = contentList[0] as Dictionary<string, object>;
                    if (item != null)
                    {
                        string innerText = JsonHelper.GetString(item, "text", "{}");
                        var innerDict = JsonHelper.DeserializeDict(innerText);
                        innerDict["_executed_in"] = "background_worker:" + _workerPort;
                        return innerDict;
                    }
                }
                return new Dictionary<string, object> { { "ok", true }, { "raw", raw } };
            }
        }
    }
}
