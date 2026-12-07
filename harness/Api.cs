using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace JiMETestHarness
{
    // The harness's endpoints. Each one runs its game work on Unity's main thread via the plugin.
    public class Api
    {
        private readonly HarnessPlugin _plugin;
        private readonly Dictionary<string, HttpServer.Handler> _routes = new Dictionary<string, HttpServer.Handler>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _help = new Dictionary<string, string>();

        public List<string> Routes => _help.Select(p => $"{p.Key}  {p.Value}").ToList();

        public Api(HarnessPlugin plugin)
        {
            _plugin = plugin;

            Add("GET /", "List endpoints.", (b, q) => new { endpoints = Routes });
            Add("GET /status", "Harness and game status: scene, in adventure, popup open, plugins, screen size.",
                (b, q) => Main(GameProbe.Status));
            Add("GET /state", "Full game state: adventure, round, threat, heroes, enemies, map nodes with screen positions, open popup. ?all=1 includes hidden nodes.",
                (b, q) => Main(() => GameProbe.State(Flag(q, "all"))));
            Add("GET /popup", "The open popup's text, buttons and screen box, or {open: false}.",
                (b, q) => Main(GameProbe.Popup));
            Add("POST /popup/press", "Press a popup button like a mouse click. Body: {index} or {label} (case-insensitive substring), force? (needed when the button or popup mentions delete/reset).",
                (b, q) => Main(() => GameProbe.PressPopupButton(b.Value<int?>("index"), b.Value<string>("label"), b.Value<bool?>("force") ?? false)));
            Add("GET /ui/buttons", "Every visible clickable NGUI control (menus, settings, hero select...) with label, index and screen box. ?contains=<text> filters.",
                (b, q) => Main(() => UiProbe.Buttons(q.TryGetValue("contains", out var c) ? c : null)));
            Add("POST /ui/press", "Press any visible NGUI button like a mouse click. Body: {index} from /ui/buttons or {label} (exact match first, then substring), force? (needed for delete/reset buttons).",
                (b, q) => Main(() => UiProbe.Press(b.Value<int?>("index"), b.Value<string>("label"), b.Value<bool?>("force") ?? false)));
            Add("POST /node/click", "Click a map node (token or terrain) like a mouse click. Body: {id} from /state.",
                (b, q) => Main(() => GameProbe.ClickNode(RequireId(b))));
            Add("GET /node/script", "A token's script, read-only: states, actions (with message text) and transitions. ?id= from /state.",
                (b, q) => Main(() => GameProbe.NodeScript((int)Long(q, "id"))));
            Add("POST /node/focus", "Move the camera to a map node. Body: {id}.",
                (b, q) => Main(() => GameProbe.FocusNode(RequireId(b))));
            Add("POST /node/hover", "Move the real mouse over a map node. Body: {id}.",
                (b, q) => Main(() => MoveMouse(GameProbe.NodeScreenPoint(RequireId(b)))));
            Add("POST /enemy/hover", "Move the real mouse over an enemy's icon in the enemy bar. Body: {id} from /state enemies.",
                (b, q) => Main(() => MoveMouse(GameProbe.EnemyIconPoint(RequireId(b)))));
            Add("GET /ui/at", "What a click at a game-window point would hit (NGUI's own raycast). ?x=&y=",
                (b, q) => Main(() => UiProbe.At((float)Long(q, "x"), (float)Long(q, "y"))));
            Add("POST /ui/tap", "Click at a game-window point without the real mouse: NGUI press/release/click on whatever its raycast hits. Body: {x, y, force?}.",
                (b, q) => Main(() => UiProbe.Tap(Require<float>(b, "x"), Require<float>(b, "y"), b.Value<bool?>("force") ?? false)));
            Add("POST /window/focus","Bring the game window to the front (real mouse input is refused while another window covers it).",
                (b, q) => Main(NativeMouse.Focus));
            Add("POST /mouse/move","Move the real mouse to a game-window point. Body: {x, y} in pixels from the window's top-left.",
                (b, q) => Main(() => MoveMouse(new UnityEngine.Vector2(Require<float>(b, "x"), Require<float>(b, "y")))));
            Add("POST /mouse/click", "A real left click (moves the real mouse). Body: {x, y} in game-window pixels, or omit them to click where the mouse is.",
                (b, q) =>
                {
                    if (b["x"] != null)
                    {
                        Main(() => MoveMouse(new UnityEngine.Vector2(Require<float>(b, "x"), Require<float>(b, "y"))));
                        System.Threading.Thread.Sleep(100);
                    }
                    NativeMouse.ClickHere();
                    return new { clicked = true };
                });
            Add("POST /ui/click", "Like /ui/press, but with a real mouse click on the button's centre, for controls that ignore NGUI's click message. Same body.",
                (b, q) =>
                {
                    string pressed = null;
                    var point = (UnityEngine.Vector2)Main(() => UiProbe.Locate(b.Value<int?>("index"), b.Value<string>("label"), b.Value<bool?>("force") ?? false, out pressed));
                    Main(() => MoveMouse(point));
                    System.Threading.Thread.Sleep(100);
                    NativeMouse.ClickHere();
                    return new { clicked = pressed, at = new { x = Math.Round(point.x, 1), y = Math.Round(point.y, 1) } };
                });
            Add("GET /mouse","Where the game sees the mouse, in pixels from the window's top-left.",
                (b, q) => Main(() => { var p = NativeMouse.Position(); return new { x = p.x, y = p.y }; }));
            Add("POST /screenshot", "Save a PNG. Body: {name?, region?: {x,y,width,height} | \"popup\" | \"tooltip\" | \"panel\", padding?, scale? (0.05-1)}. Returns its path.",
                (b, q) => _plugin.RunCoroutine<object>(done => Screenshots.Capture(b, done)));
            Add("GET /overlay", "The JiME Overlay's state, if loaded: panel visibility and box, tooltip text, target and box.",
                (b, q) => Main(OverlayProbe.State));
            Add("GET /log", "Recent log lines from all plugins and Unity. ?after=<seq>&contains=<text>&max=<n> (default 200).",
                (b, q) => _plugin.Logs.After(Long(q, "after"), q.TryGetValue("contains", out var c) ? c : null, (int)Math.Max(1, Long(q, "max", 200))));
            Add("POST /quit", "Close the game.",
                (b, q) => Main(GameProbe.Quit));
        }

        // route is "METHOD /path" with no trailing slash (the root is "GET /").
        public HttpServer.Handler Find(string route) => _routes.TryGetValue(route, out var handler) ? handler : null;

        private void Add(string route, string help, HttpServer.Handler handler)
        {
            _routes[route] = handler;
            _help[route] = help;
        }

        private object Main(Func<object> func) => _plugin.RunOnMainThread(func);

        private static object MoveMouse(UnityEngine.Vector2 point)
        {
            NativeMouse.MoveTo(point.x, point.y);
            return new { movedTo = new { x = Math.Round(point.x, 1), y = Math.Round(point.y, 1) } };
        }

        private static int RequireId(JObject body) => Require<int>(body, "id");

        private static T Require<T>(JObject body, string key)
        {
            var token = body[key];
            if (token == null || token.Type == JTokenType.Null)
            {
                throw new HarnessException($"Missing \"{key}\" in the request body.");
            }
            return token.Value<T>();
        }

        private static bool Flag(Dictionary<string, string> query, string key) =>
            query.TryGetValue(key, out var v) && (v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase));

        private static long Long(Dictionary<string, string> query, string key, long fallback = 0) =>
            query.TryGetValue(key, out var v) && long.TryParse(v, out var n) ? n : fallback;
    }
}
