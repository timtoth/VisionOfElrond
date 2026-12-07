using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace JiMETestHarness
{
    // Test harness for Journeys in Middle-earth: a local HTTP API (127.0.0.1 only, token required) that lets a
    // test client, such as an AI agent, read the game's state and drive it: press popup buttons, click map
    // tokens, move the camera and mouse, take screenshots and read logs. See harness/README.md.
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class HarnessPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.timto.jimetestharness";
        public const string PluginName = "JiME Test Harness";
        public const string PluginVersion = "0.1.0";

        private const int MainThreadTimeoutMs = 10000;

        private ConfigEntry<bool> _enabled;
        private ConfigEntry<int> _port;

        private HttpServer _server;
        private LogCapture _logCapture;
        private readonly ConcurrentQueue<Action> _mainThreadWork = new ConcurrentQueue<Action>();

        public static HarnessPlugin Instance { get; private set; }
        public static string DataDir { get; private set; }
        public LogCapture Logs => _logCapture;
        public ManualLogSource Log => Logger;

        private void Awake()
        {
            Instance = this;
            _enabled = Config.Bind("General", "Enabled", true, "Run the local test API. It only listens on 127.0.0.1 and requires the token in token.txt.");
            _port = Config.Bind("General", "Port", 8317, "Port for the local test API.");

            DataDir = Path.Combine(Paths.BepInExRootPath, "harness");
            Directory.CreateDirectory(DataDir);

            _logCapture = new LogCapture();
            BepInEx.Logging.Logger.Listeners.Add(_logCapture);

            if (!_enabled.Value)
            {
                Logger.LogInfo($"{PluginName} {PluginVersion} loaded but disabled in config.");
                return;
            }

            // A fresh token each launch, so only something that can read this machine's files can drive the game.
            var token = Guid.NewGuid().ToString("N");
            File.WriteAllText(Path.Combine(DataDir, "token.txt"), token);
            File.WriteAllText(Path.Combine(DataDir, "port.txt"), _port.Value.ToString());

            try
            {
                _server = new HttpServer(_port.Value, token, new Api(this), Logger);
                _server.Start();
                Logger.LogInfo($"{PluginName} {PluginVersion} listening on http://127.0.0.1:{_port.Value}/ (token in {DataDir}\\token.txt).");
            }
            catch (Exception e)
            {
                Logger.LogError($"{PluginName} could not start its API on port {_port.Value}: {e}");
            }
        }

        private void Update()
        {
            NativeMouse.Track();
            // Run work queued by API requests; game objects may only be touched on Unity's main thread.
            var budget = 32;
            while (budget-- > 0 && _mainThreadWork.TryDequeue(out var work))
            {
                work();
            }
        }

        private void OnDestroy()
        {
            _server?.Stop();
            if (_logCapture != null)
            {
                BepInEx.Logging.Logger.Listeners.Remove(_logCapture);
            }
        }

        // Runs func on the main thread and waits for its result (called from API request threads).
        public T RunOnMainThread<T>(Func<T> func)
        {
            var done = new ManualResetEventSlim(false);
            T result = default;
            Exception error = null;
            _mainThreadWork.Enqueue(() =>
            {
                try
                {
                    result = func();
                }
                catch (Exception e)
                {
                    error = e;
                }
                finally
                {
                    done.Set();
                }
            });
            if (!done.Wait(MainThreadTimeoutMs))
            {
                throw new TimeoutException("The game didn't respond in time (is it paused, minimised or loading?).");
            }
            if (error != null)
            {
                throw new HarnessException(error.Message, error);
            }
            return result;
        }

        // Runs a coroutine on the main thread and waits for the value it reports through complete().
        public T RunCoroutine<T>(Func<Action<T>, IEnumerator> coroutine)
        {
            var done = new ManualResetEventSlim(false);
            T result = default;
            Exception error = null;
            _mainThreadWork.Enqueue(() =>
            {
                try
                {
                    StartCoroutine(Wrap(coroutine(value => { result = value; done.Set(); }), e => { error = e; done.Set(); }));
                }
                catch (Exception e)
                {
                    error = e;
                    done.Set();
                }
            });
            if (!done.Wait(MainThreadTimeoutMs))
            {
                throw new TimeoutException("The game didn't finish in time (is it paused, minimised or loading?).");
            }
            if (error != null)
            {
                throw new HarnessException(error.Message, error);
            }
            return result;
        }

        private static IEnumerator Wrap(IEnumerator inner, Action<Exception> onError)
        {
            while (true)
            {
                object current;
                try
                {
                    if (!inner.MoveNext())
                    {
                        yield break;
                    }
                    current = inner.Current;
                }
                catch (Exception e)
                {
                    onError(e);
                    yield break;
                }
                yield return current;
            }
        }
    }

    public class HarnessException : Exception
    {
        public HarnessException(string message, Exception inner = null) : base(message, inner) { }
    }

    // Keeps the most recent log lines from every BepInEx log source (including Unity's own log and other
    // plugins such as the overlay), numbered so clients can ask only for lines after one they've seen.
    public class LogCapture : ILogListener
    {
        private const int Capacity = 2000;

        private readonly object _lock = new object();
        private readonly Queue<LogLine> _lines = new Queue<LogLine>();
        private long _next = 1;

        public class LogLine
        {
            public long Seq;
            public string Time;
            public string Level;
            public string Source;
            public string Message;
        }

        public void LogEvent(object sender, LogEventArgs eventArgs)
        {
            lock (_lock)
            {
                _lines.Enqueue(new LogLine
                {
                    Seq = _next++,
                    Time = DateTime.Now.ToString("HH:mm:ss.fff"),
                    Level = eventArgs.Level.ToString(),
                    Source = eventArgs.Source.SourceName,
                    Message = eventArgs.Data?.ToString(),
                });
                while (_lines.Count > Capacity)
                {
                    _lines.Dequeue();
                }
            }
        }

        public List<LogLine> After(long seq, string contains, int max)
        {
            var result = new List<LogLine>();
            lock (_lock)
            {
                foreach (var line in _lines)
                {
                    if (line.Seq <= seq || (contains != null && (line.Message == null || line.Message.IndexOf(contains, StringComparison.OrdinalIgnoreCase) < 0)))
                    {
                        continue;
                    }
                    result.Add(line);
                }
            }
            return result.Count > max ? result.GetRange(result.Count - max, max) : result;
        }

        public long LastSeq
        {
            get
            {
                lock (_lock)
                {
                    return _next - 1;
                }
            }
        }

        public void Dispose() { }
    }
}
