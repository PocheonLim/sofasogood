using System.IO;
using System.Linq;
using SofaSoGood.Unity.Bootstrap;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace SofaSoGood.Editor
{
    /// <summary>
    /// 메뉴 한 번으로 프로젝트 설정을 맞춘다 (M0.2): URP 2D 파이프라인 에셋 생성·지정, Transparency Sort Axis,
    /// Input System 활성화, Boot 씬 생성과 빌드 목록, Localization 설정과 문자열 동기화. 여러 번 실행해도 결과가 같다.
    /// </summary>
    public static class ProjectSetup
    {
        public const string SettingsDir = "Assets/_Project/Settings";
        public const string PipelinePath = SettingsDir + "/URP2D_Pipeline.asset";
        public const string RendererPath = SettingsDir + "/URP2D_Renderer.asset";
        public const string GlobalSettingsPath = SettingsDir + "/URPGlobalSettings.asset";
        public const string VolumeProfilePath = SettingsDir + "/DefaultVolumeProfile.asset";
        public const string InputActionsPath = SettingsDir + "/InputSystem_Actions.inputactions";
        public const string BootScenePath = "Assets/_Project/Scenes/Boot.unity";

        // Universal 2D 템플릿이 만든 위치 (있으면 GUID를 유지한 채 옮긴다)
        const string TemplateDir = "Assets/Settings";
        const string TemplatePipeline = TemplateDir + "/UniversalRP.asset";
        const string TemplateRenderer = TemplateDir + "/Renderer2D.asset";
        const string TemplateGlobal = TemplateDir + "/UniversalRenderPipelineGlobalSettings.asset";
        const string TemplateVolume = TemplateDir + "/DefaultVolumeProfile.asset";
        const string TemplateInput = TemplateDir + "/InputSystem_Actions.inputactions";

        // Renderer2DData.m_TransparencySortMode 값 (UnityEngine.TransparencySortMode.CustomAxis)
        const int CustomAxisSortMode = (int)TransparencySortMode.CustomAxis;

        /// <summary>메뉴: 전체 설정 실행.</summary>
        [MenuItem("SofaSoGood/Project Setup")]
        public static void RunMenu() => Run();

        /// <summary>배치 모드 진입점: -executeMethod SofaSoGood.Editor.ProjectSetup.Run</summary>
        public static void Run()
        {
            EnsureFolder(SettingsDir);
            EnsureFolder("Assets/_Project/Scenes");
            MoveTemplateAssets();
            var pipeline = EnsurePipeline();
            AssignPipeline(pipeline);
            SetSortAxis(pipeline);
            EnableInputSystem();
            RemoveTemplateLeftovers();
            EnsureBootScene();
            LocalizationSetup.Run();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[ProjectSetup] 완료");
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)!.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        static void Move(string from, string to)
        {
            if (AssetDatabase.LoadMainAssetAtPath(to) != null || AssetDatabase.LoadMainAssetAtPath(from) == null) return;
            string err = AssetDatabase.MoveAsset(from, to);
            if (!string.IsNullOrEmpty(err)) Debug.LogWarning($"[ProjectSetup] 이동 실패 {from} → {to}: {err}");
        }

        static void MoveTemplateAssets()
        {
            Move(TemplatePipeline, PipelinePath);
            Move(TemplateRenderer, RendererPath);
            Move(TemplateGlobal, GlobalSettingsPath);
            Move(TemplateVolume, VolumeProfilePath);
            Move(TemplateInput, InputActionsPath);
        }

        static UniversalRenderPipelineAsset EnsurePipeline()
        {
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
            if (pipeline != null) return pipeline;
            var renderer = AssetDatabase.LoadAssetAtPath<Renderer2DData>(RendererPath);
            if (renderer == null)
            {
                renderer = ScriptableObject.CreateInstance<Renderer2DData>();
                AssetDatabase.CreateAsset(renderer, RendererPath);
            }
            pipeline = UniversalRenderPipelineAsset.Create(renderer);
            AssetDatabase.CreateAsset(pipeline, PipelinePath);
            Debug.Log("[ProjectSetup] URP 2D 파이프라인 에셋 생성");
            return pipeline;
        }

        static void AssignPipeline(RenderPipelineAsset pipeline)
        {
            GraphicsSettings.defaultRenderPipeline = pipeline;
            var qs = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
            var levels = qs.FindProperty("m_QualitySettings");
            for (int i = 0; i < levels.arraySize; i++)
                levels.GetArrayElementAtIndex(i).FindPropertyRelative("customRenderPipeline").objectReferenceValue = pipeline;
            qs.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetSortAxis(UniversalRenderPipelineAsset pipeline)
        {
            GraphicsSettings.transparencySortMode = TransparencySortMode.CustomAxis;
            GraphicsSettings.transparencySortAxis = new Vector3(0, 1, 0);
            // URP 2D Renderer는 자체 정렬 설정을 쓴다
            var renderer = AssetDatabase.LoadAssetAtPath<Renderer2DData>(RendererPath);
            if (renderer == null)
            {
                var list = new SerializedObject(pipeline).FindProperty("m_RendererDataList");
                if (list != null && list.arraySize > 0) renderer = list.GetArrayElementAtIndex(0).objectReferenceValue as Renderer2DData;
            }
            if (renderer == null)
            {
                Debug.LogWarning("[ProjectSetup] Renderer2DData를 찾지 못해 정렬 축을 설정하지 못했습니다.");
                return;
            }
            var so = new SerializedObject(renderer);
            so.FindProperty("m_TransparencySortMode").intValue = CustomAxisSortMode;
            so.FindProperty("m_TransparencySortAxis").vector3Value = new Vector3(0, 1, 0);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(renderer);
        }

        static void EnableInputSystem()
        {
            // activeInputHandler: 0 = 기존 Input Manager, 1 = Input System, 2 = 둘 다
            var ps = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
            var prop = ps.FindProperty("activeInputHandler");
            if (prop != null && prop.intValue != 1)
            {
                prop.intValue = 1;
                ps.ApplyModifiedPropertiesWithoutUndo();
                Debug.Log("[ProjectSetup] Input System 활성화 (에디터 재시작 후 적용)");
            }
        }

        static void RemoveTemplateLeftovers()
        {
            // 씬은 Boot 하나만 둔다 (CLAUDE.md 절대 규칙 1)
            foreach (var path in new[] { "Assets/Scenes", TemplateDir + "/Scenes", TemplateDir + "/Lit2DSceneTemplate.scenetemplate" })
                if (AssetDatabase.LoadMainAssetAtPath(path) != null || AssetDatabase.IsValidFolder(path))
                    AssetDatabase.DeleteAsset(path);
            if (AssetDatabase.IsValidFolder(TemplateDir) && AssetDatabase.FindAssets("", new[] { TemplateDir }).Length == 0)
                AssetDatabase.DeleteAsset(TemplateDir);
        }

        /// <summary>Boot 씬이 "Boot 오브젝트 하나 + Boot 컴포넌트"인지 확인하고, 아니면 새로 만든다. 빌드 목록도 Boot 하나로 맞춘다.</summary>
        public static void EnsureBootScene()
        {
            bool valid = false;
            if (File.Exists(BootScenePath))
            {
                var scene = EditorSceneManager.OpenScene(BootScenePath, OpenSceneMode.Single);
                var roots = scene.GetRootGameObjects();
                valid = roots.Length == 1 && roots[0].name == "Boot" && roots[0].GetComponent<Boot>() != null
                        && roots[0].GetComponentsInChildren<Transform>(true).Length == 1;
            }
            if (!valid)
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var go = new GameObject("Boot");
                go.AddComponent<Boot>();
                EditorSceneManager.SaveScene(scene, BootScenePath);
                Debug.Log("[ProjectSetup] Boot 씬 생성");
            }
            var current = EditorBuildSettings.scenes;
            if (current.Length != 1 || current[0].path != BootScenePath || !current[0].enabled)
                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(BootScenePath, true) };
        }

        /// <summary>빌드에 들어갈 씬 목록.</summary>
        public static string[] BuildScenes => EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
    }
}
