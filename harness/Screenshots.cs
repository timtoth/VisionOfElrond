using System;
using System.Collections;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace JiMETestHarness
{
    // Captures the game window at the end of a frame, so it includes everything drawn that frame:
    // the game, its popups, and plugin UI such as the overlay panel and tooltips.
    public static class Screenshots
    {
        private const int DefaultPadding = 12;
        private static readonly Regex UnsafeName = new Regex(@"[^A-Za-z0-9_\-]+", RegexOptions.Compiled);

        public static string Folder => Path.Combine(HarnessPlugin.DataDir, "screenshots");

        // body: { name?, region?: {x,y,width,height} | "popup" | "tooltip" | "panel", padding?, scale? }
        public static IEnumerator Capture(JObject body, Action<object> complete)
        {
            // Resolve named regions now, in the same frame as the capture.
            yield return new WaitForEndOfFrame();
            var region = ResolveRegion(body["region"], body.Value<int?>("padding") ?? DefaultPadding);
            var scale = Mathf.Clamp(body.Value<float?>("scale") ?? 1f, 0.05f, 1f);

            var full = ScreenCapture.CaptureScreenshotAsTexture();
            Texture2D output = full;
            try
            {
                if (region.HasValue)
                {
                    output = Crop(full, region.Value);
                }
                if (scale < 1f)
                {
                    var scaled = Scale(output, scale);
                    if (output != full)
                    {
                        UnityEngine.Object.Destroy(output);
                    }
                    output = scaled;
                }

                Directory.CreateDirectory(Folder);
                var name = UnsafeName.Replace(body.Value<string>("name") ?? "", "-").Trim('-');
                var file = $"{DateTime.Now:yyyyMMdd-HHmmss-fff}{(name.Length > 0 ? "-" + name : "")}.png";
                var path = Path.Combine(Folder, file);
                File.WriteAllBytes(path, output.EncodeToPNG());
                complete(new
                {
                    path,
                    width = output.width,
                    height = output.height,
                    region = region.HasValue ? GameProbe.RectObject(region.Value) : null,
                    screen = new { width = Screen.width, height = Screen.height },
                });
            }
            finally
            {
                if (output != full)
                {
                    UnityEngine.Object.Destroy(output);
                }
                UnityEngine.Object.Destroy(full);
            }
        }

        private static Rect? ResolveRegion(JToken token, int padding)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return null;
            }
            Rect? rect;
            if (token.Type == JTokenType.String)
            {
                var named = token.Value<string>();
                switch (named)
                {
                    case "popup":
                        rect = GameProbe.OpenPopupRect() ?? throw new HarnessException("No popup is open to capture.");
                        break;
                    case "tooltip":
                        rect = OverlayProbe.TooltipRect() ?? throw new HarnessException("No overlay tooltip is showing (is the overlay loaded and the mouse over something?).");
                        break;
                    case "panel":
                        rect = OverlayProbe.PanelRect() ?? throw new HarnessException("The overlay panel isn't showing (is the overlay loaded and visible?).");
                        break;
                    default:
                        throw new HarnessException($"Unknown region \"{named}\"; use popup, tooltip, panel or {{x,y,width,height}}.");
                }
            }
            else
            {
                rect = new Rect(token.Value<float>("x"), token.Value<float>("y"), token.Value<float>("width"), token.Value<float>("height"));
                padding = 0;
            }
            var r = rect.Value;
            return Rect.MinMaxRect(r.xMin - padding, r.yMin - padding, r.xMax + padding, r.yMax + padding);
        }

        // region is in gui space (top-left origin); textures start at the bottom-left.
        private static Texture2D Crop(Texture2D source, Rect region)
        {
            var x = Mathf.Clamp(Mathf.FloorToInt(region.xMin), 0, source.width - 1);
            var y = Mathf.Clamp(Mathf.FloorToInt(region.yMin), 0, source.height - 1);
            var w = Mathf.Clamp(Mathf.CeilToInt(region.xMax) - x, 1, source.width - x);
            var h = Mathf.Clamp(Mathf.CeilToInt(region.yMax) - y, 1, source.height - y);
            var cropped = new Texture2D(w, h, TextureFormat.RGB24, false);
            cropped.SetPixels(source.GetPixels(x, source.height - y - h, w, h));
            cropped.Apply();
            return cropped;
        }

        private static Texture2D Scale(Texture2D source, float scale)
        {
            var w = Mathf.Max(1, Mathf.RoundToInt(source.width * scale));
            var h = Mathf.Max(1, Mathf.RoundToInt(source.height * scale));
            var rt = RenderTexture.GetTemporary(w, h, 0);
            var previous = RenderTexture.active;
            try
            {
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;
                var scaled = new Texture2D(w, h, TextureFormat.RGB24, false);
                scaled.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                scaled.Apply();
                return scaled;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
            }
        }
    }
}
