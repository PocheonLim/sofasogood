using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

namespace SofaSoGood.Unity.Localization
{
    /// <summary>Localization 래퍼. 키가 없으면 #key#를 돌려주고 경고를 한 번 남긴다.</summary>
    public static class Loc
    {
        /// <summary>화면 문구 테이블.</summary>
        public const string UiTable = "UI";

        /// <summary>품목·공정·거래처·코멘트 테이블.</summary>
        public const string GameTable = "Game";

        /// <summary>M1에서 쓰는 로케일.</summary>
        public const string DefaultLocale = "ko";

        static StringTable _ui;
        static StringTable _game;
        static bool _initialized;
        static readonly HashSet<string> Warned = new HashSet<string>();

        /// <summary>초기화되어 테이블을 쓸 수 있는지.</summary>
        public static bool Ready => _ui != null || _game != null;

        /// <summary>Localization을 동기로 초기화하고 기본 로케일을 고른 뒤 테이블을 캐시한다.</summary>
        public static void Init(string localeCode = DefaultLocale)
        {
            if (_initialized) return;
            _initialized = true;
            if (!LocalizationSettings.HasSettings)
            {
                Debug.LogWarning("[Loc] LocalizationSettings가 없습니다. SofaSoGood/Project Setup을 실행하세요.");
                return;
            }
            LocalizationSettings.InitializationOperation.WaitForCompletion();
            var locale = LocalizationSettings.AvailableLocales.GetLocale(new LocaleIdentifier(localeCode));
            if (locale != null) LocalizationSettings.SelectedLocale = locale;
            else Debug.LogWarning($"[Loc] 로케일 '{localeCode}'이 없습니다.");
            _ui = LoadTable(UiTable);
            _game = LoadTable(GameTable);
        }

        static StringTable LoadTable(string name)
        {
            var op = LocalizationSettings.StringDatabase.GetTableAsync(name);
            var table = op.WaitForCompletion();
            if (table == null) Debug.LogWarning($"[Loc] 테이블 '{name}'을 찾지 못했습니다.");
            return table;
        }

        /// <summary>키의 현지화 문자열. args가 있으면 {0} 형식으로 채운다.</summary>
        public static string Get(string key, params object[] args)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;
            var entry = _ui?.GetEntry(key) ?? _game?.GetEntry(key);
            if (entry == null || string.IsNullOrEmpty(entry.Value))
            {
                if (Warned.Add(key)) Debug.LogWarning($"[Loc] 키 없음: {key}");
                return "#" + key + "#";
            }
            if (args == null || args.Length == 0) return entry.Value;
            return entry.GetLocalizedString(args);
        }

        /// <summary>테스트용: 캐시와 상태를 비운다.</summary>
        public static void ResetForTests()
        {
            _ui = null;
            _game = null;
            _initialized = false;
            Warned.Clear();
        }
    }
}
