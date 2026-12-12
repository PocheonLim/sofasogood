using System;
using Newtonsoft.Json;

namespace SofaSoGood.Core.Sim
{
    /// <summary>세이브 파일 내용 (SPEC 7.9). rngState는 state.Rng와 같은 값이고, 로드할 때 이것으로 덮는다.</summary>
    [Serializable]
    public sealed class SaveFile
    {
        /// <summary>세이브 형식 버전. M1은 1, M2(자사 모델)는 2, M2R(도매)은 3.</summary>
        public int Version;

        /// <summary>저장한 게임 시각 (누적 일수).</summary>
        public double SavedAtGameDay;

        /// <summary>난수 상태.</summary>
        public RngState RngState;

        /// <summary>게임 상태 전체.</summary>
        public GameState State;
    }

    /// <summary>세이브 직렬화 (Newtonsoft JSON). 파일 입출력은 Unity 쪽(SaveService)이 한다.</summary>
    public static class SaveCodec
    {
        /// <summary>지금 세이브 형식 버전.</summary>
        public const int CurrentVersion = 3;

        /// <summary>호환되지 않는(옛 버전) 세이브의 오류 문자열. 출시 전이라 변환하지 않는다 (M2R).</summary>
        public const string IncompatibleError = "incompatible";

        static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            Formatting = Formatting.None,
            NullValueHandling = NullValueHandling.Include,
            ObjectCreationHandling = ObjectCreationHandling.Replace, // 기본값으로 만든 리스트 위에 덧붙이지 않게
            FloatFormatHandling = FloatFormatHandling.String,
            MissingMemberHandling = MissingMemberHandling.Ignore,
        };

        /// <summary>상태를 세이브 JSON으로 만든다.</summary>
        public static string Serialize(GameState s)
        {
            var file = new SaveFile { Version = CurrentVersion, SavedAtGameDay = s.TotalDays, RngState = s.Rng.Clone(), State = s };
            return JsonConvert.SerializeObject(file, Settings);
        }

        /// <summary>세이브 JSON을 읽는다. 버전이 다르면(옛 버전 포함) 읽지 않는다. 읽을 수 없으면 null과 이유 (옛 버전은 IncompatibleError).</summary>
        public static SaveFile Deserialize(string json, out string error)
        {
            error = null;
            // 버전부터 본다: 옛 형식은 구조가 달라 통째로 읽다가 실패할 수 있다
            try
            {
                var head = Newtonsoft.Json.Linq.JObject.Parse(json);
                int v = head.Value<int?>("Version") ?? 0;
                if (v < CurrentVersion) { error = IncompatibleError; return null; }
            }
            catch (JsonException e) { error = e.Message; return null; }
            SaveFile file;
            try { file = JsonConvert.DeserializeObject<SaveFile>(json, Settings); }
            catch (JsonException e) { error = e.Message; return null; }
            if (file == null || file.State == null) { error = "empty"; return null; }
            if (file.Version > CurrentVersion) { error = "version " + file.Version; return null; }
            if (file.Version < CurrentVersion) { error = IncompatibleError; return null; }
            if (file.RngState != null) file.State.Rng = file.RngState.Clone();
            return file;
        }

        /// <summary>상태의 결정론 비교용 지문 (세이브 JSON 그대로).</summary>
        public static string Fingerprint(GameState s) => JsonConvert.SerializeObject(s, Settings);
    }
}
