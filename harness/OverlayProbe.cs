using System;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;

namespace JiMETestHarness
{
    // Reads the JiME Overlay plugin's on-screen state by reflection, when that plugin is loaded,
    // so tests can check its tooltip and panel without the harness depending on the overlay's code.
    public static class OverlayProbe
    {
        private const string OverlayGuid = "com.timto.jimeoverlay";

        private static Traverse Overlay()
        {
            return Chainloader.PluginInfos.TryGetValue(OverlayGuid, out var info) && info.Instance != null
                ? Traverse.Create(info.Instance)
                : null;
        }

        public static object State()
        {
            var overlay = Overlay();
            if (overlay == null)
            {
                return new { loaded = false };
            }
            var tooltips = overlay.Field("_tooltips");
            var panelVisible = overlay.Field("_visible").GetValue<bool>();
            var tooltipRect = TooltipRect();
            return new
            {
                loaded = true,
                version = Chainloader.PluginInfos[OverlayGuid].Metadata.Version.ToString(),
                panel = new
                {
                    visible = panelVisible,
                    rect = panelVisible ? (object)GameProbe.RectObject(overlay.Field("_windowRect").GetValue<Rect>()) : null,
                },
                tooltip = new
                {
                    text = tooltips.Property("Text").GetValue<string>(),
                    target = tooltips.Property("TargetKey").GetValue<string>(),
                    position = tooltips.Property("PositionInfo").GetValue<string>(),
                    rect = tooltipRect.HasValue ? GameProbe.RectObject(tooltipRect.Value) : null,
                },
            };
        }

        // Where the overlay last drew its tooltip, if one is showing (needs overlay 0.9.3 or later).
        public static Rect? TooltipRect()
        {
            var overlay = Overlay();
            if (overlay == null || string.IsNullOrEmpty(overlay.Field("_tooltips").Property("Text").GetValue<string>()))
            {
                return null;
            }
            var field = overlay.Field("_lastTooltipRect");
            return field.FieldExists() ? field.GetValue<Rect?>() : null;
        }

        public static Rect? PanelRect()
        {
            var overlay = Overlay();
            if (overlay == null || !overlay.Field("_visible").GetValue<bool>())
            {
                return null;
            }
            return overlay.Field("_windowRect").GetValue<Rect>();
        }
    }
}
