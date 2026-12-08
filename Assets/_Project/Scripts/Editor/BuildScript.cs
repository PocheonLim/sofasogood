using System;
using System.IO;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace SofaSoGood.Editor
{
    /// <summary>플레이어 빌드 진입점: -executeMethod SofaSoGood.Editor.BuildScript.Build -target win|mac [-release]</summary>
    public static class BuildScript
    {
        /// <summary>실행 파일 이름.</summary>
        public const string ProductFileName = "SofaSoGood";

        /// <summary>명령줄 인자로 빌드한다. 실패하면 예외를 던져 종료 코드 1로 끝난다.</summary>
        public static void Build()
        {
            string target = CliEntry.GetArg("-target") ?? "win";
            bool release = CliEntry.HasArg("-release");
            Build(target, release);
        }

        /// <summary>지정 플랫폼으로 빌드한다.</summary>
        public static void Build(string target, bool release)
        {
            ProjectSetup.Run();

            BuildTarget bt;
            string outPath;
            switch (target)
            {
                case "win":
                    bt = BuildTarget.StandaloneWindows64;
                    outPath = $"Builds/win/{ProductFileName}.exe";
                    break;
                case "mac":
                    bt = BuildTarget.StandaloneOSX;
                    outPath = $"Builds/mac/{ProductFileName}.app";
                    break;
                default:
                    throw new ArgumentException($"알 수 없는 -target: {target} (win | mac)");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);

            // Localization 테이블은 Addressables로 들어간다
            AddressableAssetSettings.BuildPlayerContent(out var addrResult);
            if (!string.IsNullOrEmpty(addrResult.Error)) throw new Exception("Addressables 빌드 실패: " + addrResult.Error);

            var options = new BuildPlayerOptions
            {
                scenes = ProjectSetup.BuildScenes,
                locationPathName = outPath,
                target = bt,
                options = release ? BuildOptions.None : BuildOptions.Development,
            };
            var report = BuildPipeline.BuildPlayer(options);
            var s = report.summary;
            Debug.Log($"[Build] {s.result} {outPath} {s.totalSize / (1024 * 1024)}MB, {s.totalTime.TotalSeconds:0}s, errors {s.totalErrors}");
            if (s.result != BuildResult.Succeeded) throw new Exception($"빌드 실패: {s.result}");
        }
    }
}
