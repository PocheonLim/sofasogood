using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

namespace SofaSoGood.Editor
{
    /// <summary>
    /// Localization 설정·로케일·String Table을 만들고, 원본 텍스트 파일(Localization/Source/{locale}.json)의
    /// 내용을 String Table에 동기화한다. 문자열은 원본 파일에서만 고친다 (테이블 에셋은 생성물).
    /// </summary>
    public static class LocalizationSetup
    {
        public const string Root = "Assets/_Project/Localization";
        public const string SettingsPath = Root + "/LocalizationSettings.asset";
        public const string LocalesDir = Root + "/Locales";
        public const string TablesDir = Root + "/Tables";
        public const string SourceDir = Root + "/Source";

        /// <summary>만들어 둘 로케일 (SPEC 10장). 첫 번째가 프로젝트 기본.</summary>
        public static readonly string[] LocaleCodes = { "ko", "en", "ja", "zh-Hans", "zh-Hant", "es" };

        /// <summary>테이블 이름.</summary>
        public static readonly string[] TableNames = { "UI", "Game" };

        /// <summary>메뉴: 원본 문자열만 다시 동기화.</summary>
        [MenuItem("SofaSoGood/Sync Localization")]
        public static void SyncMenu() => Run();

        /// <summary>설정·로케일·테이블을 보장하고 원본을 동기화한다.</summary>
        public static void Run()
        {
            EnsureFolder(LocalesDir);
            EnsureFolder(TablesDir);
            EnsureFolder(SourceDir);

            var settings = AssetDatabase.LoadAssetAtPath<LocalizationSettings>(SettingsPath);
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<LocalizationSettings>();
                AssetDatabase.CreateAsset(settings, SettingsPath);
            }
            if (LocalizationEditorSettings.ActiveLocalizationSettings != settings)
                LocalizationEditorSettings.ActiveLocalizationSettings = settings;

            var locales = new List<Locale>();
            foreach (var code in LocaleCodes)
            {
                string path = $"{LocalesDir}/{code}.asset";
                var locale = AssetDatabase.LoadAssetAtPath<Locale>(path);
                if (locale == null)
                {
                    locale = Locale.CreateLocale(new LocaleIdentifier(code));
                    AssetDatabase.CreateAsset(locale, path);
                }
                if (!LocalizationEditorSettings.GetLocales().Contains(locale)) LocalizationEditorSettings.AddLocale(locale, false);
                locales.Add(locale);
            }
            var ko = locales[0];
            if (LocalizationSettings.ProjectLocale != ko) LocalizationSettings.ProjectLocale = ko;
            EditorUtility.SetDirty(settings);

            foreach (var name in TableNames)
            {
                var col = LocalizationEditorSettings.GetStringTableCollection(name)
                          ?? LocalizationEditorSettings.CreateStringTableCollection(name, TablesDir, locales);
                foreach (var locale in locales)
                    if (!col.ContainsTable(locale.Identifier)) col.AddNewTable(locale.Identifier);
            }

            foreach (var code in LocaleCodes) SyncLocale(code);
            AssetDatabase.SaveAssets();
        }

        /// <summary>원본 파일 형식: { "UI": { key: value }, "Game": { key: value } }. 테이블이 없으면 아무것도 하지 않는다.</summary>
        public static void SyncLocale(string code)
        {
            string file = $"{SourceDir}/{code}.json";
            if (!File.Exists(file)) return;
            var source = JsonConvert.DeserializeObject<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(file));
            if (source == null) return;
            var allKeys = new HashSet<string>();
            foreach (var name in TableNames)
            {
                if (!source.TryGetValue(name, out var entries)) entries = new Dictionary<string, string>();
                foreach (var k in entries.Keys)
                    if (!allKeys.Add(k)) Debug.LogError($"[Localization] 키가 두 테이블에 중복됨: {k}");
                var col = LocalizationEditorSettings.GetStringTableCollection(name);
                if (col == null) continue;
                var table = col.GetTable(new LocaleIdentifier(code)) as StringTable;
                if (table == null) continue;
                var shared = col.SharedData;
                foreach (var kv in entries)
                {
                    var entry = table.GetEntry(kv.Key) ?? table.AddEntry(kv.Key, kv.Value);
                    if (entry.Value != kv.Value) entry.Value = kv.Value;
                }
                // 기본 로케일(ko) 원본이 키 목록의 기준이다: 원본에 없는 키는 지운다
                if (code == LocaleCodes[0])
                {
                    var stale = shared.Entries.Where(e => !entries.ContainsKey(e.Key)).Select(e => e.Key).ToList();
                    foreach (var k in stale) shared.RemoveKey(k);
                }
                EditorUtility.SetDirty(table);
                EditorUtility.SetDirty(shared);
            }
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)!.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
