#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using UnityEngine;

namespace DungeonStory.Platform
{
    public sealed class DesktopFramePacing : MonoBehaviour
    {
        private static bool configured;
        private static DesktopFramePacing monitorLimit;
        private double nextCheck;

        public static void Install()
        {
            if (configured || Application.isBatchMode) return;
            configured = true;
            var args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, "-uncapped") >= 0)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                return;
            }
            if (Array.IndexOf(args, "-match-display-rate") < 0) return;
            var owner = new GameObject("Monitor refresh limit");
            DontDestroyOnLoad(owner);
            monitorLimit = owner.AddComponent<DesktopFramePacing>();
            monitorLimit.RefreshLimit();
        }

#if DUNGEONSTORY_GRID_RENDERED_QA
        // A benchmark that explicitly selects its own rate owns the setting during that run.
        internal static void Suspend()
        {
            if (monitorLimit != null) monitorLimit.enabled = false;
        }
#endif

        private void Update()
        {
            if (Time.realtimeSinceStartupAsDouble >= nextCheck) RefreshLimit();
        }

        private void RefreshLimit()
        {
            nextCheck = Time.realtimeSinceStartupAsDouble + 1;
            double hz = Screen.mainWindowDisplayInfo.refreshRate.value;
            if (!(hz >= 1) || hz > int.MaxValue) return;
            int rate = (int)Math.Round(hz);
            if (QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0;
            if (Application.targetFrameRate != rate) Application.targetFrameRate = rate;
        }
    }
}
#endif
