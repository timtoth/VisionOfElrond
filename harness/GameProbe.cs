using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Bootstrap;
using FFG.Common;
using FFG.JIME;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace JiMETestHarness
{
    // Reads game state and performs actions. Everything here must run on Unity's main thread.
    // Screen positions are game-window pixels from the top-left ("gui" space), the same space screenshots use.
    public static class GameProbe
    {
        private static readonly AccessTools.FieldRef<MessagePopup, UILabel> PopupTextRef =
            AccessTools.FieldRefAccess<MessagePopup, UILabel>("_textLabel");
        private static readonly AccessTools.FieldRef<MessagePopup, UISprite> PopupBackgroundRef =
            AccessTools.FieldRefAccess<MessagePopup, UISprite>("_background");
        private static readonly AccessTools.FieldRef<GameViewButton, UILabel> ButtonLabelRef =
            AccessTools.FieldRefAccess<GameViewButton, UILabel>("_label");
        private static readonly AccessTools.FieldRef<GameViewButton, UIButton> ButtonRef =
            AccessTools.FieldRefAccess<GameViewButton, UIButton>("_button");
        private static readonly System.Reflection.MethodInfo ButtonClicked = AccessTools.Method(typeof(GameViewButton), "OnButtonClicked");
        private static readonly System.Reflection.MethodInfo NodeClick = AccessTools.Method(typeof(Node), "Click");

        public static object Status()
        {
            var controller = SingletonBehaviour<GameController>.IsInitialized ? SingletonBehaviour<GameController>.Instance : null;
            var adventure = controller != null ? controller.CurrentAdventure : null;
            return new
            {
                harness = HarnessPlugin.PluginVersion,
                gameVersion = Application.version,
                scene = SceneManager.GetActiveScene().name,
                inAdventure = adventure != null,
                screen = new { width = Screen.width, height = Screen.height },
                frame = Time.frameCount,
                popupOpen = OpenPopup() != null,
                plugins = Chainloader.PluginInfos.Values.Select(p => $"{p.Metadata.Name} {p.Metadata.Version}").ToList(),
                logSeq = HarnessPlugin.Instance.Logs.LastSeq,
            };
        }

        public static object State(bool includeHidden)
        {
            var controller = SingletonBehaviour<GameController>.IsInitialized ? SingletonBehaviour<GameController>.Instance : null;
            var adventure = controller != null ? controller.CurrentAdventure : null;
            if (adventure == null || adventure.Model == null)
            {
                return new { inAdventure = false, scene = SceneManager.GetActiveScene().name, popup = Popup() };
            }
            var vars = GameData.GlobalVariables;
            return new
            {
                inAdventure = true,
                adventure = new
                {
                    id = adventure.Model.Id,
                    name = Localize(adventure.Model.NameKey),
                    nameKey = adventure.Model.NameKey,
                    battleMap = adventure.Type == AdventureTypes.Battleboard,
                },
                round = vars.Round,
                phase = controller.CurrentPhase.ToString(),
                threat = vars.AdventureThreat,
                threatMax = adventure.ThreatMax,
                darkness = vars.IsDarkness,
                lastStand = controller.IsInLastStand,
                heroes = Heroes(),
                enemies = Enemies(adventure),
                nodes = Nodes(includeHidden),
                popup = Popup(),
            };
        }

        private static List<object> Heroes()
        {
            var result = new List<object>();
            var gameData = SingletonBehaviour<GameData>.IsInitialized ? SingletonBehaviour<GameData>.Instance : null;
            if (gameData == null || gameData.Players == null)
            {
                return result;
            }
            foreach (var hero in gameData.Players)
            {
                if (hero?.Model == null)
                {
                    continue;
                }
                result.Add(new
                {
                    index = hero.Index,
                    name = Localize(hero.Model.NameKey),
                    corruption = hero.Corruption,
                    status = hero.Status.ToString(),
                    lastStandDifficulty = hero.LastStandDifficulty,
                });
            }
            return result;
        }

        private static List<object> Enemies(Adventure adventure)
        {
            // The enemy bar's icons, so tests can hover or screenshot a specific enemy.
            var icons = new Dictionary<EnemyGroup, EnemyMiniView>();
            foreach (var view in UnityEngine.Object.FindObjectsOfType<EnemyMiniView>())
            {
                if (view.Model != null && view.gameObject.activeInHierarchy)
                {
                    icons[view.Model] = view;
                }
            }

            var result = new List<object>();
            foreach (var group in adventure.EnemiesInPlay ?? new List<EnemyGroup>())
            {
                if (group?.Model == null)
                {
                    continue;
                }
                icons.TryGetValue(group, out var icon);
                result.Add(new
                {
                    id = group.GetInstanceID(),
                    name = group.GetEnemyName(null, false, false),
                    units = group.UnitsRemaining,
                    unitsStart = group.UnitStartCount,
                    health = group.CurrentHealth,
                    totalHealth = group.TotalHealth,
                    exhausted = group.IsExhausted,
                    elite = group.IsElite,
                    icon = icon != null ? WidgetRect(icon.GetComponent<UIWidget>() ?? icon.GetComponentInChildren<UIWidget>()) : null,
                });
            }
            return result;
        }

        private static List<object> Nodes(bool includeHidden)
        {
            var camera = WorldCamera();
            var result = new List<object>();
            foreach (var node in UnityEngine.Object.FindObjectsOfType<GameNode>())
            {
                if (!includeHidden && !node.IsVisible)
                {
                    continue;
                }
                var world = node.transform.position;
                result.Add(new
                {
                    id = node.GetInstanceID(),
                    name = node.name,
                    nodeType = node.NodeType.ToString(),
                    tokenType = node.Token3DType.ToString(),
                    terrain = node.TerrainModel != null ? Localize(node.TerrainModel.NameKey) : null,
                    visible = node.IsVisible,
                    world = new { x = Round(world.x), y = Round(world.y), z = Round(world.z) },
                    screen = camera != null ? ScreenPoint(camera, world) : null,
                });
            }
            return result;
        }

        public static object Popup()
        {
            var popup = OpenPopup();
            if (popup == null)
            {
                return new { open = false };
            }
            var label = PopupTextRef(popup);
            return new
            {
                open = true,
                name = popup.name,
                text = label != null ? label.text : null,
                buttons = Buttons(popup).Select((b, i) => new { index = i, label = ButtonText(b), enabled = IsEnabled(b) }).ToList(),
                rect = PopupRect(popup),
            };
        }

        public static object PressPopupButton(int? index, string label, bool force)
        {
            var popup = OpenPopup() ?? throw new HarnessException("No popup is open.");
            var buttons = Buttons(popup);
            GameViewButton target = null;
            if (index.HasValue)
            {
                if (index.Value < 0 || index.Value >= buttons.Count)
                {
                    throw new HarnessException($"Button index {index} is out of range; the popup has {buttons.Count} button(s).");
                }
                target = buttons[index.Value];
            }
            else if (!string.IsNullOrEmpty(label))
            {
                target = buttons.FirstOrDefault(b => (ButtonText(b) ?? "").IndexOf(label, StringComparison.OrdinalIgnoreCase) >= 0)
                    ?? throw new HarnessException($"No button contains \"{label}\". Buttons: {string.Join(" | ", buttons.Select(ButtonText))}");
            }
            else
            {
                throw new HarnessException("Give index or label.");
            }
            if (!IsEnabled(target))
            {
                throw new HarnessException($"Button \"{ButtonText(target)}\" is disabled.");
            }
            var popupText = PopupTextRef(popup) != null ? PopupTextRef(popup).text : "";
            if (!force && (UiProbe.Destructive.IsMatch(ButtonText(target) ?? "") || UiProbe.DestructivePopup.IsMatch(popupText ?? "")))
            {
                throw new HarnessException($"Pressing \"{ButtonText(target)}\" here looks destructive (the button or popup mentions delete/reset); pass force: true if you really mean it.");
            }
            // Same as a mouse click: GameViewButton raises its Clicked event from OnButtonClicked.
            ButtonClicked.Invoke(target, null);
            return new { pressed = ButtonText(target) };
        }

        public static object ClickNode(int id)
        {
            var node = FindNode(id);
            NodeClick.Invoke(node, null);
            return new { clicked = node.name };
        }

        public static object FocusNode(int id)
        {
            var node = FindNode(id);
            SingletonBehaviour<GameController>.Instance.CurrentCamera.MoveCameraTo(node.transform.position, 0.75f);
            return new { focused = node.name };
        }

        // Screen point of a node or enemy icon, for hovering it with the real mouse.
        public static Vector2 NodeScreenPoint(int id)
        {
            var node = FindNode(id);
            var camera = WorldCamera() ?? throw new HarnessException("No map camera.");
            var p = camera.WorldToScreenPoint(node.transform.position);
            if (p.z <= 0f)
            {
                throw new HarnessException($"Node {node.name} is behind the camera; focus it first.");
            }
            return new Vector2(p.x, Screen.height - p.y);
        }

        public static Vector2 EnemyIconPoint(int id)
        {
            foreach (var view in UnityEngine.Object.FindObjectsOfType<EnemyMiniView>())
            {
                if (view.Model != null && view.Model.GetInstanceID() == id && view.gameObject.activeInHierarchy)
                {
                    var rect = WidgetScreenRect(view.GetComponent<UIWidget>() ?? view.GetComponentInChildren<UIWidget>())
                        ?? throw new HarnessException("Couldn't find the enemy icon's screen position.");
                    return rect.center;
                }
            }
            throw new HarnessException($"No enemy icon for enemy id {id}; ids come from /state.");
        }

        public static Rect? OpenPopupRect()
        {
            var popup = OpenPopup();
            return popup != null ? PopupScreenRect(popup) : null;
        }

        public static object Quit()
        {
            Application.Quit();
            return new { quitting = true };
        }

        private static MessagePopup OpenPopup()
        {
            foreach (var popup in UnityEngine.Object.FindObjectsOfType<MessagePopup>())
            {
                if (popup.gameObject.activeInHierarchy && popup.IsShowingMessage)
                {
                    return popup;
                }
            }
            return null;
        }

        private static List<GameViewButton> Buttons(MessagePopup popup)
        {
            return popup.GetComponentsInChildren<GameViewButton>(false).Where(b => b.isActiveAndEnabled).ToList();
        }

        private static string ButtonText(GameViewButton button)
        {
            var label = ButtonLabelRef(button);
            var text = label != null ? label.text : null;
            return string.IsNullOrEmpty(text) ? button.name : text;
        }

        private static bool IsEnabled(GameViewButton button)
        {
            var uiButton = ButtonRef(button);
            return button.enabled && (uiButton == null || uiButton.isEnabled);
        }

        private static GameNode FindNode(int id)
        {
            foreach (var node in UnityEngine.Object.FindObjectsOfType<GameNode>())
            {
                if (node.GetInstanceID() == id)
                {
                    return node;
                }
            }
            throw new HarnessException($"No node with id {id}; ids come from /state.");
        }

        // A token's PlayMaker script, read-only: every state with its actions (and message text, shortened) and
        // transitions, so a test can see what clicking it would do without clicking.
        public static object NodeScript(int id)
        {
            var node = FindNode(id);
            var fsm = node.Fsm != null ? node.Fsm.Fsm : null;
            if (fsm == null)
            {
                return new { id, name = node.name, script = (object)null };
            }
            return new
            {
                id,
                name = node.name,
                activeState = fsm.ActiveStateName,
                globalTransitions = (fsm.GlobalTransitions ?? new HutongGames.PlayMaker.FsmTransition[0])
                    .Where(t => t != null).Select(t => new { on = t.EventName, to = t.ToState }).ToList(),
                states = (fsm.States ?? new HutongGames.PlayMaker.FsmState[0]).Where(s => s != null).Select(s => new
                {
                    name = s.Name,
                    actions = (s.Actions ?? new HutongGames.PlayMaker.FsmStateAction[0]).Where(a => a != null).Select(a => new
                    {
                        type = a.GetType().Name,
                        message = a is FFG.JIME.Actions.DisplayMessageBase m && m.Message != null && !string.IsNullOrEmpty(m.Message.Key)
                            ? Shorten(Localize(m.Message.Key), 100) : null,
                    }).ToList(),
                    transitions = (s.Transitions ?? new HutongGames.PlayMaker.FsmTransition[0])
                        .Where(t => t != null).Select(t => new { on = t.EventName, to = t.ToState }).ToList(),
                }).ToList(),
            };
        }

        private static string Shorten(string text, int max) =>
            text == null || text.Length <= max ? text : text.Substring(0, max - 1) + "…";

        private static Camera WorldCamera()
        {
            if (!SingletonBehaviour<GameController>.IsInitialized)
            {
                return null;
            }
            var controller = SingletonBehaviour<GameController>.Instance.CurrentCamera;
            return controller != null ? controller.Camera : null;
        }

        private static object ScreenPoint(Camera camera, Vector3 world)
        {
            var p = camera.WorldToScreenPoint(world);
            var onScreen = p.z > 0f && p.x >= 0f && p.x <= Screen.width && p.y >= 0f && p.y <= Screen.height;
            return new { x = Round(p.x), y = Round(Screen.height - p.y), onScreen };
        }

        private static object PopupRect(MessagePopup popup)
        {
            var rect = PopupScreenRect(popup);
            return rect.HasValue ? RectObject(rect.Value) : null;
        }

        private static Rect? PopupScreenRect(MessagePopup popup)
        {
            var background = PopupBackgroundRef(popup);
            return WidgetScreenRect(background != null ? (UIWidget)background : popup.GetComponentInChildren<UIWidget>());
        }

        private static object WidgetRect(UIWidget widget)
        {
            var rect = WidgetScreenRect(widget);
            return rect.HasValue ? RectObject(rect.Value) : null;
        }

        // A widget's box on screen in gui space, from its world corners and the UI camera that draws it.
        public static Rect? WidgetScreenRect(UIWidget widget)
        {
            if (widget == null)
            {
                return null;
            }
            var camera = NGUITools.FindCameraForLayer(widget.gameObject.layer);
            if (camera == null)
            {
                return null;
            }
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            foreach (var corner in widget.worldCorners)
            {
                var p = camera.WorldToScreenPoint(corner);
                minX = Mathf.Min(minX, p.x);
                maxX = Mathf.Max(maxX, p.x);
                minY = Mathf.Min(minY, Screen.height - p.y);
                maxY = Mathf.Max(maxY, Screen.height - p.y);
            }
            return Rect.MinMaxRect(minX, minY, maxX, maxY);
        }

        public static object RectObject(Rect r) => new { x = Round(r.x), y = Round(r.y), width = Round(r.width), height = Round(r.height) };

        private static float Round(float v) => (float)Math.Round(v, 1);

        private static string Localize(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return null;
            }
            try
            {
                return Localization.Get(key, true, 0uL);
            }
            catch (Exception)
            {
                return key;
            }
        }
    }
}
