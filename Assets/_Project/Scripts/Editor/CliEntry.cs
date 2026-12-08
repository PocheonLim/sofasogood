using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SofaSoGood.Editor
{
    /// <summary>
    /// 배치 모드 진입점 (SPEC 13장). Capture는 Boot 씬을 플레이 모드로 실행하고, 런타임의 CaptureRunner가
    /// 명령줄 인자(-scenario, -seconds, -shots, -resolution)를 읽어 촬영 후 에디터를 종료한다.
    /// </summary>
    [InitializeOnLoad]
    public static class CliEntry
    {
        /// <summary>캡처가 끝나지 않을 때 강제 종료까지의 여유 시간(실제 초). 캡처 게임 시간에 더한다.</summary>
        const double WatchdogGraceSeconds = 180;

        static double _deadline;

        static CliEntry()
        {
            // 플레이 모드 진입 시 도메인이 다시 로드되므로, 감시자는 매번 여기서 다시 건다.
            if (!Application.isBatchMode || !HasArg("-scenario")) return;
            double seconds = 0;
            var s = GetArg("-seconds");
            if (s != null) double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out seconds);
            _deadline = EditorApplication.timeSinceStartup + seconds + WatchdogGraceSeconds;
            EditorApplication.update += Watchdog;
        }

        static void Watchdog()
        {
            if (EditorApplication.timeSinceStartup < _deadline) return;
            Debug.LogError("[CliEntry] 캡처 시간 초과: 강제 종료");
            EditorApplication.Exit(2);
        }

        /// <summary>-executeMethod SofaSoGood.Editor.CliEntry.Capture -scenario id [-seconds n] [-shots k] [-resolution WxH]</summary>
        public static void Capture()
        {
            if (!System.IO.File.Exists(ProjectSetup.BootScenePath)) ProjectSetup.Run();
            EditorSceneManager.OpenScene(ProjectSetup.BootScenePath);
            Debug.Log($"[CliEntry] 캡처 시작: {GetArg("-scenario")}");
            EditorApplication.EnterPlaymode();
        }

        /// <summary>명령줄에 인자가 있는지.</summary>
        public static bool HasArg(string name) => Environment.GetCommandLineArgs().Contains(name);

        /// <summary>명령줄 인자 값. 없으면 null.</summary>
        public static string GetArg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name) return args[i + 1];
            return null;
        }
    }
}
