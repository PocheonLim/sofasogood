using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using SofaSoGood.Core.Sim;
using UnityEngine;
using UnityEngine.Rendering;

namespace SofaSoGood.Unity.Bootstrap
{
    /// <summary>
    /// 캡처 시나리오 실행기 (SPEC 13장). 지정 게임 시간마다 월드와 UI를 텍스처로 렌더해 합성한 PNG와
    /// 같은 시점의 상태 요약 JSON을 Captures/에 남기고, Error·Exception 로그가 있었으면 종료 코드 1로 끝낸다.
    /// </summary>
    public sealed class CaptureRunner : MonoBehaviour
    {
        /// <summary>캡처 중 고정 프레임레이트. 실제 속도와 무관하게 게임 시간이 일정하게 흐른다.</summary>
        public const float CaptureFps = 30f;

        static readonly List<string> ErrorLines = new List<string>();
        static bool _watching;

        CaptureArgs _args;
        CaptureScenario _scenario;
        Boot _boot;
        RenderTexture _worldRT;
        RenderTexture _uiRT;
        float _elapsed;
        int _shotIndex;
        bool _finished;
        string _outDir;

        /// <summary>Captures 폴더 절대 경로 (프로젝트 루트 아래).</summary>
        public static string OutputDirectory => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Captures"));

        /// <summary>Error·Exception 로그 수집을 시작한다 (Boot.Awake 맨 앞에서 호출).</summary>
        public static void BeginLogWatch()
        {
            if (_watching) return;
            _watching = true;
            ErrorLines.Clear();
            Application.logMessageReceived += OnLog;
        }

        static void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                ErrorLines.Add($"{type}: {condition}");
        }

        /// <summary>캡처 중인지. 캡처 중에는 실제 시간 대신 고정 프레임 시간(Time.deltaTime)으로 진행한다.</summary>
        public static bool Active { get; private set; }

        /// <summary>Boot 오브젝트에 캡처 실행기를 붙인다.</summary>
        public static CaptureRunner Attach(GameObject host, CaptureArgs args, CaptureScenario scenario)
        {
            BeginLogWatch();
            var r = host.AddComponent<CaptureRunner>();
            r._args = args;
            r._scenario = scenario;
            r._boot = host.GetComponent<Boot>();
            r.Begin();
            return r;
        }

        void Begin()
        {
            Active = true;
            Time.captureDeltaTime = 1f / CaptureFps;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            _outDir = OutputDirectory;
            Directory.CreateDirectory(_outDir);
            foreach (var f in Directory.GetFiles(_outDir, _scenario.Id + "_*")) File.Delete(f);

            _worldRT = NewRT("capture_world");
            _uiRT = NewRT("capture_ui");
            if (_boot.CameraController != null) _boot.CameraController.Camera.targetTexture = _worldRT;
            if (_boot.UI != null) _boot.UI.SetTargetTexture(_uiRT);
            Debug.Log($"[Capture] {_scenario.Id}: {_args.Shots}장, {_args.Seconds}초, {_args.Width}x{_args.Height} → {_outDir}");
        }

        RenderTexture NewRT(string name)
        {
            var rt = new RenderTexture(_args.Width, _args.Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = name };
            rt.Create();
            return rt;
        }

        void Update()
        {
            if (_finished) return;
            _elapsed += Time.deltaTime; // captureDeltaTime으로 고정된 게임 시간 (Boot도 캡처 중에는 이 값을 쓴다)
        }

        void LateUpdate()
        {
            if (_finished) return;
            var times = _scenario.ShotSeconds;
            int shots = times != null && times.Length > 0 ? times.Length : _args.Shots;
            float next = times != null && times.Length > 0 ? times[_shotIndex] : _args.Seconds * (_shotIndex + 1) / _args.Shots;
            if (_elapsed + 1e-4f < next) return;
            _shotIndex++;
            TakeShot(_shotIndex);
            if (_shotIndex >= shots) Finish();
        }

        void TakeShot(int n)
        {
            var cam = _boot.CameraController != null ? _boot.CameraController.Camera : null;
            if (cam != null)
            {
                var req = new RenderPipeline.StandardRequest { destination = _worldRT };
                if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req);
                else cam.Render();
            }

            var world = ReadRT(_worldRT);
            var ui = ReadRT(_uiRT);
            var wp = world.GetPixels32();
            var up = ui.GetPixels32();
            for (int i = 0; i < wp.Length; i++)
            {
                // UI Toolkit은 premultiplied alpha로 그린다: out = ui + (1 - ui.a) * world
                var u = up[i];
                if (u.a == 0 && u.r == 0 && u.g == 0 && u.b == 0) continue;
                int inv = 255 - u.a;
                var w = wp[i];
                wp[i] = new Color32(
                    (byte)Mathf.Min(255, u.r + w.r * inv / 255),
                    (byte)Mathf.Min(255, u.g + w.g * inv / 255),
                    (byte)Mathf.Min(255, u.b + w.b * inv / 255),
                    255);
            }
            world.SetPixels32(wp);
            world.Apply(false);

            string png = Path.Combine(_outDir, $"{_scenario.Id}_{n}.png");
            File.WriteAllBytes(png, world.EncodeToPNG());
            Destroy(world);
            Destroy(ui);
            WriteState(n);
            Debug.Log($"[Capture] 저장: {png}");
        }

        static Texture2D ReadRT(RenderTexture rt)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
            tex.Apply(false);
            RenderTexture.active = prev;
            return tex;
        }

        void WriteState(int n)
        {
            var sim = _boot.Simulation;
            GameState s = sim?.State;
            var summary = new Dictionary<string, object>
            {
                ["scenario"] = _scenario.Id,
                ["shot"] = n,
                ["captureSeconds"] = _elapsed,
                ["resolution"] = $"{_args.Width}x{_args.Height}",
                ["dataOk"] = _boot.DataResult?.Ok ?? false,
                ["dataErrors"] = _boot.DataResult?.Errors.Count ?? 0,
                ["tick"] = s?.Tick ?? 0,
                ["simTime"] = s?.SimTime ?? 0,
                ["speedIndex"] = s?.SpeedIndex ?? 0,
                ["speedMultiplier"] = sim?.SpeedMultiplier ?? 0,
                ["factoryId"] = s?.FactoryId,
                ["zoomIndex"] = _boot.CameraController != null ? _boot.CameraController.ZoomIndex : 0,
                ["pixelScale"] = _boot.CameraController != null ? _boot.CameraController.PixelScale : 0,
                ["errorsLogged"] = ErrorLines.Count,
            };
            string path = Path.Combine(_outDir, $"{_scenario.Id}_state.json");
            File.WriteAllText(path, JsonConvert.SerializeObject(summary, Formatting.Indented));
        }

        void Finish()
        {
            _finished = true;
            int code = ErrorLines.Count > 0 ? 1 : 0;
            foreach (var line in ErrorLines) Debug.Log("[Capture] 기록된 오류 → " + line);
            Debug.Log($"[Capture] 완료: {_scenario.Id}, 오류 {ErrorLines.Count}건, 종료 코드 {code}");
            Time.captureDeltaTime = 0;
            Active = false;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(code);
#else
            Application.Quit(code);
#endif
        }

        void OnDestroy()
        {
            if (_worldRT != null) _worldRT.Release();
            if (_uiRT != null) _uiRT.Release();
        }
    }
}
