using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace JiMETestHarness
{
    // Finds and presses any visible NGUI button (menus, settings, hero select...), not just popup buttons.
    // Pressing sends NGUI's own OnClick notification, the same one a real mouse click produces.
    public static class UiProbe
    {
        private static readonly Regex Tags = new Regex(@"\[[^\]]*\]");

        private class Entry
        {
            public GameObject Go;
            public string Label;
            public Rect? Rect;
            public bool Enabled;
        }

        public static object Buttons(string contains)
        {
            return Find(contains).Select((e, i) => new
            {
                index = i,
                label = e.Label,
                name = e.Go.name,
                enabled = e.Enabled,
                rect = e.Rect.HasValue ? GameProbe.RectObject(e.Rect.Value) : null,
            }).ToList();
        }

        public static object Press(int? index, string label, bool force)
        {
            var target = Resolve(index, label, force);
            UICamera.Notify(target.Go, "OnClick", null);
            return new { pressed = target.Label, name = target.Go.name };
        }

        // For a real mouse click: the centre of the button on screen (gui space), after the same checks as Press.
        public static Vector2 Locate(int? index, string label, bool force, out string pressed)
        {
            var target = Resolve(index, label, force);
            if (!target.Rect.HasValue)
            {
                throw new HarnessException($"\"{target.Label}\" has no on-screen box to click.");
            }
            pressed = target.Label;
            return target.Rect.Value.center;
        }

        private static Entry Resolve(int? index, string label, bool force)
        {
            List<Entry> all = Find(null);
            Entry target;
            if (index.HasValue)
            {
                if (index.Value < 0 || index.Value >= all.Count)
                {
                    throw new HarnessException($"Button index {index} is out of range; {all.Count} button(s) are visible.");
                }
                target = all[index.Value];
            }
            else if (!string.IsNullOrEmpty(label))
            {
                // Prefer an exact label match, then a substring match.
                // Exact label first, then exact object name (e.g. Sprite_Options), then label substring.
                target = all.FirstOrDefault(e => string.Equals(e.Label, label, StringComparison.OrdinalIgnoreCase))
                    ?? all.FirstOrDefault(e => string.Equals(e.Go.name, label, StringComparison.OrdinalIgnoreCase))
                    ?? all.FirstOrDefault(e => (e.Label ?? "").IndexOf(label, StringComparison.OrdinalIgnoreCase) >= 0)
                    ?? throw new HarnessException($"No visible button contains \"{label}\". Buttons: {string.Join(" | ", all.Select(e => e.Label))}");
            }
            else
            {
                throw new HarnessException("Give index or label.");
            }
            if (!target.Enabled)
            {
                throw new HarnessException($"Button \"{target.Label}\" is disabled.");
            }
            if (!force && (Destructive.IsMatch(target.Label ?? "") || Destructive.IsMatch(target.Go.name)))
            {
                throw new HarnessException($"\"{target.Label}\" looks destructive (delete/reset); pass force: true if you really mean it.");
            }
            return target;
        }

        private static List<Entry> Find(string contains)
        {
            var seen = new HashSet<GameObject>();
            var result = new List<Entry>();
            foreach (var behaviour in Candidates())
            {
                var go = behaviour.gameObject;
                if (!go.activeInHierarchy || !seen.Add(go))
                {
                    continue;
                }
                var collider = go.GetComponent<Collider>();
                if ((collider == null || !collider.enabled))
                {
                    continue;
                }
                var widget = go.GetComponent<UIWidget>() ?? go.GetComponentInChildren<UIWidget>(false);
                if (widget != null && widget.finalAlpha < 0.02f)
                {
                    continue;
                }
                var rect = GameProbe.WidgetScreenRect(widget);
                if (rect.HasValue && (rect.Value.xMax < 0 || rect.Value.yMax < 0 || rect.Value.xMin > Screen.width || rect.Value.yMin > Screen.height))
                {
                    continue;
                }
                var entry = new Entry { Go = go, Label = LabelOf(go), Rect = rect, Enabled = IsEnabled(go) };
                if (!string.IsNullOrEmpty(contains) && (entry.Label ?? "").IndexOf(contains, StringComparison.OrdinalIgnoreCase) < 0
                    && go.name.IndexOf(contains, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                result.Add(entry);
            }
            // Reading order: top to bottom, then left to right.
            return result.OrderBy(e => e.Rect.HasValue ? Mathf.Round(e.Rect.Value.y / 8f) : float.MaxValue)
                .ThenBy(e => e.Rect.HasValue ? e.Rect.Value.x : 0f).ToList();
        }

        private static IEnumerable<MonoBehaviour> Candidates()
        {
            foreach (var b in UnityEngine.Object.FindObjectsOfType<UIButton>()) yield return b;
            foreach (var b in UnityEngine.Object.FindObjectsOfType<UIEventListener>()) yield return b;
            foreach (var b in UnityEngine.Object.FindObjectsOfType<UIToggle>()) yield return b;
        }

        // Popup text is narrower: "reset your deck" is normal play, "reset adventure" or "delete" is not.
        public static readonly Regex DestructivePopup = new Regex(@"\b(delete|erase|overwrite|abandon)\b|\breset\w*\s+(?:the\s+|this\s+|current\s+)*(?:adventure|campaign|progress)", RegexOptions.IgnoreCase);

        private static GameObject OwnerOf(Transform t)
        {
            for (; t != null; t = t.parent)
            {
                if (t.GetComponent<UIButton>() != null || t.GetComponent<UIEventListener>() != null || t.GetComponent<UIToggle>() != null)
                {
                    return t.gameObject;
                }
            }
            return null;
        }

        // Buttons that can destroy saves or progress need force: true, so a test can't hit them by accident.
        public static readonly Regex Destructive = new Regex(@"\b(delete|reset|erase|remove|overwrite|abandon)\b", RegexOptions.IgnoreCase);

        private static bool IsEnabled(GameObject go)
        {
            var button = go.GetComponent<UIButton>();
            return button == null || (button.enabled && button.isEnabled);
        }

        // Only visible labels that belong to this control, not to a nested button inside it.
        private static string LabelOf(GameObject go)
        {
            var text = string.Join(" ", go.GetComponentsInChildren<UILabel>(false)
                .Where(l => l.enabled && l.finalAlpha > 0.02f && !string.IsNullOrWhiteSpace(l.text) && OwnerOf(l.transform) == go)
                .Select(l => Tags.Replace(l.text, "").Replace("\n", " ").Trim())
                .Where(t => t.Length > 0));
            return text.Length > 0 ? text : go.name;
        }
    }
}
