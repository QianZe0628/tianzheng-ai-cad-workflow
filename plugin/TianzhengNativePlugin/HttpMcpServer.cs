using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace TianzhengNativePlugin
{
    /// <summary>
    /// Embedded Streamable HTTP MCP Server (v0.4.0) running directly inside acad.exe!
    /// Supports TWO zero-interference background execution engines:
    ///   1. SideDbEngine (bg_* tools): pure off-screen in-memory AutoCAD Database (<20ms, zero UI touch, zero extra RAM!)
    ///   2. BackgroundWorker (port 18925): dedicated hidden Tianzheng T30 worker process for full TGWALL/TOpening/COM commands!
    ///      Pass {"background": true} on ANY tool call (or enable default background mode) to auto-proxy to port 18925!
    /// </summary>
    public class HttpMcpServer
    {
        public const string SERVER_VERSION = "0.9.0";

        private readonly int _port;
        private readonly string _prefix;
        private HttpListener _listener;
        private Thread _thread;
        private volatile bool _running;

        public HttpMcpServer(int port)
        {
            _port = port;
            _prefix = string.Format("http://127.0.0.1:{0}/", port);
        }

        public bool IsRunning { get { return _running; } }
        public string Url { get { return _prefix + "mcp"; } }

        public void Start()
        {
            if (_running) return;
            _listener = new HttpListener();
            _listener.Prefixes.Add(_prefix);
            _listener.Start();
            _running = true;
            _thread = new Thread(ListenLoop);
            _thread.IsBackground = true;
            _thread.Name = "TZAI-HttpMcpServer-" + _port;
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
            try { if (_listener != null) _listener.Stop(); } catch { }
            try { if (_listener != null) _listener.Close(); } catch { }
        }

        private void ListenLoop()
        {
            while (_running)
            {
                HttpListenerContext ctx = null;
                try
                {
                    ctx = _listener.GetContext();
                }
                catch
                {
                    if (!_running) break;
                    continue;
                }
                ThreadPool.QueueUserWorkItem(_ => HandleContext(ctx));
            }
        }

        private void HandleContext(HttpListenerContext ctx)
        {
            try
            {
                ctx.Response.Headers.Add("Access-Control-Allow-Origin", "*");
                ctx.Response.Headers.Add("Access-Control-Allow-Headers", "Content-Type, Accept, Mcp-Session-Id");
                ctx.Response.Headers.Add("Access-Control-Allow-Methods", "GET, POST, OPTIONS, DELETE");

                if (ctx.Request.HttpMethod == "OPTIONS")
                {
                    ctx.Response.StatusCode = 204;
                    ctx.Response.Close();
                    return;
                }

                string path = (ctx.Request.Url.AbsolutePath ?? "/").TrimEnd('/').ToLowerInvariant();
                if (path == "/health" || (path == "" && ctx.Request.HttpMethod == "GET"))
                {
                    bool isBg = BackgroundWorker.IsThisProcessBackground;
                    WriteJson(ctx.Response, 200, new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "server", "tianzheng-native-mcp" },
                        { "version", SERVER_VERSION },
                        { "edition", BackgroundWorker.DetectTianzhengEdition() },
                        { "mode", isBg ? "background" : "foreground" },
                        { "port", _port },
                        { "pid", Process.GetCurrentProcess().Id },
                        { "default_target", PluginEntry.DefaultBackgroundMode ? "background" : "foreground" },
                        { "worker_running", isBg ? false : BackgroundWorker.IsWorkerAlive() },
                        { "worker_port", BackgroundWorker.WorkerPort },
                        { "side_db_sessions", SideDbEngine.ActiveCount },
                        { "native_resolver", TianzhengNativeResolver.GetStatus() },
                        { "mcp_endpoint", Url }
                    });
                    return;
                }

                if (path == "/mcp" && ctx.Request.HttpMethod == "POST")
                {
                    string body;
                    using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                        body = reader.ReadToEnd();

                    var req = JsonHelper.DeserializeDict(body);
                    string method = JsonHelper.GetString(req, "method", "");
                    object id = req.ContainsKey("id") ? req["id"] : null;
                    var paramDict = JsonHelper.GetDict(req, "params");

                    if (id == null && method.StartsWith("notifications/"))
                    {
                        ctx.Response.StatusCode = 202;
                        ctx.Response.Close();
                        return;
                    }

                    object result = null;
                    Dictionary<string, object> rpcError = null;
                    try
                    {
                        result = DispatchMcp(method, paramDict);
                    }
                    catch (Exception ex)
                    {
                        rpcError = new Dictionary<string, object>
                        {
                            { "code", -32000 },
                            { "message", ex.Message }
                        };
                    }

                    var resp = new Dictionary<string, object>
                    {
                        { "jsonrpc", "2.0" },
                        { "id", id }
                    };
                    if (rpcError != null) resp["error"] = rpcError;
                    else resp["result"] = result;

                    WriteJson(ctx.Response, 200, resp);
                    return;
                }

                WriteJson(ctx.Response, 404, new Dictionary<string, object>
                {
                    { "ok", false },
                    { "error", "Use GET /health or POST /mcp" }
                });
            }
            catch (Exception ex)
            {
                try
                {
                    WriteJson(ctx.Response, 500, new Dictionary<string, object>
                    {
                        { "ok", false },
                        { "error", ex.Message }
                    });
                }
                catch { }
            }
        }

        private static void WriteJson(HttpListenerResponse resp, int statusCode, object payload)
        {
            byte[] buf = Encoding.UTF8.GetBytes(JsonHelper.Serialize(payload));
            resp.StatusCode = statusCode;
            resp.ContentType = "application/json; charset=utf-8";
            resp.ContentLength64 = buf.Length;
            resp.OutputStream.Write(buf, 0, buf.Length);
            resp.OutputStream.Close();
        }

        private object DispatchMcp(string method, Dictionary<string, object> paramDict)
        {
            if (method == "initialize")
            {
                return new Dictionary<string, object>
                {
                    { "protocolVersion", "2025-03-26" },
                    { "capabilities", new Dictionary<string, object> { { "tools", new Dictionary<string, object> { { "listChanged", false } } } } },
                    { "serverInfo", new Dictionary<string, object> { { "name", "tianzheng-native-mcp" }, { "version", SERVER_VERSION } } },
                    { "instructions", "Native in-process Tianzheng T20 (V6-V10) & T30 / AutoCAD 2019-2025 MCP server (v0.9.0) with Zero-RVA dynamic PE symbol resolution + multi-site layout voting, zero-dialog universal 天正8 (T8) + AC1027 native 2D+3D saving, 100% ZERO-PROTOTYPE direct RXClass.Create() creation for TDbWall/TDbColumn/TDbOpening/TDbRectStair/TDbArcStair/TDbCurtainWall/TDbSlab/TDbSlopeRoof/TDbDimension2, T20+T30 native wall-opening binder, Dual Background Modes, and GB/T A3 Vector PDF Plotter." }
                };
            }
            if (method == "ping") return new Dictionary<string, object>();
            if (method == "tools/list") return new Dictionary<string, object> { { "tools", BuildToolDefinitions() } };
            if (method == "tools/call")
            {
                string name = JsonHelper.GetString(paramDict, "name", "");
                var toolArgs = JsonHelper.GetDict(paramDict, "arguments");
                Dictionary<string, object> toolOut;
                bool isError = false;
                try
                {
                    toolOut = ExecuteTool(name, toolArgs);
                }
                catch (Exception ex)
                {
                    isError = true;
                    toolOut = new Dictionary<string, object>
                    {
                        { "ok", false },
                        { "error", ex.Message },
                        { "type", ex.GetType().Name }
                    };
                }

                return new Dictionary<string, object>
                {
                    { "isError", isError },
                    { "content", new object[] {
                        new Dictionary<string, object>
                        {
                            { "type", "text" },
                            { "text", JsonHelper.Serialize(toolOut) }
                        }
                    }}
                };
            }
            throw new InvalidOperationException("Unsupported MCP method: " + method);
        }

        private static bool IsBackgroundLifecycleOrSideDbTool(string name)
        {
            return name.StartsWith("bg_", StringComparison.OrdinalIgnoreCase)
                || name == "prepare_plot_dwg"
                || name == "start_background_worker"
                || name == "stop_background_worker"
                || name == "background_worker_status"
                || name == "set_window_visibility"
                || name == "set_default_mode";
        }

        private Dictionary<string, object> ExecuteTool(string name, Dictionary<string, object> args)
        {
            // Never proxy tools targeting an in-process Side-DB session_id to the background worker!
            bool hasSideDbSession = args != null && args.ContainsKey("session_id") &&
                !string.IsNullOrWhiteSpace(JsonHelper.GetString(args, "session_id", ""));

            // Transparently proxy regular drawing tools to the hidden background worker when requested!
            if (!BackgroundWorker.IsThisProcessBackground && !hasSideDbSession && !IsBackgroundLifecycleOrSideDbTool(name))
            {
                bool hasExplicitBg = args.ContainsKey("background");
                bool useBg = hasExplicitBg ? JsonHelper.GetBool(args, "background", false) : PluginEntry.DefaultBackgroundMode;
                if (useBg)
                {
                    return BackgroundWorker.ProxyToolToWorker(name, args);
                }
            }

            switch (name)
            {
                // --- Foreground / Active-Document Native Tianzheng Tools ---
                case "inspect_drawing": return TianzhengApi.InspectDrawing(args);
                case "set_tianzheng_props": return TianzhengApi.SetTianzhengProps(args);
                case "batch_create_walls": return TianzhengApi.BatchCreateWalls(args);
                case "create_slab_or_roof": return TianzhengApi.CreateSlabOrRoof(args);
                case "batch_draw_primitives": return TianzhengApi.BatchDrawPrimitives(args);
                case "run_command": return TianzhengApi.RunCommand(args);
                case "set_view_3d": return TianzhengApi.SetView3D(args);
                case "cancel_command": return TianzhengApi.CancelCommand(args);
                case "capture_viewport": return TianzhengApi.CaptureViewport(args);
                case "new_drawing": return TianzhengApi.NewDrawing(args);
                case "open_drawing": return TianzhengApi.OpenDrawing(args);
                case "save_drawing": return TianzhengApi.SaveDrawing(args);
                case "delete_entities": return TianzhengApi.DeleteEntities(args);
                case "extract_prototypes": return TianzhengApi.ExtractPrototypes(args);

                // --- Mode 1: In-Process Off-Screen Side-Database Tools (ZERO UI Touch!) ---
                case "bg_new_drawing": return SideDbEngine.NewDrawing(args);
                case "bg_draw": return SideDbEngine.BatchDraw(args);
                case "bg_clone_walls": return SideDbEngine.CloneWallsFromTemplate(args);
                case "bg_clone_objects": return SideDbEngine.CloneObjectsFromPrototype(args);
                case "bg_create_slab_or_roof": return NativeTianzhengOps.CreateSlabOrRoof(args);
                case "create_arc_stair":
                case "bg_create_arc_stair": return NativeTianzhengOps.CreateArcStair(args);
                case "create_curtain_wall":
                case "bg_create_curtain_wall": return NativeTianzhengOps.CreateCurtainWalls(args);
                case "create_dimension":
                case "bg_create_dimension": return NativeTianzhengOps.CreateDimensions(args);
                case "bg_merge_dwg": return SideDbEngine.MergeDwg(args);
                case "set_column_section": return NativeTianzhengOps.SetColumnSection(args);
                case "bind_openings_to_walls": return WallOpeningBinder.Bind(args);
                case "bg_set_view_3d": return SideDbEngine.SetView3D(args);
                case "bg_inspect": return SideDbEngine.Inspect(args);
                case "bg_save_drawing": return SideDbEngine.SaveDrawing(args);
                case "bg_close_drawing": return SideDbEngine.CloseDrawing(args);
                case "bg_list_sessions": return SideDbEngine.ListSessions();

                // --- Native Vector PDF Plotting & GB/T A3 Frame Engine (v0.5.0) ---
                case "prepare_plot_dwg": return PlotEngineApi.PreparePlotDwg(args);
                case "plot_pdf": return PlotEngineApi.PlotPdf(args);
                case "batch_plot_pdf": return PlotEngineApi.BatchPlotPdf(args);

                // --- Mode 2: Hidden Background Tianzheng Worker Process Management ---
                case "start_background_worker": return BackgroundWorker.StartWorker(args);
                case "stop_background_worker": return BackgroundWorker.StopWorker();
                case "background_worker_status": return BackgroundWorker.GetStatus();
                case "set_default_mode":
                {
                    string mode = JsonHelper.GetString(args, "mode", "background").ToLowerInvariant();
                    PluginEntry.DefaultBackgroundMode = (mode == "background" || mode == "bg");
                    return new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "default_target", PluginEntry.DefaultBackgroundMode ? "background" : "foreground" }
                    };
                }
                case "set_window_visibility":
                {
                    bool vis = JsonHelper.GetBool(args, "visible", false);
                    return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
                    {
                        if (vis) BackgroundWorker.ShowCurrentAutoCadWindow();
                        else BackgroundWorker.HideCurrentAutoCadWindow();
                        return new Dictionary<string, object> { { "ok", true }, { "visible", vis } };
                    }, 10000);
                }
                default:
                    throw new ArgumentException("Unknown tool: " + name);
            }
        }

        private static Dictionary<string, object> ToolDef(string name, string desc, Dictionary<string, object> props, string[] req)
        {
            var schema = new Dictionary<string, object>
            {
                { "type", "object" },
                { "properties", props }
            };
            if (req != null && req.Length > 0) schema["required"] = req;
            return new Dictionary<string, object>
            {
                { "name", name },
                { "description", desc },
                { "inputSchema", schema }
            };
        }

        private static Dictionary<string, object> BgProp()
        {
            return new Dictionary<string, object>
            {
                { "type", "boolean" },
                { "description", "Set true to execute in the hidden background Tianzheng worker (port 18925) with zero interference to the user's main window." }
            };
        }

        private static object[] BuildToolDefinitions()
        {
            return new object[]
            {
                // Regular tools (all support optional "background": true!)
                ToolDef("inspect_drawing", "Inspect active drawing (or background worker if background=true).",
                    new Dictionary<string, object> {
                        { "filter_class", new Dictionary<string, object> { { "type", "string" } } },
                        { "include_props", new Dictionary<string, object> { { "type", "boolean" } } },
                        { "limit", new Dictionary<string, object> { { "type", "integer" } } },
                        { "background", BgProp() }
                    }, null),
                ToolDef("set_tianzheng_props", "Write native Tianzheng COM properties (Height, LeftWidth, RightWidth, Elevation, Width, WinSill, Label).",
                    new Dictionary<string, object> {
                        { "handles", new Dictionary<string, object> { { "type", "array" } } },
                        { "filter_class", new Dictionary<string, object> { { "type", "string" } } },
                        { "properties", new Dictionary<string, object> { { "type", "object" } } },
                        { "background", BgProp() }
                    }, new[] { "properties" }),
                ToolDef("batch_create_walls", "Create native Tianzheng 3D walls (TDbWall) with exact Height, Thickness, and Elevation.",
                    new Dictionary<string, object> {
                        { "walls", new Dictionary<string, object> { { "type", "array" } } },
                        { "height", new Dictionary<string, object> { { "type", "number" } } },
                        { "thickness", new Dictionary<string, object> { { "type", "number" } } },
                        { "elevation", new Dictionary<string, object> { { "type", "number" } } },
                        { "usage", new Dictionary<string, object> { { "type", "string" } } },
                        { "background", BgProp() }
                    }, new[] { "walls" }),
                ToolDef("create_slab_or_roof", "Create native Tianzheng TDbSlab or TDbSlopeRoof directly via tch_kernal.arx (zero Editor.Command, supports holes).",
                    new Dictionary<string, object> {
                        { "session_id", new Dictionary<string, object> { { "type", "string" } } },
                        { "kind", new Dictionary<string, object> { { "type", "string" } } },
                        { "points", new Dictionary<string, object> { { "type", "array" } } },
                        { "holes", new Dictionary<string, object> { { "type", "array" } } },
                        { "elevation", new Dictionary<string, object> { { "type", "number" } } },
                        { "thickness", new Dictionary<string, object> { { "type", "number" } } },
                        { "slope_angle", new Dictionary<string, object> { { "type", "number" } } },
                        { "eaves", new Dictionary<string, object> { { "type", "number" } } },
                        { "layer", new Dictionary<string, object> { { "type", "string" } } },
                        { "color", new Dictionary<string, object> { { "type", "integer" } } },
                        { "background", BgProp() }
                    }, new[] { "kind", "points" }),
                ToolDef("batch_draw_primitives", "Batch draw native AutoCAD lines, circles, texts.",
                    new Dictionary<string, object> {
                        { "lines", new Dictionary<string, object> { { "type", "array" } } },
                        { "circles", new Dictionary<string, object> { { "type", "array" } } },
                        { "texts", new Dictionary<string, object> { { "type", "array" } } },
                        { "background", BgProp() }
                    }, null),
                ToolDef("run_command", "Execute any AutoCAD/Tianzheng command synchronously.",
                    new Dictionary<string, object> {
                        { "command", new Dictionary<string, object> { { "type", "string" } } },
                        { "inputs", new Dictionary<string, object> { { "type", "array" } } },
                        { "background", BgProp() }
                    }, new[] { "command" }),
                ToolDef("set_view_3d", "Switch viewport to 3D isometric + visual style.",
                    new Dictionary<string, object> {
                        { "view", new Dictionary<string, object> { { "type", "string" } } },
                        { "visual_style", new Dictionary<string, object> { { "type", "string" } } },
                        { "background", BgProp() }
                    }, null),
                ToolDef("capture_viewport", "Capture AutoCAD window to PNG.",
                    new Dictionary<string, object> { { "path", new Dictionary<string, object> { { "type", "string" } } }, { "background", BgProp() } }, null),
                ToolDef("new_drawing", "Create a new drawing.",
                    new Dictionary<string, object> { { "template", new Dictionary<string, object> { { "type", "string" } } }, { "background", BgProp() } }, null),
                ToolDef("open_drawing", "Open an existing DWG file.",
                    new Dictionary<string, object> { { "path", new Dictionary<string, object> { { "type", "string" } } }, { "background", BgProp() } }, new[] { "path" }),
                ToolDef("save_drawing", "Save active drawing directly to disk (defaults to universal 天正8 [tarch_version='t8'] + AC1027 + PROXYGRAPHICS=1 so DWGs open 100% natively with identical 2D+3D in T8/T20/T30 and pure AutoCAD! Pass tarch_version='native' for host version).",
                    new Dictionary<string, object> {
                        { "path", new Dictionary<string, object> { { "type", "string" } } },
                        { "dwg_version", new Dictionary<string, object> { { "type", "string" }, { "description", "AC1027 (default, 2013), AC1024 (2010), AC1021 (2007), AC1032 (2018), or current" } } },
                        { "tarch_version", new Dictionary<string, object> { { "type", "string" }, { "description", "t8 (default, universal native 2D+3D across T8/T20/T30), t20, t3, or native" } } },
                        { "proxy_graphics", new Dictionary<string, object> { { "type", "boolean" }, { "description", "Save AutoCAD proxy graphics for pure AutoCAD preview (default true)" } } },
                        { "background", BgProp() }
                    }, null),
                ToolDef("cancel_command", "Cancel active command.", new Dictionary<string, object> { { "background", BgProp() } }, null),
                ToolDef("delete_entities", "Erase entities by handle or all=true.",
                    new Dictionary<string, object> { { "handles", new Dictionary<string, object> { { "type", "array" } } }, { "all", new Dictionary<string, object> { { "type", "boolean" } } }, { "background", BgProp() } }, null),

                // Mode 1: In-Process Off-Screen Side-Database Tools (ZERO UI Touch!)
                ToolDef("bg_new_drawing", "Create an off-screen in-memory Side Database (never touches user's active tab or UI!).",
                    new Dictionary<string, object> {
                        { "session_id", new Dictionary<string, object> { { "type", "string" } } },
                        { "template", new Dictionary<string, object> { { "type", "string" } } }
                    }, null),
                ToolDef("bg_draw", "Batch draw 2D & 3D geometry (lines, circles, texts, polylines, 3DFaces, 3D boxes, 3D cylinders, 3D extruded polygons, hatches) directly into an off-screen Side Database in <20ms with ZERO UI interference!",
                    new Dictionary<string, object> {
                        { "session_id", new Dictionary<string, object> { { "type", "string" } } },
                        { "lines", new Dictionary<string, object> { { "type", "array" } } },
                        { "circles", new Dictionary<string, object> { { "type", "array" } } },
                        { "texts", new Dictionary<string, object> { { "type", "array" } } },
                        { "polylines", new Dictionary<string, object> { { "type", "array" } } },
                        { "faces", new Dictionary<string, object> { { "type", "array" } } },
                        { "boxes", new Dictionary<string, object> { { "type", "array" } } },
                        { "cylinders", new Dictionary<string, object> { { "type", "array" } } },
                        { "extrudes", new Dictionary<string, object> { { "type", "array" } } },
                        { "hatches", new Dictionary<string, object> { { "type", "array" } } }
                    }, new[] { "session_id" }),
                ToolDef("bg_clone_walls", "Create native Tianzheng 3D TDbWall entities directly inside an off-screen Side Database (<50ms, ZERO UI touch, zero overlap dialogs! Uses built-in unit_wall.dwg if template_wall_dwg is omitted).",
                    new Dictionary<string, object> {
                        { "session_id", new Dictionary<string, object> { { "type", "string" } } },
                        { "template_wall_dwg", new Dictionary<string, object> { { "type", "string" } } },
                        { "walls", new Dictionary<string, object> { { "type", "array" } } },
                        { "height", new Dictionary<string, object> { { "type", "number" } } },
                        { "thickness", new Dictionary<string, object> { { "type", "number" } } },
                        { "elevation", new Dictionary<string, object> { { "type", "number" } } },
                        { "usage", new Dictionary<string, object> { { "type", "string" } } },
                        { "use_direct", new Dictionary<string, object> { { "type", "boolean" }, { "description", "create TDbWall directly via RXClass.Create without unit_wall.dwg (default true when template_wall_dwg omitted)" } } }
                    }, new[] { "session_id", "walls" }),
                ToolDef("extract_prototypes", "Extract single-entity Tianzheng T20/T30 prototype templates (unit_wall/opening/column/stair/balcony/slab/roof.dwg) from active drawing for zero-UI Side-DB cloning.",
                    new Dictionary<string, object> {
                        { "output_dir", new Dictionary<string, object> { { "type", "string" } } },
                        { "background", BgProp() }
                    }, null),
                ToolDef("bg_clone_objects", "Create native Tianzheng T20/T30 objects off-screen in a Side Database. v0.9.0: column, opening, and stair (TDbRectStair) use 100% ZERO-PROTOTYPE direct RXClass.Create() by default when prototype_dwg is omitted!",
                    new Dictionary<string, object> {
                        { "session_id", new Dictionary<string, object> { { "type", "string" } } },
                        { "kind", new Dictionary<string, object> { { "type", "string" } } },
                        { "prototype_dwg", new Dictionary<string, object> { { "type", "string" } } },
                        { "filter_class", new Dictionary<string, object> { { "type", "string" } } },
                        { "use_direct", new Dictionary<string, object> { { "type", "boolean" }, { "description", "Use zero-prototype direct RXClass.Create() for column/opening/stair (default true when prototype_dwg omitted)" } } },
                        { "instances", new Dictionary<string, object> { { "type", "array" } } }
                    }, new[] { "session_id", "instances" }),
                ToolDef("bg_create_arc_stair", "Create a native 2D+3D Tianzheng curved/arc staircase (TDbArcStair) directly via RXClass.Create (zero prototypes, zero dialogs). Works on Side-DB session_id or active doc.",
                    new Dictionary<string, object> {
                        { "session_id", new Dictionary<string, object> { { "type", "string" } } },
                        { "cx", new Dictionary<string, object> { { "type", "number" } } },
                        { "cy", new Dictionary<string, object> { { "type", "number" } } },
                        { "elevation", new Dictionary<string, object> { { "type", "number" } } },
                        { "radius_in", new Dictionary<string, object> { { "type", "number" } } },
                        { "radius_out", new Dictionary<string, object> { { "type", "number" } } },
                        { "start_angle", new Dictionary<string, object> { { "type", "number" } } },
                        { "sweep_angle", new Dictionary<string, object> { { "type", "number" } } },
                        { "step_num", new Dictionary<string, object> { { "type", "integer" } } },
                        { "stair_height", new Dictionary<string, object> { { "type", "number" } } },
                        { "slab_thick", new Dictionary<string, object> { { "type", "number" } } },
                        { "ascent", new Dictionary<string, object> { { "type", "integer" } } },
                        { "layer", new Dictionary<string, object> { { "type", "string" } } }
                    }, new[] { "radius_in", "radius_out" }),
                ToolDef("bg_create_curtain_wall", "Create native 2D+3D Tianzheng straight or curved glass curtain walls (TDbCurtainWall) with automatic mullions/transoms & glass panels directly via RXClass.Create (zero prototypes). Works on Side-DB session_id or active doc.",
                    new Dictionary<string, object> {
                        { "session_id", new Dictionary<string, object> { { "type", "string" } } },
                        { "walls", new Dictionary<string, object> { { "type", "array" }, { "description", "Array of straight {x1,y1,x2,y2} or curved {cx,cy,radius,start_angle,end_angle} curtain wall definitions" } } },
                        { "height", new Dictionary<string, object> { { "type", "number" } } },
                        { "thickness", new Dictionary<string, object> { { "type", "number" } } },
                        { "elevation", new Dictionary<string, object> { { "type", "number" } } },
                        { "col_num", new Dictionary<string, object> { { "type", "integer" } } },
                        { "row_num", new Dictionary<string, object> { { "type", "integer" } } },
                        { "col_u", new Dictionary<string, object> { { "type", "number" } } },
                        { "col_v", new Dictionary<string, object> { { "type", "number" } } },
                        { "row_u", new Dictionary<string, object> { { "type", "number" } } },
                        { "row_v", new Dictionary<string, object> { { "type", "number" } } },
                        { "layer", new Dictionary<string, object> { { "type", "string" } } }
                    }, null),
                ToolDef("bg_create_dimension", "Create native Tianzheng continuous architectural dimensions (TDbDimension2) with GB/T oblique ticks and FangSong text directly via RXClass.Create. Works on Side-DB session_id or active doc.",
                    new Dictionary<string, object> {
                        { "session_id", new Dictionary<string, object> { { "type", "string" } } },
                        { "dimensions", new Dictionary<string, object> { { "type", "array" }, { "description", "Array of {points:[[x,y],...], offset, dim_line_point, scale, texts, layer}" } } },
                        { "points", new Dictionary<string, object> { { "type", "array" } } },
                        { "offset", new Dictionary<string, object> { { "type", "number" } } },
                        { "scale", new Dictionary<string, object> { { "type", "number" } } },
                        { "layer", new Dictionary<string, object> { { "type", "string" } } }
                    }, null),
                ToolDef("bind_openings_to_walls", "Bind floating TDbOpening clones onto their host TDbWall dynamically via tch_kernal.arx exports (supports diagonal walls, multi-story Z filtering, and idempotency). Works on active doc or Side-DB session_id.",
                    new Dictionary<string, object> {
                        { "session_id", new Dictionary<string, object> { { "type", "string" } } },
                        { "tolerance", new Dictionary<string, object> { { "type", "number" }, { "description", "max perpendicular XY distance (mm) from opening centre to wall axis; default 260" } } },
                        { "z_margin", new Dictionary<string, object> { { "type", "number" }, { "description", "vertical Z tolerance (mm) around wall elevation span; default 200" } } },
                        { "dry_run", new Dictionary<string, object> { { "type", "boolean" }, { "description", "only report what would be bound" } } },
                        { "force_rebind", new Dictionary<string, object> { { "type", "boolean" }, { "description", "re-bind openings even when already linked to a wall" } } }
                    }, null),
                ToolDef("set_column_section", "Resize native TDbColumn cross-section (Width/Deep or Diameter, plus Height/Elevation) via direct TColumnData::SetOutlinePoly. Survives SaveAs + reopen! Works on active doc or Side-DB session_id.",
                    new Dictionary<string, object> {
                        { "session_id", new Dictionary<string, object> { { "type", "string" } } },
                        { "handles", new Dictionary<string, object> { { "type", "array" } } },
                        { "updates", new Dictionary<string, object> { { "type", "array" } } },
                        { "width", new Dictionary<string, object> { { "type", "number" } } },
                        { "depth", new Dictionary<string, object> { { "type", "number" } } },
                        { "deep", new Dictionary<string, object> { { "type", "number" } } },
                        { "diameter", new Dictionary<string, object> { { "type", "number" } } },
                        { "height", new Dictionary<string, object> { { "type", "number" } } },
                        { "elevation", new Dictionary<string, object> { { "type", "number" } } }
                    }, null),
                ToolDef("bg_create_slab_or_roof", "Create native Tianzheng TDbSlab or TDbSlopeRoof directly inside an off-screen Side Database (zero UI, zero Editor.Command, supports holes).",
                    new Dictionary<string, object> {
                        { "session_id", new Dictionary<string, object> { { "type", "string" } } },
                        { "kind", new Dictionary<string, object> { { "type", "string" } } },
                        { "points", new Dictionary<string, object> { { "type", "array" } } },
                        { "holes", new Dictionary<string, object> { { "type", "array" } } },
                        { "elevation", new Dictionary<string, object> { { "type", "number" } } },
                        { "thickness", new Dictionary<string, object> { { "type", "number" } } },
                        { "slope_angle", new Dictionary<string, object> { { "type", "number" } } },
                        { "eaves", new Dictionary<string, object> { { "type", "number" } } },
                        { "layer", new Dictionary<string, object> { { "type", "string" } } },
                        { "color", new Dictionary<string, object> { { "type", "integer" } } }
                    }, new[] { "session_id", "kind", "points" }),
                ToolDef("bg_merge_dwg", "Merge filtered entities/layers (e.g. axes, dimensions, room labels, schedules) from a source DWG into an off-screen Side Database session.",
                    new Dictionary<string, object> {
                        { "session_id", new Dictionary<string, object> { { "type", "string" } } },
                        { "source_dwg", new Dictionary<string, object> { { "type", "string" } } },
                        { "include_layers", new Dictionary<string, object> { { "type", "array" } } },
                        { "exclude_layers", new Dictionary<string, object> { { "type", "array" } } },
                        { "exclude_tianzheng", new Dictionary<string, object> { { "type", "boolean" } } },
                        { "exclude_3d", new Dictionary<string, object> { { "type", "boolean" } } }
                    }, new[] { "session_id", "source_dwg" }),
                ToolDef("bg_set_view_3d", "Set 3D isometric view & visual style directly inside an off-screen Side Database.",
                    new Dictionary<string, object> {
                        { "session_id", new Dictionary<string, object> { { "type", "string" } } },
                        { "view", new Dictionary<string, object> { { "type", "string" } } },
                        { "visual_style", new Dictionary<string, object> { { "type", "string" } } }
                    }, new[] { "session_id" }),
                ToolDef("bg_inspect", "Inspect entities and 3D bounding boxes inside an off-screen Side Database.",
                    new Dictionary<string, object> {
                        { "session_id", new Dictionary<string, object> { { "type", "string" } } },
                        { "limit", new Dictionary<string, object> { { "type", "integer" } } }
                    }, new[] { "session_id" }),
                ToolDef("bg_save_drawing", "Save an off-screen Side Database directly to a .dwg file on disk (defaults to universal 天正8 [tarch_version='t8'] + AC1027 + PROXYGRAPHICS=1 so DWGs open 100% natively with identical 2D+3D in T8/T20/T30 and pure AutoCAD! Zero UI touch!).",
                    new Dictionary<string, object> {
                        { "session_id", new Dictionary<string, object> { { "type", "string" } } },
                        { "path", new Dictionary<string, object> { { "type", "string" } } },
                        { "dwg_version", new Dictionary<string, object> { { "type", "string" }, { "description", "AC1027 (default, 2013), AC1024 (2010), AC1021 (2007), AC1032 (2018), or current" } } },
                        { "tarch_version", new Dictionary<string, object> { { "type", "string" }, { "description", "t8 (default, universal native 2D+3D across T8/T20/T30), t20, t3, or native" } } },
                        { "proxy_graphics", new Dictionary<string, object> { { "type", "boolean" }, { "description", "Save AutoCAD proxy graphics for pure AutoCAD preview (default true)" } } },
                        { "close_after", new Dictionary<string, object> { { "type", "boolean" } } }
                    }, new[] { "session_id", "path" }),
                ToolDef("bg_close_drawing", "Dispose an off-screen Side Database session.",
                    new Dictionary<string, object> { { "session_id", new Dictionary<string, object> { { "type", "string" } } } }, new[] { "session_id" }),
                ToolDef("bg_list_sessions", "List active off-screen Side Database sessions.", new Dictionary<string, object>(), null),

                // Native Vector PDF Plotting & GB/T A3 Architectural Frame Tools (v0.5.0)
                ToolDef("prepare_plot_dwg", "Off-screen prepare any DWG for GB/T A3 blueprint plotting: normalizes Chinese FangSong fonts, sets architectural lineweights, hides *_3D/HATCH_BOUND layers, wraps with GB/T A3 border + left 会签栏 + bottom-right 标题栏, saves copy without touching active UI.",
                    new Dictionary<string, object> {
                        { "source_dwg", new Dictionary<string, object> { { "type", "string" } } },
                        { "output_dwg", new Dictionary<string, object> { { "type", "string" } } },
                        { "title", new Dictionary<string, object> { { "type", "string" } } },
                        { "drawing_no", new Dictionary<string, object> { { "type", "string" } } },
                        { "page_no", new Dictionary<string, object> { { "type", "string" } } },
                        { "scale_text", new Dictionary<string, object> { { "type", "string" } } },
                        { "project_name", new Dictionary<string, object> { { "type", "string" } } },
                        { "sign_draw", new Dictionary<string, object> { { "type", "string" } } },
                        { "sign_design", new Dictionary<string, object> { { "type", "string" } } },
                        { "sign_check", new Dictionary<string, object> { { "type", "string" } } },
                        { "sign_audit", new Dictionary<string, object> { { "type", "string" } } },
                        { "hide_3d_layers", new Dictionary<string, object> { { "type", "boolean" } } },
                        { "add_frame", new Dictionary<string, object> { { "type", "boolean" } } },
                        { "is_3d_sheet", new Dictionary<string, object> { { "type", "boolean" } } },
                        { "force_monochrome", new Dictionary<string, object> { { "type", "boolean" } } },
                        { "view_3d", new Dictionary<string, object> { { "type", "string" } } },
                        { "visual_style_3d", new Dictionary<string, object> { { "type", "string" } } }
                    }, new[] { "source_dwg", "output_dwg" }),
                ToolDef("plot_pdf", "Plot active drawing (or a specified dwg_path) directly to crisp vector PDF via AutoCAD's native PlotEngine (DWG To PDF.pc3 + monochrome.ctb + A3 landscape, zero dialogs!).",
                    new Dictionary<string, object> {
                        { "output_pdf", new Dictionary<string, object> { { "type", "string" } } },
                        { "dwg_path", new Dictionary<string, object> { { "type", "string" } } },
                        { "plotter", new Dictionary<string, object> { { "type", "string" } } },
                        { "ctb", new Dictionary<string, object> { { "type", "string" } } },
                        { "paper", new Dictionary<string, object> { { "type", "string" } } },
                        { "layout", new Dictionary<string, object> { { "type", "string" } } },
                        { "landscape", new Dictionary<string, object> { { "type", "boolean" } } },
                        { "window", new Dictionary<string, object> { { "type", "object" } } },
                        { "background", BgProp() }
                    }, new[] { "output_pdf" }),
                ToolDef("batch_plot_pdf", "Batch frame and plot an array of DWG sheets to GB/T A3 monochrome vector PDFs in one call (supports background=true for zero UI touch!).",
                    new Dictionary<string, object> {
                        { "sheets", new Dictionary<string, object> { { "type", "array" } } },
                        { "plotter", new Dictionary<string, object> { { "type", "string" } } },
                        { "ctb", new Dictionary<string, object> { { "type", "string" } } },
                        { "paper", new Dictionary<string, object> { { "type", "string" } } },
                        { "project_name", new Dictionary<string, object> { { "type", "string" } } },
                        { "sign_draw", new Dictionary<string, object> { { "type", "string" } } },
                        { "sign_design", new Dictionary<string, object> { { "type", "string" } } },
                        { "sign_check", new Dictionary<string, object> { { "type", "string" } } },
                        { "sign_audit", new Dictionary<string, object> { { "type", "string" } } },
                        { "keep_framed_dwg", new Dictionary<string, object> { { "type", "boolean" } } },
                        { "background", BgProp() }
                    }, new[] { "sheets" }),

                // Mode 2: Hidden Background Worker Management Tools
                ToolDef("start_background_worker", "Spawn a hidden background Tianzheng T20/T30 worker process on port 18925 so AI draws with full native TGWALL/TOpening while user draws undisturbed in main GUI.",
                    new Dictionary<string, object> {
                        { "port", new Dictionary<string, object> { { "type", "integer" } } },
                        { "wait_seconds", new Dictionary<string, object> { { "type", "integer" } } },
                        { "hidden", new Dictionary<string, object> { { "type", "boolean" } } }
                    }, null),
                ToolDef("stop_background_worker", "Stop the hidden background Tianzheng worker process cleanly.", new Dictionary<string, object>(), null),
                ToolDef("background_worker_status", "Check whether the hidden background Tianzheng worker is running and count active Side-DB sessions.", new Dictionary<string, object>(), null),
                ToolDef("set_default_mode", "Switch default AI target between 'background' (hidden worker, zero UI touch) and 'foreground' (main window).",
                    new Dictionary<string, object> { { "mode", new Dictionary<string, object> { { "type", "string" } } } }, new[] { "mode" }),
                ToolDef("set_window_visibility", "Show or hide this AutoCAD process window (used by TZAIBGSHOW / TZAIBGHIDE).",
                    new Dictionary<string, object> { { "visible", new Dictionary<string, object> { { "type", "boolean" } } } }, new[] { "visible" })
            };
        }
    }
}
