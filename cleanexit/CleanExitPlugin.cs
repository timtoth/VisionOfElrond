using System;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace JiMECleanExit
{
    // Journeys in Middle-earth (Unity 2022.3, 32-bit) crashes in UnityPlayer's native teardown when it closes:
    // after the game's own quit work is done, while Unity is shutting itself down. The crash is harmless to
    // saves but leaves a crash report and dump every time.
    //
    // This plugin lets the game and Unity finish every scripted quit step (OnApplicationQuit, saving, scene
    // teardown, PlayerPrefs), then ends the process with exit code 0 so the crashing native teardown never runs.
    [BepInPlugin(Guid, "JiME Clean Exit", Version)]
    public class CleanExitPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.timto.jimecleanexit";
        public const string Version = "0.1.0";

        private ConfigEntry<bool> _enabled;
        private bool _quitting;

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll")]
        private static extern bool TerminateProcess(IntPtr process, uint exitCode);

        private void Awake()
        {
            _enabled = Config.Bind("General", "Enabled", true,
                "End the game process cleanly after it has finished quitting, skipping Unity's native teardown where JiME crashes.");
            Application.quitting += () => _quitting = true;
            Logger.LogInfo($"JiME Clean Exit {Version} {(_enabled.Value ? "active" : "disabled in config")}.");
        }

        // BepInEx's manager object survives scene changes, so Unity destroys it during the final teardown, after
        // the game's scenes and their OnApplicationQuit/OnDestroy handlers have run.
        private void OnDestroy()
        {
            if (!_quitting || !_enabled.Value)
            {
                return;
            }
            try
            {
                PlayerPrefs.Save();
                Logger.LogInfo("Game finished quitting; ending the process before Unity's native teardown.");
                foreach (var listener in BepInEx.Logging.Logger.Listeners)
                {
                    (listener as IDisposable)?.Dispose();
                }
            }
            catch (Exception)
            {
                // Still end the process; the alternative is the crash this plugin exists to avoid.
            }
            TerminateProcess(GetCurrentProcess(), 0);
        }
    }
}
