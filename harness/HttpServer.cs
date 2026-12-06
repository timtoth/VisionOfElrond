using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using BepInEx.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace JiMETestHarness
{
    // Minimal JSON-over-HTTP server on 127.0.0.1. Every request needs the X-Harness-Token header.
    // Requests are handled on background threads; handlers hop to Unity's main thread themselves.
    public class HttpServer
    {
        public delegate object Handler(JObject body, Dictionary<string, string> query);

        private readonly int _port;
        private readonly string _token;
        private readonly Api _api;
        private readonly ManualLogSource _log;
        private HttpListener _listener;
        private Thread _thread;
        private volatile bool _running;

        private static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore,
            ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
        };

        public HttpServer(int port, string token, Api api, ManualLogSource log)
        {
            _port = port;
            _token = token;
            _api = api;
            _log = log;
        }

        public void Start()
        {
            _listener = new HttpListener();
            _listener.Prefixes.Add($"http://127.0.0.1:{_port}/");
            _listener.Start();
            _running = true;
            _thread = new Thread(Loop) { IsBackground = true, Name = "JiMETestHarness HTTP" };
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
            try
            {
                _listener?.Stop();
                _listener?.Close();
            }
            catch (Exception)
            {
                // Shutting down; nothing useful to do.
            }
        }

        private void Loop()
        {
            while (_running)
            {
                HttpListenerContext context;
                try
                {
                    context = _listener.GetContext();
                }
                catch (Exception)
                {
                    if (!_running)
                    {
                        return;
                    }
                    continue;
                }
                ThreadPool.QueueUserWorkItem(_ => Handle(context));
            }
        }

        private void Handle(HttpListenerContext context)
        {
            var request = context.Request;
            var status = 200;
            object result;
            try
            {
                if (request.Headers["X-Harness-Token"] != _token)
                {
                    status = 401;
                    result = new { error = "Missing or wrong X-Harness-Token header; read it from BepInEx\\harness\\token.txt." };
                }
                else
                {
                    var path = request.Url.AbsolutePath.TrimEnd('/');
                    var route = $"{request.HttpMethod} {(path.Length == 0 ? "/" : path)}";
                    var handler = _api.Find(route);
                    if (handler == null)
                    {
                        status = 404;
                        result = new { error = $"No such endpoint: {route}", endpoints = _api.Routes };
                    }
                    else
                    {
                        result = handler(ReadBody(request), ReadQuery(request));
                    }
                }
            }
            catch (HarnessException e)
            {
                status = 400;
                result = new { error = e.Message };
            }
            catch (TimeoutException e)
            {
                status = 503;
                result = new { error = e.Message };
            }
            catch (Exception e)
            {
                status = 500;
                result = new { error = e.Message, detail = e.ToString() };
                _log.LogWarning($"Harness request failed: {e}");
            }
            Respond(context.Response, status, result);
        }

        private static JObject ReadBody(HttpListenerRequest request)
        {
            if (!request.HasEntityBody)
            {
                return new JObject();
            }
            using (var reader = new StreamReader(request.InputStream, request.ContentEncoding ?? Encoding.UTF8))
            {
                var text = reader.ReadToEnd();
                if (string.IsNullOrWhiteSpace(text))
                {
                    return new JObject();
                }
                try
                {
                    return JObject.Parse(text);
                }
                catch (JsonException e)
                {
                    throw new HarnessException($"Request body isn't a JSON object: {e.Message}");
                }
            }
        }

        private static Dictionary<string, string> ReadQuery(HttpListenerRequest request)
        {
            var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in request.QueryString.Keys)
            {
                if (key != null)
                {
                    query[key] = request.QueryString[key];
                }
            }
            return query;
        }

        private static void Respond(HttpListenerResponse response, int status, object result)
        {
            try
            {
                var bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(result, JsonSettings));
                response.StatusCode = status;
                response.ContentType = "application/json; charset=utf-8";
                response.ContentLength64 = bytes.Length;
                response.OutputStream.Write(bytes, 0, bytes.Length);
                response.OutputStream.Close();
            }
            catch (Exception)
            {
                // Client went away; nothing to do.
            }
        }
    }
}
