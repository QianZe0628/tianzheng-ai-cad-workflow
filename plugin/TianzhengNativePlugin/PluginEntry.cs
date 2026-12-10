using System;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;

[assembly: ExtensionApplication(typeof(TianzhengNativePlugin.PluginEntry))]
[assembly: CommandClass(typeof(TianzhengNativePlugin.PluginEntry))]

namespace TianzhengNativePlugin
{
    public class PluginEntry : IExtensionApplication
    {
        public const int DEFAULT_PORT = 18924;
        private static HttpMcpServer _server;
        private static int _activePort = DEFAULT_PORT;

        public static int ActivePort { get { return _activePort; } }
        public static bool DefaultBackgroundMode { get; set; }

        public void Initialize()
        {
            CadDispatcher.Initialize();

            // If launched as a dedicated hidden background worker (TZAI_BACKGROUND=1), cloak window immediately!
            if (BackgroundWorker.IsThisProcessBackground)
            {
                BackgroundWorker.ApplyBackgroundWindowCloak();
                TrySuppressBackgroundDialogs();
            }

            int desiredPort = DEFAULT_PORT;
            string envPort = Environment.GetEnvironmentVariable("TZAI_PORT");
            int parsed;
            if (!string.IsNullOrWhiteSpace(envPort) && int.TryParse(envPort, out parsed) && parsed > 1024 && parsed < 65535)
            {
                desiredPort = parsed;
            }

            StartServerWithFallback(desiredPort);
        }

        public void Terminate()
        {
            SideDbEngine.DisposeAll();
            StopServerInternal();
            CadDispatcher.Shutdown();
        }

        private static void TrySuppressBackgroundDialogs()
        {
            try
            {
                Application.SetSystemVariable("FILEDIA", 0);
                Application.SetSystemVariable("CMDDIA", 0);
                Application.SetSystemVariable("NOMUTT", 1);
            }
            catch { }
        }

        private static void WriteLine(string msg)
        {
            if (BackgroundWorker.IsThisProcessBackground) return;
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc != null)
                    doc.Editor.WriteMessage("\n[TianzhengNativeAI] " + msg);
            }
            catch { }
        }

        private static void StartServerWithFallback(int desiredPort)
        {
            if (_server != null && _server.IsRunning)
            {
                WriteLine("MCP Server already running at " + _server.Url);
                return;
            }

            // Try desiredPort first; if occupied by another Tianzheng instance, scan next 10 ports cleanly!
            for (int p = desiredPort; p <= desiredPort + 10; p++)
            {
                try
                {
                    var srv = new HttpMcpServer(p);
                    srv.Start();
                    _server = srv;
                    _activePort = p;
                    string mode = BackgroundWorker.IsThisProcessBackground ? "BACKGROUND-WORKER" : "FOREGROUND";
                    WriteLine("Native Tianzheng MCP Server v" + HttpMcpServer.SERVER_VERSION + " [" + mode + " / " + BackgroundWorker.DetectTianzhengEdition() + "] started at " + _server.Url);
                    return;
                }
                catch
                {
                    // Port likely occupied by another running AutoCAD/Tianzheng instance -> try next port
                }
            }
            WriteLine("Failed to bind any HTTP MCP port in range " + desiredPort + ".." + (desiredPort + 10));
        }

        private static void StopServerInternal()
        {
            if (_server != null)
            {
                _server.Stop();
                _server = null;
                WriteLine("Native Tianzheng MCP Server stopped.");
            }
        }

        /// <summary>Internal command dispatched by CadDispatcher to run synchronous Editor.Command calls.</summary>
        [CommandMethod("_TZAI_EXEC", CommandFlags.Modal)]
        public void InternalExec()
        {
            CadDispatcher.DrainCommandQueue();
        }

        [CommandMethod("TZAISTART", CommandFlags.Session)]
        public void CmdStart()
        {
            StartServerWithFallback(DEFAULT_PORT);
        }

        [CommandMethod("TZAISTOP", CommandFlags.Session)]
        public void CmdStop()
        {
            StopServerInternal();
        }

        [CommandMethod("TZAISTATUS", CommandFlags.Session)]
        public void CmdStatus()
        {
            if (_server != null && _server.IsRunning)
            {
                WriteLine("RUNNING -> " + _server.Url + " (v" + HttpMcpServer.SERVER_VERSION + ", Edition=" + BackgroundWorker.DetectTianzhengEdition() + ", Mode=" + (BackgroundWorker.IsThisProcessBackground ? "background" : "foreground") + ", DefaultTarget=" + (DefaultBackgroundMode ? "background" : "foreground") + ")");
                WriteLine("Side-DB Offscreen Sessions: " + SideDbEngine.ActiveCount);
                WriteLine("Hidden Background Worker (port " + BackgroundWorker.WorkerPort + "): " + (BackgroundWorker.IsWorkerAlive() ? "ALIVE" : "STOPPED"));
            }
            else
            {
                WriteLine("STOPPED. Run TZAISTART to launch.");
            }
        }

        [CommandMethod("TZAIBGSTART", CommandFlags.Session)]
        public void CmdBgStart()
        {
            WriteLine("Starting hidden background Tianzheng T30 worker on port " + BackgroundWorker.DEFAULT_WORKER_PORT + " ...");
            try
            {
                var res = BackgroundWorker.StartWorker(new System.Collections.Generic.Dictionary<string, object>
                {
                    { "port", BackgroundWorker.DEFAULT_WORKER_PORT },
                    { "wait_seconds", 45 },
                    { "hidden", true }
                });
                DefaultBackgroundMode = true;
                WriteLine("Background worker result: " + JsonHelper.Serialize(res));
                WriteLine("Default AI routing switched to BACKGROUND worker! You can now draw freely in your main window.");
            }
            catch (System.Exception ex)
            {
                WriteLine("TZAIBGSTART error: " + ex.Message);
            }
        }

        [CommandMethod("TZAIBGSTOP", CommandFlags.Session)]
        public void CmdBgStop()
        {
            DefaultBackgroundMode = false;
            var res = BackgroundWorker.StopWorker();
            WriteLine("Background worker stopped: " + JsonHelper.Serialize(res));
        }

        [CommandMethod("TZAIBGSHOW", CommandFlags.Session)]
        public void CmdBgShow()
        {
            try
            {
                var res = BackgroundWorker.ProxyToolToWorker("set_window_visibility",
                    new System.Collections.Generic.Dictionary<string, object> { { "visible", true } });
                WriteLine("Background worker shown: " + JsonHelper.Serialize(res));
            }
            catch (System.Exception ex) { WriteLine("TZAIBGSHOW error: " + ex.Message); }
        }

        [CommandMethod("TZAIBGHIDE", CommandFlags.Session)]
        public void CmdBgHide()
        {
            try
            {
                var res = BackgroundWorker.ProxyToolToWorker("set_window_visibility",
                    new System.Collections.Generic.Dictionary<string, object> { { "visible", false } });
                WriteLine("Background worker hidden: " + JsonHelper.Serialize(res));
            }
            catch (System.Exception ex) { WriteLine("TZAIBGHIDE error: " + ex.Message); }
        }

        [CommandMethod("TZAIBGMODE", CommandFlags.Session)]
        public void CmdToggleBgMode()
        {
            DefaultBackgroundMode = !DefaultBackgroundMode;
            WriteLine("Default AI drawing mode is now: " + (DefaultBackgroundMode ? "BACKGROUND (hidden worker, zero UI interference)" : "FOREGROUND (active window)"));
        }

        [CommandMethod("TZAIPLOT", CommandFlags.Session)]
        public void CmdPlotActivePdf()
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null) { WriteLine("No active drawing to plot."); return; }
                string src = doc.Name;
                if (string.IsNullOrWhiteSpace(src) || !System.IO.File.Exists(src))
                {
                    WriteLine("Please save the current drawing first before running TZAIPLOT.");
                    return;
                }
                string outPdf = System.IO.Path.ChangeExtension(src, ".pdf");
                string title = System.IO.Path.GetFileNameWithoutExtension(src);
                var sheet = new System.Collections.Generic.Dictionary<string, object>
                {
                    { "dwg_path", src },
                    { "output_pdf", outPdf },
                    { "title", title },
                    { "drawing_no", "建施-01" },
                    { "page_no", "1" },
                    { "scale_text", "1:100" }
                };
                var res = PlotEngineApi.BatchPlotPdf(new System.Collections.Generic.Dictionary<string, object>
                {
                    { "sheets", new object[] { sheet } }
                });
                WriteLine("TZAIPLOT finished: " + outPdf + " -> " + JsonHelper.Serialize(res));
            }
            catch (System.Exception ex)
            {
                WriteLine("TZAIPLOT error: " + ex.Message);
            }
        }

        [CommandMethod("TZAIGENPROTO", CommandFlags.Session)]
        public void CmdExtractPrototypes()
        {
            try
            {
                var res = TianzhengApi.ExtractPrototypes(new System.Collections.Generic.Dictionary<string, object>());
                WriteLine("TZAIGENPROTO result: " + JsonHelper.Serialize(res));
            }
            catch (System.Exception ex)
            {
                WriteLine("TZAIGENPROTO error: " + ex.Message);
            }
        }
    }
}
